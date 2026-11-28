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
using SL.Core.Logging;

namespace SL.Core.Capabilities.Executors;

/// <summary>
/// 快捷键域执行器：绑定 / 解绑 / 预设 / 冲突检查 / 校验 / 导入导出 / 搜索 / 统计。
///
/// 数据落在 <see cref="KeyBindingStore"/>（内存表 + <c>keys/bindings.json</c>）。
/// 所有写盘能力都先看 <see cref="CapabilityContext.DryRun"/>：dry-run 只返回 <c>Planned</c>，
/// 既不改内存表也不碰磁盘；异常一律自捕获成 <c>Fail</c>，不把异常抛给调用管线。
/// </summary>
public sealed class KeyCapabilities : IExecutor
{
    private const string GroupName = "keys";

    /// <inheritdoc />
    public string Group => GroupName;

    /// <inheritdoc />
    public IEnumerable<CapabilityDescriptor> Describe()
    {
        yield return Make(
            "key.list", "列出快捷键绑定",
            "按作用域通道列出当前绑定表，可选择排序、数量上限与是否附带预设建议。",
            CapabilityRisk.Safe,
            Choice("scope", KeyBindingStore.Scopes, "global", "绑定作用域通道"),
            Choice("format", KeyBindingStore.Formats, "txt", "输出格式"),
            Choice("sort", KeyBindingStore.Sorts, "id", "排序维度"),
            Choice("limit", KeyBindingStore.Limits, "50", "数量上限"),
            Flag("withPresets", "附带预设建议（未绑定的按停用展示）"));

        yield return Make(
            "key.bind", "绑定快捷键",
            "把一个组合键绑定到指定动作；同通道已占用时需 mode=force 或 overwrite=true 才替换。",
            CapabilityRisk.Confirm,
            Choice("scope", KeyBindingStore.Scopes, "global", "绑定作用域通道"),
            Choice("mode", KeyBindingStore.Modes, "safe", "冲突处理姿态"),
            Choice("format", KeyBindingStore.Formats, "txt", "输出格式"),
            Flag("overwrite", "允许覆盖同组合键的旧绑定"),
            Flag("reserved", "标记为界面保留键（写入 source=custom:reserved）"));

        yield return Make(
            "key.unbind", "解绑快捷键",
            "移除通道内的组合键绑定；可跨作用域清理，或顺带清掉同动作的其它组合键。",
            CapabilityRisk.Confirm,
            Choice("scope", KeyBindingStore.Scopes, "global", "绑定作用域通道"),
            Choice("mode", KeyBindingStore.Modes, "safe", "safe 只动启用项，force 连同停用项"),
            Choice("format", KeyBindingStore.Formats, "txt", "输出格式"),
            Flag("cascade", "跨全部作用域通道清理同一组合键"),
            Flag("purgePage", "同时清掉该通道内指向同一动作的其它绑定"));

        yield return Make(
            "key.reset", "重置为预设键位",
            "用指定预设重置通道：safe 只补缺失项，force 替换同组合键并丢弃非自定义项。",
            CapabilityRisk.Destructive,
            Choice("scope", KeyBindingStore.Scopes, "global", "绑定作用域通道"),
            Choice("preset", KeyPresets.Ids, "default", "预设方案"),
            Choice("mode", KeyBindingStore.Modes, "safe", "重置姿态"),
            Choice("format", KeyBindingStore.Formats, "txt", "输出格式"),
            Flag("keepCustom", "force 模式下保留 source=custom 的自定义项"));

        yield return Make(
            "key.resetAll", "清空全部键位",
            "清空通道（scope=global 即全部通道）的绑定；可先备份，并按需重建默认预设。",
            CapabilityRisk.Destructive,
            Choice("scope", KeyBindingStore.Scopes, "global", "清空范围"),
            Choice("mode", KeyBindingStore.Modes, "safe", "safe 只清停用项，force 清全部"),
            Choice("format", KeyBindingStore.Formats, "txt", "输出格式"),
            Flag("backup", "清空前备份到 keys/bindings.backup.json"),
            Flag("includePresets", "清空后重建默认预设"));

        yield return Make(
            "key.export", "导出键位表",
            "把绑定表导出为 JSON / 文本 / Markdown 文件，默认写到 keys/bindings.export.<ext>。",
            CapabilityRisk.Safe,
            Choice("scope", KeyBindingStore.Scopes, "global", "绑定作用域通道"),
            Choice("format", KeyBindingStore.Formats, "json", "导出格式"),
            Choice("sort", KeyBindingStore.Sorts, "id", "导出顺序"),
            Flag("includeDefaults", "连其它通道一起导出（关闭则只导出当前通道）"),
            Flag("pretty", "JSON 缩进美化"));

        yield return Make(
            "key.import", "导入键位表",
            "从键位文件导入绑定到目标通道：safe 只补缺失项，force 以文件为准替换通道。",
            CapabilityRisk.Confirm,
            Choice("scope", KeyBindingStore.Scopes, "global", "落位作用域通道"),
            Choice("mode", KeyBindingStore.Modes, "safe", "导入姿态"),
            Choice("format", KeyBindingStore.Formats, "txt", "报告格式"),
            Flag("mergeExisting", "允许覆盖同组合键但动作不同的既有绑定"),
            Flag("validateOnly", "只校验文件，不落盘"));

        yield return Make(
            "key.conflictCheck", "检查键位冲突",
            "检出同通道同组合键指向多个动作的冲突，以及同一动作占用多个组合键的软冲突。",
            CapabilityRisk.Safe,
            Choice("scope", KeyBindingStore.Scopes, "global", "检查范围"),
            Choice("risk", KeyBindingStore.Risks, "all", "只看不超过该风险的动作"),
            Choice("format", KeyBindingStore.Formats, "txt", "输出格式"),
            Flag("strict", "同时报告同一动作多组合键的软冲突"),
            Flag("includePresets", "把预设键位一起纳入检查"));

        yield return Make(
            "key.validate", "校验键位表",
            "校验组合键写法、动作是否存在与通道内冲突；级别越高检查越多。",
            CapabilityRisk.Safe,
            Choice("scope", KeyBindingStore.Scopes, "global", "校验范围"),
            Choice("format", KeyBindingStore.Formats, "txt", "输出格式"),
            Choice("level", KeyBindingStore.Levels, "strict", "校验级别"),
            Flag("includeDisabled", "把停用项一起校验"),
            Flag("strictActions", "把同一动作多组合键计为问题"));

        yield return Make(
            "key.describe", "说明键位",
            "说明一个动作或一个组合键：绑定位置、风险、预设占用与调用示例。",
            CapabilityRisk.Safe,
            Choice("scope", KeyBindingStore.Scopes, "global", "参考作用域通道"),
            Choice("format", KeyBindingStore.Formats, "txt", "输出格式"),
            Choice("detail", KeyBindingStore.Details, "normal", "输出详细度"),
            Flag("includePresets", "附带预设里的占用情况"),
            Flag("includeUsage", "附带能力调用示例"));

        yield return Make(
            "key.presetApply", "应用键位预设",
            "把预设应用到通道：safe 只补缺失项，force 覆盖同组合键，keepCustom=false 时清掉非预设项。",
            CapabilityRisk.Confirm,
            Choice("preset", KeyPresets.Ids, "default", "预设方案"),
            Choice("scope", KeyBindingStore.Scopes, "global", "目标作用域通道"),
            Choice("mode", KeyBindingStore.Modes, "safe", "应用姿态"),
            Choice("format", KeyBindingStore.Formats, "txt", "输出格式"),
            Flag("keepCustom", "保留通道内已有的自定义绑定"));

        yield return Make(
            "key.presetList", "列出键位预设",
            "列出内置预设及其键位；可按名称 / 键位数量排序并限制条数。",
            CapabilityRisk.Safe,
            Choice("format", KeyBindingStore.Formats, "txt", "输出格式"),
            Choice("scope", KeyBindingStore.Scopes, "global", "按该作用域展开预设"),
            Choice("sort", KeyBindingStore.Sorts, "id", "排序维度（risk 档位按键位数量降序）"),
            Choice("limit", KeyBindingStore.Limits, "50", "预设数量上限"),
            Flag("includeBindings", "展开每个预设的键位明细"));

        yield return Make(
            "key.duplicate", "复制键位到其它作用域",
            "把某个组合键的绑定复制到另一个作用域通道，可选择保留原绑定或把原绑定置为停用。",
            CapabilityRisk.Confirm,
            Choice("scope", KeyBindingStore.Scopes, "global", "源作用域通道"),
            Choice("target", KeyBindingStore.Scopes, "page", "目标作用域通道"),
            Choice("mode", KeyBindingStore.Modes, "safe", "目标已占用时的处理姿态"),
            Choice("format", KeyBindingStore.Formats, "txt", "输出格式"),
            Flag("keepBoth", "保留源绑定（关闭则把源绑定置为停用）"));

        yield return Make(
            "key.search", "搜索键位",
            "在绑定表里按组合键 / 动作 / 通道搜索；fuzzy 开启时按空白分词并全部命中。",
            CapabilityRisk.Safe,
            Choice("scope", KeyBindingStore.Scopes, "global", "搜索范围"),
            Choice("format", KeyBindingStore.Formats, "txt", "输出格式"),
            Choice("sort", KeyBindingStore.Sorts, "id", "排序维度"),
            Choice("limit", KeyBindingStore.Limits, "50", "命中数量上限"),
            Flag("fuzzy", "按分词模糊匹配（关闭则整体子串匹配）"));

        yield return Make(
            "key.stats", "键位统计",
            "统计绑定总数、启用/停用、按动作或通道分组计数与冲突数量。",
            CapabilityRisk.Safe,
            Choice("group", KeyBindingStore.Groups, "all", "分组维度"),
            Choice("format", KeyBindingStore.Formats, "txt", "输出格式"),
            Choice("sort", KeyBindingStore.Sorts, "risk", "分组排序（risk 档位按数量降序）"),
            Flag("byScope", "附上按作用域汇总"),
            Flag("includeConflicts", "附上冲突计数"));
yield return new CapabilityDescriptor(
            "key.export",
            Group,
            "导出按键绑定",
            "把按键绑定导出为 json/csv/txt。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Choice("format", new[] { "json", "csv", "txt" }, "json", "输出格式"),
                CapabilityParam.Choice("scope", new[] { "all", "custom", "default" }, "all", "导出范围"),
            });

