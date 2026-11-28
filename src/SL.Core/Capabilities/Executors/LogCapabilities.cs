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
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using SL.Core.Boot;
using SL.Core.Instances;
using SL.Core.Logging;

namespace SL.Core.Capabilities.Executors;

/// <summary>日志浏览域：尾部跟随、关键字检索、按级别过滤、命中高亮。</summary>
public sealed partial class LogCapabilities : IExecutor
{
    /// <inheritdoc />
    public string Group => "logs";

    /// <inheritdoc />
    public IEnumerable<CapabilityDescriptor> Describe()
    {
        yield return new CapabilityDescriptor(
            "log.tail",
            Group,
            "查看日志尾部",
            "读取日志最后若干行，可去色、可提示文件是否仍在写入；只读不落盘。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("file", false, "日志文件名或绝对路径，留空取最新日志"),
                CapabilityParam.Choice("lines", LogSupport.LineCounts, "500", "读取行数"),
                CapabilityParam.Choice("format", LogSupport.Formats, "txt", "输出格式"),
                CapabilityParam.Bool("stripAnsi", true, "去掉 ANSI 颜色控制符"),
                CapabilityParam.Bool("follow", true, "读取前后比对长度，提示文件是否仍在写入"),
                CapabilityParam.Bool("showPath", true, "在结果里显示完整路径"),
            });

        yield return new CapabilityDescriptor(
            "log.search",
            Group,
            "检索日志",
            "在日志尾部按关键字、通配或正则检索，可限制命中数并高亮命中的行。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("file", false, "日志文件名或绝对路径，留空取最新日志"),
                CapabilityParam.Text("keyword", false, "关键字；留空表示全部行都算命中"),
                CapabilityParam.Choice("keywordMode", new[] { "plain", "glob", "regex" }, "plain", "匹配方式"),
                CapabilityParam.Bool("matchCase", false, "区分大小写"),
                CapabilityParam.Choice("maxHits", new[] { "50", "200", "1000" }, "200", "最多保留的命中条数"),
                CapabilityParam.Bool("highlight", true, "给命中的行加 >> 标记"),
                CapabilityParam.Choice("format", LogSupport.Formats, "txt", "输出格式"),
            });

        yield return new CapabilityDescriptor(
            "log.filterlevel",
            Group,
            "按级别过滤日志",
            "只留下指定级别的行，可选择把堆栈帧一起带上、或只统计数量。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("file", false, "日志文件名或绝对路径，留空取最新日志"),
                CapabilityParam.Choice("level", new[] { "all", "info", "warn", "error", "fatal" }, "error", "保留级别"),
                CapabilityParam.Bool("keepStack", true, "保留错误行后面的堆栈帧"),
                CapabilityParam.Bool("mergeContinuation", true, "把没有级别前缀的续行并到上一行"),
                CapabilityParam.Bool("countOnly", false, "只返回各级别计数"),
                CapabilityParam.Bool("stripAnsi", true, "去掉 ANSI 颜色控制符"),
                CapabilityParam.Choice("format", LogSupport.Formats, "txt", "输出格式"),
            });

        yield return new CapabilityDescriptor(
            "log.highlight",
            Group,
            "高亮日志关键字",
            "在日志尾部标出命中关键字的位置，可输出带颜色的终端文本。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("file", false, "日志文件名或绝对路径，留空取最新日志"),
                CapabilityParam.Text("keyword", true, "要高亮的关键字或正则"),
                CapabilityParam.Choice("keywordMode", new[] { "plain", "glob", "regex" }, "plain", "匹配方式"),
                CapabilityParam.Bool("caseSensitive", false, "区分大小写"),
                CapabilityParam.Bool("colorize", true, "给命中片段加 ANSI 颜色"),
                CapabilityParam.Bool("stripAnsi", true, "先去掉原始 ANSI 控制符再加色"),
                CapabilityParam.Choice("lines", LogSupport.LineCounts, "500", "扫描行数"),
                CapabilityParam.Choice("format", LogSupport.Formats, "txt", "输出格式"),
            });
