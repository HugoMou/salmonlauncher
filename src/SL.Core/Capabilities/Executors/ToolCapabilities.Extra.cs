// 工具域的落地实现：文件管理、回收站、归档、磁盘统计、设置读写、实例数据导入导出、
// 计划任务、启动耗时、注册表自检与功能点清单。
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using SL.Core.Boot;
using SL.Core.Capabilities;
using SL.Core.Instances;
using SL.Core.Logging;
using SL.Core.Settings;

namespace SL.Core.Capabilities.Executors;

public sealed partial class ToolCapabilities
{
    /// <summary>回收站根目录。</summary>
    private static string TrashRoot => Path.Combine(Runtime.Root, "trash");

    /// <summary>实例计划任务落盘文件。</summary>
    private static string ScheduleFile => Path.Combine(Runtime.Root, "tools", "schedule.json");

    // ------------------------------------------------------------ 文件管理

    private static CapabilityResult FileManager(CapabilityContext context)
    {
        var operation = (context.Get("operation", "copy") ?? "copy").ToLowerInvariant();
        var source = context.Get("source").Trim();
        var target = context.Get("target").Trim();

        if (source.Length == 0)
            return CapabilityResult.Fail("TOOL_NO_SOURCE", "缺少 source：源路径");
        if (operation != "delete" && target.Length == 0)
            return CapabilityResult.Fail("TOOL_NO_TARGET", "缺少 target：目标路径");

        return operation switch
        {
            "copy" => CopyPath(context, source, target, "skip"),
            "move" => CopyPath(context, source, target, "move"),
            "delete" => DeletePath(context, source, force: false),
            "rename" => RenameOne(context, source, target),
            _ => SettingsGuard.BadArg("operation", operation, new[] { "copy", "move", "delete", "rename" }),
        };
    }

    private static CapabilityResult CopyDir(CapabilityContext context)
    {
        var source = context.Get("source").Trim();
        var target = context.Get("target").Trim();
        if (source.Length == 0 || target.Length == 0)
            return CapabilityResult.Fail("TOOL_NO_SOURCE", "需要 source 与 target");

        if (!Directory.Exists(ResolvePath(source)))
            return CapabilityResult.Fail("TOOL_NOT_FOUND", "源目录不存在：" + source);

        var overwrite = SettingsGuard.Canonical(context.Get("overwrite", "skip"),
            new[] { "skip", "replace" });
        if (!SettingsGuard.InOptions(overwrite, new[] { "skip", "replace" }))
            return SettingsGuard.BadArg("overwrite", overwrite, new[] { "skip", "replace" });

        return CopyPath(context, source, target, overwrite, forceDirectory: true);
    }

    private static CapabilityResult CopyPath(CapabilityContext context, string source, string target,
        string mode, bool forceDirectory = false)
    {
        var sourcePath = ResolvePath(source);
        var targetPath = ResolvePath(target);

        if (!File.Exists(sourcePath) && !Directory.Exists(sourcePath))
            return CapabilityResult.Fail("TOOL_NOT_FOUND", "源路径不存在：" + sourcePath);
        if (FileSupport.IsInside(sourcePath, targetPath))
            return CapabilityResult.Fail("TOOL_BAD_TARGET", "目标不能落在源之内");

        var isDir = Directory.Exists(sourcePath);
        if (forceDirectory && !isDir)
            return CapabilityResult.Fail("TOOL_NOT_DIR", "源不是目录：" + sourcePath);

        if (context.DryRun)
            return CapabilityResult.Planned("将" + (mode == "move" ? "移动 " : "复制 ")
                + sourcePath + " → " + targetPath);

        try
        {
            if (isDir)
            {
                CopyTree(sourcePath, targetPath, mode == "skip");
            }
            else
            {
                var dir = Path.GetDirectoryName(targetPath);
                if (!string.IsNullOrEmpty(dir))
                    Directory.CreateDirectory(dir);
                File.Copy(sourcePath, targetPath, overwrite: true);
            }

            if (mode == "move")
            {
                if (isDir)
                    Directory.Delete(sourcePath, recursive: true);
                else
                    File.Delete(sourcePath);
            }

            return CapabilityResult.Success((mode == "move" ? "已移动 " : "已复制 ") + targetPath,
                new[] { targetPath });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return CapabilityResult.Fail("TOOL_COPY_FAILED", "操作失败：" + ex.Message);
        }
    }

    private static CapabilityResult RenameOne(CapabilityContext context, string source, string newName)
    {
        var sourcePath = ResolvePath(source);
        if (!File.Exists(sourcePath) && !Directory.Exists(sourcePath))
            return CapabilityResult.Fail("TOOL_NOT_FOUND", "源路径不存在：" + sourcePath);

        var dir = Path.GetDirectoryName(sourcePath) ?? ".";
        var dest = Path.Combine(dir, Path.GetFileName(newName));

        if (context.DryRun)
            return CapabilityResult.Planned("将把 " + Path.GetFileName(sourcePath) + " 改名为 " + Path.GetFileName(dest));

        try
        {
            if (Directory.Exists(sourcePath))
                Directory.Move(sourcePath, dest);
            else
                File.Move(sourcePath, dest, overwrite: false);

            return CapabilityResult.Success("已改名：" + dest, new[] { dest });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return CapabilityResult.Fail("TOOL_RENAME_FAILED", "改名失败：" + ex.Message);
        }
    }

    private static CapabilityResult RenameFile(CapabilityContext context)
    {
        var pattern = context.Get("pattern").Trim();
        var replacement = context.Get("replacement").Trim();
        if (pattern.Length == 0)
            return CapabilityResult.Fail("TOOL_NO_PATTERN", "缺少 pattern：要查找的片段或正则");

        var instanceId = InstanceIdOf(context);
        var root = instanceId.Length > 0
            ? InstanceRegistry.InstanceDirOf(instanceId)
            : Runtime.Root;
        if (!Directory.Exists(root))
            return CapabilityResult.Fail("TOOL_NOT_FOUND", "目录不存在：" + root);

        var useRegex = pattern.StartsWith('^') || pattern.EndsWith('$') || pattern.Contains('(');
        if (useRegex && !LogSupport.IsValidRegex(pattern))
            return CapabilityResult.Fail("TOOL_BAD_REGEX", "正则表达式无效：" + pattern);

        var entries = FileSupport.ListLevel(root, context.Cancellation);
        var plans = new List<(string From, string To)>();
        foreach (var entry in entries)
        {
            var name = entry.Name;
            var next = useRegex
                ? Regex.Replace(name, pattern, replacement, RegexOptions.CultureInvariant, TimeSpan.FromSeconds(2))
                : name.Replace(pattern, replacement, StringComparison.OrdinalIgnoreCase);

            if (!string.Equals(name, next, StringComparison.Ordinal))
                plans.Add((entry.Path, Path.Combine(root, next)));
        }

        if (plans.Count == 0)
            return CapabilityResult.Success("没有文件名命中「" + pattern + "」");

        if (context.DryRun)
            return CapabilityResult.Planned("将重命名 " + plans.Count + " 个条目，例如 "
                + Path.GetFileName(plans[0].From) + " → " + Path.GetFileName(plans[0].To));

        var done = 0;
        foreach (var (from, to) in plans)
        {
            context.Cancellation.ThrowIfCancellationRequested();
            try
            {
                var safe = FileSupport.UniquePath(to);
                if (Directory.Exists(from))
                    Directory.Move(from, safe);
                else
                    File.Move(from, safe, overwrite: false);
                done++;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // 单个失败继续
            }
        }

        return CapabilityResult.Success("已重命名 " + done.ToString(CultureInfo.InvariantCulture) + " 个条目");
    }

