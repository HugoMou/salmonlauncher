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
using System.Text.Json;
using SL.Core.Tools;

namespace SL.Core.Capabilities.Executors;

/// <summary>
/// 规则匹配域执行器：样例试跑、真实日志匹配、规则体检。
/// 全部使用 System.Text.RegularExpressions 真匹配，非法正则一律返回 RULE_BAD_REGEX，不抛异常。
/// </summary>
public sealed class RuleMatchCapabilities : IExecutor
{
    /// <summary>没给样例时用于试跑的崩溃片段（覆盖内存、模组、图形与 Java 版本四类签名）。</summary>
    private const string DefaultSample =
        "java.lang.OutOfMemoryError: Java heap space\n"
        + "Caused by: java.lang.NoClassDefFoundError: net/fabricmc/api/EnvType\n"
        + "GLFW error 65542: WGL: The driver does not appear to support OpenGL\n"
        + "Widen your java installation to at least Java 21\n"
        + "Exit Code: -1\n";

    /// <inheritdoc />
    public string Group => "rules";

    /// <inheritdoc />
    public IEnumerable<CapabilityDescriptor> Describe()
    {
        yield return new CapabilityDescriptor(
            "rule.test",
            Group,
            "规则试跑",
            "用给定正则或某组规则去匹配一段样例文本，返回真实命中次数与样本。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Choice("category", RuleLibrary.CategoryFilterValues, "all", "参与匹配的分类"),
                CapabilityParam.Choice("severity", RuleLibrary.SeverityFilterValues, "all", "参与匹配的级别"),
                CapabilityParam.Bool("caseSensitive", false, "正则匹配是否区分大小写"),
                CapabilityParam.Choice("limit", RuleLibrary.LimitValues, "10", "每条规则最多保留几个样本"),
                CapabilityParam.Bool("verbose", false, "在结果里附上命中样本"),
                CapabilityParam.Text("pattern", false, "只试这一条正则，留空表示按筛选条件试跑规则库"),
                CapabilityParam.Text("sample", false, "样例文本，留空使用内置崩溃片段"),
            });

