// 日志域的补充能力实现：统计、错误摘要、时间轴、轮转、清理、崩溃解析、导出与归档。
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using SL.Core.Capabilities;

namespace SL.Core.Capabilities.Executors;

public sealed partial class LogCapabilities
{
    // ------------------------------------------------------------ 统计

    /// <summary>统计日志行数与级别分布。</summary>
    private static CapabilityResult Stats(CapabilityContext context)
    {
        var format = LogSupport.Pick(context.Get("format", "txt"), LogSupport.Formats, "txt");
        var topN = ParsePositive(context.Get("topN", "10"), 10);

        var plan = LogTarget.TryResolve(context, out var target, out var error);
        if (plan is not null)
            return plan;

        if (context.DryRun)
            return CapabilityResult.Planned("将统计 " + target.Path + " 的行数与级别分布（Top " + topN + "）");

        try
        {
            var lines = LogTarget.ReadLines(target.Path, LogSupport.MaxLines, out var truncated);
            var levels = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var sources = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

            foreach (var line in lines)
            {
                context.Cancellation.ThrowIfCancellationRequested();
                var level = LogSupport.LevelOf(line);
                levels[level] = levels.TryGetValue(level, out var count) ? count + 1 : 1;

                var bracket = Regex.Match(line, @"\[([^\[\]]{1,60})\]");
                if (bracket.Success)
                {
                    var name = bracket.Groups[1].Value.Trim();
                    if (name.Length > 0 && !name.Contains(' ', StringComparison.Ordinal))
                        sources[name] = sources.TryGetValue(name, out var c) ? c + 1 : 1;
                }
            }

            var levelRows = levels
                .OrderByDescending(pair => LogSupport.LevelRank(pair.Key))
                .Select(pair => (IReadOnlyList<string>)new[]
                {
                    pair.Key,
                    pair.Value.ToString(CultureInfo.InvariantCulture),
                    Percent(pair.Value, lines.Count),
                })
                .ToList();

            var sourceRows = sources
                .OrderByDescending(pair => pair.Value)
                .Take(topN)
                .Select(pair => (IReadOnlyList<string>)new[]
                {
                    pair.Key,
                    pair.Value.ToString(CultureInfo.InvariantCulture),
                })
                .ToList();

            var body = LogTarget.Table(format, "日志统计 " + target.Label,
                new[] { "级别", "行数", "占比" }, levelRows)
                + Environment.NewLine
                + LogTarget.Table(format, "Top " + topN + " 来源",
                    new[] { "来源", "行数" }, sourceRows);

            var size = new FileInfo(target.Path).Length;
            var header = "文件 " + target.Path + " · " + LogTarget.SizeText(size)
                + " · " + lines.Count.ToString(CultureInfo.InvariantCulture) + " 行"
                + (truncated ? "（更早内容未读入）" : "");

            return CapabilityResult.Success(header + Environment.NewLine + body);
        }
        catch (OperationCanceledException)
        {
            return CapabilityResult.Fail("CAP_CANCELLED", "操作已取消");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return CapabilityResult.Fail("LOG_STATS_FAILED", "统计日志失败：" + ex.Message);
        }
    }

    // ------------------------------------------------------------ 错误摘要

    /// <summary>按异常类型或消息聚合错误。</summary>
    private static CapabilityResult ErrorSummary(CapabilityContext context)
    {
        var groupBy = LogSupport.Pick(context.Get("groupBy", "type"),
            new[] { "type", "thread", "mod" }, "type");
        var limit = ParsePositive(context.Get("limit", "20"), 20);
        var format = LogSupport.Pick(context.Get("format", "txt"), LogSupport.Formats, "txt");

        var plan = LogTarget.TryResolve(context, out var target, out _);
        if (plan is not null)
            return plan;

        if (context.DryRun)
            return CapabilityResult.Planned("将按 " + groupBy + " 聚合并去重 " + target.Label + " 里的错误");

        try
        {
            var lines = LogTarget.ReadLines(target.Path, LogSupport.MaxLines, out _);
            var buckets = new Dictionary<string, (int Count, string Sample)>(StringComparer.OrdinalIgnoreCase);

            for (var i = 0; i < lines.Count; i++)
            {
                context.Cancellation.ThrowIfCancellationRequested();
                var line = lines[i];
                var level = LogSupport.LevelOf(line);
                var isError = level is "error" or "fatal"
                    || line.Contains("Exception", StringComparison.OrdinalIgnoreCase)
                    || line.Contains("Caused by:", StringComparison.OrdinalIgnoreCase);

                if (!isError)
                    continue;

                var key = groupBy switch
                {
                    "thread" => ThreadOf(line),
                    "mod" => ModOf(line, lines, i),
                    _ => TypeOf(line),
                };

                if (key.Length == 0)
                    key = "(未识别)";

                if (buckets.TryGetValue(key, out var existing))
                    buckets[key] = (existing.Count + 1, existing.Sample);
                else
                    buckets[key] = (1, LogSupport.Clip(line, 300));
            }

            if (buckets.Count == 0)
                return CapabilityResult.Success("日志里没有错误，" + target.Label + " 干净");

            var rows = buckets
                .OrderByDescending(pair => pair.Value.Count)
                .Take(limit)
                .Select(pair => (IReadOnlyList<string>)new[]
                {
                    pair.Key,
                    pair.Value.Count.ToString(CultureInfo.InvariantCulture),
                    pair.Value.Sample,
                })
                .ToList();

            var body = LogTarget.Table(format, "错误摘要（按 " + groupBy + "）" + target.Label,
                new[] { "归类", "次数", "示例" }, rows);

            return CapabilityResult.Success("共 " + buckets.Count.ToString(CultureInfo.InvariantCulture)
                + " 类错误，展示前 " + rows.Count.ToString(CultureInfo.InvariantCulture) + " 类"
                + Environment.NewLine + body);
        }
        catch (OperationCanceledException)
        {
            return CapabilityResult.Fail("CAP_CANCELLED", "操作已取消");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return CapabilityResult.Fail("LOG_ERROR_SUMMARY_FAILED", "汇总错误失败：" + ex.Message);
        }
    }