    private static CapabilityResult DeleteFile(CapabilityContext context)
    {
        var filePath = context.Get("filePath").Trim();
        if (filePath.Length == 0)
            return CapabilityResult.Fail("TOOL_NO_PATH", "缺少 filePath：要删除的路径");

        return DeletePath(context, filePath, context.GetBool("force", false));
    }

    private static CapabilityResult DeletePath(CapabilityContext context, string raw, bool force)
    {
        var path = ResolvePath(raw);
        if (!File.Exists(path) && !Directory.Exists(path))
            return CapabilityResult.Fail("TOOL_NOT_FOUND", "路径不存在：" + path);

        var isDir = Directory.Exists(path);
        if (context.DryRun)
            return CapabilityResult.Planned("将" + (force ? "永久删除 " : "移入回收站 ") + path);

        try
        {
            if (!force)
            {
                var bucket = Path.Combine(TrashRoot, FileSupport.Stamp());
                Directory.CreateDirectory(bucket);
                var dest = FileSupport.UniquePath(Path.Combine(bucket,
                    Path.GetFileName(path.TrimEnd(Path.DirectorySeparatorChar))));

                if (isDir)
                    Directory.Move(path, dest);
                else
                    File.Move(path, dest);

                return CapabilityResult.Success("已移入回收站：" + dest, new[] { dest });
            }

            if (isDir)
                Directory.Delete(path, recursive: true);
            else
                File.Delete(path);

            return CapabilityResult.Success("已永久删除：" + path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return CapabilityResult.Fail("TOOL_DELETE_FAILED", "删除失败：" + ex.Message);
        }
    }

    private static CapabilityResult MoveToTrash(CapabilityContext context)
    {
        var filePath = context.Get("filePath").Trim();
        if (filePath.Length == 0)
            return CapabilityResult.Fail("TOOL_NO_PATH", "缺少 filePath：要移入回收站的路径");

        var includeConfig = context.GetBool("includeConfig", true);
        var path = ResolvePath(filePath);
        if (!File.Exists(path) && !Directory.Exists(path))
            return CapabilityResult.Fail("TOOL_NOT_FOUND", "路径不存在：" + path);

        if (context.DryRun)
            return CapabilityResult.Planned("将把 " + path + " 移入回收站"
                + (includeConfig ? "，并带上同名配置" : ""));

        try
        {
            var bucket = Path.Combine(TrashRoot, FileSupport.Stamp());
            Directory.CreateDirectory(bucket);

            var moved = new List<string>();
            var dest = FileSupport.UniquePath(Path.Combine(bucket, Path.GetFileName(path)));
            if (Directory.Exists(path))
                Directory.Move(path, dest);
            else
                File.Move(path, dest);
            moved.Add(dest);

            if (includeConfig)
            {
                var stem = Path.GetFileNameWithoutExtension(path);
                var configDir = FindConfigDir(Path.GetDirectoryName(path) ?? ".");
                if (configDir is not null)
                {
                    foreach (var config in Directory.EnumerateFiles(configDir, stem + "*.toml")
                                 .Concat(Directory.EnumerateFiles(configDir, stem + "*.json"))
                                 .Concat(Directory.EnumerateFiles(configDir, stem + "*.cfg"))
                                 .ToList())
                    {
                        var configDest = FileSupport.UniquePath(Path.Combine(bucket, Path.GetFileName(config)));
                        File.Move(config, configDest);
                        moved.Add(configDest);
                    }
                }
            }

            return CapabilityResult.Success("已移入回收站 " + moved.Count + " 项：" + bucket, moved);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return CapabilityResult.Fail("TOOL_TRASH_FAILED", "移入回收站失败：" + ex.Message);
        }
    }

    private static CapabilityResult RestoreFromTrash(CapabilityContext context)
    {
        var filePath = context.Get("filePath").Trim();
        if (filePath.Length == 0)
            return CapabilityResult.Fail("TOOL_NO_PATH", "缺少 filePath：回收站里的相对路径");

        if (!Directory.Exists(TrashRoot))
            return CapabilityResult.Fail("TOOL_TRASH_EMPTY", "回收站是空的：" + TrashRoot);

        var candidate = Path.Combine(TrashRoot, filePath);
        if (!File.Exists(candidate) && !Directory.Exists(candidate))
        {
            // 允许只给文件名：在最近一个桶里找
            candidate = Directory.EnumerateFiles(TrashRoot, filePath, SearchOption.AllDirectories).FirstOrDefault()
                        ?? Directory.EnumerateDirectories(TrashRoot, filePath, SearchOption.AllDirectories)
                            .FirstOrDefault()
                        ?? "";
            if (candidate.Length == 0)
                return CapabilityResult.Fail("TOOL_NOT_FOUND", "回收站里找不到：" + filePath);
        }

        var instanceId = InstanceIdOf(context);
        var destRoot = instanceId.Length > 0 ? InstanceRegistry.InstanceDirOf(instanceId) : Runtime.Root;
        var dest = FileSupport.UniquePath(Path.Combine(destRoot, Path.GetFileName(candidate)));

        if (context.DryRun)
            return CapabilityResult.Planned("将把 " + candidate + " 还原到 " + dest);

        try
        {
            if (Directory.Exists(candidate))
                Directory.Move(candidate, dest);
            else
                File.Move(candidate, dest);

            return CapabilityResult.Success("已还原到 " + dest, new[] { dest });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return CapabilityResult.Fail("TOOL_RESTORE_FAILED", "还原失败：" + ex.Message);
        }
    }

    private static CapabilityResult Archive(CapabilityContext context)
    {
        var source = context.Get("source").Trim();
        var output = context.Get("output").Trim();
        var format = SettingsGuard.Canonical(context.Get("format", "zip"), new[] { "zip", "tar.gz" });

        if (source.Length == 0 || output.Length == 0)
            return CapabilityResult.Fail("TOOL_NO_SOURCE", "需要 source 与 output");

        var sourcePath = ResolvePath(source);
        if (!File.Exists(sourcePath) && !Directory.Exists(sourcePath))
            return CapabilityResult.Fail("TOOL_NOT_FOUND", "源路径不存在：" + sourcePath);

        if (format != "zip")
            return CapabilityResult.Fail("TOOL_BAD_FORMAT", "当前只支持 zip 格式");

        var outputPath = ResolvePath(output);
        if (!outputPath.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            outputPath += ".zip";

        if (context.DryRun)
            return CapabilityResult.Planned("将把 " + sourcePath + " 压缩为 " + outputPath);

        try
        {
            var dir = Path.GetDirectoryName(outputPath);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);
            if (File.Exists(outputPath))
                File.Delete(outputPath);

            if (Directory.Exists(sourcePath))
            {
                ZipFile.CreateFromDirectory(sourcePath, outputPath, CompressionLevel.Optimal, false);
            }
            else
            {
                using var archive = ZipFile.Open(outputPath, ZipArchiveMode.Create);
                archive.CreateEntryFromFile(sourcePath, Path.GetFileName(sourcePath), CompressionLevel.Optimal);
            }

            return CapabilityResult.Success("已压缩到 " + outputPath
                + "（" + LogTarget.SizeText(new FileInfo(outputPath).Length) + "）", new[] { outputPath });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return CapabilityResult.Fail("TOOL_ARCHIVE_FAILED", "压缩失败：" + ex.Message);
        }
    }

    // ------------------------------------------------------------ 扫描类

    private static CapabilityResult DuplicateFinder(CapabilityContext context)
    {
        var by = SettingsGuard.Canonical(context.Get("by", "sha256"), new[] { "sha256", "size" });
        if (!SettingsGuard.InOptions(by, new[] { "sha256", "size" }))
            return SettingsGuard.BadArg("by", by, new[] { "sha256", "size" });

        var root = ResolvePath(context.Get("root").Trim());
        if (!Directory.Exists(root))
            return CapabilityResult.Fail("TOOL_NOT_FOUND", "目录不存在：" + root);

        if (context.DryRun)
            return CapabilityResult.Planned("将按 " + by + " 在 " + root + " 里找重复文件");

        var files = FileSupport.Walk(root, 64, FileSupport.MaxFiles, context.Cancellation)
            .Where(entry => !entry.IsDir && entry.Size > 0)
            .ToList();

        var groups = new Dictionary<string, List<FileScanEntry>>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in files)
        {
            context.Cancellation.ThrowIfCancellationRequested();
            string key;
            if (by == "size")
            {
                key = file.Size.ToString(CultureInfo.InvariantCulture);
            }
            else
            {
                try
                {
                    key = FileSupport.Hash(file.Path, "sha256", context.Cancellation);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    continue;
                }
            }

            if (!groups.TryGetValue(key, out var list))
            {
                list = new List<FileScanEntry>();
                groups[key] = list;
            }
            list.Add(file);
        }

        var dupes = groups.Values.Where(list => list.Count > 1).ToList();
        if (dupes.Count == 0)
            return CapabilityResult.Success("扫描 " + files.Count + " 个文件，没有重复");

        var rows = new List<IReadOnlyList<string>>();
        long wasted = 0;
        foreach (var group in dupes)
        {
            var ordered = group.OrderBy(entry => entry.Path, StringComparer.OrdinalIgnoreCase).ToList();
            rows.Add(new[] { Path.GetRelativePath(root, ordered[0].Path), "保留", LogTarget.SizeText(ordered[0].Size) });
            foreach (var extra in ordered.Skip(1))
            {
                wasted += extra.Size;
                rows.Add(new[] { Path.GetRelativePath(root, extra.Path), "重复", LogTarget.SizeText(extra.Size) });
            }
        }

        var body = LogTarget.Table("txt", "重复文件（" + by + "）" + root,
            new[] { "文件", "处置", "体积" }, rows);

        return CapabilityResult.Success("扫描 " + files.Count + " 个文件，重复组 "
            + dupes.Count + " 个，可回收 " + LogTarget.SizeText(wasted) + Environment.NewLine + body);
    }

