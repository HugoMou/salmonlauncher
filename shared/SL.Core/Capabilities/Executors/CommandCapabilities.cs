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
using SL.Core.Logging;

namespace SL.Core.Capabilities.Executors;

/// <summary>
/// 命令与动作分发执行器：命令面板检索、执行、历史、收藏、别名、批量与体检。
///
/// 检索与执行都走真实基础设施：先 <see cref="CapabilityBootstrap.EnsureLoaded"/> 拿到
/// <see cref="CapabilityRegistry.Shared"/>，执行统一走 <see cref="DispatchPipeline.Shared"/>，
/// 因此界面、命令行与这里看到的永远是同一份能力清单和同一套校验。
/// dry-run 时把 dryRun=true 继续传给管线，绝不私自分派或绕过。
/// </summary>
public sealed class CommandCapabilities : IExecutor
{
    private const string GroupName = "commands";

    /// <inheritdoc />
    public string Group => GroupName;

    /// <inheritdoc />
    public IEnumerable<CapabilityDescriptor> Describe()
    {
        yield return Make(
            "cmd.paletteSearch", "命令面板检索",
            "在已注册能力里按分组、风险、排序与数量上限检索，供命令面板直接展示。",
            CapabilityRisk.Safe,
            Choice("group", CommandState.Groups, "all", "能力分组过滤"),
            Choice("risk", CommandState.Risks, "all", "风险过滤（不超过该档位）"),
            Choice("sort", CommandState.Sorts, "id", "排序维度"),
            Choice("limit", CommandState.Limits, "50", "返回数量上限"),
            Choice("format", CommandState.Formats, "txt", "输出格式"));

        yield return Make(
            "cmd.paletteExecute", "命令面板执行",
            "解析别名后通过调度管线执行一个能力；破坏性能力需 mode=force，dry-run 会原样传给管线。",
            CapabilityRisk.Destructive,
            Choice("group", CommandState.Groups, "all", "只允许该分组的能力"),
            Choice("risk", CommandState.Risks, "all", "允许的最高风险档位"),
            Choice("mode", CommandState.Modes, "safe", "safe 拦住破坏性能力，force 放行"),
            Choice("format", CommandState.Formats, "txt", "输出格式"),
            Flag("recordHistory", "把这次执行写入命令历史"));

        yield return Make(
            "cmd.describe", "说明能力",
            "说明单个能力的参数、变体与示例；不指定 id 时给出分组概览。",
            CapabilityRisk.Safe,
            Choice("group", CommandState.Groups, "all", "分组过滤（概览时生效）"),
            Choice("detail", CommandState.Details, "normal", "输出详细度"),
            Choice("format", CommandState.Formats, "txt", "输出格式"),
            Flag("includeParams", "列出参数轴"),
            Flag("includeVariants", "列出变体数"));

        yield return Make(
            "cmd.listByGroup", "按分组列出能力",
            "列出指定分组下的能力清单，可排序、限量并附带变体数。",
            CapabilityRisk.Safe,
            Choice("group", CommandState.Groups, "all", "能力分组"),
            Choice("format", CommandState.Formats, "txt", "输出格式"),
            Choice("sort", CommandState.Sorts, "id", "排序维度"),
            Choice("limit", CommandState.Limits, "50", "返回数量上限"),
            Flag("includeCount", "附带每个能力的变体数"));

        yield return Make(
            "cmd.listByRisk", "按风险列出能力",
            "按风险等级精确列出能力：safe / confirm / destructive 或 all。",
            CapabilityRisk.Safe,
            Choice("risk", CommandState.Risks, "safe", "风险等级（all 表示全部）"),
            Choice("format", CommandState.Formats, "txt", "输出格式"),
            Choice("sort", CommandState.Sorts, "id", "排序维度"),
            Choice("limit", CommandState.Limits, "50", "返回数量上限"),
            Flag("withVariants", "附带每个能力的变体数"));

        yield return Make(
            "cmd.history", "命令历史",
            "查看最近执行过的命令记录，可只看成功项、按能力去重并限量。",
            CapabilityRisk.Safe,
            Choice("format", CommandState.Formats, "txt", "输出格式"),
            Choice("sort", CommandState.Sorts, "id", "排序维度（risk 按目标能力风险）"),
            Choice("limit", CommandState.Limits, "50", "返回数量上限"),
            Flag("includeFailed", "连失败的执行一起列出"),
            Flag("deduplicate", "同一能力只保留最近一次"));

        yield return Make(
            "cmd.favorite", "收藏 / 取消收藏能力",
            "把能力按作用域加进收藏夹或移出；可选择先把别名展开成真实 id。",
            CapabilityRisk.Safe,
            Choice("scope", CommandState.Scopes, "global", "收藏夹作用域"),
            Choice("mode", CommandState.FavoriteModes, "add", "add 或 remove"),
            Choice("format", CommandState.Formats, "txt", "输出格式"),
            Flag("expandAliases", "收藏时把别名展开成真实能力 id"),
            Flag("recordHistory", "把这次收藏动作写入命令历史"));

        yield return Make(
            "cmd.recent", "最近使用",
            "按能力去重列出最近使用过的能力，附带使用次数与最近时间。",
            CapabilityRisk.Safe,
            Choice("format", CommandState.Formats, "txt", "输出格式"),
            Choice("sort", CommandState.Sorts, "id", "排序维度（risk 按目标能力风险）"),
            Choice("limit", CommandState.Limits, "50", "返回数量上限"),
            Flag("includeFailed", "连失败的使用一起统计"),
            Flag("includeDryRun", "把演练执行也算进使用记录"));

        yield return Make(
            "cmd.dryRun", "演练执行",
            "以 dryRun=true 调调度管线，只报会不会成功、会改什么，绝不落盘。",
            CapabilityRisk.Safe,
            Choice("mode", CommandState.Modes, "safe", "safe 拦住破坏性能力，force 放行"),
            Choice("risk", CommandState.Risks, "all", "允许的最高风险档位"),
            Choice("format", CommandState.Formats, "txt", "输出格式"),
            Flag("resolveAlias", "先把别名展开成真实能力 id"),
            Flag("verbose", "附带分组、变体数与默认参数"));

        yield return Make(
            "cmd.batch", "批量执行",
            "用逗号分隔的能力 id 依次调调度管线；可按风险跳过、遇错继续或中止。",
            CapabilityRisk.Destructive,
            Choice("mode", CommandState.Modes, "safe", "safe 跳过破坏性能力，force 放行"),
            Choice("risk", CommandState.Risks, "all", "允许的最高风险档位"),
            Choice("format", CommandState.Formats, "txt", "输出格式"),
            Flag("continueOnError", "某一条失败后继续执行后面的"),
            Flag("recordHistory", "把每条执行写入命令历史"));

        yield return Make(
            "cmd.alias", "登记命令别名",
            "把短名字指向一个已注册能力；safe 下同名别名已存在会被拒绝。",
            CapabilityRisk.Confirm,
            Choice("scope", CommandState.Scopes, "global", "别名归属作用域（仅作标注与筛选）"),
            Choice("mode", CommandState.Modes, "safe", "safe 不覆盖，force 覆盖同名别名"),
            Choice("format", CommandState.Formats, "txt", "输出格式"),
            Flag("expandChain", "先把目标里的别名链展开成真实 id"),
            Flag("recordHistory", "把这次登记写入命令历史"));

        yield return Make(
            "cmd.aliasList", "列出命令别名",
            "列出内置与自定义别名，可校验目标是否仍然注册、是否包含内置项。",
            CapabilityRisk.Safe,
            Choice("format", CommandState.Formats, "txt", "输出格式"),
            Choice("sort", CommandState.Sorts, "id", "排序维度（risk 按目标能力风险）"),
            Choice("limit", CommandState.Limits, "50", "返回数量上限"),
            Flag("includeBuiltin", "连内置别名一起列出"),
            Flag("checkTargets", "校验每个别名的目标是否仍然注册"));

        yield return Make(
            "cmd.aliasRemove", "删除命令别名",
            "删除一个别名；可连带清掉指向同一目标的别名与相关收藏。",
            CapabilityRisk.Confirm,
            Choice("scope", CommandState.Scopes, "global", "收藏清理所在作用域"),
            Choice("mode", CommandState.Modes, "safe", "safe 不允许删内置别名"),
            Choice("format", CommandState.Formats, "txt", "输出格式"),
            Flag("cascade", "连带删除指向同一目标的其它别名"),
            Flag("cleanFavorites", "同时把该能力移出收藏夹"));

        yield return Make(
            "cmd.exportIndex", "导出能力索引",
            "把当前注册表里的能力清单导出成文件，默认写到 commands/index.<ext>。",
            CapabilityRisk.Safe,
            Choice("format", CommandState.Formats, "json", "导出格式"),
            Choice("group", CommandState.Groups, "all", "分组过滤"),
            Choice("sort", CommandState.Sorts, "id", "导出顺序"),
            Flag("includeVariants", "导出变体数"),
            Flag("includeParams", "导出参数轴"));

        yield return Make(
            "cmd.doctor", "命令与注册表体检",
            "体检注册表结构：变体越界、参数轴不足、id 命名与描述缺失；fix 时重建键位默认表。",
            CapabilityRisk.Safe,
            Choice("group", CommandState.Groups, "all", "体检范围"),
            Choice("level", CommandState.Levels, "strict", "体检级别"),
            Choice("format", CommandState.Formats, "txt", "输出格式"),
            Flag("fix", "顺带重建键位默认表并补种内置别名"),
            Flag("verbose", "逐个能力列出参数轴与变体数"));
    }