    // ------------------------------------------------------------ 时间轴

    /// <summary>按时间窗口聚合行数与错误数。</summary>
    private static CapabilityResult Timeline(CapabilityContext context)
    {
        var granularity = LogSupport.Pick(context.Get("granularity", "hour"),
            new[] { "hour", "day" }, "hour");
        var format = LogSupport.Pick(context.Get("format", "json"), new[] { "json", "csv", "txt", "md" }, "json");

        var plan = LogTarget.TryResolve(context, out var target, out _);
        if (plan is not null)
            return plan;

        if (context.DryRun)
            return CapabilityResult.Planned("将按 " + granularity + " 聚合 " + target.Label + " 的时间轴");

        try
        {
            var lines = LogTarget.ReadLines(target.Path, LogSupport.MaxLines, out _);
            var buckets = new Dictionary<string, (int Lines, int Errors)>(StringComparer.OrdinalIgnoreCase);
            var stamped = 0;

            foreach (var line in lines)
            {
                context.Cancellation.ThrowIfCancellationRequested();
                var time = LogTarget.TimeOf(line);
                if (time is null)
                    continue;

                stamped++;
                var key = granularity == "day"
                    ? time.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
                    : time.Value.ToString("yyyy-MM-dd HH:00", CultureInfo.InvariantCulture);

                var level = LogSupport.LevelOf(line);
                var isError = level is "error" or "fatal";
                buckets[key] = buckets.TryGetValue(key, out var existing)
                    ? (existing.Lines + 1, existing.Errors + (isError ? 1 : 0))
                    : (1, isError ? 1 : 0);
            }

            if (buckets.Count == 0)
                return CapabilityResult.Success("日志里没有可识别的时间戳，无法生成时间轴");

            var rows = buckets
                .OrderBy(pair => pair.Key, StringComparer.Ordinal)
                .Select(pair => (IReadOnlyList<string>)new[]
                {
                    pair.Key,
                    pair.Value.Lines.ToString(CultureInfo.InvariantCulture),
                    pair.Value.Errors.ToString(CultureInfo.InvariantCulture),
                })
                .ToList();

            var body = LogTarget.Table(format, "时间轴（" + granularity + "）" + target.Label,
                new[] { "时间窗口", "行数", "错误数" }, rows);

            return CapabilityResult.Success("有戳行 " + stamped.ToString(CultureInfo.InvariantCulture)
                + " 行，聚合为 " + buckets.Count.ToString(CultureInfo.InvariantCulture) + " 个窗口"
                + Environment.NewLine + body);
        }
        catch (OperationCanceledException)
        {
            return CapabilityResult.Fail("CAP_CANCELLED", "操作已取消");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return CapabilityResult.Fail("LOG_TIMELINE_FAILED", "生成时间轴失败：" + ex.Message);
        }
    }

    // ------------------------------------------------------------ 轮转 / 清理 / 打开

    /// <summary>把 latest.log 归档并新建空文件。</summary>
    private static CapabilityResult Rotate(CapabilityContext context)
    {
        var compress = context.GetBool("compress", true);
        var instanceId = LogTarget.InstanceOf(context);

        var plan = LogTarget.TryResolve(context, out var target, out _);
        if (plan is not null)
            return plan;

        var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        var archiveBase = Path.Combine(LogTarget.LogDirOf(string.IsNullOrEmpty(target.InstanceId) ? instanceId : target.InstanceId),
            "latest-" + stamp + ".log");

        if (context.DryRun)
            return CapabilityResult.Planned("将把 " + target.Label + " 归档为 " + Path.GetFileName(archiveBase)
                + (compress ? "（并压缩）" : ""));

        try
        {
            var size = new FileInfo(target.Path).Length;
            File.Move(target.Path, archiveBase, overwrite: true);

            var finalPath = archiveBase;
            if (compress)
            {
                finalPath = LogTarget.ZipFiles(
                    new[] { (archiveBase, Path.GetFileName(archiveBase)) },
                    archiveBase + ".zip");
                File.Delete(archiveBase);
            }

            File.WriteAllText(target.Path, "", new UTF8Encoding(false));

            return CapabilityResult.Success("已归档 " + LogTarget.SizeText(size) + " 到 " + finalPath
                + "，并新建空 " + Path.GetFileName(target.Path), new[] { finalPath });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return CapabilityResult.Fail("LOG_ROTATE_FAILED", "轮转失败：" + ex.Message);
        }
    }

