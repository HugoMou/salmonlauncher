// 规则编辑域补充：创建、克隆、删除、改名、演练、单条测试与日志匹配。
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using SL.Core.Boot;
using SL.Core.Capabilities;
using SL.Core.Instances;

namespace SL.Core.Capabilities.Executors;

public sealed partial class RuleEditCapabilities
{
    /// <summary>创建一条用户规则。</summary>
    private static CapabilityResult Create(CapabilityContext context)
    {
        var title = context.Get("title").Trim();
        var pattern = context.Get("pattern").Trim();
        if (title.Length == 0)
            return CapabilityResult.Fail("RULE_NO_TITLE", "缺少 title：规则标题");
        if (pattern.Length == 0)
            return CapabilityResult.Fail("RULE_NO_PATTERN", "缺少 pattern：正则签名");

        var regex = RuleLibrary.TryBuild(pattern, ignoreCase: true, out var error);
        if (regex is null)
            return CapabilityResult.Fail("RULE_BAD_REGEX", "正则无效：" + error);

        var scope = context.Get("scope", "global").ToLowerInvariant();
        if (!SettingsGuard.InOptions(scope, RuleLibrary.ScopeValues))
            return SettingsGuard.BadArg("scope", scope, RuleLibrary.ScopeValues);

        var instanceId = context.Get("instanceId");
        var severity = RuleLibrary.NormalizeSeverity(context.Get("severity", "warn"));
        if (!SettingsGuard.InOptions(severity, RuleLibrary.SeverityEditValues))
            return SettingsGuard.BadArg("severity", severity, RuleLibrary.SeverityEditValues);

        var category = RuleLibrary.NormalizeCategory(context.Get("category", "other"));

        var store = RuleLibrary.LoadChecked(scope, instanceId, out var failure);
        if (failure is not null)
            return failure;

        if (store.UserRules.Any(rule => rule.Pattern.Equals(pattern, StringComparison.OrdinalIgnoreCase)))
            return CapabilityResult.Fail("RULE_DUPLICATE", "已存在相同签名的规则：" + pattern);

        var entry = new RuleEntry
        {
            Id = RuleLibrary.NextRuleId(store, title),
            Pattern = pattern,
            Title = title,
            Category = category,
            Severity = severity,
            Suggestion = context.Get("suggestion").Trim(),
            Builtin = false,
            Enabled = true,
            CreatedAt = DateTimeOffset.Now,
        };

        if (context.DryRun)
            return CapabilityResult.Planned("将新建规则 " + entry.Id + "（" + title + "，级别 " + severity + "）");

        store.UserRules.Add(entry);
        if (!RuleLibrary.Save(store, out var saveError))
            return CapabilityResult.Fail("RULE_SAVE_FAILED", "保存规则库失败：" + saveError);

        return CapabilityResult.Success("已新建规则 " + entry.Id + "：" + title
            + "（" + RuleLibrary.CategoryLabel(category) + " / "
            + RuleLibrary.SeverityLabel(severity) + "）", new[] { store.StorePath });
    }