    /// <inheritdoc />
    public async Task<CapabilityResult> ExecuteAsync(CapabilityContext context)
    {
        try
        {
            switch (context.CapabilityId.ToLowerInvariant())
            {
                case "cmd.palettesearch":
                    return PaletteSearch(context);
                case "cmd.paletteexecute":
                    return await PaletteExecuteAsync(context).ConfigureAwait(false);
                case "cmd.describe":
                    return DescribeTarget(context);
                case "cmd.listbygroup":
                    return ListByGroup(context);
                case "cmd.listbyrisk":
                    return ListByRisk(context);
                case "cmd.history":
                    return History(context);
                case "cmd.favorite":
                    return Favorite(context);
                case "cmd.recent":
                    return Recent(context);
                case "cmd.dryrun":
                    return await DryRunAsync(context).ConfigureAwait(false);
                case "cmd.batch":
                    return await BatchAsync(context).ConfigureAwait(false);
                case "cmd.alias":
                    return RegisterAlias(context);
                case "cmd.aliaslist":
                    return AliasList(context);
                case "cmd.aliasremove":
                    return AliasRemove(context);
                case "cmd.exportindex":
                    return ExportIndex(context);
                case "cmd.doctor":
                    return Doctor(context);
                default:
                    return CapabilityResult.Fail("CAP_UNSUPPORTED", "未实现：" + context.CapabilityId);
            }
        }
        catch (Exception ex)
        {
            AppLog.Error("Commands", ex);
            return CapabilityResult.Fail("CMD_EXCEPTION", "命令执行失败：" + ex.Message);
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

    private static CapabilityRegistry Registry()
    {
        CapabilityBootstrap.EnsureLoaded();
        return CapabilityRegistry.Shared;
    }

    private static string GroupFilter(CapabilityContext context)
    {
        var group = context.Get("group", "all").Trim().ToLowerInvariant();
        return SettingsGuard.InOptions(group, CommandState.Groups) ? group : "all";
    }

    private static string RiskFilter(CapabilityContext context, string fallback = "all")
    {
        var risk = context.Get("risk", fallback).Trim().ToLowerInvariant();
        return SettingsGuard.InOptions(risk, CommandState.Risks) ? risk : fallback;
    }

    private static string FormatOf(CapabilityContext context, string fallback = "txt")
    {
        var format = context.Get("format", fallback).Trim().ToLowerInvariant();
        return SettingsGuard.InOptions(format, CommandState.Formats) ? format : fallback;
    }

    private static string SortOf(CapabilityContext context)
    {
        var sort = context.Get("sort", "id").Trim().ToLowerInvariant();
        return SettingsGuard.InOptions(sort, CommandState.Sorts) ? sort : "id";
    }

    private static string ModeOf(CapabilityContext context)
        => context.Get("mode", "safe").Trim().ToLowerInvariant() == "force" ? "force" : "safe";

    private static string ScopeOf(CapabilityContext context)
    {
        var scope = context.Get("scope", "global").Trim().ToLowerInvariant();
        return SettingsGuard.InOptions(scope, CommandState.Scopes) ? scope : "global";
    }

    private static int LimitOf(CapabilityContext context)
    {
        var limit = context.GetInt("limit", 50);
        if (limit <= 0)
            return 20;
        return limit > 200 ? 200 : limit;
    }

    private static bool GroupMatches(CapabilityDescriptor descriptor, string group)
        => group == "all" || descriptor.Group.Equals(group, StringComparison.OrdinalIgnoreCase);

    private static bool Matches(CapabilityDescriptor descriptor, string query)
        => descriptor.Id.Contains(query, StringComparison.OrdinalIgnoreCase)
           || descriptor.Name.Contains(query, StringComparison.OrdinalIgnoreCase)
           || descriptor.Description.Contains(query, StringComparison.OrdinalIgnoreCase)
           || descriptor.Group.Contains(query, StringComparison.OrdinalIgnoreCase);

    private static Dictionary<string, string> ParseParams(string raw)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var pair in raw.Split(new[] { ';', '\n' }, StringSplitOptions.RemoveEmptyEntries))
        {
            var index = pair.IndexOf('=');
            if (index <= 0)
                continue;

            var key = pair[..index].Trim();
            if (key.Length == 0)
                continue;

            result[key] = pair[(index + 1)..].Trim();
        }

        return result;
    }