    /// <summary>清空当前日志，可选连归档一起清。</summary>
    private static CapabilityResult Clear(CapabilityContext context)
    {
        var includeArchived = context.GetBool("includeArchived", false);
        var olderThan = LogSupport.Pick(context.Get("olderThan", "30d"),
            new[] { "1d", "7d", "30d", "90d" }, "30d");

        var plan = LogTarget.TryResolve(context, out var target, out _);
        if (plan is not null)
            return plan;

        if (context.DryRun)
            return CapabilityResult.Planned("将清空 " + target.Label
                + (includeArchived ? "，并清掉 " + olderThan + " 以前的归档" : ""));

        try
        {
            var cleared = 0;
            if (File.Exists(target.Path))
            {
                var size = new FileInfo(target.Path).Length;
                File.WriteAllText(target.Path, "", new UTF8Encoding(false));
                cleared += (int)Math.Min(int.MaxValue, size);
            }

            var removedArchives = 0;
            if (includeArchived)
            {
                var cutoff = olderThan switch
                {
                    "1d" => DateTime.Now.AddDays(-1),
                    "7d" => DateTime.Now.AddDays(-7),
                    "90d" => DateTime.Now.AddDays(-90),
                    _ => DateTime.Now.AddDays(-30),
                };

                var dir = Path.GetDirectoryName(target.Path) ?? "";
                if (dir.Length > 0 && Directory.Exists(dir))
                {
                    foreach (var file in Directory.EnumerateFiles(dir, "latest-*.log*"))
                    {
                        if (File.GetLastWriteTime(file) <= cutoff)
                        {
                            File.Delete(file);
                            removedArchives++;
                        }
                    }
                }
            }

            return CapabilityResult.Success("已清空 " + target.Label
                + (includeArchived ? "，删除归档 " + removedArchives.ToString(CultureInfo.InvariantCulture) + " 个" : ""));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return CapabilityResult.Fail("LOG_CLEAR_FAILED", "清空日志失败：" + ex.Message);
        }
    }

    /// <summary>在资源管理器打开日志目录。</summary>
    private static CapabilityResult OpenFolder(CapabilityContext context)
    {
        var plan = LogTarget.TryResolve(context, out var target, out _);
        if (plan is not null)
            return plan;

        var dir = Path.GetDirectoryName(target.Path) ?? "";
        if (context.DryRun)
            return CapabilityResult.Planned("将打开日志目录 " + dir);

        try
        {
            if (!Directory.Exists(dir))
                return CapabilityResult.Fail("LOG_NOT_FOUND", "目录不存在：" + dir);

            Process.Start(new ProcessStartInfo { FileName = dir, UseShellExecute = true });
            return CapabilityResult.Success("已打开日志目录：" + dir);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            return CapabilityResult.Fail("LOG_OPEN_FAILED", "打开目录失败：" + ex.Message);
        }
    }

    // ------------------------------------------------------------ 崩溃报告

