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
using System.Globalization;
using System.IO;
using System.Text;
using SL.Core.Boot;

namespace SL.Core.Capabilities.Executors;

/// <summary>日志洞察域：片段导出、统计、错误汇总、时间线。</summary>
public sealed class LogInsightCapabilities : IExecutor
{
    /// <inheritdoc />
    public string Group => "logs";

    /// <inheritdoc />
    public IEnumerable<CapabilityDescriptor> Describe()
    {
        yield return new CapabilityDescriptor(
            "log.exportSnippet",
            Group,
            "导出日志片段",
            "把命中的日志行连同上下文导出成文件，可指定格式与重名处理方式。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("file", false, "日志文件名或绝对路径，留空取最新日志"),
                CapabilityParam.Text("keyword", false, "只导出含该关键字的行；留空导出尾部全部"),
                CapabilityParam.Choice("lines", LogSupport.LineCounts, "500", "扫描行数"),
                CapabilityParam.Bool("includeContext", true, "附带命中行前后各 2 行"),
                CapabilityParam.Bool("withHeader", true, "在片段开头写明来源与时间"),
                CapabilityParam.Choice("overwrite", new[] { "skip", "replace", "rename" }, "rename", "重名处理"),
                CapabilityParam.Choice("format", LogSupport.Formats, "md", "导出格式"),
                CapabilityParam.Text("out", false, "导出文件名，留空自动按时间命名"),
            });