    // ---------------------------------------------------------------- 检索 / 执行

    private static CapabilityResult PaletteSearch(CapabilityContext context)
    {
        var registry = Registry();
        var group = GroupFilter(context);
        var risk = RiskFilter(context);
        var format = FormatOf(context);
        var query = context.Get("query").Trim();

        var rows = registry.All
            .Where(descriptor => GroupMatches(descriptor, group))
            .Where(descriptor => CommandState.RiskAllowed(descriptor.Risk, risk))
            .Where(descriptor => query.Length == 0 || Matches(descriptor, query))
            .ToList();

        var total = rows.Count;
        rows = CommandText.Sort(rows, SortOf(context)).Take(LimitOf(context)).ToList();
        var text = CommandText.RenderCapabilities(rows, format, true, false);

        return CapabilityResult.Success(
            "命令面板检索：分组 " + group + " / 风险 " + risk + " / 关键词“" + query + "”共命中 " +
            total.ToString(CultureInfo.InvariantCulture) + " 个能力，显示 " +
            rows.Count.ToString(CultureInfo.InvariantCulture) + " 个" + Environment.NewLine + text);
    }

    private static async Task<CapabilityResult> PaletteExecuteAsync(CapabilityContext context)
    {
        var registry = Registry();
        var group = GroupFilter(context);
        var risk = RiskFilter(context);
        var mode = ModeOf(context);
        var format = FormatOf(context);
        var recordHistory = context.GetBool("recordHistory", true);
        var rawId = context.Get("id").Trim();

        if (rawId.Length == 0)
            return CapabilityResult.Fail("CMD_NO_TARGET", "缺少 id 参数（能力 id 或别名）");

        var (targetId, viaAlias) = CommandState.Resolve(rawId);
        var descriptor = registry.Find(targetId);
        if (descriptor is null)
        {
            return CapabilityResult.Fail("CMD_UNKNOWN_TARGET",
                "未知能力：" + rawId + (viaAlias ? "（别名解析为 " + targetId + "）" : ""));
        }

        if (!GroupMatches(descriptor, group))
        {
            return CapabilityResult.Fail("CMD_GROUP_BLOCKED",
                "能力 " + descriptor.Id + " 属于分组 " + descriptor.Group + "，不在允许分组 " + group + " 内");
        }

        if (!CommandState.RiskAllowed(descriptor.Risk, risk))
        {
            return CapabilityResult.Fail("CMD_RISK_BLOCKED",
                "能力 " + descriptor.Id + " 的风险为 " + CommandState.RiskName(descriptor.Risk) + "，超出允许档位 " + risk);
        }

        if (mode == "safe" && descriptor.Risk == CapabilityRisk.Destructive)
        {
            return CapabilityResult.Fail("CMD_CONFIRM_REQUIRED",
                "能力 " + descriptor.Id + " 是破坏性操作，确认后请用 mode=force 再执行");
        }

        var arguments = ParseParams(context.Get("params"));
        var inner = await DispatchPipeline.Shared
            .InvokeAsync(targetId, arguments, context.DryRun, context.Cancellation)
            .ConfigureAwait(false);

        if (recordHistory)
        {
            CommandState.Record(new CommandHistoryEntry(
                targetId, context.Get("params"), inner.Ok, inner.Code, DateTimeOffset.Now));
        }

        var lines = new List<string>
        {
            "能力：" + descriptor.Id + "（" + descriptor.Name + "）",
            "分组 / 风险：" + descriptor.Group + " / " + CommandState.RiskName(descriptor.Risk),
            "别名：" + (viaAlias ? rawId + " → " + targetId : "（无）"),
            "姿态：" + mode + (context.DryRun ? " / 演练" : ""),
            "结果码：" + inner.Code,
            "消息：" + inner.Message,
        };

        if (inner.ChangedPaths.Count > 0)
            lines.Add("变更文件：" + string.Join(" / ", inner.ChangedPaths));
        if (!string.IsNullOrEmpty(inner.UndoToken))
            lines.Add("撤销令牌：" + inner.UndoToken);

        var text = "命令面板执行" + Environment.NewLine + CommandText.RenderLines(lines, format);

        if (!inner.Ok)
            return CapabilityResult.Fail(inner.Code, text);

        return context.DryRun
            ? CapabilityResult.Planned(text)
            : CapabilityResult.Success(text, inner.ChangedPaths, inner.UndoToken);
    }

