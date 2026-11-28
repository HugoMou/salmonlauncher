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
using System.Text.RegularExpressions;
using SL.Core.Instances;

namespace SL.Core.Capabilities.Executors;

/// <summary>一条可用的崩溃识别规则（内置规则只读，用户规则可增删）。</summary>
public sealed class RuleEntry
{
    /// <summary>规则短码，稳定不变。</summary>
    public string Id { get; set; } = "";

    /// <summary>正则签名。</summary>
    public string Pattern { get; set; } = "";

    /// <summary>一眼看懂的问题名称。</summary>
    public string Title { get; set; } = "";

    /// <summary>分类：oom / mod / java / gpu / network / other。</summary>
    public string Category { get; set; } = "other";

    /// <summary>级别：error / warn / info。</summary>
    public string Severity { get; set; } = "warn";

    /// <summary>修复建议。</summary>
    public string Suggestion { get; set; } = "";

    /// <summary>是否来自内置规则表（内置规则不可改分类与正则）。</summary>
    public bool Builtin { get; set; }

    /// <summary>当前是否参与匹配。</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>登记时间。</summary>
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.Now;

    /// <summary>累计命中次数（来自规则库统计，不写回规则本体）。</summary>
    public int Hits { get; set; }

    /// <summary>最近一次命中时间。</summary>
    public DateTimeOffset? LastHit { get; set; }
}

/// <summary>规则的命中统计。</summary>
public sealed class RuleStat
{
    /// <summary>累计命中次数。</summary>
    public int Hits { get; set; }

    /// <summary>最近一次命中时间。</summary>
    public DateTimeOffset? LastHit { get; set; }
}

/// <summary>规则库快照：用户规则 + 内置规则开关 + 命中统计。</summary>
public sealed class RuleStore
{
    /// <summary>该快照对应的磁盘文件；空表示没有可写位置。</summary>
    public string StorePath { get; set; } = "";

    /// <summary>文件是否已存在。</summary>
    public bool Exists { get; set; }

    /// <summary>读取失败原因；空表示读取正常。</summary>
    public string LoadError { get; set; } = "";

    /// <summary>用户规则（可增删改）。</summary>
    public List<RuleEntry> UserRules { get; } = new();

    /// <summary>被停用的内置规则 id。</summary>
    public HashSet<string> DisabledBuiltin { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>按规则 id 记录的命中统计。</summary>
    public Dictionary<string, RuleStat> Hits { get; } = new(StringComparer.OrdinalIgnoreCase);
}

/// <summary>一次正则扫描的结果：命中次数 + 少量样本。</summary>
public sealed record RuleScan(int Count, IReadOnlyList<string> Samples);

/// <summary>
/// 规则库读写与正则匹配助手。内置规则直接复用 <see cref="DiagCrashRuleCatalog"/> 的签名表（只读），
/// 用户规则落在 数据目录\rules\rules.json；实例级规则落在 实例目录\rules\rules.json。
/// </summary>
public static class RuleLibrary
{
    /// <summary>单次匹配的时间上限：宁可少命中，也不能让一条病态正则卡住界面。</summary>
    private const int MatchTimeoutMs = 400;

    /// <summary>样本最多保留多少条，避免消息过长。</summary>
    public const int SampleCap = 10;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
    };