    /// <summary>解析 crash-reports 里的最新报告。</summary>
    private static CapabilityResult ParseCrash(CapabilityContext context)
    {
        var format = LogSupport.Pick(context.Get("format", "json"), new[] { "json", "txt", "md" }, "json");
        var instanceId = LogTarget.InstanceOf(context);

        if (instanceId.Length == 0)
            return CapabilityResult.Fail("LOG_NO_INSTANCE", "缺少实例 id");

        var crashDir = LogTarget.CrashDirOf(instanceId);
        if (!Directory.Exists(crashDir))
            return CapabilityResult.Fail("LOG_NO_CRASH", "实例没有 crash-reports 目录：" + crashDir);

        var requested = context.Get("crashFile").Trim();
        string? path;
        if (requested.Length > 0)
        {
            if (LogSupport.HasTraversal(requested))
                return CapabilityResult.Fail("LOG_BAD_PATH", "文件名包含 .. 片段，已拒绝");
            path = Path.Combine(crashDir, requested);
        }
        else
        {
            path = Directory.EnumerateFiles(crashDir, "crash-*.txt")
                .Concat(Directory.EnumerateFiles(crashDir, "*.txt"))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderByDescending(File.GetLastWriteTimeUtc)
                .FirstOrDefault();
        }

        if (path is null || !File.Exists(path))
            return CapabilityResult.Fail("LOG_NO_CRASH", "找不到崩溃报告");

        if (context.DryRun)
            return CapabilityResult.Planned("将解析崩溃报告 " + Path.GetFileName(path));

        try
        {
            var lines = File.ReadAllLines(path);
            var fields = new List<IReadOnlyList<string>>();
            string? description = null;
            var stack = new List<string>();
            var mods = new List<string>();

            foreach (var line in lines)
            {
                var colon = line.IndexOf(':');
                if (colon > 0 && colon < 60 && !line.StartsWith('\t'))
                {
                    var key = line[..colon].Trim();
                    var value = line[(colon + 1)..].Trim();
                    if (key.Length > 0 && value.Length > 0
                        && (key.StartsWith("Minecraft", StringComparison.OrdinalIgnoreCase)
                            || key.StartsWith("Java", StringComparison.OrdinalIgnoreCase)
                            || key.StartsWith("Launched", StringComparison.OrdinalIgnoreCase)
                            || key.StartsWith("Time", StringComparison.OrdinalIgnoreCase)
                            || key.StartsWith("Description", StringComparison.OrdinalIgnoreCase)
                            || key.StartsWith("Operating", StringComparison.OrdinalIgnoreCase)
                            || key.StartsWith("Memory", StringComparison.OrdinalIgnoreCase)
                            || key.StartsWith("CPU", StringComparison.OrdinalIgnoreCase)))
                    {
                        fields.Add(new[] { key, LogSupport.Clip(value, 200) });
                        if (key.StartsWith("Description", StringComparison.OrdinalIgnoreCase))
                            description = value;
                    }

                    if (key.StartsWith("Fabric Mods", StringComparison.OrdinalIgnoreCase))
                        mods.AddRange(value.Split(',', StringSplitOptions.RemoveEmptyEntries));
                }

                if (Regex.IsMatch(line, @"^\s+at\s+") && stack.Count < 60)
                    stack.Add(line.Trim());
            }

            var summary = LogTarget.Table(format, "崩溃报告 " + Path.GetFileName(path),
                new[] { "字段", "值" }, fields);

            var builder = new StringBuilder();
            builder.AppendLine(summary);

            if (description is not null)
                builder.AppendLine().AppendLine("结论：" + description);

            if (stack.Count > 0)
            {
                builder.AppendLine().AppendLine("首个堆栈（前 " + stack.Count + " 帧）：");
                foreach (var frame in stack)
                    builder.AppendLine("  " + frame);
            }

            if (mods.Count > 0)
                builder.AppendLine().AppendLine("报告内提及模组 " + mods.Count + " 个");

            return CapabilityResult.Success("崩溃报告解析完成" + Environment.NewLine + builder.ToString());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return CapabilityResult.Fail("LOG_PARSE_CRASH_FAILED", "解析崩溃报告失败：" + ex.Message);
        }
    }

    /// <summary>提取所有异常堆栈并去重。</summary>
    private static CapabilityResult ExtractStack(CapabilityContext context)
    {
        var dedupe = LogSupport.Pick(context.Get("dedupe", "type"),
            new[] { "type", "message", "full" }, "type");
        var format = LogSupport.Pick(context.Get("format", "json"), new[] { "json", "txt", "md" }, "json");

        var plan = LogTarget.TryResolve(context, out var target, out _);
        if (plan is not null)
            return plan;

        if (context.DryRun)
            return CapabilityResult.Planned("将从 " + target.Label + " 提取堆栈并按 " + dedupe + " 去重");

        try
        {
            var lines = LogTarget.ReadLines(target.Path, LogSupport.MaxLines, out _);
            var stacks = new List<(string Head, List<string> Frames)>();

            for (var i = 0; i < lines.Count; i++)
            {
                context.Cancellation.ThrowIfCancellationRequested();
                var line = lines[i];
                if (!LooksLikeExceptionHead(line))
                    continue;

                var frames = new List<string>();
                for (var j = i + 1; j < lines.Count && frames.Count < 40; j++)
                {
                    if (!Regex.IsMatch(lines[j], @"^\s+(at\s+|\.\.\.)"))
                        break;
                    frames.Add(lines[j].Trim());
                }

                stacks.Add((line.Trim(), frames));
            }

            if (stacks.Count == 0)
                return CapabilityResult.Success("日志里没有异常堆栈");

            var grouped = dedupe switch
            {
                "message" => stacks.GroupBy(s => StripLevel(s.Head), StringComparer.OrdinalIgnoreCase),
                "full" => stacks.GroupBy(s => s.Head + "\n" + string.Join("\n", s.Frames),
                    StringComparer.OrdinalIgnoreCase),
                _ => stacks.GroupBy(s => TypeOf(s.Head), StringComparer.OrdinalIgnoreCase),
            };

            var rows = grouped
                .OrderByDescending(group => group.Count())
                .Select(group => (IReadOnlyList<string>)new[]
                {
                    group.Key.Length > 180 ? group.Key[..180] + "…" : group.Key,
                    group.Count().ToString(CultureInfo.InvariantCulture),
                    group.First().Frames.Count.ToString(CultureInfo.InvariantCulture),
                })
                .ToList();

            var body = LogTarget.Table(format, "异常堆栈（" + dedupe + " 去重）" + target.Label,
                new[] { "归类", "出现次数", "帧数" }, rows);

            return CapabilityResult.Success("提取 " + stacks.Count.ToString(CultureInfo.InvariantCulture)
                + " 段堆栈，归并为 " + grouped.Count().ToString(CultureInfo.InvariantCulture) + " 类"
                + Environment.NewLine + body);
        }
        catch (OperationCanceledException)
        {
            return CapabilityResult.Fail("CAP_CANCELLED", "操作已取消");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return CapabilityResult.Fail("LOG_EXTRACT_STACK_FAILED", "提取堆栈失败：" + ex.Message);
        }
    }