    private static async Task<CapabilityResult> DryRunAsync(CapabilityContext context)
    {
        var registry = Registry();
        var mode = ModeOf(context);
        var risk = RiskFilter(context);
        var format = FormatOf(context);
        var resolveAlias = context.GetBool("resolveAlias", true);
        var verbose = context.GetBool("verbose", false);
        var rawId = context.Get("id").Trim();

        if (rawId.Length == 0)
            return CapabilityResult.Fail("CMD_NO_TARGET", "缺少 id 参数（能力 id 或别名）");

        var resolved = CommandState.Resolve(rawId);
        var targetId = resolveAlias ? resolved.Target : rawId;
        var descriptor = registry.Find(targetId);
        if (descriptor is null)
            return CapabilityResult.Fail("CMD_UNKNOWN_TARGET", "未知能力：" + rawId);

        if (!CommandState.RiskAllowed(descriptor.Risk, risk))
        {
            return CapabilityResult.Fail("CMD_RISK_BLOCKED",
                "能力 " + descriptor.Id + " 的风险为 " + CommandState.RiskName(descriptor.Risk) + "，超出允许档位 " + risk);
        }

        if (mode == "safe" && descriptor.Risk == CapabilityRisk.Destructive)
        {
            return CapabilityResult.Fail("CMD_CONFIRM_REQUIRED",
                "能力 " + descriptor.Id + " 是破坏性操作，演练也需 mode=force");
        }

        var arguments = ParseParams(context.Get("params"));
        var inner = await DispatchPipeline.Shared
            .InvokeAsync(targetId, arguments, true, context.Cancellation)
            .ConfigureAwait(false);

        CommandState.Record(new CommandHistoryEntry(
            targetId, context.Get("params"), inner.Ok, inner.Code, DateTimeOffset.Now));

        var lines = new List<string>
        {
            "演练能力：" + targetId + "（" + descriptor.Name + "）",
            "风险：" + CommandState.RiskName(descriptor.Risk) + "／分组：" + descriptor.Group,
            "结果码：" + inner.Code,
            "预判：" + (inner.Ok ? "可执行" : "会失败"),
            "消息：" + inner.Message,
        };

        if (verbose)
        {
            lines.Add("变体数：" + descriptor.VariantCount().ToString(CultureInfo.InvariantCulture));
            lines.Add("参数：" + (descriptor.Params.Count == 0
                ? "（无）"
                : string.Join(", ", descriptor.Params.Select(parameter => parameter.Name + "=" + parameter.DefaultValue))));
        }

        if (inner.ChangedPaths.Count > 0)
            lines.Add("将影响：" + string.Join(" / ", inner.ChangedPaths));

        return CapabilityResult.Planned(
            "演练完成（未执行任何写操作）" + Environment.NewLine + CommandText.RenderLines(lines, format));
    }

    private static async Task<CapabilityResult> BatchAsync(CapabilityContext context)
    {
        var registry = Registry();
        var mode = ModeOf(context);
        var risk = RiskFilter(context);
        var format = FormatOf(context);
        var continueOnError = context.GetBool("continueOnError", true);
        var recordHistory = context.GetBool("recordHistory", true);
        var arguments = ParseParams(context.Get("params"));
        var rawIds = context.Get("ids").Trim();

        if (rawIds.Length == 0)
            return CapabilityResult.Fail("CMD_NO_TARGETS", "缺少 ids 参数（逗号分隔的能力 id 或别名）");

        var ids = rawIds.Split(new[] { ',', ';', '\n', ' ' }, StringSplitOptions.RemoveEmptyEntries);
        var lines = new List<string>();
        var succeeded = 0;
        var failed = 0;
        var skipped = 0;

        foreach (var raw in ids)
        {
            var (targetId, viaAlias) = CommandState.Resolve(raw.Trim());
            var descriptor = registry.Find(targetId);
            if (descriptor is null)
            {
                failed++;
                lines.Add("[未找到] " + raw.Trim());
                if (!continueOnError)
                    break;
                continue;
            }

            if (!CommandState.RiskAllowed(descriptor.Risk, risk))
            {
                skipped++;
                lines.Add("[跳过·风险] " + targetId + "（" + CommandState.RiskName(descriptor.Risk) + "）");
                continue;
            }

            if (mode == "safe" && descriptor.Risk == CapabilityRisk.Destructive)
            {
                skipped++;
                lines.Add("[跳过·需 force] " + targetId);
                continue;
            }

            var inner = await DispatchPipeline.Shared
                .InvokeAsync(targetId, arguments, context.DryRun, context.Cancellation)
                .ConfigureAwait(false);

            if (recordHistory)
            {
                CommandState.Record(new CommandHistoryEntry(
                    targetId, context.Get("params"), inner.Ok, inner.Code, DateTimeOffset.Now));
            }

            if (inner.Ok)
            {
                succeeded++;
                lines.Add("[成功] " + targetId + (viaAlias ? "（别名）" : "") + "：" + inner.Message);
            }
            else
            {
                failed++;
                lines.Add("[失败] " + targetId + "：" + inner.Code + " " + inner.Message);
                if (!continueOnError)
                    break;
            }
        }

        var summary = "批量执行：成功 " + succeeded.ToString(CultureInfo.InvariantCulture) +
                      " / 失败 " + failed.ToString(CultureInfo.InvariantCulture) +
                      " / 跳过 " + skipped.ToString(CultureInfo.InvariantCulture) +
                      "（共 " + ids.Length.ToString(CultureInfo.InvariantCulture) + " 项）";
        var text = summary + Environment.NewLine + CommandText.RenderLines(lines, format);

        if (context.DryRun)
            return CapabilityResult.Planned(text);

        return failed == 0 && skipped == 0
            ? CapabilityResult.Success(text)
            : CapabilityResult.Fail("CMD_BATCH_PARTIAL", text);
    }

