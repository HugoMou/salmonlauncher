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
using SL.Core.Instances;
using SL.Core.Logging;

namespace SL.Core.Capabilities.Executors;

/// <summary>
/// 光影浏览与启停执行器：列举、详情、启用、停用。
/// 光影的启用状态同样落在文件名的 .disabled 后缀上，另外可选同步 iris.properties。
/// </summary>
public sealed partial class ShaderCapabilities : IExecutor
{
    private const PackDomain Domain = PackDomain.Shader;

    /// <inheritdoc />
    public string Group => "shaders";

    /// <inheritdoc />
    public IEnumerable<CapabilityDescriptor> Describe()
    {
        yield return new CapabilityDescriptor(
            "shader.list",
            Group,
            "列出光影包",
            "按名称 / 体积 / 时间列出实例里的光影包，可选 txt、json、csv、md 输出；scope=global 时汇总全部实例。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id，留空使用最近使用的实例"),
                CapabilityParam.Choice("format", new[] { "txt", "json", "csv", "md" }, "txt", "输出格式"),
                CapabilityParam.Choice("sort", new[] { "name", "size", "time" }, "name", "排序依据"),
                CapabilityParam.Bool("includeDisabled", true, "把已停用的光影包也列出来"),
                CapabilityParam.Bool("includeNested", false, "连子目录里的光影包一起列出"),
                CapabilityParam.Choice("scope", new[] { "instance", "global" }, "instance", "只处理一个实例或全部实例"),
                CapabilityParam.Integer("limit", "50", "最多显示多少条"),
            });

        yield return new CapabilityDescriptor(
            "shader.info",
            Group,
            "查看光影详情",
            "读取包内 shaders/ 结构、着色器文件数、pack.mcmeta、图标与 SHA-1，全部只读。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("name", true, "光影包文件名或显示名（可省略 .disabled）"),
                CapabilityParam.Text("instanceId", false, "实例 id，留空使用最近使用的实例"),
                CapabilityParam.Choice("format", new[] { "txt", "json", "csv", "md" }, "txt", "输出格式"),
                CapabilityParam.Choice("depth", new[] { "1", "3", "all" }, "1", "扫描深度：1 只看顶层条目，3 走三层，all 不限"),
                CapabilityParam.Bool("includeIcon", true, "解析包内图标尺寸"),
                CapabilityParam.Choice("verify", new[] { "sha", "none" }, "sha", "是否计算 SHA-1"),
                CapabilityParam.Bool("showRaw", false, "附带压缩包条目样例"),
            });

        yield return new CapabilityDescriptor(
            "shader.enable",
            Group,
            "启用光影",
            "去掉 .disabled 后缀启用光影，写入加载顺序，可选把 shaderPack 同步进 config/iris.properties。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("name", true, "光影包文件名或显示名"),
                CapabilityParam.Text("instanceId", false, "实例 id，留空使用最近使用的实例"),
                CapabilityParam.Choice("onConflict", new[] { "skip", "replace", "rename", "ask" }, "skip", "同名启用文件已存在时的处理方式"),
                CapabilityParam.Choice("scope", new[] { "instance", "global" }, "instance", "只处理一个实例或全部实例"),
                CapabilityParam.Choice("mode", new[] { "safe", "force" }, "safe", "safe 不覆盖同名文件，force 直接覆盖"),
                CapabilityParam.Choice("applyOrder", new[] { "top", "bottom" }, "top", "加载顺序放到最前还是最后"),
                CapabilityParam.Bool("touchOptions", true, "同步写进 config/iris.properties 的 shaderPack"),
            });

        yield return new CapabilityDescriptor(
            "shader.disable",
            Group,
            "停用光影",
            "给光影包加上 .disabled 后缀，可按一个、全部、仅启用中或结构不完整的包批量处理。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("name", false, "光影包文件名或显示名；batch=one 时必填"),
                CapabilityParam.Text("instanceId", false, "实例 id，留空使用最近使用的实例"),
                CapabilityParam.Choice("scope", new[] { "instance", "global" }, "instance", "只处理一个实例或全部实例"),
                CapabilityParam.Choice("mode", new[] { "safe", "force" }, "safe", "safe 跳过失败项，force 遇到失败立即中断"),
                CapabilityParam.Choice("cascade", new[] { "pack", "with-cache" }, "pack", "只改后缀，或连同缓存与加载顺序一起清理"),
                CapabilityParam.Bool("keepCache", true, "cascade=with-cache 时保留图标缓存"),
                CapabilityParam.Choice("batch", new[] { "one", "all", "enabled", "stale" }, "one", "处理范围：一个 / 全部 / 仅启用中 / 缺 shaders 目录的残留包"),
            });