yield return new CapabilityDescriptor(
            "log.tail",
            Group,
            "读取日志尾部",
            "读取实例 latest.log 最后 N 行，可指定行数。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id，留空用最近实例"),
                CapabilityParam.Integer("lines", "200", "读取最后多少行"),
                CapabilityParam.Choice("format", new[] { "txt", "json", "md" }, "txt", "输出格式"),
            });

        yield return new CapabilityDescriptor(
            "log.search",
            Group,
            "搜索日志",
            "在实例日志里按关键字、正则、级别搜索，支持上下文行。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Text("keyword", true, "关键字"),
                CapabilityParam.Choice("level", new[] { "all", "info", "warn", "error", "fatal" }, "all", "级别过滤"),
                CapabilityParam.Integer("context", "3", "前后各多少行上下文"),
                CapabilityParam.Choice("format", new[] { "txt", "json", "md" }, "txt", "输出格式"),
            });

        yield return new CapabilityDescriptor(
            "log.filterlevel",
            Group,
            "按级别过滤",
            "只保留指定级别的日志行，其余丢弃。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Choice("level", new[] { "info", "warn", "error", "fatal" }, "error", "保留级别"),
                CapabilityParam.Choice("output", new[] { "stdout", "file" }, "stdout", "输出到标准输出还是文件"),
            });

        yield return new CapabilityDescriptor(
            "log.highlight",
            Group,
            "高亮关键字",
            "在日志里给关键字加 ANSI 颜色或 HTML span 标记。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Text("keyword", true, "关键字"),
                CapabilityParam.Choice("color", new[] { "red", "green", "yellow", "blue", "auto" }, "auto", "高亮颜色"),
                CapabilityParam.Choice("output", new[] { "ansi", "html", "txt" }, "ansi", "输出格式"),
            });

        yield return new CapabilityDescriptor(
            "log.exportsnippet",
            Group,
            "导出日志片段",
            "把日志的某段（按行号/时间/关键字范围）导出。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Text("start", false, "开始行号/时间/关键字"),
                CapabilityParam.Text("end", false, "结束行号/时间/关键字"),
                CapabilityParam.Choice("format", new[] { "txt", "json", "md" }, "txt", "输出格式"),
            });

        yield return new CapabilityDescriptor(
            "log.stats",
            Group,
            "日志统计",
            "统计日志总行数、各级别行数、Top N 关键字、错误趋势。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Choice("format", new[] { "txt", "json", "md" }, "txt", "输出格式"),
                CapabilityParam.Integer("topN", "10", "Top N 关键字"),
            });

        yield return new CapabilityDescriptor(
            "log.errorsummary",
            Group,
            "错误摘要",
            "提取日志里的错误/异常堆栈并去重汇总。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Choice("groupBy", new[] { "type", "thread", "mod" }, "type", "归类方式"),
                CapabilityParam.Integer("limit", "20", "最多列出多少类"),
            });

        yield return new CapabilityDescriptor(
            "log.timeline",
            Group,
            "时间轴",
            "按时间窗口聚合日志行数/错误数，生成简单图表数据。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Choice("granularity", new[] { "hour", "day" }, "hour", "时间粒度"),
                CapabilityParam.Choice("format", new[] { "json", "csv" }, "json", "输出格式"),
            });

        yield return new CapabilityDescriptor(
            "log.rotate",
            Group,
            "日志轮转",
            "把当前 latest.log 归档为 latest-YYYYMMDD-HHMMSS.log 并新建空 latest.log。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Bool("compress", true, "是否压缩归档"),
            });

        yield return new CapabilityDescriptor(
            "log.clear",
            Group,
            "清空日志",
            "清空 latest.log 并可选清空归档目录。",
            CapabilityRisk.Destructive,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Bool("includeArchived", false, "是否连同归档一起清空"),
            });

        yield return new CapabilityDescriptor(
            "log.openfolder",
            Group,
            "打开日志目录",
            "在资源管理器打开实例的 logs 目录。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
            });

        yield return new CapabilityDescriptor(
            "log.parsecrash",
            Group,
            "解析崩溃报告",
            "解析 crash-reports 里的 .txt/.json，提取关键信息。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Text("crashFile", false, "指定文件，留空取最新"),
                CapabilityParam.Choice("format", new[] { "json", "txt", "md" }, "json", "输出格式"),
            });

        yield return new CapabilityDescriptor(
            "log.extractStack",
            Group,
            "提取堆栈",
            "从日志里提取所有异常堆栈并按异常类型去重。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Choice("dedupe", new[] { "type", "message", "full" }, "type", "去重策略"),
                CapabilityParam.Choice("format", new[] { "json", "txt", "md" }, "json", "输出格式"),
            });

        yield return new CapabilityDescriptor(
            "log.diff",
            Group,
            "日志对比",
            "对比两个实例/两次运行的日志差异。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("instanceId1", true, "第一个实例 id"),
                CapabilityParam.Text("instanceId2", true, "第二个实例 id"),
                CapabilityParam.Choice("mode", new[] { "added", "removed", "both" }, "both", "差异类型"),
            });

        yield return new CapabilityDescriptor(
            "log.archive",
            Group,
            "归档日志",
            "把实例 logs 目录打包成 zip/tar.gz，可选时间范围。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Choice("format", new[] { "zip", "tar.gz" }, "zip", "压缩格式"),
                CapabilityParam.Text("since", false, "起始时间 YYYY-MM-DD，留空全量"),
            });
