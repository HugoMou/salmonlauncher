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

namespace SL.Core.Capabilities.Executors;

/// <summary>
/// 规则编辑域执行器：增删规则、启停、导入导出、重置内置表、分类与级别调整、去重。
/// 内置规则只读，任何修改都会退回成「停用内置规则」或直接给出只读提示。
/// </summary>
public sealed partial class RuleEditCapabilities : IExecutor
{
    /// <inheritdoc />
    public string Group => "rules";

    /// <inheritdoc />
    public IEnumerable<CapabilityDescriptor> Describe()
    {
        yield return new CapabilityDescriptor(
            "rule.add",
            Group,
            "新增规则",
            "登记一条用户规则并做正则校验；同 id 时按策略拒绝或覆盖。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("pattern", true, "正则签名，非法正则会返回 RULE_BAD_REGEX"),
                CapabilityParam.Choice("category", RuleLibrary.CategoryEditValues, "other", "规则分类"),
                CapabilityParam.Choice("severity", RuleLibrary.SeverityEditValues, "warn", "规则级别"),
                CapabilityParam.Choice("scope", RuleLibrary.ScopeValues, "global", "写入全局规则库还是实例规则库"),
                CapabilityParam.Bool("enabled", true, "登记后立即参与匹配"),
                CapabilityParam.Choice("onDuplicate", new[] { "reject", "replace" }, "reject", "同 id 已存在时的策略"),
                CapabilityParam.Text("id", false, "规则短码，留空按标题自动生成"),
                CapabilityParam.Text("title", false, "一眼看懂的问题名称"),
                CapabilityParam.Text("suggestion", false, "修复建议"),
                CapabilityParam.Text("instanceId", false, "实例 id，留空使用最近使用的实例"),
            });

        yield return new CapabilityDescriptor(
            "rule.remove",
            Group,
            "删除或停用规则",
            "按 id 与分类批量处理规则：用户规则可删除，内置规则只能停用。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Choice("source", RuleLibrary.SourceFilterValues, "user", "处理内置、用户还是全部"),
                CapabilityParam.Choice("category", RuleLibrary.CategoryFilterValues, "all", "按分类筛选"),
                CapabilityParam.Choice("scope", RuleLibrary.ScopeValues, "global", "处理哪个规则库"),
                CapabilityParam.Choice("action", new[] { "remove", "disable" }, "remove", "删除还是仅停用"),
                CapabilityParam.Bool("keepHits", false, "保留这些规则的命中统计"),
                CapabilityParam.Text("ids", false, "规则 id 列表（逗号分隔），留空表示按筛选条件全选"),
                CapabilityParam.Text("instanceId", false, "实例 id，留空使用最近使用的实例"),
            });

        yield return new CapabilityDescriptor(
            "rule.enable",
            Group,
            "启用规则",
            "把选中的规则重新加入匹配；内置规则会从停用清单里移除。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Choice("source", RuleLibrary.SourceFilterValues, "user", "启用内置、用户还是全部"),
                CapabilityParam.Choice("category", RuleLibrary.CategoryFilterValues, "all", "按分类筛选"),
                CapabilityParam.Choice("scope", RuleLibrary.ScopeValues, "global", "处理哪个规则库"),
                CapabilityParam.Bool("onlyDisabled", false, "只处理当前停用的规则"),
                CapabilityParam.Choice("limit", RuleLibrary.LimitValues, "200", "最多处理多少条"),
                CapabilityParam.Text("ids", false, "规则 id 列表（逗号分隔）"),
                CapabilityParam.Text("instanceId", false, "实例 id，留空使用最近使用的实例"),
            });

        yield return new CapabilityDescriptor(
            "rule.disable",
            Group,
            "停用规则",
            "把选中的规则移出匹配；内置规则用停用清单表达，不丢失本体。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Choice("source", RuleLibrary.SourceFilterValues, "user", "停用内置、用户还是全部"),
                CapabilityParam.Choice("category", RuleLibrary.CategoryFilterValues, "all", "按分类筛选"),
                CapabilityParam.Choice("scope", RuleLibrary.ScopeValues, "global", "处理哪个规则库"),
                CapabilityParam.Bool("onlyEnabled", false, "只处理当前启用的规则"),
                CapabilityParam.Choice("limit", RuleLibrary.LimitValues, "200", "最多处理多少条"),
                CapabilityParam.Text("ids", false, "规则 id 列表（逗号分隔）"),
                CapabilityParam.Text("instanceId", false, "实例 id，留空使用最近使用的实例"),
            });

        yield return new CapabilityDescriptor(
            "rule.import",
            Group,
            "导入规则",
            "从 json / txt / md 导入用户规则，逐条校验正则后按冲突策略合并。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("path", true, "要导入的文件路径（相对路径按数据目录解析）"),
                CapabilityParam.Choice("format", new[] { "json", "txt", "md" }, "json", "文件格式"),
                CapabilityParam.Choice("onConflict", new[] { "replace", "skip", "merge" }, "skip", "同 id 冲突策略"),
                CapabilityParam.Choice("scope", RuleLibrary.ScopeValues, "global", "导入到哪个规则库"),
                CapabilityParam.Bool("strict", false, "遇到非法正则可整批失败"),
                CapabilityParam.Choice("limit", RuleLibrary.LimitValues, "200", "最多导入多少条"),
                CapabilityParam.Text("instanceId", false, "实例 id，留空使用最近使用的实例"),
            });

        yield return new CapabilityDescriptor(
            "rule.export",
            Group,
            "导出规则",
            "把规则导出成 txt / json / md / html，可只导内置或只导用户规则。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Choice("format", RuleLibrary.FormatValues, "json", "导出格式"),
                CapabilityParam.Choice("source", RuleLibrary.SourceFilterValues, "all", "导出内置、用户还是全部"),
                CapabilityParam.Choice("scope", RuleLibrary.ScopeValues, "global", "读取哪个规则库"),
                CapabilityParam.Bool("includeStats", true, "带上累计命中次数"),
                CapabilityParam.Bool("pretty", true, "json 是否缩进美化"),
                CapabilityParam.Text("path", false, "目标文件路径，留空写到 reports 目录"),
                CapabilityParam.Text("instanceId", false, "实例 id，留空使用最近使用的实例"),
            });

        yield return new CapabilityDescriptor(
            "rule.resetBuiltin",
            Group,
            "重置内置规则",
            "把内置规则的启停状态恢复默认，或按分类整批停用内置规则。",
            CapabilityRisk.Destructive,
            new[]
            {
                CapabilityParam.Choice("category", RuleLibrary.CategoryFilterValues, "all", "只处理某个分类"),
                CapabilityParam.Choice("severity", RuleLibrary.SeverityFilterValues, "all", "只处理某个级别"),
                CapabilityParam.Choice("mode", new[] { "restore", "clear" }, "restore", "恢复启用还是整批停用"),
                CapabilityParam.Choice("scope", RuleLibrary.ScopeValues, "global", "处理哪个规则库"),
                CapabilityParam.Bool("keepHits", true, "保留命中统计"),
                CapabilityParam.Bool("writeReport", false, "顺手写一份变更报告到 reports 目录"),
                CapabilityParam.Text("instanceId", false, "实例 id，留空使用最近使用的实例"),
            });

        yield return new CapabilityDescriptor(
            "rule.category",
            Group,
            "规则分类",
            "按分类查看规则，或把某一级别的用户规则整批改到指定分类。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Choice("mode", new[] { "list", "set", "clear" }, "list", "查看、设置还是清空分类"),
                CapabilityParam.Choice("category", RuleLibrary.CategoryEditValues, "other", "目标分类"),
                CapabilityParam.Choice("severity", RuleLibrary.SeverityEditValues, "error", "只处理该级别的规则"),
                CapabilityParam.Choice("scope", RuleLibrary.ScopeValues, "global", "处理哪个规则库"),
                CapabilityParam.Choice("limit", RuleLibrary.SmallLimitValues, "100", "最多处理多少条"),
                CapabilityParam.Text("ids", false, "规则 id 列表（逗号分隔）"),
                CapabilityParam.Text("instanceId", false, "实例 id，留空使用最近使用的实例"),
            });

        yield return new CapabilityDescriptor(
            "rule.severitySet",
            Group,
            "调整规则级别",
            "把用户规则的级别设为指定值，或整体上调、下调一档。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Choice("mode", new[] { "set", "raise", "lower" }, "set", "直接设置、上调还是下调"),
                CapabilityParam.Choice("severity", RuleLibrary.SeverityFilterValues, "error", "目标级别（不能是 all）"),
                CapabilityParam.Choice("category", RuleLibrary.CategoryFilterValues, "all", "按分类筛选"),
                CapabilityParam.Choice("scope", RuleLibrary.ScopeValues, "global", "处理哪个规则库"),
                CapabilityParam.Choice("limit", RuleLibrary.SmallLimitValues, "100", "最多处理多少条"),
                CapabilityParam.Text("ids", false, "规则 id 列表（逗号分隔）"),
                CapabilityParam.Text("instanceId", false, "实例 id，留空使用最近使用的实例"),
            });

        yield return new CapabilityDescriptor(
            "rule.dedupe",
            Group,
            "规则去重",
            "按正则、id 或标题找出重复规则，只报告或直接删除多余的用户规则。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Choice("by", new[] { "pattern", "id", "title" }, "pattern", "去重依据"),
                CapabilityParam.Bool("caseSensitive", false, "比较时区分大小写"),
                CapabilityParam.Choice("strategy", new[] { "keepFirst", "keepNewest" }, "keepFirst", "保留哪一条"),
                CapabilityParam.Choice("source", RuleLibrary.SourceFilterValues, "all", "在哪些来源里查重"),
                CapabilityParam.Choice("action", new[] { "report", "remove" }, "report", "只报告还是直接删除"),
                CapabilityParam.Choice("scope", RuleLibrary.ScopeValues, "global", "处理哪个规则库"),
                CapabilityParam.Text("instanceId", false, "实例 id，留空使用最近使用的实例"),
            });
