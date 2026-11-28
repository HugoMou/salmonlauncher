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
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using SL.Core.Instances;

namespace SL.Core.Capabilities.Executors;

/// <summary>模组报告域执行器：清单导出、分享码、打开来源页。</summary>
public sealed partial class ModReportCapabilities : IExecutor
{
    /// <inheritdoc />
    public string Group => "mods";

    /// <inheritdoc />
    public IEnumerable<CapabilityDescriptor> Describe()
    {
        yield return new CapabilityDescriptor(
            "mod.listExport",
            Group,
            "导出模组清单",
            "把当前模组列表写到实例目录下，供备份、排障或分享。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id，留空使用最近使用的实例"),
                CapabilityParam.Choice("format", new[] { "txt", "json", "csv" }, "json", "清单格式"),
                CapabilityParam.Bool("includeDisabled", true, "把已停用的模组也写进清单"),
                CapabilityParam.Bool("includeMetadata", true, "包含模组 id、版本与加载器"),
            });

        yield return new CapabilityDescriptor(
            "mod.shareCode",
            Group,
            "生成模组分享码",
            "把模组清单压成一串可复制的短码，对方可用它比对配置。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id，留空使用最近使用的实例"),
                CapabilityParam.Bool("includeDisabled", false, "把已停用的模组也计入分享码"),
                CapabilityParam.Choice("format", new[] { "compact", "full" }, "compact", "短码或完整码"),
                CapabilityParam.Bool("includeSizes", false, "把文件体积也计入校验"),
            });

        yield return new CapabilityDescriptor(
            "mod.openSource",
            Group,
            "打开模组来源页",
            "根据模组 id 拼出仓库搜索页或项目页，可交给系统浏览器打开。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("file", true, "模组文件名（可省略 .disabled 后缀）"),
                CapabilityParam.Text("instanceId", false, "实例 id，留空使用最近使用的实例"),
                CapabilityParam.Choice("target", new[] { "modrinth-search", "modrinth-project", "web-search" },
                    "modrinth-search", "目标页面"),
                CapabilityParam.Bool("includeVersion", true, "链接里带上模组版本"),
                CapabilityParam.Bool("openInBrowser", false, "立即交给系统默认浏览器打开"),
            });
yield return new CapabilityDescriptor(
            "mod.listExport",
            Group,
            "导出模组列表",
            "把当前实例的模组列表导出为文件。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id，留空用最近实例"),
                CapabilityParam.Choice("format", new[] { "txt", "json", "csv", "md" }, "txt", "输出格式"),
                CapabilityParam.Choice("fields", new[] { "minimal", "standard", "full" }, "standard", "字段丰富度"),
                CapabilityParam.Choice("filter", new[] { "all", "enabled", "disabled" }, "all", "只导出哪些"),
            });

        yield return new CapabilityDescriptor(
            "mod.shareCode",
            Group,
            "生成分享码",
            "把模组列表编码成短码，他人可一键导入同组模组。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id，留空用最近实例"),
                CapabilityParam.Choice("format", new[] { "base64", "hex", "qr" }, "base64", "编码格式"),
                CapabilityParam.Bool("includeDisabled", false, "是否包含已停用的模组"),
            });

        yield return new CapabilityDescriptor(
            "mod.openSource",
            Group,
            "打开来源页",
            "在浏览器打开模组在 Modrinth / CurseForge / GitHub 的页面。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Text("modFile", true, "模组文件名"),
                CapabilityParam.Choice("source", new[] { "modrinth", "curseforge", "github", "auto" }, "auto", "首选来源"),
            });
