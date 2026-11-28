// 规则目录域的落地实现：分类/标签清单、去重、依赖图、导入导出、严重级别调整、
// 校验（单条与全量）。
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using SL.Core.Boot;
using SL.Core.Capabilities;

namespace SL.Core.Capabilities.Executors;

public sealed partial class RuleCatalogCapabilities
{
    /// <summary>按分类聚合规则数量。</summary>
    private static CapabilityResult Category(CapabilityContext context)
    {
        var scope = context.Get("scope", "global").ToLowerInvariant();
        if (!SettingsGuard.InOptions(scope, RuleLibrary.ScopeValues))
            return SettingsGuard.BadArg("scope", scope, RuleLibrary.ScopeValues);

        var instanceId = context.Get("instanceId");
        var format = SettingsGuard.Canonical(context.Get("format", "txt"), RuleLibrary.FormatValues);

        var store = RuleLibrary.LoadChecked(scope, instanceId, out var failure);
        if (failure is not null)
            return failure;

        if (context.DryRun)
            return CapabilityResult.Planned("将统计 " + scope + " 规则库的分类分布");

        var all = RuleLibrary.All(store);
        var rows = all
            .GroupBy(rule => RuleLibrary.NormalizeCategory(rule.Category), StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(group => group.Count())
            .Select(group => (IReadOnlyList<string>)new[]
            {
                RuleLibrary.CategoryLabel(group.Key),
                group.Count().ToString(CultureInfo.InvariantCulture),
                group.Count(rule => rule.Enabled).ToString(CultureInfo.InvariantCulture),
                group.Count(rule => rule.Builtin).ToString(CultureInfo.InvariantCulture),
            })
            .ToList();

        var body = LogTarget.Table(format, "规则分类分布",
            new[] { "分类", "规则数", "启用", "内置" }, rows);

        return CapabilityResult.Success("共 " + all.Count.ToString(CultureInfo.InvariantCulture)
            + " 条规则，" + rows.Count.ToString(CultureInfo.InvariantCulture) + " 个分类"
            + Environment.NewLine + body);
    }

    /// <summary>列出所有规则分类（含空分类）。</summary>
    private static CapabilityResult CategoryList(CapabilityContext context)
    {
        var format = SettingsGuard.Canonical(context.Get("format", "txt"), RuleLibrary.FormatValues);
        if (context.DryRun)
            return CapabilityResult.Planned("将列出规则分类");

        var rows = RuleLibrary.CategoryFilterValues
            .Select(category => (IReadOnlyList<string>)new[]
            {
                category,
                RuleLibrary.CategoryLabel(category),
                category == "all" ? "（筛选用通配）" : "可筛选",
            })
            .ToList();

        var body = LogTarget.Table(format, "规则分类",
            new[] { "取值", "名称", "说明" }, rows);

        return CapabilityResult.Success("共 " + rows.Count.ToString(CultureInfo.InvariantCulture)
            + " 个分类取值" + Environment.NewLine + body);
    }

    /// <summary>按签名去重用户规则。</summary>
    private static CapabilityResult Dedupe(CapabilityContext context)
    {
        var scope = context.Get("scope", "global").ToLowerInvariant();
        if (!SettingsGuard.InOptions(scope, RuleLibrary.ScopeValues))
            return SettingsGuard.BadArg("scope", scope, RuleLibrary.ScopeValues);

        var instanceId = context.Get("instanceId");
        var keep = context.Get("keep", "oldest").ToLowerInvariant();

        var store = RuleLibrary.LoadChecked(scope, instanceId, out var failure);
        if (failure is not null)
            return failure;

        var groups = store.UserRules
            .GroupBy(rule => rule.Pattern, StringComparer.OrdinalIgnoreCase)
            .Where(group => group.Count() > 1)
            .ToList();

        if (groups.Count == 0)
            return CapabilityResult.Success("用户规则里没有重复签名");

        var doomed = new List<RuleEntry>();
        foreach (var group in groups)
        {
            var ordered = keep == "newest"
                ? group.OrderByDescending(rule => rule.CreatedAt).ToList()
                : group.OrderBy(rule => rule.CreatedAt).ToList();
            doomed.AddRange(ordered.Skip(1));
        }

        if (context.DryRun)
            return CapabilityResult.Planned("将删除 " + doomed.Count.ToString(CultureInfo.InvariantCulture)
                + " 条重复规则（保留 " + keep + "）");

        foreach (var rule in doomed)
            store.UserRules.Remove(rule);

        if (!RuleLibrary.Save(store, out var error))
            return CapabilityResult.Fail("RULE_SAVE_FAILED", "保存规则库失败：" + error);

        return CapabilityResult.Success("已删除 " + doomed.Count.ToString(CultureInfo.InvariantCulture)
            + " 条重复规则，剩余 " + store.UserRules.Count.ToString(CultureInfo.InvariantCulture)
            + " 条用户规则（保留策略 " + keep + "）", new[] { store.StorePath });
    }

    /// <summary>输出规则之间的关系图（同分类 / 同签名）。</summary>
    private static CapabilityResult DependencyGraph(CapabilityContext context)
    {
        var scope = context.Get("scope", "global").ToLowerInvariant();
        if (!SettingsGuard.InOptions(scope, RuleLibrary.ScopeValues))
            return SettingsGuard.BadArg("scope", scope, RuleLibrary.ScopeValues);

        var instanceId = context.Get("instanceId");
        var format = SettingsGuard.Canonical(context.Get("format", "dot"), new[] { "dot", "txt", "json" });

        var store = RuleLibrary.LoadChecked(scope, instanceId, out var failure);
        if (failure is not null)
            return failure;

        if (context.DryRun)
            return CapabilityResult.Planned("将输出 " + scope + " 规则库的关系图（" + format + "）");

        var all = RuleLibrary.All(store);

        if (format == "dot")
        {
            var builder = new StringBuilder();
            builder.AppendLine("digraph rules {");
            builder.AppendLine("  rankdir=LR;");
            builder.AppendLine("  node [shape=box, fontsize=9];");

            foreach (var group in all.GroupBy(rule => RuleLibrary.NormalizeCategory(rule.Category),
                         StringComparer.OrdinalIgnoreCase))
            {
                builder.AppendLine("  subgraph cluster_" + group.Key + " {");
                builder.AppendLine("    label=\"" + RuleLibrary.CategoryLabel(group.Key) + "\";");
                foreach (var rule in group)
                    builder.AppendLine("    \"" + rule.Id + "\" [label=\"" + rule.Id + "\\n"
                        + rule.Title.Replace("\"", "'", StringComparison.Ordinal) + "\"];");
                builder.AppendLine("  }");
            }

            builder.AppendLine("}");
            return CapabilityResult.Success("规则关系图（DOT）" + Environment.NewLine + builder.ToString());
        }

        var rows = all
            .GroupBy(rule => RuleLibrary.NormalizeCategory(rule.Category), StringComparer.OrdinalIgnoreCase)
            .Select(group => (IReadOnlyList<string>)new[]
            {
                RuleLibrary.CategoryLabel(group.Key),
                group.Count().ToString(CultureInfo.InvariantCulture),
                string.Join(", ", group.Take(6).Select(rule => rule.Id)),
            })
            .ToList();

        var body = LogTarget.Table(format, "规则关系图",
            new[] { "分类", "规则数", "规则 id" }, rows);

        return CapabilityResult.Success("共 " + all.Count.ToString(CultureInfo.InvariantCulture)
            + " 条规则" + Environment.NewLine + body);
    }

    /// <summary>把规则库导出为文件。</summary>
    private static CapabilityResult ExportRules(CapabilityContext context)
    {
        var scope = context.Get("scope", "global").ToLowerInvariant();
        if (!SettingsGuard.InOptions(scope, RuleLibrary.ScopeValues))
            return SettingsGuard.BadArg("scope", scope, RuleLibrary.ScopeValues);

        var instanceId = context.Get("instanceId");
        var format = SettingsGuard.Canonical(context.Get("format", "json"), new[] { "json", "txt", "md" });

        var store = RuleLibrary.LoadChecked(scope, instanceId, out var failure);
        if (failure is not null)
            return failure;

        var all = RuleLibrary.All(store);
        if (all.Count == 0)
            return CapabilityResult.Fail("RULE_EMPTY", "规则库是空的");

        var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        var path = Path.Combine(Runtime.Root, "rules", "exports", "rules-" + scope + "-" + stamp
            + (format == "json" ? ".json" : ".txt"));

        if (context.DryRun)
            return CapabilityResult.Planned("将把 " + all.Count.ToString(CultureInfo.InvariantCulture)
                + " 条规则导出到 " + path);

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var text = format switch
            {
                "json" => JsonSerializer.Serialize(all, new JsonSerializerOptions { WriteIndented = true }),
                "md" => BuildMarkdown(all),
                _ => string.Join(Environment.NewLine, all.Select(rule => RuleLibrary.Describe(rule, true))),
            };
            File.WriteAllText(path, text, new UTF8Encoding(false));

            return CapabilityResult.Success("已导出 " + all.Count.ToString(CultureInfo.InvariantCulture)
                + " 条规则到 " + path, new[] { path });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return CapabilityResult.Fail("RULE_EXPORT_FAILED", "导出失败：" + ex.Message);
        }
    }