    // ------------------------------------------------------------ 对比

    /// <summary>对比两个实例的日志差异。</summary>
    private static CapabilityResult Diff(CapabilityContext context)
    {
        var left = context.Get("instanceId1").Trim();
        var right = context.Get("instanceId2").Trim();
        var mode = LogSupport.Pick(context.Get("mode", "both"),
            new[] { "added", "removed", "both" }, "both");
        var format = LogSupport.Pick(context.Get("format", "txt"), LogSupport.Formats, "txt");

        if (left.Length == 0 || right.Length == 0)
            return CapabilityResult.Fail("LOG_NO_INSTANCE", "需要 instanceId1 与 instanceId2");

        var leftDir = LogTarget.LogDirOf(left);
        var rightDir = LogTarget.LogDirOf(right);
        if (!Directory.Exists(leftDir))
            return CapabilityResult.Fail("LOG_NOT_FOUND", "实例 " + left + " 没有日志目录");
        if (!Directory.Exists(rightDir))
            return CapabilityResult.Fail("LOG_NOT_FOUND", "实例 " + right + " 没有日志目录");

        if (context.DryRun)
            return CapabilityResult.Planned("将对比 " + left + " 与 " + right + " 的日志（" + mode + "）");

        try
        {
            var leftLines = NormalizeSet(leftDir);
            var rightLines = NormalizeSet(rightDir);

            var added = rightLines.Except(leftLines, StringComparer.OrdinalIgnoreCase).ToList();
            var removed = leftLines.Except(rightLines, StringComparer.OrdinalIgnoreCase).ToList();

            var rows = new List<IReadOnlyList<string>>();
            if (mode is "added" or "both")
                foreach (var line in added.Take(100))
                    rows.Add(new[] { "+", LogSupport.Clip(line, 300) });
            if (mode is "removed" or "both")
                foreach (var line in removed.Take(100))
                    rows.Add(new[] { "-", LogSupport.Clip(line, 300) });

            var body = LogTarget.Table(format, "日志对比 " + left + " ↔ " + right,
                new[] { "差异", "行" }, rows);

            return CapabilityResult.Success("仅 " + right + " 有 "
                + added.Count.ToString(CultureInfo.InvariantCulture) + " 行，仅 " + left + " 有 "
                + removed.Count.ToString(CultureInfo.InvariantCulture) + " 行"
                + Environment.NewLine + body);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return CapabilityResult.Fail("LOG_DIFF_FAILED", "对比失败：" + ex.Message);
        }
    }

    // ------------------------------------------------------------ 归档 / 导出

    /// <summary>把实例 logs 目录打包归档。</summary>
    private static CapabilityResult Archive(CapabilityContext context)
    {
        var instanceId = LogTarget.InstanceOf(context);
        if (instanceId.Length == 0)
            return CapabilityResult.Fail("LOG_NO_INSTANCE", "缺少实例 id");

        var since = context.Get("since").Trim();
        DateTime? cutoff = null;
        if (since.Length > 0)
        {
            if (!DateTime.TryParse(since, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var parsed))
                return CapabilityResult.Fail("LOG_BAD_TIME", "since 时间格式无效：" + since);
            cutoff = parsed;
        }

        var files = LogTarget.AllLogsOf(instanceId);
        if (cutoff is not null)
            files = files.Where(file => File.GetLastWriteTime(file) >= cutoff.Value).ToList();

        if (files.Count == 0)
            return CapabilityResult.Fail("LOG_NOT_FOUND", "没有可归档的日志文件");

        var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        var zipPath = Path.Combine(LogTarget.ArchiveDir, "logs-" + instanceId + "-" + stamp + ".zip");

        if (context.DryRun)
            return CapabilityResult.Planned("将把 " + files.Count + " 个日志文件归档到 " + zipPath);

        try
        {
            LogTarget.ZipFiles(files.Select(file => (file, Path.GetFileName(file))), zipPath);
            var size = new FileInfo(zipPath).Length;
            return CapabilityResult.Success("已归档 " + files.Count.ToString(CultureInfo.InvariantCulture)
                + " 个日志文件到 " + zipPath + "（" + LogTarget.SizeText(size) + "）", new[] { zipPath });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return CapabilityResult.Fail("LOG_ARCHIVE_FAILED", "归档失败：" + ex.Message);
        }
    }