        yield return new CapabilityDescriptor(
            "rule.matchLog",
            Group,
            "日志匹配",
            "读取实例日志或启动器日志的尾部，按规则做真实正则匹配，可顺带累计命中统计。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Choice("category", RuleLibrary.CategoryFilterValues, "all", "参与匹配的分类"),
                CapabilityParam.Choice("severity", RuleLibrary.SeverityFilterValues, "all", "参与匹配的级别"),
                CapabilityParam.Choice("window", new[] { "200", "1000", "4000" }, "1000", "读取尾部多少行"),
                CapabilityParam.Choice("source", new[] { "instance", "launcher" }, "instance", "读实例日志还是启动器日志"),
                CapabilityParam.Bool("record", true, "把命中次数累计进规则库统计"),
                CapabilityParam.Text("instanceId", false, "实例 id，留空使用最近使用的实例"),
            });

        yield return new CapabilityDescriptor(
            "rule.validate",
            Group,
            "规则体检",
            "逐条编译规则里的正则，列出非法正则、重复签名与空标题，并写一份体检报告。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Choice("source", RuleLibrary.SourceFilterValues, "user", "体检内置、用户还是全部规则"),
                CapabilityParam.Choice("format", RuleLibrary.FormatValues, "txt", "报告格式"),
                CapabilityParam.Bool("strict", true, "发现问题时直接返回失败"),
                CapabilityParam.Bool("fix", false, "顺手清理非法与重复的用户规则"),
                CapabilityParam.Choice("limit", RuleLibrary.LimitValues, "50", "报告里最多列多少条问题"),
            });
    }

    /// <inheritdoc />
    public Task<CapabilityResult> ExecuteAsync(CapabilityContext context)
    {
        try
        {
            return context.CapabilityId.ToLowerInvariant() switch
            {
                "rule.test" => Task.FromResult(Test(context)),
                "rule.matchlog" => Task.FromResult(MatchLog(context)),
                "rule.validate" => Task.FromResult(Validate(context)),
                _ => Task.FromResult(CapabilityResult.Fail("CAP_UNSUPPORTED", "未实现：" + context.CapabilityId)),
            };
        }
        catch (Exception ex)
        {
            return Task.FromResult(CapabilityResult.Fail("RULE_MATCH_FAILED", "规则匹配失败：" + ex.Message));
        }
    }

    // ------------------------------------------------------------ 样例试跑

    private static CapabilityResult Test(CapabilityContext context)
    {
        var text = context.Get("sample");
        if (text.Length == 0)
            text = DefaultSample;

        var caseSensitive = context.GetBool("caseSensitive", false);
        var sampleLimit = Clamp(ParseInt(context.Get("limit", "10"), 10), 0, 200);
        var verbose = context.GetBool("verbose", false);
        var pattern = context.Get("pattern").Trim();

        if (pattern.Length > 0)
        {
            var scan = RuleLibrary.Scan(pattern, !caseSensitive, text, sampleLimit, out var regexError);
            if (regexError.Length > 0)
                return CapabilityResult.Fail("RULE_BAD_REGEX", "正则非法或无法执行：" + regexError);

            var message = "正则命中 " + scan.Count.ToString(CultureInfo.InvariantCulture) + " 次";
            if (verbose && scan.Samples.Count > 0)
            {
                var builder = new StringBuilder(message);
                foreach (var sample in scan.Samples)
                    builder.Append(Environment.NewLine).Append("  ").Append(sample);
                message = builder.ToString();
            }

            return CapabilityResult.Success(message);
        }

        var store = RuleLibrary.LoadChecked("global", context.Get("instanceId"), out var failure);
        if (failure is not null)
            return failure;

        var category = context.Get("category", "all").ToLowerInvariant();
        var severity = context.Get("severity", "all").ToLowerInvariant();

        var rules = RuleLibrary.All(store)
            .Where(r => r.Enabled)
            .Where(r => RuleLibrary.CategoryMatches(category, r.Category))
            .Where(r => RuleLibrary.SeverityMatches(severity, r.Severity))
            .ToList();

        if (rules.Count == 0)
            return CapabilityResult.Fail("RULE_NOT_FOUND", "没有符合条件的启用规则；请放宽 category / severity");

        var hits = new List<(RuleEntry Rule, int Count, IReadOnlyList<string> Samples)>();
        string? badPattern = null;
        var badMessage = "";

        foreach (var rule in rules)
        {
            var scan = RuleLibrary.Scan(rule.Pattern, !caseSensitive, text, sampleLimit, out var error);
            if (error.Length > 0)
            {
                badPattern ??= rule.Id;
                badMessage = error;
                continue;
            }

            if (scan.Count > 0)
                hits.Add((rule, scan.Count, scan.Samples));
        }

        if (hits.Count == 0 && badPattern is not null)
            return CapabilityResult.Fail("RULE_BAD_REGEX", "规则 " + badPattern + " 的正则无法执行：" + badMessage);

        if (hits.Count == 0)
            return CapabilityResult.Success("在样例文本上没有命中任何规则（参与匹配 "
                                            + rules.Count.ToString(CultureInfo.InvariantCulture) + " 条）");

        var lines = new List<string>
        {
            "样例试跑命中 " + hits.Count.ToString(CultureInfo.InvariantCulture) + " 条规则，共 "
            + hits.Sum(h => h.Count).ToString(CultureInfo.InvariantCulture) + " 次",
        };

        foreach (var hit in hits.OrderByDescending(h => h.Count).ThenBy(h => h.Rule.Id, StringComparer.OrdinalIgnoreCase))
        {
            lines.Add("  " + hit.Rule.Id + "（" + RuleLibrary.SeverityLabel(hit.Rule.Severity) + "）命中 "
                      + hit.Count.ToString(CultureInfo.InvariantCulture) + " 次：" + hit.Rule.Title);
            if (verbose)
            {
                foreach (var sample in hit.Samples)
                    lines.Add("    · " + sample);
            }
        }

        if (badPattern is not null)
            lines.Add("  ! 规则 " + badPattern + " 的正则无法执行，已跳过：" + badMessage);

        return CapabilityResult.Success(string.Join(Environment.NewLine, lines));
    }

    // ------------------------------------------------------------ 日志匹配

    private static CapabilityResult MatchLog(CapabilityContext context)
    {
        var source = context.Get("source", "instance").ToLowerInvariant();
        var window = Clamp(ParseInt(context.Get("window", "1000"), 1000), 10, 20000);
        var category = context.Get("category", "all").ToLowerInvariant();
        var severity = context.Get("severity", "all").ToLowerInvariant();
        var record = context.GetBool("record", true);

        var instanceId = context.Get("instanceId").Trim();
        if (instanceId.Length == 0)
            instanceId = SL.Core.Instances.InstanceRegistry.Latest()?.InstanceId ?? "";

        string? file;
        if (source == "launcher")
        {
            var logs = LogReader.LauncherLogs();
            file = logs.Count > 0 ? logs[0] : null;
        }
        else
        {
            file = instanceId.Length == 0 ? null : LogReader.LatestInstanceLog(instanceId);
        }

        if (file is null || !File.Exists(file))
        {
            return CapabilityResult.Fail("RULE_NO_LOG",
                source == "launcher"
                    ? "还没有启动器日志：日志目录 " + Boot.Runtime.LogDir + " 为空"
                    : "实例日志不存在：instances\\" + (instanceId.Length == 0 ? "<未指定>" : instanceId)
                      + "\\logs\\latest.log；请先启动一次游戏，或把 source 改成 launcher");
        }

        var tail = LogReader.ReadTail(file, window);
        if (tail is null || tail.Lines.Count == 0)
            return CapabilityResult.Fail("RULE_NO_LOG", "日志为空或读取失败：" + file);

        var text = string.Join(Environment.NewLine, tail.Lines);
        var store = RuleLibrary.LoadChecked("global", instanceId, out var failure);
        if (failure is not null)
            return failure;

        var rules = RuleLibrary.All(store)
            .Where(r => r.Enabled)
            .Where(r => RuleLibrary.CategoryMatches(category, r.Category))
            .Where(r => RuleLibrary.SeverityMatches(severity, r.Severity))
            .ToList();

        if (rules.Count == 0)
            return CapabilityResult.Fail("RULE_NOT_FOUND", "没有符合条件的启用规则；请放宽 category / severity");

        var hits = new List<(RuleEntry Rule, int Count, IReadOnlyList<string> Samples)>();
        var badRules = new List<string>();

        foreach (var rule in rules)
        {
            var scan = RuleLibrary.Scan(rule.Pattern, true, text, RuleLibrary.SampleCap, out var error);
            if (error.Length > 0)
            {
                badRules.Add(rule.Id + "（" + RuleLibrary.Clip(error, 60) + "）");
                continue;
            }

            if (scan.Count > 0)
                hits.Add((rule, scan.Count, scan.Samples));
        }

        if (hits.Count == 0 && badRules.Count > 0)
            return CapabilityResult.Fail("RULE_BAD_REGEX", "以下规则的正则无法执行：" + string.Join("；", badRules));

        var lines = new List<string>
        {
            "日志 " + Path.GetFileName(file) + " 尾部 " + tail.Lines.Count.ToString(CultureInfo.InvariantCulture)
            + " 行，参与规则 " + rules.Count.ToString(CultureInfo.InvariantCulture) + " 条，命中 "
            + hits.Count.ToString(CultureInfo.InvariantCulture) + " 条",
        };

        var ordered = hits
            .OrderByDescending(h => RuleLibrary.SeverityRank(h.Rule.Severity))
            .ThenByDescending(h => h.Count)
            .ToList();

        foreach (var hit in ordered)
        {
            lines.Add("  [" + RuleLibrary.SeverityLabel(hit.Rule.Severity) + "] " + hit.Rule.Title
                      + " ×" + hit.Count.ToString(CultureInfo.InvariantCulture));
            lines.Add("    建议：" + RuleLibrary.Clip(hit.Rule.Suggestion, 120));
            foreach (var sample in hit.Samples.Take(3))
                lines.Add("    片段：" + sample);
        }

        if (ordered.Count == 0)
            lines.Add("  （日志里没有命中任何已知签名）");

        if (badRules.Count > 0)
            lines.Add("  ! 跳过无法执行的规则：" + string.Join("；", badRules.Take(5)));

        if (record && ordered.Count > 0)
        {
            if (context.DryRun)
            {
                lines.Add("  （演练模式：命中统计未写入 " + store.StorePath + "）");
            }
            else
            {
                var now = DateTimeOffset.Now;
                foreach (var hit in ordered)
                {
                    if (!store.Hits.TryGetValue(hit.Rule.Id, out var stat))
                    {
                        stat = new RuleStat();
                        store.Hits[hit.Rule.Id] = stat;
                    }

                    stat.Hits += hit.Count;
                    stat.LastHit = now;
                }

                if (!RuleLibrary.Save(store, out var saveError))
                    lines.Add("  ! 命中统计写入失败：" + saveError);
                else
                    lines.Add("  命中统计已写入 " + store.StorePath);
            }
        }

        return CapabilityResult.Success(string.Join(Environment.NewLine, lines),
            record ? new[] { store.StorePath } : null);
    }

    // ------------------------------------------------------------ 规则体检

    private static CapabilityResult Validate(CapabilityContext context)
    {
        var store = RuleLibrary.LoadChecked("global", context.Get("instanceId"), out var failure);
        if (failure is not null)
            return failure;

        var source = context.Get("source", "user").ToLowerInvariant();
        var format = ReportArchive.NormalizeFormat(context.Get("format", "txt"));
        var strict = context.GetBool("strict", true);
        var fix = context.GetBool("fix", false);
        var limit = Clamp(ParseInt(context.Get("limit", "50"), 50), 1, 500);

        var rules = RuleLibrary.All(store)
            .Where(r => RuleLibrary.SourceMatches(source, r.Builtin))
            .ToList();

        var problems = new List<(RuleEntry Rule, string Kind, string Detail)>();
        foreach (var rule in rules)
        {
            if (rule.Pattern.Trim().Length == 0)
            {
                problems.Add((rule, "空正则", "规则没有正则签名，永远不会命中"));
                continue;
            }

            if (RuleLibrary.TryBuild(rule.Pattern, true, out var error) is null)
            {
                problems.Add((rule, "正则非法", error));
                continue;
            }

            if (rule.Title.Trim().Length == 0)
                problems.Add((rule, "空标题", "规则没有标题，报告里会只显示 id"));
        }

        foreach (var group in rules
                     .Where(r => r.Pattern.Trim().Length > 0)
                     .GroupBy(r => r.Pattern, StringComparer.OrdinalIgnoreCase)
                     .Where(g => g.Count() > 1))
        {
            foreach (var rule in group.Skip(1))
                problems.Add((rule, "重复签名", "与 " + group.First().Id + " 使用同一正则"));
        }

        var invalid = problems.Where(p => p.Kind == "正则非法" || p.Kind == "空正则").ToList();
        var shown = problems.Take(limit).ToList();

        var detail = new StringBuilder();
        detail.Append("体检范围：").Append(rules.Count.ToString(CultureInfo.InvariantCulture))
            .Append(" 条（").Append(SourceLabel(source)).Append("）").Append(Environment.NewLine);
        detail.Append("问题：").Append(problems.Count.ToString(CultureInfo.InvariantCulture))
            .Append(" 条，其中非法正则 ").Append(invalid.Count.ToString(CultureInfo.InvariantCulture))
            .Append(" 条").Append(Environment.NewLine);

        foreach (var problem in shown)
        {
            detail.Append("  [").Append(problem.Kind).Append("] ").Append(problem.Rule.Id)
                .Append("｜").Append(RuleLibrary.Clip(problem.Rule.Title, 40))
                .Append("｜").Append(RuleLibrary.Clip(problem.Detail, 120))
                .Append(Environment.NewLine);
        }

        if (problems.Count == 0)
            detail.Append("  规则库状态良好，没有发现问题").Append(Environment.NewLine);

        var sections = new List<ReportSection>
        {
            new("overview", "规则体检（" + SourceLabel(source) + "）"),
            new("result", detail.ToString().TrimEnd()),
        };

        string reportPath;
        try
        {
            reportPath = ReportArchive.NewPath("rule-validate", format);
            if (!context.DryRun)
            {
                ReportArchive.WriteText(reportPath,
                    ReportArchive.Render(format, "规则体检报告", sections));
            }
        }
        catch (Exception ex)
        {
            return CapabilityResult.Fail("RULE_REPORT_FAILED", "写体检报告失败：" + ex.Message);
        }

        var fixedCount = 0;
        if (fix && invalid.Count > 0 && !context.DryRun)
        {
            foreach (var problem in invalid)
            {
                var user = RuleLibrary.FindUser(store, problem.Rule.Id);
                if (user is null)
                    continue;
                store.UserRules.Remove(user);
                store.Hits.Remove(problem.Rule.Id);
                fixedCount++;
            }

            if (fixedCount > 0 && !RuleLibrary.Save(store, out var saveError))
                return CapabilityResult.Fail("RULE_SAVE_FAILED",
                    "清理非法规则失败：" + saveError + "；体检报告 " + reportPath);
        }

        var summary = "规则体检完成：检查 " + rules.Count.ToString(CultureInfo.InvariantCulture)
                      + " 条，问题 " + problems.Count.ToString(CultureInfo.InvariantCulture)
                      + " 条（非法正则 " + invalid.Count.ToString(CultureInfo.InvariantCulture) + " 条）"
                      + (fix ? "，已清理 " + fixedCount.ToString(CultureInfo.InvariantCulture) + " 条" : "")
                      + "；报告 " + Path.GetFileName(reportPath);

        if (context.DryRun)
            return CapabilityResult.Planned("将体检 " + rules.Count.ToString(CultureInfo.InvariantCulture)
                                            + " 条规则并写入 " + reportPath);

        if (strict && invalid.Count > 0)
        {
            return CapabilityResult.Fail("RULE_BAD_REGEX",
                summary + "；第一条问题：" + invalid[0].Rule.Id + "：" + RuleLibrary.Clip(invalid[0].Detail, 100));
        }

        return CapabilityResult.Success(summary, new[] { reportPath });
    }

    private static string SourceLabel(string source) => source switch
    {
        "builtin" => "内置规则",
        "user" => "用户规则",
        _ => "全部规则",
    };

    private static int ParseInt(string raw, int fallback)
        => int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) ? value : fallback;

    private static int Clamp(int value, int min, int max)
        => value < min ? min : value > max ? max : value;
}