    /// <summary>从文件导入用户规则。</summary>
    private static CapabilityResult ImportRules(CapabilityContext context)
    {
        var file = context.Get("file").Trim();
        if (file.Length == 0)
            return CapabilityResult.Fail("RULE_NO_FILE", "缺少 file：规则文件路径");
        if (FileSupport.HasTraversal(file))
            return CapabilityResult.Fail("RULE_BAD_PATH", "路径包含 .. 片段，已拒绝");
        if (!File.Exists(file))
            return CapabilityResult.Fail("RULE_NO_FILE", "规则文件不存在：" + file);

        var scope = context.Get("scope", "global").ToLowerInvariant();
        if (!SettingsGuard.InOptions(scope, RuleLibrary.ScopeValues))
            return SettingsGuard.BadArg("scope", scope, RuleLibrary.ScopeValues);

        var instanceId = context.Get("instanceId");
        var merge = !string.Equals(context.Get("mode", "merge"), "replace", StringComparison.OrdinalIgnoreCase);

        List<RuleEntry>? incoming;
        try
        {
            incoming = JsonSerializer.Deserialize<List<RuleEntry>>(File.ReadAllText(file));
        }
        catch (Exception ex) when (ex is IOException or JsonException)
        {
            return CapabilityResult.Fail("RULE_BAD_FILE", "规则文件解析失败：" + ex.Message);
        }

        if (incoming is null || incoming.Count == 0)
            return CapabilityResult.Fail("RULE_EMPTY_FILE", "规则文件里没有规则");

        var store = RuleLibrary.LoadChecked(scope, instanceId, out var failure);
        if (failure is not null)
            return failure;

        var imported = 0;
        var skipped = 0;
        if (!merge)
            store.UserRules.Clear();

        foreach (var rule in incoming)
        {
            if (string.IsNullOrWhiteSpace(rule.Pattern) || string.IsNullOrWhiteSpace(rule.Title))
            {
                skipped++;
                continue;
            }

            if (RuleLibrary.TryBuild(rule.Pattern, ignoreCase: true, out _) is null)
            {
                skipped++;
                continue;
            }

            if (store.UserRules.Any(existing =>
                    existing.Pattern.Equals(rule.Pattern, StringComparison.OrdinalIgnoreCase)))
            {
                skipped++;
                continue;
            }

            var clone = RuleLibrary.Clone(rule);
            clone.Id = string.IsNullOrWhiteSpace(rule.Id) || RuleLibrary.IsBuiltinId(rule.Id)
                ? RuleLibrary.NextRuleId(store, rule.Title)
                : rule.Id;
            clone.Builtin = false;
            clone.CreatedAt = DateTimeOffset.Now;

            store.UserRules.Add(clone);
            imported++;
        }

        if (imported == 0)
            return CapabilityResult.Fail("RULE_IMPORT_EMPTY",
                "没有可导入的规则（跳过 " + skipped.ToString(CultureInfo.InvariantCulture) + " 条）");

        if (context.DryRun)
            return CapabilityResult.Planned("将导入 " + imported.ToString(CultureInfo.InvariantCulture)
                + " 条规则（跳过 " + skipped.ToString(CultureInfo.InvariantCulture) + " 条）");

        if (!RuleLibrary.Save(store, out var error))
            return CapabilityResult.Fail("RULE_SAVE_FAILED", "保存规则库失败：" + error);

        return CapabilityResult.Success("已导入 " + imported.ToString(CultureInfo.InvariantCulture)
            + " 条规则" + (skipped > 0 ? "，跳过 " + skipped.ToString(CultureInfo.InvariantCulture) + " 条" : "")
            + "，当前用户规则 " + store.UserRules.Count.ToString(CultureInfo.InvariantCulture) + " 条",
            new[] { store.StorePath });
    }

