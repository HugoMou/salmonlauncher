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

/// <summary>一次命令执行的记录（只进内存环形表，不落盘）。</summary>
internal sealed record CommandHistoryEntry(
    string CapabilityId,
    string Arguments,
    bool Ok,
    string Code,
    DateTimeOffset At);

/// <summary>一条命令别名：名字 → 能力 id。</summary>
internal sealed record CommandAliasEntry(
    string Name,
    string Target,
    string Scope,
    string Source);

/// <summary>
/// 命令面板的运行时状态：执行历史、收藏夹、别名表。
///
/// 这三样都是界面会话级数据（关掉就重来），所以只存内存、不落盘；
/// 需要跨会话保存的是键位表（见 <see cref="KeyBindingStore"/>）与能力清单（见 exportIndex）。
/// </summary>
internal static class CommandState
{
    private const int HistoryCap = 500;
    private const int AliasChainLimit = 8;

    private static readonly object Gate = new();
    private static readonly List<CommandHistoryEntry> Entries = new();
    private static readonly HashSet<string> FavoriteKeys = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, CommandAliasEntry> AliasTable = new(StringComparer.OrdinalIgnoreCase);
    private static bool _seeded;

    /// <summary>作用域档位。</summary>
    internal static readonly string[] Scopes = { "global", "page", "instance" };

    /// <summary>输出格式档位。</summary>
    internal static readonly string[] Formats = { "txt", "json", "md" };

    /// <summary>风险档位。</summary>
    internal static readonly string[] Risks = { "safe", "confirm", "destructive", "all" };

    /// <summary>排序档位。</summary>
    internal static readonly string[] Sorts = { "id", "name", "risk" };

    /// <summary>数量上限档位。</summary>
    internal static readonly string[] Limits = { "20", "50", "200" };

    /// <summary>写入姿态档位。</summary>
    internal static readonly string[] Modes = { "safe", "force" };

    /// <summary>诊断级别档位。</summary>
    internal static readonly string[] Levels = { "basic", "strict", "full" };

    /// <summary>描述详细度档位。</summary>
    internal static readonly string[] Details = { "brief", "normal", "full" };

    /// <summary>能力分组档位（与注册表里的分组名一致）。</summary>
    internal static readonly string[] Groups = { "instances", "mods", "java", "all" };

    /// <summary>收藏夹动作档位。</summary>
    internal static readonly string[] FavoriteModes = { "add", "remove" };

    /// <summary>内置别名（目标均为已注册能力，aliasList 会实时校验可用性）。</summary>
    internal static readonly (string Name, string Target)[] Builtins =
    {
        ("java.home", "java.list"),
        ("theme.dark", "theme.setMode"),
        ("inst.check", "inst.healthCheck"),
        ("mods.list", "mod.listExport"),
        ("diag.all", "diag.systemInfo"),
        ("inv", "tool.featureInventory"),
        ("selfcheck", "tool.selfCheck"),
    };

    /// <summary>记录一次执行；超过上限时丢最早的。</summary>
    internal static void Record(CommandHistoryEntry entry)
    {
        lock (Gate)
        {
            Entries.Add(entry);
            if (Entries.Count > HistoryCap)
                Entries.RemoveRange(0, Entries.Count - HistoryCap);
        }
    }

    /// <summary>历史快照（按写入顺序）。</summary>
    internal static IReadOnlyList<CommandHistoryEntry> HistorySnapshot()
    {
        lock (Gate)
            return Entries.ToArray();
    }

    /// <summary>清空历史。</summary>
    internal static void ClearHistory()
    {
        lock (Gate)
            Entries.Clear();
    }

    /// <summary>把别名默认值补种进表（幂等）。</summary>
    internal static void SeedAliases()
    {
        lock (Gate)
            SeedLocked();
    }

    /// <summary>加收藏；返回是否真的新增。</summary>
    internal static bool AddFavorite(string scope, string id)
    {
        lock (Gate)
            return FavoriteKeys.Add(scope + "|" + id);
    }

    /// <summary>去掉收藏；返回是否真的移除。</summary>
    internal static bool RemoveFavorite(string scope, string id)
    {
        lock (Gate)
            return FavoriteKeys.Remove(scope + "|" + id);
    }

