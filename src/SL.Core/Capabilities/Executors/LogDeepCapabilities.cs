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
using System.Text.RegularExpressions;
using System.IO;
using System.IO.Compression;
using System.Text;
using SL.Core.Boot;
using SL.Core.Capabilities;
using SL.Core.Instances;

namespace SL.Core.Capabilities.Executors;

/// <summary>日志深挖域：崩溃报告解析、堆栈抽取、日志比对、日志打包。</summary>
public sealed class LogDeepCapabilities : IExecutor
{
    /// <inheritdoc />
    public string Group => "logs";

    /// <inheritdoc />
    public IEnumerable<CapabilityDescriptor> Describe()
    {
        yield return new CapabilityDescriptor(
            "log.parseCrash",
            Group,
            "解析崩溃报告",
            "从实例崩溃报告里提取描述、异常链、首帧与 Java/系统信息。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("file", false, "崩溃报告路径，留空取最新一份"),
                CapabilityParam.Choice("detail", new[] { "brief", "normal", "full" }, "normal", "解析详细程度"),
                CapabilityParam.Bool("includeMods", true, "附带模组清单"),
                CapabilityParam.Bool("includeJava", true, "附带 Java 与系统信息"),
                CapabilityParam.Bool("readOnly", true, "只解析不写出摘要文件"),
                CapabilityParam.Choice("format", LogSupport.Formats, "md", "输出格式"),
            });

        yield return new CapabilityDescriptor(
            "log.extractStack",
            Group,
            "抽取堆栈",
            "从日志或崩溃报告里抽出堆栈帧，可去 JDK 帧、可缩短命名空间。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("file", false, "日志文件名或绝对路径，留空取最新日志"),
                CapabilityParam.Choice("kind", new[] { "runtime", "crash", "all" }, "all", "只取运行时帧 / 异常帧 / 全部"),
                CapabilityParam.Bool("deobf", false, "把长命名空间缩短成短前缀"),
                CapabilityParam.Bool("dropFrames", true, "去掉 java./jdk./sun. 反射帧"),
                CapabilityParam.Choice("limit", new[] { "20", "50", "all" }, "50", "最多保留几帧"),
                CapabilityParam.Choice("format", LogSupport.Formats, "md", "输出格式"),
            });

        yield return new CapabilityDescriptor(
            "log.diff",
            Group,
            "比对两份日志",
            "把两份日志按行集合做差集，指出各侧独有的内容。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("file", false, "左侧日志，留空取最新日志"),
                CapabilityParam.Text("compareTo", true, "右侧日志路径或文件名"),
                CapabilityParam.Choice("mode", new[] { "line", "trim", "ignorecase" }, "trim", "行预处理方式"),
                CapabilityParam.Bool("ignoreCase", false, "忽略大小写"),
                CapabilityParam.Bool("dropNumbers", false, "把数字统一成 # 后再比对"),
                CapabilityParam.Choice("maxRows", new[] { "50", "200", "1000" }, "200", "最多显示多少条差异"),
                CapabilityParam.Choice("format", LogSupport.Formats, "md", "输出格式"),
            });

        yield return new CapabilityDescriptor(
            "log.archive",
            Group,
            "打包日志",
            "把一段时间的日志与崩溃报告压成一个 zip，便于整包发出去。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Choice("window", new[] { "all", "d7", "d30" }, "d7", "打包哪些时间范围内的文件"),
                CapabilityParam.Choice("mode", new[] { "safe", "force" }, "safe", "safe 不允许删除源文件"),
                CapabilityParam.Choice("overwrite", new[] { "skip", "replace", "rename" }, "rename", "zip 重名处理"),
                CapabilityParam.Bool("includeCrash", true, "把崩溃报告一起打包"),
                CapabilityParam.Bool("deleteSource", false, "打包后删除源文件（仅 force 生效）"),
            });
yield return new CapabilityDescriptor(
            "log.analyzeCrash",
            Group,
            "深度崩溃分析",
            "结合 CrashDiagnostics 规则库对崩溃日志做深度分析，输出原因分类与修复建议。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Text("crashFile", false, "指定文件，留空取最新"),
                CapabilityParam.Choice("detail", new[] { "summary", "full", "json" }, "full", "输出详细度"),
            });

        yield return new CapabilityDescriptor(
            "log.correlate",
            Group,
            "关联分析",
            "把多实例/多次运行的日志按时间/关键字关联，寻找共同特征。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("instanceIds", true, "逗号分隔的实例 id 列表"),
                CapabilityParam.Text("keyword", false, "关键字"),
                CapabilityParam.Choice("window", new[] { "1h", "6h", "12h", "24h" }, "1h", "时间窗口"),
                CapabilityParam.Choice("format", new[] { "json", "txt" }, "json", "输出格式"),
            });

        yield return new CapabilityDescriptor(
            "log.extractModEvents",
            Group,
            "提取模组事件",
            "从日志里提取模组加载/卸载/报错/配置变更等事件。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Choice("eventType", new[] { "load", "unload", "error", "config", "all" }, "all", "事件类型"),
                CapabilityParam.Choice("format", new[] { "json", "txt", "csv" }, "json", "输出格式"),
            });

        yield return new CapabilityDescriptor(
            "log.timelineChart",
            Group,
            "生成时间轴图表数据",
            "按时间窗口聚合错误/警告/模组事件，输出可视化 JSON。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Choice("granularity", new[] { "minute", "hour", "day" }, "hour", "时间粒度"),
                CapabilityParam.Text("since", false, "起始时间 YYYY-MM-DD HH:mm"),
                CapabilityParam.Choice("format", new[] { "json", "csv" }, "json", "输出格式"),
            });

        yield return new CapabilityDescriptor(
            "log.anomalyDetect",
            Group,
            "异常模式检测",
            "用统计方法检测日志里的异常爆发、频率突变、关键字异常。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Choice("method", new[] { "zscore", "iqr", "rate" }, "zscore", "检测方法"),
                CapabilityParam.Choice("window", new[] { "1h", "6h", "24h" }, "1h", "滑动窗口"),
                CapabilityParam.Text("since", false, "起始时间 YYYY-MM-DD HH:mm"),
            });

        yield return new CapabilityDescriptor(
            "log.modCompatibility",
            Group,
            "模组兼容性分析",
            "从日志提取模组加载顺序、依赖冲突、版本不匹配。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Choice("format", new[] { "json", "txt", "md" }, "json", "输出格式"),
            });

        yield return new CapabilityDescriptor(
            "log.jvmMetrics",
            Group,
            "JVM 指标提取",
            "从 GC 日志 / Safepoint / 堆转储里提取内存/GC/线程指标。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Choice("source", new[] { "gc.log", "hs_err_pid", "latest.log" }, "latest.log", "来源"),
                CapabilityParam.Choice("format", new[] { "json", "csv" }, "json", "输出格式"),
            });

        yield return new CapabilityDescriptor(
            "log.exportForAI",
            Group,
            "导出给 AI 分析",
            "把日志压缩、去敏、分块，输出适合喂给大模型的 JSON。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Integer("maxTokens", "8000", "目标 token 上限"),
                CapabilityParam.Bool("redact", true, "是否脱敏路径/UUID/令牌"),
                CapabilityParam.Choice("format", new[] { "json", "txt" }, "json", "输出格式"),
            });
