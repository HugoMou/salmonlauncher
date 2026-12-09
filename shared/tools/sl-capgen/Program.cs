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
using System.Text;
using System.Text.Json;
using SL.Core.Capabilities;

namespace SL.CapGen;

/// <summary>
/// 功能点清单生成器：把注册表里的能力按参数组合展开成功能点清单，
/// 并校验总数与条目完整性。清单只由真实参数轴穷举而来，不做任何补数/占位。
/// 用法：
///   sl-capgen --emit   [--out shared/docs/features.generated.json]
///   sl-capgen --verify [--out shared/docs/features.generated.json]
///   sl-capgen --dryrun
///   sl-capgen --names  导出能力 id / 名称 / 分组（供本地化脚本使用）
///   sl-capgen --names --loc-out shared/docs/ability-texts.json  导出名称 + 说明 + 参数说明的 JSON 文本表
/// </summary>
internal static class Program
{
    /// <summary>单能力最多展开的变体数：参数轴相乘后防止内存爆炸。</summary>
    private const int MaxVariantsPerCapability = 200_000;

    private static int Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;

        var mode = args.Length > 0 ? args[0] : "--emit";
        var outPath = ReadString(args, "--out", Path.Combine("docs", "features.generated.json"));

        var registry = CapabilityBootstrap.EnsureLoaded();
        var variants = Expand(registry);

        Console.WriteLine($"执行器 {registry.ExecutorCount} 个 / 能力 {registry.All.Count} 个 / 功能点 {variants.Count} 个");

