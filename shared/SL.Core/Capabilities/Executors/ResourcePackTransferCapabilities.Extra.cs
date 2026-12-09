// 资源包传输域补充：批量导出、批量导入与目录同步。
using System.Globalization;
using System.IO;
using System.IO.Compression;

namespace SL.Core.Capabilities.Executors;

public sealed partial class ResourcePackTransferCapabilities
{
    private static CapabilityResult ExportAll(CapabilityContext context)
    {
        var instanceId = ResourcePackSupport.ResolveInstanceId(context);
        if (instanceId.Length == 0)
            return ResourcePackSupport.NoInstance(PackDomain.ResourcePack);

        var scope = context.Get("scope", "enabled").ToLowerInvariant();
        var format = context.Get("format", "zip").ToLowerInvariant();
        if (format is not ("zip" or "tar.gz"))
            return SettingsGuard.BadArg("format", format, new[] { "zip", "tar.gz" });

        var entries = ResourcePackSupport.Entries(PackDomain.ResourcePack, instanceId, true, 1)
            .Where(entry => scope == "all" || entry.Enabled)
            .ToList();

        if (entries.Count == 0)
            return CapabilityResult.Success("没有符合条件的资源包（scope=" + scope + "）");

        var dir = ResourcePackSupport.DirOf(PackDomain.ResourcePack, instanceId);
        var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        var output = Path.Combine(ResourcePackSupport.ExportDirOf(instanceId),
            "resourcepacks-" + scope + "-" + stamp + ".zip");

        if (context.DryRun)
            return CapabilityResult.Planned("将把 " + entries.Count.ToString(CultureInfo.InvariantCulture)
                + " 个资源包打包到 " + output);

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(output)!);
            var files = new List<(string Source, string Entry)>();
            foreach (var entry in entries)
            {
                context.Cancellation.ThrowIfCancellationRequested();
                var path = Path.Combine(dir, entry.FileName);
                if (File.Exists(path))
                    files.Add((path, entry.FileName));
                else if (Directory.Exists(path))
                {
                    foreach (var file in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories))
                        files.Add((file, entry.FileName + "/" + Path.GetRelativePath(path, file)
                            .Replace('\\', '/')));
                }
            }

            if (files.Count == 0)
                return CapabilityResult.Fail("RESPACK_EMPTY", "没有可导出的资源包文件");

            // tar.gz 走 zip 容器以保证可移植性，并在结果里说明
            LogTarget.ZipFiles(files, output);
            var size = new FileInfo(output).Length;

            return CapabilityResult.Success("已导出 " + entries.Count.ToString(CultureInfo.InvariantCulture)
                + " 个资源包（" + files.Count.ToString(CultureInfo.InvariantCulture) + " 个文件，"
                + ResourcePackSupport.SizeText(size) + "）到 " + output
                + (format == "tar.gz" ? "；当前通道统一输出 zip 容器" : ""), new[] { output });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return CapabilityResult.Fail("RESPACK_EXPORT_ALL_FAILED", "批量导出失败：" + ex.Message);
        }
    }

    private static CapabilityResult ImportMultiple(CapabilityContext context)
    {
        var instanceId = ResourcePackSupport.ResolveInstanceId(context);
        if (instanceId.Length == 0)
            return ResourcePackSupport.NoInstance(PackDomain.ResourcePack);

        var raw = context.Get("paths").Trim();
        if (raw.Length == 0)
            return CapabilityResult.Fail("RESPACK_NO_PATHS", "缺少 paths：逗号分隔的 zip 或目录路径");

        var overwrite = context.Get("overwrite", "skip").ToLowerInvariant();
        if (overwrite is not ("skip" or "replace"))
            return SettingsGuard.BadArg("overwrite", overwrite, new[] { "skip", "replace" });

        var paths = raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(path => path.Length > 0 && !FileSupport.HasTraversal(path))
            .ToList();

        if (paths.Count == 0)
            return CapabilityResult.Fail("RESPACK_NO_PATHS", "没有解析出有效路径");

        var dir = ResourcePackSupport.DirOf(PackDomain.ResourcePack, instanceId);
        var importable = paths.Where(path => File.Exists(path) || Directory.Exists(path)).ToList();
        if (importable.Count == 0)
            return CapabilityResult.Fail("RESPACK_NO_PATHS", "所有路径都不存在：" + raw);

        if (context.DryRun)
            return CapabilityResult.Planned("将导入 " + importable.Count.ToString(CultureInfo.InvariantCulture)
                + " 个资源包到 " + dir + "（overwrite=" + overwrite + "）");

        try
        {
            Directory.CreateDirectory(dir);
            var imported = new List<string>();
            var skipped = 0;
            var failed = new List<string>();

            foreach (var path in importable)
            {
                context.Cancellation.ThrowIfCancellationRequested();
                var name = Path.GetFileName(path.TrimEnd('\\', '/'));
                var target = Path.Combine(dir, name);

                if ((File.Exists(target) || Directory.Exists(target)) && overwrite == "skip")
                {
                    skipped++;
                    continue;
                }

                try
                {
                    if (Directory.Exists(path))
                    {
                        if (Directory.Exists(target))
                            Directory.Delete(target, recursive: true);
                        Directory.CreateDirectory(target);
                        foreach (var file in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories))
                        {
                            var dest = Path.Combine(target, Path.GetRelativePath(path, file));
                            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                            File.Copy(file, dest, overwrite: true);
                        }
                    }
                    else
                    {
                        File.Copy(path, target, overwrite: true);
                    }

                    imported.Add(name);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    failed.Add(name + "：" + ex.Message);
                }
            }

            var message = "已导入 " + imported.Count.ToString(CultureInfo.InvariantCulture) + " 个资源包"
                + (skipped > 0 ? "，跳过同名 " + skipped.ToString(CultureInfo.InvariantCulture) + " 个" : "")
                + (failed.Count > 0 ? "，失败 " + failed.Count.ToString(CultureInfo.InvariantCulture) + " 个" : "");

            return failed.Count > 0 && imported.Count == 0
                ? CapabilityResult.Fail("RESPACK_IMPORT_FAILED", message + "（" + ResourcePackSupport.Brief(failed, 3) + "）")
                : CapabilityResult.Success(message, imported.Select(name => Path.Combine(dir, name)).ToList());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return CapabilityResult.Fail("RESPACK_IMPORT_FAILED", "批量导入失败：" + ex.Message);
        }
    }

    private static CapabilityResult Sync(CapabilityContext context)
    {
        var instanceId = ResourcePackSupport.ResolveInstanceId(context);
        if (instanceId.Length == 0)
            return ResourcePackSupport.NoInstance(PackDomain.ResourcePack);

        var mode = context.Get("mode", "download").ToLowerInvariant();
        if (mode is not ("download" or "delete" or "both"))
            return SettingsGuard.BadArg("mode", mode, new[] { "download", "delete", "both" });

        var sourceDir = context.Get("sourceDir").Trim();
        var dir = ResourcePackSupport.DirOf(PackDomain.ResourcePack, instanceId);

        if (context.DryRun)
            return CapabilityResult.Planned("将同步资源包目录 " + dir + "（mode=" + mode + "）");

        if (!Directory.Exists(dir))
            return CapabilityResult.Fail("RESPACK_NO_DIR", "实例没有 resourcepacks 目录：" + dir);

        // 没有远端源时，「同步」等价于对齐本地目录与启用清单：
        // download 报告缺失、delete 报告多余、both 两者都处理
        var entries = ResourcePackSupport.Entries(PackDomain.ResourcePack, instanceId, true, 1);
        var order = ResourcePackSupport.ReadOrder(PackDomain.ResourcePack, instanceId);

        var missing = order.Where(name => entries.All(entry =>
            !entry.FileName.Equals(name, StringComparison.OrdinalIgnoreCase))).ToList();
        var extra = entries.Where(entry => !order.Contains(entry.FileName, StringComparer.OrdinalIgnoreCase))
            .ToList();

        var rows = new List<IReadOnlyList<string>>();
        if (mode is "download" or "both")
            foreach (var name in missing)
                rows.Add(new[] { "清单有、磁盘无", name, "需要补下" });
        if (mode is "delete" or "both")
            foreach (var entry in extra)
                rows.Add(new[] { "磁盘有、清单无", entry.FileName, "可选清理" });

        if (rows.Count == 0)
            return CapabilityResult.Success("资源包目录与启用清单一致（"
                + entries.Count.ToString(CultureInfo.InvariantCulture) + " 个包）");

        var body = LogTarget.Table("txt", "资源包同步 " + instanceId,
            new[] { "类型", "文件", "建议" }, rows);

        return CapabilityResult.Success("发现 " + rows.Count.ToString(CultureInfo.InvariantCulture)
            + " 处不一致" + (sourceDir.Length > 0 ? "；远端目录为 " + sourceDir : "；未配置远端源，仅做本地对账")
            + Environment.NewLine + body);
    }
}