    /// <summary>按范围导出日志。</summary>
    private static CapabilityResult Export(CapabilityContext context)
    {
        var format = LogSupport.Pick(context.Get("format", "zip"), new[] { "zip", "txt", "json" }, "zip");
        var scope = LogSupport.Pick(context.Get("scope", "latest"),
            new[] { "latest", "all", "crash", "errors" }, "latest");
        var instanceId = LogTarget.InstanceOf(context);

        if (instanceId.Length == 0)
            return CapabilityResult.Fail("LOG_NO_INSTANCE", "缺少实例 id");

        var files = new List<string>();
        switch (scope)
        {
            case "all":
                files.AddRange(LogTarget.AllLogsOf(instanceId));
                break;
            case "crash":
                var crashDir = LogTarget.CrashDirOf(instanceId);
                if (Directory.Exists(crashDir))
                    files.AddRange(Directory.EnumerateFiles(crashDir, "*", SearchOption.TopDirectoryOnly));
                break;
            case "errors":
                foreach (var file in LogTarget.AllLogsOf(instanceId))
                {
                    var lines = LogSupport.ReadTailBounded(file, 5000, out _);
                    if (lines.Any(line => LogSupport.LevelOf(line) is "error" or "fatal"))
                        files.Add(file);
                }
                break;
            default:
                var logs = LogTarget.AllLogsOf(instanceId);
                if (logs.Count > 0)
                    files.Add(logs[0]);
                break;
        }

        if (files.Count == 0)
            return CapabilityResult.Fail("LOG_NOT_FOUND", "范围内没有可导出的文件（scope=" + scope + "）");

        var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        if (context.DryRun)
            return CapabilityResult.Planned("将把 " + files.Count + " 个文件以 " + format
                + " 导出（scope=" + scope + "）");

        try
        {
            if (format == "zip")
            {
                var zipPath = Path.Combine(LogTarget.ExportDir, "logs-" + scope + "-" + stamp + ".zip");
                LogTarget.ZipFiles(files.Select(file => (file, Path.GetFileName(file))), zipPath);
                return CapabilityResult.Success("已导出 " + files.Count.ToString(CultureInfo.InvariantCulture)
                    + " 个文件到 " + zipPath, new[] { zipPath });
            }

            var merged = new StringBuilder();
            foreach (var file in files)
            {
                context.Cancellation.ThrowIfCancellationRequested();
                merged.AppendLine("===== " + Path.GetFileName(file) + " =====");
                foreach (var line in File.ReadLines(file))
                    merged.AppendLine(line);
            }

            var path = Path.Combine(LogTarget.ExportDir,
                "logs-" + scope + "-" + stamp + (format == "json" ? ".json" : ".txt"));
            var text = format == "json"
                ? JsonSerializer.Serialize(new { scope, files = files.Count, content = merged.ToString() },
                    new JsonSerializerOptions { WriteIndented = true })
                : merged.ToString();

            LogTarget.WriteText(path, text);
            return CapabilityResult.Success("已导出 " + files.Count.ToString(CultureInfo.InvariantCulture)
                + " 个文件到 " + path, new[] { path });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return CapabilityResult.Fail("LOG_EXPORT_FAILED", "导出失败：" + ex.Message);
        }
    }

    /// <summary>按关键字导出片段。</summary>
    private static CapabilityResult ExportSnippet(CapabilityContext context)
    {
        var start = context.Get("start").Trim();
        var end = context.Get("end").Trim();
        var format = LogSupport.Pick(context.Get("format", "txt"), LogSupport.Formats, "txt");

        var plan = LogTarget.TryResolve(context, out var target, out _);
        if (plan is not null)
            return plan;

        if (context.DryRun)
            return CapabilityResult.Planned("将导出 " + target.Label + " 的片段（start="
                + (start.Length == 0 ? "首" : start) + "，end=" + (end.Length == 0 ? "尾" : end) + "）");

        try
        {
            var lines = LogTarget.ReadLines(target.Path, LogSupport.MaxLines, out _);
            var from = ResolveBoundary(lines, start, 0);
            var to = ResolveBoundary(lines, end, lines.Count - 1);
            if (from > to)
                (from, to) = (to, from);

            var slice = lines.Skip(from).Take(to - from + 1).ToList();
            if (slice.Count == 0)
                return CapabilityResult.Success("指定范围里没有内容");

            var rows = slice
                .Select((line, index) => (IReadOnlyList<string>)new[]
                {
                    (from + index + 1).ToString(CultureInfo.InvariantCulture),
                    LogSupport.LevelOf(line),
                    LogSupport.Clip(line, 400),
                })
                .ToList();

            var body = LogTarget.Table(format, "日志片段 " + target.Label,
                new[] { "行号", "级别", "内容" }, rows);

            var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
            var path = Path.Combine(LogTarget.ExportDir, "snippet-" + stamp + ".txt");
            LogTarget.WriteText(path, body);

            return CapabilityResult.Success("已导出第 " + (from + 1).ToString(CultureInfo.InvariantCulture)
                + "–" + (to + 1).ToString(CultureInfo.InvariantCulture) + " 行到 " + path,
                new[] { path });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return CapabilityResult.Fail("LOG_EXPORT_SNIPPET_FAILED", "导出片段失败：" + ex.Message);
        }
    }