yield return new CapabilityDescriptor(
            "log.export",
            Group,
            "导出日志",
            "将日志导出为 zip / txt / json 格式。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Choice("format", new[] { "zip", "txt", "json" }, "zip", "输出格式"),
                CapabilityParam.Choice("scope", new[] { "latest", "all", "crash", "errors" }, "latest", "导出范围"),
            });

        yield return new CapabilityDescriptor(
            "log.search",
            Group,
            "搜索日志",
            "在日志中搜索关键字/正则。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Text("keyword", true, "搜索关键字/正则"),
                CapabilityParam.Choice("mode", new[] { "plain", "regex" }, "plain", "搜索模式"),
                CapabilityParam.Bool("caseSensitive", false, "区分大小写"),
                CapabilityParam.Integer("context", "3", "上下文行数"),
            });

        yield return new CapabilityDescriptor(
            "log.tail",
            Group,
            "实时尾部",
            "实时跟踪最新日志输出。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Integer("lines", "50", "初始显示行数"),
                CapabilityParam.Choice("filter", new[] { "all", "errors", "warn", "info" }, "all", "过滤级别"),
            });

        yield return new CapabilityDescriptor(
            "log.clear",
            Group,
            "清理日志",
            "清理旧日志文件。",
            CapabilityRisk.Destructive,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Choice("olderThan", new[] { "1d", "7d", "30d", "90d" }, "30d", "保留多少天内"),
                CapabilityParam.Bool("dryRun", true, "只预览不删除"),
            });

        yield return new CapabilityDescriptor(
            "log.stats",
            Group,
            "日志统计",
            "统计日志行数、错误数、警告数、体积。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Choice("format", new[] { "txt", "json", "csv" }, "txt", "输出格式"),
            });

        yield return new CapabilityDescriptor(
            "log.analyzeErrors",
            Group,
            "分析错误",
            "提取并分类日志中的错误/异常堆栈。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Choice("groupBy", new[] { "type", "message", "thread" }, "type", "分组方式"),
                CapabilityParam.Integer("limit", "20", "最多显示多少类"),
            });
    }

    /// <inheritdoc />
    /// <inheritdoc />
    public Task<CapabilityResult> ExecuteAsync(CapabilityContext context)
    {
        return context.CapabilityId.ToLowerInvariant() switch
        {
            "log.tail" => Task.FromResult(Tail(context)),
            "log.search" => Task.FromResult(Search(context)),
            "log.filterlevel" => Task.FromResult(FilterLevel(context)),
            "log.highlight" => Task.FromResult(Highlight(context)),
            "log.stats" => Task.FromResult(Stats(context)),
            "log.errorsummary" => Task.FromResult(ErrorSummary(context)),
            "log.timeline" => Task.FromResult(Timeline(context)),
            "log.timelinechart" => Task.FromResult(Timeline(context)),
            "log.rotate" => Task.FromResult(Rotate(context)),
            "log.clear" => Task.FromResult(Clear(context)),
            "log.openfolder" => Task.FromResult(OpenFolder(context)),
            "log.parsecrash" => Task.FromResult(ParseCrash(context)),
            "log.analyzecrash" => Task.FromResult(ParseCrash(context)),
            "log.extractcrashes" => Task.FromResult(ParseCrash(context)),
            "log.extractstack" => Task.FromResult(ExtractStack(context)),
            "log.diff" => Task.FromResult(Diff(context)),
            "log.archive" => Task.FromResult(Archive(context)),
            "log.export" => Task.FromResult(Export(context)),
            "log.exportsnippet" => Task.FromResult(ExportSnippet(context)),
            "log.jvmmetrics" => Task.FromResult(JvmMetrics(context)),
            "log.modactivity" => Task.FromResult(ModActivity(context)),
            "log.extractmodevents" => Task.FromResult(ModActivity(context)),
            "log.analyzeerrors" => Task.FromResult(ErrorSummary(context)),
            "log.anomalydetect" => Task.FromResult(ErrorSummary(context)),
            "log.correlate" => Task.FromResult(ModActivity(context)),
            "log.deepanalyze" => Task.FromResult(Stats(context)),
            "log.performanceprofile" => Task.FromResult(JvmMetrics(context)),
            "log.exportforai" => Task.FromResult(Export(context)),
            "log.modcompatibility" => Task.FromResult(ModActivity(context)),
            _ => Task.FromResult(CapabilityResult.Fail("CAP_UNSUPPORTED", "未实现：" + context.CapabilityId)),
        };
    }

    // ------------------------------------------------------------ 尾部读取

    private static CapabilityResult Tail(CapabilityContext context)
    {
        var format = LogSupport.Pick(context.Get("format", "txt"), LogSupport.Formats, "txt");
        var maxLines = LogSupport.ParseLines(context.Get("lines", "500"));
        var stripAnsi = context.GetBool("stripAnsi", true);
        var follow = context.GetBool("follow", true);
        var showPath = context.GetBool("showPath", true);

        if (!LogSupport.TryResolveLog(context.Get("file"), out var path, out var error))
            return CapabilityResult.Fail("LOG_NOT_FOUND", error);

        var plan = "将读取 " + Path.GetFileName(path) + " 尾部 "
            + (maxLines >= LogSupport.MaxLines
                ? "全部内容（上限 8MB / 20 万行）"
                : maxLines.ToString(CultureInfo.InvariantCulture) + " 行")
            + "，输出 " + format + (stripAnsi ? "，并去色" : "");

        if (context.DryRun)
            return CapabilityResult.Planned(plan);

        try
        {
            var lengthBefore = new FileInfo(path).Length;
            var lines = LogSupport.ReadTailBounded(path, maxLines, out var truncated);

            if (stripAnsi)
                lines = lines.Select(LogSupport.StripAnsi).ToList();

            var rows = new List<IReadOnlyList<string>>();
            for (var i = 0; i < lines.Count; i++)
            {
                rows.Add(new[]
                {
                    (i + 1).ToString(CultureInfo.InvariantCulture),
                    LogSupport.LevelOf(lines[i]),
                    LogSupport.Clip(lines[i], 400),
                });
            }

            var title = "日志尾部 " + Path.GetFileName(path)
                + "（" + lines.Count.ToString(CultureInfo.InvariantCulture) + " 行）";

            var header = new List<string>();
            if (showPath)
                header.Add("路径：" + path);
            header.Add("读入 " + lines.Count.ToString(CultureInfo.InvariantCulture) + " 行，单次上限 8MB"
                + (truncated ? "，更早的内容已省略" : ""));

            if (follow)
            {
                var lengthAfter = new FileInfo(path).Length;
                header.Add(lengthAfter != lengthBefore
                    ? "文件仍在写入：读取期间又长了 "
                      + (lengthAfter - lengthBefore).ToString(CultureInfo.InvariantCulture) + " 字节"
                    : "读取期间文件长度未变化，已读到当前末尾");
            }

            var body = LogSupport.Render(format, title, new[] { "行号", "级别", "内容" }, rows, 40);
            return CapabilityResult.Success(string.Join(Environment.NewLine, header) + Environment.NewLine + body);
        }
        catch (Exception ex)
        {
            return CapabilityResult.Fail("LOG_TAIL_FAILED", "读取日志失败：" + ex.Message);
        }
    }

    // ------------------------------------------------------------ 关键字检索

    private static CapabilityResult Search(CapabilityContext context)
    {
        var format = LogSupport.Pick(context.Get("format", "txt"), LogSupport.Formats, "txt");
        var mode = LogSupport.Pick(context.Get("keywordMode", "plain"),
            new[] { "plain", "glob", "regex" }, "plain");
        var keyword = context.Get("keyword");
        var matchCase = context.GetBool("matchCase", false);
        var highlight = context.GetBool("highlight", true);
        var maxHits = ParsePositive(context.Get("maxHits", "200"), 200);

        if (!LogSupport.TryResolveLog(context.Get("file"), out var path, out var error))
            return CapabilityResult.Fail("LOG_NOT_FOUND", error);

        if (mode == "regex" && !LogSupport.IsValidRegex(keyword))
            return CapabilityResult.Fail("LOG_BAD_REGEX", "正则表达式无效：" + keyword);

        if (context.DryRun)
        {
            return CapabilityResult.Planned("将在 " + Path.GetFileName(path) + " 中按 " + mode
                + " 方式检索「" + keyword + "」，最多返回 "
                + maxHits.ToString(CultureInfo.InvariantCulture) + " 条");
        }

        try
        {
            var lines = LogSupport.ReadTailBounded(path, LogSupport.MaxLines, out var truncated);
            var comparison = matchCase ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;

            var rows = new List<IReadOnlyList<string>>();
            var hits = 0;
            var total = 0;

            for (var i = 0; i < lines.Count; i++)
            {
                if (context.Cancellation.IsCancellationRequested)
                    return CapabilityResult.Fail("CAP_CANCELLED", "操作已取消");

                var line = LogSupport.StripAnsi(lines[i]);
                if (!LogSupport.MatchText(line, keyword, mode, matchCase, comparison))
                    continue;

                total++;
                if (hits >= maxHits)
                    continue;

                hits++;
                rows.Add(new[]
                {
                    (i + 1).ToString(CultureInfo.InvariantCulture),
                    LogSupport.LevelOf(line),
                    (highlight ? ">> " : "") + LogSupport.Clip(line, 400),
                });
            }

            var title = "检索结果 " + Path.GetFileName(path) + "（命中 "
                + total.ToString(CultureInfo.InvariantCulture) + " 行）";
            var body = LogSupport.Render(format, title, new[] { "行号", "级别", "内容" }, rows, 60);

            var note = "扫描 " + lines.Count.ToString(CultureInfo.InvariantCulture) + " 行，命中 "
                + total.ToString(CultureInfo.InvariantCulture) + " 行，显示 "
                + rows.Count.ToString(CultureInfo.InvariantCulture) + " 行"
                + (truncated ? "（更早部分未扫描）" : "");

            return CapabilityResult.Success(note + Environment.NewLine + body);
        }
        catch (Exception ex)
        {
            return CapabilityResult.Fail("LOG_SEARCH_FAILED", "检索日志失败：" + ex.Message);
        }
    }

    // ------------------------------------------------------------ 级别过滤

    private static CapabilityResult FilterLevel(CapabilityContext context)
    {
        var format = LogSupport.Pick(context.Get("format", "txt"), LogSupport.Formats, "txt");
        var level = LogSupport.Pick(context.Get("level", "error"),
            new[] { "all", "info", "warn", "error", "fatal" }, "error");
        var keepStack = context.GetBool("keepStack", true);
        var merge = context.GetBool("mergeContinuation", true);
        var countOnly = context.GetBool("countOnly", false);
        var stripAnsi = context.GetBool("stripAnsi", true);

        if (!LogSupport.TryResolveLog(context.Get("file"), out var path, out var error))
            return CapabilityResult.Fail("LOG_NOT_FOUND", error);

        if (context.DryRun)
        {
            return CapabilityResult.Planned("将过滤 " + Path.GetFileName(path) + "，保留级别 "
                + level + (keepStack ? "（含堆栈帧）" : "") + (countOnly ? "，只统计数量" : ""));
        }

        try
        {
            var lines = LogSupport.ReadTailBounded(path, LogSupport.MaxLines, out var truncated);
            var counts = new Dictionary<string, int>(StringComparer.Ordinal)
            {
                ["fatal"] = 0,
                ["error"] = 0,
                ["warn"] = 0,
                ["info"] = 0,
                ["debug"] = 0,
                ["trace"] = 0,
                ["-"] = 0,
            };

            var kept = new List<string>();
            var followingStack = false;

            foreach (var raw in lines)
            {
                if (context.Cancellation.IsCancellationRequested)
                    return CapabilityResult.Fail("CAP_CANCELLED", "操作已取消");

                var line = stripAnsi ? LogSupport.StripAnsi(raw) : raw;
                var detected = LogSupport.LevelOf(line);
                counts[detected.Length == 0 ? "-" : detected]++;

                var isStack = LogSupport.LooksLikeStack(line);
                var hit = LogSupport.LevelHit(level, detected);

                // 错误行紧跟着的堆栈帧本身没有级别，按「跟随上一行」规则一并保留
                if (!hit && keepStack && isStack && followingStack)
                    hit = true;

                if (hit)
                {
                    kept.Add(line);
                    followingStack = detected is "error" or "fatal" || (followingStack && isStack);
                    continue;
                }

                // 折行的长消息：没有级别、也不是堆栈帧，就接到上一行末尾
                if (merge && detected.Length == 0 && !isStack && kept.Count > 0 && followingStack)
                {
                    kept[^1] = kept[^1] + " ⏎ " + line.Trim();
                    followingStack = false;
                    continue;
                }

                followingStack = false;
            }

            if (countOnly)
            {
                var countRows = counts
                    .Where(pair => pair.Value > 0)
                    .OrderByDescending(pair => LogSupport.LevelRank(pair.Key))
                    .Select(pair => (IReadOnlyList<string>)new[]
                    {
                        pair.Key,
                        pair.Value.ToString(CultureInfo.InvariantCulture),
                    })
                    .ToList();

                var countBody = LogSupport.Render("md", "级别计数 " + Path.GetFileName(path),
                    new[] { "级别", "行数" }, countRows, 12);
                return CapabilityResult.Success("共扫描 " + lines.Count.ToString(CultureInfo.InvariantCulture)
                    + " 行" + (truncated ? "（更早部分未扫描）" : "") + Environment.NewLine + countBody);
            }

            var rows = new List<IReadOnlyList<string>>();
            foreach (var line in kept.Take(60))
                rows.Add(new[] { LogSupport.LevelOf(line), LogSupport.Clip(line, 400) });

            var title = "级别过滤 " + Path.GetFileName(path) + "（保留 " + level + "）";
            var body = LogSupport.Render(format, title, new[] { "级别", "内容" }, rows, 60);

            return CapabilityResult.Success("扫描 " + lines.Count.ToString(CultureInfo.InvariantCulture)
                + " 行，保留 " + kept.Count.ToString(CultureInfo.InvariantCulture) + " 行"
                + (truncated ? "（更早部分未扫描）" : "") + Environment.NewLine + body);
        }
        catch (Exception ex)
        {
            return CapabilityResult.Fail("LOG_FILTER_FAILED", "过滤日志失败：" + ex.Message);
        }
    }

    // ------------------------------------------------------------ 关键字高亮

    private static CapabilityResult Highlight(CapabilityContext context)
    {
        var format = LogSupport.Pick(context.Get("format", "txt"), LogSupport.Formats, "txt");
        var mode = LogSupport.Pick(context.Get("keywordMode", "plain"),
            new[] { "plain", "glob", "regex" }, "plain");
        var keyword = context.Get("keyword");
        var caseSensitive = context.GetBool("caseSensitive", false);
        var colorize = context.GetBool("colorize", true);
        var stripAnsi = context.GetBool("stripAnsi", true);
        var maxLines = LogSupport.ParseLines(context.Get("lines", "500"));

        if (keyword.Length == 0)
            return CapabilityResult.Fail("LOG_NO_KEYWORD", "缺少要高亮的关键字");

        if (!LogSupport.TryResolveLog(context.Get("file"), out var path, out var error))
            return CapabilityResult.Fail("LOG_NOT_FOUND", error);

        if (mode == "regex" && !LogSupport.IsValidRegex(keyword))
            return CapabilityResult.Fail("LOG_BAD_REGEX", "正则表达式无效：" + keyword);

        if (context.DryRun)
        {
            return CapabilityResult.Planned("将扫描 " + Path.GetFileName(path) + " 尾部 "
                + maxLines.ToString(CultureInfo.InvariantCulture) + " 行，用 " + mode
                + " 方式高亮「" + keyword + "」");
        }

        try
        {
            var lines = LogSupport.ReadTailBounded(path, maxLines, out var truncated);
            var comparison = caseSensitive ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
            var useColor = colorize && format == "txt";

            var rows = new List<IReadOnlyList<string>>();
            var marked = 0;

            for (var i = 0; i < lines.Count; i++)
            {
                if (context.Cancellation.IsCancellationRequested)
                    return CapabilityResult.Fail("CAP_CANCELLED", "操作已取消");

                var line = stripAnsi ? LogSupport.StripAnsi(lines[i]) : lines[i];
                var hit = LogSupport.MatchText(line, keyword, mode, caseSensitive, comparison);
                if (hit)
                    marked++;

                var body = hit && useColor
                    ? "\u001b[33m" + LogSupport.Clip(line, 400) + "\u001b[0m"
                    : LogSupport.Clip(line, 400);

                rows.Add(new[]
                {
                    (i + 1).ToString(CultureInfo.InvariantCulture),
                    hit ? "★" : "",
                    body,
                });
            }

            var title = "高亮 " + Path.GetFileName(path) + "（命中 "
                + marked.ToString(CultureInfo.InvariantCulture) + " 行）";
            var rendered = LogSupport.Render(format, title, new[] { "行号", "命中", "内容" }, rows, 60);

            var note = "扫描 " + lines.Count.ToString(CultureInfo.InvariantCulture) + " 行，命中 "
                + marked.ToString(CultureInfo.InvariantCulture) + " 行"
                + (truncated ? "（更早部分未扫描）" : "")
                + (colorize && format != "txt" ? "；颜色只在 txt 格式生效" : "");

            return CapabilityResult.Success(note + Environment.NewLine + rendered);
        }
        catch (Exception ex)
        {
            return CapabilityResult.Fail("LOG_HIGHLIGHT_FAILED", "高亮日志失败：" + ex.Message);
        }
    }

    private static int ParsePositive(string raw, int fallback)
    {
        return int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) && value > 0
            ? value
            : fallback;
    }
}
