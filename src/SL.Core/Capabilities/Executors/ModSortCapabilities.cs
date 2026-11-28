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
using SL.Core.Instances;

namespace SL.Core.Capabilities.Executors;

/// <summary>模组浏览域执行器：排序、关键字过滤、按加载器筛选（全部只读）。</summary>
public sealed class ModSortCapabilities : IExecutor
{
    /// <inheritdoc />
    public string Group => "mods";

    /// <inheritdoc />
    public IEnumerable<CapabilityDescriptor> Describe()
    {
        yield return new CapabilityDescriptor(
            "mod.sort",
            Group,
            "模组列表排序",
            "按名称、体积、修改时间或加载器排列模组，只影响展示顺序。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id，留空使用最近使用的实例"),
                CapabilityParam.Choice("by", new[] { "name", "size", "updated", "loader" }, "name", "排序依据"),
                CapabilityParam.Choice("order", new[] { "asc", "desc" }, "asc", "升序或降序"),
                CapabilityParam.Bool("includeDisabled", true, "把已停用的模组也放进结果"),
            });

        yield return new CapabilityDescriptor(
            "mod.search",
            Group,
            "按关键字搜索模组",
            "在文件名、模组 id、显示名中查找关键字。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("keyword", true, "关键字"),
                CapabilityParam.Text("instanceId", false, "实例 id，留空使用最近使用的实例"),
                CapabilityParam.Choice("field", new[] { "all", "fileName", "modId", "name" }, "all", "匹配字段"),
                CapabilityParam.Bool("caseSensitive", false, "区分大小写"),
            });

        yield return new CapabilityDescriptor(
            "mod.filterLoader",
            Group,
            "按加载器筛选模组",
            "列出属于指定加载器（Fabric / Forge / NeoForge / Quilt / 未识别）的模组。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id，留空使用最近使用的实例"),
                CapabilityParam.Choice("loader",
                    new[] { "fabric", "forge", "neoforge", "quilt", "unknown" }, "fabric", "目标加载器"),
                CapabilityParam.Bool("includeDisabled", true, "把已停用的模组也放进结果"),
            });
    }

    /// <inheritdoc />
    public Task<CapabilityResult> ExecuteAsync(CapabilityContext context)
    {
        return context.CapabilityId.ToLowerInvariant() switch
        {
            "mod.sort" => Task.FromResult(Sort(context)),
            "mod.search" => Task.FromResult(Search(context)),
            "mod.filterloader" => Task.FromResult(FilterLoader(context)),
            _ => Task.FromResult(CapabilityResult.Fail("CAP_UNSUPPORTED", "未实现：" + context.CapabilityId)),
        };
    }

    // ------------------------------------------------------------ 排序

    private static CapabilityResult Sort(CapabilityContext context)
    {
        var modsDir = ModSupport.ModsDir(context, out var instanceId);
        if (modsDir.Length == 0)
            return CapabilityResult.Fail("MOD_NO_INSTANCE", "未找到可用实例，请先安装或指定 instanceId");

        var by = context.Get("by", "name").ToLowerInvariant();
        if (by is not ("name" or "size" or "updated" or "loader"))
            return CapabilityResult.Fail("MOD_BAD_KEY", "by 只能是 name / size / updated / loader");

        var descending = string.Equals(context.Get("order", "asc"), "desc", StringComparison.OrdinalIgnoreCase);
        var includeDisabled = context.GetBool("includeDisabled", true);

        var mods = ModSupport.SafeListMods(instanceId);
        var needMeta = by is "name" or "loader";
        var rows = new List<(ModInfo Info, ModDescriptor? Meta)>();

        foreach (var info in mods)
        {
            if (!includeDisabled && !info.Enabled)
                continue;
            rows.Add((info, needMeta ? ModSupport.Describe(modsDir, info.FileName) : null));
        }

        if (rows.Count == 0)
            return CapabilityResult.Success("这个实例没有可排序的模组");

        IEnumerable<(ModInfo Info, ModDescriptor? Meta)> ordered = by switch
        {
            "size" => rows.OrderBy(r => r.Info.SizeBytes),
            "updated" => rows.OrderBy(r => r.Info.ModifiedAt),
            "loader" => rows.OrderBy(r => r.Meta?.Loader ?? "unknown", StringComparer.OrdinalIgnoreCase),
            _ => rows.OrderBy(r => r.Meta?.Name ?? r.Info.BaseName, StringComparer.OrdinalIgnoreCase),
        };

        if (descending)
            ordered = ordered.Reverse();

        var lines = new List<string>();
        var index = 0;
        foreach (var row in ordered)
        {
            index++;
            if (index > 12)
            {
                lines.Add("……");
                break;
            }

            var state = row.Info.Enabled ? "" : "（已停用）";
            lines.Add(index.ToString(CultureInfo.InvariantCulture) + ". "
                      + row.Info.BaseName + state + "，" + ModSupport.SizeText(row.Info.SizeBytes));
        }

        var direction = descending ? "降序" : "升序";
        return CapabilityResult.Success(
            "按 " + by + " " + direction + "排列 " + rows.Count.ToString(CultureInfo.InvariantCulture)
            + " 个模组：" + string.Join("；", lines));
    }

    // ------------------------------------------------------------ 关键字搜索

    private static CapabilityResult Search(CapabilityContext context)
    {
        var modsDir = ModSupport.ModsDir(context, out var instanceId);
        if (modsDir.Length == 0)
            return CapabilityResult.Fail("MOD_NO_INSTANCE", "未找到可用实例，请先安装或指定 instanceId");

        var keyword = context.Get("keyword").Trim();
        if (keyword.Length == 0)
            return CapabilityResult.Fail("MOD_NO_KEYWORD", "缺少搜索关键字");

        var field = context.Get("field", "all").ToLowerInvariant();
        if (field is not ("all" or "filename" or "modid" or "name"))
            return CapabilityResult.Fail("MOD_BAD_FIELD", "field 只能是 all / fileName / modId / name");

        var comparison = context.GetBool("caseSensitive", false)
            ? StringComparison.Ordinal
            : StringComparison.OrdinalIgnoreCase;

        var mods = ModSupport.SafeListMods(instanceId);
        var needMeta = field is "all" or "modid" or "name";
        var hits = new List<string>();

        foreach (var info in mods)
        {
            var matched = false;
            if (field is "all" or "filename")
                matched = info.FileName.Contains(keyword, comparison);

            if (!matched && needMeta)
            {
                var meta = ModSupport.Describe(modsDir, info.FileName);
                if (meta is not null)
                {
                    var idHit = meta.ModId.Contains(keyword, comparison);
                    var nameHit = meta.Name.Contains(keyword, comparison);
                    matched = field switch
                    {
                        "modid" => idHit,
                        "name" => nameHit,
                        _ => idHit || nameHit,
                    };
                }
            }

            if (matched)
                hits.Add(info.BaseName + (info.Enabled ? "" : "（已停用）"));
        }

        if (hits.Count == 0)
        {
            return CapabilityResult.Success(
                "没有匹配「" + keyword + "」的模组（共扫描 "
                + mods.Count.ToString(CultureInfo.InvariantCulture) + " 个）");
        }

        return CapabilityResult.Success(
            "匹配「" + keyword + "」的模组 " + hits.Count.ToString(CultureInfo.InvariantCulture)
            + " 个：" + ModSupport.Brief(hits, 8));
    }

    // ------------------------------------------------------------ 加载器筛选

    private static CapabilityResult FilterLoader(CapabilityContext context)
    {
        var modsDir = ModSupport.ModsDir(context, out var instanceId);
        if (modsDir.Length == 0)
            return CapabilityResult.Fail("MOD_NO_INSTANCE", "未找到可用实例，请先安装或指定 instanceId");

        var loader = context.Get("loader", "fabric").ToLowerInvariant();
        if (loader is not ("fabric" or "forge" or "neoforge" or "quilt" or "unknown"))
            return CapabilityResult.Fail("MOD_BAD_LOADER", "loader 只能是 fabric / forge / neoforge / quilt / unknown");

        var includeDisabled = context.GetBool("includeDisabled", true);
        var mods = ModSupport.SafeListMods(instanceId);
        var hits = new List<string>();

        foreach (var info in mods)
        {
            if (!includeDisabled && !info.Enabled)
                continue;

            var meta = ModSupport.Describe(modsDir, info.FileName);
            var actual = string.IsNullOrWhiteSpace(meta?.Loader) ? "unknown" : meta!.Loader.ToLowerInvariant();
            if (!actual.Equals(loader, StringComparison.OrdinalIgnoreCase))
                continue;

            hits.Add(info.BaseName + (info.Enabled ? "" : "（已停用）"));
        }

        if (hits.Count == 0)
            return CapabilityResult.Success("没有属于 " + loader + " 的模组");

        return CapabilityResult.Success(
            loader + " 模组 " + hits.Count.ToString(CultureInfo.InvariantCulture) + " 个：" + ModSupport.Brief(hits, 8));
    }
}