yield return new CapabilityDescriptor(
            "rule.matchLog",
            Group,
            "日志匹配",
            "把一段日志或实例日志文件传给规则库，输出命中规则列表与建议。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("logPath", false, "日志文件路径，留空用实例 latest.log"),
                CapabilityParam.Text("instanceId", false, "实例 id，留空用最近实例"),
                CapabilityParam.Text("text", false, "直接传一段日志文本（最长 256KB）"),
                CapabilityParam.Choice("severity", RuleLibrary.SeverityFilterValues, "all", "只匹配该级别以上"),
                CapabilityParam.Choice("format", new[] { "txt", "json", "md" }, "txt", "输出格式"),
                CapabilityParam.Integer("limit", "20", "最多返回多少条命中"),
            });

        yield return new CapabilityDescriptor(
            "rule.validate",
            Group,
            "规则库自检",
            "扫描正则可编译性、重复 id、空 pattern、无建议等问题，可自动修正可修问题。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Choice("scope", RuleLibrary.ScopeValues, "global", "检查范围"),
                CapabilityParam.Bool("autoFix", false, "自动修正可修问题（删除空 pattern、去重 id）"),
                CapabilityParam.Text("instanceId", false, "实例 id，留空用全局库"),
            });

        yield return new CapabilityDescriptor(
            "rule.search",
            Group,
            "规则搜索",
            "在 id、标题、正则、建议中模糊搜索。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("keyword", true, "关键字"),
                CapabilityParam.Choice("field", new[] { "id", "title", "pattern", "advice", "any" }, "any", "搜索字段"),
                CapabilityParam.Choice("category", RuleLibrary.CategoryFilterValues, "all", "限定分类"),
                CapabilityParam.Choice("severity", RuleLibrary.SeverityFilterValues, "all", "限定级别"),
                CapabilityParam.Choice("scope", RuleLibrary.ScopeValues, "global", "搜哪个库"),
                CapabilityParam.Bool("caseSensitive", false, "区分大小写"),
                CapabilityParam.Integer("limit", "50", "最多返回条数"),
            });

        yield return new CapabilityDescriptor(
            "rule.sort",
            Group,
            "规则排序",
            "按级别、分类、时间、来源或命中次数排序。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Choice("by", RuleLibrary.SortValues, "severity", "排序依据"),
                CapabilityParam.Choice("direction", new[] { "asc", "desc" }, "asc", "升序/降序"),
                CapabilityParam.Choice("category", RuleLibrary.CategoryFilterValues, "all", "限定分类"),
                CapabilityParam.Choice("severity", RuleLibrary.SeverityFilterValues, "all", "限定级别"),
                CapabilityParam.Choice("scope", RuleLibrary.ScopeValues, "global", "搜哪个库"),
                CapabilityParam.Integer("limit", "50", "最多返回条数"),
            });

        yield return new CapabilityDescriptor(
            "rule.stats",
            Group,
            "规则统计",
            "按分类、级别、来源、启用状态或单条规则汇总数量与命中次数。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Choice("groupBy", new[] { "category", "severity", "source", "enabled", "rule" }, "category", "汇总维度"),
                CapabilityParam.Choice("severity", RuleLibrary.SeverityFilterValues, "all", "统计前按级别筛选"),
                CapabilityParam.Choice("format", RuleLibrary.FormatValues, "txt", "输出格式"),
                CapabilityParam.Choice("scope", RuleLibrary.ScopeValues, "global", "统计范围"),
                CapabilityParam.Text("instanceId", false, "实例 id"),
            });