    // ---------------------------------------------------------------- 清单 / 历史 / 收藏

    private static CapabilityResult DescribeTarget(CapabilityContext context)
    {
        var registry = Registry();
        var group = GroupFilter(context);
        var format = FormatOf(context);
        var detail = context.Get("detail", "normal").Trim().ToLowerInvariant();
        if (!SettingsGuard.InOptions(detail, CommandState.Details))
            return SettingsGuard.BadArg("detail", detail, CommandState.Details);

        var includeParams = context.GetBool("includeParams", true);
        var includeVariants = context.GetBool("includeVariants", true);
        var raw = context.Get("id").Trim();

        if (raw.Length == 0)
        {
            var rows = registry.All.Where(descriptor => GroupMatches(descriptor, group)).ToList();
            var lines = new List<string>
            {
                "能力总数：" + rows.Count.ToString(CultureInfo.InvariantCulture),
                "执行器数量：" + registry.ExecutorCount.ToString(CultureInfo.InvariantCulture),
                "功能点总数：" + registry.VariantTotal().ToString(CultureInfo.InvariantCulture),
            };

            foreach (var bucket in rows
                         .GroupBy(descriptor => descriptor.Group, StringComparer.OrdinalIgnoreCase)
                         .OrderBy(bucket => bucket.Key, StringComparer.OrdinalIgnoreCase))
            {
                lines.Add("· " + bucket.Key + "：" + bucket.Count().ToString(CultureInfo.InvariantCulture) +
                          " 个能力 / " + bucket.Sum(descriptor => descriptor.VariantCount()).ToString(CultureInfo.InvariantCulture) +
                          " 个功能点");
            }

            return CapabilityResult.Success(
                "能力概览（分组 " + group + "）" + Environment.NewLine + CommandText.RenderLines(lines, format));
        }

        var (targetId, viaAlias) = CommandState.Resolve(raw);
        var descriptor = registry.Find(targetId);
        if (descriptor is null)
        {
            return CapabilityResult.Fail("CMD_UNKNOWN_TARGET",
                "未知能力：" + raw + (viaAlias ? "（别名解析为 " + targetId + "）" : ""));
        }

        var report = new List<string>
        {
            "能力：" + descriptor.Id,
            "名称：" + descriptor.Name,
            "分组：" + descriptor.Group,
            "风险：" + CommandState.RiskName(descriptor.Risk),
            "说明：" + descriptor.Description,
        };

        if (viaAlias)
            report.Add("别名：" + raw + " → " + descriptor.Id);
        if (includeVariants)
        {
            var axes = descriptor.Params.Count(parameter => parameter.EnumerableValues().Count > 1);
            report.Add("变体：" + descriptor.VariantCount().ToString(CultureInfo.InvariantCulture) +
                       " 个（可穷举轴 " + axes.ToString(CultureInfo.InvariantCulture) + " 个）");
        }

        if (detail == "brief" || !includeParams)
        {
            report.Add("参数：" + descriptor.Params.Count.ToString(CultureInfo.InvariantCulture) + " 个");
        }
        else if (detail == "normal")
        {
            report.Add("参数：" + (descriptor.Params.Count == 0
                ? "（无）"
                : string.Join(", ", descriptor.Params.Select(parameter => parameter.Name))));
        }
        else
        {
            foreach (var parameter in descriptor.Params)
            {
                var options = parameter.EnumerableValues();
                report.Add("参数 " + parameter.Name + " · " + parameter.Kind.ToString().ToLowerInvariant() +
                           " · 默认 " + (parameter.DefaultValue.Length == 0 ? "（空）" : parameter.DefaultValue) +
                           (options.Count > 0 ? " · 可选 " + string.Join("/", options) : "") +
                           " · " + parameter.Description);
            }

            report.Add("示例：cmd.paletteExecute id=" + descriptor.Id + " mode=force");
        }

        return CapabilityResult.Success("能力说明" + Environment.NewLine + CommandText.RenderLines(report, format));
    }

    private static CapabilityResult ListByGroup(CapabilityContext context)
    {
        var registry = Registry();
        var group = GroupFilter(context);
        var format = FormatOf(context);
        var includeCount = context.GetBool("includeCount", true);

        var rows = registry.All.Where(descriptor => GroupMatches(descriptor, group)).ToList();
        var total = rows.Count;
        rows = CommandText.Sort(rows, SortOf(context)).Take(LimitOf(context)).ToList();
        var text = CommandText.RenderCapabilities(rows, format, includeCount, false);

        return CapabilityResult.Success(
            "分组 " + group + " 下共 " + total.ToString(CultureInfo.InvariantCulture) + " 个能力，显示 " +
            rows.Count.ToString(CultureInfo.InvariantCulture) + " 个" + Environment.NewLine + text);
    }

    private static CapabilityResult ListByRisk(CapabilityContext context)
    {
        var registry = Registry();
        var risk = RiskFilter(context, "safe");
        var format = FormatOf(context);
        var withVariants = context.GetBool("withVariants", true);

        var rows = registry.All.Where(descriptor => CommandState.RiskMatches(descriptor.Risk, risk)).ToList();
        var total = rows.Count;
        rows = CommandText.Sort(rows, SortOf(context)).Take(LimitOf(context)).ToList();
        var text = CommandText.RenderCapabilities(rows, format, withVariants, false);

        return CapabilityResult.Success(
            "风险档位 " + risk + " 共 " + total.ToString(CultureInfo.InvariantCulture) + " 个能力，显示 " +
            rows.Count.ToString(CultureInfo.InvariantCulture) + " 个" + Environment.NewLine + text);
    }

