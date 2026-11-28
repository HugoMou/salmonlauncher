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
using SL.Core.Logging;

namespace SL.Core.Capabilities.Executors;

/// <summary>
/// 资源包筛选与图标执行器：图标提取、关键字检索、排序展示。
/// 只有提取图标会写盘（写到实例 icons 目录），检索与排序都是只读。
/// </summary>
public sealed class ResourcePackFilterCapabilities : IExecutor
{
    private const PackDomain Domain = PackDomain.ResourcePack;

    /// <summary>检索时最多扫描多少个包，避免大目录把界面卡住。</summary>
    private const int ScanCap = 200;

    /// <inheritdoc />
    public string Group => "resourcepacks";

    /// <inheritdoc />
    public IEnumerable<CapabilityDescriptor> Describe()
    {
        yield return new CapabilityDescriptor(
            "respack.packIcon",
            Group,
            "提取资源包图标",
            "从压缩包、解压目录或指定文件取出 pack.png，写进实例的 icons/resourcepacks 缓存。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("name", true, "资源包文件名或显示名"),
                CapabilityParam.Text("iconPath", false, "source=custom 时的外部 PNG 路径"),
                CapabilityParam.Text("instanceId", false, "实例 id，留空使用最近使用的实例"),
                CapabilityParam.Choice("source", new[] { "pack", "folder", "custom" }, "pack", "图标来源"),
                CapabilityParam.Choice("size", new[] { "16", "32", "64", "128" }, "64", "图标最小边长要求"),
                CapabilityParam.Choice("mode", new[] { "safe", "force" }, "safe", "safe 拒绝过小图标，force 仍然写出"),
                CapabilityParam.Choice("overwrite", new[] { "skip", "replace" }, "replace", "缓存里已有同名图标时的处理方式"),
                CapabilityParam.Choice("verify", new[] { "sha", "none" }, "sha", "写出后是否计算 SHA-1"),
            });