    private static CapabilityResult DiskUsage(CapabilityContext context)
    {
        var unit = SettingsGuard.Canonical(context.Get("unit", "auto"), new[] { "auto", "B", "KB", "MB", "GB" });
        var root = ResolvePath(context.Get("root").Trim());
        if (!Directory.Exists(root))
            return CapabilityResult.Fail("TOOL_NOT_FOUND", "目录不存在：" + root);

        if (context.DryRun)
            return CapabilityResult.Planned("将统计 " + root + " 的占用（单位 " + unit + "）");

        try
        {
            var entries = FileSupport.Walk(root, 64, FileSupport.MaxFiles, context.Cancellation);
            var files = entries.Where(entry => !entry.IsDir).ToList();
            var total = files.Sum(entry => entry.Size);

            var buckets = new Dictionary<string, (long Bytes, int Count)>(StringComparer.OrdinalIgnoreCase);
            foreach (var file in files)
            {
                var ext = Path.GetExtension(file.Path);
                var key = ext.Length == 0 ? "(无扩展名)" : ext.ToLowerInvariant();
                buckets[key] = buckets.TryGetValue(key, out var existing)
                    ? (existing.Bytes + file.Size, existing.Count + 1)
                    : (file.Size, 1);
            }

            var rows = buckets
                .OrderByDescending(pair => pair.Value.Bytes)
                .Take(30)
                .Select(pair => (IReadOnlyList<string>)new[]
                {
                    pair.Key,
                    Text(pair.Value.Bytes, unit),
                    pair.Value.Count.ToString(CultureInfo.InvariantCulture),
                    Percent(pair.Value.Bytes, total),
                })
                .ToList();

            var biggest = files
                .OrderByDescending(entry => entry.Size)
                .Take(15)
                .Select(entry => (IReadOnlyList<string>)new[]
                {
                    Path.GetRelativePath(root, entry.Path),
                    Text(entry.Size, unit),
                })
                .ToList();

            var body = LogTarget.Table("txt", "体积分布 " + root,
                new[] { "扩展名", "体积", "文件数", "占比" }, rows)
                + Environment.NewLine
                + LogTarget.Table("txt", "最大的文件", new[] { "文件", "体积" }, biggest);

            return CapabilityResult.Success("共 " + files.Count + " 个文件，合计 " + Text(total, unit)
                + Environment.NewLine + body);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return CapabilityResult.Fail("TOOL_DISK_FAILED", "统计失败：" + ex.Message);
        }
    }

    private static CapabilityResult ScreenshotList(CapabilityContext context)
    {
        var instanceId = InstanceIdOf(context);
        if (instanceId.Length == 0)
            return CapabilityResult.Fail("TOOL_NO_INSTANCE", "缺少实例 id");

        var format = SettingsGuard.Canonical(context.Get("format", "txt"), new[] { "txt", "json" });
        var dir = Path.Combine(InstanceRegistry.InstanceDirOf(instanceId), "screenshots");
        if (!Directory.Exists(dir))
            return CapabilityResult.Fail("TOOL_NOT_FOUND", "实例没有 screenshots 目录：" + dir);

        if (context.DryRun)
            return CapabilityResult.Planned("将列出 " + dir + " 里的截图");

        var files = Directory.EnumerateFiles(dir, "*.png", SearchOption.TopDirectoryOnly)
            .Select(path => new FileInfo(path))
            .OrderByDescending(info => info.LastWriteTimeUtc)
            .ToList();

        if (files.Count == 0)
            return CapabilityResult.Success("screenshots 目录里还没有截图");

        var rows = files
            .Select(info => (IReadOnlyList<string>)new[]
            {
                info.Name,
                LogTarget.SizeText(info.Length),
                info.LastWriteTime.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture),
            })
            .ToList();