    private static CapabilityResult History(CapabilityContext context)
    {
        var registry = Registry();
        var format = FormatOf(context);
        var limit = LimitOf(context);
        var includeFailed = context.GetBool("includeFailed", true);
        var deduplicate = context.GetBool("deduplicate", false);
        var sort = SortOf(context);

        var entries = CommandState.HistorySnapshot()
            .Where(entry => includeFailed || entry.Ok)
            .ToList();

        if (deduplicate)
        {
            entries = entries
                .GroupBy(entry => entry.CapabilityId, StringComparer.OrdinalIgnoreCase)
                .Select(group => group.OrderByDescending(entry => entry.At).First())
                .ToList();
        }

        entries = sort switch
        {
            "name" => entries.OrderBy(entry => registry.Find(entry.CapabilityId)?.Name ?? entry.CapabilityId, StringComparer.OrdinalIgnoreCase).ToList(),
            "risk" => entries.OrderBy(entry => CommandText.Rank(registry.Find(entry.CapabilityId)?.Risk ?? CapabilityRisk.Safe)).ToList(),
            _ => entries.OrderBy(entry => entry.CapabilityId, StringComparer.OrdinalIgnoreCase).ToList(),
        };

        var total = entries.Count;
        entries = entries.Take(limit).ToList();

        var lines = new List<string>();
        foreach (var entry in entries)
        {
            lines.Add(entry.At.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) + " · " +
                      entry.CapabilityId + " · " + entry.Code + (entry.Ok ? " / OK" : " / 失败") +
                      (entry.Arguments.Length > 0 ? " · 参数 " + entry.Arguments : ""));
        }

        var summary = "命令历史：共 " + total.ToString(CultureInfo.InvariantCulture) + " 条，显示 " +
                      lines.Count.ToString(CultureInfo.InvariantCulture) + " 条（上限 " + limit.ToString(CultureInfo.InvariantCulture) + "）";