    // ------------------------------------------------------------ 运行时指标 / 模组活动

    /// <summary>从日志抽取 JVM / GC / 内存指标。</summary>
    private static CapabilityResult JvmMetrics(CapabilityContext context)
    {
        var format = LogSupport.Pick(context.Get("format", "txt"), LogSupport.Formats, "txt");

        var plan = LogTarget.TryResolve(context, out var target, out _);
        if (plan is not null)
            return plan;

        if (context.DryRun)
            return CapabilityResult.Planned("将从 " + target.Label + " 抽取 JVM 指标");

        try
        {
            var lines = LogTarget.ReadLines(target.Path, LogSupport.MaxLines, out _);
            var gcPauses = new List<double>();
            var heapSamples = new List<long>();
            var warnings = 0;

            foreach (var line in lines)
            {
                context.Cancellation.ThrowIfCancellationRequested();

                var gc = Regex.Match(line, @"GC\s*\((\d+)\)|Full GC|Pause\s+\w+\s+([\d.]+)ms");
                if (gc.Success)
                {
                    var ms = gc.Groups[2].Success
                        ? double.TryParse(gc.Groups[2].Value, NumberStyles.Float,
                            CultureInfo.InvariantCulture, out var parsed) ? parsed : 0
                        : 0;
                    gcPauses.Add(ms);
                }

                var heap = Regex.Match(line, @"heap[^\d]{0,12}(\d+)\s*M[Bi]?/(\d+)\s*M");
                if (heap.Success && long.TryParse(heap.Groups[1].Value, out var used))
                    heapSamples.Add(used);

                if (LogSupport.LevelOf(line) == "warn")
                    warnings++;
            }

            var rows = new List<IReadOnlyList<string>>
            {
                new[] { "GC 事件", gcPauses.Count.ToString(CultureInfo.InvariantCulture) },
                new[] { "GC 平均停顿", gcPauses.Count == 0 ? "—"
                    : gcPauses.Average().ToString("0.0", CultureInfo.InvariantCulture) + " ms" },
                new[] { "GC 最大停顿", gcPauses.Count == 0 ? "—"
                    : gcPauses.Max().ToString("0.0", CultureInfo.InvariantCulture) + " ms" },
                new[] { "堆内存样本", heapSamples.Count.ToString(CultureInfo.InvariantCulture) },
                new[] { "堆峰值", heapSamples.Count == 0 ? "—"
                    : heapSamples.Max().ToString(CultureInfo.InvariantCulture) + " MB" },
                new[] { "警告行", warnings.ToString(CultureInfo.InvariantCulture) },
            };

            var body = LogTarget.Table(format, "JVM 指标 " + target.Label,
                new[] { "指标", "值" }, rows);

            return CapabilityResult.Success("JVM 指标抽取完成" + Environment.NewLine + body);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return CapabilityResult.Fail("LOG_JVM_METRICS_FAILED", "抽取 JVM 指标失败：" + ex.Message);
        }
    }