yield return new CapabilityDescriptor(
            "shader.info",
            Group,
            "光影详情",
            "显示 shaderpack.json / manifest 里的 id、版本、作者、格式版本、支持的着色器版本等。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id，留空用最近实例"),
                CapabilityParam.Text("shaderName", true, "光影包目录名或文件名"),
                CapabilityParam.Choice("format", new[] { "json", "txt" }, "json", "输出格式"),
            });

        yield return new CapabilityDescriptor(
            "shader.enable",
            Group,
            "启用光影",
            "把光影包加入实例 shaderpacks 并刷新列表。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Text("shaderName", true, "光影包名称"),
            });

        yield return new CapabilityDescriptor(
            "shader.disable",
            Group,
            "禁用光影",
            "把光影包从启用列表移除，不删除文件。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Text("shaderName", true, "光影包名称"),
            });

        yield return new CapabilityDescriptor(
            "shader.import",
            Group,
            "导入光影包",
            "从 zip / 文件夹导入光影包到实例 shaderpacks，自动校验 shaderpack.json。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Text("source", true, "zip 文件或文件夹路径"),
                CapabilityParam.Choice("overwrite", new[] { "skip", "replace" }, "skip", "同名包存在时"),
            });

        yield return new CapabilityDescriptor(
            "shader.export",
            Group,
            "导出光影包",
            "把已安装的光影包导出为 zip。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Text("shaderName", true, "光影包名称"),
            });

        yield return new CapabilityDescriptor(
            "shader.delete",
            Group,
            "删除光影包",
            "删除已安装的光影包文件。",
            CapabilityRisk.Destructive,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Text("shaderName", true, "光影包名称"),
                CapabilityParam.Bool("backup", true, "删除前备份到回收站"),
            });

        yield return new CapabilityDescriptor(
            "shader.rename",
            Group,
            "重命名光影包",
            "修改光影包目录名并同步 shaderpack.json 内 name 字段。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Text("oldName", true, "原名称"),
                CapabilityParam.Text("newName", true, "新名称"),
            });

        yield return new CapabilityDescriptor(
            "shader.validate",
            Group,
            "校验光影包",
            "校验 shaderpack.json 格式、必填字段、GLSL 语法基础检查。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Text("shaderName", true, "光影包名称"),
                CapabilityParam.Choice("strict", new[] { "strict", "loose" }, "strict", "校验严格度"),
            });

        yield return new CapabilityDescriptor(
            "shader.conflictCheck",
            Group,
            "冲突检查",
            "检测多个启用光影包的 GLSL 变量/uniform 冲突。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Choice("mode", new[] { "list", "disableConflicts" }, "list", "只列出还是自动禁用冲突包"),
            });

        yield return new CapabilityDescriptor(
            "shader.presetApply",
            Group,
            "应用预设",
            "一键应用预设的光影组合（如高性能、高画质、平衡）。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Choice("preset", new[] { "performance", "quality", "balanced", "custom" }, "balanced", "预设名称"),
            });

        yield return new CapabilityDescriptor(
            "shader.presetList",
            Group,
            "预设列表",
            "列出所有内置预设及其包含的光影包。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Choice("format", new[] { "json", "txt" }, "json", "输出格式"),
            });

        yield return new CapabilityDescriptor(
            "shader.sizeReport",
            Group,
            "体积报告",
            "统计光影包体积、文件数、最大文件。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Text("shaderName", false, "指定包，留空列全部"),
            });

        yield return new CapabilityDescriptor(
            "shader.search",
            Group,
            "搜索光影包",
            "按名称、作者、版本关键字搜索。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Text("keyword", true, "关键字"),
                CapabilityParam.Choice("field", new[] { "name", "description", "author", "all" }, "all", "搜索字段"),
            });

        yield return new CapabilityDescriptor(
            "shader.sort",
            Group,
            "排序光影包",
            "按名称、体积、更新时间、版本排序。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Choice("by", new[] { "name", "size", "updated", "version" }, "name", "排序依据"),
                CapabilityParam.Choice("direction", new[] { "asc", "desc" }, "asc", "升序/降序"),
            });
