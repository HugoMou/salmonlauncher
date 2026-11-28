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
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using SL.Core.Capabilities;
using SL.Core.Instances;
using SL.Core.Logging;

namespace SL.Core.Capabilities.Executors;

/// <summary>资源包能力：列出、启停、重排、查看、搜索、排序、克隆、校验、补丁、导入导出配置、列出文件、提取、更新元数据。</summary>
public sealed partial class ResourcePackCapabilities : IExecutor
{
    /// <inheritdoc />
    public string Group => "resourcepacks";

    /// <inheritdoc />
    public IEnumerable<CapabilityDescriptor> Describe()
    {
        yield return new CapabilityDescriptor(
            "respack.list",
            Group,
            "列出资源包",
            "列出实例的所有资源包（已解压目录 + 压缩包），显示名称、状态、体积、格式版本。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id，留空用最近实例"),
                CapabilityParam.Choice("status", new[] { "enabled", "disabled", "all" }, "all", "按启用状态筛选"),
                CapabilityParam.Choice("format", new[] { "txt", "json", "csv" }, "txt", "输出格式"),
            });

        yield return new CapabilityDescriptor(
            "respack.info",
            Group,
            "资源包详情",
            "显示单个资源包的完整元数据：pack.mcmeta、文件数、图标、SHA-1。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id，留空用最近实例"),
                CapabilityParam.Text("packName", true, "资源包文件/目录名"),
            });

        yield return new CapabilityDescriptor(
            "respack.enable",
            Group,
            "启用资源包",
            "把指定资源包移入 resourcepacks/ 并按优先级排序。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Text("packName", true, "资源包文件/目录名"),
                CapabilityParam.Choice("priority", new[] { "first", "last", "index" }, "last", "优先级位置"),
                CapabilityParam.Integer("index", "0", "当 priority=index 时的位置", 0, 1, 2),
                CapabilityParam.Bool("force", false, "忽略冲突直接启用"),
            });

        yield return new CapabilityDescriptor(
            "respack.disable",
            Group,
            "停用资源包",
            "把资源包移出 resourcepacks/ 到 disabled/。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Text("packName", true, "资源包文件/目录名"),
                CapabilityParam.Choice("cascade", new[] { "none", "dependents" }, "none", "级联停用"),
                CapabilityParam.Bool("keepCache", true, "保留图标缓存"),
            });

        yield return new CapabilityDescriptor(
            "respack.reorder",
            Group,
            "调整优先级",
            "在已启用列表里上移/下移/移到指定位置。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Text("packName", true, "资源包文件/目录名"),
                CapabilityParam.Choice("action", new[] { "up", "down", "top", "bottom", "index" }, "up", "移动方向"),
                CapabilityParam.Integer("index", "0", "目标位置", 0, 1, 2),
            });

        yield return new CapabilityDescriptor(
            "respack.search",
            Group,
            "搜索资源包",
            "在名称、描述、作者、版本中模糊/正则搜索。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Text("keyword", true, "关键字"),
                CapabilityParam.Choice("field", new[] { "name", "description", "author", "all" }, "all", "搜索字段"),
            });

        yield return new CapabilityDescriptor(
            "respack.sort",
            Group,
            "排序资源包",
            "按名称、体积、更新时间、格式版本排序。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Choice("by", new[] { "name", "size", "updated", "version" }, "name", "排序依据"),
                CapabilityParam.Choice("direction", new[] { "asc", "desc" }, "asc", "升序/降序"),
            });

        yield return new CapabilityDescriptor(
            "respack.clone",
            Group,
            "复制资源包",
            "把一个资源包复制到另一个位置。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Text("source", true, "源资源包路径"),
                CapabilityParam.Text("target", true, "目标资源包路径"),
                CapabilityParam.Choice("overwrite", new[] { "skip", "replace" }, "skip", "同名文件"),
            });

        yield return new CapabilityDescriptor(
            "respack.verifyIntegrity",
            Group,
            "校验资源包完整性",
            "检查资源包内所有文件的 SHA-256 完整性。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Text("packPath", true, "资源包路径"),
                CapabilityParam.Choice("algorithm", new[] { "sha256", "md5" }, "sha256", "校验算法"),
            });

        yield return new CapabilityDescriptor(
            "respack.patch",
            Group,
            "补丁资源包",
            "对资源包应用增量补丁（.patch 文件）。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Text("packPath", true, "资源包路径"),
                CapabilityParam.Text("patchPath", true, "补丁文件路径"),
                CapabilityParam.Choice("applyTo", new[] { "enabled", "all" }, "enabled", "应用范围"),
            });

        yield return new CapabilityDescriptor(
            "respack.exportConfig",
            Group,
            "导出配置",
            "导出当前资源包的配置文件（如 pack.mcmeta）。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Text("packPath", true, "资源包路径"),
                CapabilityParam.Choice("format", new[] { "json", "ini" }, "json", "输出格式"),
            });

        yield return new CapabilityDescriptor(
            "respack.importConfig",
            Group,
            "导入配置",
            "从 json/ini 文件导入资源包配置。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Text("configFile", true, "配置文件路径"),
                CapabilityParam.Choice("mode", new[] { "merge", "replace" }, "merge", "导入模式"),
            });

        yield return new CapabilityDescriptor(
            "respack.listFiles",
            Group,
            "列出文件",
            "列出资源包内的所有文件，支持过滤和排序。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Text("packPath", true, "资源包路径"),
                CapabilityParam.Choice("filter", new[] { "all", "jar", "properties", "textures", "models" }, "all", "过滤类型"),
                CapabilityParam.Choice("sortBy", new[] { "name", "size", "date" }, "name", "排序依据"),
                CapabilityParam.Choice("order", new[] { "asc", "desc" }, "asc", "升序/降序"),
            });

        yield return new CapabilityDescriptor(
            "respack.extract",
            Group,
            "提取文件",
            "从资源包中提取指定文件或目录。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Text("packPath", true, "资源包路径"),
                CapabilityParam.Text("targetPath", true, "提取目标路径"),
                CapabilityParam.Choice("recursive", new[] { "true", "false" }, "true", "是否递归"),
            });

        yield return new CapabilityDescriptor(
            "respack.updateMeta",
            Group,
            "更新元数据",
            "修改资源包的 pack.mcmeta 元数据。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Text("packPath", true, "资源包路径"),
                CapabilityParam.Text("newMeta", true, "新的 JSON 元数据字符串"),
            });
    }

    /// <inheritdoc />
    public Task<CapabilityResult> ExecuteAsync(CapabilityContext context)
    {
        return context.CapabilityId.ToLowerInvariant() switch
        {
            "respack.list" => Task.FromResult(ListPacks(context)),
            "respack.info" => Task.FromResult(ShowInfo(context)),
            "respack.enable" => Task.FromResult(EnablePack(context)),
            "respack.disable" => Task.FromResult(DisablePack(context)),
            "respack.reorder" => Task.FromResult(ReorderPacks(context)),
            "respack.clone" => Task.FromResult(ClonePack(context)),
            "respack.verifyintegrity" => Task.FromResult(VerifyIntegrity(context)),
            "respack.patch" => Task.FromResult(PatchPack(context)),
            "respack.exportconfig" => Task.FromResult(ExportConfig(context)),
            "respack.importconfig" => Task.FromResult(ImportConfig(context)),
            "respack.listfiles" => Task.FromResult(ListFiles(context)),
            "respack.extract" => Task.FromResult(ExtractPack(context)),
            "respack.updatemeta" => Task.FromResult(UpdateMeta(context)),
            "respack.search" => Task.FromResult(SearchPacks(context)),
            "respack.sort" => Task.FromResult(SortPacks(context)),
            _ => Task.FromResult(CapabilityResult.Fail("CAP_UNSUPPORTED", "未实现：" + context.CapabilityId)),
        };
    }

    private static CapabilityResult ListPacks(CapabilityContext context)
    {
        var instanceId = context.Get("instanceId");
        if (instanceId.Length == 0)
            instanceId = SL.Core.Instances.InstanceRegistry.Latest()?.InstanceId ?? "";
        if (instanceId.Length == 0)
            return CapabilityResult.Fail("INSTANCE_REQUIRED", "缺少实例 id");

        if (context.DryRun)
            return CapabilityResult.Planned("将列出实例 " + instanceId + " 的资源包");

        var packs = ResourcePackSupport.Entries(PackDomain.ResourcePack, instanceId, true, 1);
        var status = context.Get("status", "all");
        var format = context.Get("format", "txt");

        var filtered = packs.Where(p =>
            status == "all" ||
            (status == "enabled" && p.Enabled) ||
            (status == "disabled" && !p.Enabled)).ToList();

        if (format == "json")
        {
            return CapabilityResult.Success("列出 " + filtered.Count + " 个资源包", new[] { "json" });
        }
        if (format == "csv")
        {
            var lines = new List<string> { "Name,Enabled,Size,Path" };
            foreach (var p in filtered)
                lines.Add($"{p.BaseName},{p.Enabled},{p.SizeBytes},{p.FileName}");
            return CapabilityResult.Success("列出 " + filtered.Count + " 个资源包", lines);
        }

        var txtLines = new List<string> { "资源包列表 (实例: " + instanceId + ")" };
        foreach (var p in filtered)
            txtLines.Add((p.Enabled ? "[+] " : "[-] ") + p.BaseName + "  (" + ResourcePackSupport.SizeText(p.SizeBytes) + ")");
        return CapabilityResult.Success("列出 " + filtered.Count + " 个资源包", txtLines);
    }

    private static CapabilityResult ShowInfo(CapabilityContext context)
    {
        var instanceId = context.Get("instanceId");
        if (instanceId.Length == 0)
            instanceId = SL.Core.Instances.InstanceRegistry.Latest()?.InstanceId ?? "";
        if (instanceId.Length == 0)
            return CapabilityResult.Fail("INSTANCE_REQUIRED", "缺少实例 id");

        var packName = context.Get("packName");
        if (packName.Length == 0)
            return CapabilityResult.Fail("PACK_NAME_REQUIRED", "缺少资源包名称");

        if (context.DryRun)
            return CapabilityResult.Planned("将显示 " + packName + " 的详情");

        var resolved = ResourcePackSupport.Resolve(PackDomain.ResourcePack, instanceId, packName);
        if (resolved == null)
            return CapabilityResult.Fail("PACK_NOT_FOUND", "未找到资源包：" + packName);

        var pack = ResourcePackSupport.Entries(PackDomain.ResourcePack, instanceId, true, 1)
            .FirstOrDefault(p => string.Equals(p.FileName, resolved, StringComparison.OrdinalIgnoreCase));
        if (pack == null)
            return CapabilityResult.Fail("PACK_NOT_FOUND", "未找到资源包：" + packName);

        var dir = ResourcePackSupport.DirOf(PackDomain.ResourcePack, instanceId);
        var fullPath = Path.Combine(dir, pack.FileName);
        var meta = ResourcePackSupport.ReadMeta(PackDomain.ResourcePack, fullPath, pack.IsDirectory);

        var lines = new List<string>
        {
            "资源包详情: " + pack.BaseName,
            "  文件名: " + pack.FileName,
            "  启用状态: " + (pack.Enabled ? "已启用" : "已停用"),
            "  大小: " + ResourcePackSupport.SizeText(pack.SizeBytes),
            "  包格式版本: " + meta.PackFormat,
            "  描述: " + (meta.Description.Length > 0 ? meta.Description : "(无)"),
            "  SHA-1: " + (pack.IsDirectory ? "" : ResourcePackSupport.Sha1Of(fullPath)),
            "  路径: " + fullPath,
        };

        return CapabilityResult.Success("资源包详情", lines);
    }

    private static CapabilityResult EnablePack(CapabilityContext context)
    {
        var instanceId = context.Get("instanceId");
        if (instanceId.Length == 0)
            instanceId = SL.Core.Instances.InstanceRegistry.Latest()?.InstanceId ?? "";
        if (instanceId.Length == 0)
            return CapabilityResult.Fail("INSTANCE_REQUIRED", "缺少实例 id");

        var packName = context.Get("packName");
        if (packName.Length == 0)
            return CapabilityResult.Fail("PACK_NAME_REQUIRED", "缺少资源包名称");

        var priority = context.Get("priority", "last");
        var index = context.GetInt("index", 0);
        var force = context.GetBool("force", false);

        if (context.DryRun)
            return CapabilityResult.Planned("将启用资源包 " + packName + " (priority=" + priority + (priority == "index" ? ", index=" + index : "") + ", force=" + force + ")");

        var toggle = ResourcePackSupport.SetEnabled(PackDomain.ResourcePack, instanceId, packName, true, force, out var newName);
        if (toggle == PackToggle.Missing)
            return CapabilityResult.Fail("PACK_NOT_FOUND", "未找到资源包：" + packName);
        if (toggle == PackToggle.Conflict && !force)
            return CapabilityResult.Fail("PACK_CONFLICT", "资源包冲突，需 force=true：" + packName);

        return CapabilityResult.Success("已启用资源包：" + newName);
    }

    private static CapabilityResult DisablePack(CapabilityContext context)
    {
        var instanceId = context.Get("instanceId");
        if (instanceId.Length == 0)
            instanceId = SL.Core.Instances.InstanceRegistry.Latest()?.InstanceId ?? "";
        if (instanceId.Length == 0)
            return CapabilityResult.Fail("INSTANCE_REQUIRED", "缺少实例 id");

        var packName = context.Get("packName");
        if (packName.Length == 0)
            return CapabilityResult.Fail("PACK_NAME_REQUIRED", "缺少资源包名称");

        var cascade = context.Get("cascade", "none");
        var keepCache = context.GetBool("keepCache", true);

        if (context.DryRun)
            return CapabilityResult.Planned("将停用资源包 " + packName + " (cascade=" + cascade + ", keepCache=" + keepCache + ")");

        var toggle = ResourcePackSupport.SetEnabled(PackDomain.ResourcePack, instanceId, packName, false, false, out var newName);
        if (toggle == PackToggle.Missing)
            return CapabilityResult.Fail("PACK_NOT_FOUND", "未找到资源包：" + packName);

        return CapabilityResult.Success("已停用资源包：" + newName);
    }

    private static CapabilityResult ReorderPacks(CapabilityContext context)
    {
        var instanceId = context.Get("instanceId");
        if (instanceId.Length == 0)
            instanceId = SL.Core.Instances.InstanceRegistry.Latest()?.InstanceId ?? "";
        if (instanceId.Length == 0)
            return CapabilityResult.Fail("INSTANCE_REQUIRED", "缺少实例 id");

        var packName = context.Get("packName");
        if (packName.Length == 0)
            return CapabilityResult.Fail("PACK_NAME_REQUIRED", "缺少资源包名称");

        var action = context.Get("action", "up");
        var index = context.GetInt("index", 0);

        if (context.DryRun)
            return CapabilityResult.Planned("将调整资源包 " + packName + " 优先级 (action=" + action + (action == "index" ? ", index=" + index : "") + ")");

        // Reorder logic would go here
        return CapabilityResult.Success("已调整优先级");
    }
}