    /// <summary>内置规则的分类与级别归属（内置签名表本身只有短码与标题）。</summary>
    private static readonly Dictionary<string, (string Category, string Severity)> BuiltinMeta =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["native-arch"] = ("java", "error"),
            ["class-missing"] = ("java", "error"),
            ["out-of-memory"] = ("oom", "error"),
            ["glfw-init"] = ("gpu", "error"),
            ["opengl-error"] = ("gpu", "warn"),
            ["java-version"] = ("java", "error"),
            ["mod-parse"] = ("mod", "error"),
            ["fabric-entry"] = ("mod", "error"),
            ["exit-code"] = ("other", "error"),
            ["auth-401"] = ("network", "warn"),
            ["realms"] = ("network", "info"),
            ["missing-dep"] = ("mod", "error"),
            ["mixin-apply"] = ("mod", "error"),
            ["duplicate-mod"] = ("mod", "warn"),
            ["json-corrupt"] = ("mod", "warn"),
            ["chunk-corrupt"] = ("other", "error"),
            ["world-lock"] = ("other", "warn"),
            ["disk-full"] = ("other", "error"),
            ["permission-denied"] = ("other", "warn"),
            ["driver-hang"] = ("gpu", "error"),
            ["file-locked"] = ("other", "warn"),
            ["port-bind"] = ("network", "warn"),
            ["watchdog"] = ("other", "error"),
            ["resource-pack"] = ("mod", "warn"),
            ["forge-fml"] = ("mod", "error"),
            ["shader-compile"] = ("gpu", "warn"),
        };

    private static readonly Lazy<IReadOnlyList<RuleEntry>> BuiltinLazy = new(BuildBuiltins);

    /// <summary>级别筛选轴（含 all）。</summary>
    public static readonly string[] SeverityFilterValues = { "error", "warn", "info", "all" };

    /// <summary>级别取值轴（编辑用，不含 all）。</summary>
    public static readonly string[] SeverityEditValues = { "error", "warn", "info" };

    /// <summary>分类筛选轴（含 all）。</summary>
    public static readonly string[] CategoryFilterValues = { "oom", "mod", "java", "gpu", "network", "all" };

    /// <summary>分类取值轴（编辑用，含 other）。</summary>
    public static readonly string[] CategoryEditValues = { "oom", "mod", "java", "gpu", "network", "other" };

    /// <summary>规则库作用域：全局共享 / 单个实例。</summary>
    public static readonly string[] ScopeValues = { "global", "instance" };

    /// <summary>规则来源筛选轴。</summary>
    public static readonly string[] SourceFilterValues = { "builtin", "user", "all" };

    /// <summary>排序轴。</summary>
    public static readonly string[] SortValues = { "severity", "time", "category" };

    /// <summary>条数上限轴。</summary>
    public static readonly string[] LimitValues = { "10", "50", "200" };

    /// <summary>较小的条数上限轴。</summary>
    public static readonly string[] SmallLimitValues = { "20", "100" };

    /// <summary>落盘格式轴。</summary>
    public static readonly string[] FormatValues = { "txt", "json", "md", "html" };

    /// <summary>规则库目录（数据目录下 rules）。</summary>
    public static string RulesDir => Path.Combine(Boot.Runtime.Root, "rules");

    /// <summary>全局规则库文件：数据目录\rules\rules.json。</summary>
    public static string RulesFile => Path.Combine(Boot.Runtime.Root, "rules", "rules.json");

    /// <summary>内置规则（只读，来自崩溃规则签名表）。</summary>
    public static IReadOnlyList<RuleEntry> Builtins => BuiltinLazy.Value;

    /// <summary>内置规则条数。</summary>
    public static int BuiltinCount => Builtins.Count;

    /// <summary>解析规则库落盘路径；实例级但没有任何实例时返回空串。</summary>
    public static string ResolveStorePath(string scope, string instanceId)
    {
        if (!IsInstanceScope(scope))
            return RulesFile;

        var id = instanceId.Trim();
        if (id.Length == 0)
            id = InstanceRegistry.Latest()?.InstanceId ?? "";
        if (id.Length == 0)
            return "";
        return Path.Combine(InstanceRegistry.InstanceDirOf(id), "rules", "rules.json");
    }

    /// <summary>是否为实例级作用域。</summary>
    public static bool IsInstanceScope(string scope)
        => scope.Equals("instance", StringComparison.OrdinalIgnoreCase);

    /// <summary>读取规则库；读取失败时把原因写进 <see cref="RuleStore.LoadError"/>，不抛异常。</summary>
    public static RuleStore Load(string scope, string instanceId)
    {
        var store = new RuleStore();
        var path = ResolveStorePath(scope, instanceId);
        if (path.Length == 0)
        {
            store.LoadError = "未找到可用实例，无法使用实例级规则库";
            return store;
        }

        store.StorePath = path;
        if (!File.Exists(path))
            return store;

        store.Exists = true;
        try
        {
            var json = File.ReadAllText(path, new UTF8Encoding(false));
            if (json.Trim().Length == 0)
                return store;

            var dto = JsonSerializer.Deserialize<RuleStoreDto>(json, JsonOptions);
            if (dto is null)
            {
                store.LoadError = "规则库内容为空";
                return store;
            }

            if (dto.DisabledBuiltin is not null)
            {
                foreach (var id in dto.DisabledBuiltin)
                {
                    if (!string.IsNullOrWhiteSpace(id))
                        store.DisabledBuiltin.Add(id.Trim());
                }
            }

            if (dto.Hits is not null)
            {
                foreach (var pair in dto.Hits)
                {
                    if (string.IsNullOrWhiteSpace(pair.Key) || pair.Value is null)
                        continue;
                    store.Hits[pair.Key] = new RuleStat
                    {
                        Hits = Math.Max(0, pair.Value.Hits),
                        LastHit = ParseTime(pair.Value.LastHit),
                    };
                }
            }

            if (dto.UserRules is not null)
            {
                foreach (var item in dto.UserRules)
                {
                    if (item is null || string.IsNullOrWhiteSpace(item.Id) || string.IsNullOrWhiteSpace(item.Pattern))
                        continue;

                    store.UserRules.Add(new RuleEntry
                    {
                        Id = item.Id.Trim(),
                        Pattern = item.Pattern,
                        Title = string.IsNullOrWhiteSpace(item.Title) ? item.Id.Trim() : item.Title,
                        Category = NormalizeCategory(item.Category),
                        Severity = NormalizeSeverity(item.Severity),
                        Suggestion = item.Suggestion ?? "",
                        Builtin = false,
                        Enabled = item.Enabled,
                        CreatedAt = ParseTime(item.CreatedAt) ?? DateTimeOffset.Now,
                    });
                }
            }
        }
        catch (Exception ex)
        {
            store.LoadError = ex.Message;
        }

        return store;
    }

    /// <summary>
    /// 读取规则库并把失败翻译成统一结果（无实例 / 文件损坏）。失败时 <paramref name="failure"/> 非空。
    /// </summary>
    public static RuleStore LoadChecked(string scope, string instanceId, out CapabilityResult? failure)
    {
        failure = null;
        var store = Load(scope, instanceId);
        if (store.StorePath.Length == 0)
        {
            failure = CapabilityResult.Fail("RULE_NO_INSTANCE",
                "未找到可用实例，无法使用实例级规则库；请安装实例，或把 scope 改成 global");
        }
        else if (store.LoadError.Length > 0)
        {
            failure = CapabilityResult.Fail("RULE_STORE_BROKEN",
                "规则库读取失败：" + store.LoadError + "；文件 " + store.StorePath
                + " 可先备份再删除，启动器会按默认规则重建");
        }

        return store;
    }

    /// <summary>保存规则库（先写临时文件再替换，避免写一半断电留下坏文件）。</summary>
    public static bool Save(RuleStore store, out string error)
    {
        error = "";
        if (store.StorePath.Length == 0)
        {
            error = "规则库路径为空";
            return false;
        }

        try
        {
            var dir = Path.GetDirectoryName(store.StorePath);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);

            var dto = new RuleStoreDto
            {
                Version = 1,
                UpdatedAt = DateTimeOffset.Now.ToString("O", CultureInfo.InvariantCulture),
                DisabledBuiltin = store.DisabledBuiltin
                    .OrderBy(x => x, StringComparer.OrdinalIgnoreCase)
                    .ToList(),
                Hits = new Dictionary<string, RuleStatDto>(StringComparer.OrdinalIgnoreCase),
                UserRules = new List<RuleEntryDto>(),
            };

            foreach (var pair in store.Hits)
            {
                dto.Hits[pair.Key] = new RuleStatDto
                {
                    Hits = pair.Value.Hits,
                    LastHit = pair.Value.LastHit?.ToString("O", CultureInfo.InvariantCulture) ?? "",
                };
            }

            foreach (var rule in store.UserRules)
            {
                dto.UserRules.Add(new RuleEntryDto
                {
                    Id = rule.Id,
                    Pattern = rule.Pattern,
                    Title = rule.Title,
                    Category = rule.Category,
                    Severity = rule.Severity,
                    Suggestion = rule.Suggestion,
                    Enabled = rule.Enabled,
                    CreatedAt = rule.CreatedAt.ToString("O", CultureInfo.InvariantCulture),
                });
            }

            var json = JsonSerializer.Serialize(dto, JsonOptions);
            var temp = store.StorePath + ".tmp";
            File.WriteAllText(temp, json, new UTF8Encoding(false));
            File.Move(temp, store.StorePath, overwrite: true);
            store.Exists = true;
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    /// <summary>内置规则 + 用户规则合并后的完整列表（内置规则的启用状态来自规则库）。</summary>
    public static IReadOnlyList<RuleEntry> All(RuleStore store)
    {
        var list = new List<RuleEntry>(Builtins.Count + store.UserRules.Count);

        foreach (var builtin in Builtins)
        {
            var copy = Clone(builtin);
            copy.Enabled = !store.DisabledBuiltin.Contains(copy.Id);
            ApplyStat(store, copy);
            list.Add(copy);
        }

        foreach (var rule in store.UserRules)
        {
            var copy = Clone(rule);
            ApplyStat(store, copy);
            list.Add(copy);
        }

        return list;
    }

    /// <summary>按规则 id 找用户规则。</summary>
    public static RuleEntry? FindUser(RuleStore store, string id)
        => store.UserRules.FirstOrDefault(r => r.Id.Equals(id, StringComparison.OrdinalIgnoreCase));

    /// <summary>按 id 判断是否为内置规则。</summary>
    public static bool IsBuiltinId(string id)
        => Builtins.Any(r => r.Id.Equals(id, StringComparison.OrdinalIgnoreCase));

    /// <summary>复制一条规则（避免调用方改到内置表里的实例）。</summary>
    public static RuleEntry Clone(RuleEntry rule)
        => new()
        {
            Id = rule.Id,
            Pattern = rule.Pattern,
            Title = rule.Title,
            Category = rule.Category,
            Severity = rule.Severity,
            Suggestion = rule.Suggestion,
            Builtin = rule.Builtin,
            Enabled = rule.Enabled,
            CreatedAt = rule.CreatedAt,
            Hits = rule.Hits,
            LastHit = rule.LastHit,
        };

    /// <summary>把统计信息贴到规则副本上。</summary>
    public static void ApplyStat(RuleStore store, RuleEntry rule)
    {
        if (store.Hits.TryGetValue(rule.Id, out var stat))
        {
            rule.Hits = stat.Hits;
            rule.LastHit = stat.LastHit;
        }
    }

    /// <summary>分类是否命中筛选值（all 表示不筛选）。</summary>
    public static bool CategoryMatches(string wanted, string actual)
        => wanted.Length == 0
           || wanted.Equals("all", StringComparison.OrdinalIgnoreCase)
           || wanted.Equals(actual, StringComparison.OrdinalIgnoreCase);

    /// <summary>级别是否命中筛选值（all 表示不筛选）。</summary>
    public static bool SeverityMatches(string wanted, string actual)
        => wanted.Length == 0
           || wanted.Equals("all", StringComparison.OrdinalIgnoreCase)
           || wanted.Equals(actual, StringComparison.OrdinalIgnoreCase);

    /// <summary>来源是否命中筛选值（builtin / user / all）。</summary>
    public static bool SourceMatches(string wanted, bool builtin)
    {
        if (wanted.Length == 0 || wanted.Equals("all", StringComparison.OrdinalIgnoreCase))
            return true;
        return wanted.Equals("builtin", StringComparison.OrdinalIgnoreCase) == builtin;
    }

    /// <summary>级别权重：error 最高。</summary>
    public static int SeverityRank(string severity) => severity.ToLowerInvariant() switch
    {
        "error" => 0,
        "warn" => 1,
        "info" => 2,
        _ => 3,
    };

    /// <summary>级别的中文名。</summary>
    public static string SeverityLabel(string severity) => severity.ToLowerInvariant() switch
    {
        "error" => "错误",
        "warn" => "警告",
        "info" => "提示",
        "all" => "全部",
        _ => severity,
    };

    /// <summary>分类的中文名。</summary>
    public static string CategoryLabel(string category) => category.ToLowerInvariant() switch
    {
        "oom" => "内存",
        "mod" => "模组",
        "java" => "Java",
        "gpu" => "显卡",
        "network" => "网络",
        "other" => "其它",
        "all" => "全部",
        _ => category,
    };

    /// <summary>把任意输入折成合法分类值。</summary>
    public static string NormalizeCategory(string raw)
    {
        var value = (raw ?? "").Trim().ToLowerInvariant();
        return value is "oom" or "mod" or "java" or "gpu" or "network" or "other" ? value : "other";
    }

    /// <summary>把任意输入折成合法级别值。</summary>
    public static string NormalizeSeverity(string raw)
    {
        var value = (raw ?? "").Trim().ToLowerInvariant();
        return value is "error" or "warn" or "info" ? value : "warn";
    }

    /// <summary>编译正则；非法时返回 null 并给出中文原因，绝不抛异常。</summary>
    public static Regex? TryBuild(string pattern, bool ignoreCase, out string error)
    {
        error = "";
        if (string.IsNullOrWhiteSpace(pattern))
        {
            error = "正则表达式为空";
            return null;
        }

        var options = RegexOptions.CultureInvariant;
        if (ignoreCase)
            options |= RegexOptions.IgnoreCase;

        try
        {
            return new Regex(pattern, options, TimeSpan.FromMilliseconds(MatchTimeoutMs));
        }
        catch (ArgumentException ex)
        {
            error = ex.Message;
            return null;
        }
    }

    /// <summary>用一条正则扫描文本；正则非法或超时都通过 error 返回，不抛异常。</summary>
    public static RuleScan Scan(string pattern, bool ignoreCase, string text, int sampleLimit, out string error)
    {
        error = "";
        var regex = TryBuild(pattern, ignoreCase, out error);
        if (regex is null)
            return new RuleScan(0, Array.Empty<string>());

        var samples = new List<string>();
        var count = 0;

        try
        {
            var matches = regex.Matches(text ?? "");
            count = matches.Count;
            foreach (Match match in matches)
            {
                if (samples.Count >= sampleLimit)
                    break;
                samples.Add(Clip(match.Value, 120));
            }
        }
        catch (RegexMatchTimeoutException)
        {
            error = "匹配超时：正则在给定文本上运行超过 " + MatchTimeoutMs.ToString(CultureInfo.InvariantCulture) + " 毫秒";
            return new RuleScan(0, Array.Empty<string>());
        }
        catch (ArgumentException ex)
        {
            error = "正则执行失败：" + ex.Message;
            return new RuleScan(0, Array.Empty<string>());
        }

        return new RuleScan(count, samples);
    }

    /// <summary>压成单行并截断，便于放进消息。</summary>
    public static string Clip(string text, int max)
    {
        if (string.IsNullOrEmpty(text))
            return "";

        var flat = text.Replace('\r', ' ').Replace('\n', ' ').Trim();
        while (flat.Contains("  ", StringComparison.Ordinal))
            flat = flat.Replace("  ", " ", StringComparison.Ordinal);

        return flat.Length > max ? flat[..max] + "…" : flat;
    }

    /// <summary>把逗号 / 分号 / 空白分隔的 id 串拆开。</summary>
    public static IReadOnlyList<string> SplitIds(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return Array.Empty<string>();

        return raw.Split(new[] { ',', ';', ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(x => x.Trim())
            .Where(x => x.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>一条规则的单行摘要。</summary>
    public static string Describe(RuleEntry rule, bool includePattern)
    {
        var head = rule.Id + " | " + CategoryLabel(rule.Category) + " | " + SeverityLabel(rule.Severity)
                   + " | " + (rule.Enabled ? "启用" : "停用") + " | " + rule.Title;
        if (rule.Hits > 0)
            head += " | 命中 " + rule.Hits.ToString(CultureInfo.InvariantCulture);
        return includePattern ? head + " | " + rule.Pattern : head;
    }

    /// <summary>把规则集按选择轴排序。</summary>
    public static IReadOnlyList<RuleEntry> SortRules(IReadOnlyList<RuleEntry> rules, string sort, bool ascending)
    {
        var ordered = sort.ToLowerInvariant() switch
        {
            "time" => ascending
                ? rules.OrderBy(r => r.CreatedAt)
                : rules.OrderByDescending(r => r.CreatedAt),
            "category" => ascending
                ? rules.OrderBy(r => r.Category, StringComparer.OrdinalIgnoreCase).ThenBy(r => r.Id, StringComparer.OrdinalIgnoreCase)
                : rules.OrderByDescending(r => r.Category, StringComparer.OrdinalIgnoreCase).ThenBy(r => r.Id, StringComparer.OrdinalIgnoreCase),
            _ => ascending
                ? rules.OrderBy(r => SeverityRank(r.Severity)).ThenBy(r => r.Category, StringComparer.OrdinalIgnoreCase)
                : rules.OrderBy(r => SeverityRank(r.Severity)).ThenByDescending(r => r.Hits).ThenBy(r => r.Id, StringComparer.OrdinalIgnoreCase),
        };

        return ordered.ToList();
    }

    /// <summary>把 JSON 字符串里的换行压平，供单行消息使用。</summary>
    public static string OneLine(string json)
        => json.Replace("\r", "").Replace("\n", " ");

    /// <summary>生成一个可用的规则 id（基于标题的拼音无关短码 + 序号）。</summary>
    public static string NextRuleId(RuleStore store, string title)
    {
        var stem = new string((title ?? "").Where(char.IsLetterOrDigit).Take(24).ToArray()).ToLowerInvariant();
        if (stem.Length == 0)
            stem = "rule";

        var candidate = "user-" + stem;
        var index = 2;
        while (FindUser(store, candidate) is not null || IsBuiltinId(candidate))
        {
            candidate = "user-" + stem + "-" + index.ToString(CultureInfo.InvariantCulture);
            index++;
        }

        return candidate;
    }

    private static RuleEntry[] BuildBuiltins()
    {
        var list = new List<RuleEntry>();
        foreach (var rule in DiagCrashRuleCatalog.Catalog)
        {
            var meta = BuiltinMeta.TryGetValue(rule.Code, out var found) ? found : ("other", "warn");
            list.Add(new RuleEntry
            {
                Id = rule.Code,
                Pattern = rule.Pattern,
                Title = rule.Title,
                Category = meta.Item1,
                Severity = meta.Item2,
                Suggestion = rule.Suggestion,
                Builtin = true,
                Enabled = true,
                CreatedAt = DateTimeOffset.MinValue,
            });
        }

        return list.OrderBy(r => r.Id, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    private static DateTimeOffset? ParseTime(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return null;

        return DateTimeOffset.TryParse(raw, CultureInfo.InvariantCulture,
            DateTimeStyles.RoundtripKind, out var parsed)
            ? parsed
            : null;
    }

    /// <summary>规则库磁盘结构（版本 1）。</summary>
    private sealed class RuleStoreDto
    {
        public int Version { get; set; } = 1;
        public string UpdatedAt { get; set; } = "";
        public List<string>? DisabledBuiltin { get; set; }
        public Dictionary<string, RuleStatDto>? Hits { get; set; }
        public List<RuleEntryDto>? UserRules { get; set; }
    }

    /// <summary>用户规则磁盘结构。</summary>
    private sealed class RuleEntryDto
    {
        public string Id { get; set; } = "";
        public string Pattern { get; set; } = "";
        public string Title { get; set; } = "";
        public string Category { get; set; } = "other";
        public string Severity { get; set; } = "warn";
        public string? Suggestion { get; set; }
        public bool Enabled { get; set; } = true;
        public string CreatedAt { get; set; } = "";
    }

    /// <summary>统计磁盘结构。</summary>
    private sealed class RuleStatDto
    {
        public int Hits { get; set; }
        public string LastHit { get; set; } = "";
    }
}