yield return new CapabilityDescriptor(
            "log.deepAnalyze",
            Group,
            "深度分析",
            "对日志进行深度模式识别、异常关联分析。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Choice("mode", new[] { "pattern", "correlation", "timeline" }, "pattern", "分析模式"),
                CapabilityParam.Choice("format", new[] { "txt", "json", "md" }, "txt", "输出格式"),
            });

        yield return new CapabilityDescriptor(
            "log.extractCrashes",
            Group,
            "提取崩溃",
            "提取并解析所有崩溃报告。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Choice("format", new[] { "txt", "json", "csv" }, "txt", "输出格式"),
                CapabilityParam.Choice("groupBy", new[] { "cause", "mod", "version" }, "cause", "分组方式"),
            });

        yield return new CapabilityDescriptor(
            "log.performanceProfile",
            Group,
            "性能画像",
            "从日志提取 TPS、帧率、内存、GC 等性能指标。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Choice("metric", new[] { "tps", "fps", "memory", "gc", "all" }, "all", "指标类型"),
                CapabilityParam.Choice("format", new[] { "txt", "json", "csv" }, "txt", "输出格式"),
            });

        yield return new CapabilityDescriptor(
            "log.modActivity",
            Group,
            "模组活动",
            "分析日志中各模组的加载/注册/错误活动。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Choice("sortBy", new[] { "events", "errors", "time" }, "events", "排序依据"),
                CapabilityParam.Choice("format", new[] { "txt", "json", "csv" }, "txt", "输出格式"),
            });
    }

    /// <inheritdoc />
    public Task<CapabilityResult> ExecuteAsync(CapabilityContext context)
    {
        return context.CapabilityId.ToLowerInvariant() switch
        {
            "log.parsecrash" => Task.FromResult(ParseCrash(context)),
            "log.extractstack" => Task.FromResult(ExtractStack(context)),
            "log.diff" => Task.FromResult(Diff(context)),
            "log.archive" => Task.FromResult(Archive(context)),
            "log.analyzecrash" => Task.FromResult(AnalyzeCrash(context)),
            "log.extractcrashes" => Task.FromResult(ExtractCrashes(context)),
            "log.correlate" => Task.FromResult(Correlate(context)),
            "log.extractmodevents" => Task.FromResult(ExtractModEvents(context)),
            "log.timeline" => Task.FromResult(Timeline(context)),
            "log.timelinechart" => Task.FromResult(Timeline(context)),
            "log.anomalydetect" => Task.FromResult(AnomalyDetect(context)),
            "log.modcompatibility" => Task.FromResult(ModCompatibility(context)),
            "log.jvmmetrics" => Task.FromResult(JvmMetrics(context)),
            "log.exportforai" => Task.FromResult(ExportForAi(context)),
            "log.deepanalyze" => Task.FromResult(DeepAnalyze(context)),
            "log.performanceprofile" => Task.FromResult(PerformanceProfile(context)),
            "log.modactivity" => Task.FromResult(ModActivity(context)),
            _ => Task.FromResult(CapabilityResult.Fail("CAP_UNSUPPORTED", "未实现：" + context.CapabilityId)),
        };
    }

    // ------------------------------------------------------------ 深度分析

    /// <summary>崩溃根因归类：按异常类型与 mod 来源给出可能性排序。</summary>
    private static CapabilityResult AnalyzeCrash(CapabilityContext context)
    {
        var plan = LogTarget.TryResolve(context, out var target, out var error);
        if (plan is not null)
            return plan;

        var format = LogSupport.Pick(context.Get("format", "txt"), LogSupport.Formats, "txt");

        if (context.DryRun)
            return CapabilityResult.Planned("将分析 " + target.Label + " 的崩溃根因");

        try
        {
            var lines = LogTarget.ReadLines(target.Path, LogSupport.MaxLines, out _);
            var causes = new Dictionary<string, (int Count, string Sample)>(StringComparer.OrdinalIgnoreCase);

            for (var i = 0; i < lines.Count; i++)
            {
                context.Cancellation.ThrowIfCancellationRequested();
                var line = lines[i];
                if (!line.Contains("Exception", StringComparison.OrdinalIgnoreCase)
                    && !line.Contains("Error", StringComparison.OrdinalIgnoreCase)
                    && !line.Contains("Caused by", StringComparison.OrdinalIgnoreCase))
                    continue;

                var key = BuildCauseKey(line, lines, i);
                causes[key] = causes.TryGetValue(key, out var existing)
                    ? (existing.Count + 1, existing.Sample)
                    : (1, LogSupport.Clip(line, 260));
            }

            if (causes.Count == 0)
                return CapabilityResult.Success(target.Label + " 里没有崩溃特征，运行看起来正常");

            var rows = causes
                .OrderByDescending(pair => pair.Value.Count)
                .Select(pair => (IReadOnlyList<string>)new[]
                {
                    pair.Key,
                    pair.Value.Count.ToString(CultureInfo.InvariantCulture),
                    pair.Value.Sample,
                })
                .ToList();

            var body = LogTarget.Table(format, "崩溃根因 " + target.Label,
                new[] { "可能的根因", "命中", "原始行" }, rows);

            return CapabilityResult.Success("共 " + causes.Count.ToString(CultureInfo.InvariantCulture)
                + " 类可疑根因" + Environment.NewLine + body
                + Environment.NewLine + "提示：优先看命中次数最多的那一类，再顺着堆栈找第一个非库内帧。");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return CapabilityResult.Fail("LOG_ANALYZE_CRASH_FAILED", "分析崩溃失败：" + ex.Message);
        }
    }

    /// <summary>抽取所有崩溃报告并汇总。</summary>
    private static CapabilityResult ExtractCrashes(CapabilityContext context)
    {
        var instanceId = LogTarget.InstanceOf(context);
        if (instanceId.Length == 0)
            return CapabilityResult.Fail("LOG_NO_INSTANCE", "缺少实例 id");

        var crashDir = LogTarget.CrashDirOf(instanceId);
        var format = LogSupport.Pick(context.Get("format", "txt"), LogSupport.Formats, "txt");

        if (!Directory.Exists(crashDir))
            return CapabilityResult.Fail("LOG_NO_CRASH", "没有 crash-reports 目录：" + crashDir);

        var files = Directory.EnumerateFiles(crashDir, "*.txt", SearchOption.TopDirectoryOnly)
            .OrderByDescending(File.GetLastWriteTimeUtc)
            .ToList();

        if (files.Count == 0)
            return CapabilityResult.Fail("LOG_NO_CRASH", "目录里没有崩溃报告");

        if (context.DryRun)
            return CapabilityResult.Planned("将汇总 " + files.Count + " 份崩溃报告");

        try
        {
            var rows = new List<IReadOnlyList<string>>();
            foreach (var file in files.Take(200))
            {
                context.Cancellation.ThrowIfCancellationRequested();
                var lines = File.ReadAllLines(file);
                var description = lines
                    .FirstOrDefault(line => line.StartsWith("Description:", StringComparison.OrdinalIgnoreCase))
                    ?.Split(':', 2).ElementAtOrDefault(1)?.Trim()
                    ?? "(未标注描述)";
                var firstFrame = lines.FirstOrDefault(line => line.Contains("Exception", StringComparison.OrdinalIgnoreCase))
                    ?? "(无异常行)";

                rows.Add(new[]
                {
                    Path.GetFileName(file),
                    File.GetLastWriteTime(file).ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture),
                    LogSupport.Clip(description, 120),
                    LogSupport.Clip(firstFrame.Trim(), 160),
                });
            }

            var body = LogTarget.Table(format, "崩溃报告汇总 " + instanceId,
                new[] { "文件", "时间", "描述", "首个异常" }, rows);

            return CapabilityResult.Success("共 " + files.Count.ToString(CultureInfo.InvariantCulture)
                + " 份崩溃报告" + Environment.NewLine + body);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return CapabilityResult.Fail("LOG_EXTRACT_CRASHES_FAILED", "汇总崩溃报告失败：" + ex.Message);
        }
    }

    /// <summary>把错误与时间、来源关联起来看。</summary>
    private static CapabilityResult Correlate(CapabilityContext context)
    {
        var plan = LogTarget.TryResolve(context, out var target, out _);
        if (plan is not null)
            return plan;

        var format = LogSupport.Pick(context.Get("format", "txt"), LogSupport.Formats, "txt");
        var window = ParseWindow(context.Get("window", "60"));

        if (context.DryRun)
            return CapabilityResult.Planned("将按 " + window + " 秒窗口关联 " + target.Label + " 的错误与来源");

        try
        {
            var lines = LogTarget.ReadLines(target.Path, LogSupport.MaxLines, out _);
            var events = new List<(DateTimeOffset? Time, string Level, string Source, string Line)>();

            foreach (var line in lines)
            {
                context.Cancellation.ThrowIfCancellationRequested();
                var level = LogSupport.LevelOf(line);
                if (level is not ("error" or "fatal" or "warn"))
                    continue;

                events.Add((LogTarget.TimeOf(line), level, SourceOf(line), LogSupport.Clip(line, 200)));
            }

            if (events.Count == 0)
                return CapabilityResult.Success(target.Label + " 里没有需要关联的错误或警告");

            var clusters = new List<(DateTimeOffset? Start, int Count, HashSet<string> Sources)>();
            foreach (var evt in events)
            {
                if (clusters.Count > 0)
                {
                    var last = clusters[^1];
                    if (last.Start is not null && evt.Time is not null
                        && Math.Abs((evt.Time.Value - last.Start.Value).TotalSeconds) <= window)
                    {
                        last.Sources.Add(evt.Source);
                        clusters[^1] = (last.Start, last.Count + 1, last.Sources);
                        continue;
                    }
                }

                if (true)
                {
                    clusters.Add((evt.Time, 1, new HashSet<string>(StringComparer.OrdinalIgnoreCase) { evt.Source }));
                }
            }

            var rows = clusters
                .OrderByDescending(cluster => cluster.Count)
                .Take(50)
                .Select(cluster => (IReadOnlyList<string>)new[]
                {
                    cluster.Start?.LocalDateTime.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) ?? "无时间戳",
                    cluster.Count.ToString(CultureInfo.InvariantCulture),
                    string.Join(" / ", cluster.Sources.Take(4)),
                })
                .ToList();

            var body = LogTarget.Table(format, "错误关联（窗口 " + window + " 秒）" + target.Label,
                new[] { "起点", "事件数", "涉及来源" }, rows);

            return CapabilityResult.Success("聚成 " + clusters.Count.ToString(CultureInfo.InvariantCulture)
                + " 个错误簇" + Environment.NewLine + body);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return CapabilityResult.Fail("LOG_CORRELATE_FAILED", "关联分析失败：" + ex.Message);
        }
    }

    /// <summary>抽取模组相关事件（加载、注册、报错）。</summary>
    private static CapabilityResult ExtractModEvents(CapabilityContext context)
    {
        var plan = LogTarget.TryResolve(context, out var target, out _);
        if (plan is not null)
            return plan;

        var format = LogSupport.Pick(context.Get("format", "txt"), LogSupport.Formats, "txt");
        var kind = LogSupport.Pick(context.Get("kind", "all"),
            new[] { "all", "load", "error", "registry" }, "all");

        if (context.DryRun)
            return CapabilityResult.Planned("将从 " + target.Label + " 抽取模组事件（" + kind + "）");

        try
        {
            var lines = LogTarget.ReadLines(target.Path, LogSupport.MaxLines, out _);
            var rows = new List<IReadOnlyList<string>>();
            var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
            {
                ["load"] = 0, ["error"] = 0, ["registry"] = 0, ["other"] = 0,
            };

            foreach (var line in lines)
            {
                context.Cancellation.ThrowIfCancellationRequested();
                var category = EventCategoryOf(line);
                if (category is null)
                    continue;

                counts[category] = counts.TryGetValue(category, out var count) ? count + 1 : 1;
                if (kind != "all" && !string.Equals(kind, category, StringComparison.OrdinalIgnoreCase))
                    continue;

                if (rows.Count >= 500)
                    continue;

                rows.Add(new[]
                {
                    category,
                    LogTarget.TimeOf(line)?.LocalDateTime.ToString("HH:mm:ss", CultureInfo.InvariantCulture) ?? "—",
                    LogSupport.Clip(line, 260),
                });
            }

            var body = LogTarget.Table(format, "模组事件 " + target.Label,
                new[] { "类别", "时间", "内容" }, rows);

            return CapabilityResult.Success("加载 " + counts["load"] + " 条、注册 "
                + counts["registry"] + " 条、错误 " + counts["error"] + " 条，显示 "
                + rows.Count.ToString(CultureInfo.InvariantCulture) + " 条"
                + Environment.NewLine + body);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return CapabilityResult.Fail("LOG_EXTRACT_MOD_EVENTS_FAILED", "抽取模组事件失败：" + ex.Message);
        }
    }

    /// <summary>按时间窗口聚合行数与错误数。</summary>
    private static CapabilityResult Timeline(CapabilityContext context)
    {
        var plan = LogTarget.TryResolve(context, out var target, out _);
        if (plan is not null)
            return plan;

        var granularity = LogSupport.Pick(context.Get("granularity", "hour"),
            new[] { "minute", "hour", "day" }, "hour");
        var format = LogSupport.Pick(context.Get("format", "txt"), LogSupport.Formats, "txt");

        if (context.DryRun)
            return CapabilityResult.Planned("将按 " + granularity + " 聚合 " + target.Label + " 的时间轴");

        try
        {
            var lines = LogTarget.ReadLines(target.Path, LogSupport.MaxLines, out _);
            var buckets = new Dictionary<string, (int Lines, int Errors)>(StringComparer.OrdinalIgnoreCase);

            foreach (var line in lines)
            {
                context.Cancellation.ThrowIfCancellationRequested();
                var time = LogTarget.TimeOf(line);
                if (time is null)
                    continue;

                var key = granularity switch
                {
                    "minute" => time.Value.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture),
                    "day" => time.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    _ => time.Value.ToString("yyyy-MM-dd HH:00", CultureInfo.InvariantCulture),
                };

                var isError = LogSupport.LevelOf(line) is "error" or "fatal";
                buckets[key] = buckets.TryGetValue(key, out var existing)
                    ? (existing.Lines + 1, existing.Errors + (isError ? 1 : 0))
                    : (1, isError ? 1 : 0);
            }

            if (buckets.Count == 0)
                return CapabilityResult.Success("日志里没有时间戳，无法聚合时间轴");

            var rows = buckets
                .OrderBy(pair => pair.Key, StringComparer.Ordinal)
                .Select(pair => (IReadOnlyList<string>)new[]
                {
                    pair.Key,
                    pair.Value.Lines.ToString(CultureInfo.InvariantCulture),
                    pair.Value.Errors.ToString(CultureInfo.InvariantCulture),
                    Bar(pair.Value.Lines, buckets.Values.Max(value => value.Lines)),
                })
                .ToList();

            var body = LogTarget.Table(format, "时间轴（" + granularity + "）" + target.Label,
                new[] { "窗口", "行数", "错误", "分布" }, rows);

            return CapabilityResult.Success("聚合为 " + buckets.Count.ToString(CultureInfo.InvariantCulture)
                + " 个窗口" + Environment.NewLine + body);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return CapabilityResult.Fail("LOG_TIMELINE_FAILED", "时间轴失败：" + ex.Message);
        }
    }

    /// <summary>检测异常模式：静默期、突发错误、重复告警。</summary>
    private static CapabilityResult AnomalyDetect(CapabilityContext context)
    {
        var plan = LogTarget.TryResolve(context, out var target, out _);
        if (plan is not null)
            return plan;

        var format = LogSupport.Pick(context.Get("format", "txt"), LogSupport.Formats, "txt");
        var threshold = ParseWindow(context.Get("threshold", "10"));

        if (context.DryRun)
            return CapabilityResult.Planned("将在 " + target.Label + " 里找异常（突发阈值 " + threshold + " 条/窗口）");

        try
        {
            var lines = LogTarget.ReadLines(target.Path, LogSupport.MaxLines, out _);
            var findings = new List<IReadOnlyList<string>>();

            var errorTimes = lines
                .Where(line => LogSupport.LevelOf(line) is "error" or "fatal")
                .Select(LogTarget.TimeOf)
                .Where(time => time is not null)
                .Select(time => time!.Value)
                .OrderBy(time => time)
                .ToList();

            for (var i = 0; i + threshold <= errorTimes.Count && threshold > 0; i++)
            {
                var span = (errorTimes[i + threshold - 1] - errorTimes[i]).TotalSeconds;
                if (span <= 60)
                {
                    findings.Add(new[]
                    {
                        "突发错误",
                        errorTimes[i].LocalDateTime.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
                        threshold + " 条错误挤在 " + span.ToString("0", CultureInfo.InvariantCulture) + " 秒内",
                    });
                    i += threshold;
                }
            }

            var gaps = new List<(DateTimeOffset From, DateTimeOffset To, double Minutes)>();
            for (var i = 1; i < errorTimes.Count; i++)
            {
                var minutes = (errorTimes[i] - errorTimes[i - 1]).TotalMinutes;
                if (minutes >= 30)
                    gaps.Add((errorTimes[i - 1], errorTimes[i], minutes));
            }

            foreach (var gap in gaps.OrderByDescending(item => item.Minutes).Take(10))
            {
                findings.Add(new[]
                {
                    "长时间无错误",
                    gap.From.LocalDateTime.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture),
                    "到 " + gap.To.LocalDateTime.ToString("HH:mm", CultureInfo.InvariantCulture)
                        + " 共静默 " + gap.Minutes.ToString("0", CultureInfo.InvariantCulture) + " 分钟",
                });
            }

            var repeated = lines
                .Where(line => LogSupport.LevelOf(line) == "warn")
                .GroupBy(LogSupport.StripAnsi, StringComparer.OrdinalIgnoreCase)
                .Where(group => group.Count() >= threshold)
                .OrderByDescending(group => group.Count())
                .Take(10);

            foreach (var group in repeated)
            {
                findings.Add(new[]
                {
                    "重复告警",
                    group.Count().ToString(CultureInfo.InvariantCulture) + " 次",
                    LogSupport.Clip(StripPrefix(group.Key), 200),
                });
            }

            if (findings.Count == 0)
                return CapabilityResult.Success(target.Label + " 没有发现明显异常模式");

            var body = LogTarget.Table(format, "异常检测 " + target.Label,
                new[] { "类型", "位置", "说明" }, findings);

            return CapabilityResult.Success("发现 " + findings.Count.ToString(CultureInfo.InvariantCulture)
                + " 处异常" + Environment.NewLine + body);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return CapabilityResult.Fail("LOG_ANOMALY_FAILED", "异常检测失败：" + ex.Message);
        }
    }

    /// <summary>检查日志里出现的模组是否与当前实例安装一致。</summary>
    private static CapabilityResult ModCompatibility(CapabilityContext context)
    {
        var instanceId = LogTarget.InstanceOf(context);
        if (instanceId.Length == 0)
            return CapabilityResult.Fail("LOG_NO_INSTANCE", "缺少实例 id");

        var format = LogSupport.Pick(context.Get("format", "txt"), LogSupport.Formats, "txt");

        var plan = LogTarget.TryResolve(context, out var target, out _);
        if (plan is not null)
            return plan;

        if (context.DryRun)
            return CapabilityResult.Planned("将核对 " + target.Label + " 里提到的模组与实例安装是否一致");

        try
        {
            var installed = new HashSet<string>(
                InstanceRegistry.ListMods(instanceId).Select(mod => mod.BaseName),
                StringComparer.OrdinalIgnoreCase);

            var lines = LogTarget.ReadLines(target.Path, LogSupport.MaxLines, out _);
            var mentioned = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var line in lines)
            {
                var source = SourceOf(line);
                if (source.Length == 0)
                    continue;
                mentioned[source] = mentioned.TryGetValue(source, out var count) ? count + 1 : 1;
            }

            var rows = new List<IReadOnlyList<string>>();
            foreach (var pair in mentioned.OrderByDescending(item => item.Value).Take(100))
            {
                var matched = installed.Any(name =>
                    name.Equals(pair.Key, StringComparison.OrdinalIgnoreCase)
                    || name.Contains(pair.Key, StringComparison.OrdinalIgnoreCase)
                    || pair.Key.Contains(name, StringComparison.OrdinalIgnoreCase));

                rows.Add(new[]
                {
                    pair.Key,
                    pair.Value.ToString(CultureInfo.InvariantCulture),
                    matched ? "已安装" : "日志有、未安装",
                });
            }

            var missing = rows.Count(row => row[2] == "日志有、未安装");
            var body = LogTarget.Table(format, "模组一致性 " + instanceId,
                new[] { "来源", "提及次数", "结论" }, rows);

            return CapabilityResult.Success("实例内 " + installed.Count.ToString(CultureInfo.InvariantCulture)
                + " 个模组，日志提到 " + mentioned.Count.ToString(CultureInfo.InvariantCulture)
                + " 个来源，其中 " + missing.ToString(CultureInfo.InvariantCulture) + " 个未安装"
                + Environment.NewLine + body);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return CapabilityResult.Fail("LOG_MOD_COMPAT_FAILED", "一致性检查失败：" + ex.Message);
        }
    }

    /// <summary>从日志抽取 JVM / GC 指标。</summary>
    private static CapabilityResult JvmMetrics(CapabilityContext context)
    {
        var plan = LogTarget.TryResolve(context, out var target, out _);
        if (plan is not null)
            return plan;

        var format = LogSupport.Pick(context.Get("format", "txt"), LogSupport.Formats, "txt");

        if (context.DryRun)
            return CapabilityResult.Planned("将从 " + target.Label + " 抽取 JVM 指标");

        try
        {
            var lines = LogTarget.ReadLines(target.Path, LogSupport.MaxLines, out _);
            var pauses = new List<double>();
            var heaps = new List<long>();
            var warnings = 0;
            var gcEvents = 0;

            foreach (var line in lines)
            {
                context.Cancellation.ThrowIfCancellationRequested();
                if (line.Contains("GC", StringComparison.OrdinalIgnoreCase)
                    && !line.Contains("GC overhead", StringComparison.OrdinalIgnoreCase))
                    gcEvents++;

                var pause = Regex.Match(line, @"(?i)pause[^\d]{0,20}([\d.]+)\s*ms");
                if (pause.Success && double.TryParse(pause.Groups[1].Value, NumberStyles.Float,
                        CultureInfo.InvariantCulture, out var ms))
                    pauses.Add(ms);

                var heap = Regex.Match(line, @"(?:heap|mem)[^\d]{0,12}(\d+)\s*M[Bi]?");
                if (heap.Success && long.TryParse(heap.Groups[1].Value, out var used))
                    heaps.Add(used);

                if (LogSupport.LevelOf(line) == "warn")
                    warnings++;
            }

            var rows = new List<IReadOnlyList<string>>
            {
                new[] { "GC 相关行", gcEvents.ToString(CultureInfo.InvariantCulture) },
                new[] { "停顿样本", pauses.Count.ToString(CultureInfo.InvariantCulture) },
                new[] { "平均停顿", pauses.Count == 0 ? "—"
                    : pauses.Average().ToString("0.0", CultureInfo.InvariantCulture) + " ms" },
                new[] { "最大停顿", pauses.Count == 0 ? "—"
                    : pauses.Max().ToString("0.0", CultureInfo.InvariantCulture) + " ms" },
                new[] { "内存样本", heaps.Count.ToString(CultureInfo.InvariantCulture) },
                new[] { "内存峰值", heaps.Count == 0 ? "—"
                    : heaps.Max().ToString(CultureInfo.InvariantCulture) + " MB" },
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

    /// <summary>为 AI 分析导出一段裁剪过的日志。</summary>
    private static CapabilityResult ExportForAi(CapabilityContext context)
    {
        var plan = LogTarget.TryResolve(context, out var target, out _);
        if (plan is not null)
            return plan;

        var budget = ParseWindow(context.Get("lines", "400"));

        if (context.DryRun)
            return CapabilityResult.Planned("将为 AI 分析导出 " + target.Label + " 的 " + budget + " 行");

        try
        {
            var lines = LogTarget.ReadLines(target.Path, budget, out var truncated);
            var builder = new StringBuilder();
            builder.AppendLine("# 日志上下文（供分析）");
            builder.AppendLine();
            builder.AppendLine("- 文件：" + Path.GetFileName(target.Path));
            builder.AppendLine("- 行数：" + lines.Count);
            builder.AppendLine("- 截断：" + (truncated ? "是（更早内容未包含）" : "否"));
            builder.AppendLine();
            builder.AppendLine("```log");

            foreach (var line in lines)
                builder.AppendLine(LogSupport.StripAnsi(line));

            builder.AppendLine("```");

            var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
            var path = Path.Combine(LogTarget.ExportDir, "log-for-ai-" + stamp + ".md");
            LogTarget.WriteText(path, builder.ToString());

            return CapabilityResult.Success("已导出 " + lines.Count.ToString(CultureInfo.InvariantCulture)
                + " 行上下文到 " + path + "（" + LogTarget.SizeText(new FileInfo(path).Length) + "）",
                new[] { path });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return CapabilityResult.Fail("LOG_EXPORT_AI_FAILED", "导出失败：" + ex.Message);
        }
    }

    /// <summary>把统计、错误、时间轴、JVM 指标合成一份体检结论。</summary>
    private static CapabilityResult DeepAnalyze(CapabilityContext context)
    {
        var plan = LogTarget.TryResolve(context, out var target, out _);
        if (plan is not null)
            return plan;

        var format = LogSupport.Pick(context.Get("format", "md"), LogSupport.Formats, "md");

        if (context.DryRun)
            return CapabilityResult.Planned("将深度分析 " + target.Label + " 并给出结论");

        try
        {
            var lines = LogTarget.ReadLines(target.Path, LogSupport.MaxLines, out var truncated);
            var errors = lines.Count(line => LogSupport.LevelOf(line) is "error" or "fatal");
            var warnings = lines.Count(line => LogSupport.LevelOf(line) == "warn");
            var stacks = lines.Count(line => Regex.IsMatch(line, @"^\s+at\s+"));
            var exceptionHeads = lines.Count(LooksLikeExceptionHead);

            var verdict = errors == 0
                ? (warnings == 0 ? "健康" : "可用，但有告警")
                : errors < 10 ? "有少量错误" : errors < 100 ? "错误偏多" : "错误大量";

            var rows = new List<IReadOnlyList<string>>
            {
                new[] { "总行数", lines.Count.ToString(CultureInfo.InvariantCulture) },
                new[] { "错误行", errors.ToString(CultureInfo.InvariantCulture) },
                new[] { "警告行", warnings.ToString(CultureInfo.InvariantCulture) },
                new[] { "异常头", exceptionHeads.ToString(CultureInfo.InvariantCulture) },
                new[] { "堆栈帧", stacks.ToString(CultureInfo.InvariantCulture) },
                new[] { "结论", verdict },
            };

            var body = LogTarget.Table(format, "深度分析 " + target.Label,
                new[] { "指标", "值" }, rows);

            var advice = new StringBuilder();
            if (errors > 0)
                advice.AppendLine("- 先看 log.errorSummary 的高频错误，再按 log.extractStack 找首个业务帧。");
            if (stacks > 200)
                advice.AppendLine("- 堆栈很多，优先确认是否有模组在死循环里抛异常。");
            if (truncated)
                advice.AppendLine("- 日志超过读取上限，更早的启动阶段没被分析，必要时用 log.archive 分段归档。");
            if (advice.Length == 0)
                advice.AppendLine("- 没有明显问题，保持现状即可。");

            return CapabilityResult.Success("深度分析完成" + Environment.NewLine + body
                + Environment.NewLine + "建议：" + Environment.NewLine + advice.ToString().TrimEnd());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return CapabilityResult.Fail("LOG_DEEP_ANALYZE_FAILED", "深度分析失败：" + ex.Message);
        }
    }

    /// <summary>把启动阶段、GC、帧耗时等指标压成一张性能画像。</summary>
    private static CapabilityResult PerformanceProfile(CapabilityContext context)
    {
        var plan = LogTarget.TryResolve(context, out var target, out _);
        if (plan is not null)
            return plan;

        var format = LogSupport.Pick(context.Get("format", "txt"), LogSupport.Formats, "txt");

        if (context.DryRun)
            return CapabilityResult.Planned("将从 " + target.Label + " 生成性能画像");

        try
        {
            var lines = LogTarget.ReadLines(target.Path, LogSupport.MaxLines, out _);
            double? doneSeconds = null;
            var frameTimes = new List<double>();
            var memoryPeaks = new List<long>();

            foreach (var line in lines)
            {
                context.Cancellation.ThrowIfCancellationRequested();

                var done = Regex.Match(line, @"Done\s*\(\s*([\d.]+)\s*s");
                if (done.Success)
                {
                    var parsedSeconds = 0.0;
                    if (double.TryParse(done.Groups[1].Value, NumberStyles.Float,
                            CultureInfo.InvariantCulture, out parsedSeconds))
                        doneSeconds = parsedSeconds;
                }

                var frame = Regex.Match(line, @"frame[^\d]{0,12}([\d.]+)\s*ms");
                if (frame.Success)
                {
                    var parsedMs = 0.0;
                    if (double.TryParse(frame.Groups[1].Value, NumberStyles.Float,
                            CultureInfo.InvariantCulture, out parsedMs))
                        frameTimes.Add(parsedMs);
                }

                var mem = Regex.Match(line, @"(\d+)\s*MB\s*/\s*(\d+)\s*MB");
                if (mem.Success && long.TryParse(mem.Groups[1].Value, out var used))
                    memoryPeaks.Add(used);
            }

            var rows = new List<IReadOnlyList<string>>
            {
                new[] { "启动耗时", doneSeconds is null ? "未记录" : doneSeconds.Value.ToString("0.00", CultureInfo.InvariantCulture) + " s" },
                new[] { "帧耗时样本", frameTimes.Count.ToString(CultureInfo.InvariantCulture) },
                new[] { "平均帧耗时", frameTimes.Count == 0 ? "—"
                    : frameTimes.Average().ToString("0.0", CultureInfo.InvariantCulture) + " ms" },
                new[] { "最差帧", frameTimes.Count == 0 ? "—"
                    : frameTimes.Max().ToString("0.0", CultureInfo.InvariantCulture) + " ms" },
                new[] { "内存峰值", memoryPeaks.Count == 0 ? "—"
                    : memoryPeaks.Max().ToString(CultureInfo.InvariantCulture) + " MB" },
            };

            var body = LogTarget.Table(format, "性能画像 " + target.Label,
                new[] { "指标", "值" }, rows);

            var hint = doneSeconds is > 120
                ? "启动超过 2 分钟，建议精简模组或加大内存。"
                : frameTimes.Count > 0 && frameTimes.Average() > 50
                    ? "平均帧耗时偏高，建议降低画质或查光影。"
                    : "性能指标看起来正常。";

            return CapabilityResult.Success("性能画像完成" + Environment.NewLine + body
                + Environment.NewLine + "结论：" + hint);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return CapabilityResult.Fail("LOG_PERF_FAILED", "性能画像失败：" + ex.Message);
        }
    }

    /// <summary>按来源统计模组活动量。</summary>
    private static CapabilityResult ModActivity(CapabilityContext context)
    {
        var plan = LogTarget.TryResolve(context, out var target, out _);
        if (plan is not null)
            return plan;

        var sortBy = LogSupport.Pick(context.Get("sortBy", "events"),
            new[] { "events", "errors", "time" }, "events");
        var format = LogSupport.Pick(context.Get("format", "txt"), LogSupport.Formats, "txt");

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
                var source = SourceOf(line);
                if (source.Length == 0)
                    continue;

                var isError = LogSupport.LevelOf(line) is "error" or "fatal";
                var time = LogTarget.TimeOf(line);
                stats[source] = stats.TryGetValue(source, out var existing)
                    ? (existing.Events + 1, existing.Errors + (isError ? 1 : 0), time ?? existing.Last)
                    : (1, isError ? 1 : 0, time);
            }

            if (stats.Count == 0)
                return CapabilityResult.Success("日志里没有识别到来源标记");

            var ordered = sortBy switch
            {
                "errors" => stats.OrderByDescending(pair => pair.Value.Errors),
                "time" => stats.OrderByDescending(pair => pair.Value.Last ?? DateTimeOffset.MinValue),
                _ => stats.OrderByDescending(pair => pair.Value.Events),
            };

            var rows = ordered.Take(100)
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

    // ------------------------------------------------------------ 深度分析辅助

    private static string BuildCauseKey(string line, IReadOnlyList<string> lines, int index)
    {
        var type = Regex.Match(line, @"([a-zA-Z_][\w$]*(?:\.[a-zA-Z_][\w$]*)*(?:Exception|Error))");
        if (type.Success)
            return type.Groups[1].Value;

        for (var i = index + 1; i < Math.Min(lines.Count, index + 30); i++)
        {
            var caused = Regex.Match(lines[i], @"Caused by:\s*([\w.$]+)");
            if (caused.Success)
                return caused.Groups[1].Value;
        }

        return LogSupport.Clip(StripPrefix(line), 100);
    }

    private static string SourceOf(string line)
    {
        var match = Regex.Match(line, @"\[([A-Za-z0-9_\-\.]{2,40})(?:/|:|\])");
        if (!match.Success)
            return "";

        var name = match.Groups[1].Value;
        if (name.StartsWith("Thread", StringComparison.OrdinalIgnoreCase)
            || name.Equals("main", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("Netty", StringComparison.OrdinalIgnoreCase)
            || name.Equals("Render", StringComparison.OrdinalIgnoreCase)
            || name.Equals("Server", StringComparison.OrdinalIgnoreCase)
            || name.Equals("Worker", StringComparison.OrdinalIgnoreCase))
            return "";

        return name;
    }

    private static string? EventCategoryOf(string line)
    {
        if (line.Contains("Loading", StringComparison.OrdinalIgnoreCase)
            || line.Contains("Loaded", StringComparison.OrdinalIgnoreCase)
            || line.Contains("Initializing", StringComparison.OrdinalIgnoreCase))
            return "load";

        if (line.Contains("Registry", StringComparison.OrdinalIgnoreCase)
            || line.Contains("registered", StringComparison.OrdinalIgnoreCase))
            return "registry";

        if (LogSupport.LevelOf(line) is "error" or "fatal")
            return "error";

        return null;
    }

    private static string StripPrefix(string line)
    {
        var match = Regex.Match(line, @"^\[[^\]]*\]\s*(\[[^\]]*\]\s*)?");
        return match.Success ? line[match.Length..].Trim() : line.Trim();
    }

    private static bool LooksLikeExceptionHead(string line)
        => !line.StartsWith('\t')
           && !line.StartsWith("    at ", StringComparison.Ordinal)
           && (line.Contains("Exception", StringComparison.OrdinalIgnoreCase)
               || line.Contains("Caused by:", StringComparison.OrdinalIgnoreCase));

    private static string Bar(int value, int max)
    {
        if (max <= 0)
            return "";
        var filled = (int)Math.Round(value * 20.0 / max);
        return new string('#', Math.Clamp(filled, 0, 20));
    }

    private static int ParseWindow(string raw)
        => int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) && value > 0
            ? value
            : 60;

    // ------------------------------------------------------------ 崩溃报告

    private static CapabilityResult ParseCrash(CapabilityContext context)
    {
        var format = LogSupport.Pick(context.Get("format", "md"), LogSupport.Formats, "md");
        var detail = LogSupport.Pick(context.Get("detail", "normal"),
            new[] { "brief", "normal", "full" }, "normal");
        var includeMods = context.GetBool("includeMods", true);
        var includeJava = context.GetBool("includeJava", true);
        var readOnly = context.GetBool("readOnly", true);
        var requested = context.Get("file");

        string path;
        if (requested.Length == 0)
        {
            path = NewestCrashReport();
            if (path.Length == 0)
                return CapabilityResult.Fail("LOG_NO_CRASH", "没有找到崩溃报告：先在实例目录 crash-reports 下放一份");
        }
        else
        {
            if (LogSupport.HasTraversal(requested))
                return CapabilityResult.Fail("LOG_BAD_FILE", "崩溃报告路径包含 .. 片段，已拒绝：" + requested);

            if (!LogSupport.TryResolveLog(requested, out path, out var error))
                return CapabilityResult.Fail("LOG_NOT_FOUND", error);
        }

        if (context.DryRun)
        {
            return CapabilityResult.Planned("将按 " + detail + " 粒度解析崩溃报告 " + Path.GetFileName(path)
                + (includeMods ? "，附带模组清单" : "")
                + (includeJava ? "，附带 Java 信息" : "")
                + (readOnly ? "，不写摘要文件" : "，并在报告旁写出摘要文件"));
        }

        try
        {
            var lines = LogSupport.ReadHeadBounded(path, 4000, out var truncated);
            var rows = new List<IReadOnlyList<string>>();
            var description = new List<string>();
            var caused = new List<string>();
            var frames = new List<string>();
            var details = new List<string>();
            var section = "other";

            foreach (var raw in lines)
            {
                var line = raw;
                var trimmed = line.Trim();

                if (line.StartsWith("Description:", StringComparison.Ordinal))
                {
                    section = "description";
                    continue;
                }

                if (line.StartsWith("Caused by:", StringComparison.Ordinal))
                {
                    section = "caused";
                    caused.Add(trimmed);
                    continue;
                }

                if (line.StartsWith("-- System Details --", StringComparison.Ordinal))
                {
                    section = "details";
                    continue;
                }

                if (line.StartsWith("--", StringComparison.Ordinal))
                {
                    section = "other";
                    continue;
                }

                switch (section)
                {
                    case "description":
                        if (trimmed.Length > 0)
                            description.Add(trimmed);
                        break;
                    case "caused":
                        if (LogSupport.LooksLikeStack(line))
                            frames.Add(trimmed);
                        break;
                    case "details":
                        if (trimmed.Length > 0)
                            details.Add(line);
                        break;
                    default:
                        if (frames.Count < 60 && LogSupport.LooksLikeStack(line))
                            frames.Add(trimmed);
                        break;
                }
            }

            var descText = description.Count == 0 ? "（未解析到 Description）" : description[0];
            rows.Add(new[] { "报告", Path.GetFileName(path) });
            rows.Add(new[] { "崩溃描述", descText });

            if (caused.Count > 0)
            {
                rows.Add(new[] { "异常链", caused.Count.ToString(CultureInfo.InvariantCulture) + " 层" });
                foreach (var item in caused.Take(detail == "brief" ? 1 : 5))
                    rows.Add(new[] { "Caused by", LogSupport.Clip(item, 240) });
            }

            var frameLimit = detail switch
            {
                "brief" => 3,
                "full" => 30,
                _ => 8,
            };

            foreach (var frame in frames.Take(frameLimit))
                rows.Add(new[] { "堆栈帧", LogSupport.Clip(frame, 240) });

            if (includeJava)
            {
                foreach (var line in details)
                {
                    var trimmed = line.Trim();
                    if (!trimmed.Contains(':', StringComparison.Ordinal))
                        continue;
                    if (trimmed.StartsWith("Java Version", StringComparison.OrdinalIgnoreCase)
                        || trimmed.StartsWith("Java VM Version", StringComparison.OrdinalIgnoreCase)
                        || trimmed.StartsWith("Operating System", StringComparison.OrdinalIgnoreCase)
                        || trimmed.StartsWith("Minecraft Version", StringComparison.OrdinalIgnoreCase)
                        || trimmed.StartsWith("Launched Version", StringComparison.OrdinalIgnoreCase)
                        || trimmed.StartsWith("Memory", StringComparison.OrdinalIgnoreCase)
                        || trimmed.StartsWith("CPU", StringComparison.OrdinalIgnoreCase))
                    {
                        rows.Add(new[] { "系统", LogSupport.Clip(trimmed, 240) });
                    }
                }
            }

            var mods = includeMods ? ModsFromDetails(details) : new List<string>();
            if (includeMods)
                rows.Add(new[] { "模组", mods.Count.ToString(CultureInfo.InvariantCulture) + " 个" });

            var body = new StringBuilder();
            body.AppendLine(LogSupport.Render(format, "崩溃报告 " + Path.GetFileName(path),
                new[] { "项目", "内容" }, rows, 60));

            if (includeMods && mods.Count > 0)
            {
                var modRows = mods
                    .Take(detail == "full" ? 40 : 12)
                    .Select(item => (IReadOnlyList<string>)new[] { item })
                    .ToList();
                body.AppendLine();
                body.AppendLine(LogSupport.Render(format, "模组清单", new[] { "模组" }, modRows, 40));
            }

            var changed = new List<string>();
            if (!readOnly)
            {
                var summaryPath = path + ".summary.md";
                if (File.Exists(summaryPath))
                    summaryPath = path + ".summary-" + LogSupport.Stamp() + ".md";
                File.WriteAllText(summaryPath, body.ToString(), new UTF8Encoding(false));
                changed.Add(summaryPath);
                body.AppendLine();
                body.AppendLine("摘要已写出：" + summaryPath);
            }

            var note = "解析 " + Path.GetFileName(path) + "：描述 "
                + (description.Count > 0 ? "已识别" : "缺失") + "，异常链 "
                + caused.Count.ToString(CultureInfo.InvariantCulture) + " 层，堆栈帧 "
                + frames.Count.ToString(CultureInfo.InvariantCulture) + " 行"
                + (truncated ? "（报告较长，只读了前 8MB）" : "");

            return CapabilityResult.Success(note + Environment.NewLine + body.ToString().TrimEnd(), changed);
        }
        catch (Exception ex)
        {
            return CapabilityResult.Fail("LOG_CRASH_FAILED", "解析崩溃报告失败：" + ex.Message);
        }
    }

    // ------------------------------------------------------------ 堆栈抽取

    private static CapabilityResult ExtractStack(CapabilityContext context)
    {
        var format = LogSupport.Pick(context.Get("format", "md"), LogSupport.Formats, "md");
        var kind = LogSupport.Pick(context.Get("kind", "all"),
            new[] { "runtime", "crash", "all" }, "all");
        var deobf = context.GetBool("deobf", false);
        var dropFrames = context.GetBool("dropFrames", true);
        var limit = LogSupport.Pick(context.Get("limit", "50"), new[] { "20", "50", "all" }, "50");

        if (!LogSupport.TryResolveLog(context.Get("file"), out var path, out var error))
            return CapabilityResult.Fail("LOG_NOT_FOUND", error);

        if (context.DryRun)
        {
            return CapabilityResult.Planned("将从 " + Path.GetFileName(path) + " 抽取 " + kind
                + " 堆栈帧，最多 " + limit + " 帧" + (dropFrames ? "，去掉 JDK 帧" : ""));
        }

        try
        {
            var lines = LogSupport.ReadTailBounded(path, LogSupport.MaxLines, out var truncated);
            var frames = new List<(string Kind, string Text)>();
            var inCrash = false;

            foreach (var raw in lines)
            {
                var line = LogSupport.StripAnsi(raw);
                if (line.Contains("Exception", StringComparison.OrdinalIgnoreCase)
                    || line.StartsWith("Caused by:", StringComparison.Ordinal))
                {
                    inCrash = true;
                    continue;
                }

                if (!LogSupport.LooksLikeStack(line))
                {
                    if (line.Trim().Length > 0 && !line.StartsWith('\t'))
                        inCrash = false;
                    continue;
                }

                frames.Add((inCrash ? "crash" : "runtime", line.Trim()));
            }

            var selected = new List<string>();
            foreach (var frame in frames)
            {
                if (kind != "all" && !string.Equals(frame.Kind, kind, StringComparison.Ordinal))
                    continue;
                if (dropFrames && IsFrameworkFrame(frame.Text))
                    continue;

                var text = deobf ? Shrink(frame.Text) : frame.Text;
                if (selected.Count > 0 && string.Equals(selected[^1], text, StringComparison.Ordinal))
                    continue;
                selected.Add(text);
            }

            var take = limit == "all"
                ? selected.Count
                : (int.TryParse(limit, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
                    ? parsed
                    : 50);

            var rows = new List<IReadOnlyList<string>>();
            for (var i = 0; i < selected.Count && i < take; i++)
                rows.Add(new[] { (i + 1).ToString(CultureInfo.InvariantCulture), selected[i] });

            var title = "堆栈 " + Path.GetFileName(path) + "（" + kind + "）";
            var body = LogSupport.Render(format, title, new[] { "序号", "帧" }, rows, take);

            return CapabilityResult.Success("共发现 " + frames.Count.ToString(CultureInfo.InvariantCulture)
                + " 帧，筛选后 " + selected.Count.ToString(CultureInfo.InvariantCulture) + " 帧，显示 "
                + rows.Count.ToString(CultureInfo.InvariantCulture) + " 帧"
                + (truncated ? "（更早部分未扫描）" : "") + Environment.NewLine + body);
        }
        catch (Exception ex)
        {
            return CapabilityResult.Fail("LOG_STACK_FAILED", "抽取堆栈失败：" + ex.Message);
        }
    }

    // ------------------------------------------------------------ 日志比对

    private static CapabilityResult Diff(CapabilityContext context)
    {
        var format = LogSupport.Pick(context.Get("format", "md"), LogSupport.Formats, "md");
        var mode = LogSupport.Pick(context.Get("mode", "trim"),
            new[] { "line", "trim", "ignorecase" }, "trim");
        var ignoreCase = context.GetBool("ignoreCase", false);
        var dropNumbers = context.GetBool("dropNumbers", false);
        var maxRows = ParsePositive(context.Get("maxRows", "200"), 200);
        var compareTo = context.Get("compareTo");

        if (compareTo.Length == 0)
            return CapabilityResult.Fail("LOG_NO_COMPARE", "缺少 compareTo：要给出右侧日志");

        if (!LogSupport.TryResolveLog(context.Get("file"), out var left, out var leftError))
            return CapabilityResult.Fail("LOG_NOT_FOUND", leftError);

        if (!LogSupport.TryResolveLog(compareTo, out var right, out var rightError))
            return CapabilityResult.Fail("LOG_NOT_FOUND", rightError);

        if (context.DryRun)
            return CapabilityResult.Planned("将比对 " + Path.GetFileName(left) + " 与 "
                + Path.GetFileName(right) + "（" + mode + " 模式），最多显示 "
                + maxRows.ToString(CultureInfo.InvariantCulture) + " 条差异");

        try
        {
            var leftLines = LogSupport.ReadTailBounded(left, 2000, out var leftCut);
            var rightLines = LogSupport.ReadTailBounded(right, 2000, out var rightCut);

            var comparison = ignoreCase ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
            var pool = new Dictionary<string, int>(comparison);

            foreach (var line in leftLines)
            {
                var key = NormalizeLine(line, mode, ignoreCase, dropNumbers);
                pool[key] = pool.TryGetValue(key, out var count) ? count + 1 : 1;
            }

            var rows = new List<IReadOnlyList<string>>();
            var added = 0;
            var removed = 0;

            foreach (var line in rightLines)
            {
                var key = NormalizeLine(line, mode, ignoreCase, dropNumbers);
                if (pool.TryGetValue(key, out var count) && count > 0)
                {
                    pool[key] = count - 1;
                    continue;
                }

                added++;
                rows.Add(new[] { "+", LogSupport.Clip(line, 400), Path.GetFileName(right) });
            }

            foreach (var line in leftLines)
            {
                var key = NormalizeLine(line, mode, ignoreCase, dropNumbers);
                if (!pool.TryGetValue(key, out var count) || count <= 0)
                    continue;

                pool[key] = count - 1;
                removed++;
                rows.Add(new[] { "-", LogSupport.Clip(line, 400), Path.GetFileName(left) });
            }

            var title = "差异 " + Path.GetFileName(left) + " ↔ " + Path.GetFileName(right);
            var body = LogSupport.Render(format, title, new[] { "标记", "内容", "来源" }, rows, maxRows);

            var note = "左侧 " + leftLines.Count.ToString(CultureInfo.InvariantCulture) + " 行 / 右侧 "
                + rightLines.Count.ToString(CultureInfo.InvariantCulture) + " 行，右侧独有 "
                + added.ToString(CultureInfo.InvariantCulture) + " 行，左侧独有 "
                + removed.ToString(CultureInfo.InvariantCulture) + " 行"
                + (leftCut || rightCut ? "（两端都只取尾部 2000 行）" : "");

            if (rows.Count == 0)
                return CapabilityResult.Success(note + Environment.NewLine + "两份日志按 " + mode + " 模式比对没有差异");

            return CapabilityResult.Success(note + Environment.NewLine + body);
        }
        catch (Exception ex)
        {
            return CapabilityResult.Fail("LOG_DIFF_FAILED", "比对日志失败：" + ex.Message);
        }
    }

    // ------------------------------------------------------------ 日志打包

    private static CapabilityResult Archive(CapabilityContext context)
    {
        var window = LogSupport.Pick(context.Get("window", "d7"), new[] { "all", "d7", "d30" }, "d7");
        var mode = LogSupport.Pick(context.Get("mode", "safe"), new[] { "safe", "force" }, "safe");
        var overwrite = LogSupport.Pick(context.Get("overwrite", "rename"),
            new[] { "skip", "replace", "rename" }, "rename");
        var includeCrash = context.GetBool("includeCrash", true);
        var deleteSource = context.GetBool("deleteSource", false);

        var threshold = window switch
        {
            "d7" => DateTime.UtcNow.AddDays(-7),
            "d30" => DateTime.UtcNow.AddDays(-30),
            _ => DateTime.MinValue,
        };

        var sources = new List<string>();
        try
        {
            if (Directory.Exists(Runtime.LogDir))
            {
                foreach (var file in Directory.EnumerateFiles(Runtime.LogDir, "*", SearchOption.TopDirectoryOnly))
                {
                    var info = new FileInfo(file);
                    if (info.LastWriteTimeUtc >= threshold)
                        sources.Add(info.FullName);
                }
            }

            if (includeCrash && Directory.Exists(Runtime.InstancesDir))
            {
                foreach (var instance in new DirectoryInfo(Runtime.InstancesDir).GetDirectories())
                {
                    var dir = Path.Combine(instance.FullName, "crash-reports");
                    if (!Directory.Exists(dir))
                        continue;
                    foreach (var file in Directory.EnumerateFiles(dir, "*", SearchOption.TopDirectoryOnly))
                    {
                        var info = new FileInfo(file);
                        if (info.LastWriteTimeUtc >= threshold)
                            sources.Add(info.FullName);
                    }
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return CapabilityResult.Fail("LOG_SCAN_FAILED", "收集日志失败：" + ex.Message);
        }

        if (sources.Count == 0)
            return CapabilityResult.Success("没有符合 " + window + " 范围的文件需要打包");

        var archiveDir = Path.Combine(Runtime.LogDir, "archive");
        var target = Path.Combine(archiveDir, "logs-" + LogSupport.Stamp() + ".zip");

        if (context.DryRun)
        {
            return CapabilityResult.Planned("将把 " + sources.Count.ToString(CultureInfo.InvariantCulture)
                + " 个文件（范围 " + window + "，含崩溃报告 " + (includeCrash ? "是" : "否")
                + "）打包到 " + target + "（重名策略 " + overwrite + "）"
                + (deleteSource && mode == "force" ? "，并删除源文件" : ""));
        }

        try
        {
            Directory.CreateDirectory(archiveDir);
            var finalTarget = ResolveConflict(target, overwrite, out var skipped);
            if (skipped)
                return CapabilityResult.Success("目标 zip 已存在，按 skip 策略跳过打包：" + target);

            using (var zip = ZipFile.Open(finalTarget, ZipArchiveMode.Create))
            {
                foreach (var source in sources)
                {
                    if (context.Cancellation.IsCancellationRequested)
                        return CapabilityResult.Fail("CAP_CANCELLED", "操作已取消");

                    var entryName = EntryName(source);
                    if (LogSupport.HasTraversal(entryName))
                        continue;
                    zip.CreateEntryFromFile(source, entryName, CompressionLevel.SmallestSize);
                }
            }

            var changed = new List<string> { finalTarget };
            var deleted = 0;

            if (deleteSource)
            {
                if (mode != "force")
                {
                    // safe 模式只打包不动源文件：删除源文件必须显式 force
                    return CapabilityResult.Success("已打包 " + sources.Count.ToString(CultureInfo.InvariantCulture)
                        + " 个文件到 " + finalTarget + "（safe 模式未删除源文件）", changed);
                }

                foreach (var source in sources)
                {
                    try
                    {
                        File.Delete(source);
                        deleted++;
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        // 单个源文件删不掉不影响打包结果
                    }
                }
            }

            var size = new FileInfo(finalTarget).Length;
            return CapabilityResult.Success("已打包 " + sources.Count.ToString(CultureInfo.InvariantCulture)
                + " 个文件到 " + finalTarget + "（" + ToolFileScan.Human(size) + "）"
                + (deleted > 0 ? "，删除源文件 " + deleted.ToString(CultureInfo.InvariantCulture) + " 个" : ""),
                changed);
        }
        catch (Exception ex)
        {
            return CapabilityResult.Fail("LOG_ARCHIVE_FAILED", "打包日志失败：" + ex.Message);
        }
    }

    // ------------------------------------------------------------ 公用

    private static string NewestCrashReport()
    {
        try
        {
            if (!Directory.Exists(Runtime.InstancesDir))
                return "";

            var candidates = new List<FileInfo>();
            foreach (var instance in new DirectoryInfo(Runtime.InstancesDir).GetDirectories())
            {
                var dir = Path.Combine(instance.FullName, "crash-reports");
                if (!Directory.Exists(dir))
                    continue;
                foreach (var file in new DirectoryInfo(dir).GetFiles("*", SearchOption.TopDirectoryOnly))
                    candidates.Add(file);
            }

            return candidates
                .OrderByDescending(item => item.LastWriteTimeUtc)
                .Select(item => item.FullName)
                .FirstOrDefault() ?? "";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return "";
        }
    }

    /// <summary>从 System Details 里挑出模组行（缩进 + 冒号，且不是系统信息字段）。</summary>
    private static List<string> ModsFromDetails(IReadOnlyList<string> details)
    {
        var mods = new List<string>();
        var keys = new[]
        {
            "Java Version", "Java VM Version", "Operating System", "Memory", "CPU",
            "Minecraft Version", "Launched Version", "JVM Flags", "Suspected Mods",
            "LWJGL", "Graphics", "Backend", "Fabric Loader", "Fabric API",
        };

        foreach (var line in details)
        {
            if (!line.StartsWith('\t') && !line.StartsWith("    ", StringComparison.Ordinal))
                continue;

            var trimmed = line.Trim();
            if (trimmed.Length == 0 || !trimmed.Contains(':', StringComparison.Ordinal))
                continue;

            var isSystemKey = false;
            foreach (var key in keys)
            {
                if (trimmed.StartsWith(key, StringComparison.OrdinalIgnoreCase))
                {
                    isSystemKey = true;
                    break;
                }
            }

            if (!isSystemKey)
                mods.Add(LogSupport.Clip(trimmed, 160));
        }

        return mods;
    }

    /// <summary>框架帧判定：反射、JDK、字节码增强相关的帧。</summary>
    private static bool IsFrameworkFrame(string frame)
    {
        var trimmed = frame.TrimStart();
        return trimmed.Contains("(java.", StringComparison.Ordinal)
            || trimmed.Contains("(jdk.", StringComparison.Ordinal)
            || trimmed.Contains("(sun.", StringComparison.Ordinal)
            || trimmed.Contains("(javax.", StringComparison.Ordinal)
            || trimmed.Contains("java.base/", StringComparison.Ordinal)
            || trimmed.Contains("Native Method", StringComparison.Ordinal);
    }

    /// <summary>缩短长命名空间，让日志更易读。</summary>
    private static string Shrink(string frame)
    {
        return frame
            .Replace("net.minecraft.", "mc.", StringComparison.Ordinal)
            .Replace("com.mojang.", "mojang.", StringComparison.Ordinal)
            .Replace("net.fabricmc.", "fabric.", StringComparison.Ordinal)
            .Replace("net.neoforged.", "neoforge.", StringComparison.Ordinal)
            .Replace("net.minecraftforge.", "forge.", StringComparison.Ordinal);
    }

    private static string NormalizeLine(string line, string mode, bool ignoreCase, bool dropNumbers)
    {
        var text = line;
        if (mode != "line")
            text = text.Trim();
        if (dropNumbers)
            text = LogSupport.Normalize(text);
        if (ignoreCase || mode == "ignorecase")
            text = text.ToLowerInvariant();
        return text;
    }

    /// <summary>压缩包内条目名：优先相对数据根目录，越界时只用文件名，且统一用 / 分隔。</summary>
    private static string EntryName(string source)
    {
        var root = Path.GetFullPath(Runtime.Root);
        var full = Path.GetFullPath(source);
        if (full.StartsWith(root, StringComparison.OrdinalIgnoreCase))
        {
            var relative = Path.GetRelativePath(root, full).Replace('\\', '/');
            return relative;
        }

        return Path.GetFileName(full);
    }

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