    /// <summary>某作用域下的收藏项。</summary>
    internal static IReadOnlyList<string> FavoritesSnapshot(string scope)
    {
        lock (Gate)
        {
            var prefix = scope + "|";
            return FavoriteKeys
                .Where(key => key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                .Select(key => key[prefix.Length..])
                .OrderBy(key => key, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
    }

    /// <summary>登记别名；overwrite 为 true 时替换同名的旧别名。</summary>
    internal static (bool Added, bool Replaced) AddAlias(string name, string target, string scope, bool overwrite)
    {
        lock (Gate)
        {
            SeedLocked();
            var exists = AliasTable.ContainsKey(name);
            if (exists && !overwrite)
                return (false, false);

            AliasTable[name] = new CommandAliasEntry(name, target, scope, "custom");
            return (!exists, exists);
        }
    }

    /// <summary>按名字查别名。</summary>
    internal static CommandAliasEntry? FindAlias(string name)
    {
        lock (Gate)
        {
            SeedLocked();
            return AliasTable.TryGetValue((name ?? "").Trim(), out var alias) ? alias : null;
        }
    }

    /// <summary>别名表快照。</summary>
    internal static IReadOnlyList<CommandAliasEntry> AliasSnapshot()
    {
        lock (Gate)
        {
            SeedLocked();
            return AliasTable.Values.OrderBy(alias => alias.Name, StringComparer.OrdinalIgnoreCase).ToArray();
        }
    }

    /// <summary>删除别名；返回是否真的删掉。</summary>
    internal static bool RemoveAlias(string name)
    {
        lock (Gate)
            return AliasTable.Remove((name ?? "").Trim());
    }

    /// <summary>删除所有指向同一目标的其它别名（cascade 用）。</summary>
    internal static int RemoveAliasesPointingTo(string target, string keep)
    {
        lock (Gate)
        {
            var doomed = AliasTable.Values
                .Where(alias => alias.Target.Equals(target, StringComparison.OrdinalIgnoreCase)
                                && !alias.Name.Equals(keep, StringComparison.OrdinalIgnoreCase))
                .Select(alias => alias.Name)
                .ToList();

            foreach (var name in doomed)
                AliasTable.Remove(name);

            return doomed.Count;
        }
    }

    /// <summary>把别名链展开成真实能力 id。</summary>
    internal static (string Target, bool ViaAlias) Resolve(string name)
    {
        lock (Gate)
        {
            SeedLocked();
            var current = (name ?? "").Trim();
            var viaAlias = false;
            for (var hop = 0; hop < AliasChainLimit; hop++)
            {
                if (!AliasTable.TryGetValue(current, out var alias))
                    break;

                current = alias.Target;
                viaAlias = true;
            }

            return (current, viaAlias);
        }
    }

    /// <summary>别名名字合法性：2~32 位，字母数字开头，允许 . _ -。</summary>
    internal static bool IsAliasName(string name)
    {
        if (name.Length is < 2 or > 32)
            return false;

        foreach (var ch in name)
        {
            if (char.IsAsciiLetterOrDigit(ch) || ch is '.' or '_' or '-')
                continue;
            return false;
        }

        return char.IsAsciiLetterOrDigit(name[0]);
    }

    /// <summary>风险过滤：只看不超过该档位的风险。</summary>
    internal static bool RiskAllowed(CapabilityRisk risk, string filter) => filter switch
    {
        "safe" => risk == CapabilityRisk.Safe,
        "confirm" => risk != CapabilityRisk.Destructive,
        _ => true,
    };

    /// <summary>风险精确匹配（listByRisk 用）。</summary>
    internal static bool RiskMatches(CapabilityRisk risk, string filter) => filter switch
    {
        "safe" => risk == CapabilityRisk.Safe,
        "confirm" => risk == CapabilityRisk.Confirm,
        "destructive" => risk == CapabilityRisk.Destructive,
        _ => true,
    };

    /// <summary>风险枚举 → 参数轴上的书写形式。</summary>
    internal static string RiskName(CapabilityRisk risk) => risk switch
    {
        CapabilityRisk.Safe => "safe",
        CapabilityRisk.Confirm => "confirm",
        _ => "destructive",
    };

    private static void SeedLocked()
    {
        if (_seeded)
            return;

        _seeded = true;
        foreach (var (name, target) in Builtins)
        {
            if (!AliasTable.ContainsKey(name))
                AliasTable[name] = new CommandAliasEntry(name, target, "global", "builtin");
        }
    }
}

/// <summary>命令域共用的排序与渲染。</summary>
internal static class CommandText
{
    /// <summary>按档位排序能力清单。</summary>
    internal static List<CapabilityDescriptor> Sort(IReadOnlyList<CapabilityDescriptor> rows, string sort)
    {
        return sort switch
        {
            "name" => rows.OrderBy(item => item.Name, StringComparer.OrdinalIgnoreCase)
                .ThenBy(item => item.Id, StringComparer.Ordinal)
                .ToList(),
            "risk" => rows.OrderBy(item => Rank(item.Risk))
                .ThenBy(item => item.Id, StringComparer.Ordinal)
                .ToList(),
            _ => rows.OrderBy(item => item.Id, StringComparer.Ordinal).ToList(),
        };
    }

    /// <summary>风险档位的排序权重。</summary>
    internal static int Rank(CapabilityRisk risk) => risk switch
    {
        CapabilityRisk.Destructive => 3,
        CapabilityRisk.Confirm => 2,
        _ => 1,
    };

    /// <summary>渲染能力清单。</summary>
    internal static string RenderCapabilities(
        IReadOnlyList<CapabilityDescriptor> rows,
        string format,
        bool includeVariants,
        bool includeParams)
    {
        switch (format)
        {
            case "json":
                {
                    var builder = new StringBuilder("{\"count\":");
                    builder.Append(rows.Count.ToString(CultureInfo.InvariantCulture)).Append(",\"capabilities\":[");
                    for (var index = 0; index < rows.Count; index++)
                    {
                        if (index > 0)
                            builder.Append(',');

                        var row = rows[index];
                        builder.Append("{\"id\":").Append(Quote(row.Id))
                            .Append(",\"group\":").Append(Quote(row.Group))
                            .Append(",\"name\":").Append(Quote(row.Name))
                            .Append(",\"risk\":").Append(Quote(CommandState.RiskName(row.Risk)));
                        if (includeVariants)
                            builder.Append(",\"variants\":").Append(row.VariantCount().ToString(CultureInfo.InvariantCulture));
                        if (includeParams)
                        {
                            builder.Append(",\"params\":[");
                            for (var position = 0; position < row.Params.Count; position++)
                            {
                                if (position > 0)
                                    builder.Append(',');
                                var parameter = row.Params[position];
                                builder.Append("{\"name\":").Append(Quote(parameter.Name))
                                    .Append(",\"kind\":").Append(Quote(parameter.Kind.ToString().ToLowerInvariant()))
                                    .Append(",\"default\":").Append(Quote(parameter.DefaultValue))
                                    .Append('}');
                            }

                            builder.Append(']');
                        }

                        builder.Append('}');
                    }

                    builder.Append("]}");
                    return builder.ToString();
                }
            case "md":
                {
                    var builder = new StringBuilder();
                    builder.AppendLine(includeVariants
                        ? "| 能力 | 名称 | 分组 | 风险 | 变体 |"
                        : "| 能力 | 名称 | 分组 | 风险 |");
                    builder.AppendLine(includeVariants
                        ? "| --- | --- | --- | --- | --- |"
                        : "| --- | --- | --- | --- |");
                    foreach (var row in rows)
                    {
                        builder.Append("| ").Append(row.Id)
                            .Append(" | ").Append(row.Name)
                            .Append(" | ").Append(row.Group)
                            .Append(" | ").Append(CommandState.RiskName(row.Risk));
                        if (includeVariants)
                            builder.Append(" | ").Append(row.VariantCount().ToString(CultureInfo.InvariantCulture));
                        builder.AppendLine(" |");
                    }

                    return builder.ToString().TrimEnd();
                }
            default:
                {
                    var builder = new StringBuilder();
                    foreach (var row in rows)
                    {
                        builder.Append(row.Id)
                            .Append("  [").Append(row.Group).Append(" · ").Append(CommandState.RiskName(row.Risk)).Append("]  ")
                            .Append(row.Name);
                        if (includeVariants)
                            builder.Append("  (").Append(row.VariantCount().ToString(CultureInfo.InvariantCulture)).Append(" 变体)");
                        if (includeParams && row.Params.Count > 0)
                        {
                            builder.Append("  <")
                                .Append(string.Join(", ", row.Params.Select(parameter => parameter.Name)))
                                .Append('>');
                        }

                        builder.AppendLine();
                    }

                    return builder.ToString().TrimEnd();
                }
        }
    }

    /// <summary>渲染逐行说明文字。</summary>
    internal static string RenderLines(IReadOnlyList<string> lines, string format)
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

    /// <summary>JSON 字符串转义（含中文原样输出）。</summary>
    internal static string Quote(string value)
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
}

/// <summary>命令域的文件写出（先写临时文件再整体替换）。</summary>
internal static class CommandFiles
{
    /// <summary>把文本写到指定路径。</summary>
    internal static bool TryWrite(string path, string text, out string? problem)
    {
        problem = null;
        try
        {
            var directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);

            var temp = path + ".tmp";
            File.WriteAllText(temp, text);
            File.Move(temp, path, overwrite: true);
            AppLog.Info("Commands", "已写出命令清单：" + path);
            return true;
        }
        catch (Exception ex)
        {
            problem = ex.Message;
            AppLog.Error("Commands", ex);
            return false;
        }
    }
}