        return lines.Count == 0
            ? CapabilityResult.Success(summary + "；还没有执行记录")
            : CapabilityResult.Success(summary + Environment.NewLine + CommandText.RenderLines(lines, format));
    }

    private static CapabilityResult Favorite(CapabilityContext context)
    {
        var scope = ScopeOf(context);
        var mode = context.Get("mode", "add").Trim().ToLowerInvariant();
        if (!SettingsGuard.InOptions(mode, CommandState.FavoriteModes))
            return SettingsGuard.BadArg("mode", mode, CommandState.FavoriteModes);

        var format = FormatOf(context);
        var expandAliases = context.GetBool("expandAliases", true);
        var recordHistory = context.GetBool("recordHistory", false);
        var raw = context.Get("id").Trim();

        if (raw.Length == 0)
            return CapabilityResult.Fail("CMD_NO_TARGET", "缺少 id 参数（能力 id 或别名）");

        var (targetId, viaAlias) = CommandState.Resolve(raw);
        var id = expandAliases ? targetId : raw;
        var changed = mode == "add"
            ? CommandState.AddFavorite(scope, id)
            : CommandState.RemoveFavorite(scope, id);

        if (recordHistory)
        {
            CommandState.Record(new CommandHistoryEntry(
                "cmd.favorite", raw, changed, changed ? "OK" : "CMD_NO_CHANGE", DateTimeOffset.Now));
        }

        var lines = new List<string>
        {
            "作用域：" + scope,
            "收藏项：" + id,
            "别名展开：" + (viaAlias ? raw + " → " + targetId : "（无）"),
            "操作：" + mode,
            "结果：" + (changed ? "已变更" : "无变化（已存在或不在收藏夹）"),
            "该作用域的收藏数：" + CommandState.FavoritesSnapshot(scope).Count.ToString(CultureInfo.InvariantCulture),
        };

        return CapabilityResult.Success("收藏夹已更新" + Environment.NewLine + CommandText.RenderLines(lines, format));
    }

    private static CapabilityResult Recent(CapabilityContext context)
    {
        var registry = Registry();
        var format = FormatOf(context);
        var includeFailed = context.GetBool("includeFailed", true);
        var includeDryRun = context.GetBool("includeDryRun", false);
        var sort = SortOf(context);
        var limit = LimitOf(context);

        var rows = CommandState.HistorySnapshot()
            .Where(entry => includeFailed || entry.Ok)
            .Where(entry => includeDryRun || !entry.Code.Equals("DRY_RUN", StringComparison.OrdinalIgnoreCase))
            .GroupBy(entry => entry.CapabilityId, StringComparer.OrdinalIgnoreCase)
            .Select(group => (
                Id: group.Key,
                Count: group.Count(),
                Last: group.Max(entry => entry.At),
                Ok: group.Max(entry => entry.Ok)))
            .ToList();

        rows = sort switch
        {
            "count" => rows.OrderByDescending(row => row.Count).ThenBy(row => row.Id, StringComparer.OrdinalIgnoreCase).ToList(),
            "name" => rows.OrderBy(row => registry.Find(row.Id)?.Name ?? row.Id, StringComparer.OrdinalIgnoreCase).ToList(),
            "risk" => rows.OrderBy(row => CommandText.Rank(registry.Find(row.Id)?.Risk ?? CapabilityRisk.Safe)).ToList(),
            _ => rows.OrderByDescending(row => row.Last).ToList(),
        };

        var total = rows.Count;
        rows = rows.Take(limit).ToList();

        var lines = new List<string>();
        foreach (var row in rows)
        {
            lines.Add(row.Id + " · 使用 " + row.Count.ToString(CultureInfo.InvariantCulture) + " 次 · 最近 " +
                      row.Last.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) +
                      (row.Ok ? "" : " · 最近一次失败"));
        }

        var summary = "最近使用：共 " + total.ToString(CultureInfo.InvariantCulture) + " 个能力，显示 " +
                      rows.Count.ToString(CultureInfo.InvariantCulture) + " 个";

        return lines.Count == 0
            ? CapabilityResult.Success(summary + "；还没有使用记录")
            : CapabilityResult.Success(summary + Environment.NewLine + CommandText.RenderLines(lines, format));
    }

    // ---------------------------------------------------------------- 别名

    private static CapabilityResult RegisterAlias(CapabilityContext context)
    {
        var registry = Registry();
        var scope = ScopeOf(context);
        var mode = ModeOf(context);
        var format = FormatOf(context);
        var expandChain = context.GetBool("expandChain", true);
        var recordHistory = context.GetBool("recordHistory", false);
        var name = context.Get("name").Trim().ToLowerInvariant();
        var rawTarget = context.Get("id").Trim();

        if (!CommandState.IsAliasName(name))
        {
            return CapabilityResult.Fail("CMD_BAD_ALIAS",
                "别名不合法：" + name + "（2~32 位，字母数字开头，可含 . _ -）");
        }

        var (targetId, viaAlias) = expandChain ? CommandState.Resolve(rawTarget) : (rawTarget, false);
        var descriptor = registry.Find(targetId);
        if (descriptor is null)
            return CapabilityResult.Fail("CMD_UNKNOWN_TARGET", "未知能力：" + rawTarget);

        var existing = CommandState.FindAlias(name);
        if (existing is not null && mode == "safe")
        {
            return CapabilityResult.Fail("CMD_ALIAS_EXISTS",
                "别名 " + name + " 已存在（→ " + existing.Target + "），如需覆盖请用 mode=force");
        }

        var (added, replaced) = CommandState.AddAlias(name, targetId, scope, mode == "force");
        var lines = new List<string>
        {
            "别名：" + name,
            "目标：" + targetId + "（" + descriptor.Name + "）",
            "作用域：" + scope,
            "展开链：" + (viaAlias ? "是（" + rawTarget + " → " + targetId + "）" : "否"),
            "结果：" + (added ? "已新增" : replaced ? "已覆盖" : "未变更"),
            "别名总数：" + CommandState.AliasSnapshot().Count.ToString(CultureInfo.InvariantCulture),
        };

        if (recordHistory)
        {
            CommandState.Record(new CommandHistoryEntry(
                "cmd.alias", name + "=" + targetId, added || replaced, "OK", DateTimeOffset.Now));
        }

        if (!added && !replaced)
            return CapabilityResult.Fail("CMD_NO_CHANGE", "别名未变更" + Environment.NewLine + CommandText.RenderLines(lines, format));

        return CapabilityResult.Success("别名已登记" + Environment.NewLine + CommandText.RenderLines(lines, format));
    }

    private static CapabilityResult AliasList(CapabilityContext context)
    {
        var registry = Registry();
        var format = FormatOf(context);
        var sort = SortOf(context);
        var limit = LimitOf(context);
        var includeBuiltin = context.GetBool("includeBuiltin", true);
        var checkTargets = context.GetBool("checkTargets", true);

        var rows = CommandState.AliasSnapshot()
            .Where(alias => includeBuiltin || !alias.Source.Equals("builtin", StringComparison.OrdinalIgnoreCase))
            .ToList();

        rows = sort switch
        {
            "name" => rows.OrderBy(alias => alias.Name, StringComparer.OrdinalIgnoreCase).ToList(),
            "risk" => rows.OrderBy(alias => CommandText.Rank(registry.Find(alias.Target)?.Risk ?? CapabilityRisk.Safe)).ToList(),
            _ => rows.OrderBy(alias => alias.Source, StringComparer.OrdinalIgnoreCase)
                .ThenBy(alias => alias.Name, StringComparer.OrdinalIgnoreCase)
                .ToList(),
        };

        rows = rows.Take(limit).ToList();

        var lines = new List<string>();
        var missing = 0;
        foreach (var alias in rows)
        {
            var descriptor = registry.Find(alias.Target);
            if (descriptor is null)
                missing++;

            var status = descriptor is null
                ? (checkTargets ? " · 目标缺失" : "")
                : checkTargets
                    ? " · 可用（" + descriptor.Name + "）"
                    : "";
            lines.Add(alias.Name + " → " + alias.Target + " · " + alias.Scope + " · " + alias.Source + status);
        }

        var summary = "别名清单：共 " + rows.Count.ToString(CultureInfo.InvariantCulture) + " 条" +
                      (checkTargets ? "，目标缺失 " + missing.ToString(CultureInfo.InvariantCulture) + " 条" : "");

        return lines.Count == 0
            ? CapabilityResult.Success(summary + "；当前没有别名")
            : CapabilityResult.Success(summary + Environment.NewLine + CommandText.RenderLines(lines, format));
    }

    private static CapabilityResult AliasRemove(CapabilityContext context)
    {
        var scope = ScopeOf(context);
        var mode = ModeOf(context);
        var format = FormatOf(context);
        var cascade = context.GetBool("cascade", true);
        var cleanFavorites = context.GetBool("cleanFavorites", false);
        var name = context.Get("name").Trim().ToLowerInvariant();

        if (name.Length == 0)
            return CapabilityResult.Fail("CMD_NO_TARGET", "缺少 name 参数（要删除的别名）");

        var existing = CommandState.FindAlias(name);
        if (existing is null)
            return CapabilityResult.Fail("CMD_ALIAS_MISSING", "别名不存在：" + name);

        if (existing.Source.Equals("builtin", StringComparison.OrdinalIgnoreCase) && mode == "safe")
            return CapabilityResult.Fail("CMD_ALIAS_BUILTIN", "内置别名 " + name + " 需 mode=force 才能删除");

        var removed = CommandState.RemoveAlias(name) ? 1 : 0;
        var cascaded = cascade ? CommandState.RemoveAliasesPointingTo(existing.Target, name) : 0;

        var favoriteRemoved = 0;
        if (cleanFavorites)
        {
            if (CommandState.RemoveFavorite(scope, existing.Target))
                favoriteRemoved++;
            if (CommandState.RemoveFavorite(scope, name))
                favoriteRemoved++;
        }

        var lines = new List<string>
        {
            "别名：" + name,
            "原目标：" + existing.Target,
            "来源：" + existing.Source,
            "删除条数：" + removed.ToString(CultureInfo.InvariantCulture),
            "连带删除：" + cascaded.ToString(CultureInfo.InvariantCulture) + " 条",
            "收藏清理：" + (cleanFavorites
                ? favoriteRemoved.ToString(CultureInfo.InvariantCulture) + " 项"
                : "未启用"),
            "别名总数：" + CommandState.AliasSnapshot().Count.ToString(CultureInfo.InvariantCulture),
        };

        return removed == 0
            ? CapabilityResult.Fail("CMD_NO_CHANGE", "别名未删除" + Environment.NewLine + CommandText.RenderLines(lines, format))
            : CapabilityResult.Success("别名已删除" + Environment.NewLine + CommandText.RenderLines(lines, format));
    }

    // ---------------------------------------------------------------- 导出 / 体检

    private static CapabilityResult ExportIndex(CapabilityContext context)
    {
        var registry = Registry();
        var format = FormatOf(context, "json");
        var group = GroupFilter(context);
        var includeVariants = context.GetBool("includeVariants", true);
        var includeParams = context.GetBool("includeParams", false);
        var explicitPath = context.Get("path").Trim();

        var rows = registry.All.Where(descriptor => GroupMatches(descriptor, group)).ToList();
        rows = CommandText.Sort(rows, SortOf(context));

        var extension = format switch
        {
            "md" => ".md",
            "txt" => ".txt",
            _ => ".json",
        };
        var target = explicitPath.Length > 0
            ? Path.GetFullPath(explicitPath)
            : Path.Combine(Boot.Runtime.Root, "commands", "index" + extension);

        var text = CommandText.RenderCapabilities(rows, format, includeVariants, includeParams);

        if (context.DryRun)
        {
            return CapabilityResult.Planned(
                "将把 " + rows.Count.ToString(CultureInfo.InvariantCulture) + " 个能力导出到 " + target + "（" + format + "）");
        }

        if (!CommandFiles.TryWrite(target, text, out var problem))
            return CapabilityResult.Fail("CMD_EXPORT_FAILED", "导出能力索引失败：" + problem);

        return CapabilityResult.Success(
            "已导出 " + rows.Count.ToString(CultureInfo.InvariantCulture) + " 个能力到 " + target,
            new[] { target });
    }

    private static CapabilityResult Doctor(CapabilityContext context)
    {
        var registry = Registry();
        var group = GroupFilter(context);
        var level = context.Get("level", "strict").Trim().ToLowerInvariant();
        if (!SettingsGuard.InOptions(level, CommandState.Levels))
            return SettingsGuard.BadArg("level", level, CommandState.Levels);

        var format = FormatOf(context);
        var fix = context.GetBool("fix", false);
        var verbose = context.GetBool("verbose", false);

        var rows = registry.All.Where(descriptor => GroupMatches(descriptor, group)).ToList();
        var lines = new List<string>
        {
            "执行器：" + registry.ExecutorCount.ToString(CultureInfo.InvariantCulture) + " 个",
            "能力：" + registry.All.Count.ToString(CultureInfo.InvariantCulture) + " 个（本次范围 " +
            rows.Count.ToString(CultureInfo.InvariantCulture) + " 个）",
            "功能点：" + registry.VariantTotal().ToString(CultureInfo.InvariantCulture) + " 个",
            "体检级别：" + level,
        };

        var hard = 0;
        var soft = 0;

        if (level != "basic")
        {
            foreach (var descriptor in rows)
            {
                var axes = descriptor.Params.Count(parameter => parameter.EnumerableValues().Count > 1);
                var variants = descriptor.VariantCount();

                if (variants > 512)
                {
                    hard++;
                    lines.Add("[硬] 变体越界：" + descriptor.Id + " 展开 " + variants.ToString(CultureInfo.InvariantCulture) +
                              " 个，超过清单上限 512（会被截断）");
                }

                if (axes < 5)
                {
                    soft++;
                    lines.Add("[软] 参数轴不足：" + descriptor.Id + " 只有 " + axes.ToString(CultureInfo.InvariantCulture) +
                              " 个可穷举轴");
                }

                if (variants < 64)
                {
                    soft++;
                    lines.Add("[软] 变体偏少：" + descriptor.Id + " 只有 " + variants.ToString(CultureInfo.InvariantCulture) + " 个变体");
                }

                if (!descriptor.Id.Contains('.', StringComparison.Ordinal))
                {
                    soft++;
                    lines.Add("[软] id 缺少分组前缀：" + descriptor.Id);
                }

                if (string.IsNullOrWhiteSpace(descriptor.Description))
                {
                    soft++;
                    lines.Add("[软] 描述为空：" + descriptor.Id);
                }
            }
        }

        if (level == "full" || verbose)
        {
            foreach (var descriptor in rows)
            {
                lines.Add("· " + descriptor.Id + "：" + descriptor.Params.Count.ToString(CultureInfo.InvariantCulture) +
                          " 个参数 / " + descriptor.VariantCount().ToString(CultureInfo.InvariantCulture) + " 个变体");
            }
        }

        lines.Add("结论：硬问题 " + hard.ToString(CultureInfo.InvariantCulture) +
                  " 个 / 软问题 " + soft.ToString(CultureInfo.InvariantCulture) + " 个");

        if (fix)
        {
            if (context.DryRun)
            {
                lines.Add("修复：将重建键位默认表并补种内置别名（演练未执行）");
                return CapabilityResult.Planned(
                    "体检（演练模式）" + Environment.NewLine + CommandText.RenderLines(lines, format));
            }

            CommandState.SeedAliases();
            var saved = KeyBindingStore.TrySave(out var problem);
            lines.Add(saved
                ? "修复：键位默认表已落盘 " + KeyBindingStore.BindingsPath
                : "修复：键位表写入失败 " + problem);
        }

        var text = CommandText.RenderLines(lines, format);
        return hard == 0
            ? CapabilityResult.Success("体检完成" + Environment.NewLine + text)
            : CapabilityResult.Fail("CMD_DOCTOR_FINDINGS", "体检发现 " + hard.ToString(CultureInfo.InvariantCulture) + " 个硬问题" + Environment.NewLine + text);
    }
}