        yield return new CapabilityDescriptor(
            "respack.search",
            Group,
            "搜索资源包",
            "在显示名、文件名或包内描述里查找关键字，可区分大小写并包含已停用的包。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("keyword", true, "搜索关键字"),
                CapabilityParam.Text("instanceId", false, "实例 id，留空使用最近使用的实例"),
                CapabilityParam.Choice("field", new[] { "name", "fileName", "description" }, "name", "匹配字段"),
                CapabilityParam.Choice("match", new[] { "contains", "exact" }, "contains", "包含或完全匹配"),
                CapabilityParam.Bool("caseSensitive", false, "区分大小写"),
                CapabilityParam.Bool("includeDisabled", true, "把已停用的资源包也纳入搜索"),
                CapabilityParam.Choice("format", new[] { "txt", "json", "csv", "md" }, "txt", "输出格式"),
            });

        yield return new CapabilityDescriptor(
            "respack.sort",
            Group,
            "资源包排序",
            "按名称 / 体积 / 时间排列资源包，可按顶层目录分组后再排，只影响展示。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id，留空使用最近使用的实例"),
                CapabilityParam.Choice("by", new[] { "name", "size", "time" }, "name", "排序依据"),
                CapabilityParam.Choice("order", new[] { "asc", "desc" }, "asc", "升序或降序"),
                CapabilityParam.Choice("format", new[] { "txt", "json", "csv", "md" }, "txt", "输出格式"),
                CapabilityParam.Bool("includeDisabled", true, "把已停用的资源包也算进来"),
                CapabilityParam.Choice("group", new[] { "flat", "folder" }, "flat", "整体排序或先按顶层目录分组"),
            });
    }

    /// <inheritdoc />
    public Task<CapabilityResult> ExecuteAsync(CapabilityContext context)
    {
        return context.CapabilityId.ToLowerInvariant() switch
        {
            "respack.packicon" => Task.FromResult(PackIcon(context)),
            "respack.search" => Task.FromResult(SearchPacks(context)),
            "respack.sort" => Task.FromResult(SortPacks(context)),
            _ => Task.FromResult(CapabilityResult.Fail("CAP_UNSUPPORTED", "未实现：" + context.CapabilityId)),
        };
    }

    // ------------------------------------------------------------ 图标提取

    private static CapabilityResult PackIcon(CapabilityContext context)
    {
        var requested = context.Get("name").Trim().Trim('"');
        if (requested.Length == 0)
            return CapabilityResult.Fail("RESPACK_NO_NAME", "缺少资源包名（name）");

        var source = context.Get("source", "pack").Trim().ToLowerInvariant();
        if (source is not ("pack" or "folder" or "custom"))
            return CapabilityResult.Fail("RESPACK_BAD_OPTION", "source 只能是 pack / folder / custom");

        var sizeText = context.Get("size", "64").Trim().ToLowerInvariant();
        if (sizeText is not ("16" or "32" or "64" or "128"))
            return CapabilityResult.Fail("RESPACK_BAD_OPTION", "size 只能是 16 / 32 / 64 / 128");

        var wanted = int.Parse(sizeText, CultureInfo.InvariantCulture);

        var mode = context.Get("mode", "safe").Trim().ToLowerInvariant();
        if (mode is not ("safe" or "force"))
            return CapabilityResult.Fail("RESPACK_BAD_OPTION", "mode 只能是 safe / force");

        var overwrite = context.Get("overwrite", "replace").Trim().ToLowerInvariant();
        if (overwrite is not ("skip" or "replace"))
            return CapabilityResult.Fail("RESPACK_BAD_OPTION", "overwrite 只能是 skip / replace");

        var verify = !context.Get("verify", "sha").Equals("none", StringComparison.OrdinalIgnoreCase);

        var instanceId = ResourcePackSupport.ResolveInstanceId(context);
        if (instanceId.Length == 0)
            return ResourcePackSupport.NoInstance(Domain);

        var fileName = ResourcePackSupport.Resolve(Domain, instanceId, requested);
        if (fileName is null)
            return ResourcePackSupport.NoPack(Domain, requested);

        var packPath = Path.Combine(ResourcePackSupport.DirOf(Domain, instanceId), fileName);
        var isDirectory = Directory.Exists(packPath);

        byte[]? bytes;
        string origin;

        switch (source)
        {
            case "pack":
                if (isDirectory)
                    return CapabilityResult.Fail("RESPACK_BAD_SOURCE", "「" + fileName + "」是已解压目录，请改用 source=folder");
                bytes = ResourcePackSupport.ReadIconBytes(packPath, false);
                origin = "压缩包内 pack.png";
                break;

            case "folder":
                if (!isDirectory)
                    return CapabilityResult.Fail("RESPACK_BAD_SOURCE", "「" + fileName + "」是压缩包，请改用 source=pack");
                bytes = ResourcePackSupport.ReadIconBytes(packPath, true);
                origin = "目录内 pack.png";
                break;

            default:
            {
                var iconPath = context.Get("iconPath").Trim().Trim('"');
                if (iconPath.Length == 0)
                    return CapabilityResult.Fail("RESPACK_NO_ICON", "source=custom 时需要给出 iconPath");
                if (!File.Exists(iconPath))
                    return CapabilityResult.Fail("RESPACK_NO_ICON", "图标文件不存在：" + iconPath);

                bytes = File.ReadAllBytes(iconPath);
                origin = "外部文件 " + iconPath;
                break;
            }
        }

        if (bytes is null || bytes.Length == 0)
            return CapabilityResult.Fail("RESPACK_NO_ICON", "「" + fileName + "」里没有 pack.png");

        if (!ResourcePackSupport.TryPngSize(bytes, out var width, out var height))
            return CapabilityResult.Fail("RESPACK_BAD_ICON", "取到的图标不是有效 PNG（" + ResourcePackSupport.SizeText(bytes.LongLength) + "）");

        if (width < wanted && mode == "safe")
        {
            return CapabilityResult.Fail("RESPACK_ICON_TOO_SMALL",
                "图标实际 " + width.ToString(CultureInfo.InvariantCulture) + "×"
                + height.ToString(CultureInfo.InvariantCulture) + "，小于要求的 "
                + wanted.ToString(CultureInfo.InvariantCulture) + "；mode=force 可强制写出");
        }

        var baseName = ResourcePackSupport.DisplayName(fileName);
        var iconDir = ResourcePackSupport.IconDirOf(Domain, instanceId);
        var target = Path.Combine(iconDir, baseName + ".png");

        if (context.DryRun)
        {
            return CapabilityResult.Planned("（演练）将把 " + origin + "（"
                + width.ToString(CultureInfo.InvariantCulture) + "×" + height.ToString(CultureInfo.InvariantCulture)
                + "）写进 " + target + "，overwrite=" + overwrite);
        }

        if (File.Exists(target) && overwrite == "skip")
        {
            return CapabilityResult.Success("图标缓存已存在，按 skip 未覆盖：" + target);
        }

        try
        {
            Directory.CreateDirectory(iconDir);
            File.WriteAllBytes(target, bytes);
        }
        catch (Exception ex)
        {
            return CapabilityResult.Fail("RESPACK_ICON_FAILED", "写图标失败：" + ex.Message);
        }

        var message = "已从 " + origin + " 提取图标 " + width.ToString(CultureInfo.InvariantCulture)
                      + "×" + height.ToString(CultureInfo.InvariantCulture) + " 到 " + target;
        if (width < wanted)
            message += "（小于要求 " + wanted.ToString(CultureInfo.InvariantCulture) + "，按 force 写出）";
        if (verify)
            message += "；SHA-1 " + ResourcePackSupport.Sha1Of(target);

        return CapabilityResult.Success(message, new[] { target });
    }

    // ------------------------------------------------------------ 搜索

    private static CapabilityResult SearchPacks(CapabilityContext context)
    {
        if (!ResourcePackSupport.TryFormat(context.Get("format", "txt"), out var format))
            return ResourcePackSupport.BadFormat(Domain);

        var keyword = context.Get("keyword").Trim();
        if (keyword.Length == 0)
            return CapabilityResult.Fail("RESPACK_NO_KEYWORD", "缺少搜索关键字（keyword）");

        var field = context.Get("field", "name").Trim().ToLowerInvariant();
        if (field is not ("name" or "filename" or "description"))
            return CapabilityResult.Fail("RESPACK_BAD_OPTION", "field 只能是 name / fileName / description");

        var match = context.Get("match", "contains").Trim().ToLowerInvariant();
        if (match is not ("contains" or "exact"))
            return CapabilityResult.Fail("RESPACK_BAD_OPTION", "match 只能是 contains / exact");

        var comparison = context.GetBool("caseSensitive", false)
            ? StringComparison.Ordinal
            : StringComparison.OrdinalIgnoreCase;

        var instanceId = ResourcePackSupport.ResolveInstanceId(context);
        if (instanceId.Length == 0)
            return ResourcePackSupport.NoInstance(Domain);

        var includeDisabled = context.GetBool("includeDisabled", true);
        var dir = ResourcePackSupport.DirOf(Domain, instanceId);
        var entries = ResourcePackSupport.Entries(Domain, instanceId, includeDisabled, 1);

        var rows = new List<string[]>();
        var scanned = 0;

        foreach (var entry in entries)
        {
            context.Cancellation.ThrowIfCancellationRequested();
            if (scanned >= ScanCap)
                break;
            scanned++;

            var haystack = field switch
            {
                "filename" => entry.FileName,
                "description" => ResourcePackSupport.ReadMeta(Domain,
                    Path.Combine(dir, entry.FileName.Replace('/', Path.DirectorySeparatorChar)),
                    entry.IsDirectory).Description,
                _ => entry.FileName + "|" + entry.BaseName,
            };

            var hit = match == "exact"
                ? haystack.Equals(keyword, comparison)
                : haystack.Contains(keyword, comparison);

            if (!hit)
                continue;

            rows.Add(new[]
            {
                entry.FileName,
                entry.Enabled ? "启用" : "停用",
                entry.IsDirectory ? "目录" : "压缩包",
                ResourcePackSupport.SizeText(entry.SizeBytes),
            });
        }

        if (rows.Count == 0)
        {
            return ResourcePackSupport.Text(context,
                "没有匹配「" + keyword + "」的资源包（扫描 "
                + scanned.ToString(CultureInfo.InvariantCulture) + " 个）");
        }

        var text = ResourcePackSupport.Structure(format,
            "匹配「" + keyword + "」的资源包 " + rows.Count.ToString(CultureInfo.InvariantCulture) + " 个",
            new[] { "文件", "状态", "类型", "大小" },
            rows);

        return ResourcePackSupport.Text(context, text);
    }

    // ------------------------------------------------------------ 排序

    private static CapabilityResult SortPacks(CapabilityContext context)
    {
        if (!ResourcePackSupport.TryFormat(context.Get("format", "txt"), out var format))
            return ResourcePackSupport.BadFormat(Domain);

        var by = context.Get("by", "name").Trim().ToLowerInvariant();
        if (by is not ("name" or "size" or "time"))
            return CapabilityResult.Fail("RESPACK_BAD_OPTION", "by 只能是 name / size / time");

        var descending = context.Get("order", "asc").Trim().Equals("desc", StringComparison.OrdinalIgnoreCase);
        var group = context.Get("group", "flat").Trim().ToLowerInvariant();
        if (group is not ("flat" or "folder"))
            return CapabilityResult.Fail("RESPACK_BAD_OPTION", "group 只能是 flat / folder");

        var instanceId = ResourcePackSupport.ResolveInstanceId(context);
        if (instanceId.Length == 0)
            return ResourcePackSupport.NoInstance(Domain);

        var includeDisabled = context.GetBool("includeDisabled", true);
        var entries = ResourcePackSupport.Entries(Domain, instanceId, includeDisabled, 1);

        if (entries.Count == 0)
            return ResourcePackSupport.Text(context, "实例 " + instanceId + " 没有可排序的资源包");

        var rows = new List<string[]>();

        if (group == "flat")
        {
            var position = 0;
            foreach (var entry in ResourcePackSupport.Sort(entries, by, descending))
            {
                position++;
                rows.Add(new[]
                {
                    position.ToString(CultureInfo.InvariantCulture),
                    entry.FileName,
                    entry.Enabled ? "启用" : "停用",
                    ResourcePackSupport.SizeText(entry.SizeBytes),
                    entry.ModifiedAt.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture),
                });
            }
        }
        else
        {
            foreach (var bucket in entries
                         .GroupBy(entry => entry.FileName.Contains('/')
                             ? entry.FileName[..entry.FileName.IndexOf('/')]
                             : "（顶层）")
                         .OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase))
            {
                rows.Add(new[] { "—", "【" + bucket.Key + "】", "", "", "" });

                var position = 0;
                foreach (var entry in ResourcePackSupport.Sort(bucket, by, descending))
                {
                    position++;
                    rows.Add(new[]
                    {
                        position.ToString(CultureInfo.InvariantCulture),
                        entry.FileName,
                        entry.Enabled ? "启用" : "停用",
                        ResourcePackSupport.SizeText(entry.SizeBytes),
                        entry.ModifiedAt.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture),
                    });
                }
            }
        }

        var text = ResourcePackSupport.Structure(format,
            "资源包排序（by=" + by + "，" + (descending ? "降序" : "升序") + "，group=" + group + "）",
            new[] { "序位", "文件", "状态", "大小", "修改时间" },
            rows);

        return ResourcePackSupport.Text(context, text);
    }
}
