// SalmonLauncher (SL) — a Minecraft Java edition launcher
// Copyright (C) 2026 Hugo Mou
//
// This program is free software: you can redistribute it and/or modify it under
// the terms of the GNU General Public License as published by the Free Software
// Foundation, either version 3 of the License, or (at your option) any later version.
//
// This program is distributed in the hope that it will be useful, but WITHOUT ANY
// WARRANTY; without even the implied warranty of MERCHANTABILITY or FITNESS FOR A
// PARTICULAR PURPOSE. See the GNU General Public License for more details.
//
// You should have received a copy of the GNU General Public License along with
// this program. If not, see <https://www.gnu.org/licenses/>.
//
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using SL.Core.Instances;

namespace SL.Core.Capabilities.Executors;

/// <summary>
/// 实例存储执行器：占用统计、缓存清理、整实例迁移、归档与还原、存档备份、
/// session.lock 与进程探测、健康检查。全部返回 <see cref="CapabilityResult"/>，异常自己吞掉。
/// </summary>
public sealed class InstanceStorageCapabilities : IExecutor
{
    /// <inheritdoc />
    public string Group => "instances";

    /// <inheritdoc />
    public IEnumerable<CapabilityDescriptor> Describe()
    {
        yield return new CapabilityDescriptor(
            "inst.archive",
            Group,
            "归档实例",
            "把实例目录打包成归档文件，默认放在数据目录的 backups/instances 下。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("instanceId", true, "实例 id"),
                CapabilityParam.Bool("compress", true, "压缩内容（关闭则只打包不压缩）"),
                CapabilityParam.Choice("archiveFormat", new[] { "zip", "7z" }, "zip", "归档格式（7z 需要本机 7-Zip）"),
                CapabilityParam.Bool("includeSaves", true, "包含 saves 存档目录"),
                CapabilityParam.Choice("location", new[] { "data", "adjacent" }, "data", "归档落在数据目录或实例旁"),
            });

