// 三处收尾实现：备份元数据/回滚/快照、资源包批量导入导出与同步、服务器克隆/排序/备份/迁移/批量测延迟。
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using SL.Core.Boot;
using SL.Core.Capabilities;
using SL.Core.Instances;

namespace SL.Core.Capabilities.Executors;

public sealed partial class BackupCapabilities
{
    /// <summary>导出某份备份的元数据与文件清单。</summary>
    private static CapabilityResult ExportMeta(CapabilityContext context)
    {
        var path = context.Get("backupPath").Trim();
        if (path.Length == 0)
            path = context.Get("path").Trim();
        if (path.Length == 0)
            return CapabilityResult.Fail("BACKUP_NO_PATH", "缺少 backupPath：备份文件路径");

        var resolved = FileSupport.Resolve(path);
        if (!File.Exists(resolved) && !Directory.Exists(resolved))
            return CapabilityResult.Fail("BACKUP_NOT_FOUND", "备份不存在：" + resolved);

        var format = context.Get("format", "json").ToLowerInvariant();
        if (format is not ("json" or "csv"))
            return SettingsGuard.BadArg("format", format, new[] { "json", "csv" });

        if (context.DryRun)
            return CapabilityResult.Planned("将导出 " + Path.GetFileName(resolved) + " 的元数据");

        try
        {
            var isDirectory = Directory.Exists(resolved);
            var entries = new List<(string Name, long Size)>();

            if (isDirectory)
            {
                foreach (var file in Directory.EnumerateFiles(resolved, "*", SearchOption.AllDirectories))
                    entries.Add((Path.GetRelativePath(resolved, file).Replace('\\', '/'),
                        new FileInfo(file).Length));
            }
            else if (resolved.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            {
                using var archive = ZipFile.OpenRead(resolved);
                entries.AddRange(archive.Entries
                    .Where(entry => !entry.FullName.EndsWith('/'))
                    .Select(entry => (entry.FullName, entry.Length)));
            }

            var payload = new
            {
                path = resolved,
                name = Path.GetFileName(resolved),
                isDirectory,
                sizeBytes = isDirectory ? entries.Sum(entry => entry.Size) : new FileInfo(resolved).Length,
                modifiedAt = (isDirectory ? Directory.GetLastWriteTime(resolved) : File.GetLastWriteTime(resolved))
                    .ToString("O", CultureInfo.InvariantCulture),
                fileCount = entries.Count,
                files = entries.Select(entry => new { path = entry.Name, size = entry.Size }).ToList(),
            };

            var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
            var output = Path.Combine(Runtime.Root, "backups", "meta",
                Path.GetFileNameWithoutExtension(resolved) + "-meta-" + stamp
                + (format == "json" ? ".json" : ".csv"));

            Directory.CreateDirectory(Path.GetDirectoryName(output)!);
            var text = format == "json"
                ? JsonSerializer.Serialize(payload, new JsonSerializerOptions { WriteIndented = true })
                : "path,size\n" + string.Join('\n', entries.Select(entry =>
                    CsvField(entry.Name) + "," + entry.Size.ToString(CultureInfo.InvariantCulture)));

            File.WriteAllText(output, text, new UTF8Encoding(false));
            return CapabilityResult.Success("已导出元数据（" + entries.Count.ToString(CultureInfo.InvariantCulture)
                + " 个文件）到 " + output, new[] { output });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return CapabilityResult.Fail("BACKUP_EXPORT_META_FAILED", "导出元数据失败：" + ex.Message);
        }
    }

    /// <summary>回滚到某一份备份（等价于恢复 + 先备份当前状态）。</summary>
    private static CapabilityResult Rollback(CapabilityContext context)
    {
        var path = context.Get("backupPath").Trim();
        if (path.Length == 0)
            return CapabilityResult.Fail("BACKUP_NO_PATH", "缺少 backupPath：要回滚到的备份");

        var resolved = FileSupport.Resolve(path);
        if (!File.Exists(resolved) && !Directory.Exists(resolved))
            return CapabilityResult.Fail("BACKUP_NOT_FOUND", "备份不存在：" + resolved);

        var instanceId = context.Get("targetInstanceId").Trim();
        if (instanceId.Length == 0)
            instanceId = context.Get("instanceId").Trim();
        if (instanceId.Length == 0)
            instanceId = InstanceRegistry.Latest()?.InstanceId ?? "";
        if (instanceId.Length == 0)
            return CapabilityResult.Fail("BACKUP_INSTANCE_MISSING", "缺少实例 id");

        var safety = context.GetBool("safetyBackup", true);

        if (context.DryRun)
            return CapabilityResult.Planned("将回滚实例 " + instanceId + " 到 "
                + Path.GetFileName(resolved) + (safety ? "（回滚前先备份当前状态）" : ""));

        var written = new List<string>();
        if (safety)
        {
            var dir = InstanceRegistry.InstanceDirOf(instanceId);
            var safetyPath = Path.Combine(Runtime.Root, "backups",
                "prerollback-" + instanceId + "-" + Stamp() + ".zip");
            Directory.CreateDirectory(Path.GetDirectoryName(safetyPath)!);
            var files = Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories).ToList();
            LogTarget.ZipFiles(files.Select(file => (file, Path.GetRelativePath(dir, file))), safetyPath);
            written.Add(safetyPath);
        }

        try
        {
            var target = InstanceRegistry.InstanceDirOf(instanceId);
            Directory.CreateDirectory(target);

            if (Directory.Exists(resolved))
            {
                foreach (var file in Directory.EnumerateFiles(resolved, "*", SearchOption.AllDirectories))
                {
                    var dest = Path.Combine(target, Path.GetRelativePath(resolved, file));
                    Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                    File.Copy(file, dest, overwrite: true);
                }
            }
            else
            {
                using var archive = ZipFile.OpenRead(resolved);
                var count = 0;
                foreach (var entry in archive.Entries)
                {
                    context.Cancellation.ThrowIfCancellationRequested();
                    if (entry.FullName.EndsWith('/') || entry.FullName.EndsWith('\\'))
                        continue;
                    if (FileSupport.HasTraversal(entry.FullName))
                        return CapabilityResult.Fail("BACKUP_BAD_ARCHIVE", "备份含越界条目：" + entry.FullName);

                    var dest = Path.Combine(target, entry.FullName.Replace('/', Path.DirectorySeparatorChar));
                    if (!FileSupport.IsInside(target, dest))
                        return CapabilityResult.Fail("BACKUP_BAD_ARCHIVE", "备份含越界条目：" + entry.FullName);

                    Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                    entry.ExtractToFile(dest, overwrite: true);
                    count++;
                }

                written.Add(target);
                return CapabilityResult.Success("已回滚 " + count.ToString(CultureInfo.InvariantCulture)
                    + " 个文件到 " + target, written);
            }

            written.Add(target);
            return CapabilityResult.Success("已回滚实例 " + instanceId + " 到 "
                + Path.GetFileName(resolved), written);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return CapabilityResult.Fail("BACKUP_ROLLBACK_FAILED", "回滚失败：" + ex.Message);
        }
    }