    /// <summary>按来源统计模组活动量。</summary>
    private static CapabilityResult ModActivity(CapabilityContext context)
    {
        var sortBy = LogSupport.Pick(context.Get("sortBy", "events"),
            new[] { "events", "errors", "time" }, "events");
        var format = LogSupport.Pick(context.Get("format", "txt"), LogSupport.Formats, "txt");

        var plan = LogTarget.TryResolve(context, out var target, out _);
        if (plan is not null)
            return plan;

        if (context.DryRun)
            return CapabilityResult.Planned("将统计 " + target.Label + " 里的模组活动");

        try
        {
            var lines = LogTarget.ReadLines(target.Path, LogSupport.MaxLines, out _);
            var stats = new Dictionary<string, (int Events, int Errors, DateTimeOffset? Last)>(
                StringComparer.OrdinalIgnoreCase);

            foreach (var line in lines)
            {
                context.Cancellation.ThrowIfCancellationRequested();
                var name = ModOf(line, lines, 0);
                if (name.Length == 0)
                    continue;

                var isError = LogSupport.LevelOf(line) is "error" or "fatal";
                var time = LogTarget.TimeOf(line);

                stats[name] = stats.TryGetValue(name, out var existing)
                    ? (existing.Events + 1, existing.Errors + (isError ? 1 : 0), time ?? existing.Last)
                    : (1, isError ? 1 : 0, time);
            }

            if (stats.Count == 0)
                return CapabilityResult.Success("日志里没有识别到模组来源");

            var ordered = sortBy switch
            {
                "errors" => stats.OrderByDescending(pair => pair.Value.Errors),
                "time" => stats.OrderByDescending(pair => pair.Value.Last ?? DateTimeOffset.MinValue),
                _ => stats.OrderByDescending(pair => pair.Value.Events),
            };

            var rows = ordered
                .Take(100)
                .Select(pair => (IReadOnlyList<string>)new[]
                {
                    pair.Key,
                    pair.Value.Events.ToString(CultureInfo.InvariantCulture),
                    pair.Value.Errors.ToString(CultureInfo.InvariantCulture),
                    pair.Value.Last?.LocalDateTime.ToString("MM-dd HH:mm:ss", CultureInfo.InvariantCulture) ?? "—",
                })
                .ToList();

            var body = LogTarget.Table(format, "模组活动 " + target.Label,
                new[] { "来源", "事件", "错误", "最近" }, rows);

            return CapabilityResult.Success("识别到 " + stats.Count.ToString(CultureInfo.InvariantCulture)
                + " 个来源" + Environment.NewLine + body);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return CapabilityResult.Fail("LOG_MOD_ACTIVITY_FAILED", "统计模组活动失败：" + ex.Message);
        }
    }

    // ------------------------------------------------------------ 辅助

    private static string Percent(int part, int total)
        => total <= 0 ? "0%" : (part * 100.0 / total).ToString("0.0", CultureInfo.InvariantCulture) + "%";

    private static string StripLevel(string line)
    {
        var match = Regex.Match(line, @"\[[^\]]*\]\s*");
        return match.Success ? line[match.Length..].Trim() : line.Trim();
    }

    private static string ThreadOf(string line)
    {
        var match = Regex.Match(line, @"\[([^\]]*?)/(Thread-\d+|main|Render thread|Server thread)[^\]]*\]");
        if (match.Success)
            return match.Groups[2].Value;

        var any = Regex.Match(line, @"\[(?:[^\]]*?/)?(Thread-\d+|main)\]");
        return any.Success ? any.Groups[1].Value : "";
    }

    private static string ModOf(string line, IReadOnlyList<string> lines, int index)
    {
        var match = Regex.Match(line, @"\[([A-Za-z0-9_\-\.]{2,40})(?:/|:|\])");
        if (match.Success)
        {
            var name = match.Groups[1].Value;
            if (!name.StartsWith("Thread", StringComparison.OrdinalIgnoreCase)
                && !name.Equals("main", StringComparison.OrdinalIgnoreCase)
                && !name.Equals("Render", StringComparison.OrdinalIgnoreCase)
                && !name.Equals("Server", StringComparison.OrdinalIgnoreCase)
                && !name.StartsWith("Netty", StringComparison.OrdinalIgnoreCase))
                return name;
        }

        return "";
    }

    /// <summary>从异常行里抽出异常类型。</summary>
    private static string TypeOf(string line)
    {
        var match = Regex.Match(line, @"([a-zA-Z_][\w$]*(?:\.[a-zA-Z_][\w$]*)+(?:Exception|Error))");
        if (match.Success)
            return match.Groups[1].Value;

        var simple = Regex.Match(line, @"\b(\w+(?:Exception|Error))\b");
        return simple.Success ? simple.Groups[1].Value : LogSupport.Clip(StripLevel(line), 80);
    }

    private static bool LooksLikeExceptionHead(string line)
    {
        if (line.StartsWith('\t') || line.StartsWith("    at ", StringComparison.Ordinal))
            return false;

        return Regex.IsMatch(line, @"(Exception|Error)(:|\b)")
            || line.Contains("Caused by:", StringComparison.OrdinalIgnoreCase);
    }

    private static HashSet<string> NormalizeSet(string logDir)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in Directory.EnumerateFiles(logDir, "*.log", SearchOption.TopDirectoryOnly))
        {
            foreach (var line in File.ReadLines(file))
            {
                var normalized = LogSupport.Normalize(line);
                if (normalized.Length > 0)
                    set.Add(normalized);
            }
        }

        return set;
    }

    /// <summary>把「行号 / 时间 / 关键字」解析成行下标。</summary>
    private static int ResolveBoundary(IReadOnlyList<string> lines, string raw, int fallback)
    {
        if (raw.Length == 0)
            return fallback;

        if (int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var index))
            return Math.Clamp(index - 1, 0, Math.Max(0, lines.Count - 1));

        for (var i = 0; i < lines.Count; i++)
        {
            if (lines[i].Contains(raw, StringComparison.OrdinalIgnoreCase))
                return i;
        }

        return fallback;
    }
}