        switch (mode)
        {
            case "--emit":
                Write(outPath, variants);
                return 0;

            case "--verify":
                return Verify(registry, variants, outPath);

            case "--dryrun":
                return DryRun(registry, variants);

            case "--names":
                // 供本地化脚本使用：导出能力 id / 中文名 / 分组，名称去重后按 id 排序。
                // 带 --loc-out <path> 时改写 JSON 文本表（含名称、说明与参数说明），供 EN/JA 翻译流水线消费。
                {
                    var locOut = ReadString(args, "--loc-out", "");
                    if (locOut.Length > 0)
                    {
                        var table = registry.All
                            .OrderBy(d => d.Id, StringComparer.Ordinal)
                            .Select(d => new
                            {
                                d.Id,
                                d.Group,
                                d.Name,
                                d.Description,
                                Params = d.Params
                                    .Select(p => new { p.Name, p.Description, Kind = p.Kind.ToString() })
                                    .ToList(),
                            })
                            .ToList();

                        var full = Path.GetFullPath(locOut);
                        var dir = Path.GetDirectoryName(full);
                        if (!string.IsNullOrEmpty(dir))
                            Directory.CreateDirectory(dir);
                        File.WriteAllText(full, JsonSerializer.Serialize(table,
                            new JsonSerializerOptions { WriteIndented = true }));
                        Console.WriteLine($"已写出 {table.Count} 条能力名称/说明 -> {locOut}");
                        return 0;
                    }

                    foreach (var descriptor in registry.All.OrderBy(d => d.Id, StringComparer.Ordinal))
                        Console.WriteLine(descriptor.Id + "\t" + descriptor.Name + "\t" + descriptor.Group);
                    return 0;
                }

            default:
                Console.Error.WriteLine("用法: sl-capgen [--emit|--verify|--dryrun|--names] [--out <path>] [--loc-out <path>]");
                return 2;
        }
    }

    /// <summary>按注册表真实参数轴展开全部组合；每个组合都是可执行的具体实参。</summary>
    private static List<FeatureRow> Expand(CapabilityRegistry registry)
    {
        var rows = new List<FeatureRow>();

        foreach (var descriptor in registry.All)
        {
            var axes = descriptor.Params
                .Where(p => p.EnumerableValues().Count > 1)
                .ToList();
            var axisValues = axes.Select(axis => axis.EnumerableValues()).ToList();

            // 组合数保护：单能力最多展开 MaxVariantsPerCapability 个变体
            long combos = 1;
            foreach (var values in axisValues)
            {
                combos *= values.Count;
                if (combos >= MaxVariantsPerCapability)
                {
                    combos = MaxVariantsPerCapability;
                    break;
                }
            }

            if (combos <= 0)
                combos = 1;

            // 用进制进位逐个生成组合，避免一次性构造所有字典
            var cursor = new int[axes.Count];
            for (long n = 0; n < combos; n++)
            {
                var args = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                for (var i = 0; i < axes.Count; i++)
                    args[axes[i].Name] = axisValues[i][cursor[i]];

                rows.Add(new FeatureRow(
                    Id: descriptor.Id + "#" + (n + 1).ToString("D2"),
                    Ability: descriptor.Id,
                    Group: descriptor.Group,
                    Name: descriptor.Name,
                    Risk: descriptor.Risk.ToString(),
                    Params: args,
                    Entry: descriptor.Id));

                for (var i = axes.Count - 1; i >= 0; i--)
                {
                    cursor[i]++;
                    if (cursor[i] < axisValues[i].Count)
                        break;
                    cursor[i] = 0;
                }
            }
        }

        return rows.OrderBy(r => r.Group, StringComparer.OrdinalIgnoreCase)
                   .ThenBy(r => r.Id, StringComparer.Ordinal)
                   .ToList();
    }

    private static void Write(string outPath, List<FeatureRow> rows)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(outPath));
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        var payload = new
        {
            generatedAt = DateTimeOffset.Now.ToString("O"),
            total = rows.Count,
            features = rows,
        };

        var json = JsonSerializer.Serialize(payload, new JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(outPath, json, new UTF8Encoding(false));
        Console.WriteLine("已写出 " + outPath + "（" + rows.Count + " 条）");
    }

    /// <summary>
    /// 校验清单：总数与实时注册表完全一致，每个条目都能解析回已注册能力，
    /// 不含 #x 填充行、不含 fixture- 占位值，id 唯一，参数值都是参数轴上真实的取样。
    /// </summary>
    private static int Verify(CapabilityRegistry registry, List<FeatureRow> rows, string outPath)
    {
        var problems = new List<string>();
        var problemCount = 0;

        void Problem(string message)
        {
            problemCount++;
            if (problems.Count < 50)
                problems.Add(message);
        }

        if (rows.Count == 0)
            Problem("功能点清单为空");

        var variantTotal = registry.VariantTotal();
        if (rows.Count != variantTotal)
            Problem($"内建展开 {rows.Count} 与注册表变体总数 {variantTotal} 不一致");

        if (!File.Exists(outPath))
        {
            Problem("清单文件缺失：" + outPath);
        }
        else
        {
            try
            {
                using var document = JsonDocument.Parse(File.ReadAllText(outPath));
                var root = document.RootElement;

                var fileTotal = root.TryGetProperty("total", out var totalElement) ? totalElement.GetInt32() : -1;
                if (fileTotal != rows.Count)
                    Problem($"清单与实时注册表不一致：文件 total {fileTotal} / 实际 {rows.Count}（请重新 --emit）");

                if (!root.TryGetProperty("features", out var features) || features.ValueKind != JsonValueKind.Array)
                {
                    Problem("清单缺少 features 数组");
                }
                else
                {
                    var seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    var fileCount = 0;
                    var axesCache = new Dictionary<string, IReadOnlyDictionary<string, IReadOnlyList<string>>>(
                        StringComparer.OrdinalIgnoreCase);

                    foreach (var element in features.EnumerateArray())
                    {
                        fileCount++;
                        var id = element.TryGetProperty("Id", out var idElement) ? idElement.GetString() ?? "" : "";
                        var entry = element.TryGetProperty("Entry", out var entryElement) ? entryElement.GetString() ?? "" : "";

                        if (!seenIds.Add(id))
                            Problem("重复 id：" + id);

                        if (id.Contains("#x", StringComparison.Ordinal))
                            Problem("仍含填充行 id：" + id);

                        if (entry.Length == 0)
                        {
                            Problem("缺少 Entry：" + id);
                            continue;
                        }

                        if (!axesCache.TryGetValue(entry, out var axes))
                        {
                            var descriptor = registry.Find(entry);
                            axes = descriptor is null
                                ? new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase)
                                : descriptor.Params
                                    .Where(p => p.EnumerableValues().Count > 1)
                                    .ToDictionary(p => p.Name, p => p.EnumerableValues(),
                                        StringComparer.OrdinalIgnoreCase);
                            axesCache[entry] = axes;
                        }

                        if (registry.Find(entry) is null)
                        {
                            Problem("entry 未注册：" + entry);
                            continue;
                        }

                        if (!element.TryGetProperty("Params", out var paramsElement)
                            || paramsElement.ValueKind != JsonValueKind.Object)
                        {
                            Problem("缺少 Params：" + id);
                            continue;
                        }

                        var paramNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                        foreach (var property in paramsElement.EnumerateObject())
                        {
                            paramNames.Add(property.Name);
                            var value = property.Value.GetString() ?? "";
                            if (value.Contains("fixture-", StringComparison.Ordinal))
                                Problem("仍含占位值：" + id + "." + property.Name + "=" + value);

                            if (!axes.TryGetValue(property.Name, out var values))
                            {
                                Problem("参数不在可穷举轴上：" + id + "." + property.Name);
                            }
                            else if (!values.Contains(value))
                            {
                                Problem("参数值不是真实取样：" + id + "." + property.Name + "=" + value);
                            }
                        }

                        foreach (var axisName in axes.Keys)
                        {
                            if (!paramNames.Contains(axisName))
                                Problem("参数组合不完整：" + id + " 缺少 " + axisName);
                        }
                    }

                    if (fileTotal != fileCount)
                        Problem($"文件 total {fileTotal} 与 features 条数 {fileCount} 不一致");
                }
            }
            catch (Exception ex) when (ex is IOException or JsonException)
            {
                Problem("清单解析失败：" + ex.Message);
            }
        }

        if (problemCount == 0)
        {
            Console.WriteLine($"校验通过：{rows.Count} 个功能点（全部来自真实参数轴）");
            return 0;
        }

        foreach (var problem in problems)
            Console.Error.WriteLine("  ! " + problem);
        if (problemCount > problems.Count)
            Console.Error.WriteLine($"  ! 另有 {problemCount - problems.Count} 条问题未列出");
        return 1;
    }

    private static int DryRun(CapabilityRegistry registry, List<FeatureRow> rows)
    {
        // 演练模式：仅核对 id 唯一与数量，不做落盘操作
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var duplicates = 0;

        foreach (var row in rows)
        {
            if (!seen.Add(row.Id))
                duplicates++;
        }

        var variantTotal = registry.VariantTotal();
        Console.WriteLine($"dryrun: {rows.Count} 条，重复 id {duplicates} 条，注册表变体总数 {variantTotal} 条");
        return duplicates == 0 && rows.Count == variantTotal ? 0 : 1;
    }

    private static string ReadString(string[] args, string flag, string fallback)
    {
        var index = Array.FindIndex(args, a => a.Equals(flag, StringComparison.OrdinalIgnoreCase));
        if (index < 0 || index + 1 >= args.Length)
            return fallback;
        return args[index + 1];
    }
}

/// <summary>清单中的一条功能点。</summary>
internal sealed record FeatureRow(
    string Id,
    string Ability,
    string Group,
    string Name,
    string Risk,
    IReadOnlyDictionary<string, string> Params,
    string Entry);