        yield return new CapabilityDescriptor(
            "key.import",
            Group,
            "导入按键绑定",
            "从 json/csv/txt 导入按键绑定。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Text("file", true, "按键文件路径"),
                CapabilityParam.Choice("mode", new[] { "merge", "replace" }, "merge", "导入模式"),
                CapabilityParam.Bool("force", false, "强制覆盖"),
            });

        yield return new CapabilityDescriptor(
            "key.reset",
            Group,
            "重置按键绑定",
            "将按键绑定重置为默认值。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Choice("scope", new[] { "all", "custom" }, "custom", "重置范围"),
            });

        yield return new CapabilityDescriptor(
            "key.search",
            Group,
            "搜索按键绑定",
            "在按键名称、描述、类别中搜索。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Text("keyword", true, "搜索关键字"),
                CapabilityParam.Choice("field", new[] { "name", "description", "category", "all" }, "all", "搜索字段"),
                CapabilityParam.Choice("mode", new[] { "plain", "regex" }, "plain", "搜索模式"),
            });

        yield return new CapabilityDescriptor(
            "key.profileSave",
            Group,
            "保存键位配置档",
            "把当前键位表另存为命名配置档，之后可一键切回。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("profileName", true, "配置档名称"),
                CapabilityParam.Choice("overwrite", new[] { "skip", "replace" }, "skip", "同名配置档"),
            });

        yield return new CapabilityDescriptor(
            "key.profileLoad",
            Group,
            "载入键位配置档",
            "用已保存的配置档覆盖当前键位表，载入前先写一份备份。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("profileName", true, "配置档名称"),
                CapabilityParam.Bool("backup", true, "载入前备份当前键位"),
            });

        yield return new CapabilityDescriptor(
            "key.profileList",
            Group,
            "列出键位配置档",
            "列出 keys/profiles 下已保存的全部配置档。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Choice("format", new[] { "txt", "json", "md" }, "txt", "输出格式"),
            });

        yield return new CapabilityDescriptor(
            "key.profileDelete",
            Group,
            "删除键位配置档",
            "删除指定的键位配置档。",
            CapabilityRisk.Destructive,
            new[]
            {
                CapabilityParam.Text("profileName", true, "配置档名称"),
                CapabilityParam.Bool("force", false, "不再二次确认"),
            });
    }

    /// <inheritdoc />
    public Task<CapabilityResult> ExecuteAsync(CapabilityContext context)
    {
        try
        {
            var result = context.CapabilityId.ToLowerInvariant() switch
            {
                "key.list" => ListBindings(context),
                "key.bind" => Bind(context),
                "key.unbind" => Unbind(context),
                "key.reset" => Reset(context),
                "key.resetall" => ResetAll(context),
                "key.export" => Export(context),
                "key.import" => Import(context),
                "key.conflictcheck" => ConflictCheck(context),
                "key.validate" => Validate(context),
                "key.describe" => DescribeTarget(context),
                "key.presetapply" => PresetApply(context),
                "key.presetlist" => PresetList(context),
                "key.duplicate" => Duplicate(context),
                "key.search" => Search(context),
                "key.stats" => Stats(context),
                "key.profilesave" => ProfileSave(context),
                "key.profileload" => ProfileLoad(context),
                "key.profilelist" => ProfileList(context),
                "key.profiledelete" => ProfileDelete(context),
                _ => CapabilityResult.Fail("CAP_UNSUPPORTED", "未实现：" + context.CapabilityId),
            };

            return Task.FromResult(result);
        }
        catch (Exception ex)
        {
            AppLog.Error("Keys", ex);
            return Task.FromResult(CapabilityResult.Fail("KEY_EXCEPTION", "快捷键操作失败：" + ex.Message));
        }
    }

    // ---------------------------------------------------------------- 描述符小工具

    private static CapabilityDescriptor Make(
        string id,
        string name,
        string description,
        CapabilityRisk risk,
        params CapabilityParam[] parameters)
        => new(id, GroupName, name, description, risk, parameters);

    private static CapabilityParam Choice(string name, IReadOnlyList<string> options, string value, string description)
        => CapabilityParam.Choice(name, options, value, description);

    private static CapabilityParam Flag(string name, string description)
        => CapabilityParam.Bool(name, false, description);

    // ---------------------------------------------------------------- 参数读取

    private static string ScopeOf(CapabilityContext context)
        => KeyActions.CanonicalScope(context.Get("scope", "global"));

    private static string PageOf(CapabilityContext context)
    {
        var page = context.Get("page", KeyActions.FallbackPage).Trim().ToLowerInvariant();
        return page.Length == 0 ? KeyActions.FallbackPage : page;
    }

    private static string FormatOf(CapabilityContext context)
    {
        var format = context.Get("format", "txt").Trim().ToLowerInvariant();
        return SettingsGuard.InOptions(format, KeyBindingStore.Formats) ? format : "txt";
    }

    private static string ModeOf(CapabilityContext context)
        => context.Get("mode", "safe").Trim().ToLowerInvariant() == "force" ? "force" : "safe";

    private static string SortOf(CapabilityContext context)
    {
        var sort = context.Get("sort", "id").Trim().ToLowerInvariant();
        return SettingsGuard.InOptions(sort, KeyBindingStore.Sorts) ? sort : "id";
    }

    private static int LimitOf(CapabilityContext context)
    {
        var limit = context.GetInt("limit", 50);
        if (limit <= 0)
            return 20;
        return limit > 200 ? 200 : limit;
    }

    // ---------------------------------------------------------------- 能力实现

    private static CapabilityResult ListBindings(CapabilityContext context)
    {
        var scope = ScopeOf(context);
        var page = PageOf(context);
        var format = FormatOf(context);
        var channel = KeyBindingStore.ChannelOf(scope, page);
        var withPresets = context.GetBool("withPresets", false);

        var rows = KeyBindingStore.Snapshot()
            .Where(item => item.Channel.Equals(channel, StringComparison.OrdinalIgnoreCase))
            .ToList();
        var bound = rows.Count;

        if (withPresets)
        {
            foreach (var preset in KeyPresets.Ids)
            {
                foreach (var suggestion in KeyPresets.Build(preset, scope))
                {
                    var row = suggestion with { Page = scope == "global" ? "" : page };
                    if (rows.Any(item => item.Chord.Equals(row.Chord, StringComparison.OrdinalIgnoreCase)))
                        continue;

                    rows.Add(row with { Enabled = false, Source = "suggest:" + preset });
                }
            }
        }

        rows = Sorted(rows, SortOf(context)).Take(LimitOf(context)).ToList();
        var text = Render(rows, format, channel);
        var note = withPresets ? "（含预设建议，未绑定的按停用展示）" : "";

        return CapabilityResult.Success(
            "通道 " + channel + " 共 " + bound.ToString(CultureInfo.InvariantCulture) + " 条绑定" + note +
            Environment.NewLine + text);
    }

    private static CapabilityResult Bind(CapabilityContext context)
    {
        var action = context.Get("action").Trim();
        if (!KeyActions.Exists(action))
        {
            return CapabilityResult.Fail("KEY_UNKNOWN_ACTION",
                "未知动作：" + action + "，可选：" + string.Join(" / ", KeyActions.All.Select(item => item.Id)));
        }

        if (!KeyChord.TryNormalize(context.Get("chord"), out var chord, out var reason))
            return CapabilityResult.Fail("KEY_BAD_CHORD", "组合键不可用：" + reason);

        var scope = ScopeOf(context);
        var page = PageOf(context);
        var channel = KeyBindingStore.ChannelOf(scope, page);
        var overwrite = context.GetBool("overwrite", false) || ModeOf(context) == "force";
        var reserved = context.GetBool("reserved", false);

        var current = KeyBindingStore.Snapshot().FirstOrDefault(item =>
            item.Channel.Equals(channel, StringComparison.OrdinalIgnoreCase)
            && item.Chord.Equals(chord, StringComparison.OrdinalIgnoreCase));

        if (current is not null && current.Action.Equals(action, StringComparison.OrdinalIgnoreCase))
            return CapabilityResult.Success("绑定已存在：" + chord + " → " + action + "（" + channel + "）");

        if (current is not null && !overwrite)
        {
            return CapabilityResult.Fail("KEY_CONFLICT",
                "组合键 " + chord + " 在通道 " + channel + " 已指向 " + current.Action + "，如需替换请用 mode=force");
        }

        if (context.DryRun)
            return CapabilityResult.Planned("将把 " + chord + " 绑定到 " + action + "（通道 " + channel + "）");

        KeyBindingStore.Upsert(
            new KeyBinding(chord, action, scope, page, true, reserved ? "custom:reserved" : "custom"),
            overwrite);

        if (!KeyBindingStore.TrySave(out var problem))
            return CapabilityResult.Fail("KEY_SAVE_FAILED", "键位表写入失败：" + problem);

        return CapabilityResult.Success(
            "已绑定 " + chord + " → " + action + "（通道 " + channel + "）",
            new[] { KeyBindingStore.BindingsPath });
    }

    private static CapabilityResult Unbind(CapabilityContext context)
    {
        if (!KeyChord.TryNormalize(context.Get("chord"), out var chord, out var reason))
            return CapabilityResult.Fail("KEY_BAD_CHORD", "组合键不可用：" + reason);

        var scope = ScopeOf(context);
        var page = PageOf(context);
        var channel = KeyBindingStore.ChannelOf(scope, page);
        var cascade = context.GetBool("cascade", false);
        var purgePage = context.GetBool("purgePage", false);
        var safeOnly = ModeOf(context) == "safe";

        var rows = KeyBindingStore.Snapshot();
        var matches = rows
            .Where(item => item.Chord.Equals(chord, StringComparison.OrdinalIgnoreCase)
                           && (cascade || item.Channel.Equals(channel, StringComparison.OrdinalIgnoreCase))
                           && (!safeOnly || item.Enabled))
            .ToList();

        var action = rows.FirstOrDefault(item => item.Chord.Equals(chord, StringComparison.OrdinalIgnoreCase))?.Action ?? "";
        if (purgePage && action.Length > 0)
        {
            foreach (var item in rows)
            {
                if (!item.Channel.Equals(channel, StringComparison.OrdinalIgnoreCase))
                    continue;
                if (!item.Action.Equals(action, StringComparison.OrdinalIgnoreCase))
                    continue;
                if (safeOnly && !item.Enabled)
                    continue;
                if (matches.Contains(item))
                    continue;

                matches.Add(item);
            }
        }

        if (matches.Count == 0)
            return CapabilityResult.Fail("KEY_NOT_FOUND", "通道 " + channel + " 里没有 " + chord + " 的可移除绑定");

        if (context.DryRun)
        {
            return CapabilityResult.Planned(
                "将移除 " + matches.Count.ToString(CultureInfo.InvariantCulture) + " 条绑定：" + chord +
                "（通道 " + channel + (cascade ? "，跨作用域" : "") + "）");
        }

        var removed = KeyBindingStore.Remove(chord, channel, cascade, safeOnly);
        if (purgePage && action.Length > 0)
            removed += KeyBindingStore.RemoveAction(action, channel, cascade);

        if (!KeyBindingStore.TrySave(out var problem))
            return CapabilityResult.Fail("KEY_SAVE_FAILED", "键位表写入失败：" + problem);

        return CapabilityResult.Success(
            "已移除 " + removed.ToString(CultureInfo.InvariantCulture) + " 条绑定：" + chord +
            "（通道 " + channel + "）",
            new[] { KeyBindingStore.BindingsPath });
    }

    private static CapabilityResult Reset(CapabilityContext context)
    {
        var preset = context.Get("preset", "default").Trim().ToLowerInvariant();
        if (!SettingsGuard.InOptions(preset, KeyPresets.Ids))
            return SettingsGuard.BadArg("preset", preset, KeyPresets.Ids);

        var scope = ScopeOf(context);
        var page = PageOf(context);
        var channel = KeyBindingStore.ChannelOf(scope, page);
        var mode = ModeOf(context);
        var keepCustom = context.GetBool("keepCustom", true);

        var plan = ApplyPreset(KeyBindingStore.Snapshot(), channel, scope, page, preset, mode, keepCustom);
        var summary = "预设 " + KeyPresets.NameOf(preset) + "（新增 " +
                      plan.Added.ToString(CultureInfo.InvariantCulture) + " / 替换 " +
                      plan.Replaced.ToString(CultureInfo.InvariantCulture) + "）";

        if (context.DryRun)
            return CapabilityResult.Planned("将用" + summary + "重置通道 " + channel);

        if (!Commit(plan.Merged, out var problem))
            return problem!;

        return CapabilityResult.Success(
            "已用" + summary + "重置通道 " + channel + "，通道现有 " +
            plan.Kept.ToString(CultureInfo.InvariantCulture) + " 条绑定",
            new[] { KeyBindingStore.BindingsPath });
    }

    private static CapabilityResult PresetApply(CapabilityContext context)
    {
        var preset = context.Get("preset", "default").Trim().ToLowerInvariant();
        if (!SettingsGuard.InOptions(preset, KeyPresets.Ids))
            return SettingsGuard.BadArg("preset", preset, KeyPresets.Ids);

        var scope = ScopeOf(context);
        var page = PageOf(context);
        var channel = KeyBindingStore.ChannelOf(scope, page);
        var mode = ModeOf(context);
        var keepCustom = context.GetBool("keepCustom", true);
        var format = FormatOf(context);

        var plan = ApplyPreset(KeyBindingStore.Snapshot(), channel, scope, page, preset, mode, keepCustom);
        var lines = new List<string>
        {
            "通道：" + channel,
            "预设：" + preset + "（" + KeyPresets.NameOf(preset) + "）",
            "姿态：" + mode,
            "新增：" + plan.Added.ToString(CultureInfo.InvariantCulture) + " 条",
            "替换：" + plan.Replaced.ToString(CultureInfo.InvariantCulture) + " 条",
            "保留自定义：" + (keepCustom ? "是" : "否"),
            "通道现有：" + plan.Kept.ToString(CultureInfo.InvariantCulture) + " 条",
        };
        var text = RenderLines(lines, format);

        if (context.DryRun)
            return CapabilityResult.Planned("将应用预设 " + preset + " 到通道 " + channel + Environment.NewLine + text);

        if (!Commit(plan.Merged, out var problem))
            return problem!;

        return CapabilityResult.Success(
            "已应用预设 " + preset + " 到通道 " + channel + Environment.NewLine + text,
            new[] { KeyBindingStore.BindingsPath });
    }

    private static CapabilityResult PresetList(CapabilityContext context)
    {
        var format = FormatOf(context);
        var scope = ScopeOf(context);
        var sort = SortOf(context);
        var limit = LimitOf(context);
        var includeBindings = context.GetBool("includeBindings", true);

        var presets = new List<(string Id, string Name, IReadOnlyList<KeyBinding> Rows)>();
        foreach (var id in KeyPresets.Ids)
            presets.Add((id, KeyPresets.NameOf(id), KeyPresets.Build(id, scope)));

        presets = sort switch
        {
            "name" => presets.OrderBy(item => item.Name, StringComparer.OrdinalIgnoreCase).ToList(),
            "risk" => presets.OrderByDescending(item => item.Rows.Count).ToList(),
            _ => presets.OrderBy(item => item.Id, StringComparer.Ordinal).ToList(),
        };
        presets = presets.Take(limit).ToList();

        var lines = new List<string>();
        foreach (var preset in presets)
        {
            lines.Add("预设 " + preset.Id + "（" + preset.Name + "），键位 " +
                      preset.Rows.Count.ToString(CultureInfo.InvariantCulture) + " 条");
            if (!includeBindings)
                continue;

            foreach (var row in preset.Rows)
                lines.Add("  " + row.Chord + " → " + row.Action + "（" + KeyActions.NameOf(row.Action) + "）");
        }

        return CapabilityResult.Success(
            "内置键位预设 " + presets.Count.ToString(CultureInfo.InvariantCulture) + " 套（作用域 " + scope + "）" +
            Environment.NewLine + RenderLines(lines, format));
    }

    private static CapabilityResult ResetAll(CapabilityContext context)
    {
        var scope = ScopeOf(context);
        var page = PageOf(context);
        var channel = KeyBindingStore.ChannelOf(scope, page);
        var mode = ModeOf(context);
        var backup = context.GetBool("backup", true);
        var includePresets = context.GetBool("includePresets", false);

        var current = KeyBindingStore.Snapshot();
        var affected = current
            .Where(item => (scope == "global" || item.Channel.Equals(channel, StringComparison.OrdinalIgnoreCase))
                           && (mode == "force" || !item.Enabled))
            .ToList();

        if (affected.Count == 0 && !includePresets)
        {
            return CapabilityResult.Success(
                "通道 " + (scope == "global" ? "（全部）" : channel) + " 没有需要清除的绑定（mode=" + mode + "）");
        }

        if (context.DryRun)
        {
            return CapabilityResult.Planned(
                "将清除 " + affected.Count.ToString(CultureInfo.InvariantCulture) + " 条绑定" +
                (includePresets ? "，并重建默认预设" : "") +
                (backup ? "，写盘前备份到 " + KeyBindingStore.BackupPath : ""));
        }

        if (backup && affected.Count > 0
            && !KeyBindingStore.TryWriteBindings(KeyBindingStore.BackupPath, affected, true, out var backupProblem))
        {
            return CapabilityResult.Fail("KEY_BACKUP_FAILED", "备份键位表失败：" + backupProblem);
        }

        var remaining = current.Where(item => !affected.Contains(item)).ToList();
        if (includePresets)
            remaining.AddRange(KeyPresets.Build("default", scope));

        if (!Commit(remaining, out var problem))
            return problem!;

        var paths = new List<string> { KeyBindingStore.BindingsPath };
        if (backup && affected.Count > 0)
            paths.Add(KeyBindingStore.BackupPath);

        return CapabilityResult.Success(
            "已清除 " + affected.Count.ToString(CultureInfo.InvariantCulture) + " 条绑定" +
            (includePresets ? "，并重建默认预设" : "") +
            (backup && affected.Count > 0 ? "，原绑定已备份到 " + KeyBindingStore.BackupPath : ""),
            paths);
    }

    private static CapabilityResult Export(CapabilityContext context)
    {
        var scope = ScopeOf(context);
        var page = PageOf(context);
        var channel = KeyBindingStore.ChannelOf(scope, page);
        var format = FormatOf(context);
        var includeDefaults = context.GetBool("includeDefaults", true);
        var pretty = context.GetBool("pretty", true);
        var explicitPath = context.Get("path").Trim();

        var rows = KeyBindingStore.Snapshot()
            .Where(item => includeDefaults || item.Channel.Equals(channel, StringComparison.OrdinalIgnoreCase))
            .ToList();
        rows = Sorted(rows, SortOf(context));

        var extension = format switch
        {
            "md" => ".md",
            "txt" => ".txt",
            _ => ".json",
        };
        var target = explicitPath.Length > 0
            ? Path.GetFullPath(explicitPath)
            : Path.Combine(Boot.Runtime.Root, "keys", "bindings.export" + extension);

        if (context.DryRun)
        {
            return CapabilityResult.Planned(
                "将把 " + rows.Count.ToString(CultureInfo.InvariantCulture) + " 条绑定导出到 " + target + "（" + format + "）");
        }

        string? problem;
        var ok = format == "json"
            ? KeyBindingStore.TryWriteBindings(target, rows, pretty, out problem)
            : KeyBindingStore.TryWriteText(target, Render(rows, format, channel), out problem);

        if (!ok)
            return CapabilityResult.Fail("KEY_EXPORT_FAILED", "导出键位表失败：" + problem);

        return CapabilityResult.Success(
            "已导出 " + rows.Count.ToString(CultureInfo.InvariantCulture) + " 条绑定到 " + target,
            new[] { target });
    }

    private static CapabilityResult Import(CapabilityContext context)
    {
        var scope = ScopeOf(context);
        var page = PageOf(context);
        var channel = KeyBindingStore.ChannelOf(scope, page);
        var mode = ModeOf(context);
        var format = FormatOf(context);
        var mergeExisting = context.GetBool("mergeExisting", false);
        var validateOnly = context.GetBool("validateOnly", false);

        var explicitPath = context.Get("path").Trim();
        var source = explicitPath.Length > 0 ? Path.GetFullPath(explicitPath) : KeyBindingStore.BindingsPath;
        if (!File.Exists(source))
            return CapabilityResult.Fail("KEY_NO_FILE", "键位文件不存在：" + source);

        List<KeyBinding> parsed;
        try
        {
            parsed = KeyBindingStore.Parse(File.ReadAllText(source), out var problem);
            if (problem is not null)
                return CapabilityResult.Fail("KEY_BAD_FILE", "键位文件解析失败：" + problem);
        }
        catch (Exception ex)
        {
            return CapabilityResult.Fail("KEY_BAD_FILE", "键位文件读取失败：" + ex.Message);
        }

        if (parsed.Count == 0)
            return CapabilityResult.Fail("KEY_EMPTY_FILE", "键位文件里没有可用绑定：" + source);

        var incoming = new List<KeyBinding>();
        var issues = new List<string>();
        foreach (var row in parsed)
        {
            if (!KeyActions.Exists(row.Action))
            {
                issues.Add("跳过未知动作：" + row.Action + "（" + row.Chord + "）");
                continue;
            }

            if (!KeyChord.TryNormalize(row.Chord, out var chord, out var reason))
            {
                issues.Add("跳过非法组合键：" + row.Chord + "（" + reason + "）");
                continue;
            }

            incoming.Add(new KeyBinding(chord, row.Action, scope, page, row.Enabled, "import:" + Path.GetFileName(source)));
        }

        var current = KeyBindingStore.Snapshot();
        var merged = mode == "force"
            ? current.Where(item => !item.Channel.Equals(channel, StringComparison.OrdinalIgnoreCase)).ToList()
            : current.ToList();

        var added = 0;
        var replaced = 0;
        foreach (var row in incoming)
        {
            var same = merged.FirstOrDefault(item =>
                item.Channel.Equals(channel, StringComparison.OrdinalIgnoreCase)
                && item.Chord.Equals(row.Chord, StringComparison.OrdinalIgnoreCase));

            if (same is not null)
            {
                if (!mergeExisting)
                {
                    issues.Add("跳过已占用组合键：" + row.Chord + "（现指向 " + same.Action + "）");
                    continue;
                }

                merged.Remove(same);
                replaced++;
            }

            merged.Add(row);
            added++;
        }

        var report = new List<string>
        {
            "来源文件：" + source,
            "目标通道：" + channel,
            "姿态：" + mode,
            "有效绑定：" + incoming.Count.ToString(CultureInfo.InvariantCulture) + " 条",
            "新增：" + added.ToString(CultureInfo.InvariantCulture) + " 条",
            "替换：" + replaced.ToString(CultureInfo.InvariantCulture) + " 条",
        };
        report.AddRange(issues);
        var text = RenderLines(report, format);

        if (validateOnly)
            return CapabilityResult.Success("键位导入校验完成（未写盘）" + Environment.NewLine + text);

        if (context.DryRun)
            return CapabilityResult.Planned("将导入 " + incoming.Count.ToString(CultureInfo.InvariantCulture) + " 条绑定到通道 " + channel + Environment.NewLine + text);

        if (!Commit(merged, out var failure))
            return failure!;

        return CapabilityResult.Success("已导入键位表" + Environment.NewLine + text, new[] { KeyBindingStore.BindingsPath });
    }

    private static CapabilityResult ConflictCheck(CapabilityContext context)
    {
        var scope = ScopeOf(context);
        var page = PageOf(context);
        var channel = KeyBindingStore.ChannelOf(scope, page);
        var risk = context.Get("risk", "all").Trim().ToLowerInvariant();
        if (!SettingsGuard.InOptions(risk, KeyBindingStore.Risks))
            return SettingsGuard.BadArg("risk", risk, KeyBindingStore.Risks);

        var strict = context.GetBool("strict", true);
        var includePresets = context.GetBool("includePresets", false);
        var format = FormatOf(context);

        var rows = KeyBindingStore.Snapshot()
            .Where(item => scope == "global" || item.Channel.Equals(channel, StringComparison.OrdinalIgnoreCase))
            .Where(item => RiskAllowed(KeyActions.RiskOf(item.Action), risk))
            .ToList();

        if (includePresets)
        {
            foreach (var preset in KeyPresets.Ids)
            {
                foreach (var suggestion in KeyPresets.Build(preset, scope))
                {
                    if (!RiskAllowed(KeyActions.RiskOf(suggestion.Action), risk))
                        continue;

                    rows.Add(suggestion with { Page = scope == "global" ? "" : page });
                }
            }
        }

        var conflicts = KeyBindingStore.Conflicts(rows);
        var lines = new List<string>();
        foreach (var conflict in conflicts)
        {
            lines.Add((conflict.Hard ? "[硬] " : "[软] ") + conflict.Channel + " · " + conflict.Chord +
                      " → " + string.Join(" / ", conflict.Actions));
        }

        if (strict)
        {
            foreach (var group in rows
                         .Where(item => item.Enabled)
                         .GroupBy(item => item.Action, StringComparer.OrdinalIgnoreCase)
                         .Where(group => group.Select(item => item.Chord).Distinct(StringComparer.OrdinalIgnoreCase).Count() > 1))
            {
                lines.Add("[软] 同一动作占用多个组合键：" + group.Key + " → " +
                          string.Join(" / ", group.Select(item => item.Chord).Distinct(StringComparer.OrdinalIgnoreCase)));
            }
        }

        var hard = conflicts.Count(item => item.Hard);
        var summary = "冲突检查（风险档位 " + risk + "）：" + conflicts.Count.ToString(CultureInfo.InvariantCulture) +
                      " 处组合键冲突，其中硬冲突 " + hard.ToString(CultureInfo.InvariantCulture) + " 处";

        return lines.Count == 0
            ? CapabilityResult.Success(summary + "；未发现冲突")
            : CapabilityResult.Success(summary + Environment.NewLine + RenderLines(lines, format));
    }

    private static CapabilityResult Validate(CapabilityContext context)
    {
        var scope = ScopeOf(context);
        var page = PageOf(context);
        var channel = KeyBindingStore.ChannelOf(scope, page);
        var format = FormatOf(context);
        var level = context.Get("level", "strict").Trim().ToLowerInvariant();
        if (!SettingsGuard.InOptions(level, KeyBindingStore.Levels))
            return SettingsGuard.BadArg("level", level, KeyBindingStore.Levels);

        var includeDisabled = context.GetBool("includeDisabled", false);
        var strictActions = context.GetBool("strictActions", true);

        var rows = KeyBindingStore.Snapshot()
            .Where(item => scope == "global" || item.Channel.Equals(channel, StringComparison.OrdinalIgnoreCase))
            .Where(item => includeDisabled || item.Enabled)
            .ToList();

        var issues = new List<string>();
        foreach (var row in rows)
        {
            if (!KeyActions.Exists(row.Action))
                issues.Add("未知动作：" + row.Action + "（" + row.Chord + " · " + row.Channel + "）");

            if (!KeyChord.TryNormalize(row.Chord, out var chord, out var reason))
                issues.Add("非法组合键：" + row.Chord + "（" + reason + "）");
            else if (!chord.Equals(row.Chord, StringComparison.Ordinal))
                issues.Add("组合键写法不规范：" + row.Chord + "，建议写成 " + chord);
        }

        if (level != "basic")
        {
            foreach (var conflict in KeyBindingStore.Conflicts(rows))
            {
                issues.Add((conflict.Hard ? "硬冲突：" : "软冲突：") + conflict.Channel + " · " + conflict.Chord +
                           " → " + string.Join(" / ", conflict.Actions));
            }

            if (strictActions)
            {
                foreach (var group in rows
                             .Where(item => item.Enabled)
                             .GroupBy(item => item.Action, StringComparer.OrdinalIgnoreCase)
                             .Where(group => group.Select(item => item.Chord).Distinct(StringComparer.OrdinalIgnoreCase).Count() > 1))
                {
                    issues.Add("重复绑定：" + group.Key + " 同时占用 " +
                               string.Join(" / ", group.Select(item => item.Chord).Distinct(StringComparer.OrdinalIgnoreCase)));
                }
            }
        }

        if (level == "full")
        {
            foreach (var suggestion in KeyPresets.Build("default", scope))
            {
                var bound = rows.Any(item => item.Channel.Equals(channel, StringComparison.OrdinalIgnoreCase)
                                             && item.Chord.Equals(suggestion.Chord, StringComparison.OrdinalIgnoreCase));
                if (!bound)
                    issues.Add("建议补充默认键位：" + suggestion.Chord + " → " + suggestion.Action);
            }
        }

        var summary = "键位校验（级别 " + level + "）：" + rows.Count.ToString(CultureInfo.InvariantCulture) +
                      " 条绑定，" + issues.Count.ToString(CultureInfo.InvariantCulture) + " 个问题";

        return issues.Count == 0
            ? CapabilityResult.Success(summary + "；全部通过")
            : CapabilityResult.Success(summary + Environment.NewLine + RenderLines(issues, format));
    }

    private static CapabilityResult DescribeTarget(CapabilityContext context)
    {
        var target = context.Get("target").Trim();
        var scope = ScopeOf(context);
        var page = PageOf(context);
        var channel = KeyBindingStore.ChannelOf(scope, page);
        var format = FormatOf(context);
        var detail = context.Get("detail", "normal").Trim().ToLowerInvariant();
        if (!SettingsGuard.InOptions(detail, KeyBindingStore.Details))
            return SettingsGuard.BadArg("detail", detail, KeyBindingStore.Details);

        var includePresets = context.GetBool("includePresets", true);
        var includeUsage = context.GetBool("includeUsage", false);

        var rows = KeyBindingStore.Snapshot();
        var lines = new List<string>();

        if (target.Length == 0)
        {
            lines.Add("参考通道：" + channel);
            lines.Add("绑定总数：" + rows.Count.ToString(CultureInfo.InvariantCulture));
            foreach (var group in rows.GroupBy(item => item.Channel, StringComparer.OrdinalIgnoreCase)
                         .OrderBy(group => group.Key, StringComparer.OrdinalIgnoreCase))
            {
                lines.Add("· " + group.Key + " → " + group.Count().ToString(CultureInfo.InvariantCulture) + " 条");
            }

            if (detail == "full")
            {
                foreach (var action in KeyActions.All)
                    lines.Add("动作 " + action.Id + "：" + action.Name + "（" + action.Risk + " / " + action.Category + "）");
            }
        }
        else if (KeyActions.Find(target) is { } action)
        {
            var bound = rows.Where(item => item.Action.Equals(action.Id, StringComparison.OrdinalIgnoreCase)).ToList();
            lines.Add("动作：" + action.Id);
            lines.Add("名称：" + action.Name);
            lines.Add("风险：" + action.Risk + "，归类：" + action.Category);
            lines.Add("已绑定：" + (bound.Count == 0
                ? "（无）"
                : string.Join(" / ", bound.Select(item => item.Chord + "@" + item.Channel))));

            if (detail != "brief")
            {
                var conflicts = KeyBindingStore.Conflicts(rows).Count(item => item.Actions.Any(id => id.Equals(action.Id, StringComparison.OrdinalIgnoreCase)));
                lines.Add("参与冲突：" + conflicts.ToString(CultureInfo.InvariantCulture) + " 处");
            }

            if (detail == "full" && includePresets)
            {
                foreach (var preset in KeyPresets.Ids)
                {
                    var chords = KeyPresets.Build(preset, scope)
                        .Where(item => item.Action.Equals(action.Id, StringComparison.OrdinalIgnoreCase))
                        .Select(item => item.Chord)
                        .ToList();
                    if (chords.Count > 0)
                        lines.Add("预设 " + preset + "：" + string.Join(" / ", chords));
                }
            }
        }
        else
        {
            var normalized = KeyChord.NormalizeOrRaw(target);
            lines.Add("组合键：" + normalized);
            if (KeyChord.TryNormalize(target, out var chord, out var reason))
                lines.Add("规范写法：" + chord);
            else
                lines.Add("规范校验未通过：" + reason);

            var binding = rows.FirstOrDefault(item => item.Chord.Equals(normalized, StringComparison.OrdinalIgnoreCase));
            lines.Add(binding is null
                ? "当前绑定表未使用该组合键"
                : "绑定：" + binding.Chord + " → " + binding.Action + "（" + binding.Channel + "）");

            if (detail != "brief" && includePresets)
            {
                foreach (var preset in KeyPresets.Ids)
                {
                    if (KeyPresets.Build(preset, scope).Any(item => item.Chord.Equals(normalized, StringComparison.OrdinalIgnoreCase)))
                        lines.Add("预设 " + preset + " 也占用该组合键");
                }
            }
        }

        if (includeUsage)
        {
            var sampleChord = target.Length > 0 && !KeyActions.Exists(target)
                ? KeyChord.NormalizeOrRaw(target)
                : "Ctrl+K";
            lines.Add("调用示例：key.bind chord=" + sampleChord + " action=action.palette.open scope=" + scope);
            lines.Add("调用示例：cmd.paletteExecute id=key.list params=format=json");
        }

        return CapabilityResult.Success("键位说明：" + Environment.NewLine + RenderLines(lines, format));
    }

    private static CapabilityResult Duplicate(CapabilityContext context)
    {
        if (!KeyChord.TryNormalize(context.Get("chord"), out var chord, out var reason))
            return CapabilityResult.Fail("KEY_BAD_CHORD", "组合键不可用：" + reason);

        var scope = ScopeOf(context);
        var page = PageOf(context);
        var sourceChannel = KeyBindingStore.ChannelOf(scope, page);
        var target = KeyActions.CanonicalScope(context.Get("target", "page"));
        var targetChannel = KeyBindingStore.ChannelOf(target, page);
        var mode = ModeOf(context);
        var keepBoth = context.GetBool("keepBoth", true);
        var format = FormatOf(context);

        if (sourceChannel.Equals(targetChannel, StringComparison.OrdinalIgnoreCase))
            return CapabilityResult.Fail("KEY_SAME_CHANNEL", "源通道与目标通道相同：" + sourceChannel);

        var rows = KeyBindingStore.Snapshot();
        var source = rows.FirstOrDefault(item =>
            item.Channel.Equals(sourceChannel, StringComparison.OrdinalIgnoreCase)
            && item.Chord.Equals(chord, StringComparison.OrdinalIgnoreCase));
        if (source is null)
            return CapabilityResult.Fail("KEY_NOT_FOUND", "通道 " + sourceChannel + " 里没有 " + chord + " 的绑定");

        var existing = rows.FirstOrDefault(item =>
            item.Channel.Equals(targetChannel, StringComparison.OrdinalIgnoreCase)
            && item.Chord.Equals(chord, StringComparison.OrdinalIgnoreCase));
        if (existing is not null && mode == "safe")
        {
            return CapabilityResult.Fail("KEY_CONFLICT",
                "目标通道 " + targetChannel + " 已有 " + chord + " → " + existing.Action + "，如需替换请用 mode=force");
        }

        if (context.DryRun)
        {
            return CapabilityResult.Planned(
                "将把 " + chord + " → " + source.Action + " 复制到通道 " + targetChannel +
                (keepBoth ? "（保留源绑定）" : "（源绑定置为停用）"));
        }

        KeyBindingStore.Upsert(new KeyBinding(chord, source.Action, target, page, true, "custom:duplicate"), overwrite: true);

        if (!keepBoth)
        {
            var moved = rows.Where(item => item.Channel.Equals(sourceChannel, StringComparison.OrdinalIgnoreCase)
                                           && item.Chord.Equals(chord, StringComparison.OrdinalIgnoreCase)
                                           && item.Enabled).ToList();
            KeyBindingStore.ReplaceAll(KeyBindingStore.Snapshot()
                .Select(item => moved.Contains(item) ? item with { Enabled = false, Source = "custom:moved" } : item));
        }

        if (!KeyBindingStore.TrySave(out var problem))
            return CapabilityResult.Fail("KEY_SAVE_FAILED", "键位表写入失败：" + problem);

        var lines = new List<string>
        {
            "源通道：" + sourceChannel,
            "目标通道：" + targetChannel,
            "动作：" + source.Action + "（" + KeyActions.NameOf(source.Action) + "）",
            "保留源绑定：" + (keepBoth ? "是" : "否"),
        };

        return CapabilityResult.Success("已复制绑定" + Environment.NewLine + RenderLines(lines, format),
            new[] { KeyBindingStore.BindingsPath });
    }

    private static CapabilityResult Search(CapabilityContext context)
    {
        var scope = ScopeOf(context);
        var page = PageOf(context);
        var channel = KeyBindingStore.ChannelOf(scope, page);
        var format = FormatOf(context);
        var fuzzy = context.GetBool("fuzzy", true);
        var query = context.Get("query").Trim();

        var rows = KeyBindingStore.Snapshot()
            .Where(item => scope == "global" || item.Channel.Equals(channel, StringComparison.OrdinalIgnoreCase))
            .ToList();

        if (query.Length > 0)
        {
            if (fuzzy)
            {
                var terms = query.Split(new[] { ' ', '\t', ',', '；', ';' }, StringSplitOptions.RemoveEmptyEntries);
                rows = rows.Where(item => terms.All(term => Matches(item, term))).ToList();
            }
            else
            {
                rows = rows.Where(item => Matches(item, query)).ToList();
            }
        }

        rows = Sorted(rows, SortOf(context)).Take(LimitOf(context)).ToList();
        var text = Render(rows, format, channel);

        return CapabilityResult.Success(
            "搜索“" + query + "”命中 " + rows.Count.ToString(CultureInfo.InvariantCulture) + " 条绑定" +
            Environment.NewLine + text);
    }

    private static CapabilityResult Stats(CapabilityContext context)
    {
        var group = context.Get("group", "all").Trim().ToLowerInvariant();
        if (!SettingsGuard.InOptions(group, KeyBindingStore.Groups))
            return SettingsGuard.BadArg("group", group, KeyBindingStore.Groups);

        var format = FormatOf(context);
        var sort = SortOf(context);
        var byScope = context.GetBool("byScope", true);
        var includeConflicts = context.GetBool("includeConflicts", true);

        var rows = KeyBindingStore.Snapshot();
        var summary = new List<(string Key, int Count)>();

        if (group is "page" or "action")
        {
            foreach (var bucket in rows
                         .Where(item => KeyActions.CategoryOf(item.Action) == group)
                         .GroupBy(item => item.Action, StringComparer.OrdinalIgnoreCase))
            {
                summary.Add((bucket.Key, bucket.Count()));
            }
        }
        else if (group == "custom")
        {
            foreach (var bucket in rows
                         .Where(item => KeyActions.CategoryOf(item.Action) == "custom")
                         .GroupBy(item => item.Channel, StringComparer.OrdinalIgnoreCase))
            {
                summary.Add((bucket.Key, bucket.Count()));
            }
        }
        else
        {
            foreach (var bucket in rows.GroupBy(item => item.Channel, StringComparer.OrdinalIgnoreCase))
                summary.Add((bucket.Key, bucket.Count()));
        }

        summary = sort switch
        {
            "name" => summary.OrderBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase).ToList(),
            "risk" => summary.OrderByDescending(pair => pair.Count).ThenBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase).ToList(),
            _ => summary.OrderByDescending(pair => pair.Count).ThenBy(pair => pair.Key, StringComparer.Ordinal).ToList(),
        };

        var lines = new List<string>
        {
            "绑定总数：" + rows.Count.ToString(CultureInfo.InvariantCulture),
            "启用：" + rows.Count(item => item.Enabled).ToString(CultureInfo.InvariantCulture) +
            " / 停用：" + rows.Count(item => !item.Enabled).ToString(CultureInfo.InvariantCulture),
            "动作目录：" + KeyActions.All.Count.ToString(CultureInfo.InvariantCulture) + " 个",
            "分组维度：" + group,
        };

        if (summary.Count == 0)
            lines.Add("（该分组下没有绑定）");
        else
            foreach (var pair in summary)
                lines.Add("· " + pair.Key + " → " + pair.Count.ToString(CultureInfo.InvariantCulture) + " 条");

        if (byScope)
        {
            foreach (var scopeName in KeyBindingStore.Scopes)
            {
                lines.Add("作用域 " + scopeName + "：" +
                          rows.Count(item => item.Scope.Equals(scopeName, StringComparison.OrdinalIgnoreCase))
                              .ToString(CultureInfo.InvariantCulture) + " 条");
            }
        }

        if (includeConflicts)
        {
            var conflicts = KeyBindingStore.Conflicts(rows);
            lines.Add("冲突：" + conflicts.Count.ToString(CultureInfo.InvariantCulture) +
                      " 处（硬 " + conflicts.Count(item => item.Hard).ToString(CultureInfo.InvariantCulture) + " 处）");
        }

        return CapabilityResult.Success("键位统计" + Environment.NewLine + RenderLines(lines, format));
    }

    // ---------------------------------------------------------------- 配置档（save / load / list / delete）

    /// <summary>配置档目录：keys/profiles。</summary>
    private static string ProfileDir => Path.Combine(Boot.Runtime.Root, "keys", "profiles");

    /// <summary>把配置档名清洗成安全文件名。</summary>
    private static string ProfilePathOf(string name)
    {
        var cleaned = new StringBuilder(name.Length);
        foreach (var ch in name.Trim())
        {
            cleaned.Append(Path.GetInvalidFileNameChars().Contains(ch) || ch is '/' or '\\' ? '_' : ch);
        }

        var stem = cleaned.ToString().Trim('.', ' ');
        if (stem.Length == 0)
            stem = "profile";
        return Path.Combine(ProfileDir, stem + ".json");
    }

    private static CapabilityResult ProfileSave(CapabilityContext context)
    {
        var name = context.Get("profileName").Trim();
        if (name.Length == 0)
            return CapabilityResult.Fail("KEY_BAD_PROFILE", "缺少 profileName：配置档名称");

        var overwrite = context.Get("overwrite", "skip").Trim().ToLowerInvariant();
        if (overwrite is not ("skip" or "replace"))
            return SettingsGuard.BadArg("overwrite", overwrite, new[] { "skip", "replace" });

        var path = ProfilePathOf(name);
        if (File.Exists(path) && overwrite == "skip")
            return CapabilityResult.Fail("KEY_PROFILE_EXISTS", "配置档已存在（overwrite=replace 才覆盖）：" + path);

        var rows = KeyBindingStore.Snapshot();
        if (rows.Count == 0)
            return CapabilityResult.Fail("KEY_EMPTY_FILE", "当前没有任何绑定可以保存");

        if (context.DryRun)
            return CapabilityResult.Planned("将把 " + rows.Count + " 条绑定另存为配置档 " + path);

        Directory.CreateDirectory(ProfileDir);
        if (!KeyBindingStore.TryWriteBindings(path, rows, indented: true, out var problem))
            return CapabilityResult.Fail("KEY_WRITE_FAILED", "写配置档失败：" + (problem ?? "未知原因"));

        return CapabilityResult.Success("已保存 " + rows.Count + " 条绑定到配置档 " + path,
            new[] { path });
    }

    private static CapabilityResult ProfileLoad(CapabilityContext context)
    {
        var name = context.Get("profileName").Trim();
        if (name.Length == 0)
            return CapabilityResult.Fail("KEY_BAD_PROFILE", "缺少 profileName：配置档名称");

        var path = ProfilePathOf(name);
        if (!File.Exists(path))
            return CapabilityResult.Fail("KEY_PROFILE_MISSING", "配置档不存在：" + path);

        var backup = context.GetBool("backup", true);

        List<KeyBinding> incoming;
        try
        {
            var text = File.ReadAllText(path);
            incoming = KeyBindingStore.Parse(text, out var problem);
            if (problem is not null)
                return CapabilityResult.Fail("KEY_BAD_FILE", "配置档解析失败：" + problem);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return CapabilityResult.Fail("KEY_BAD_FILE", "配置档读取失败：" + ex.Message);
        }

        if (incoming.Count == 0)
            return CapabilityResult.Fail("KEY_EMPTY_FILE", "配置档里没有可用绑定：" + path);

        if (context.DryRun)
            return CapabilityResult.Planned("将用配置档 " + path + " 覆盖当前键位表（" + incoming.Count
                + " 条）" + (backup ? "，覆盖前先备份" : ""));

        var current = KeyBindingStore.Snapshot();
        if (backup && current.Count > 0)
        {
            Directory.CreateDirectory(ProfileDir);
            KeyBindingStore.TryWriteBindings(KeyBindingStore.BackupPath, current, indented: true, out _);
        }

        if (!Commit(incoming, out var failure))
            return failure!;

        var lines = new List<string>
        {
            "配置档：" + path,
            "载入绑定：" + incoming.Count.ToString(CultureInfo.InvariantCulture) + " 条",
            "覆盖前绑定：" + current.Count.ToString(CultureInfo.InvariantCulture) + " 条",
        };
        if (backup && current.Count > 0)
            lines.Add("备份文件：" + KeyBindingStore.BackupPath);

        return CapabilityResult.Success("已载入配置档" + Environment.NewLine
            + RenderLines(lines, FormatOf(context)), new[] { KeyBindingStore.BindingsPath });
    }

    private static CapabilityResult ProfileList(CapabilityContext context)
    {
        var format = FormatOf(context);

        if (context.DryRun)
            return CapabilityResult.Planned("将列出 " + ProfileDir + " 下的配置档");

        if (!Directory.Exists(ProfileDir))
            return CapabilityResult.Success("还没有任何配置档（目录未创建）：" + ProfileDir);

        var items = new DirectoryInfo(ProfileDir)
            .GetFiles("*.json", SearchOption.TopDirectoryOnly)
            .OrderByDescending(file => file.LastWriteTime)
            .ToList();

        if (items.Count == 0)
            return CapabilityResult.Success("配置档目录为空：" + ProfileDir);

        var lines = new List<string> { "配置档目录：" + ProfileDir };
        foreach (var item in items)
            lines.Add("· " + Path.GetFileNameWithoutExtension(item.Name)
                      + " · " + ToolFileScan.Human(item.Length)
                      + " · " + item.LastWriteTime.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture));

        return CapabilityResult.Success("共 " + items.Count.ToString(CultureInfo.InvariantCulture) + " 个配置档"
            + Environment.NewLine + RenderLines(lines, format));
    }

    private static CapabilityResult ProfileDelete(CapabilityContext context)
    {
        var name = context.Get("profileName").Trim();
        if (name.Length == 0)
            return CapabilityResult.Fail("KEY_BAD_PROFILE", "缺少 profileName：配置档名称");

        var path = ProfilePathOf(name);
        if (!File.Exists(path))
            return CapabilityResult.Fail("KEY_PROFILE_MISSING", "配置档不存在：" + path);

        if (context.DryRun)
            return CapabilityResult.Planned("将删除配置档 " + path);

        try
        {
            File.Delete(path);
            return CapabilityResult.Success("已删除配置档 " + path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return CapabilityResult.Fail("KEY_DELETE_FAILED", "删除失败：" + ex.Message);
        }
    }

    // ---------------------------------------------------------------- 预设合并（reset / presetApply 共用）

    private static (List<KeyBinding> Merged, int Added, int Replaced, int Kept) ApplyPreset(
        IReadOnlyList<KeyBinding> current,
        string channel,
        string scope,
        string page,
        string preset,
        string mode,
        bool keepCustom)
    {
        var merged = new List<KeyBinding>();
        foreach (var item in current)
        {
            if (!item.Channel.Equals(channel, StringComparison.OrdinalIgnoreCase))
            {
                merged.Add(item);
                continue;
            }

            if (mode == "safe")
            {
                merged.Add(item);
                continue;
            }

            // force：只留自定义项（keepCustom 关闭时连自定义项也一起丢）
            if (keepCustom && item.Source.StartsWith("custom", StringComparison.OrdinalIgnoreCase))
                merged.Add(item);
        }

        var added = 0;
        var replaced = 0;
        foreach (var suggestion in KeyPresets.Build(preset, scope))
        {
            var row = suggestion with { Page = scope == "global" ? "" : page };
            var same = merged.FirstOrDefault(item =>
                item.Channel.Equals(channel, StringComparison.OrdinalIgnoreCase)
                && item.Chord.Equals(row.Chord, StringComparison.OrdinalIgnoreCase));

            if (same is not null)
            {
                if (same.Action.Equals(row.Action, StringComparison.OrdinalIgnoreCase))
                    continue;

                if (mode == "safe")
                    continue;

                merged.Remove(same);
                replaced++;
            }

            merged.Add(row);
            added++;
        }

        var kept = merged.Count(item => item.Channel.Equals(channel, StringComparison.OrdinalIgnoreCase));
        return (merged, added, replaced, kept);
    }

    /// <summary>把合并结果写回内存表并落盘；失败时返回可直接返回的失败结果。</summary>
    private static bool Commit(IReadOnlyList<KeyBinding> merged, out CapabilityResult? failure)
    {
        KeyBindingStore.ReplaceAll(merged);
        if (KeyBindingStore.TrySave(out var problem))
        {
            failure = null;
            return true;
        }

        failure = CapabilityResult.Fail("KEY_SAVE_FAILED", "键位表写入失败：" + problem);
        return false;
    }

    // ---------------------------------------------------------------- 渲染

    private static List<KeyBinding> Sorted(List<KeyBinding> rows, string sort)
    {
        return sort switch
        {
            "name" => rows.OrderBy(item => KeyActions.NameOf(item.Action), StringComparer.OrdinalIgnoreCase)
                .ThenBy(item => item.Chord, StringComparer.OrdinalIgnoreCase)
                .ToList(),
            "risk" => rows.OrderBy(item => RiskRank(KeyActions.RiskOf(item.Action)))
                .ThenBy(item => item.Chord, StringComparer.OrdinalIgnoreCase)
                .ToList(),
            _ => rows.OrderBy(item => item.Action, StringComparer.OrdinalIgnoreCase)
                .ThenBy(item => item.Chord, StringComparer.OrdinalIgnoreCase)
                .ToList(),
        };
    }

    private static string Render(IReadOnlyList<KeyBinding> rows, string format, string channel)
    {
        switch (format)
        {
            case "json":
                {
                    var builder = new StringBuilder("{\"format\":\"sl-keys-v1\",\"channel\":");
                    builder.Append(Quote(channel))
                        .Append(",\"count\":").Append(rows.Count.ToString(CultureInfo.InvariantCulture))
                        .Append(",\"bindings\":[");
                    for (var index = 0; index < rows.Count; index++)
                    {
                        if (index > 0)
                            builder.Append(',');

                        var row = rows[index];
                        builder.Append("{\"chord\":").Append(Quote(row.Chord))
                            .Append(",\"action\":").Append(Quote(row.Action))
                            .Append(",\"name\":").Append(Quote(KeyActions.NameOf(row.Action)))
                            .Append(",\"risk\":").Append(Quote(KeyActions.RiskOf(row.Action)))
                            .Append(",\"channel\":").Append(Quote(row.Channel))
                            .Append(",\"enabled\":").Append(row.Enabled ? "true" : "false")
                            .Append(",\"source\":").Append(Quote(row.Source))
                            .Append('}');
                    }

                    builder.Append("]}");
                    return builder.ToString();
                }
            case "md":
                {
                    var builder = new StringBuilder();
                    builder.AppendLine("| 组合键 | 动作 | 名称 | 风险 | 通道 | 启用 |");
                    builder.AppendLine("| --- | --- | --- | --- | --- | --- |");
                    foreach (var row in rows)
                    {
                        builder.Append("| ").Append(row.Chord)
                            .Append(" | ").Append(row.Action)
                            .Append(" | ").Append(KeyActions.NameOf(row.Action))
                            .Append(" | ").Append(KeyActions.RiskOf(row.Action))
                            .Append(" | ").Append(row.Channel)
                            .Append(" | ").Append(row.Enabled ? "是" : "否")
                            .AppendLine(" |");
                    }

                    return builder.ToString().TrimEnd();
                }
            default:
                {
                    var builder = new StringBuilder();
                    foreach (var row in rows)
                    {
                        builder.Append(row.Chord).Append("  →  ").Append(row.Action)
                            .Append("（").Append(KeyActions.NameOf(row.Action)).Append("）  [")
                            .Append(row.Channel).Append(row.Enabled ? "" : "·停用")
                            .AppendLine("]");
                    }

                    return builder.ToString().TrimEnd();
                }
        }
    }

    private static string RenderLines(IReadOnlyList<string> lines, string format)
    {
        switch (format)
        {
            case "json":
                {
                    var builder = new StringBuilder("{\"count\":");
                    builder.Append(lines.Count.ToString(CultureInfo.InvariantCulture)).Append(",\"lines\":[");
                    for (var index = 0; index < lines.Count; index++)
                    {
                        if (index > 0)
                            builder.Append(',');
                        builder.Append(Quote(lines[index]));
                    }

                    builder.Append("]}");
                    return builder.ToString();
                }
            case "md":
                {
                    var builder = new StringBuilder();
                    foreach (var line in lines)
                        builder.Append("- ").AppendLine(line);
                    return builder.ToString().TrimEnd();
                }
            default:
                {
                    var builder = new StringBuilder();
                    for (var index = 0; index < lines.Count; index++)
                    {
                        builder.Append((index + 1).ToString(CultureInfo.InvariantCulture))
                            .Append(". ").AppendLine(lines[index]);
                    }

                    return builder.ToString().TrimEnd();
                }
        }
    }

    private static string Quote(string value)
    {
        var builder = new StringBuilder("\"");
        foreach (var ch in value)
        {
            switch (ch)
            {
                case '"':
                    builder.Append("\\\"");
                    break;
                case '\\':
                    builder.Append("\\\\");
                    break;
                case '\n':
                    builder.Append("\\n");
                    break;
                case '\r':
                    builder.Append("\\r");
                    break;
                case '\t':
                    builder.Append("\\t");
                    break;
                default:
                    if (ch < ' ')
                        builder.Append("\\u").Append(((int)ch).ToString("x4", CultureInfo.InvariantCulture));
                    else
                        builder.Append(ch);
                    break;
            }
        }

        return builder.Append('"').ToString();
    }

    private static bool Matches(KeyBinding row, string term)
        => row.Chord.Contains(term, StringComparison.OrdinalIgnoreCase)
           || row.Action.Contains(term, StringComparison.OrdinalIgnoreCase)
           || KeyActions.NameOf(row.Action).Contains(term, StringComparison.OrdinalIgnoreCase)
           || row.Channel.Contains(term, StringComparison.OrdinalIgnoreCase)
           || row.Source.Contains(term, StringComparison.OrdinalIgnoreCase);

    private static bool RiskAllowed(string risk, string filter) => filter switch
    {
        "safe" => risk == "safe",
        "confirm" => risk is "safe" or "confirm",
        "destructive" => risk != "unknown",
        _ => true,
    };

    private static int RiskRank(string risk) => risk switch
    {
        "destructive" => 3,
        "confirm" => 2,
        "safe" => 1,
        _ => 0,
    };
}
