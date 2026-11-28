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
using System.Text;
using System.Text.Json;

namespace SL.Core.Capabilities.Executors;

/// <summary>规则浏览域执行器：列表、内置表、检索、排序与统计（全部只读）。</summary>
public sealed partial class RuleCatalogCapabilities : IExecutor
{
    /// <inheritdoc />
    public string Group => "rules";

    /// <inheritdoc />
    public IEnumerable<CapabilityDescriptor> Describe()
    {
        yield return new CapabilityDescriptor(
            "rule.list",
            Group,
            "规则列表",
            "按级别、分类、启用状态查看当前规则库，可切换全局库或实例库。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Choice("severity", RuleLibrary.SeverityFilterValues, "all", "按级别筛选"),
                CapabilityParam.Choice("category", RuleLibrary.CategoryFilterValues, "all", "按分类筛选"),
                CapabilityParam.Choice("scope", RuleLibrary.ScopeValues, "global", "读全局规则库还是最新实例的规则库"),
                CapabilityParam.Choice("sort", RuleLibrary.SortValues, "severity", "排序依据"),
                CapabilityParam.Choice("state", new[] { "all", "enabled" }, "all", "是否只列启用的规则"),
                CapabilityParam.Integer("limit", "50", "最多列出多少条"),
                CapabilityParam.Text("instanceId", false, "实例 id，留空使用最近使用的实例"),
            });

        yield return new CapabilityDescriptor(
            "rule.builtinList",
            Group,
            "内置规则表",
            "只读查看随启动器发布的内置崩溃规则，可按级别与分类过滤。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Choice("severity", RuleLibrary.SeverityFilterValues, "all", "按级别筛选"),
                CapabilityParam.Choice("category", RuleLibrary.CategoryFilterValues, "all", "按分类筛选"),
                CapabilityParam.Choice("sort", RuleLibrary.SortValues, "severity", "排序依据"),
                CapabilityParam.Choice("limit", RuleLibrary.LimitValues, "50", "最多列出多少条"),
                CapabilityParam.Bool("includePattern", false, "同时显示正则签名"),
            });

        yield return new CapabilityDescriptor(
            "rule.search",
            Group,
            "规则检索",
            "在规则 id、标题与正则里搜索关键字，大小写可切换。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("keyword", true, "要搜索的关键字"),
                CapabilityParam.Choice("field", new[] { "id", "title", "pattern", "any" }, "any", "搜索字段"),
                CapabilityParam.Choice("category", RuleLibrary.CategoryFilterValues, "all", "按分类筛选"),
                CapabilityParam.Choice("severity", RuleLibrary.SeverityFilterValues, "all", "按级别筛选"),
                CapabilityParam.Choice("scope", RuleLibrary.ScopeValues, "global", "搜索哪个规则库"),
                CapabilityParam.Bool("caseSensitive", false, "区分大小写"),
                CapabilityParam.Integer("limit", "50", "最多返回多少条"),
            });

        yield return new CapabilityDescriptor(
            "rule.sort",
            Group,
            "规则排序",
            "按级别、时间或分类排序查看规则，可只保留某一级别与分类。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Choice("by", RuleLibrary.SortValues, "severity", "排序依据"),
                CapabilityParam.Choice("direction", new[] { "asc", "desc" }, "asc", "升序或降序"),
                CapabilityParam.Choice("category", RuleLibrary.CategoryFilterValues, "all", "按分类筛选"),
                CapabilityParam.Choice("severity", RuleLibrary.SeverityFilterValues, "all", "按级别筛选"),
                CapabilityParam.Choice("scope", RuleLibrary.ScopeValues, "global", "排序哪个规则库"),
                CapabilityParam.Integer("limit", "50", "最多列出多少条"),
                CapabilityParam.Text("keyword", false, "可选关键字过滤"),
            });

        yield return new CapabilityDescriptor(
            "rule.stats",
            Group,
            "规则统计",
            "按分类、级别、来源、启用状态或单条规则汇总规则数量与命中次数。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Choice("groupBy", new[] { "category", "severity", "source", "enabled", "rule" },
                    "category", "汇总维度"),
                CapabilityParam.Choice("severity", RuleLibrary.SeverityFilterValues, "all", "统计前按级别筛选"),
                CapabilityParam.Choice("format", RuleLibrary.FormatValues, "txt", "输出格式"),
                CapabilityParam.Choice("scope", RuleLibrary.ScopeValues, "global", "统计哪个规则库"),
                CapabilityParam.Bool("includeEmpty", false, "把 0 条的维度也列出来"),
                CapabilityParam.Integer("limit", "100", "最多输出多少行"),
            });