yield return new CapabilityDescriptor(
            "rule.create",
            Group,
            "创建规则",
            "创建新的自定义规则（条件+动作）。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("name", true, "规则名称"),
                CapabilityParam.Text("description", true, "规则描述"),
                CapabilityParam.Text("tags", false, "标签（逗号分隔）"),
                CapabilityParam.Choice("category", new[] { "mod", "resourcepack", "shader", "java", "launch", "instance", "world", "backup", "network", "file" }, "mod", "分类"),
                CapabilityParam.Text("condition", true, "条件表达式"),
                CapabilityParam.Text("action", true, "动作表达式"),
            });

        yield return new CapabilityDescriptor(
            "rule.clone",
            Group,
            "克隆规则",
            "复制现有规则并可修改。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("sourceId", true, "源规则 ID"),
                CapabilityParam.Text("newId", true, "新规则 ID"),
                CapabilityParam.Text("newName", false, "新名称，留空自动生成"),
            });

        yield return new CapabilityDescriptor(
            "rule.delete",
            Group,
            "删除规则",
            "删除自定义规则（内置规则不可删）。",
            CapabilityRisk.Destructive,
            new[]
            {
                CapabilityParam.Text("ruleId", true, "规则 ID"),
                CapabilityParam.Bool("force", false, "不再二次确认"),
            });

        yield return new CapabilityDescriptor(
            "rule.rename",
            Group,
            "重命名规则",
            "修改规则的名称/描述/标签/分类。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("ruleId", true, "规则 ID"),
                CapabilityParam.Text("newName", false, "新名称"),
                CapabilityParam.Text("newDescription", false, "新描述"),
                CapabilityParam.Text("newTags", false, "新标签"),
                CapabilityParam.Choice("newCategory", new[] { "mod", "resourcepack", "shader", "java", "launch", "instance", "world", "backup", "network", "file" }, "mod", "新分类"),
            });

        yield return new CapabilityDescriptor(
            "rule.enable",
            Group,
            "启用规则",
            "启用指定规则。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("ruleId", true, "规则 ID"),
            });

        yield return new CapabilityDescriptor(
            "rule.disable",
            Group,
            "禁用规则",
            "禁用指定规则。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("ruleId", true, "规则 ID"),
            });

        yield return new CapabilityDescriptor(
            "rule.test",
            Group,
            "测试规则",
            "对给定上下文测试规则的条件/动作执行结果。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("ruleId", true, "规则 ID"),
                CapabilityParam.Text("context", true, "测试上下文 JSON"),
            });

        yield return new CapabilityDescriptor(
            "rule.dryRun",
            Group,
            "演练规则",
            "在实例上下文中演练规则但不执行动作。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("ruleId", true, "规则 ID"),
                CapabilityParam.Text("instanceId", false, "实例 id"),
            });
    }

    /// <inheritdoc />
    public Task<CapabilityResult> ExecuteAsync(CapabilityContext context)
    {
        try
        {
            return context.CapabilityId.ToLowerInvariant() switch
            {
                "rule.add" => Task.FromResult(Add(context)),
                "rule.remove" => Task.FromResult(Remove(context)),
                "rule.enable" => Task.FromResult(Enable(context)),
                "rule.disable" => Task.FromResult(Disable(context)),
                "rule.import" => Task.FromResult(Import(context)),
                "rule.export" => Task.FromResult(Export(context)),
                "rule.resetbuiltin" => Task.FromResult(ResetBuiltin(context)),
                "rule.category" => Task.FromResult(Category(context)),
                "rule.severityset" => Task.FromResult(SeveritySet(context)),
                "rule.dedupe" => Task.FromResult(Dedupe(context)),
            "rule.create" => Task.FromResult(Create(context)),
            "rule.clone" => Task.FromResult(CloneRule(context)),
            "rule.delete" => Task.FromResult(DeleteRule(context)),
            "rule.rename" => Task.FromResult(RenameRule(context)),
            "rule.dryrun" => Task.FromResult(DryRun(context)),
            "rule.test" => Task.FromResult(TestRule(context)),
            "rule.matchlog" => Task.FromResult(MatchLog(context)),
                _ => Task.FromResult(CapabilityResult.Fail("CAP_UNSUPPORTED", "未实现：" + context.CapabilityId)),
            };
        }
        catch (Exception ex)
        {
            return Task.FromResult(CapabilityResult.Fail("RULE_EDIT_FAILED", "处理规则失败：" + ex.Message));
        }
    }

    // ------------------------------------------------------------ 新增

    private static CapabilityResult Add(CapabilityContext context)
    {
        var store = RuleLibrary.LoadChecked(context.Get("scope", "global"), context.Get("instanceId"), out var failure);
        if (failure is not null)
            return failure;

        var pattern = context.Get("pattern");
        if (pattern.Trim().Length == 0)
            return CapabilityResult.Fail("RULE_NO_PATTERN", "请提供正则签名 pattern");

        if (RuleLibrary.TryBuild(pattern, true, out var regexError) is null)
            return CapabilityResult.Fail("RULE_BAD_REGEX", "正则非法，未写入规则库：" + regexError + "；请检查括号与转义");

        var category = context.Get("category", "other").ToLowerInvariant();
        if (!RuleLibrary.CategoryEditValues.Contains(category))
            return CapabilityResult.Fail("RULE_BAD_CATEGORY", "category 只能是 oom / mod / java / gpu / network / other");

        var severity = context.Get("severity", "warn").ToLowerInvariant();
        if (!RuleLibrary.SeverityEditValues.Contains(severity))
            return CapabilityResult.Fail("RULE_BAD_SEVERITY", "severity 只能是 error / warn / info");

        var title = context.Get("title").Trim();
        var id = context.Get("id").Trim();
        if (id.Length == 0)
            id = RuleLibrary.NextRuleId(store, title.Length > 0 ? title : pattern);

        if (RuleLibrary.IsBuiltinId(id))
            return CapabilityResult.Fail("RULE_BUILTIN_READONLY", "id 与内置规则冲突：" + id + "；内置规则只读，请换一个 id");

        var existing = RuleLibrary.FindUser(store, id);
        var onDuplicate = context.Get("onDuplicate", "reject").ToLowerInvariant();
        if (existing is not null && onDuplicate != "replace")
            return CapabilityResult.Fail("RULE_DUPLICATE", "规则 id 已存在：" + id + "；可把 onDuplicate 改成 replace 覆盖");

        var entry = existing ?? new RuleEntry { Id = id, CreatedAt = DateTimeOffset.Now };
        entry.Pattern = pattern;
        entry.Title = title.Length > 0 ? title : entry.Title.Length > 0 ? entry.Title : id;
        entry.Category = category;
        entry.Severity = severity;
        entry.Suggestion = context.Get("suggestion").Length > 0 ? context.Get("suggestion") : entry.Suggestion;
        entry.Enabled = context.GetBool("enabled", true);
        entry.Builtin = false;

        if (existing is null)
            store.UserRules.Add(entry);

        var verb = existing is null ? "新增" : "覆盖";
        if (context.DryRun)
            return CapabilityResult.Planned("将" + verb + "规则 " + id + "（" + RuleLibrary.CategoryLabel(category)
                                            + " / " + RuleLibrary.SeverityLabel(severity) + "）到 " + store.StorePath);

        var save = TrySave(store);
        if (save is not null)
            return save;

        return CapabilityResult.Success(
            verb + "规则 " + id + " 成功（" + RuleLibrary.CategoryLabel(category) + " / "
            + RuleLibrary.SeverityLabel(severity) + " / " + (entry.Enabled ? "启用" : "停用") + "）",
            new[] { store.StorePath });
    }

    // ------------------------------------------------------------ 删除 / 停用

    private static CapabilityResult Remove(CapabilityContext context)
    {
        var store = RuleLibrary.LoadChecked(context.Get("scope", "global"), context.Get("instanceId"), out var failure);
        if (failure is not null)
            return failure;

        var source = context.Get("source", "user").ToLowerInvariant();
        var category = context.Get("category", "all").ToLowerInvariant();
        var action = context.Get("action", "remove").ToLowerInvariant();
        var keepHits = context.GetBool("keepHits", false);
        var ids = RuleLibrary.SplitIds(context.Get("ids"));

        var targets = RuleLibrary.All(store)
            .Where(r => RuleLibrary.SourceMatches(source, r.Builtin))
            .Where(r => RuleLibrary.CategoryMatches(category, r.Category))
            .Where(r => ids.Count == 0 || ids.Any(id => id.Equals(r.Id, StringComparison.OrdinalIgnoreCase)))
            .ToList();

        if (targets.Count == 0)
            return CapabilityResult.Fail("RULE_NOT_FOUND", "没有匹配的规则；请检查 ids 与筛选条件");

        if (context.DryRun)
            return CapabilityResult.Planned("将处理 " + targets.Count.ToString(CultureInfo.InvariantCulture)
                                            + " 条规则（" + (action == "disable" ? "停用" : "删除/停用") + "）");

        var removed = 0;
        var disabled = 0;
        foreach (var rule in targets)
        {
            var user = RuleLibrary.FindUser(store, rule.Id);
            if (user is not null && action == "remove")
            {
                store.UserRules.Remove(user);
                removed++;
            }
            else if (user is not null)
            {
                user.Enabled = false;
                disabled++;
            }
            else
            {
                store.DisabledBuiltin.Add(rule.Id);
                disabled++;
            }

            if (!keepHits)
                store.Hits.Remove(rule.Id);
        }

        var save = TrySave(store);
        if (save is not null)
            return save;

        return CapabilityResult.Success(
            "规则处理完成：删除 " + removed.ToString(CultureInfo.InvariantCulture)
            + " 条，停用 " + disabled.ToString(CultureInfo.InvariantCulture)
            + " 条（内置规则不能删除，只能停用）",
            new[] { store.StorePath });
    }

    // ------------------------------------------------------------ 启用

    private static CapabilityResult Enable(CapabilityContext context) => Toggle(context, enable: true);

    // ------------------------------------------------------------ 停用

    private static CapabilityResult Disable(CapabilityContext context) => Toggle(context, enable: false);

    private static CapabilityResult Toggle(CapabilityContext context, bool enable)
    {
        var store = RuleLibrary.LoadChecked(context.Get("scope", "global"), context.Get("instanceId"), out var failure);
        if (failure is not null)
            return failure;

        var source = context.Get("source", "user").ToLowerInvariant();
        var category = context.Get("category", "all").ToLowerInvariant();
        var onlyState = enable ? context.GetBool("onlyDisabled", false) : context.GetBool("onlyEnabled", false);
        var limit = Clamp(ParseInt(context.Get("limit", "200"), 200), 1, 500);
        var ids = RuleLibrary.SplitIds(context.Get("ids"));

        var targets = RuleLibrary.All(store)
            .Where(r => RuleLibrary.SourceMatches(source, r.Builtin))
            .Where(r => RuleLibrary.CategoryMatches(category, r.Category))
            .Where(r => !onlyState || r.Enabled != enable)
            .Where(r => ids.Count == 0 || ids.Any(id => id.Equals(r.Id, StringComparison.OrdinalIgnoreCase)))
            .Take(limit)
            .ToList();

        if (targets.Count == 0)
            return CapabilityResult.Fail("RULE_NOT_FOUND", "没有匹配的规则；请检查 ids 与筛选条件");

        if (context.DryRun)
            return CapabilityResult.Planned((enable ? "将启用 " : "将停用 ")
                                            + targets.Count.ToString(CultureInfo.InvariantCulture) + " 条规则");

        var changed = 0;
        foreach (var rule in targets)
        {
            if (rule.Enabled == enable)
                continue;

            var user = RuleLibrary.FindUser(store, rule.Id);
            if (user is not null)
                user.Enabled = enable;
            else if (enable)
                store.DisabledBuiltin.Remove(rule.Id);
            else
                store.DisabledBuiltin.Add(rule.Id);

            changed++;
        }

        var save = TrySave(store);
        if (save is not null)
            return save;

        return CapabilityResult.Success(
            (enable ? "已启用 " : "已停用 ") + changed.ToString(CultureInfo.InvariantCulture) + " 条规则",
            new[] { store.StorePath });
    }

    // ------------------------------------------------------------ 导入

    private static CapabilityResult Import(CapabilityContext context)
    {
        var store = RuleLibrary.LoadChecked(context.Get("scope", "global"), context.Get("instanceId"), out var failure);
        if (failure is not null)
            return failure;

        var raw = context.Get("path").Trim();
        if (raw.Length == 0)
            return CapabilityResult.Fail("RULE_IMPORT_NO_FILE", "请提供要导入的文件路径 path");

        var path = ResolveInputPath(raw);
        if (path is null)
            return CapabilityResult.Fail("RULE_IMPORT_NO_FILE", "找不到导入文件：" + raw + "（相对路径按数据目录 " + Boot.Runtime.Root + " 解析）");

        var format = context.Get("format", "json").ToLowerInvariant();
        var onConflict = context.Get("onConflict", "skip").ToLowerInvariant();
        var strict = context.GetBool("strict", false);
        var limit = Clamp(ParseInt(context.Get("limit", "200"), 200), 1, 500);

        string text;
        try
        {
            text = File.ReadAllText(path, Encoding.UTF8);
        }
        catch (Exception ex)
        {
            return CapabilityResult.Fail("RULE_IMPORT_FAILED", "读取导入文件失败：" + ex.Message);
        }

        var parsed = format switch
        {
            "txt" => ParseDelimited(text),
            "md" => ParseDelimited(text),
            _ => ParseJson(text),
        };

        if (parsed.Rules.Count == 0)
            return CapabilityResult.Fail("RULE_IMPORT_EMPTY",
                "没有解析出任何规则（" + parsed.Note + "）；txt/md 每行用制表符分隔：id、正则、标题、分类、级别、建议");

        if (strict && parsed.Invalid.Count > 0)
            return CapabilityResult.Fail("RULE_IMPORT_INVALID",
                "严格模式下发现 " + parsed.Invalid.Count.ToString(CultureInfo.InvariantCulture)
                + " 条问题，整批未写入：" + string.Join("；", parsed.Invalid.Take(5)));

        var added = 0;
        var replaced = 0;
        var skipped = 0;
        var rejected = 0;

        foreach (var candidate in parsed.Rules.Take(limit))
        {
            if (RuleLibrary.TryBuild(candidate.Pattern, true, out var regexError) is null)
            {
                rejected++;
                if (strict)
                    return CapabilityResult.Fail("RULE_BAD_REGEX", "正则非法：" + candidate.Id + "：" + regexError);
                continue;
            }

            if (RuleLibrary.IsBuiltinId(candidate.Id))
            {
                skipped++;
                continue;
            }

            var existing = RuleLibrary.FindUser(store, candidate.Id);
            if (existing is not null)
            {
                if (onConflict == "skip")
                {
                    skipped++;
                    continue;
                }

                if (onConflict == "merge")
                {
                    if (candidate.Pattern.Length > 0)
                        existing.Pattern = candidate.Pattern;
                    if (candidate.Title.Length > 0)
                        existing.Title = candidate.Title;
                    if (candidate.Suggestion.Length > 0)
                        existing.Suggestion = candidate.Suggestion;
                    existing.Category = candidate.Category;
                    existing.Severity = candidate.Severity;
                    replaced++;
                    continue;
                }

                existing.Pattern = candidate.Pattern;
                existing.Title = candidate.Title;
                existing.Category = candidate.Category;
                existing.Severity = candidate.Severity;
                existing.Suggestion = candidate.Suggestion;
                replaced++;
                continue;
            }

            store.UserRules.Add(candidate);
            added++;
        }

        if (context.DryRun)
            return CapabilityResult.Planned("将导入 " + (added + replaced).ToString(CultureInfo.InvariantCulture)
                                            + " 条规则（来自 " + Path.GetFileName(path) + "）");

        var save = TrySave(store);
        if (save is not null)
            return save;

        return CapabilityResult.Success(
            "导入完成：新增 " + added.ToString(CultureInfo.InvariantCulture)
            + " 条，更新 " + replaced.ToString(CultureInfo.InvariantCulture)
            + " 条，跳过 " + skipped.ToString(CultureInfo.InvariantCulture)
            + " 条，正则非法 " + rejected.ToString(CultureInfo.InvariantCulture)
            + " 条（来源 " + Path.GetFileName(path) + "）",
            new[] { store.StorePath });
    }

    // ------------------------------------------------------------ 导出

    private static CapabilityResult Export(CapabilityContext context)
    {
        var store = RuleLibrary.LoadChecked(context.Get("scope", "global"), context.Get("instanceId"), out var failure);
        if (failure is not null)
            return failure;

        var format = ReportArchive.NormalizeFormat(context.Get("format", "json"));
        var source = context.Get("source", "all").ToLowerInvariant();
        var includeStats = context.GetBool("includeStats", true);
        var pretty = context.GetBool("pretty", true);

        var rules = RuleLibrary.All(store)
            .Where(r => RuleLibrary.SourceMatches(source, r.Builtin))
            .OrderBy(r => RuleLibrary.SeverityRank(r.Severity))
            .ThenBy(r => r.Id, StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (rules.Count == 0)
            return CapabilityResult.Fail("RULE_NOT_FOUND", "没有匹配的规则可导出");

        var body = RenderExport(format, rules, includeStats, pretty);

        var requested = context.Get("path").Trim();
        string target;
        if (requested.Length > 0)
        {
            target = Path.IsPathRooted(requested) ? requested : Path.Combine(Boot.Runtime.Root, requested);
            if (Path.GetExtension(target).Length == 0)
                target += "." + format;
        }
        else
        {
            target = ReportArchive.NewPath("rules-export", format);
        }

        if (context.DryRun)
            return CapabilityResult.Planned("将导出 " + rules.Count.ToString(CultureInfo.InvariantCulture)
                                            + " 条规则到 " + target);

        try
        {
            ReportArchive.WriteText(target, body);
        }
        catch (Exception ex)
        {
            return CapabilityResult.Fail("RULE_EXPORT_FAILED", "写导出文件失败：" + ex.Message);
        }

        return CapabilityResult.Success(
            "已导出 " + rules.Count.ToString(CultureInfo.InvariantCulture) + " 条规则到 "
            + Path.GetFileName(target) + "（" + ReportArchive.SizeText(body.Length) + "）",
            new[] { target });
    }

    private static string RenderExport(string format, IReadOnlyList<RuleEntry> rules, bool includeStats, bool pretty)
    {
        switch (format)
        {
            case "json":
            {
                var payload = rules.Select(r => new
                {
                    id = r.Id,
                    pattern = r.Pattern,
                    title = r.Title,
                    category = r.Category,
                    severity = r.Severity,
                    suggestion = r.Suggestion,
                    builtin = r.Builtin,
                    enabled = r.Enabled,
                    hits = includeStats ? r.Hits : 0,
                    lastHit = includeStats ? r.LastHit?.ToString("O", CultureInfo.InvariantCulture) ?? "" : "",
                }).ToArray();

                return JsonSerializer.Serialize(payload, new JsonSerializerOptions { WriteIndented = pretty });
            }

            case "md":
            {
                var builder = new StringBuilder();
                builder.Append("# 规则导出").Append(Environment.NewLine).Append(Environment.NewLine);
                builder.Append("共 ").Append(rules.Count.ToString(CultureInfo.InvariantCulture)).Append(" 条。")
                    .Append(Environment.NewLine).Append(Environment.NewLine);
                builder.Append("| id | 分类 | 级别 | 启用 | 标题 |").Append(Environment.NewLine);
                builder.Append("| --- | --- | --- | --- | --- |").Append(Environment.NewLine);
                foreach (var rule in rules)
                {
                    builder.Append("| ").Append(EscapeCell(rule.Id))
                        .Append(" | ").Append(RuleLibrary.CategoryLabel(rule.Category))
                        .Append(" | ").Append(RuleLibrary.SeverityLabel(rule.Severity))
                        .Append(" | ").Append(rule.Enabled ? "是" : "否")
                        .Append(" | ").Append(EscapeCell(rule.Title)).Append(" |").Append(Environment.NewLine);
                }

                builder.Append(Environment.NewLine).Append("## 可导入清单（制表符分隔，rule.import --format md 可直接读取）")
                    .Append(Environment.NewLine).Append(Environment.NewLine);
                builder.Append("```").Append(Environment.NewLine);
                foreach (var rule in rules)
                    builder.Append(Delimited(rule, includeStats)).Append(Environment.NewLine);
                builder.Append("```").Append(Environment.NewLine);
                return builder.ToString();
            }

            case "html":
            {
                var builder = new StringBuilder();
                builder.Append("<!DOCTYPE html><html lang=\"zh-CN\"><head><meta charset=\"utf-8\">")
                    .Append("<title>规则导出</title></head><body><h1>规则导出</h1><table>")
                    .Append("<tr><th>id</th><th>分类</th><th>级别</th><th>启用</th><th>标题</th><th>正则</th></tr>");
                foreach (var rule in rules)
                {
                    builder.Append("<tr><td>").Append(ReportArchive.HtmlEscape(rule.Id))
                        .Append("</td><td>").Append(ReportArchive.HtmlEscape(RuleLibrary.CategoryLabel(rule.Category)))
                        .Append("</td><td>").Append(ReportArchive.HtmlEscape(RuleLibrary.SeverityLabel(rule.Severity)))
                        .Append("</td><td>").Append(rule.Enabled ? "是" : "否")
                        .Append("</td><td>").Append(ReportArchive.HtmlEscape(rule.Title))
                        .Append("</td><td>").Append(ReportArchive.HtmlEscape(rule.Pattern))
                        .Append("</td></tr>");
                }

                return builder.Append("</table></body></html>").ToString();
            }

            default:
            {
                var builder = new StringBuilder();
                builder.Append("# id\t正则\t标题\t分类\t级别\t建议")
                    .Append(includeStats ? "\t命中" : "")
                    .Append(Environment.NewLine);
                foreach (var rule in rules)
                    builder.Append(Delimited(rule, includeStats)).Append(Environment.NewLine);
                return builder.ToString();
            }
        }
    }

    private static string Delimited(RuleEntry rule, bool includeStats)
    {
        var fields = new List<string>
        {
            rule.Id,
            rule.Pattern,
            rule.Title,
            rule.Category,
            rule.Severity,
            rule.Suggestion,
        };

        if (includeStats)
            fields.Add(rule.Hits.ToString(CultureInfo.InvariantCulture));

        return string.Join("\t", fields.Select(Flatten));
    }

    private static string EscapeCell(string text)
        => Flatten(text).Replace("|", "\\|", StringComparison.Ordinal);

    private static string Flatten(string text)
        => (text ?? "").Replace("\r", " ").Replace("\n", " ").Replace("\t", " ");

    // ------------------------------------------------------------ 重置内置

    private static CapabilityResult ResetBuiltin(CapabilityContext context)
    {
        var store = RuleLibrary.LoadChecked(context.Get("scope", "global"), context.Get("instanceId"), out var failure);
        if (failure is not null)
            return failure;

        var category = context.Get("category", "all").ToLowerInvariant();
        var severity = context.Get("severity", "all").ToLowerInvariant();
        var mode = context.Get("mode", "restore").ToLowerInvariant();
        var keepHits = context.GetBool("keepHits", true);
        var writeReport = context.GetBool("writeReport", false);

        var targets = RuleLibrary.Builtins
            .Where(r => RuleLibrary.CategoryMatches(category, r.Category))
            .Where(r => RuleLibrary.SeverityMatches(severity, r.Severity))
            .ToList();

        if (targets.Count == 0)
            return CapabilityResult.Fail("RULE_NOT_FOUND", "没有匹配的内置规则；请检查 category 与 severity");

        if (context.DryRun)
            return CapabilityResult.Planned((mode == "clear" ? "将停用 " : "将恢复启用 ")
                                            + targets.Count.ToString(CultureInfo.InvariantCulture)
                                            + " 条内置规则（" + store.StorePath + "）");

        foreach (var rule in targets)
        {
            if (mode == "clear")
                store.DisabledBuiltin.Add(rule.Id);
            else
                store.DisabledBuiltin.Remove(rule.Id);

            if (!keepHits)
                store.Hits.Remove(rule.Id);
        }

        var save = TrySave(store);
        if (save is not null)
            return save;

        var changed = new List<string> { store.StorePath };

        if (writeReport)
        {
            var sections = new List<ReportSection>
            {
                new("overview",
                    "内置规则重置\n模式：" + (mode == "clear" ? "整批停用" : "恢复启用")
                    + "\n分类：" + RuleLibrary.CategoryLabel(category)
                    + "\n级别：" + RuleLibrary.SeverityLabel(severity)
                    + "\n条数：" + targets.Count.ToString(CultureInfo.InvariantCulture)),
                new("rules", string.Join(Environment.NewLine,
                    targets.Select(r => "  " + RuleLibrary.Describe(r, false)))),
            };

            try
            {
                var path = ReportArchive.NewPath("rules-reset", "txt");
                ReportArchive.WriteText(path,
                    ReportArchive.Render("txt", "内置规则重置报告",
                        sections.Select(s => new ReportSection(ReportArchive.SectionLabel(s.Name), s.Body)).ToList()));
                changed.Add(path);
            }
            catch (Exception ex)
            {
                return CapabilityResult.Fail("RULE_REPORT_FAILED",
                    "规则已更新，但写重置报告失败：" + ex.Message + "；规则库 " + store.StorePath);
            }
        }

        return CapabilityResult.Success(
            "内置规则已" + (mode == "clear" ? "整批停用 " : "恢复启用 ")
            + targets.Count.ToString(CultureInfo.InvariantCulture) + " 条", changed);
    }

    // ------------------------------------------------------------ 分类

    private static CapabilityResult Category(CapabilityContext context)
    {
        var store = RuleLibrary.LoadChecked(context.Get("scope", "global"), context.Get("instanceId"), out var failure);
        if (failure is not null)
            return failure;

        var mode = context.Get("mode", "list").ToLowerInvariant();
        var category = context.Get("category", "other").ToLowerInvariant();
        var severity = context.Get("severity", "error").ToLowerInvariant();
        var limit = Clamp(ParseInt(context.Get("limit", "100"), 100), 1, 500);
        var ids = RuleLibrary.SplitIds(context.Get("ids"));

        if (mode == "list")
        {
            var rules = RuleLibrary.All(store)
                .Where(r => RuleLibrary.SeverityMatches(severity, r.Severity))
                .Where(r => RuleLibrary.CategoryMatches(category, r.Category))
                .Take(limit)
                .ToList();

            var lines = new List<string>
            {
                "按分类查看 " + rules.Count.ToString(CultureInfo.InvariantCulture) + " 条规则：",
            };
            foreach (var group in rules.GroupBy(r => r.Category))
                lines.Add("  " + RuleLibrary.CategoryLabel(group.Key) + "（"
                          + group.Count().ToString(CultureInfo.InvariantCulture) + " 条）");

            return CapabilityResult.Success(string.Join(Environment.NewLine, lines));
        }

        if (mode == "set" && !RuleLibrary.CategoryEditValues.Contains(category))
            return CapabilityResult.Fail("RULE_BAD_CATEGORY", "category 只能是 oom / mod / java / gpu / network / other");

        var targets = RuleLibrary.All(store)
            .Where(r => RuleLibrary.SeverityMatches(severity, r.Severity))
            .Where(r => ids.Count == 0 || ids.Any(id => id.Equals(r.Id, StringComparison.OrdinalIgnoreCase)))
            .Take(limit)
            .ToList();

        var affected = 0;
        var skippedBuiltin = 0;
        foreach (var rule in targets)
        {
            var user = RuleLibrary.FindUser(store, rule.Id);
            if (user is null)
            {
                skippedBuiltin++;
                continue;
            }

            user.Category = mode == "clear" ? "other" : category;
            affected++;
        }

        if (affected == 0 && skippedBuiltin == 0)
            return CapabilityResult.Fail("RULE_NOT_FOUND", "没有匹配的规则；请检查 ids / severity");

        if (affected == 0)
            return CapabilityResult.Fail("RULE_BUILTIN_READONLY",
                "匹配到的 " + skippedBuiltin.ToString(CultureInfo.InvariantCulture)
                + " 条都是内置规则，内置规则的分类只读；请改用 rule.add 建自己的规则");

        if (context.DryRun)
            return CapabilityResult.Planned("将修改 " + affected.ToString(CultureInfo.InvariantCulture)
                                            + " 条用户规则的分类为 "
                                            + RuleLibrary.CategoryLabel(mode == "clear" ? "other" : category));

        var save = TrySave(store);
        if (save is not null)
            return save;

        return CapabilityResult.Success(
            (mode == "clear" ? "已清空 " : "已设置 ") + affected.ToString(CultureInfo.InvariantCulture)
            + " 条规则分类为 " + RuleLibrary.CategoryLabel(mode == "clear" ? "other" : category)
            + (skippedBuiltin > 0 ? "；跳过内置规则 " + skippedBuiltin.ToString(CultureInfo.InvariantCulture) + " 条" : ""),
            new[] { store.StorePath });
    }

    // ------------------------------------------------------------ 级别

    private static CapabilityResult SeveritySet(CapabilityContext context)
    {
        var store = RuleLibrary.LoadChecked(context.Get("scope", "global"), context.Get("instanceId"), out var failure);
        if (failure is not null)
            return failure;

        var mode = context.Get("mode", "set").ToLowerInvariant();
        var severity = context.Get("severity", "error").ToLowerInvariant();
        var category = context.Get("category", "all").ToLowerInvariant();
        var limit = Clamp(ParseInt(context.Get("limit", "100"), 100), 1, 500);
        var ids = RuleLibrary.SplitIds(context.Get("ids"));

        if (severity == "all")
            return CapabilityResult.Fail("RULE_BAD_SEVERITY", "severity 不能是 all；请给出 error / warn / info 之一");

        if (!RuleLibrary.SeverityEditValues.Contains(severity))
            return CapabilityResult.Fail("RULE_BAD_SEVERITY", "severity 只能是 error / warn / info");

        var targets = RuleLibrary.All(store)
            .Where(r => RuleLibrary.CategoryMatches(category, r.Category))
            .Where(r => ids.Count == 0 || ids.Any(id => id.Equals(r.Id, StringComparison.OrdinalIgnoreCase)))
            .Take(limit)
            .ToList();

        var affected = 0;
        var skippedBuiltin = 0;
        foreach (var rule in targets)
        {
            var user = RuleLibrary.FindUser(store, rule.Id);
            if (user is null)
            {
                skippedBuiltin++;
                continue;
            }

            var current = RuleLibrary.SeverityRank(user.Severity);
            var wanted = RuleLibrary.SeverityRank(severity);
            var next = mode switch
            {
                "raise" => Math.Min(current, wanted),
                "lower" => Math.Max(current, wanted),
                _ => wanted,
            };

            if (next == current)
                continue;

            user.Severity = next switch { 0 => "error", 1 => "warn", _ => "info" };
            affected++;
        }

        if (targets.Count == 0)
            return CapabilityResult.Fail("RULE_NOT_FOUND", "没有匹配的规则；请检查 ids / category");

        if (affected == 0)
            return CapabilityResult.Success(
                "规则级别无需调整（匹配 " + targets.Count.ToString(CultureInfo.InvariantCulture)
                + " 条，内置 " + skippedBuiltin.ToString(CultureInfo.InvariantCulture) + " 条只读）");

        if (context.DryRun)
            return CapabilityResult.Planned("将把 " + affected.ToString(CultureInfo.InvariantCulture)
                                            + " 条用户规则级别调整为 " + RuleLibrary.SeverityLabel(severity));

        var save = TrySave(store);
        if (save is not null)
            return save;

        return CapabilityResult.Success(
            "已调整 " + affected.ToString(CultureInfo.InvariantCulture) + " 条规则级别（模式 " + mode
            + "，目标 " + RuleLibrary.SeverityLabel(severity) + "）"
            + (skippedBuiltin > 0 ? "；跳过内置规则 " + skippedBuiltin.ToString(CultureInfo.InvariantCulture) + " 条" : ""),
            new[] { store.StorePath });
    }

    // ------------------------------------------------------------ 去重

    private static CapabilityResult Dedupe(CapabilityContext context)
    {
        var store = RuleLibrary.LoadChecked(context.Get("scope", "global"), context.Get("instanceId"), out var failure);
        if (failure is not null)
            return failure;

        var by = context.Get("by", "pattern").ToLowerInvariant();
        var caseSensitive = context.GetBool("caseSensitive", false);
        var strategy = context.Get("strategy", "keepFirst").ToLowerInvariant();
        var source = context.Get("source", "all").ToLowerInvariant();
        var action = context.Get("action", "report").ToLowerInvariant();
        var comparer = caseSensitive ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase;

        var rules = RuleLibrary.All(store)
            .Where(r => RuleLibrary.SourceMatches(source, r.Builtin))
            .ToList();

        string KeyOf(RuleEntry rule) => by switch
        {
            "id" => rule.Id,
            "title" => rule.Title,
            _ => rule.Pattern,
        };

        var duplicates = new List<(string Key, IReadOnlyList<RuleEntry> Items)>();
        foreach (var group in rules.GroupBy(KeyOf, comparer))
        {
            var items = group.ToList();
            if (items.Count > 1)
                duplicates.Add((group.Key, items));
        }

        if (duplicates.Count == 0)
            return CapabilityResult.Success("没有发现重复规则（依据 " + by + "）");

        var lines = new List<string>
        {
            "发现 " + duplicates.Count.ToString(CultureInfo.InvariantCulture) + " 组重复规则（依据 " + by + "）：",
        };

        var removable = 0;
        foreach (var group in duplicates)
        {
            var ordered = strategy == "keepNewest"
                ? group.Items.OrderByDescending(r => r.CreatedAt).ToList()
                : group.Items.OrderBy(r => r.CreatedAt).ToList();
            var keep = ordered[0];
            removable += ordered.Skip(1).Count(r => !r.Builtin);
            lines.Add("  保留 " + keep.Id + "，重复 " + ordered.Skip(1).Count().ToString(CultureInfo.InvariantCulture)
                      + " 条（键 " + RuleLibrary.Clip(group.Key, 60) + "）");
        }

        if (action != "remove")
            return CapabilityResult.Success(string.Join(Environment.NewLine, lines)
                                            + Environment.NewLine + "如需删除，请把 action 改成 remove");

        if (context.DryRun)
            return CapabilityResult.Planned("将删除 " + removable.ToString(CultureInfo.InvariantCulture) + " 条重复的用户规则");

        var deleted = 0;
        foreach (var group in duplicates)
        {
            var ordered = strategy == "keepNewest"
                ? group.Items.OrderByDescending(r => r.CreatedAt).ToList()
                : group.Items.OrderBy(r => r.CreatedAt).ToList();

            foreach (var rule in ordered.Skip(1))
            {
                var user = RuleLibrary.FindUser(store, rule.Id);
                if (user is null)
                    continue;
                store.UserRules.Remove(user);
                store.Hits.Remove(rule.Id);
                deleted++;
            }
        }

        if (deleted == 0)
            return CapabilityResult.Success("重复项全部是内置规则，内置规则只读，未删除任何内容");

        var save = TrySave(store);
        if (save is not null)
            return save;

        return CapabilityResult.Success("已删除 " + deleted.ToString(CultureInfo.InvariantCulture) + " 条重复的用户规则",
            new[] { store.StorePath });
    }

    // ------------------------------------------------------------ 解析助手

    private static CapabilityResult? TrySave(RuleStore store)
    {
        if (RuleLibrary.Save(store, out var error))
            return null;
        return CapabilityResult.Fail("RULE_SAVE_FAILED",
            "写入规则库失败：" + store.StorePath + "（" + error + "）");
    }

    private static string? ResolveInputPath(string raw)
    {
        if (Path.IsPathRooted(raw))
            return File.Exists(raw) ? raw : null;

        var direct = Path.Combine(Boot.Runtime.Root, raw);
        return File.Exists(direct) ? direct : null;
    }

    private static int ParseInt(string raw, int fallback)
        => int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) ? value : fallback;

    private static int Clamp(int value, int min, int max)
        => value < min ? min : value > max ? max : value;

    private sealed class ImportResult
    {
        public List<RuleEntry> Rules { get; } = new();
        public List<string> Invalid { get; } = new();
        public string Note { get; set; } = "";
    }

    private static ImportResult ParseJson(string text)
    {
        var result = new ImportResult();
        try
        {
            using var doc = JsonDocument.Parse(text);
            var root = doc.RootElement;

            if (root.ValueKind == JsonValueKind.Object
                && root.TryGetProperty("userRules", out var userRules)
                && userRules.ValueKind == JsonValueKind.Array)
            {
                result.Note = "读取到规则库结构 userRules";
                ReadArray(userRules, result);
                return result;
            }

            if (root.ValueKind == JsonValueKind.Array)
            {
                result.Note = "读取到规则数组";
                ReadArray(root, result);
                return result;
            }

            if (root.ValueKind == JsonValueKind.Object)
            {
                var single = ReadRule(root);
                if (single is not null)
                {
                    result.Rules.Add(single);
                    result.Note = "读取到单条规则对象";
                    return result;
                }
            }

            result.Note = "JSON 结构不认识（支持规则数组、userRules 对象或单条规则）";
            return result;
        }
        catch (JsonException ex)
        {
            result.Note = "JSON 解析失败：" + ex.Message;
            return result;
        }
    }

    private static void ReadArray(JsonElement array, ImportResult result)
    {
        var index = 0;
        foreach (var element in array.EnumerateArray())
        {
            index++;
            if (element.ValueKind == JsonValueKind.String)
            {
                var line = element.GetString() ?? "";
                var entry = ReadDelimitedLine(line, index, result);
                if (entry is not null)
                    result.Rules.Add(entry);
                continue;
            }

            if (element.ValueKind != JsonValueKind.Object)
            {
                result.Invalid.Add("第 " + index.ToString(CultureInfo.InvariantCulture) + " 项不是对象");
                continue;
            }

            var rule = ReadRule(element);
            if (rule is null)
            {
                result.Invalid.Add("第 " + index.ToString(CultureInfo.InvariantCulture) + " 项缺少 pattern");
                continue;
            }

            result.Rules.Add(rule);
        }
    }

    private static RuleEntry? ReadRule(JsonElement element)
    {
        var pattern = ReadString(element, "pattern");
        if (pattern.Length == 0)
            return null;

        var id = ReadString(element, "id");
        var title = ReadString(element, "title");

        return new RuleEntry
        {
            Id = id.Length > 0 ? id : "user-" + (title.Length > 0 ? title : pattern).GetHashCode().ToString("x8", CultureInfo.InvariantCulture),
            Pattern = pattern,
            Title = title.Length > 0 ? title : pattern,
            Category = RuleLibrary.NormalizeCategory(ReadString(element, "category")),
            Severity = RuleLibrary.NormalizeSeverity(ReadString(element, "severity")),
            Suggestion = ReadString(element, "suggestion"),
            Builtin = false,
            Enabled = ReadBool(element, "enabled", true),
            CreatedAt = DateTimeOffset.Now,
        };
    }

    private static string ReadString(JsonElement element, string name)
    {
        foreach (var property in element.EnumerateObject())
        {
            if (!property.NameEquals(name) && !property.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
                continue;
            return property.Value.ValueKind == JsonValueKind.String
                ? property.Value.GetString() ?? ""
                : property.Value.ToString();
        }

        return "";
    }

    private static bool ReadBool(JsonElement element, string name, bool fallback)
    {
        foreach (var property in element.EnumerateObject())
        {
            if (!property.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
                continue;
            return property.Value.ValueKind switch
            {
                JsonValueKind.True => true,
                JsonValueKind.False => false,
                JsonValueKind.String => bool.TryParse(property.Value.GetString(), out var parsed) ? parsed : fallback,
                _ => fallback,
            };
        }

        return fallback;
    }

    private static ImportResult ParseDelimited(string text)
    {
        var result = new ImportResult();
        var index = 0;

        foreach (var line in text.Replace("\r\n", "\n").Split('\n'))
        {
            index++;
            var trimmed = line.Trim();
            if (trimmed.Length == 0 || trimmed.StartsWith('#'))
                continue;
            if (trimmed.StartsWith("```", StringComparison.Ordinal))
                continue;
            if (!trimmed.Contains('\t', StringComparison.Ordinal))
                continue;

            var entry = ReadDelimitedLine(trimmed, index, result);
            if (entry is not null)
                result.Rules.Add(entry);
        }

        result.Note = result.Rules.Count == 0
            ? "没有制表符分隔的数据行"
            : "读取到 " + result.Rules.Count.ToString(CultureInfo.InvariantCulture) + " 行制表符数据";
        return result;
    }

    private static RuleEntry? ReadDelimitedLine(string line, int index, ImportResult result)
    {
        var parts = line.Split('\t');
        if (parts.Length < 2)
        {
            result.Invalid.Add("第 " + index.ToString(CultureInfo.InvariantCulture) + " 行字段不足");
            return null;
        }

        var pattern = parts.Length >= 6 ? parts[1] : parts[0];
        if (pattern.Trim().Length == 0)
        {
            result.Invalid.Add("第 " + index.ToString(CultureInfo.InvariantCulture) + " 行正则为空");
            return null;
        }

        var id = parts.Length >= 6 ? parts[0].Trim() : "";
        var title = parts.Length >= 6 ? parts[2].Trim() : parts.Length >= 2 ? parts[1].Trim() : "";
        var category = parts.Length >= 6 ? parts[3].Trim() : parts.Length >= 3 ? parts[2].Trim() : "other";
        var severity = parts.Length >= 6 ? parts[4].Trim() : parts.Length >= 4 ? parts[3].Trim() : "warn";
        var suggestion = parts.Length >= 6 ? parts[5].Trim() : parts.Length >= 5 ? parts[4].Trim() : "";

        return new RuleEntry
        {
            Id = id.Length > 0 ? id : "user-" + index.ToString(CultureInfo.InvariantCulture),
            Pattern = pattern,
            Title = title.Length > 0 ? title : pattern,
            Category = RuleLibrary.NormalizeCategory(category),
            Severity = RuleLibrary.NormalizeSeverity(severity),
            Suggestion = suggestion,
            Builtin = false,
            Enabled = true,
            CreatedAt = DateTimeOffset.Now,
        };
    }
}