        yield return new CapabilityDescriptor(
            "inst.unarchive",
            Group,
            "取消归档",
            "把归档文件解回实例目录，条目路径会做越界校验。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("instanceId", true, "实例 id"),
                CapabilityParam.Text("archivePath", true, "归档文件路径"),
                CapabilityParam.Bool("overwrite", false, "覆盖已存在的同名文件"),
                CapabilityParam.Bool("deleteArchiveAfter", false, "解压成功后删除归档文件"),
                CapabilityParam.Choice("target", new[] { "instance", "mods", "saves" }, "instance", "解压到哪个目录"),
            });

        yield return new CapabilityDescriptor(
            "inst.diskUsage",
            Group,
            "统计磁盘占用",
            "按范围统计实例占用体积，返回可直接显示的字符串。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("instanceId", true, "实例 id"),
                CapabilityParam.Choice("scope", new[] { "instance", "mods", "saves", "config", "logs", "all" }, "instance", "统计范围"),
                CapabilityParam.Bool("humanReadable", true, "输出易读单位（关闭则输出字节数）"),
            });

        yield return new CapabilityDescriptor(
            "inst.clearCache",
            Group,
            "清理实例缓存",
            "删除实例内的日志、崩溃报告、临时目录与旧备份，返回释放体积。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("instanceId", true, "实例 id"),
                CapabilityParam.Bool("clearLogs", true, "清理 logs"),
                CapabilityParam.Bool("clearCrashReports", true, "清理 crash-reports"),
                CapabilityParam.Bool("clearTmp", true, "清理 tmp"),
                CapabilityParam.Bool("clearBackups", false, "清理 backups（会连同存档备份一起删掉）"),
            });

        yield return new CapabilityDescriptor(
            "inst.migrate",
            Group,
            "迁移实例目录",
            "把实例复制或移动到外部根目录，移动模式会清空原目录。",
            CapabilityRisk.Destructive,
            new[]
            {
                CapabilityParam.Text("instanceId", true, "实例 id"),
                CapabilityParam.Text("targetRoot", true, "目标根目录"),
                CapabilityParam.Choice("mode", new[] { "copy", "move" }, "copy", "复制或移动"),
                CapabilityParam.Choice("scope", new[] { "whole", "data-only" }, "whole", "整实例或只带数据目录"),
                CapabilityParam.Bool("includeBackups", false, "带上 backups 目录"),
                CapabilityParam.Bool("overwriteExisting", false, "目标已存在时覆盖"),
            });

        yield return new CapabilityDescriptor(
            "inst.backupSaves",
            Group,
            "备份存档",
            "为实例存档打一份 zip 备份，并按保留份数裁剪旧备份。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("instanceId", true, "实例 id"),
                CapabilityParam.Choice("retention", new[] { "keep-3", "keep-5", "keep-10" }, "keep-10", "最多保留几份备份"),
                CapabilityParam.Bool("failIfEmpty", true, "没有存档时按失败返回"),
            });

        yield return new CapabilityDescriptor(
            "inst.sessionLockCheck",
            Group,
            "检测实例占用",
            "检查 session.lock 与 Java 进程；发现占用返回 INST_LOCKED。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("instanceId", true, "实例 id"),
                CapabilityParam.Choice("depth", new[] { "shallow", "deep" }, "deep", "是否连存档目录一起查"),
                CapabilityParam.Bool("reportProcesses", true, "统计本机 Java 进程"),
            });

        yield return new CapabilityDescriptor(
            "inst.healthCheck",
            Group,
            "实例健康检查",
            "复用实例自检规则并附带模组数量与磁盘信息，发现错误级问题时按失败返回。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("instanceId", true, "实例 id"),
                CapabilityParam.Bool("includeMods", true, "附带模组统计"),
                CapabilityParam.Bool("includeDisk", true, "附带磁盘信息"),
                CapabilityParam.Choice("verbosity", new[] { "brief", "full" }, "full", "简要或完整输出"),
            });
    }

    /// <inheritdoc />
    public Task<CapabilityResult> ExecuteAsync(CapabilityContext context)
    {
        var id = context.CapabilityId.ToLowerInvariant();
        try
        {
            return id switch
            {
                "inst.archive" => Task.FromResult(Archive(context)),
                "inst.unarchive" => Task.FromResult(Unarchive(context)),
                "inst.diskusage" => Task.FromResult(DiskUsage(context)),
                "inst.clearcache" => Task.FromResult(ClearCache(context)),
                "inst.migrate" => Task.FromResult(Migrate(context)),
                "inst.backupsaves" => Task.FromResult(BackupSaves(context)),
                "inst.sessionlockcheck" => Task.FromResult(SessionLockCheck(context)),
                "inst.healthcheck" => Task.FromResult(HealthCheck(context)),
                _ => Task.FromResult(CapabilityResult.Fail("CAP_UNSUPPORTED", "未实现：" + context.CapabilityId)),
            };
        }
        catch (Exception ex)
        {
            return Task.FromResult(CapabilityResult.Fail("CAP_EXCEPTION", ex.Message));
        }
    }

    // ------------------------------------------------------------ 归档

    private static CapabilityResult Archive(CapabilityContext context)
    {
        var instanceId = context.Get("instanceId");
        if (instanceId.Length == 0)
            return CapabilityResult.Fail("INST_NO_SOURCE", "缺少实例 id");

        var instanceDir = InstanceProfileStore.InstanceDirOf(instanceId);
        if (!Directory.Exists(instanceDir))
            return CapabilityResult.Fail("INST_NOT_FOUND", "实例不存在：" + instanceId);

        var format = context.Get("archiveFormat", "zip").ToLowerInvariant();
        var compress = context.GetBool("compress", true);
        var includeSaves = context.GetBool("includeSaves", true);
        var location = context.Get("location", "data");

        var outputDir = string.Equals(location, "adjacent", StringComparison.OrdinalIgnoreCase)
            ? Path.GetDirectoryName(instanceDir) ?? Boot.Runtime.Root
            : Path.Combine(Boot.Runtime.Root, "backups", "instances");

        // 先探测 7-Zip：没装就老实退回 zip，绝不把 zip 数据写成 .7z 后缀。
        var sevenZip = format == "7z" ? Find7Zip() : null;
        var use7z = sevenZip is not null;
        var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        var extension = use7z ? ".7z" : ".zip";
        var target = Path.Combine(outputDir, instanceId + "-" + stamp + extension);

        if (context.DryRun)
        {
            var planned = "将把实例 " + instanceId + " 归档为 " + target;
            if (format == "7z" && !use7z)
                planned += "（本机未找到 7-Zip，改用 zip）";
            return CapabilityResult.Planned(planned);
        }

        try
        {
            Directory.CreateDirectory(outputDir);

            if (use7z)
            {
                var arguments = new List<string> { "a", "-t7z", target, Path.Combine(instanceDir, "*") };
                if (!includeSaves)
                    arguments.Add("-xr!saves");

                var code = RunTool(sevenZip!, arguments, context.Cancellation);
                if (code != 0)
                    return CapabilityResult.Fail("INST_ARCHIVE_FAILED", "7-Zip 返回码 " + code.ToString(CultureInfo.InvariantCulture));
            }
            else
            {
                var count = WriteZip(instanceDir, target, compress, includeSaves, context.Cancellation);
                if (context.Cancellation.IsCancellationRequested)
                    return CapabilityResult.Fail("CAP_CANCELLED", "操作已取消");

                var fallbackNote = format == "7z" ? "；本机未找到 7-Zip，已回退为 zip" : "";
                return CapabilityResult.Success(
                    "已归档 " + Path.GetFileName(target) + "（" + count + " 个文件、" + InstanceFiles.Human(new FileInfo(target).Length) + fallbackNote + "）",
                    new[] { target });
            }

            var size = new FileInfo(target).Length;
            return CapabilityResult.Success(
                "已归档 " + Path.GetFileName(target) + "（" + InstanceFiles.Human(size) + "）",
                new[] { target });
        }
        catch (Exception ex)
        {
            try
            {
                if (File.Exists(target))
                    File.Delete(target);
            }
            catch (IOException)
            {
                // 清理半成品失败不影响错误上报。
            }

            return CapabilityResult.Fail("INST_ARCHIVE_FAILED", ex.Message);
        }
    }

    private static int WriteZip(string sourceDir, string zipPath, bool compress, bool includeSaves, CancellationToken cancellation)
    {
        var level = compress ? CompressionLevel.Optimal : CompressionLevel.NoCompression;
        var count = 0;

        using var zip = new ZipArchive(File.Create(zipPath), ZipArchiveMode.Create);
        foreach (var file in Directory.EnumerateFiles(sourceDir, "*", SearchOption.AllDirectories))
        {
            cancellation.ThrowIfCancellationRequested();

            var relative = Path.GetRelativePath(sourceDir, file).Replace('\\', '/');
            if (!includeSaves && relative.StartsWith("saves/", StringComparison.OrdinalIgnoreCase))
                continue;

            try
            {
                zip.CreateEntryFromFile(file, relative, level);
                count++;
            }
            catch (IOException)
            {
                // 被占用的文件跳过，不让整次归档失败。
            }
            catch (UnauthorizedAccessException)
            {
            }
        }

        return count;
    }

    // ------------------------------------------------------------ 取消归档

    private static CapabilityResult Unarchive(CapabilityContext context)
    {
        var instanceId = context.Get("instanceId");
        var archivePath = context.Get("archivePath");

        if (instanceId.Length == 0)
            return CapabilityResult.Fail("INST_NO_SOURCE", "缺少实例 id");
        if (archivePath.Length == 0)
            return CapabilityResult.Fail("INST_NO_ARCHIVE", "缺少归档文件路径");
        if (!File.Exists(archivePath))
            return CapabilityResult.Fail("INST_NO_ARCHIVE", "归档文件不存在：" + archivePath);

        var instanceDir = InstanceProfileStore.InstanceDirOf(instanceId);
        if (!Directory.Exists(instanceDir))
            return CapabilityResult.Fail("INST_NOT_FOUND", "实例不存在：" + instanceId);

        var target = context.Get("target", "instance");
        var targetDir = InstanceFiles.Resolve(instanceDir, target);
        if (targetDir is null)
            return CapabilityResult.Fail("INST_BAD_TARGET", "未知的解压目标：" + target);

        var overwrite = context.GetBool("overwrite", false);
        var extension = Path.GetExtension(archivePath).ToLowerInvariant();
        if (extension is not (".zip" or ".7z"))
            return CapabilityResult.Fail("INST_ARCHIVE_FORMAT", "只支持 zip 与 7z 归档");

        if (context.DryRun)
            return CapabilityResult.Planned("将把 " + Path.GetFileName(archivePath) + " 解开到 " + targetDir + "（overwrite=" + overwrite + "）");

        try
        {
            Directory.CreateDirectory(targetDir);

            if (extension == ".7z")
            {
                var sevenZip = Find7Zip();
                if (sevenZip is null)
                    return CapabilityResult.Fail("INST_NO_7Z", "打开 7z 需要本机安装 7-Zip（未找到 7z.exe）");

                var code = RunTool(sevenZip, new List<string> { "x", archivePath, "-o" + targetDir, overwrite ? "-y" : "-aos" }, context.Cancellation);
                if (code != 0)
                    return CapabilityResult.Fail("INST_UNARCHIVE_FAILED", "7-Zip 返回码 " + code.ToString(CultureInfo.InvariantCulture));
            }
            else
            {
                var (extracted, skipped) = ExtractZip(archivePath, targetDir, overwrite);
                if (extracted == 0 && skipped == 0)
                    return CapabilityResult.Fail("INST_UNARCHIVE_EMPTY", "归档里没有可解出的文件");

                if (context.GetBool("deleteArchiveAfter", false))
                    TryDelete(archivePath);

                return CapabilityResult.Success(
                    "已解出 " + extracted + " 个文件到 " + targetDir + (skipped > 0 ? "，跳过 " + skipped + " 个已存在文件" : ""),
                    new[] { targetDir });
            }

            if (context.GetBool("deleteArchiveAfter", false))
                TryDelete(archivePath);

            return CapabilityResult.Success("已解压到 " + targetDir, new[] { targetDir });
        }
        catch (Exception ex)
        {
            return CapabilityResult.Fail("INST_UNARCHIVE_FAILED", ex.Message);
        }
    }

    private static (int Extracted, int Skipped) ExtractZip(string archivePath, string targetDir, bool overwrite)
    {
        var extracted = 0;
        var skipped = 0;
        var root = Path.GetFullPath(targetDir);

        using var zip = ZipFile.OpenRead(archivePath);
        foreach (var entry in zip.Entries)
        {
            var destination = SafeJoin(root, entry.FullName);
            if (destination is null)
                continue;

            if (string.IsNullOrEmpty(entry.Name))
            {
                Directory.CreateDirectory(destination);
                continue;
            }

            if (!overwrite && File.Exists(destination))
            {
                skipped++;
                continue;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            entry.ExtractToFile(destination, overwrite);
            extracted++;
        }

        return (extracted, skipped);
    }

    /// <summary>把归档条目拼到根目录下，越界（zip slip）返回 null。</summary>
    private static string? SafeJoin(string root, string entryName)
    {
        var trimmed = entryName.Trim();
        if (trimmed.Length == 0)
            return null;

        var candidate = Path.GetFullPath(Path.Combine(root, trimmed.Replace('/', Path.DirectorySeparatorChar)));
        var prefix = root.EndsWith(Path.DirectorySeparatorChar) ? root : root + Path.DirectorySeparatorChar;
        return candidate.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ? candidate : null;
    }

    // ------------------------------------------------------------ 占用统计

    private static CapabilityResult DiskUsage(CapabilityContext context)
    {
        var instanceId = context.Get("instanceId");
        if (instanceId.Length == 0)
            return CapabilityResult.Fail("INST_NO_SOURCE", "缺少实例 id");

        var instanceDir = InstanceProfileStore.InstanceDirOf(instanceId);
        if (!Directory.Exists(instanceDir))
            return CapabilityResult.Fail("INST_NOT_FOUND", "实例不存在：" + instanceId);

        var scope = context.Get("scope", "instance").ToLowerInvariant();
        var human = context.GetBool("humanReadable", true);

        if (context.DryRun)
            return CapabilityResult.Planned("将统计实例 " + instanceId + " 的磁盘占用（scope=" + scope + "）");

        string Format(long bytes) => human
            ? InstanceFiles.Human(bytes)
            : bytes.ToString(CultureInfo.InvariantCulture) + " 字节";

        if (scope == "all")
        {
            var parts = new List<string>();
            var total = InstanceFiles.DirectorySize(instanceDir);
            foreach (var part in new[] { "mods", "saves", "config", "logs", "backups" })
            {
                var size = InstanceFiles.DirectorySize(Path.Combine(instanceDir, part));
                if (size > 0)
                    parts.Add(part + " " + Format(size));
            }

            return CapabilityResult.Success(
                "实例 " + instanceId + " 共 " + Format(total) + (parts.Count > 0 ? "（" + string.Join("、", parts) + "）" : ""));
        }

        var path = InstanceFiles.Resolve(instanceDir, scope);
        if (path is null)
            return CapabilityResult.Fail("INST_BAD_SCOPE", "未知的统计范围：" + scope);

        var bytes = InstanceFiles.DirectorySize(path);
        return CapabilityResult.Success("实例 " + instanceId + " 的 " + scope + " 占用 " + Format(bytes));
    }

    // ------------------------------------------------------------ 清理缓存

    private static CapabilityResult ClearCache(CapabilityContext context)
    {
        var instanceId = context.Get("instanceId");
        if (instanceId.Length == 0)
            return CapabilityResult.Fail("INST_NO_SOURCE", "缺少实例 id");

        var instanceDir = InstanceProfileStore.InstanceDirOf(instanceId);
        if (!Directory.Exists(instanceDir))
            return CapabilityResult.Fail("INST_NOT_FOUND", "实例不存在：" + instanceId);

        var targets = new List<(string Name, string Path)>();
        if (context.GetBool("clearLogs", true))
            targets.Add(("logs", Path.Combine(instanceDir, "logs")));
        if (context.GetBool("clearCrashReports", true))
            targets.Add(("crash-reports", Path.Combine(instanceDir, "crash-reports")));
        if (context.GetBool("clearTmp", true))
            targets.Add(("tmp", Path.Combine(instanceDir, "tmp")));
        if (context.GetBool("clearBackups", false))
            targets.Add(("backups", Path.Combine(instanceDir, "backups")));

        if (targets.Count == 0)
            return CapabilityResult.Fail("INST_NO_TARGET", "没有勾选任何要清理的目录");

        if (InstanceSessionLock.IsBusy(instanceDir, deep: true, out var busyDetail))
            return CapabilityResult.Fail("INST_LOCKED", "实例疑似正在运行，先关闭游戏：" + busyDetail);

        if (context.DryRun)
            return CapabilityResult.Planned("将清理 " + string.Join("、", targets.Select(t => t.Name)));

        var freed = 0L;
        var done = new List<string>();

        try
        {
            foreach (var (name, path) in targets)
            {
                if (!Directory.Exists(path))
                    continue;

                freed += InstanceFiles.DeleteTree(path);
                done.Add(name);
            }
        }
        catch (Exception ex)
        {
            return CapabilityResult.Fail("INST_CLEAR_FAILED", ex.Message);
        }

        if (done.Count == 0)
            return CapabilityResult.Success("没有需要清理的内容");

        return CapabilityResult.Success(
            "已清理 " + done.Count + " 项（" + string.Join("、", done) + "），释放 " + InstanceFiles.Human(freed));
    }

    // ------------------------------------------------------------ 迁移

    private static CapabilityResult Migrate(CapabilityContext context)
    {
        var instanceId = context.Get("instanceId");
        var targetRoot = context.Get("targetRoot").Trim();

        if (instanceId.Length == 0)
            return CapabilityResult.Fail("INST_NO_SOURCE", "缺少实例 id");
        if (targetRoot.Length == 0)
            return CapabilityResult.Fail("INST_NO_TARGET_ROOT", "缺少目标根目录");

        var instanceDir = InstanceProfileStore.InstanceDirOf(instanceId);
        if (!Directory.Exists(instanceDir))
            return CapabilityResult.Fail("INST_NOT_FOUND", "实例不存在：" + instanceId);

        string fullRoot;
        try
        {
            fullRoot = Path.GetFullPath(targetRoot);
        }
        catch (Exception ex)
        {
            return CapabilityResult.Fail("INST_BAD_TARGET_ROOT", "目标根目录无效：" + ex.Message);
        }

        var instanceFull = Path.GetFullPath(instanceDir);
        if (fullRoot.StartsWith(instanceFull + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            return CapabilityResult.Fail("INST_TARGET_INSIDE", "目标目录不能放在实例内部");

        if (InstanceSessionLock.IsBusy(instanceDir, deep: false, out var busyDetail))
            return CapabilityResult.Fail("INST_LOCKED", "实例疑似正在运行，先关闭游戏：" + busyDetail);

        var targetDir = Path.Combine(fullRoot, instanceId);
        var overwrite = context.GetBool("overwriteExisting", false);
        if (Directory.Exists(targetDir) && !overwrite)
            return CapabilityResult.Fail("INST_MIGRATE_EXISTS", "目标实例目录已存在：" + targetDir);

        var mode = context.Get("mode", "copy").ToLowerInvariant();
        var scope = context.Get("scope", "whole").ToLowerInvariant();
        var includeBackups = context.GetBool("includeBackups", false);

        if (context.DryRun)
            return CapabilityResult.Planned("将把实例 " + instanceId + " " + (mode == "move" ? "移动到 " : "复制到 ") + targetDir);

        try
        {
            Directory.CreateDirectory(targetDir);

            var entries = new List<string>();
            if (scope == "whole")
            {
                foreach (var path in Directory.EnumerateFileSystemEntries(instanceDir))
                {
                    var name = Path.GetFileName(path);
                    if (name.Length > 0)
                        entries.Add(name);
                }
            }
            else
            {
                entries.AddRange(new[] { "mods", "saves", "config", "options.txt", "servers.dat" });
            }

            var copied = new List<string>();
            foreach (var entry in entries)
            {
                if (!includeBackups && string.Equals(entry, "backups", StringComparison.OrdinalIgnoreCase))
                    continue;

                var source = Path.Combine(instanceDir, entry);
                var destination = Path.Combine(targetDir, entry);

                if (Directory.Exists(source))
                {
                    CopyTree(source, destination);
                    copied.Add(entry);
                }
                else if (File.Exists(source))
                {
                    File.Copy(source, destination, overwrite: true);
                    copied.Add(entry);
                }
            }

            if (copied.Count == 0)
                return CapabilityResult.Fail("INST_MIGRATE_EMPTY", "没有可迁移的内容");

            if (mode == "move")
            {
                if (scope == "whole")
                {
                    Directory.Delete(instanceDir, recursive: true);
                }
                else
                {
                    foreach (var entry in copied)
                    {
                        var source = Path.Combine(instanceDir, entry);
                        if (Directory.Exists(source))
                            Directory.Delete(source, recursive: true);
                        else if (File.Exists(source))
                            File.Delete(source);
                    }
                }
            }

            var tail = mode == "move" ? "，原目录已清空" : "";
            return CapabilityResult.Success(
                "已迁移 " + copied.Count + " 项到 " + targetDir + tail,
                new[] { targetDir });
        }
        catch (Exception ex)
        {
            return CapabilityResult.Fail("INST_MIGRATE_FAILED", ex.Message);
        }
    }

    private static void CopyTree(string source, string target)
    {
        Directory.CreateDirectory(target);
        foreach (var dir in Directory.EnumerateDirectories(source, "*", SearchOption.AllDirectories))
            Directory.CreateDirectory(dir.Replace(source, target, StringComparison.Ordinal));
        foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            var destination = file.Replace(source, target, StringComparison.Ordinal);
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            File.Copy(file, destination, overwrite: true);
        }
    }

    // ------------------------------------------------------------ 存档备份

    private static CapabilityResult BackupSaves(CapabilityContext context)
    {
        var instanceId = context.Get("instanceId");
        if (instanceId.Length == 0)
            return CapabilityResult.Fail("INST_NO_SOURCE", "缺少实例 id");

        var instanceDir = InstanceProfileStore.InstanceDirOf(instanceId);
        if (!Directory.Exists(instanceDir))
            return CapabilityResult.Fail("INST_NOT_FOUND", "实例不存在：" + instanceId);

        var retention = context.Get("retention", "keep-10");
        var keep = retention switch
        {
            "keep-3" => 3,
            "keep-5" => 5,
            _ => 10,
        };

        if (context.DryRun)
            return CapabilityResult.Planned("将为实例 " + instanceId + " 备份存档（保留 " + keep + " 份）");

        try
        {
            var zip = InstanceRegistry.BackupSaves(instanceId, context.Cancellation);
            if (zip is null)
            {
                return context.GetBool("failIfEmpty", true)
                    ? CapabilityResult.Fail("INST_NO_SAVES", "实例没有存档，未生成备份")
                    : CapabilityResult.Success("实例没有存档，已跳过备份");
            }

            var pruned = PruneBackups(Path.Combine(instanceDir, "backups"), keep);

            return CapabilityResult.Success(
                "已备份到 " + Path.GetFileName(zip) + (pruned > 0 ? "，清理 " + pruned + " 份旧备份" : ""),
                new[] { zip });
        }
        catch (Exception ex)
        {
            return CapabilityResult.Fail("INST_BACKUP_FAILED", ex.Message);
        }
    }

    private static int PruneBackups(string backupDir, int keep)
    {
        if (keep <= 0 || !Directory.Exists(backupDir))
            return 0;

        var stale = Directory.EnumerateFiles(backupDir, "saves-*.zip")
            .Select(p => new FileInfo(p))
            .OrderByDescending(f => f.LastWriteTime)
            .Skip(keep)
            .ToList();

        var removed = 0;
        foreach (var file in stale)
        {
            try
            {
                file.Delete();
                removed++;
            }
            catch (IOException)
            {
                // 单个文件删不掉不影响其余备份。
            }
        }

        return removed;
    }

    // ------------------------------------------------------------ 占用检测

    private static CapabilityResult SessionLockCheck(CapabilityContext context)
    {
        var instanceId = context.Get("instanceId");
        if (instanceId.Length == 0)
            return CapabilityResult.Fail("INST_NO_SOURCE", "缺少实例 id");

        var instanceDir = InstanceProfileStore.InstanceDirOf(instanceId);
        if (!Directory.Exists(instanceDir))
            return CapabilityResult.Fail("INST_NOT_FOUND", "实例不存在：" + instanceId);

        var deep = string.Equals(context.Get("depth", "deep"), "deep", StringComparison.OrdinalIgnoreCase);
        if (context.DryRun)
            return CapabilityResult.Planned("将检查实例 " + instanceId + " 的 session.lock 与 Java 进程");

        var locks = InstanceSessionLock.Find(instanceDir, deep);
        var java = context.GetBool("reportProcesses", true) ? InstanceSessionLock.CountJavaProcesses() : -1;

        var parts = new List<string>();
        parts.Add(locks.Count == 0
            ? "session.lock：未发现"
            : "session.lock：" + string.Join("、", locks.Select(Path.GetFileName)) + "（" + InstanceSessionLock.Describe(locks[0]) + "）");
        if (java >= 0)
            parts.Add("Java 进程：" + java + " 个");

        var detail = string.Join("；", parts);
        var busy = InstanceSessionLock.IsBusy(instanceDir, deep, out var busyDetail);

        if (busy)
            return CapabilityResult.Fail("INST_LOCKED", "实例可能正在运行：" + busyDetail + "（" + detail + "）");

        return CapabilityResult.Success("实例空闲（" + detail + "）");
    }

    // ------------------------------------------------------------ 健康检查

    private static CapabilityResult HealthCheck(CapabilityContext context)
    {
        var instanceId = context.Get("instanceId");
        if (instanceId.Length == 0)
            return CapabilityResult.Fail("INST_NO_SOURCE", "缺少实例 id");

        var instanceDir = InstanceProfileStore.InstanceDirOf(instanceId);
        if (!Directory.Exists(instanceDir))
            return CapabilityResult.Fail("INST_NOT_FOUND", "实例不存在：" + instanceId);

        var verbose = !string.Equals(context.Get("verbosity", "full"), "brief", StringComparison.OrdinalIgnoreCase);
        var includeMods = context.GetBool("includeMods", true);
        var includeDisk = context.GetBool("includeDisk", true);

        if (context.DryRun)
            return CapabilityResult.Planned("将检查实例 " + instanceId + " 的健康状态");

        var findings = InstanceRegistry.CheckHealth(instanceId);
        var errors = findings.Count(f => f.Level == HealthLevel.Error);
        var warnings = findings.Count(f => f.Level == HealthLevel.Warning);

        var lines = new List<string>();
        if (verbose)
        {
            foreach (var finding in findings)
                lines.Add("[" + LevelName(finding.Level) + "] " + finding.Title + "：" + finding.Detail + "（处理：" + finding.Remedy + "）");
        }
        else
        {
            lines.Add(errors + " 个错误 / " + warnings + " 个警告");
        }

        if (includeMods)
        {
            var mods = InstanceRegistry.ListMods(instanceId);
            var enabled = mods.Count(m => m.Enabled);
            lines.Add("模组 " + mods.Count + " 个（启用 " + enabled + "，停用 " + (mods.Count - enabled) + "）");
        }

        if (includeDisk)
        {
            var size = InstanceFiles.DirectorySize(instanceDir);
            var free = "";
            var root = Path.GetPathRoot(Path.GetFullPath(instanceDir));
            if (!string.IsNullOrEmpty(root))
            {
                try
                {
                    var drive = new DriveInfo(root);
                    if (drive.IsReady)
                        free = "，所在磁盘剩余 " + InstanceFiles.Human(drive.AvailableFreeSpace);
                }
                catch (IOException)
                {
                }
                catch (ArgumentException)
                {
                }
            }

            lines.Add("实例占用 " + InstanceFiles.Human(size) + free);
        }

        var summary = string.Join(verbose ? Environment.NewLine : "；", lines);

        // 有错误级问题时按失败返回，便于界面标红与命令行脚本判断。
        return errors > 0
            ? CapabilityResult.Fail("INST_HEALTH_ERROR", "发现 " + errors + " 个错误" + Environment.NewLine + summary)
            : CapabilityResult.Success("健康：" + summary);
    }

    private static string LevelName(HealthLevel level) => level switch
    {
        HealthLevel.Error => "错误",
        HealthLevel.Warning => "警告",
        _ => "提示",
    };

    // ------------------------------------------------------------ 外部工具

    private static string? Find7Zip()
    {
        var candidates = new List<string>();

        var path = Environment.GetEnvironmentVariable("PATH") ?? "";
        foreach (var dir in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            var trimmed = dir.Trim().Trim('"');
            if (trimmed.Length == 0)
                continue;
            candidates.Add(Path.Combine(trimmed, "7z.exe"));
        }

        candidates.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "7-Zip", "7z.exe"));
        candidates.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "7-Zip", "7z.exe"));

        foreach (var candidate in candidates)
        {
            try
            {
                if (File.Exists(candidate))
                    return candidate;
            }
            catch (IOException)
            {
            }
        }

        return null;
    }

    private static int RunTool(string exe, IReadOnlyList<string> arguments, CancellationToken cancellation)
    {
        var start = new ProcessStartInfo
        {
            FileName = exe,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var argument in arguments)
            start.ArgumentList.Add(argument);

        using var process = Process.Start(start);
        if (process is null)
            return -1;

        process.WaitForExit(120_000);
        cancellation.ThrowIfCancellationRequested();
        return process.HasExited ? process.ExitCode : -1;
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch (IOException)
        {
            // 删不掉归档文件不影响解压结果。
        }
    }
}