yield return new CapabilityDescriptor(
            "rule.category",
            Group,
            "按分类分组",
            "按分类分组显示规则数量与示例规则。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Choice("category", RuleLibrary.CategoryFilterValues, "all", "分类"),
                CapabilityParam.Choice("scope", RuleLibrary.ScopeValues, "global", "规则库范围"),
                CapabilityParam.Choice("sort", RuleLibrary.SortValues, "severity", "排序依据"),
                CapabilityParam.Integer("limit", "50", "每组最多条数"),
            });

        yield return new CapabilityDescriptor(
            "rule.severitySet",
            Group,
            "批量设置级别",
            "按分类或关键字批量启用/禁用/改级别。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Choice("action", new[] { "enable", "disable", "setSeverity" }, "enable", "动作"),
                CapabilityParam.Choice("severity", RuleLibrary.SeverityFilterValues, "error", "目标级别"),
                CapabilityParam.Choice("category", RuleLibrary.CategoryFilterValues, "all", "限定分类"),
                CapabilityParam.Text("keyword", false, "关键字过滤"),
                CapabilityParam.Text("instanceId", false, "实例 id，留空用全局库"),
            });

        yield return new CapabilityDescriptor(
            "rule.dedupe",
            Group,
            "去重合并",
            "按正则签名去重相似规则，保留优先级高的。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Choice("mode", new[] { "merge", "keepFirst", "keepStrict" }, "merge", "去重策略"),
                CapabilityParam.Choice("scope", RuleLibrary.ScopeValues, "global", "作用范围"),
                CapabilityParam.Bool("dryRun", true, "仅预览不落盘"),
            });

        yield return new CapabilityDescriptor(
            "rule.validate",
            Group,
            "规则库自检",
            "扫描正则可编译性、重复 id、空 pattern、无建议等问题。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Choice("scope", RuleLibrary.ScopeValues, "global", "检查范围"),
                CapabilityParam.Bool("autoFix", false, "自动修正可修问题"),
                CapabilityParam.Text("instanceId", false, "实例 id"),
            });