    /// <summary>批量调整规则严重级别。</summary>
    private static CapabilityResult SeveritySet(CapabilityContext context)
    {
        var scope = context.Get("scope", "global").ToLowerInvariant();
        if (!SettingsGuard.InOptions(scope, RuleLibrary.ScopeValues))
            return SettingsGuard.BadArg("scope", scope, RuleLibrary.ScopeValues);

        var instanceId = context.Get("instanceId");
        var severity = RuleLibrary.NormalizeSeverity(context.Get("severity", "warn"));
        if (!SettingsGuard.InOptions(severity, RuleLibrary.SeverityEditValues))
            return SettingsGuard.BadArg("severity", severity, RuleLibrary.SeverityEditValues);

        var ids = RuleLibrary.SplitIds(context.Get("ids"));
        var category = context.Get("category", "all").ToLowerInvariant();

        var store = RuleLibrary.LoadChecked(scope, instanceId, out var failure);
        if (failure is not null)
            return failure;

        var targets = store.UserRules
            .Where(rule => ids.Count == 0 || ids.Contains(rule.Id, StringComparer.OrdinalIgnoreCase))
            .Where(rule => RuleLibrary.CategoryMatches(category, rule.Category))
            .ToList();

        if (targets.Count == 0)
            return CapabilityResult.Success("没有需要调整级别的规则"
                + (ids.Count > 0 ? "（ids 未命中）" : "（分类下没有用户规则）"));

        if (context.DryRun)
            return CapabilityResult.Planned("将把 " + targets.Count.ToString(CultureInfo.InvariantCulture)
                + " 条规则的级别改为 " + severity);

        foreach (var rule in targets)
            rule.Severity = severity;

        if (!RuleLibrary.Save(store, out var error))
            return CapabilityResult.Fail("RULE_SAVE_FAILED", "保存规则库失败：" + error);

        return CapabilityResult.Success("已把 " + targets.Count.ToString(CultureInfo.InvariantCulture)
            + " 条规则的级别改为 " + RuleLibrary.SeverityLabel(severity)
            + "（" + string.Join(", ", targets.Take(5).Select(rule => rule.Id)) + "）",
            new[] { store.StorePath });
    }