        var body = LogTarget.Table(format, "截图 " + instanceId,
            new[] { "文件", "体积", "时间" }, rows);

        return CapabilityResult.Success("共 " + files.Count + " 张截图·" + dir
            + Environment.NewLine + body);
    }

    private static CapabilityResult CleanTemp(CapabilityContext context)
    {
        var dryRun = context.GetBool("dryRun", true) || context.DryRun;
        var targets = new List<string>
        {
            Path.Combine(Runtime.Root, "cache", "tmp"),
            Path.Combine(Runtime.Root, "tmp"),
            Path.Combine(Path.GetTempPath(), "SalmonLauncher"),
        };

        var existing = targets.Where(Directory.Exists).ToList();
        if (existing.Count == 0)
            return CapabilityResult.Success("没有需要清理的临时目录");

        if (dryRun)
        {
            var sizes = existing.Select(dir => LogTarget.SizeText(
                FileSupport.Walk(dir, 64, FileSupport.MaxFiles, context.Cancellation)
                    .Where(entry => !entry.IsDir).Sum(entry => entry.Size)));
            return CapabilityResult.Planned("将清理 " + existing.Count + " 个临时目录（合计 "
                + string.Join(" + ", sizes) + "）：" + string.Join("、", existing));
        }

        var removed = 0;
        long freed = 0;
        foreach (var dir in existing)
        {
            context.Cancellation.ThrowIfCancellationRequested();
            try
            {
                freed += FileSupport.Walk(dir, 64, FileSupport.MaxFiles, context.Cancellation)
                    .Where(entry => !entry.IsDir).Sum(entry => entry.Size);
                Directory.Delete(dir, recursive: true);
                removed++;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // 单个目录失败继续
            }
        }

        return CapabilityResult.Success("已清理 " + removed + " 个临时目录，释放 " + LogTarget.SizeText(freed));
    }

    private static CapabilityResult OneClickRepair(CapabilityContext context)
    {
        var instanceId = InstanceIdOf(context);
        if (instanceId.Length == 0)
            return CapabilityResult.Fail("TOOL_NO_INSTANCE", "缺少实例 id");

        var dir = InstanceRegistry.InstanceDirOf(instanceId);
        if (!Directory.Exists(dir))
            return CapabilityResult.Fail("TOOL_NOT_FOUND", "实例目录不存在：" + dir);

        var plan = new List<string>();
        var required = new[] { "mods", "config", "saves", "logs", "resourcepacks", "shaderpacks" };
        foreach (var name in required)
        {
            var path = Path.Combine(dir, name);
            if (!Directory.Exists(path))
                plan.Add("建目录 " + name + "/");
        }

        var options = Path.Combine(dir, "options.txt");
        if (!File.Exists(options))
            plan.Add("补一个空的 options.txt");
        else
        {
            var lines = File.ReadAllLines(options);
            if (lines.Any(line => line.StartsWith("maxFps:", StringComparison.OrdinalIgnoreCase)
                    && line.EndsWith(":0", StringComparison.Ordinal)))
                plan.Add("把 maxFps 从 0 改回 120（0 会被部分显卡驱动当成不限帧导致卡顿）");
        }

        if (plan.Count == 0)
            return CapabilityResult.Success("实例 " + instanceId + " 结构完整，无需修复");

        if (context.DryRun)
            return CapabilityResult.Planned("将做 " + plan.Count + " 项修复：" + string.Join("；", plan.Take(5)));

        var done = 0;
        try
        {
            foreach (var name in required)
            {
                var path = Path.Combine(dir, name);
                if (!Directory.Exists(path))
                {
                    Directory.CreateDirectory(path);
                    done++;
                }
            }

            if (!File.Exists(options))
            {
                File.WriteAllText(options, "", new UTF8Encoding(false));
                done++;
            }
            else
            {
                var lines = File.ReadAllLines(options).ToList();
                var changed = false;
                for (var i = 0; i < lines.Count; i++)
                {
                    if (lines[i].StartsWith("maxFps:", StringComparison.OrdinalIgnoreCase)
                        && lines[i].EndsWith(":0", StringComparison.Ordinal))
                    {
                        lines[i] = "maxFps:120";
                        changed = true;
                    }
                }

                if (changed)
                {
                    File.WriteAllLines(options, lines, new UTF8Encoding(false));
                    done++;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return CapabilityResult.Fail("TOOL_REPAIR_FAILED", "修复中断：" + ex.Message + "（已完成 " + done + " 项）");
        }

        return CapabilityResult.Success("已修复 " + done + " 项：" + string.Join("；", plan.Take(5)),
            new[] { dir });
    }

    // ------------------------------------------------------------ 设置读写

    private static CapabilityResult SettingsList(CapabilityContext context)
    {
        var format = SettingsGuard.Canonical(context.Get("format", "txt"), new[] { "txt", "json", "ini" });
        var filter = SettingsGuard.Canonical(context.Get("filter", "all"), new[] { "all", "user", "global" });

        var instanceId = InstanceIdOf(context);
        var optionsPath = instanceId.Length > 0
            ? Path.Combine(InstanceRegistry.InstanceDirOf(instanceId), "options.txt")
            : Path.Combine(Runtime.Root, "options.txt");

        if (!File.Exists(optionsPath))
            return CapabilityResult.Fail("TOOL_NOT_FOUND", "找不到 options.txt：" + optionsPath);

        if (context.DryRun)
            return CapabilityResult.Planned("将读取 " + optionsPath + " 的配置项");

        try
        {
            var entries = ReadOptionLines(optionsPath);
            var rows = entries
                .Where(pair => filter == "all"
                    || (filter == "user" && pair.Key.StartsWith("key_", StringComparison.OrdinalIgnoreCase))
                    || (filter == "global" && !pair.Key.StartsWith("key_", StringComparison.OrdinalIgnoreCase)))
                .OrderBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase)
                .Select(pair => (IReadOnlyList<string>)new[] { pair.Key, pair.Value })
                .ToList();

            var body = LogTarget.Table(format, "配置项 " + Path.GetFileName(optionsPath),
                new[] { "键", "值" }, rows);

            return CapabilityResult.Success("共 " + rows.Count + " 项·" + optionsPath + Environment.NewLine + body);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return CapabilityResult.Fail("TOOL_SETTINGS_FAILED", "读取配置失败：" + ex.Message);
        }
    }

    private static CapabilityResult SettingsSearch(CapabilityContext context)
    {
        var keyword = context.Get("keyword").Trim();
        if (keyword.Length == 0)
            return CapabilityResult.Fail("TOOL_NO_KEYWORD", "缺少 keyword：搜索关键字");

        var format = SettingsGuard.Canonical(context.Get("format", "txt"), new[] { "txt", "json" });
        var instanceId = InstanceIdOf(context);
        var optionsPath = instanceId.Length > 0
            ? Path.Combine(InstanceRegistry.InstanceDirOf(instanceId), "options.txt")
            : Path.Combine(Runtime.Root, "options.txt");

        if (!File.Exists(optionsPath))
            return CapabilityResult.Fail("TOOL_NOT_FOUND", "找不到 options.txt：" + optionsPath);

        if (context.DryRun)
            return CapabilityResult.Planned("将在 " + optionsPath + " 里搜「" + keyword + "」");

        try
        {
            var hits = ReadOptionLines(optionsPath)
                .Where(pair => pair.Key.Contains(keyword, StringComparison.OrdinalIgnoreCase)
                    || pair.Value.Contains(keyword, StringComparison.OrdinalIgnoreCase))
                .OrderBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase)
                .Select(pair => (IReadOnlyList<string>)new[] { pair.Key, pair.Value })
                .ToList();

            if (hits.Count == 0)
                return CapabilityResult.Success("没有配置项命中「" + keyword + "」");

            var body = LogTarget.Table(format, "配置搜索 " + keyword,
                new[] { "键", "值" }, hits);

            return CapabilityResult.Success("命中 " + hits.Count + " 项" + Environment.NewLine + body);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return CapabilityResult.Fail("TOOL_SEARCH_FAILED", "搜索配置失败：" + ex.Message);
        }
    }

    private static CapabilityResult ConfigEdit(CapabilityContext context)
    {
        var search = context.Get("search").Trim();
        var replace = context.Get("replace").Trim();
        var mode = SettingsGuard.Canonical(context.Get("mode", "replace"),
            new[] { "replace", "insert", "delete" });

        if (search.Length == 0)
            return CapabilityResult.Fail("TOOL_NO_PATTERN", "缺少 search：要匹配的键或片段");

        var instanceId = InstanceIdOf(context);
        var optionsPath = instanceId.Length > 0
            ? Path.Combine(InstanceRegistry.InstanceDirOf(instanceId), "options.txt")
            : Path.Combine(Runtime.Root, "options.txt");

        if (!File.Exists(optionsPath))
            return CapabilityResult.Fail("TOOL_NOT_FOUND", "找不到 options.txt：" + optionsPath);

        var lines = File.ReadAllLines(optionsPath).ToList();
        var changed = 0;

        switch (mode)
        {
            case "insert":
                if (replace.Length == 0)
                    return CapabilityResult.Fail("TOOL_NO_REPLACEMENT", "insert 模式需要 replace：要写入的 key:value");
                if (!lines.Any(line => line.StartsWith(search + ":", StringComparison.OrdinalIgnoreCase)))
                {
                    lines.Add(replace);
                    changed = 1;
                }
                break;

            case "delete":
                changed = lines.RemoveAll(line => line.StartsWith(search + ":", StringComparison.OrdinalIgnoreCase));
                break;

            default:
                if (replace.Length == 0)
                    return CapabilityResult.Fail("TOOL_NO_REPLACEMENT", "replace 模式需要 replace：新值");
                for (var i = 0; i < lines.Count; i++)
                {
                    if (lines[i].StartsWith(search + ":", StringComparison.OrdinalIgnoreCase))
                    {
                        lines[i] = search + ":" + replace;
                        changed++;
                    }
                }
                break;
        }

        if (changed == 0)
            return CapabilityResult.Success("没有配置项需要修改（mode=" + mode + "）");

        if (context.DryRun)
            return CapabilityResult.Planned("将按 " + mode + " 模式改动 " + changed + " 行：" + optionsPath);

        try
        {
            File.WriteAllLines(optionsPath, lines, new UTF8Encoding(false));
            return CapabilityResult.Success("已改动 " + changed + " 行：" + optionsPath, new[] { optionsPath });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return CapabilityResult.Fail("TOOL_EDIT_FAILED", "写入配置失败：" + ex.Message);
        }
    }

    private static CapabilityResult ExportSettings(CapabilityContext context)
    {
        var format = SettingsGuard.Canonical(context.Get("format", "json"), new[] { "json", "ini" });
        var scope = SettingsGuard.Canonical(context.Get("scope", "all"), new[] { "all", "user", "global" });

        var instanceId = InstanceIdOf(context);
        var optionsPath = instanceId.Length > 0
            ? Path.Combine(InstanceRegistry.InstanceDirOf(instanceId), "options.txt")
            : Path.Combine(Runtime.Root, "options.txt");

        if (!File.Exists(optionsPath))
            return CapabilityResult.Fail("TOOL_NOT_FOUND", "找不到 options.txt：" + optionsPath);

        var entries = ReadOptionLines(optionsPath);
        var filtered = entries.Where(pair => scope == "all"
            || (scope == "user" && pair.Key.StartsWith("key_", StringComparison.OrdinalIgnoreCase))
            || (scope == "global" && !pair.Key.StartsWith("key_", StringComparison.OrdinalIgnoreCase)))
            .ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.OrdinalIgnoreCase);

        var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        var path = Path.Combine(Runtime.Root, "tools", "exports", "options-" + stamp
            + (format == "json" ? ".json" : ".ini"));

        if (context.DryRun)
            return CapabilityResult.Planned("将把 " + filtered.Count + " 项配置导出到 " + path);

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var text = format == "json"
                ? JsonSerializer.Serialize(filtered, new JsonSerializerOptions { WriteIndented = true })
                : string.Join(Environment.NewLine, filtered.Select(pair => pair.Key + "=" + pair.Value));
            File.WriteAllText(path, text, new UTF8Encoding(false));

            return CapabilityResult.Success("已导出 " + filtered.Count + " 项到 " + path, new[] { path });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return CapabilityResult.Fail("TOOL_EXPORT_FAILED", "导出配置失败：" + ex.Message);
        }
    }

    private static CapabilityResult ImportSettings(CapabilityContext context)
    {
        var file = context.Get("file").Trim();
        var mode = SettingsGuard.Canonical(context.Get("mode", "merge"), new[] { "merge", "replace" });

        if (file.Length == 0)
            return CapabilityResult.Fail("TOOL_NO_FILE", "缺少 file：配置文件路径");

        var source = ResolvePath(file);
        if (!File.Exists(source))
            return CapabilityResult.Fail("TOOL_NOT_FOUND", "配置文件不存在：" + source);

        var instanceId = InstanceIdOf(context);
        var optionsPath = instanceId.Length > 0
            ? Path.Combine(InstanceRegistry.InstanceDirOf(instanceId), "options.txt")
            : Path.Combine(Runtime.Root, "options.txt");

        Dictionary<string, string> incoming;
        try
        {
            incoming = ReadIncomingSettings(source);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return CapabilityResult.Fail("TOOL_BAD_FILE", "读取配置失败：" + ex.Message);
        }

        if (incoming.Count == 0)
            return CapabilityResult.Fail("TOOL_EMPTY_FILE", "配置文件里没有可用的键值");

        if (context.DryRun)
            return CapabilityResult.Planned("将把 " + incoming.Count + " 项配置以 " + mode
                + " 模式导入 " + optionsPath);

        try
        {
            var lines = File.Exists(optionsPath) ? File.ReadAllLines(optionsPath).ToList() : new List<string>();
            if (mode == "replace")
                lines.Clear();

            foreach (var pair in incoming)
            {
                var index = lines.FindIndex(line =>
                    line.StartsWith(pair.Key + ":", StringComparison.OrdinalIgnoreCase));
                if (index >= 0)
                    lines[index] = pair.Key + ":" + pair.Value;
                else
                    lines.Add(pair.Key + ":" + pair.Value);
            }

            var dir = Path.GetDirectoryName(optionsPath);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);
            File.WriteAllLines(optionsPath, lines, new UTF8Encoding(false));

            return CapabilityResult.Success("已导入 " + incoming.Count + " 项到 " + optionsPath,
                new[] { optionsPath });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return CapabilityResult.Fail("TOOL_IMPORT_FAILED", "导入配置失败：" + ex.Message);
        }
    }

    private static CapabilityResult SettingsSync(CapabilityContext context)
    {
        var sourceId = InstanceIdOf(context);
        var targetId = context.Get("targetInstanceId").Trim();
        var mode = SettingsGuard.Canonical(context.Get("mode", "copy"), new[] { "copy", "diff" });

        if (sourceId.Length == 0)
            return CapabilityResult.Fail("TOOL_NO_INSTANCE", "缺少实例 id");
        if (targetId.Length == 0)
            return CapabilityResult.Fail("TOOL_NO_TARGET", "缺少 targetInstanceId：目标实例");

        var sourcePath = Path.Combine(InstanceRegistry.InstanceDirOf(sourceId), "options.txt");
        var targetPath = Path.Combine(InstanceRegistry.InstanceDirOf(targetId), "options.txt");
        if (!File.Exists(sourcePath))
            return CapabilityResult.Fail("TOOL_NOT_FOUND", "源实例没有 options.txt");

        var sourceOptions = ReadOptionLines(sourcePath);
        var targetOptions = File.Exists(targetPath) ? ReadOptionLines(targetPath) : new List<KeyValuePair<string, string>>();

        var differences = sourceOptions
            .Where(pair => !targetOptions.Any(other =>
                other.Key.Equals(pair.Key, StringComparison.OrdinalIgnoreCase)
                && other.Value == pair.Value))
            .ToList();

        if (mode == "diff")
        {
            var rows = differences
                .Select(pair => (IReadOnlyList<string>)new[] { pair.Key, pair.Value })
                .ToList();
            var body = LogTarget.Table("txt", "配置差异 " + sourceId + " → " + targetId,
                new[] { "键", "源值" }, rows);
            return CapabilityResult.Success("共有 " + differences.Count + " 项差异" + Environment.NewLine + body);
        }

        if (differences.Count == 0)
            return CapabilityResult.Success("两个实例的配置已经一致");

        if (context.DryRun)
            return CapabilityResult.Planned("将把 " + differences.Count + " 项配置从 " + sourceId
                + " 同步到 " + targetId);

        try
        {
            var lines = File.Exists(targetPath) ? File.ReadAllLines(targetPath).ToList() : new List<string>();
            foreach (var pair in differences)
            {
                var index = lines.FindIndex(line =>
                    line.StartsWith(pair.Key + ":", StringComparison.OrdinalIgnoreCase));
                if (index >= 0)
                    lines[index] = pair.Key + ":" + pair.Value;
                else
                    lines.Add(pair.Key + ":" + pair.Value);
            }

            Directory.CreateDirectory(Path.GetDirectoryName(targetPath)!);
            File.WriteAllLines(targetPath, lines, new UTF8Encoding(false));

            return CapabilityResult.Success("已同步 " + differences.Count + " 项到 " + targetPath,
                new[] { targetPath });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return CapabilityResult.Fail("TOOL_SYNC_FAILED", "同步失败：" + ex.Message);
        }
    }

    // ------------------------------------------------------------ 实例数据

    private static CapabilityResult ExportData(CapabilityContext context)
    {
        var instanceId = InstanceIdOf(context);
        if (instanceId.Length == 0)
            return CapabilityResult.Fail("TOOL_NO_INSTANCE", "缺少实例 id");

        var dir = InstanceRegistry.InstanceDirOf(instanceId);
        if (!Directory.Exists(dir))
            return CapabilityResult.Fail("TOOL_NOT_FOUND", "实例目录不存在：" + dir);

        var format = SettingsGuard.Canonical(context.Get("format", "zip"), new[] { "zip", "json" });
        var scope = SettingsGuard.Canonical(context.Get("scope", "all"),
            new[] { "all", "config", "logs", "backups" });

        var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        var path = Path.Combine(Runtime.Root, "tools", "exports",
            "instance-" + instanceId + "-" + scope + "-" + stamp + (format == "zip" ? ".zip" : ".json"));

        if (context.DryRun)
            return CapabilityResult.Planned("将导出实例 " + instanceId + " 的 " + scope + " 数据到 " + path);

        try
        {
            var areas = scope switch
            {
                "config" => new[] { "config", "options.txt" },
                "logs" => new[] { "logs" },
                "backups" => new[] { "backups" },
                _ => new[] { "config", "options.txt", "logs", "backups", "servers.dat", "servers.json" },
            };

            var files = new List<string>();
            foreach (var area in areas)
            {
                var full = Path.Combine(dir, area);
                if (File.Exists(full))
                    files.Add(full);
                else if (Directory.Exists(full))
                    files.AddRange(Directory.EnumerateFiles(full, "*", SearchOption.AllDirectories));
            }

            if (files.Count == 0)
                return CapabilityResult.Fail("TOOL_EMPTY_SCOPE", "所选范围里没有文件（scope=" + scope + "）");

            if (format == "zip")
            {
                LogTarget.ZipFiles(files.Select(file => (file, Path.GetRelativePath(dir, file))), path);
                return CapabilityResult.Success("已导出 " + files.Count + " 个文件到 " + path
                    + "（" + LogTarget.SizeText(new FileInfo(path).Length) + "）", new[] { path });
            }

            var payload = files.Select(file => new
            {
                path = Path.GetRelativePath(dir, file),
                size = new FileInfo(file).Length,
                text = new FileInfo(file).Length <= 256 * 1024 ? File.ReadAllText(file) : "",
            });

            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, JsonSerializer.Serialize(payload,
                new JsonSerializerOptions { WriteIndented = true }), new UTF8Encoding(false));

            return CapabilityResult.Success("已导出 " + files.Count + " 个文件的清单与内容到 " + path,
                new[] { path });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return CapabilityResult.Fail("TOOL_EXPORT_DATA_FAILED", "导出实例数据失败：" + ex.Message);
        }
    }

    private static CapabilityResult ImportData(CapabilityContext context)
    {
        var file = context.Get("file").Trim();
        var mode = SettingsGuard.Canonical(context.Get("mode", "merge"), new[] { "merge", "replace" });
        if (file.Length == 0)
            return CapabilityResult.Fail("TOOL_NO_FILE", "缺少 file：数据文件路径");

        var source = ResolvePath(file);
        if (!File.Exists(source))
            return CapabilityResult.Fail("TOOL_NOT_FOUND", "数据文件不存在：" + source);

        var instanceId = InstanceIdOf(context);
        if (instanceId.Length == 0)
            return CapabilityResult.Fail("TOOL_NO_INSTANCE", "缺少实例 id");

        var dir = InstanceRegistry.InstanceDirOf(instanceId);
        if (context.DryRun)
            return CapabilityResult.Planned("将把 " + source + " 以 " + mode + " 模式导入实例 " + instanceId);

        try
        {
            if (source.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            {
                var count = 0;
                using var archive = ZipFile.OpenRead(source);
                foreach (var entry in archive.Entries)
                {
                    context.Cancellation.ThrowIfCancellationRequested();
                    if (entry.FullName.EndsWith('/') || entry.FullName.EndsWith('\\'))
                        continue;
                    if (FileSupport.HasTraversal(entry.FullName))
                        return CapabilityResult.Fail("TOOL_BAD_ARCHIVE", "包含越界条目：" + entry.FullName);

                    var dest = Path.Combine(dir, entry.FullName.Replace('/', Path.DirectorySeparatorChar));
                    if (!FileSupport.IsInside(dir, dest))
                        return CapabilityResult.Fail("TOOL_BAD_ARCHIVE", "包含越界条目：" + entry.FullName);
                    if (File.Exists(dest) && mode == "merge")
                        continue;

                    Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                    entry.ExtractToFile(dest, overwrite: true);
                    count++;
                }

                return CapabilityResult.Success("已导入 " + count + " 个文件到 " + dir, new[] { dir });
            }

            using var document = JsonDocument.Parse(File.ReadAllText(source));
            var count2 = 0;
            foreach (var element in document.RootElement.EnumerateArray())
            {
                var relative = element.GetProperty("path").GetString() ?? "";
                if (relative.Length == 0 || FileSupport.HasTraversal(relative))
                    continue;

                var dest = Path.Combine(dir, relative.Replace('/', Path.DirectorySeparatorChar));
                if (!FileSupport.IsInside(dir, dest))
                    continue;
                if (File.Exists(dest) && mode == "merge")
                    continue;

                var text = element.TryGetProperty("text", out var textElement) ? textElement.GetString() : null;
                if (text is null)
                    continue;

                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                File.WriteAllText(dest, text, new UTF8Encoding(false));
                count2++;
            }

            return CapabilityResult.Success("已导入 " + count2 + " 个文件到 " + dir, new[] { dir });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
                                       or InvalidDataException or KeyNotFoundException)
        {
            return CapabilityResult.Fail("TOOL_IMPORT_DATA_FAILED", "导入实例数据失败：" + ex.Message);
        }
    }

    // ------------------------------------------------------------ 计划任务

    private static CapabilityResult ScheduleTask(CapabilityContext context)
    {
        var instanceId = InstanceIdOf(context);
        var name = SettingsGuard.Canonical(context.Get("name", "cleanup"),
            new[] { "cleanup", "backup", "report" });
        var interval = SettingsGuard.Canonical(context.Get("interval", "daily"),
            new[] { "daily", "weekly", "monthly" });
        var hour = Math.Clamp(context.GetInt("hour", 2), 0, 23);
        var weekdays = SettingsGuard.Canonical(context.Get("weekdays", "mon"),
            new[] { "mon", "tue", "wed", "thu", "fri", "sat", "sun" });

        if (!SettingsGuard.InOptions(name, new[] { "cleanup", "backup", "report" }))
            return SettingsGuard.BadArg("name", name, new[] { "cleanup", "backup", "report" });

        var entry = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["name"] = name,
            ["instanceId"] = instanceId,
            ["interval"] = interval,
            ["hour"] = hour.ToString(CultureInfo.InvariantCulture),
            ["weekdays"] = weekdays,
            ["createdAt"] = DateTimeOffset.Now.ToString("O", CultureInfo.InvariantCulture),
        };

        if (context.DryRun)
            return CapabilityResult.Planned("将登记计划任务 " + name + "（" + interval
                + " " + hour + " 点，星期 " + weekdays + "）");

        try
        {
            var all = ReadSchedule();
            all.RemoveAll(existing =>
                existing.TryGetValue("name", out var existingName)
                && existingName.Equals(name, StringComparison.OrdinalIgnoreCase)
                && existing.TryGetValue("instanceId", out var existingInstance)
                && existingInstance.Equals(instanceId, StringComparison.OrdinalIgnoreCase));
            all.Add(entry);

            Directory.CreateDirectory(Path.GetDirectoryName(ScheduleFile)!);
            File.WriteAllText(ScheduleFile, JsonSerializer.Serialize(all,
                new JsonSerializerOptions { WriteIndented = true }), new UTF8Encoding(false));

            return CapabilityResult.Success("已登记计划任务 " + name + "，共 "
                + all.Count + " 条（" + ScheduleFile + "）", new[] { ScheduleFile });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return CapabilityResult.Fail("TOOL_SCHEDULE_FAILED", "登记计划任务失败：" + ex.Message);
        }
    }

    // ------------------------------------------------------------ 启动耗时 / 自检 / 清单

    private static CapabilityResult LaunchTiming(CapabilityContext context)
    {
        var format = SettingsGuard.Canonical(context.Get("format", "txt"), new[] { "txt", "json", "csv", "md" });
        var instanceId = InstanceIdOf(context);
        if (instanceId.Length == 0)
            return CapabilityResult.Fail("TOOL_NO_INSTANCE", "缺少实例 id");

        var logPath = Path.Combine(InstanceRegistry.InstanceDirOf(instanceId), "logs", "latest.log");
        if (!File.Exists(logPath))
            return CapabilityResult.Fail("TOOL_NOT_FOUND", "实例没有 latest.log");

        if (context.DryRun)
            return CapabilityResult.Planned("将从 " + logPath + " 解析启动耗时");

        try
        {
            var lines = LogSupport.ReadTailBounded(logPath, LogSupport.MaxLines, out _);
            var samples = new List<double>();
            foreach (var line in lines)
            {
                var match = Regex.Match(line, @"Done\s*\(\s*([\d.]+)\s*s");
                if (match.Success && double.TryParse(match.Groups[1].Value, NumberStyles.Float,
                        CultureInfo.InvariantCulture, out var seconds))
                    samples.Add(seconds);
            }

            if (samples.Count == 0)
                return CapabilityResult.Success("日志里没有 Done (Xs)! 行，可能还没成功进过主菜单");

            var rows = samples
                .Select((value, index) => (IReadOnlyList<string>)new[]
                {
                    (index + 1).ToString(CultureInfo.InvariantCulture),
                    value.ToString("0.00", CultureInfo.InvariantCulture) + " s",
                })
                .ToList();

            var body = LogTarget.Table(format, "启动耗时 " + instanceId,
                new[] { "次序", "耗时" }, rows);

            return CapabilityResult.Success("共 " + samples.Count + " 次记录，平均 "
                + samples.Average().ToString("0.00", CultureInfo.InvariantCulture) + " s，最快 "
                + samples.Min().ToString("0.00", CultureInfo.InvariantCulture) + " s，最慢 "
                + samples.Max().ToString("0.00", CultureInfo.InvariantCulture) + " s"
                + Environment.NewLine + body);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return CapabilityResult.Fail("TOOL_LAUNCH_TIMING_FAILED", "解析启动耗时失败：" + ex.Message);
        }
    }

    private static CapabilityResult SelfCheck(CapabilityContext context)
    {
        var format = SettingsGuard.Canonical(context.Get("format", "txt"), new[] { "txt", "json", "md" });

        if (context.DryRun)
            return CapabilityResult.Planned("将核对能力注册表的结构完整性");

        try
        {
            var registry = SL.Core.Capabilities.CapabilityRegistry.Shared;
            var all = registry.All;

            var duplicates = all
                .GroupBy(descriptor => descriptor.Id, StringComparer.OrdinalIgnoreCase)
                .Where(group => group.Count() > 1)
                .Select(group => group.Key)
                .ToList();

            var noDescription = all
                .Where(descriptor => string.IsNullOrWhiteSpace(descriptor.Description))
                .Select(descriptor => descriptor.Id)
                .ToList();

            var noGroup = all
                .Where(descriptor => string.IsNullOrWhiteSpace(descriptor.Group))
                .Select(descriptor => descriptor.Id)
                .ToList();

            var rows = new List<IReadOnlyList<string>>
            {
                new[] { "执行器", registry.ExecutorCount.ToString(CultureInfo.InvariantCulture) },
                new[] { "能力", all.Count.ToString(CultureInfo.InvariantCulture) },
                new[] { "功能点", registry.VariantTotal().ToString(CultureInfo.InvariantCulture) },
                new[] { "重复 id", duplicates.Count.ToString(CultureInfo.InvariantCulture) },
                new[] { "缺描述", noDescription.Count.ToString(CultureInfo.InvariantCulture) },
                new[] { "缺分组", noGroup.Count.ToString(CultureInfo.InvariantCulture) },
            };

            var body = LogTarget.Table(format, "能力注册表自检",
                new[] { "项目", "数值" }, rows);

            var problems = duplicates.Concat(noDescription).Concat(noGroup).ToList();
            return problems.Count == 0
                ? CapabilityResult.Success("自检通过" + Environment.NewLine + body)
                : CapabilityResult.Fail("TOOL_SELFCHECK_FAILED",
                    "自检发现 " + problems.Count + " 个问题：" + string.Join("、", problems.Take(10))
                    + Environment.NewLine + body);
        }
        catch (Exception ex)
        {
            return CapabilityResult.Fail("TOOL_SELFCHECK_FAILED", "自检失败：" + ex.Message);
        }
    }

    private static CapabilityResult FeatureInventory(CapabilityContext context)
    {
        var format = SettingsGuard.Canonical(context.Get("format", "txt"), new[] { "txt", "json", "md" });

        if (context.DryRun)
            return CapabilityResult.Planned("将汇总各分组的能力数与功能点数");

        try
        {
            var registry = SL.Core.Capabilities.CapabilityRegistry.Shared;
            var rows = registry.ByGroup()
                .Select(group => (IReadOnlyList<string>)new[]
                {
                    group.Key,
                    group.Count().ToString(CultureInfo.InvariantCulture),
                    group.Sum(descriptor => descriptor.VariantCount()).ToString(CultureInfo.InvariantCulture),
                })
                .OrderByDescending(row => int.Parse(row[2], CultureInfo.InvariantCulture))
                .ToList();

            var body = LogTarget.Table(format, "功能点清单",
                new[] { "分组", "能力数", "功能点数" }, rows);

            return CapabilityResult.Success("共 " + registry.All.Count + " 个能力、"
                + registry.VariantTotal() + " 个功能点，分布在 "
                + rows.Count + " 个分组" + Environment.NewLine + body);
        }
        catch (Exception ex)
        {
            return CapabilityResult.Fail("TOOL_INVENTORY_FAILED", "汇总失败：" + ex.Message);
        }
    }

    // ------------------------------------------------------------ 公用

    private static string InstanceIdOf(CapabilityContext context)
    {
        var instanceId = context.Get("instanceId").Trim();
        return instanceId.Length > 0 ? instanceId : InstanceRegistry.Latest()?.InstanceId ?? "";
    }

    private static string ResolvePath(string raw)
    {
        if (raw.Length == 0)
            return Runtime.Root;

        if (FileSupport.HasTraversal(raw))
            return raw;

        try
        {
            return FileSupport.Resolve(raw);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return raw;
        }
    }

    private static void CopyTree(string source, string target, bool skipExisting)
    {
        Directory.CreateDirectory(target);
        foreach (var dir in Directory.EnumerateDirectories(source, "*", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(source, dir);
            Directory.CreateDirectory(Path.Combine(target, relative));
        }

        foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(source, file);
            var dest = Path.Combine(target, relative);
            if (File.Exists(dest) && skipExisting)
                continue;
            var parent = Path.GetDirectoryName(dest);
            if (!string.IsNullOrEmpty(parent))
                Directory.CreateDirectory(parent);
            File.Copy(file, dest, overwrite: true);
        }
    }

    private static string? FindConfigDir(string start)
    {
        var current = new DirectoryInfo(start);
        for (var i = 0; i < 4 && current is not null; i++)
        {
            var candidate = Path.Combine(current.FullName, "config");
            if (Directory.Exists(candidate))
                return candidate;
            current = current.Parent;
        }

        return null;
    }

    private static List<KeyValuePair<string, string>> ReadOptionLines(string path)
    {
        var list = new List<KeyValuePair<string, string>>();
        foreach (var line in File.ReadLines(path))
        {
            var colon = line.IndexOf(':');
            if (colon <= 0)
                continue;
            list.Add(new KeyValuePair<string, string>(line[..colon], line[(colon + 1)..]));
        }

        return list;
    }

    private static Dictionary<string, string> ReadIncomingSettings(string path)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (path.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
        {
            var dict = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(path));
            if (dict is not null)
                foreach (var pair in dict)
                    result[pair.Key] = pair.Value;
            return result;
        }

        foreach (var line in File.ReadLines(path))
        {
            var separator = line.IndexOf('=');
            if (separator <= 0)
                separator = line.IndexOf(':');
            if (separator <= 0)
                continue;
            result[line[..separator].Trim()] = line[(separator + 1)..].Trim();
        }

        return result;
    }

    private static List<Dictionary<string, string>> ReadSchedule()
    {
        if (!File.Exists(ScheduleFile))
            return new List<Dictionary<string, string>>();

        try
        {
            return JsonSerializer.Deserialize<List<Dictionary<string, string>>>(
                       File.ReadAllText(ScheduleFile))
                   ?? new List<Dictionary<string, string>>();
        }
        catch (Exception ex) when (ex is IOException or JsonException)
        {
            return new List<Dictionary<string, string>>();
        }
    }

    private static string Text(long bytes, string unit) => unit switch
    {
        "B" => bytes.ToString(CultureInfo.InvariantCulture) + " B",
        "KB" => (bytes / 1024.0).ToString("0.0", CultureInfo.InvariantCulture) + " KB",
        "MB" => (bytes / (1024.0 * 1024.0)).ToString("0.00", CultureInfo.InvariantCulture) + " MB",
        "GB" => (bytes / (1024.0 * 1024.0 * 1024.0)).ToString("0.00", CultureInfo.InvariantCulture) + " GB",
        _ => LogTarget.SizeText(bytes),
    };

    private static string Percent(long part, long total)
        => total <= 0 ? "0%" : (part * 100.0 / total).ToString("0.0", CultureInfo.InvariantCulture) + "%";
}