yield return new CapabilityDescriptor(
            "rule.export",
            Group,
            "导出规则目录",
            "把规则目录导出为 zip / json 格式。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Choice("format", new[] { "zip", "json" }, "zip", "输出格式"),
                CapabilityParam.Choice("scope", new[] { "all", "builtIn", "custom" }, "all", "导出范围"),
            });

        yield return new CapabilityDescriptor(
            "rule.import",
            Group,
            "导入规则目录",
            "从 zip / json 导入规则目录。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("file", true, "规则文件路径"),
                CapabilityParam.Choice("mode", new[] { "merge", "replace" }, "merge", "导入模式"),
                CapabilityParam.Bool("force", false, "强制覆盖同名规则"),
            });

        yield return new CapabilityDescriptor(
            "rule.validateAll",
            Group,
            "全量校验规则",
            "校验所有规则的语法、引用完整性、循环依赖。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Choice("mode", new[] { "quick", "full" }, "quick", "校验深度"),
                CapabilityParam.Choice("format", new[] { "txt", "json", "csv" }, "txt", "输出格式"),
            });

        yield return new CapabilityDescriptor(
            "rule.stats",
            Group,
            "规则统计",
            "统计规则总数、内置/自定义、分类分布、引用关系。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Choice("format", new[] { "txt", "json", "md" }, "txt", "输出格式"),
                CapabilityParam.Bool("verbose", false, "是否包含详细列表"),
            });

        yield return new CapabilityDescriptor(
            "rule.search",
            Group,
            "搜索规则",
            "在规则名称、描述、标签、条件、动作中搜索。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("keyword", true, "搜索关键字"),
                CapabilityParam.Choice("field", new[] { "name", "description", "tags", "condition", "action", "all" }, "all", "搜索字段"),
                CapabilityParam.Choice("mode", new[] { "plain", "regex" }, "plain", "搜索模式"),
                CapabilityParam.Choice("format", new[] { "txt", "json" }, "txt", "输出格式"),
            });

        yield return new CapabilityDescriptor(
            "rule.categoryList",
            Group,
            "列出分类",
            "列出所有规则分类及其规则数量。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Choice("format", new[] { "txt", "json", "csv" }, "txt", "输出格式"),
            });

        yield return new CapabilityDescriptor(
            "rule.tagList",
            Group,
            "列出标签",
            "列出所有规则标签及其使用计数。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Choice("format", new[] { "txt", "json", "csv" }, "txt", "输出格式"),
                CapabilityParam.Integer("minCount", "1", "最小使用计数"),
            });

        yield return new CapabilityDescriptor(
            "rule.dependencyGraph",
            Group,
            "依赖图",
            "输出规则间的依赖关系图（DOT/JSON）。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Choice("format", new[] { "dot", "json", "txt" }, "dot", "输出格式"),
                CapabilityParam.Choice("scope", new[] { "all", "builtIn", "custom" }, "all", "范围"),
            });
    }

    /// <inheritdoc />
    public Task<CapabilityResult> ExecuteAsync(CapabilityContext context)
    {
        try
        {
            return context.CapabilityId.ToLowerInvariant() switch
            {
                "rule.list" => Task.FromResult(ListRules(context)),
                "rule.builtinlist" => Task.FromResult(BuiltinList(context)),
                "rule.search" => Task.FromResult(Search(context)),
                "rule.sort" => Task.FromResult(Sort(context)),
                "rule.stats" => Task.FromResult(Stats(context)),
            "rule.category" => Task.FromResult(Category(context)),
            "rule.categorylist" => Task.FromResult(CategoryList(context)),
            "rule.dedupe" => Task.FromResult(Dedupe(context)),
            "rule.dependencygraph" => Task.FromResult(DependencyGraph(context)),
            "rule.export" => Task.FromResult(ExportRules(context)),
            "rule.import" => Task.FromResult(ImportRules(context)),
            "rule.severityset" => Task.FromResult(SeveritySet(context)),
            "rule.taglist" => Task.FromResult(TagList(context)),
            "rule.validate" => Task.FromResult(Validate(context)),
            "rule.validateall" => Task.FromResult(ValidateAll(context)),
                _ => Task.FromResult(CapabilityResult.Fail("CAP_UNSUPPORTED", "未实现：" + context.CapabilityId)),
            };
        }
        catch (Exception ex)
        {
            return Task.FromResult(CapabilityResult.Fail("RULE_QUERY_FAILED", "查询规则库失败：" + ex.Message));
        }
    }

    // ------------------------------------------------------------ 规则列表

    private static CapabilityResult ListRules(CapabilityContext context)
    {
        var store = RuleLibrary.LoadChecked(context.Get("scope", "global"), context.Get("instanceId"), out var failure);
        if (failure is not null)
            return failure;

        var severity = context.Get("severity", "all").ToLowerInvariant();
        var category = context.Get("category", "all").ToLowerInvariant();
        var sort = context.Get("sort", "severity").ToLowerInvariant();
        var state = context.Get("state", "all").ToLowerInvariant();
        var limit = Clamp(context.GetInt("limit", 50), 1, 500);

        var all = RuleLibrary.All(store);
        var filtered = all
            .Where(r => RuleLibrary.SeverityMatches(severity, r.Severity))
            .Where(r => RuleLibrary.CategoryMatches(category, r.Category))
            .Where(r => state != "enabled" || r.Enabled)
            .ToList();

        var shown = RuleLibrary.SortRules(filtered, sort, false).Take(limit).ToList();
        var lines = new List<string>
        {
            "规则库 " + store.StorePath + "（" + (store.Exists ? "已存在" : "尚未创建")
            + "），共 " + all.Count.ToString(CultureInfo.InvariantCulture) + " 条，匹配 "
            + filtered.Count.ToString(CultureInfo.InvariantCulture) + " 条，显示 "
            + shown.Count.ToString(CultureInfo.InvariantCulture) + " 条",
        };

        foreach (var rule in shown)
            lines.Add("  " + RuleLibrary.Describe(rule, false));

        if (shown.Count == 0)
            lines.Add("  （没有符合筛选条件的规则）");

        return CapabilityResult.Success(string.Join(Environment.NewLine, lines));
    }

    // ------------------------------------------------------------ 内置规则表

    private static CapabilityResult BuiltinList(CapabilityContext context)
    {
        var severity = context.Get("severity", "all").ToLowerInvariant();
        var category = context.Get("category", "all").ToLowerInvariant();
        var sort = context.Get("sort", "severity").ToLowerInvariant();
        var limit = Clamp(ParseInt(context.Get("limit", "50"), 50), 1, 500);
        var includePattern = context.GetBool("includePattern", false);

        var filtered = RuleLibrary.Builtins
            .Where(r => RuleLibrary.SeverityMatches(severity, r.Severity))
            .Where(r => RuleLibrary.CategoryMatches(category, r.Category))
            .ToList();

        var shown = RuleLibrary.SortRules(filtered, sort, true).Take(limit).ToList();

        var builder = new StringBuilder();
        builder.Append("内置规则共 ").Append(RuleLibrary.BuiltinCount.ToString(CultureInfo.InvariantCulture))
            .Append(" 条（只读），匹配 ").Append(filtered.Count.ToString(CultureInfo.InvariantCulture))
            .Append(" 条，显示 ").Append(shown.Count.ToString(CultureInfo.InvariantCulture)).Append(" 条");

        foreach (var rule in shown)
            builder.Append(Environment.NewLine).Append("  ").Append(RuleLibrary.Describe(rule, includePattern));

        if (shown.Count == 0)
            builder.Append(Environment.NewLine).Append("  （没有符合筛选条件的内置规则）");

        return CapabilityResult.Success(builder.ToString());
    }

    // ------------------------------------------------------------ 规则检索

    private static CapabilityResult Search(CapabilityContext context)
    {
        var keyword = context.Get("keyword").Trim();
        if (keyword.Length == 0)
            return CapabilityResult.Fail("RULE_NO_KEYWORD", "请提供要搜索的关键字");

        var store = RuleLibrary.LoadChecked(context.Get("scope", "global"), context.Get("instanceId"), out var failure);
        if (failure is not null)
            return failure;

        var field = context.Get("field", "any").ToLowerInvariant();
        var category = context.Get("category", "all").ToLowerInvariant();
        var severity = context.Get("severity", "all").ToLowerInvariant();
        var caseSensitive = context.GetBool("caseSensitive", false);
        var limit = Clamp(context.GetInt("limit", 50), 1, 500);
        var comparison = caseSensitive ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;

        bool Hit(RuleEntry rule, string value) => value.Contains(keyword, comparison);

        var matches = RuleLibrary.All(store)
            .Where(r => RuleLibrary.CategoryMatches(category, r.Category))
            .Where(r => RuleLibrary.SeverityMatches(severity, r.Severity))
            .Where(r => field switch
            {
                "id" => Hit(r, r.Id),
                "title" => Hit(r, r.Title),
                "pattern" => Hit(r, r.Pattern),
                _ => Hit(r, r.Id) || Hit(r, r.Title) || Hit(r, r.Pattern) || Hit(r, r.Suggestion),
            })
            .ToList();

        var shown = RuleLibrary.SortRules(matches, "severity", false).Take(limit).ToList();
        var lines = new List<string>
        {
            "关键字“" + keyword + "”命中 " + matches.Count.ToString(CultureInfo.InvariantCulture) + " 条规则",
        };

        foreach (var rule in shown)
            lines.Add("  " + RuleLibrary.Describe(rule, true));

        if (shown.Count == 0)
            lines.Add("  （换个关键字或放宽筛选试试）");

        return CapabilityResult.Success(string.Join(Environment.NewLine, lines));
    }

    // ------------------------------------------------------------ 规则排序

    private static CapabilityResult Sort(CapabilityContext context)
    {
        var store = RuleLibrary.LoadChecked(context.Get("scope", "global"), context.Get("instanceId"), out var failure);
        if (failure is not null)
            return failure;

        var by = context.Get("by", "severity").ToLowerInvariant();
        var direction = context.Get("direction", "asc").ToLowerInvariant();
        var category = context.Get("category", "all").ToLowerInvariant();
        var severity = context.Get("severity", "all").ToLowerInvariant();
        var keyword = context.Get("keyword").Trim();
        var limit = Clamp(context.GetInt("limit", 50), 1, 500);
        var ascending = !direction.Equals("desc", StringComparison.OrdinalIgnoreCase);

        var filtered = RuleLibrary.All(store)
            .Where(r => RuleLibrary.CategoryMatches(category, r.Category))
            .Where(r => RuleLibrary.SeverityMatches(severity, r.Severity))
            .Where(r => keyword.Length == 0
                        || r.Id.Contains(keyword, StringComparison.OrdinalIgnoreCase)
                        || r.Title.Contains(keyword, StringComparison.OrdinalIgnoreCase))
            .ToList();

        var sorted = RuleLibrary.SortRules(filtered, by, ascending).Take(limit).ToList();
        var lines = new List<string>
        {
            "按 " + SortLabel(by) + " " + (ascending ? "升序" : "降序") + " 排列 "
            + sorted.Count.ToString(CultureInfo.InvariantCulture) + " / "
            + filtered.Count.ToString(CultureInfo.InvariantCulture) + " 条",
        };

        foreach (var rule in sorted)
            lines.Add("  " + RuleLibrary.Describe(rule, false));

        if (sorted.Count == 0)
            lines.Add("  （没有符合筛选条件的规则）");

        return CapabilityResult.Success(string.Join(Environment.NewLine, lines));
    }

    // ------------------------------------------------------------ 规则统计

    private static CapabilityResult Stats(CapabilityContext context)
    {
        var store = RuleLibrary.LoadChecked(context.Get("scope", "global"), context.Get("instanceId"), out var failure);
        if (failure is not null)
            return failure;

        var groupBy = context.Get("groupBy", "category").ToLowerInvariant();
        var severity = context.Get("severity", "all").ToLowerInvariant();
        var format = context.Get("format", "txt").ToLowerInvariant();
        var includeEmpty = context.GetBool("includeEmpty", false);
        var limit = Clamp(context.GetInt("limit", 100), 1, 1000);

        var rules = RuleLibrary.All(store)
            .Where(r => RuleLibrary.SeverityMatches(severity, r.Severity))
            .ToList();

        var rows = Aggregate(rules, groupBy, includeEmpty)
            .Take(limit)
            .ToList();

        var totalRules = rules.Count;
        var totalEnabled = rules.Count(r => r.Enabled);
        var totalHits = rules.Sum(r => r.Hits);

        var body = RenderRows(format, "规则统计（按" + GroupLabel(groupBy) + "）", rows);
        var message = "规则 " + totalRules.ToString(CultureInfo.InvariantCulture)
                      + " 条 / 启用 " + totalEnabled.ToString(CultureInfo.InvariantCulture)
                      + " 条 / 累计命中 " + totalHits.ToString(CultureInfo.InvariantCulture)
                      + " 次" + Environment.NewLine + body;

        return CapabilityResult.Success(message);
    }

    private static IReadOnlyList<(string Key, int Rules, int Enabled, int Hits)> Aggregate(
        IReadOnlyList<RuleEntry> rules, string groupBy, bool includeEmpty)
    {
        var rows = new List<(string Key, int Rules, int Enabled, int Hits)>();

        foreach (var group in rules.GroupBy(r => KeyOf(r, groupBy), StringComparer.OrdinalIgnoreCase))
        {
            var items = group.ToList();
            rows.Add((group.Key, items.Count, items.Count(r => r.Enabled), items.Sum(r => r.Hits)));
        }

        if (includeEmpty)
        {
            foreach (var key in KnownKeys(groupBy))
            {
                if (rows.Any(row => row.Key.Equals(key, StringComparison.OrdinalIgnoreCase)))
                    continue;
                rows.Add((key, 0, 0, 0));
            }
        }

        return rows
            .OrderByDescending(row => row.Rules)
            .ThenBy(row => row.Key, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static string KeyOf(RuleEntry rule, string groupBy) => groupBy switch
    {
        "severity" => RuleLibrary.SeverityLabel(rule.Severity),
        "source" => rule.Builtin ? "内置" : "用户",
        "enabled" => rule.Enabled ? "启用" : "停用",
        "rule" => rule.Id,
        _ => RuleLibrary.CategoryLabel(rule.Category),
    };

    private static IReadOnlyList<string> KnownKeys(string groupBy) => groupBy switch
    {
        "severity" => new[] { "错误", "警告", "提示" },
        "source" => new[] { "内置", "用户" },
        "enabled" => new[] { "启用", "停用" },
        "rule" => Array.Empty<string>(),
        _ => new[] { "内存", "模组", "Java", "显卡", "网络", "其它" },
    };

    private static string RenderRows(
        string format, string title, IReadOnlyList<(string Key, int Rules, int Enabled, int Hits)> rows)
    {
        switch (format)
        {
            case "json":
            {
                var payload = rows.Select(row => new
                {
                    key = row.Key,
                    rules = row.Rules,
                    enabled = row.Enabled,
                    hits = row.Hits,
                }).ToArray();
                return RuleLibrary.OneLine(JsonSerializer.Serialize(new
                {
                    title,
                    generatedAt = DateTimeOffset.Now.ToString("O", CultureInfo.InvariantCulture),
                    rows = payload,
                }));
            }

            case "md":
            {
                var builder = new StringBuilder();
                builder.Append("## ").Append(title).Append(Environment.NewLine).Append(Environment.NewLine);
                builder.Append("| 维度 | 规则 | 启用 | 命中 |").Append(Environment.NewLine);
                builder.Append("| --- | --- | --- | --- |").Append(Environment.NewLine);
                foreach (var row in rows)
                {
                    builder.Append("| ").Append(row.Key).Append(" | ")
                        .Append(row.Rules.ToString(CultureInfo.InvariantCulture)).Append(" | ")
                        .Append(row.Enabled.ToString(CultureInfo.InvariantCulture)).Append(" | ")
                        .Append(row.Hits.ToString(CultureInfo.InvariantCulture)).Append(" |")
                        .Append(Environment.NewLine);
                }

                return builder.ToString();
            }

            case "html":
            {
                var builder = new StringBuilder();
                builder.Append("<table><caption>").Append(ReportArchive.HtmlEscape(title))
                    .Append("</caption><tr><th>维度</th><th>规则</th><th>启用</th><th>命中</th></tr>");
                foreach (var row in rows)
                {
                    builder.Append("<tr><td>").Append(ReportArchive.HtmlEscape(row.Key))
                        .Append("</td><td>").Append(row.Rules.ToString(CultureInfo.InvariantCulture))
                        .Append("</td><td>").Append(row.Enabled.ToString(CultureInfo.InvariantCulture))
                        .Append("</td><td>").Append(row.Hits.ToString(CultureInfo.InvariantCulture))
                        .Append("</td></tr>");
                }

                return builder.Append("</table>").ToString();
            }

            default:
            {
                var builder = new StringBuilder();
                builder.Append(title).Append(Environment.NewLine);
                foreach (var row in rows)
                {
                    builder.Append("  ").Append(row.Key).Append("：")
                        .Append(row.Rules.ToString(CultureInfo.InvariantCulture)).Append(" 条（启用 ")
                        .Append(row.Enabled.ToString(CultureInfo.InvariantCulture)).Append("，命中 ")
                        .Append(row.Hits.ToString(CultureInfo.InvariantCulture)).Append(" 次）")
                        .Append(Environment.NewLine);
                }

                return builder.ToString().TrimEnd();
            }
        }
    }

    private static string SortLabel(string sort) => sort.ToLowerInvariant() switch
    {
        "time" => "时间",
        "category" => "分类",
        _ => "级别",
    };

    private static string GroupLabel(string groupBy) => groupBy.ToLowerInvariant() switch
    {
        "severity" => "级别",
        "source" => "来源",
        "enabled" => "启用状态",
        "rule" => "单条规则",
        _ => "分类",
    };

    private static int ParseInt(string raw, int fallback)
        => int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) ? value : fallback;

    private static int Clamp(int value, int min, int max)
        => value < min ? min : value > max ? max : value;
}