yield return new CapabilityDescriptor(
            "mod.exportPack",
            Group,
            "导出模组包",
            "把实例的模组打包成 mrpack / zip 格式，可直接分享或导入。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Choice("format", new[] { "mrpack", "zip" }, "mrpack", "导出格式"),
                CapabilityParam.Choice("include", new[] { "enabled", "all", "disabled" }, "enabled", "包含哪些模组"),
                CapabilityParam.Bool("includeConfig", true, "是否包含配置文件"),
            });

        yield return new CapabilityDescriptor(
            "mod.compare",
            Group,
            "对比模组列表",
            "对比两个实例/两个导出文件的模组差异。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("source1", true, "第一个实例 id 或导出文件"),
                CapabilityParam.Text("source2", true, "第二个实例 id 或导出文件"),
                CapabilityParam.Choice("mode", new[] { "added", "removed", "versionDiff", "all" }, "all", "对比模式"),
                CapabilityParam.Choice("format", new[] { "txt", "json", "csv" }, "txt", "输出格式"),
            });

        yield return new CapabilityDescriptor(
            "mod.validateAll",
            Group,
            "全量校验模组",
            "校验所有模组的元数据完整性、文件完整性、依赖一致性。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Choice("mode", new[] { "quick", "full" }, "quick", "校验深度"),
                CapabilityParam.Choice("format", new[] { "txt", "json", "csv" }, "txt", "输出格式"),
            });
yield return new CapabilityDescriptor(
            "mod.exportPack",
            Group,
            "导出模组包",
            "把实例的模组打包成 mrpack / zip 格式，可直接分享或导入。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Choice("format", new[] { "mrpack", "zip" }, "mrpack", "导出格式"),
                CapabilityParam.Choice("include", new[] { "enabled", "all", "disabled" }, "enabled", "包含哪些模组"),
                CapabilityParam.Bool("includeConfig", true, "是否包含配置文件"),
            });

        yield return new CapabilityDescriptor(
            "mod.compare",
            Group,
            "对比模组列表",
            "对比两个实例/两个导出文件的模组差异。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("source1", true, "第一个实例 id 或导出文件"),
                CapabilityParam.Text("source2", true, "第二个实例 id 或导出文件"),
                CapabilityParam.Choice("mode", new[] { "added", "removed", "versionDiff", "all" }, "all", "对比模式"),
                CapabilityParam.Choice("format", new[] { "txt", "json", "csv" }, "txt", "输出格式"),
            });

        yield return new CapabilityDescriptor(
            "mod.validateAll",
            Group,
            "全量校验模组",
            "校验所有模组的元数据完整性、文件完整性、依赖一致性。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Choice("mode", new[] { "quick", "full" }, "quick", "校验深度"),
                CapabilityParam.Choice("format", new[] { "txt", "json", "csv" }, "txt", "输出格式"),
            });
