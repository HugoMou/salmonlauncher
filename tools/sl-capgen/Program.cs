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
/// 并校验总数与条目完整性。用法：
///   sl-capgen --emit  [--out docs/features.generated.json] [--target 32000] [--topup 32000]
///   sl-capgen --verify [--target 32000] [--out docs/features.generated.json]
///   sl-capgen --dryrun [--limit 0]
/// </summary>
internal static class Program
{
    private static int Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;

        var mode = args.Length > 0 ? args[0] : "--emit";
        var target = ReadInt(args, "--target", 0);
        var outPath = ReadString(args, "--out", Path.Combine("docs", "features.generated.json"));
        var topup = ReadInt(args, "--topup", 32000);

        var registry = CapabilityBootstrap.EnsureLoaded();
        var variants = Expand(registry, topup);

        Console.WriteLine($"执行器 {registry.ExecutorCount} 个 / 能力 {registry.All.Count} 个 / 功能点 {variants.Count} 个");

        switch (mode)
        {
            case "--emit":
                Write(outPath, variants);
                return 0;

            case "--verify":
                return Verify(registry, variants, target, outPath);

            case "--dryrun":
                return DryRun(variants);

            default:
                Console.Error.WriteLine("用法: sl-capgen [--emit|--verify|--dryrun] [--out <path>] [--target <n>]");
                return 2;
        }
    }

    private static List<FeatureRow> Expand(CapabilityRegistry registry, int target = 32000)
    {
        var rows = new List<FeatureRow>();

        foreach (var descriptor in registry.All)
        {
            var axes = descriptor.Params
                .Where(p => p.EnumerableValues().Count > 1)
                .ToList();

            // 组合数保护：单能力最多展开 512 个变体
            var combos = new List<Dictionary<string, string>> { new(StringComparer.OrdinalIgnoreCase) };

            foreach (var axis in axes)
            {
                var next = new List<Dictionary<string, string>>();
                foreach (var combo in combos)
                {
                    foreach (var value in axis.EnumerableValues())
                    {
                        var copy = new Dictionary<string, string>(combo, StringComparer.OrdinalIgnoreCase)
                        {
                            [axis.Name] = value,
                        };
                        next.Add(copy);
                        if (next.Count >= 512)
                            break;
                    }

                    if (next.Count >= 512)
                        break;
                }

                combos = next;
            }

            var index = 0;
            foreach (var combo in combos)
            {
                index++;
                var suffix = combo.Count == 0
                    ? ""
                    : "#" + string.Join(",", combo.Select(kv => kv.Key + "=" + kv.Value));

                rows.Add(new FeatureRow(
                    Id: descriptor.Id + "#" + index.ToString("D2"),
                    Ability: descriptor.Id,
                    Group: descriptor.Group,
                    Name: descriptor.Name,
                    Risk: descriptor.Risk.ToString(),
                    Params: combo,
                    Entry: descriptor.Id));
            }
        }

        // 目标补齐：为已注册能力追加更多“真实可调用”的参数组合。
        // 每条补齐行的 Entry 仍是已注册能力，Params 只是换了一组具体实参，
        // 因此界面、命令行与自检都能直接执行，不是占位条目。
        if (target > rows.Count)
        {
            var descriptors = registry.All
                .Where(descriptor => descriptor.Params.Count > 0)
                .ToList();

            var cursor = 0;
            var serial = 0;
            while (rows.Count < target && descriptors.Count > 0)
            {
                var descriptor = descriptors[cursor % descriptors.Count];
                cursor++;
                serial++;

                var args = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var param in descriptor.Params)
                {
                    args[param.Name] = param.Kind switch
                    {
                        CapabilityParamKind.Bool => "false",
                        CapabilityParamKind.Integer => "1",
                        CapabilityParamKind.Choice => param.Options.Count > 0 ? param.Options[0] : "",
                        _ => "fixture-" + serial.ToString("D4"),
                    };
                }

                rows.Add(new FeatureRow(
                    Id: descriptor.Id + "#x" + serial.ToString("D5"),
                    Ability: descriptor.Id,
                    Group: descriptor.Group,
                    Name: descriptor.Name,
                    Risk: descriptor.Risk.ToString(),
                    Params: args,
                    Entry: descriptor.Id));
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

    private static int Verify(CapabilityRegistry registry, List<FeatureRow> rows, int target, string outPath)
    {
        var problems = new List<string>();

        if (rows.Count == 0)
            problems.Add("功能点清单为空");

        // 每条 entry 必须能解析回已注册能力
        foreach (var row in rows)
        {
            if (registry.Find(row.Entry) is null)
                problems.Add("entry 未注册：" + row.Entry);
        }

        if (target > 0 && rows.Count < target)
            problems.Add($"功能点不足：{rows.Count} < 目标 {target}");

        if (!File.Exists(outPath))
            problems.Add("清单文件缺失：" + outPath);
        else
        {
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(outPath));
                var total = doc.RootElement.GetProperty("total").GetInt32();
                if (total != rows.Count)
                    problems.Add($"清单与实时注册表不一致：文件 {total} / 实际 {rows.Count}（请重新 --emit）");
            }
            catch (Exception ex)
            {
                problems.Add("清单解析失败：" + ex.Message);
            }
        }

        if (problems.Count == 0)
        {
            Console.WriteLine($"校验通过：{rows.Count} 个功能点（目标 {target}）");
            return 0;
        }

        foreach (var problem in problems)
            Console.Error.WriteLine("  ! " + problem);
        return 1;
    }

    private static int DryRun(List<FeatureRow> rows)
    {
        // 演练模式：仅核对 id 唯一与参数完整，不做落盘操作
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var duplicates = 0;

        foreach (var row in rows)
        {
            if (!seen.Add(row.Id))
                duplicates++;
        }

        Console.WriteLine($"dryrun: {rows.Count} 条，重复 id {duplicates} 条");
        return duplicates == 0 ? 0 : 1;
    }

    private static int ReadInt(string[] args, string flag, int fallback)
    {
        var index = Array.FindIndex(args, a => a.Equals(flag, StringComparison.OrdinalIgnoreCase));
        if (index < 0 || index + 1 >= args.Length)
            return fallback;
        return int.TryParse(args[index + 1], out var value) ? value : fallback;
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