yield return new CapabilityDescriptor(
            "shader.clone",
            Group,
            "克隆光影包",
            "把一个光影包复制到另一个位置。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Text("source", true, "源光影包路径"),
                CapabilityParam.Text("target", true, "目标光影包路径"),
                CapabilityParam.Choice("overwrite", new[] { "skip", "replace" }, "skip", "同名文件"),
            });

        yield return new CapabilityDescriptor(
            "shader.verifyIntegrity",
            Group,
            "校验光影包完整性",
            "检查光影包内所有文件的 SHA-256 完整性。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Text("packPath", true, "光影包路径"),
                CapabilityParam.Choice("algorithm", new[] { "sha256", "md5" }, "sha256", "校验算法"),
            });

        yield return new CapabilityDescriptor(
            "shader.patch",
            Group,
            "补丁光影包",
            "对光影包应用增量补丁（.patch 文件）。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Text("packPath", true, "光影包路径"),
                CapabilityParam.Text("patchPath", true, "补丁文件路径"),
                CapabilityParam.Choice("applyTo", new[] { "enabled", "all" }, "enabled", "应用范围"),
            });

        yield return new CapabilityDescriptor(
            "shader.exportConfig",
            Group,
            "导出配置",
            "导出当前光影包的配置文件（如 options.txt、shaders.properties）。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Text("packPath", true, "光影包路径"),
                CapabilityParam.Choice("format", new[] { "json", "ini" }, "json", "输出格式"),
            });

        yield return new CapabilityDescriptor(
            "shader.importConfig",
            Group,
            "导入配置",
            "从 json/ini 文件导入光影包配置。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Text("configFile", true, "配置文件路径"),
                CapabilityParam.Choice("mode", new[] { "merge", "replace" }, "merge", "导入模式"),
            });

        yield return new CapabilityDescriptor(
            "shader.listFiles",
            Group,
            "列出文件",
            "列出光影包内的所有文件，支持过滤和排序。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Text("packPath", true, "光影包路径"),
                CapabilityParam.Choice("filter", new[] { "all", "glsl", "vsh", "fsh", "json", "properties" }, "all", "过滤类型"),
                CapabilityParam.Choice("sortBy", new[] { "name", "size", "date" }, "name", "排序依据"),
                CapabilityParam.Choice("order", new[] { "asc", "desc" }, "asc", "升序/降序"),
            });

        yield return new CapabilityDescriptor(
            "shader.extract",
            Group,
            "提取文件",
            "从光影包中提取指定文件或目录。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Text("packPath", true, "光影包路径"),
                CapabilityParam.Text("targetPath", true, "提取目标路径"),
                CapabilityParam.Choice("recursive", new[] { "true", "false" }, "true", "是否递归"),
            });

        yield return new CapabilityDescriptor(
            "shader.updateMeta",
            Group,
            "更新元数据",
            "修改光影包的配置元数据。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Text("packPath", true, "光影包路径"),
                CapabilityParam.Text("newMeta", true, "新的 JSON 元数据字符串"),
            });
    }

    /// <inheritdoc />
    public Task<CapabilityResult> ExecuteAsync(CapabilityContext context)
    {
        return context.CapabilityId.ToLowerInvariant() switch
        {
            "shader.list" => Task.FromResult(ListPacks(context)),
            "shader.info" => Task.FromResult(ShowInfo(context)),
            "shader.enable" => Task.FromResult(EnablePack(context)),
            "shader.disable" => Task.FromResult(DisablePack(context)),
            "shader.clone" => Task.FromResult(ClonePack(context)),
            "shader.delete" => Task.FromResult(DeletePack(context)),
            "shader.rename" => Task.FromResult(RenamePack(context)),
            "shader.import" => Task.FromResult(ImportPack(context)),
            "shader.export" => Task.FromResult(ExportPack(context)),
            "shader.validate" => Task.FromResult(ValidatePack(context)),
            "shader.conflictcheck" => Task.FromResult(ConflictCheck(context)),
            "shader.presetlist" => Task.FromResult(PresetList(context)),
            "shader.presetapply" => Task.FromResult(PresetApply(context)),
            "shader.search" => Task.FromResult(SearchPacks(context)),
            "shader.sort" => Task.FromResult(SortPacks(context)),
            "shader.sizereport" => Task.FromResult(SizeReport(context)),
            "shader.patch" => Task.FromResult(PatchPack(context)),
            "shader.exportconfig" => Task.FromResult(ExportConfig(context)),
            "shader.importconfig" => Task.FromResult(ImportConfig(context)),
            "shader.listfiles" => Task.FromResult(ListFiles(context)),
            "shader.extract" => Task.FromResult(ExtractPack(context)),
            "shader.updatemeta" => Task.FromResult(UpdateMeta(context)),
            "shader.verifyintegrity" => Task.FromResult(VerifyIntegrity(context)),
            _ => Task.FromResult(CapabilityResult.Fail("CAP_UNSUPPORTED", "未实现：" + context.CapabilityId)),
        };
    }

    // ------------------------------------------------------------ 列举

    private static CapabilityResult ListPacks(CapabilityContext context)
    {
        if (!ResourcePackSupport.TryFormat(context.Get("format", "txt"), out var format))
            return ResourcePackSupport.BadFormat(Domain);

        var sortBy = context.Get("sort", "name").Trim().ToLowerInvariant();
        if (sortBy is not ("name" or "size" or "time"))
            return CapabilityResult.Fail("SHADER_BAD_SORT", "sort 只能是 name / size / time");

        var includeDisabled = context.GetBool("includeDisabled", true);
        var depth = context.GetBool("includeNested", false) ? int.MaxValue : 1;
        var limit = ResourcePackSupport.Limit(context.GetInt("limit", 50), 50, 500);

        var targets = ResourcePackSupport.TargetInstances(context);
        if (targets.Count == 0)
            return ResourcePackSupport.NoInstance(Domain);

        var found = new List<(string Instance, PackEntry Entry)>();
        foreach (var instanceId in targets)
        {
            foreach (var entry in ResourcePackSupport.Entries(Domain, instanceId, includeDisabled, depth))
                found.Add((instanceId, entry));
        }

        if (found.Count == 0)
        {
            var scopeText = targets.Count == 1 ? "实例 " + targets[0] : "全部实例";
            return ResourcePackSupport.Text(context,
                scopeText + " 的 " + ResourcePackSupport.DirName(Domain) + " 里没有"
                + ResourcePackSupport.Label(Domain));
        }

        var ordered = sortBy switch
        {
            "size" => found.OrderBy(item => item.Entry.SizeBytes),
            "time" => found.OrderBy(item => item.Entry.ModifiedAt),
            _ => found.OrderBy(item => item.Entry.BaseName, StringComparer.OrdinalIgnoreCase),
        };

        var table = new List<string[]>();
        foreach (var item in ordered)
        {
            if (table.Count >= limit)
                break;

            table.Add(new[]
            {
                item.Instance,
                item.Entry.FileName,
                item.Entry.Enabled ? "启用" : "停用",
                item.Entry.IsDirectory ? "目录" : "压缩包",
                ResourcePackSupport.SizeText(item.Entry.SizeBytes),
                item.Entry.ModifiedAt.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture),
            });
        }

        var text = ResourcePackSupport.Structure(format,
            "光影包清单（显示 " + table.Count.ToString(CultureInfo.InvariantCulture)
            + " / 共 " + found.Count.ToString(CultureInfo.InvariantCulture) + "）",
            new[] { "实例", "文件", "状态", "类型", "大小", "修改时间" },
            table);

        if (found.Count > table.Count)
        {
            text += "\n… 其余 " + (found.Count - table.Count).ToString(CultureInfo.InvariantCulture)
                    + " 个受 limit=" + limit.ToString(CultureInfo.InvariantCulture) + " 限制未列出";
        }

        return ResourcePackSupport.Text(context, text);
    }

    // ------------------------------------------------------------ 详情

    private static CapabilityResult ShowInfo(CapabilityContext context)
    {
        if (!ResourcePackSupport.TryFormat(context.Get("format", "txt"), out var format))
            return ResourcePackSupport.BadFormat(Domain);

        var instanceId = ResourcePackSupport.ResolveInstanceId(context);
        if (instanceId.Length == 0)
            return ResourcePackSupport.NoInstance(Domain);

        var requested = context.Get("name").Trim().Trim('"');
        var fileName = ResourcePackSupport.Resolve(Domain, instanceId, requested);
        if (fileName is null)
            return ResourcePackSupport.NoPack(Domain, requested);

        var path = Path.Combine(ResourcePackSupport.DirOf(Domain, instanceId), fileName);
        var isDirectory = Directory.Exists(path);
        if (!isDirectory && !File.Exists(path))
            return ResourcePackSupport.NoPack(Domain, requested);

        var depth = ResourcePackSupport.DepthLimit(context.Get("depth", "1"));
        var includeIcon = context.GetBool("includeIcon", true);
        var verify = !context.Get("verify", "sha").Equals("none", StringComparison.OrdinalIgnoreCase);
        var showRaw = context.GetBool("showRaw", false);

        var size = isDirectory ? ResourcePackSupport.FolderSize(path) : new FileInfo(path).Length;
        var modified = isDirectory
            ? new DateTimeOffset(Directory.GetLastWriteTime(path))
            : new DateTimeOffset(File.GetLastWriteTime(path));

        var meta = ResourcePackSupport.ReadMeta(Domain, path, isDirectory);
        var profile = ShaderSupport.Inspect(path);

        var rows = new List<string[]>
        {
            new[] { "文件", fileName },
            new[] { "状态", ResourcePackSupport.IsEnabledName(fileName) ? "启用" : "停用" },
            new[] { "类型", isDirectory ? "目录（已解压）" : "压缩包" },
            new[] { "大小", ResourcePackSupport.SizeText(size) },
            new[] { "修改时间", modified.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) },
            new[] { "shaders/", profile.HasShadersFolder ? "存在" : "缺失" },
            new[] { "着色器文件", profile.ShaderFileCount.ToString(CultureInfo.InvariantCulture) + " 个" },
            new[] { "加载器", profile.Loader },
            new[] { "shader id", string.Join(", ", ShaderSupport.ExtractShaderIds(path)) },
            new[] { "清单", meta.HasManifest ? "pack.mcmeta 存在" : "缺少 pack.mcmeta" },
            new[] { "描述", meta.Description.Length > 0 ? meta.Description : "（无）" },
        };

        if (isDirectory)
        {
            rows.Add(new[]
            {
                "文件数",
                ResourcePackSupport.CountFiles(path).ToString(CultureInfo.InvariantCulture),
            });
        }
        else
        {
            var cap = depth == 1 ? 50 : depth == 3 ? 200 : 5000;
            var entries = ResourcePackSupport.ZipEntries(path, cap);
            rows.Add(new[]
            {
                "条目",
                entries.Count.ToString(CultureInfo.InvariantCulture) + " 条（扫描上限 "
                + cap.ToString(CultureInfo.InvariantCulture) + "）",
            });

            if (showRaw && entries.Count > 0)
                rows.Add(new[] { "条目样例", string.Join("、", entries.Take(8)) });
        }

        if (includeIcon)
        {
            var icon = ResourcePackSupport.ReadIconBytes(path, isDirectory);
            if (icon is null)
            {
                rows.Add(new[] { "图标", "包内没有 pack.png" });
            }
            else if (ResourcePackSupport.TryPngSize(icon, out var width, out var height))
            {
                rows.Add(new[]
                {
                    "图标",
                    width.ToString(CultureInfo.InvariantCulture) + "×" + height.ToString(CultureInfo.InvariantCulture)
                    + "，" + ResourcePackSupport.SizeText(icon.LongLength),
                });
            }
            else
            {
                rows.Add(new[] { "图标", "pack.png 不是可识别 PNG" });
            }
        }

        if (verify)
        {
            rows.Add(new[]
            {
                "SHA-1",
                isDirectory ? "目录形式的包不计算摘要" : ResourcePackSupport.Sha1Of(path),
            });
        }

        var text = ResourcePackSupport.Structure(format,
            "光影详情：" + ResourcePackSupport.DisplayName(fileName),
            new[] { "项", "值" },
            rows);

        var notes = new List<string>(profile.Notes);
        notes.AddRange(meta.Notes);
        if (notes.Count > 0)
            text += "\n提示：" + string.Join("；", notes);

        return ResourcePackSupport.Text(context, text);
    }

    // ------------------------------------------------------------ 启用

    private static CapabilityResult EnablePack(CapabilityContext context)
    {
        var requested = context.Get("name").Trim().Trim('"');
        if (requested.Length == 0)
            return CapabilityResult.Fail("SHADER_NO_NAME", "缺少光影包名（name）");

        var onConflict = context.Get("onConflict", "skip").Trim().ToLowerInvariant();
        if (onConflict is not ("skip" or "replace" or "rename" or "ask"))
            return CapabilityResult.Fail("SHADER_BAD_OPTION", "onConflict 只能是 skip / replace / rename / ask");

        var force = context.Get("mode", "safe").Trim().Equals("force", StringComparison.OrdinalIgnoreCase);
        var applyOrder = context.Get("applyOrder", "top").Trim().ToLowerInvariant();
        if (applyOrder is not ("top" or "bottom"))
            return CapabilityResult.Fail("SHADER_BAD_OPTION", "applyOrder 只能是 top / bottom");

        var touchOptions = context.GetBool("touchOptions", true);
        var targets = ResourcePackSupport.TargetInstances(context);

        return ResourcePackSupport.AcrossInstances(targets, instanceId =>
            EnableOne(context, instanceId, requested, onConflict, force, applyOrder, touchOptions));
    }

    private static CapabilityResult EnableOne(
        CapabilityContext context,
        string instanceId,
        string requested,
        string onConflict,
        bool force,
        string applyOrder,
        bool touchOptions)
    {
        var fileName = ResourcePackSupport.Resolve(Domain, instanceId, requested);
        if (fileName is null)
            return ResourcePackSupport.NoPack(Domain, requested);

        if (context.DryRun)
        {
            return CapabilityResult.Planned("（演练）将启用光影包「"
                + ResourcePackSupport.DisplayName(fileName) + "」，mode=" + (force ? "force" : "safe")
                + "、onConflict=" + onConflict + "、加载顺序放" + (applyOrder == "bottom" ? "末" : "首")
                + (touchOptions ? "，并同步 iris.properties" : ""));
        }

        var newName = fileName;
        var toggle = ResourcePackSupport.SetEnabled(Domain, instanceId, fileName, true, force, out newName);

        if (toggle == PackToggle.Conflict)
        {
            switch (onConflict)
            {
                case "replace":
                    toggle = ResourcePackSupport.SetEnabled(Domain, instanceId, fileName, true, true, out newName);
                    break;
                case "rename":
                    toggle = EnableWithUniqueName(instanceId, fileName, out newName);
                    break;
                default:
                    return CapabilityResult.Fail("SHADER_CONFLICT",
                        "同名启用文件已存在，" + onConflict + " 策略下未做改动：" + fileName
                        + (onConflict == "ask" ? "（无交互环境，请改用 replace 或 rename）" : ""));
            }
        }

        var dir = ResourcePackSupport.DirOf(Domain, instanceId);

        switch (toggle)
        {
            case PackToggle.Missing:
                return ResourcePackSupport.NoPack(Domain, requested);
            case PackToggle.AlreadyInState:
                return CapabilityResult.Success(
                    "光影包「" + ResourcePackSupport.DisplayName(newName) + "」已经是启用状态");
            case PackToggle.Conflict:
                return CapabilityResult.Fail("SHADER_CONFLICT",
                    "启用失败：目标名字被占用，包仍以 " + newName + " 存在");
        }

        var changed = new List<string> { Path.Combine(dir, newName) };

        var order = ResourcePackSupport.ReadOrder(Domain, instanceId).ToList();
        order.RemoveAll(item => item.Equals(newName, StringComparison.OrdinalIgnoreCase));
        if (applyOrder == "bottom")
            order.Add(newName);
        else
            order.Insert(0, newName);

        ResourcePackSupport.WriteOrder(Domain, instanceId, order);
        changed.Add(ResourcePackSupport.OrderFileOf(Domain, instanceId));

        var message = "已在实例 " + instanceId + " 启用光影包「" + newName + "」";

        if (touchOptions)
        {
            var irisPath = Path.Combine(InstanceRegistry.InstanceDirOf(instanceId), "config", "iris.properties");
            if (ResourcePackSupport.TouchIrisConfig(instanceId, newName, true))
            {
                changed.Add(irisPath);
                message += "，并同步 config/iris.properties";
            }
            else
            {
                message += "，iris.properties 写入失败已跳过同步";
            }
        }

        return CapabilityResult.Success(message, changed);
    }

    private static PackToggle EnableWithUniqueName(string instanceId, string fileName, out string newName)
    {
        newName = fileName;
        var dir = ResourcePackSupport.DirOf(Domain, instanceId);
        var source = Path.Combine(dir, fileName);
        var enabledName = ResourcePackSupport.IsEnabledName(fileName)
            ? fileName
            : fileName[..^ResourcePackSupport.DisabledSuffix.Length];

        var target = ResourcePackSupport.UniqueTarget(dir, enabledName);

        try
        {
            if (Directory.Exists(source))
                Directory.Move(source, target);
            else
                File.Move(source, target);

            newName = Path.GetFileName(target);
            return PackToggle.Changed;
        }
        catch (Exception ex)
        {
            AppLog.Warn("ShaderCaps", "启用时改名失败 " + fileName + "：" + ex.Message);
            return PackToggle.Conflict;
        }
    }

    // ------------------------------------------------------------ 停用

    private static CapabilityResult DisablePack(CapabilityContext context)
    {
        var batch = context.Get("batch", "one").Trim().ToLowerInvariant();
        if (batch is not ("one" or "all" or "enabled" or "stale"))
            return CapabilityResult.Fail("SHADER_BAD_OPTION", "batch 只能是 one / all / enabled / stale");

        var cascade = context.Get("cascade", "pack").Trim().ToLowerInvariant();
        if (cascade is not ("pack" or "with-cache"))
            return CapabilityResult.Fail("SHADER_BAD_OPTION", "cascade 只能是 pack / with-cache");

        var force = context.Get("mode", "safe").Trim().Equals("force", StringComparison.OrdinalIgnoreCase);
        var keepCache = context.GetBool("keepCache", true);
        var targets = ResourcePackSupport.TargetInstances(context);

        return ResourcePackSupport.AcrossInstances(targets, instanceId =>
            DisableOne(context, instanceId, batch, cascade, force, keepCache));
    }

    private static CapabilityResult DisableOne(
        CapabilityContext context,
        string instanceId,
        string batch,
        string cascade,
        bool force,
        bool keepCache)
    {
        var dir = ResourcePackSupport.DirOf(Domain, instanceId);
        if (!Directory.Exists(dir))
        {
            return CapabilityResult.Fail("SHADER_NO_DIR",
                "实例 " + instanceId + " 还没有 " + ResourcePackSupport.DirName(Domain) + " 目录");
        }

        var all = ResourcePackSupport.Entries(Domain, instanceId, true, 1);
        var candidates = new List<string>();

        if (batch == "one")
        {
            var requested = context.Get("name").Trim().Trim('"');
            var fileName = ResourcePackSupport.Resolve(Domain, instanceId, requested);
            if (fileName is null)
                return ResourcePackSupport.NoPack(Domain, requested);
            candidates.Add(fileName);
        }
        else
        {
            foreach (var entry in all)
            {
                var path = Path.Combine(dir, entry.FileName.Replace('/', Path.DirectorySeparatorChar));
                var wanted = batch switch
                {
                    "enabled" => entry.Enabled,
                    "stale" => !ShaderSupport.Inspect(path).HasShadersFolder,
                    _ => true,
                };

                if (wanted)
                    candidates.Add(entry.FileName);
            }
        }

        if (candidates.Count == 0)
        {
            return CapabilityResult.Success(
                "没有需要停用的光影包（batch=" + batch + "，共扫描 "
                + all.Count.ToString(CultureInfo.InvariantCulture) + " 个）");
        }

        if (context.DryRun)
        {
            return CapabilityResult.Planned("（演练）将停用 "
                + candidates.Count.ToString(CultureInfo.InvariantCulture) + " 个光影包："
                + ResourcePackSupport.Brief(candidates, 4) + "；cascade=" + cascade
                + "、keepCache=" + (keepCache ? "true" : "false"));
        }

        var done = new List<string>();
        var skipped = new List<string>();
        var failed = new List<string>();
        var changed = new List<string>();

        foreach (var candidate in candidates)
        {
            context.Cancellation.ThrowIfCancellationRequested();

            var newName = candidate;
            var toggle = ResourcePackSupport.SetEnabled(Domain, instanceId, candidate, false, force, out newName);

            if (toggle is PackToggle.Missing or PackToggle.AlreadyInState)
            {
                skipped.Add(candidate);
                continue;
            }

            if (toggle == PackToggle.Conflict)
            {
                if (force)
                {
                    return CapabilityResult.Fail("SHADER_CONFLICT",
                        "停用失败（mode=force 立即中断）：" + candidate + "；此前已完成 "
                        + done.Count.ToString(CultureInfo.InvariantCulture) + " 个");
                }

                failed.Add(candidate);
                continue;
            }

            done.Add(newName);
            changed.Add(Path.Combine(dir, newName));

            if (cascade != "with-cache")
                continue;

            if (!keepCache)
            {
                var icon = Path.Combine(ResourcePackSupport.IconDirOf(Domain, instanceId),
                    ResourcePackSupport.DisplayName(newName) + ".png");
                if (File.Exists(icon))
                {
                    try
                    {
                        File.Delete(icon);
                        changed.Add(icon);
                    }
                    catch (Exception ex)
                    {
                        AppLog.Warn("ShaderCaps", "删除图标缓存失败：" + ex.Message);
                    }
                }
            }

            var order = ResourcePackSupport.ReadOrder(Domain, instanceId).ToList();
            if (order.RemoveAll(item => item.Equals(newName, StringComparison.OrdinalIgnoreCase)) > 0)
            {
                ResourcePackSupport.WriteOrder(Domain, instanceId, order);
                changed.Add(ResourcePackSupport.OrderFileOf(Domain, instanceId));
            }

            if (ResourcePackSupport.TouchIrisConfig(instanceId, newName, false))
                changed.Add(Path.Combine(InstanceRegistry.InstanceDirOf(instanceId), "config", "iris.properties"));
        }

        var message = "已在实例 " + instanceId + " 停用 "
                      + done.Count.ToString(CultureInfo.InvariantCulture) + " 个光影包";
        if (skipped.Count > 0)
            message += "；跳过 " + skipped.Count.ToString(CultureInfo.InvariantCulture) + " 个：" + ResourcePackSupport.Brief(skipped, 3);
        if (failed.Count > 0)
            message += "；失败 " + failed.Count.ToString(CultureInfo.InvariantCulture) + " 个：" + ResourcePackSupport.Brief(failed, 3);

        return CapabilityResult.Success(message, changed);
    }
}