    /// <summary>克隆一条规则为新的用户规则。</summary>
    private static CapabilityResult CloneRule(CapabilityContext context)
    {
        var id = context.Get("id").Trim();
        if (id.Length == 0)
            return CapabilityResult.Fail("RULE_NO_ID", "缺少 id：要克隆的规则");

        var scope = context.Get("scope", "global").ToLowerInvariant();
        if (!SettingsGuard.InOptions(scope, RuleLibrary.ScopeValues))
            return SettingsGuard.BadArg("scope", scope, RuleLibrary.ScopeValues);

        var instanceId = context.Get("instanceId");
        var store = RuleLibrary.LoadChecked(scope, instanceId, out var failure);
        if (failure is not null)
            return failure;

        var source = RuleLibrary.All(store).FirstOrDefault(rule =>
            rule.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
        if (source is null)
            return CapabilityResult.Fail("RULE_NOT_FOUND", "找不到规则：" + id);

        var newTitle = context.Get("title").Trim();
        if (newTitle.Length == 0)
            newTitle = source.Title + "（副本）";

        var clone = RuleLibrary.Clone(source);
        clone.Id = RuleLibrary.NextRuleId(store, newTitle);
        clone.Title = newTitle;
        clone.Builtin = false;
        clone.CreatedAt = DateTimeOffset.Now;

        if (context.DryRun)
            return CapabilityResult.Planned("将把 " + source.Id + " 克隆为 " + clone.Id);

        store.UserRules.Add(clone);
        if (!RuleLibrary.Save(store, out var saveError))
            return CapabilityResult.Fail("RULE_SAVE_FAILED", "保存规则库失败：" + saveError);

        return CapabilityResult.Success("已克隆 " + source.Id + " → " + clone.Id
            + "：" + clone.Title, new[] { store.StorePath });
    }

    /// <summary>删除用户规则。</summary>
    private static CapabilityResult DeleteRule(CapabilityContext context)
    {
        var ids = RuleLibrary.SplitIds(context.Get("id").Trim().Length > 0
            ? context.Get("id")
            : context.Get("ids"));

        if (ids.Count == 0)
            return CapabilityResult.Fail("RULE_NO_ID", "缺少 id：要删除的规则（可逗号分隔多条）");

        var scope = context.Get("scope", "global").ToLowerInvariant();
        if (!SettingsGuard.InOptions(scope, RuleLibrary.ScopeValues))
            return SettingsGuard.BadArg("scope", scope, RuleLibrary.ScopeValues);

        var instanceId = context.Get("instanceId");
        var store = RuleLibrary.LoadChecked(scope, instanceId, out var failure);
        if (failure is not null)
            return failure;

        var builtinHits = ids.Where(RuleLibrary.IsBuiltinId).ToList();
        if (builtinHits.Count > 0)
            return CapabilityResult.Fail("RULE_BUILTIN_READONLY",
                "内置规则不能删除（只能停用）：" + string.Join(", ", builtinHits));

        var doomed = store.UserRules
            .Where(rule => ids.Contains(rule.Id, StringComparer.OrdinalIgnoreCase))
            .ToList();

        if (doomed.Count == 0)
            return CapabilityResult.Fail("RULE_NOT_FOUND", "没有命中任何用户规则：" + string.Join(", ", ids));

        if (context.DryRun)
            return CapabilityResult.Planned("将删除 " + doomed.Count.ToString(CultureInfo.InvariantCulture)
                + " 条规则：" + string.Join(", ", doomed.Select(rule => rule.Id)));

        foreach (var rule in doomed)
            store.UserRules.Remove(rule);

        if (!RuleLibrary.Save(store, out var saveError))
            return CapabilityResult.Fail("RULE_SAVE_FAILED", "保存规则库失败：" + saveError);

        return CapabilityResult.Success("已删除 " + doomed.Count.ToString(CultureInfo.InvariantCulture)
            + " 条规则，剩余用户规则 " + store.UserRules.Count.ToString(CultureInfo.InvariantCulture) + " 条",
            new[] { store.StorePath });
    }

    /// <summary>改规则标题 / 级别 / 分类 / 建议。</summary>
    private static CapabilityResult RenameRule(CapabilityContext context)
    {
        var id = context.Get("id").Trim();
        if (id.Length == 0)
            return CapabilityResult.Fail("RULE_NO_ID", "缺少 id：要改的规则");

        var scope = context.Get("scope", "global").ToLowerInvariant();
        if (!SettingsGuard.InOptions(scope, RuleLibrary.ScopeValues))
            return SettingsGuard.BadArg("scope", scope, RuleLibrary.ScopeValues);

        var instanceId = context.Get("instanceId");
        var store = RuleLibrary.LoadChecked(scope, instanceId, out var failure);
        if (failure is not null)
            return failure;

        if (RuleLibrary.IsBuiltinId(id))
            return CapabilityResult.Fail("RULE_BUILTIN_READONLY", "内置规则不可改名：" + id);

        var rule = store.UserRules.FirstOrDefault(candidate =>
            candidate.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
        if (rule is null)
            return CapabilityResult.Fail("RULE_NOT_FOUND", "找不到用户规则：" + id);

        var newTitle = context.Get("title").Trim();
        var newSeverity = context.Get("severity").Trim();
        var newCategory = context.Get("category").Trim();
        var newSuggestion = context.Get("suggestion").Trim();

        if (newTitle.Length == 0 && newSeverity.Length == 0
            && newCategory.Length == 0 && newSuggestion.Length == 0)
            return CapabilityResult.Fail("RULE_NO_CHANGE", "至少要给 title / severity / category / suggestion 之一");

        var changes = new List<string>();
        if (newTitle.Length > 0 && !newTitle.Equals(rule.Title, StringComparison.Ordinal))
        {
            changes.Add("标题 → " + newTitle);
            rule.Title = newTitle;
        }
        if (newSeverity.Length > 0)
        {
            var normalized = RuleLibrary.NormalizeSeverity(newSeverity);
            if (!SettingsGuard.InOptions(normalized, RuleLibrary.SeverityEditValues))
                return SettingsGuard.BadArg("severity", newSeverity, RuleLibrary.SeverityEditValues);
            if (!normalized.Equals(rule.Severity, StringComparison.OrdinalIgnoreCase))
            {
                changes.Add("级别 → " + normalized);
                rule.Severity = normalized;
            }
        }
        if (newCategory.Length > 0)
        {
            var normalized = RuleLibrary.NormalizeCategory(newCategory);
            if (!normalized.Equals(rule.Category, StringComparison.OrdinalIgnoreCase))
            {
                changes.Add("分类 → " + normalized);
                rule.Category = normalized;
            }
        }
        if (newSuggestion.Length > 0 && !newSuggestion.Equals(rule.Suggestion, StringComparison.Ordinal))
        {
            changes.Add("建议已更新");
            rule.Suggestion = newSuggestion;
        }

        if (changes.Count == 0)
            return CapabilityResult.Success("规则 " + id + " 没有任何字段发生变化");

        if (context.DryRun)
            return CapabilityResult.Planned("将修改 " + id + "：" + string.Join("；", changes));

        if (!RuleLibrary.Save(store, out var saveError))
            return CapabilityResult.Fail("RULE_SAVE_FAILED", "保存规则库失败：" + saveError);

        return CapabilityResult.Success("已修改 " + id + "：" + string.Join("；", changes),
            new[] { store.StorePath });
    }

    /// <summary>演练一条规则在给定文本上的命中情况。</summary>
    private static CapabilityResult DryRun(CapabilityContext context)
    {
        var id = context.Get("id").Trim();
        var text = context.Get("text");

        var scope = context.Get("scope", "global").ToLowerInvariant();
        if (!SettingsGuard.InOptions(scope, RuleLibrary.ScopeValues))
            return SettingsGuard.BadArg("scope", scope, RuleLibrary.ScopeValues);

        if (id.Length == 0 && text.Length == 0)
            return CapabilityResult.Fail("RULE_NO_TARGET", "需要 id（规则）或 text（待测文本）");

        if (text.Length == 0)
        {
            // 没给文本：用实例最新日志做演练样本
            var instanceId = context.Get("instanceId").Trim();
            if (instanceId.Length == 0)
                instanceId = InstanceRegistry.Latest()?.InstanceId ?? "";

            var logPath = instanceId.Length > 0
                ? Path.Combine(InstanceRegistry.InstanceDirOf(instanceId), "logs", "latest.log")
                : "";

            if (logPath.Length > 0 && File.Exists(logPath))
                text = string.Join("\n", LogSupport.ReadTailBounded(logPath, 2000, out _));
            else
                return CapabilityResult.Fail("RULE_NO_TEXT", "没有可演练的文本（既没给 text，也没有实例日志）");
        }

        var store = RuleLibrary.LoadChecked(scope, context.Get("instanceId"), out var failure);
        if (failure is not null)
            return failure;

        var rules = id.Length > 0
            ? RuleLibrary.All(store).Where(rule => rule.Id.Equals(id, StringComparison.OrdinalIgnoreCase)).ToList()
            : RuleLibrary.All(store).Where(rule => rule.Enabled).ToList();

        if (rules.Count == 0)
            return CapabilityResult.Fail("RULE_NOT_FOUND", "没有可演练的规则");

        if (context.DryRun)
            return CapabilityResult.Planned("将在演练模式下跑 " + rules.Count.ToString(CultureInfo.InvariantCulture)
                + " 条规则");

        var rows = new List<IReadOnlyList<string>>();
        foreach (var rule in rules)
        {
            context.Cancellation.ThrowIfCancellationRequested();
            var scan = RuleLibrary.Scan(rule.Pattern, true, text, 3, out var error);
            rows.Add(new[]
            {
                rule.Id,
                rule.Title,
                error.Length == 0 ? scan.Count.ToString(CultureInfo.InvariantCulture) : "正则错误",
                error.Length == 0 && scan.Samples.Count > 0
                    ? LogSupport.Clip(scan.Samples[0], 100)
                    : "—",
            });
        }

        var body = LogTarget.Table("txt", "规则演练（文本 "
            + LogSupport.Clip(text, 20).Replace("\n", " ", StringComparison.Ordinal) + "…）",
            new[] { "规则", "标题", "命中", "样本" }, rows);

        var total = rows.Count(row => row[2] != "0" && row[2] != "正则错误");
        return CapabilityResult.Success("演练 " + rules.Count.ToString(CultureInfo.InvariantCulture)
            + " 条规则，其中 " + total.ToString(CultureInfo.InvariantCulture) + " 条命中"
            + Environment.NewLine + body);
    }

    /// <summary>对给定文本测试单条规则。</summary>
    private static CapabilityResult TestRule(CapabilityContext context)
    {
        var id = context.Get("id").Trim();
        var text = context.Get("text");

        var scope = context.Get("scope", "global").ToLowerInvariant();
        if (!SettingsGuard.InOptions(scope, RuleLibrary.ScopeValues))
            return SettingsGuard.BadArg("scope", scope, RuleLibrary.ScopeValues);

        if (id.Length == 0)
            return CapabilityResult.Fail("RULE_NO_ID", "缺少 id：要测试的规则");
        if (text.Length == 0)
            return CapabilityResult.Fail("RULE_NO_TEXT", "缺少 text：待测文本");

        var store = RuleLibrary.LoadChecked(scope, context.Get("instanceId"), out var failure);
        if (failure is not null)
            return failure;

        var rule = RuleLibrary.All(store).FirstOrDefault(candidate =>
            candidate.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
        if (rule is null)
            return CapabilityResult.Fail("RULE_NOT_FOUND", "找不到规则：" + id);

        if (context.DryRun)
            return CapabilityResult.Planned("将测试规则 " + id + " 在给定文本上的命中");

        var scan = RuleLibrary.Scan(rule.Pattern, true, text, 5, out var error);
        if (error.Length > 0)
            return CapabilityResult.Fail("RULE_BAD_REGEX", "正则无法执行：" + error);

        if (scan.Count == 0)
            return CapabilityResult.Success("规则 " + rule.Id + "（" + rule.Title + "）没有命中");

        var samples = string.Join(Environment.NewLine,
            scan.Samples.Select(sample => "  · " + LogSupport.Clip(sample, 200)));

        return CapabilityResult.Success("规则 " + rule.Id + "（" + rule.Title + "）命中 "
            + scan.Count.ToString(CultureInfo.InvariantCulture) + " 次"
            + (scan.Samples.Count > 0 ? Environment.NewLine + "样本：" + Environment.NewLine + samples : ""));
    }

    /// <summary>在实例日志里跑规则匹配。</summary>
    private static CapabilityResult MatchLog(CapabilityContext context)
    {
        var instanceId = context.Get("instanceId").Trim();
        if (instanceId.Length == 0)
            instanceId = InstanceRegistry.Latest()?.InstanceId ?? "";
        if (instanceId.Length == 0)
            return CapabilityResult.Fail("RULE_NO_INSTANCE", "缺少实例 id");

        var logPath = Path.Combine(InstanceRegistry.InstanceDirOf(instanceId), "logs", "latest.log");
        if (!File.Exists(logPath))
            return CapabilityResult.Fail("RULE_NO_LOG", "实例没有 latest.log");

        var severityFilter = context.Get("severity", "all").ToLowerInvariant();
        if (!SettingsGuard.InOptions(severityFilter, RuleLibrary.SeverityFilterValues))
            return SettingsGuard.BadArg("severity", severityFilter, RuleLibrary.SeverityFilterValues);

        var categoryFilter = context.Get("category", "all").ToLowerInvariant();
        if (!SettingsGuard.InOptions(categoryFilter, RuleLibrary.CategoryFilterValues))
            return SettingsGuard.BadArg("category", categoryFilter, RuleLibrary.CategoryFilterValues);

        if (context.DryRun)
            return CapabilityResult.Planned("将在 " + instanceId + " 的日志上跑规则匹配");

        var store = RuleLibrary.LoadChecked("global", instanceId, out var failure);
        if (failure is not null)
            return failure;

        var rules = RuleLibrary.All(store)
            .Where(rule => rule.Enabled)
            .Where(rule => RuleLibrary.SeverityMatches(severityFilter, rule.Severity))
            .Where(rule => RuleLibrary.CategoryMatches(categoryFilter, rule.Category))
            .ToList();

        if (rules.Count == 0)
            return CapabilityResult.Success("筛选后没有可用规则（severity=" + severityFilter
                + "，category=" + categoryFilter + "）");

        var text = string.Join("\n", LogSupport.ReadTailBounded(logPath, 4000, out _));
        var rows = new List<IReadOnlyList<string>>();

        foreach (var rule in rules)
        {
            context.Cancellation.ThrowIfCancellationRequested();
            var scan = RuleLibrary.Scan(rule.Pattern, true, text, 2, out var error);
            if (scan.Count == 0)
                continue;

            rows.Add(new[]
            {
                rule.Id,
                RuleLibrary.SeverityLabel(rule.Severity),
                scan.Count.ToString(CultureInfo.InvariantCulture),
                scan.Samples.Count > 0 ? LogSupport.Clip(scan.Samples[0], 140) : "—",
                rule.Suggestion.Length == 0 ? "—" : LogSupport.Clip(rule.Suggestion, 80),
            });
        }

        var body = LogTarget.Table("txt", "日志规则匹配 " + instanceId,
            new[] { "规则", "级别", "命中", "样本", "建议" }, rows);

        return rows.Count == 0
            ? CapabilityResult.Success("跑了 " + rules.Count.ToString(CultureInfo.InvariantCulture)
                + " 条规则，日志里没有命中")
            : CapabilityResult.Success("跑了 " + rules.Count.ToString(CultureInfo.InvariantCulture)
                + " 条规则，" + rows.Count.ToString(CultureInfo.InvariantCulture)
                + " 条命中" + Environment.NewLine + body);
    }
}