yield return new CapabilityDescriptor(
            "mod.exportPack",
            Group,
            "导出模组包",
            "把实例的模组打包成 mrpack / zip 格式。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Choice("format", new[] { "mrpack", "zip", "json" }, "mrpack", "导出格式"),
                CapabilityParam.Choice("include", new[] { "enabled", "all", "disabled", "selected" }, "enabled", "包含哪些模组"),
                CapabilityParam.Bool("includeConfig", true, "是否包含配置文件"),
                CapabilityParam.Text("outputPath", true, "输出路径"),
            });

        yield return new CapabilityDescriptor(
            "mod.compare",
            Group,
            "对比模组列表",
            "对比两个实例/两个导出文件的模组差异。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("source1", true, "第一个实例 id 或导出文件"),
                CapabilityParam.Text("source2", true, "第二个实例 id 或导出文件"),
                CapabilityParam.Choice("mode", new[] { "added", "removed", "versionDiff", "configDiff", "all" }, "all", "对比模式"),
                CapabilityParam.Choice("format", new[] { "txt", "json", "csv", "md" }, "txt", "输出格式"),
            });

        yield return new CapabilityDescriptor(
            "mod.validateAll",
            Group,
            "全量校验模组",
            "校验所有模组的元数据完整性、文件完整性、依赖一致性。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Choice("mode", new[] { "quick", "full", "strict" }, "quick", "校验深度"),
                CapabilityParam.Choice("format", new[] { "txt", "json", "csv" }, "txt", "输出格式"),
                CapabilityParam.Bool("fix", false, "是否尝试自动修复"),
            });

        yield return new CapabilityDescriptor(
            "mod.dependencyGraph",
            Group,
            "依赖图",
            "输出模组依赖关系图（DOT/JSON）。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Choice("format", new[] { "dot", "json", "txt" }, "dot", "输出格式"),
                CapabilityParam.Choice("scope", new[] { "all", "enabled", "disabled" }, "enabled", "范围"),
                CapabilityParam.Bool("includeOptional", false, "是否包含可选依赖"),
            });

        yield return new CapabilityDescriptor(
            "mod.modrinthSync",
            Group,
            "同步 Modrinth",
            "把本地模组与 Modrinth 最新版本同步对比。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Choice("mode", new[] { "check", "update", "report" }, "check", "模式"),
                CapabilityParam.Choice("format", new[] { "txt", "json", "csv" }, "txt", "输出格式"),
            });

        yield return new CapabilityDescriptor(
            "mod.curseforgeSync",
            Group,
            "同步 CurseForge",
            "把本地模组与 CurseForge 最新版本同步对比。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Choice("mode", new[] { "check", "update", "report" }, "check", "模式"),
                CapabilityParam.Choice("format", new[] { "txt", "json", "csv" }, "txt", "输出格式"),
            });

        yield return new CapabilityDescriptor(
            "mod.outdatedList",
            Group,
            "过期模组列表",
            "列出有可用更新的模组。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Choice("source", new[] { "modrinth", "curseforge", "both" }, "both", "更新来源"),
                CapabilityParam.Choice("format", new[] { "txt", "json", "csv" }, "txt", "输出格式"),
                CapabilityParam.Integer("limit", "50", "最多显示多少个"),
            });

        yield return new CapabilityDescriptor(
            "mod.conflicts",
            Group,
            "冲突检测",
            "检测模组间的 ID/注册表/配置冲突。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Choice("mode", new[] { "registry", "config", "mixin", "all" }, "all", "检测类型"),
                CapabilityParam.Choice("format", new[] { "txt", "json", "csv" }, "txt", "输出格式"),
            });
    }

    /// <inheritdoc />
    public Task<CapabilityResult> ExecuteAsync(CapabilityContext context)
    {
        return context.CapabilityId.ToLowerInvariant() switch
        {
            "mod.listexport" => Task.FromResult(ListExport(context)),
            "mod.sharecode" => Task.FromResult(ShareCode(context)),
            "mod.opensource" => Task.FromResult(OpenSource(context)),
            "mod.exportpack" => Task.FromResult(ExportPack(context)),
            "mod.compare" => Task.FromResult(Compare(context)),
            "mod.conflicts" => Task.FromResult(Conflicts(context)),
            "mod.dependencygraph" => Task.FromResult(DependencyGraph(context)),
            "mod.modrinthsync" => Task.FromResult(RepoSync(context, "modrinth")),
            "mod.curseforgesync" => Task.FromResult(RepoSync(context, "curseforge")),
            "mod.outdatedlist" => Task.FromResult(OutdatedList(context)),
            "mod.validateall" => Task.FromResult(ValidateAllMods(context)),
            _ => Task.FromResult(CapabilityResult.Fail("CAP_UNSUPPORTED", "未实现：" + context.CapabilityId)),
        };
    }

    // ------------------------------------------------------------ 清单导出

    private static CapabilityResult ListExport(CapabilityContext context)
    {
        var modsDir = ModSupport.ModsDir(context, out var instanceId);
        if (modsDir.Length == 0)
            return CapabilityResult.Fail("MOD_NO_INSTANCE", "未找到可用实例，请先安装或指定 instanceId");

        var format = context.Get("format", "json").ToLowerInvariant();
        if (format is not ("txt" or "json" or "csv"))
            return CapabilityResult.Fail("MOD_BAD_FORMAT", "format 只能是 txt / json / csv");

        var includeDisabled = context.GetBool("includeDisabled", true);
        var includeMetadata = context.GetBool("includeMetadata", true);

        var mods = ModSupport.SafeListMods(instanceId);
        var rows = new List<(ModInfo Info, ModDescriptor? Meta)>();
        foreach (var info in mods)
        {
            if (!includeDisabled && !info.Enabled)
                continue;
            rows.Add((info, includeMetadata ? ModSupport.Describe(modsDir, info.FileName) : null));
        }

        var target = Path.Combine(InstanceRegistry.InstanceDirOf(instanceId), "mods-list." + format);

        if (context.DryRun)
        {
            return CapabilityResult.Planned("将导出 " + rows.Count.ToString(CultureInfo.InvariantCulture)
                + " 个模组到 " + target);
        }

        try
        {
            var content = format switch
            {
                "csv" => BuildCsv(rows, includeMetadata),
                "txt" => BuildText(rows, includeMetadata),
                _ => BuildJson(rows, includeMetadata),
            };

            var dir = Path.GetDirectoryName(target);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);

            File.WriteAllText(target, content, new UTF8Encoding(false));

            return CapabilityResult.Success(
                "已导出 " + rows.Count.ToString(CultureInfo.InvariantCulture) + " 个模组到 "
                + Path.GetFileName(target), new[] { target });
        }
        catch (Exception ex)
        {
            return CapabilityResult.Fail("MOD_EXPORT_FAILED", "导出清单失败：" + ex.Message);
        }
    }

    private static string BuildText(IReadOnlyList<(ModInfo Info, ModDescriptor? Meta)> rows, bool includeMetadata)
    {
        var lines = new List<string>();
        if (includeMetadata)
            lines.Add("文件\t状态\t大小\t模组 id\t版本\t加载器");
        else
            lines.Add("文件\t状态\t大小");

        foreach (var row in rows)
        {
            var state = row.Info.Enabled ? "启用" : "停用";
            var size = ModSupport.SizeText(row.Info.SizeBytes);
            lines.Add(includeMetadata
                ? string.Join("\t", row.Info.FileName, state, size,
                    row.Meta?.ModId ?? "", row.Meta?.Version ?? "", row.Meta?.Loader ?? "")
                : string.Join("\t", row.Info.FileName, state, size));
        }

        return string.Join(Environment.NewLine, lines) + Environment.NewLine;
    }

    private static string BuildCsv(IReadOnlyList<(ModInfo Info, ModDescriptor? Meta)> rows, bool includeMetadata)
    {
        var lines = new List<string>
        {
            includeMetadata
                ? "file,enabled,sizeBytes,modId,version,loader"
                : "file,enabled,sizeBytes",
        };

        foreach (var row in rows)
        {
            var enabled = row.Info.Enabled ? "true" : "false";
            lines.Add(includeMetadata
                ? string.Join(",",
                    ModSupport.Csv(row.Info.FileName), enabled,
                    row.Info.SizeBytes.ToString(CultureInfo.InvariantCulture),
                    ModSupport.Csv(row.Meta?.ModId ?? ""), ModSupport.Csv(row.Meta?.Version ?? ""),
                    ModSupport.Csv(row.Meta?.Loader ?? ""))
                : string.Join(",",
                    ModSupport.Csv(row.Info.FileName), enabled,
                    row.Info.SizeBytes.ToString(CultureInfo.InvariantCulture)));
        }

        return string.Join(Environment.NewLine, lines) + Environment.NewLine;
    }

    private static string BuildJson(IReadOnlyList<(ModInfo Info, ModDescriptor? Meta)> rows, bool includeMetadata)
    {
        var payload = rows.Select(row => new
        {
            file = row.Info.FileName,
            enabled = row.Info.Enabled,
            sizeBytes = row.Info.SizeBytes,
            modifiedAt = row.Info.ModifiedAt.ToString("O", CultureInfo.InvariantCulture),
            modId = includeMetadata ? row.Meta?.ModId ?? "" : "",
            version = includeMetadata ? row.Meta?.Version ?? "" : "",
            loader = includeMetadata ? row.Meta?.Loader ?? "" : "",
        }).ToArray();

        return JsonSerializer.Serialize(payload, new JsonSerializerOptions { WriteIndented = true });
    }

    // ------------------------------------------------------------ 分享码

    private static CapabilityResult ShareCode(CapabilityContext context)
    {
        var modsDir = ModSupport.ModsDir(context, out var instanceId);
        if (modsDir.Length == 0)
            return CapabilityResult.Fail("MOD_NO_INSTANCE", "未找到可用实例，请先安装或指定 instanceId");

        var includeDisabled = context.GetBool("includeDisabled", false);
        var includeSizes = context.GetBool("includeSizes", false);
        var format = context.Get("format", "compact").ToLowerInvariant();
        if (format is not ("compact" or "full"))
            return CapabilityResult.Fail("MOD_BAD_FORMAT", "format 只能是 compact 或 full");

        var mods = ModSupport.SafeListMods(instanceId);
        var parts = new List<string>();
        foreach (var info in mods)
        {
            if (!includeDisabled && !info.Enabled)
                continue;

            var meta = ModSupport.Describe(modsDir, info.FileName);
            var version = string.IsNullOrWhiteSpace(meta?.Version) ? "?" : meta!.Version;
            var part = info.BaseName + "@" + version;
            if (includeSizes)
                part += "#" + info.SizeBytes.ToString(CultureInfo.InvariantCulture);
            parts.Add(part);
        }

        parts.Sort(StringComparer.OrdinalIgnoreCase);

        if (parts.Count == 0)
            return CapabilityResult.Success("没有可计入分享码的模组");

        var payload = string.Join("|", parts);
        var bytes = Encoding.UTF8.GetBytes(payload);
        var digest = SHA256.HashData(bytes);
        var checksum = Convert.ToHexString(digest.AsSpan(0, 6));

        var code = format == "full"
            ? "SLMOD-FULL-" + parts.Count.ToString(CultureInfo.InvariantCulture) + "-"
              + Convert.ToBase64String(bytes)
            : "SLMOD-" + parts.Count.ToString("X4", CultureInfo.InvariantCulture) + "-" + checksum;

        return CapabilityResult.Success(
            "分享码 " + code + "（含 " + parts.Count.ToString(CultureInfo.InvariantCulture)
            + " 个模组，校验 " + checksum + "，不含 jar 文件本体）");
    }

    // ------------------------------------------------------------ 来源页

    private static CapabilityResult OpenSource(CapabilityContext context)
    {
        var modsDir = ModSupport.ModsDir(context, out var instanceId);
        if (modsDir.Length == 0)
            return CapabilityResult.Fail("MOD_NO_INSTANCE", "未找到可用实例，请先安装或指定 instanceId");

        var requested = context.Get("file");
        if (requested.Length == 0)
            return CapabilityResult.Fail("MOD_NO_FILE", "缺少模组文件名");

        var fileName = ModSupport.ResolveFile(modsDir, requested);
        if (fileName is null)
            return CapabilityResult.Fail("MOD_NOT_FOUND", "模组不存在：" + requested);

        var meta = ModSupport.Describe(modsDir, fileName);
        if (meta is null || meta.ModId.Length == 0)
            return CapabilityResult.Fail("MOD_UNREADABLE", "无法识别该 jar 的模组信息：" + fileName);

        var target = context.Get("target", "modrinth-search").ToLowerInvariant();
        if (target is not ("modrinth-search" or "modrinth-project" or "web-search"))
        {
            return CapabilityResult.Fail("MOD_BAD_TARGET",
                "target 只能是 modrinth-search / modrinth-project / web-search");
        }

        var includeVersion = context.GetBool("includeVersion", true);
        var query = includeVersion && meta.Version.Length > 0 ? meta.ModId + " " + meta.Version : meta.ModId;

        var url = target switch
        {
            "modrinth-project" => "https://modrinth.com/mod/" + Uri.EscapeDataString(meta.ModId),
            "web-search" => "https://www.bing.com/search?q=" + Uri.EscapeDataString(query + " minecraft mod"),
            _ => "https://modrinth.com/mods?q=" + Uri.EscapeDataString(query),
        };

        var openInBrowser = context.GetBool("openInBrowser", false);
        if (context.DryRun && openInBrowser)
            return CapabilityResult.Planned("将打开来源页 " + url);

        if (!openInBrowser)
            return CapabilityResult.Success("来源页 " + url + "（" + meta.Name + " " + meta.Version + "）");

        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            return CapabilityResult.Success("已打开来源页 " + url);
        }
        catch (Exception ex)
        {
            return CapabilityResult.Fail("MOD_OPEN_FAILED", "打开浏览器失败：" + ex.Message + "；链接：" + url);
        }
    }
}