    /// <summary>给实例打一份快照备份（与普通备份同源，但命名带 snapshot 前缀便于筛选）。</summary>
    private static CapabilityResult Snapshot(CapabilityContext context)
    {
        var instanceId = context.Get("instanceId").Trim();
        if (instanceId.Length == 0)
            instanceId = InstanceRegistry.Latest()?.InstanceId ?? "";
        if (instanceId.Length == 0)
            return CapabilityResult.Fail("BACKUP_INSTANCE_MISSING", "缺少实例 id");

        var name = context.Get("snapshotName").Trim();
        if (name.Length == 0)
            name = "snapshot";
        if (!BackupStore.Sanitize(name).Equals(name, StringComparison.OrdinalIgnoreCase)
            || name.Contains(' ') || name.Contains('/') || name.Contains('\\'))
            return CapabilityResult.Fail("BACKUP_BAD_NAME", "快照名不合法（只允许字母数字与 -_.）：" + name);

        var dir = InstanceRegistry.InstanceDirOf(instanceId);
        if (!Directory.Exists(dir))
            return CapabilityResult.Fail("BACKUP_INSTANCE_MISSING", "实例目录不存在：" + dir);

        var output = Path.Combine(Runtime.Root, "backups", name + "-" + Stamp() + ".zip");

        if (context.DryRun)
            return CapabilityResult.Planned("将给实例 " + instanceId + " 打快照 " + Path.GetFileName(output));

        try
        {
            var files = Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories).ToList();
            if (files.Count == 0)
                return CapabilityResult.Fail("BACKUP_EMPTY", "实例目录没有文件可备份");

            Directory.CreateDirectory(Path.GetDirectoryName(output)!);
            if (File.Exists(output))
                File.Delete(output);

            LogTarget.ZipFiles(files.Select(file => (file, Path.GetRelativePath(dir, file))), output);
            var size = new FileInfo(output).Length;

            return CapabilityResult.Success("已打快照 " + Path.GetFileName(output) + "（"
                + files.Count.ToString(CultureInfo.InvariantCulture) + " 个文件，"
                + BackupStore.Human(size) + "）", new[] { output });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return CapabilityResult.Fail("BACKUP_SNAPSHOT_FAILED", "打快照失败：" + ex.Message);
        }
    }

    private static string Stamp() => DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);

    private static string CsvField(string value)
        => value.Contains(',') || value.Contains('"') || value.Contains('\n')
            ? "\"" + value.Replace("\"", "\"\"", StringComparison.Ordinal) + "\""
            : value;
}