    /// <summary>列出规则标签（这里把分类当作标签维度）。</summary>
    private static CapabilityResult TagList(CapabilityContext context)
    {
        var scope = context.Get("scope", "global").ToLowerInvariant();
        if (!SettingsGuard.InOptions(scope, RuleLibrary.ScopeValues))
            return SettingsGuard.BadArg("scope", scope, RuleLibrary.ScopeValues);

        var instanceId = context.Get("instanceId");
        var format = SettingsGuard.Canonical(context.Get("format", "txt"), RuleLibrary.FormatValues);
        var minCount = Math.Max(1, context.GetInt("minCount", 1));

        var store = RuleLibrary.LoadChecked(scope, instanceId, out var failure);
        if (failure is not null)
            return failure;

        if (context.DryRun)
            return CapabilityResult.Planned("将列出规则标签（最少出现 " + minCount + " 次）");

        var rows = RuleLibrary.All(store)
            .GroupBy(rule => RuleLibrary.NormalizeCategory(rule.Category), StringComparer.OrdinalIgnoreCase)
            .Where(group => group.Count() >= minCount)
            .OrderByDescending(group => group.Count())
            .Select(group => (IReadOnlyList<string>)new[]
            {
                group.Key,
                RuleLibrary.CategoryLabel(group.Key),
                group.Count().ToString(CultureInfo.InvariantCulture),
                group.Count(rule => rule.Severity == "error").ToString(CultureInfo.InvariantCulture),
            })
            .ToList();

        var body = LogTarget.Table(format, "规则标签（分类维度）",
            new[] { "标签", "名称", "数量", "其中 error" }, rows);

        return CapabilityResult.Success("共 " + rows.Count.ToString(CultureInfo.InvariantCulture)
            + " 个标签" + Environment.NewLine + body);
    }