        yield return new CapabilityDescriptor(
            "log.stats",
            Group,
            "日志统计",
            "按级别、分钟、小时或线程统计行数分布，并给出最常见的行。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("file", false, "日志文件名或绝对路径，留空取最新日志"),
                CapabilityParam.Choice("groupBy", new[] { "level", "minute", "hour", "thread" }, "level", "统计维度"),
                CapabilityParam.Bool("includeTop", true, "附带每个分组的典型行"),
                CapabilityParam.Bool("stripAnsi", true, "去掉 ANSI 颜色控制符"),
                CapabilityParam.Bool("countBlank", false, "把空行也计入统计"),
                CapabilityParam.Choice("format", LogSupport.Formats, "md", "输出格式"),
            });

        yield return new CapabilityDescriptor(
            "log.errorSummary",
            Group,
            "错误汇总",
            "把错误/致命行归类去重，输出出现次数与代表性样例。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("file", false, "日志文件名或绝对路径，留空取最新日志"),
                CapabilityParam.Choice("topN", new[] { "5", "10", "20" }, "10", "最多显示多少类错误"),
                CapabilityParam.Bool("normalize", true, "把数字与时间统一替换后再归类"),
                CapabilityParam.Bool("includeStack", true, "附带每类错误的第一条堆栈帧"),
                CapabilityParam.Bool("dedupe", true, "完全相同的内容只统计一次"),
                CapabilityParam.Choice("format", LogSupport.Formats, "md", "输出格式"),
            });

        yield return new CapabilityDescriptor(
            "log.timeline",
            Group,
            "日志时间线",
            "按分钟/小时/天聚合成时间线，可只统计某级别并标出错误密度。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("file", false, "日志文件名或绝对路径，留空取最新日志"),
                CapabilityParam.Choice("bucket", new[] { "minute", "hour", "day" }, "hour", "时间桶粒度"),
                CapabilityParam.Choice("level", new[] { "all", "info", "warn", "error", "fatal" }, "all", "只统计该级别"),
                CapabilityParam.Bool("markErrors", true, "额外统计每个时间桶里的错误行数"),
                CapabilityParam.Bool("stripAnsi", true, "去掉 ANSI 颜色控制符"),
                CapabilityParam.Choice("format", LogSupport.Formats, "md", "输出格式"),
            });
    }

    /// <inheritdoc />
    public Task<CapabilityResult> ExecuteAsync(CapabilityContext context)
    {
        return context.CapabilityId.ToLowerInvariant() switch
        {
            "log.exportsnippet" => Task.FromResult(ExportSnippet(context)),
            "log.stats" => Task.FromResult(Stats(context)),
            "log.errorsummary" => Task.FromResult(ErrorSummary(context)),
            "log.timeline" => Task.FromResult(Timeline(context)),
            _ => Task.FromResult(CapabilityResult.Fail("CAP_UNSUPPORTED", "未实现：" + context.CapabilityId)),
        };
    }

    // ------------------------------------------------------------ 片段导出

    private static CapabilityResult ExportSnippet(CapabilityContext context)
    {
        var format = LogSupport.Pick(context.Get("format", "md"), LogSupport.Formats, "md");
        var maxLines = LogSupport.ParseLines(context.Get("lines", "500"));
        var includeContext = context.GetBool("includeContext", true);
        var withHeader = context.GetBool("withHeader", true);
        var overwrite = LogSupport.Pick(context.Get("overwrite", "rename"),
            new[] { "skip", "replace", "rename" }, "rename");
        var keyword = context.Get("keyword");
        var requested = context.Get("out");

        if (requested.Length > 0 && LogSupport.HasTraversal(requested))
            return CapabilityResult.Fail("LOG_BAD_OUT", "导出文件名包含 .. 片段，已拒绝：" + requested);

        if (!LogSupport.TryResolveLog(context.Get("file"), out var path, out var error))
            return CapabilityResult.Fail("LOG_NOT_FOUND", error);

        var extension = format switch
        {
            "json" => ".json",
            "csv" => ".csv",
            "md" => ".md",
            _ => ".txt",
        };

        var name = requested.Length > 0 ? requested : "snippet-" + LogSupport.Stamp() + extension;
        if (Path.GetExtension(name).Length == 0)
            name += extension;

        var dir = Path.Combine(Runtime.LogDir, "exports");
        var target = Path.Combine(dir, Path.GetFileName(name));

        if (context.DryRun)
        {
            return CapabilityResult.Planned("将把 " + Path.GetFileName(path) + " 尾部 "
                + maxLines.ToString(CultureInfo.InvariantCulture) + " 行里"
                + (keyword.Length > 0 ? "含「" + keyword + "」的行" : "的全部行")
                + (includeContext ? "（带前后 2 行上下文）" : "")
                + " 导出为 " + format + " 文件：" + target
                + "（重名策略 " + overwrite + "）");
        }

        try
        {
            var lines = LogSupport.ReadTailBounded(path, maxLines, out var truncated);
            var hitIndexes = new List<int>();

            for (var i = 0; i < lines.Count; i++)
            {
                var line = LogSupport.StripAnsi(lines[i]);
                if (keyword.Length == 0 || line.Contains(keyword, StringComparison.OrdinalIgnoreCase))
                    hitIndexes.Add(i);
            }

            var picked = new SortedSet<int>();
            foreach (var index in hitIndexes)
            {
                if (!includeContext)
                {
                    picked.Add(index);
                    continue;
                }

                for (var offset = -2; offset <= 2; offset++)
                {
                    var at = index + offset;
                    if (at >= 0 && at < lines.Count)
                        picked.Add(at);
                }
            }

            var rows = new List<IReadOnlyList<string>>();
            foreach (var index in picked)
            {
                var line = LogSupport.StripAnsi(lines[index]);
                rows.Add(new[]
                {
                    (index + 1).ToString(CultureInfo.InvariantCulture),
                    LogSupport.LevelOf(line),
                    LogSupport.Clip(line, 600),
                });
            }

            var title = "日志片段 " + Path.GetFileName(path) + "（命中 "
                + hitIndexes.Count.ToString(CultureInfo.InvariantCulture) + " 行）";

            var body = new StringBuilder();
            if (withHeader)
            {
                body.AppendLine("来源：" + path);
                body.AppendLine("导出时间：" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture));
                body.AppendLine("关键字：" + (keyword.Length > 0 ? keyword : "（全部）"));
                body.AppendLine("行数：" + rows.Count.ToString(CultureInfo.InvariantCulture)
                    + (truncated ? "（扫描时更早部分已省略）" : ""));
                body.AppendLine();
            }

            body.AppendLine(LogSupport.Render(format, title, new[] { "行号", "级别", "内容" }, rows, 200));

            var finalTarget = ResolveConflict(target, overwrite, out var skipped);
            if (skipped)
                return CapabilityResult.Success("目标文件已存在，按 skip 策略跳过导出：" + target);

            Directory.CreateDirectory(dir);
            File.WriteAllText(finalTarget, body.ToString(), new UTF8Encoding(false));

            return CapabilityResult.Success("已导出 " + rows.Count.ToString(CultureInfo.InvariantCulture)
                + " 行日志片段到 " + finalTarget, new[] { finalTarget });
        }
        catch (Exception ex)
        {
            return CapabilityResult.Fail("LOG_EXPORT_FAILED", "导出日志片段失败：" + ex.Message);
        }
    }

    // ------------------------------------------------------------ 统计

    private static CapabilityResult Stats(CapabilityContext context)
    {
        var format = LogSupport.Pick(context.Get("format", "md"), LogSupport.Formats, "md");
        var groupBy = LogSupport.Pick(context.Get("groupBy", "level"),
            new[] { "level", "minute", "hour", "thread" }, "level");
        var includeTop = context.GetBool("includeTop", true);
        var stripAnsi = context.GetBool("stripAnsi", true);
        var countBlank = context.GetBool("countBlank", false);

        if (!LogSupport.TryResolveLog(context.Get("file"), out var path, out var error))
            return CapabilityResult.Fail("LOG_NOT_FOUND", error);

        if (context.DryRun)
            return CapabilityResult.Planned("将按 " + groupBy + " 统计 " + Path.GetFileName(path) + " 的行数分布");

        try
        {
            var lines = LogSupport.ReadTailBounded(path, LogSupport.MaxLines, out var truncated);
            var buckets = new Dictionary<string, (int Count, string Sample)>(StringComparer.Ordinal);
            var blank = 0;

            foreach (var raw in lines)
            {
                if (context.Cancellation.IsCancellationRequested)
                    return CapabilityResult.Fail("CAP_CANCELLED", "操作已取消");

                var line = stripAnsi ? LogSupport.StripAnsi(raw) : raw;
                if (line.Trim().Length == 0)
                {
                    blank++;
                    if (!countBlank)
                        continue;
                }

                var key = BucketKey(line, groupBy);
                if (buckets.TryGetValue(key, out var bucket))
                    buckets[key] = (bucket.Count + 1, bucket.Sample);
                else
                    buckets[key] = (1, LogSupport.Clip(line, 200));
            }

            var headers = new List<string> { BucketName(groupBy), "行数", "占比" };
            if (includeTop)
                headers.Add("典型行");

            var rows = new List<IReadOnlyList<string>>();
            foreach (var pair in buckets.OrderByDescending(item => item.Value.Count))
            {
                var share = lines.Count == 0
                    ? "0%"
                    : ((double)pair.Value.Count * 100 / lines.Count).ToString("0.0", CultureInfo.InvariantCulture) + "%";
                var row = new List<string>
                {
                    pair.Key.Length == 0 ? "（无）" : pair.Key,
                    pair.Value.Count.ToString(CultureInfo.InvariantCulture),
                    share,
                };
                if (includeTop)
                    row.Add(pair.Value.Sample);
                rows.Add(row);
            }

            var title = "日志统计 " + Path.GetFileName(path) + "（按 " + groupBy + "）";
            var body = LogSupport.Render(format, title, headers, rows, 60);

            var note = "共扫描 " + lines.Count.ToString(CultureInfo.InvariantCulture) + " 行，空行 "
                + blank.ToString(CultureInfo.InvariantCulture) + " 行，分组 "
                + buckets.Count.ToString(CultureInfo.InvariantCulture) + " 个"
                + (truncated ? "（更早部分未扫描）" : "");

            return CapabilityResult.Success(note + Environment.NewLine + body);
        }
        catch (Exception ex)
        {
            return CapabilityResult.Fail("LOG_STATS_FAILED", "统计日志失败：" + ex.Message);
        }
    }

    // ------------------------------------------------------------ 错误汇总

    private static CapabilityResult ErrorSummary(CapabilityContext context)
    {
        var format = LogSupport.Pick(context.Get("format", "md"), LogSupport.Formats, "md");
        var topN = ParsePositive(context.Get("topN", "10"), 10);
        var normalize = context.GetBool("normalize", true);
        var includeStack = context.GetBool("includeStack", true);
        var dedupe = context.GetBool("dedupe", true);

        if (!LogSupport.TryResolveLog(context.Get("file"), out var path, out var error))
            return CapabilityResult.Fail("LOG_NOT_FOUND", error);

        if (context.DryRun)
            return CapabilityResult.Planned("将汇总 " + Path.GetFileName(path) + " 里的错误/致命行，最多 "
                + topN.ToString(CultureInfo.InvariantCulture) + " 类");

        try
        {
            var lines = LogSupport.ReadTailBounded(path, LogSupport.MaxLines, out var truncated);
            var groups = new Dictionary<string, (int Count, string Sample, string Stack)>(StringComparer.Ordinal);
            var errors = 0;

            for (var i = 0; i < lines.Count; i++)
            {
                if (context.Cancellation.IsCancellationRequested)
                    return CapabilityResult.Fail("CAP_CANCELLED", "操作已取消");

                var line = LogSupport.StripAnsi(lines[i]);
                var level = LogSupport.LevelOf(line);
                if (level is not ("error" or "fatal"))
                    continue;

                errors++;
                var key = normalize ? LogSupport.Normalize(line) : line;
                if (!dedupe)
                    key = key + " || " + i.ToString(CultureInfo.InvariantCulture);

                var stack = "";
                if (includeStack)
                {
                    for (var j = i + 1; j < lines.Count && j <= i + 4; j++)
                    {
                        if (LogSupport.LooksLikeStack(lines[j]))
                        {
                            stack = LogSupport.Clip(LogSupport.StripAnsi(lines[j]).Trim(), 200);
                            break;
                        }
                    }
                }

                if (groups.TryGetValue(key, out var group))
                    groups[key] = (group.Count + 1, group.Sample, group.Stack.Length > 0 ? group.Stack : stack);
                else
                    groups[key] = (1, LogSupport.Clip(line, 240), stack);
            }

            if (groups.Count == 0)
            {
                return CapabilityResult.Success("未发现错误或致命级别的行：" + path
                    + (truncated ? "（只扫描了尾部，更早部分未看）" : ""));
            }

            var headers = new List<string> { "次数", "错误分类", "样例" };
            if (includeStack)
                headers.Add("首帧");

            var rows = new List<IReadOnlyList<string>>();
            foreach (var pair in groups.OrderByDescending(item => item.Value.Count).Take(topN))
            {
                var row = new List<string>
                {
                    pair.Value.Count.ToString(CultureInfo.InvariantCulture),
                    pair.Key.Length > 160 ? pair.Key[..159] + "…" : pair.Key,
                    pair.Value.Sample,
                };
                if (includeStack)
                    row.Add(pair.Value.Stack.Length > 0 ? pair.Value.Stack : "（无堆栈）");
                rows.Add(row);
            }

            var title = "错误汇总 " + Path.GetFileName(path);
            var body = LogSupport.Render(format, title, headers, rows, topN);

            return CapabilityResult.Success("错误行 " + errors.ToString(CultureInfo.InvariantCulture)
                + " 行，归类后 " + groups.Count.ToString(CultureInfo.InvariantCulture) + " 类，显示前 "
                + rows.Count.ToString(CultureInfo.InvariantCulture) + " 类"
                + (truncated ? "（更早部分未扫描）" : "") + Environment.NewLine + body);
        }
        catch (Exception ex)
        {
            return CapabilityResult.Fail("LOG_ERRORSUM_FAILED", "汇总错误失败：" + ex.Message);
        }
    }

    // ------------------------------------------------------------ 时间线

    private static CapabilityResult Timeline(CapabilityContext context)
    {
        var format = LogSupport.Pick(context.Get("format", "md"), LogSupport.Formats, "md");
        var bucket = LogSupport.Pick(context.Get("bucket", "hour"),
            new[] { "minute", "hour", "day" }, "hour");
        var level = LogSupport.Pick(context.Get("level", "all"),
            new[] { "all", "info", "warn", "error", "fatal" }, "all");
        var markErrors = context.GetBool("markErrors", true);
        var stripAnsi = context.GetBool("stripAnsi", true);

        if (!LogSupport.TryResolveLog(context.Get("file"), out var path, out var error))
            return CapabilityResult.Fail("LOG_NOT_FOUND", error);

        if (context.DryRun)
        {
            return CapabilityResult.Planned("将把 " + Path.GetFileName(path) + " 按 " + bucket
                + " 聚合成时间线" + (level == "all" ? "" : "，只统计 " + level + " 级别"));
        }

        try
        {
            var lines = LogSupport.ReadTailBounded(path, LogSupport.MaxLines, out var truncated);
            var buckets = new Dictionary<string, int>(StringComparer.Ordinal);
            var errors = new Dictionary<string, int>(StringComparer.Ordinal);
            var scanned = 0;

            foreach (var raw in lines)
            {
                if (context.Cancellation.IsCancellationRequested)
                    return CapabilityResult.Fail("CAP_CANCELLED", "操作已取消");

                var line = stripAnsi ? LogSupport.StripAnsi(raw) : raw;
                var detected = LogSupport.LevelOf(line);
                if (!LogSupport.LevelHit(level, detected))
                    continue;

                scanned++;
                var key = BucketKey(line, bucket);
                buckets[key] = buckets.TryGetValue(key, out var count) ? count + 1 : 1;

                if (markErrors && detected is "error" or "fatal")
                    errors[key] = errors.TryGetValue(key, out var errCount) ? errCount + 1 : 1;
            }

            var headers = new List<string> { bucket == "day" ? "日期" : "时间桶", "行数" };
            if (markErrors)
                headers.Add("错误");

            var rows = new List<IReadOnlyList<string>>();
            foreach (var pair in buckets.OrderBy(item => item.Key, StringComparer.Ordinal))
            {
                var row = new List<string>
                {
                    pair.Key.Length == 0 ? "（无时间戳）" : pair.Key,
                    pair.Value.ToString(CultureInfo.InvariantCulture),
                };
                if (markErrors)
                {
                    errors.TryGetValue(pair.Key, out var errs);
                    row.Add(errs.ToString(CultureInfo.InvariantCulture));
                }

                rows.Add(row);
            }

            var title = "日志时间线 " + Path.GetFileName(path) + "（" + bucket + "）";
            var body = LogSupport.Render(format, title, headers, rows, 80);

            return CapabilityResult.Success("时间桶 " + buckets.Count.ToString(CultureInfo.InvariantCulture)
                + " 个，统计 " + scanned.ToString(CultureInfo.InvariantCulture) + " 行"
                + (truncated ? "（更早部分未扫描）" : "") + Environment.NewLine + body);
        }
        catch (Exception ex)
        {
            return CapabilityResult.Fail("LOG_TIMELINE_FAILED", "生成时间线失败：" + ex.Message);
        }
    }

    // ------------------------------------------------------------ 公用

    private static string BucketName(string groupBy)
    {
        return groupBy switch
        {
            "minute" => "分钟",
            "hour" => "小时",
            "day" => "日期",
            "thread" => "线程",
            _ => "级别",
        };
    }

    private static string BucketKey(string line, string groupBy)
    {
        switch (groupBy)
        {
            case "minute":
                return TimeToken(line, 5);
            case "hour":
                return TimeToken(line, 2);
            case "day":
                return DateToken(line);
            case "thread":
                return ThreadToken(line);
            default:
                var level = LogSupport.LevelOf(line);
                return level.Length == 0 ? "unknown" : level;
        }
    }

    /// <summary>取行内第一个 HH:mm:ss / HH:mm 片段的前 length 个字符（5=分钟，2=小时）。</summary>
    private static string TimeToken(string line, int length)
    {
        for (var i = 0; i + 4 < line.Length; i++)
        {
            if (char.IsDigit(line[i]) && char.IsDigit(line[i + 1]) && line[i + 2] == ':'
                && char.IsDigit(line[i + 3]) && char.IsDigit(line[i + 4]))
            {
                return line.Substring(i, length);
            }
        }

        return "";
    }

    /// <summary>取行内的 yyyy-MM-dd 日期片段。</summary>
    private static string DateToken(string line)
    {
        for (var i = 0; i + 9 < line.Length; i++)
        {
            if (char.IsDigit(line[i]) && char.IsDigit(line[i + 1]) && char.IsDigit(line[i + 2])
                && char.IsDigit(line[i + 3]) && line[i + 4] == '-'
                && char.IsDigit(line[i + 5]) && char.IsDigit(line[i + 6]) && line[i + 7] == '-'
                && char.IsDigit(line[i + 8]) && char.IsDigit(line[i + 9]))
            {
                return line.Substring(i, 10);
            }
        }

        return "";
    }

    /// <summary>取 [线程名/LEVEL] 里的线程名。</summary>
    private static string ThreadToken(string line)
    {
        var open = line.IndexOf('[', StringComparison.Ordinal);
        if (open < 0)
            return "";
        var close = line.IndexOf(']', open + 1);
        if (close < 0)
            return "";

        var inner = line.Substring(open + 1, close - open - 1);
        var slash = inner.IndexOf('/', StringComparison.Ordinal);
        return slash > 0 ? inner[..slash].Trim() : inner.Trim();
    }

    /// <summary>重名处理：skip 表示不动，replace 覆盖，rename 找一个不冲突的名字。</summary>
    private static string ResolveConflict(string target, string policy, out bool skipped)
    {
        skipped = false;
        if (!File.Exists(target))
            return target;

        switch (policy)
        {
            case "skip":
                skipped = true;
                return target;
            case "replace":
                return target;
            default:
                var dir = Path.GetDirectoryName(target) ?? ".";
                var stem = Path.GetFileNameWithoutExtension(target);
                var ext = Path.GetExtension(target);
                for (var index = 2; index < 1000; index++)
                {
                    var candidate = Path.Combine(dir, stem + "-" + index.ToString(CultureInfo.InvariantCulture) + ext);
                    if (!File.Exists(candidate))
                        return candidate;
                }

                return Path.Combine(dir, stem + "-" + LogSupport.Stamp() + ext);
        }
    }

    private static int ParsePositive(string raw, int fallback)
        => int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) && value > 0
            ? value
            : fallback;
}