/// <summary>session.lock 与 Java 进程探测：清理、迁移前用它挡住“游戏还在跑”的操作。</summary>
internal static class InstanceSessionLock
{
    /// <summary>列出实例里的 session.lock 文件。</summary>
    public static IReadOnlyList<string> Find(string instanceDir, bool deep)
    {
        var found = new List<string>();
        var rootLock = Path.Combine(instanceDir, "session.lock");
        if (File.Exists(rootLock))
            found.Add(rootLock);

        if (!deep)
            return found;

        var saves = Path.Combine(instanceDir, "saves");
        if (!Directory.Exists(saves))
            return found;

        try
        {
            foreach (var world in Directory.EnumerateDirectories(saves))
            {
                var lockFile = Path.Combine(world, "session.lock");
                if (File.Exists(lockFile))
                    found.Add(lockFile);
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }

        return found;
    }

    /// <summary>
    /// 判断实例是否可能被占用：最近 10 分钟内改过的 session.lock，或本机存在 Java 进程。
    /// 崩溃留下的 session.lock 会过期，所以时间也一起看，避免把陈年锁当成“正在运行”。
    /// </summary>
    public static bool IsBusy(string instanceDir, bool deep, out string detail)
    {
        var locks = Find(instanceDir, deep);
        var fresh = locks
            .Select(p => new FileInfo(p))
            .Where(f => f.Exists && (DateTime.Now - f.LastWriteTime).TotalMinutes < 10)
            .OrderByDescending(f => f.LastWriteTime)
            .FirstOrDefault();

        var java = CountJavaProcesses();

        if (fresh is not null && java > 0)
        {
            detail = fresh.Name + " 最近写入于 " + fresh.LastWriteTime.ToString("HH:mm:ss", CultureInfo.InvariantCulture) + "，且有 " + java + " 个 Java 进程";
            return true;
        }

        if (locks.Count > 0 && java > 0)
        {
            detail = "存在 " + locks.Count + " 个 session.lock，且有 " + java + " 个 Java 进程";
            return true;
        }

        detail = "未发现活跃占用";
        return false;
    }

    /// <summary>本机 java/javaw 进程数量。</summary>
    public static int CountJavaProcesses()
    {
        var count = 0;
        Process[] processes;
        try
        {
            processes = Process.GetProcesses();
        }
        catch (Exception)
        {
            return 0;
        }

        foreach (var process in processes)
        {
            try
            {
                if (process.ProcessName.Contains("java", StringComparison.OrdinalIgnoreCase))
                    count++;
            }
            catch (Exception)
            {
                // 受保护进程拿不到名字，跳过。
            }
            finally
            {
                process.Dispose();
            }
        }

        return count;
    }

    /// <summary>一份人类可读的锁文件时间描述。</summary>
    public static string Describe(string lockPath)
    {
        try
        {
            return "最后写入 " + new FileInfo(lockPath).LastWriteTime.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
        }
        catch (IOException)
        {
            return "读取时间失败";
        }
    }
}