    /// <summary>校验单条规则的正则与必填字段。</summary>
    private static CapabilityResult Validate(CapabilityContext context)
    {
        var id = context.Get("id").Trim();
        var pattern = context.Get("pattern").Trim();

        var scope = context.Get("scope", "global").ToLowerInvariant();
        if (!SettingsGuard.InOptions(scope, RuleLibrary.ScopeValues))
            return SettingsGuard.BadArg("scope", scope, RuleLibrary.ScopeValues);

        var instanceId = context.Get("instanceId");

        if (id.Length == 0 && pattern.Length == 0)
            return CapabilityResult.Fail("RULE_NO_TARGET", "需要 id 或 pattern 之一");

        if (context.DryRun)
            return CapabilityResult.Planned("将校验规则 " + (id.Length > 0 ? id : pattern));

        if (pattern.Length > 0)
        {
            var regex = RuleLibrary.TryBuild(pattern, ignoreCase: true, out var error);
            return regex is null
                ? CapabilityResult.Fail("RULE_BAD_REGEX", "正则无效：" + error)
                : CapabilityResult.Success("正则可用，匹配器已就绪");
        }

        var store = RuleLibrary.LoadChecked(scope, instanceId, out var failure);
        if (failure is not null)
            return failure;

        var rule = RuleLibrary.All(store).FirstOrDefault(candidate =>
            candidate.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
        if (rule is null)
            return CapabilityResult.Fail("RULE_NOT_FOUND", "找不到规则：" + id);

        var problems = new List<string>();
        if (rule.Title.Length == 0)
            problems.Add("缺少标题");
        if (rule.Pattern.Length == 0)
            problems.Add("缺少正则");
        else if (RuleLibrary.TryBuild(rule.Pattern, ignoreCase: true, out var patternError) is null)
            problems.Add("正则无效：" + patternError);
        if (!SettingsGuard.InOptions(RuleLibrary.NormalizeSeverity(rule.Severity),
                RuleLibrary.SeverityEditValues))
            problems.Add("级别取值非法：" + rule.Severity);

        return problems.Count == 0
            ? CapabilityResult.Success("规则 " + rule.Id + " 校验通过：" + RuleLibrary.Describe(rule, false))
            : CapabilityResult.Fail("RULE_VALIDATE_FAILED",
                "规则 " + rule.Id + " 有 " + problems.Count.ToString(CultureInfo.InvariantCulture)
                + " 个问题：" + string.Join("；", problems));
    }

    /// <summary>全量校验规则库。</summary>
    private static CapabilityResult ValidateAll(CapabilityContext context)
    {
        var scope = context.Get("scope", "global").ToLowerInvariant();
        if (!SettingsGuard.InOptions(scope, RuleLibrary.ScopeValues))
            return SettingsGuard.BadArg("scope", scope, RuleLibrary.ScopeValues);

        var instanceId = context.Get("instanceId");
        var format = SettingsGuard.Canonical(context.Get("format", "txt"), RuleLibrary.FormatValues);
        var mode = context.Get("mode", "quick").ToLowerInvariant();

        var store = RuleLibrary.LoadChecked(scope, instanceId, out var failure);
        if (failure is not null)
            return failure;

        if (context.DryRun)
            return CapabilityResult.Planned("将全量校验 " + scope + " 规则库（mode=" + mode + "）");

        var all = RuleLibrary.All(store);
        var rows = new List<IReadOnlyList<string>>();

        foreach (var rule in all)
        {
            context.Cancellation.ThrowIfCancellationRequested();
            var problems = new List<string>();

            if (rule.Title.Length == 0)
                problems.Add("缺标题");
            if (rule.Pattern.Length == 0)
                problems.Add("缺正则");
            else if (RuleLibrary.TryBuild(rule.Pattern, ignoreCase: true, out var error) is null)
                problems.Add("正则无效：" + error);

            if (mode != "quick")
            {
                if (!SettingsGuard.InOptions(RuleLibrary.NormalizeSeverity(rule.Severity),
                        RuleLibrary.SeverityEditValues))
                    problems.Add("级别非法");
                if (RuleLibrary.NormalizeCategory(rule.Category) == "other"
                    && !RuleLibrary.CategoryEditValues.Contains("other"))
                    problems.Add("分类非法");
            }

            if (problems.Count > 0)
                rows.Add(new[] { rule.Id, string.Join("；", problems) });
        }

        var body = LogTarget.Table(format, "规则库全量校验 " + scope,
            new[] { "规则", "问题" }, rows);

        return rows.Count == 0
            ? CapabilityResult.Success("校验 " + all.Count.ToString(CultureInfo.InvariantCulture)
                + " 条规则，全部通过")
            : CapabilityResult.Fail("RULE_VALIDATE_FAILED",
                "校验 " + all.Count.ToString(CultureInfo.InvariantCulture) + " 条规则，发现 "
                + rows.Count.ToString(CultureInfo.InvariantCulture) + " 条有问题"
                + Environment.NewLine + body);
    }

    private static string BuildMarkdown(IReadOnlyList<RuleEntry> rules)
    {
        var builder = new StringBuilder();
        builder.AppendLine("# 规则库导出");
        builder.AppendLine();
        builder.AppendLine("| id | 级别 | 分类 | 标题 | 签名 |");
        builder.AppendLine("| --- | --- | --- | --- | --- |");
        foreach (var rule in rules)
        {
            builder.AppendLine("| " + rule.Id + " | " + rule.Severity + " | "
                + RuleLibrary.CategoryLabel(rule.Category) + " | "
                + rule.Title.Replace("|", "\\|", StringComparison.Ordinal) + " | `"
                + rule.Pattern.Replace("|", "\\|", StringComparison.Ordinal) + "` |");
        }

        return builder.ToString();
    }
}