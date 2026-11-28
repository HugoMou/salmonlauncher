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
using System.Security.Cryptography;
using System.Text.Json;
using SL.Core.Instances;

namespace SL.Core.Capabilities.Executors;

/// <summary>模组诊断域执行器：依赖检查、重复检测、单文件元数据（全部只读）。</summary>
public sealed partial class ModInspectCapabilities : IExecutor
{
    /// <inheritdoc />
    public string Group => "mods";

    /// <inheritdoc />
    public IEnumerable<CapabilityDescriptor> Describe()
    {
        yield return new CapabilityDescriptor(
            "mod.checkDependencies",
            Group,
            "检查模组依赖",
            "静态扫描 jar 元数据，找出缺失依赖、重复安装与无法识别的文件。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id，留空使用最近使用的实例"),
                CapabilityParam.Choice("level", new[] { "all", "error", "warning", "info" }, "all", "只看某一级别"),
                CapabilityParam.Bool("summarizeOnly", false, "只给一句话摘要，不列明细"),
            });

        yield return new CapabilityDescriptor(
            "mod.detectDuplicates",
            Group,
            "检测重复模组",
            "按模组 id 或显示名分组，找出同一模组装了多个版本的情况。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id，留空使用最近使用的实例"),
                CapabilityParam.Choice("key", new[] { "modId", "name" }, "modId", "分组依据"),
                CapabilityParam.Bool("includeDisabled", true, "把已停用的模组也纳入比较"),
                CapabilityParam.Bool("detail", true, "列出每组的具体文件"),
            });

        yield return new CapabilityDescriptor(
            "mod.metadata",
            Group,
            "读取模组元数据",
            "解析单个 jar 的模组 id、版本、加载器与依赖清单。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("file", true, "模组文件名（可省略 .disabled 后缀）"),
                CapabilityParam.Text("instanceId", false, "实例 id，留空使用最近使用的实例"),
                CapabilityParam.Bool("includeDependencies", true, "包含依赖清单"),
                CapabilityParam.Bool("includeHash", false, "计算文件 SHA-256 指纹"),
                CapabilityParam.Choice("format", new[] { "text", "json" }, "text", "输出格式"),
            });
yield return new CapabilityDescriptor(
            "mod.metadata",
            Group,
            "读取模组元数据",
            "读取 fabric.mod.json / mods.toml / mcmod.info 并返回结构化信息。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id，留空用最近实例"),
                CapabilityParam.Text("modFile", true, "模组文件名或路径"),
                CapabilityParam.Choice("format", new[] { "json", "txt" }, "json", "输出格式"),
            });

        yield return new CapabilityDescriptor(
            "mod.detectDuplicates",
            Group,
            "检测重复模组",
            "按 ModId + 版本号或文件哈希去重，可只列出或自动停用多余副本。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Choice("mode", new[] { "list", "disableDuplicates" }, "list", "只列出还是自动停用"),
                CapabilityParam.Choice("by", new[] { "idVersion", "sha256" }, "idVersion", "去重依据"),
            });

        yield return new CapabilityDescriptor(
            "mod.shareCode",
            Group,
            "生成分享码",
            "把模组列表编码成短码，他人可一键导入同组模组。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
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
            "mod.inspectJar",
            Group,
            "检查 JAR",
            "解析模组 JAR 的 MANIFEST.MF、mcmod.info、mods.toml 等元数据。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Text("modFile", true, "模组文件名"),
                CapabilityParam.Choice("format", new[] { "txt", "json", "csv" }, "txt", "输出格式"),
            });

        yield return new CapabilityDescriptor(
            "mod.dependencies",
            Group,
            "依赖分析",
            "分析模组的依赖关系（依赖/被依赖/冲突/缺失）。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Text("modFile", false, "指定模组，留空分析全部"),
                CapabilityParam.Choice("mode", new[] { "tree", "flat", "missing", "conflicts" }, "tree", "分析模式"),
                CapabilityParam.Choice("format", new[] { "txt", "json", "dot" }, "txt", "输出格式"),
            });

        yield return new CapabilityDescriptor(
            "mod.mixins",
            Group,
            "Mixin 列表",
            "列出模组包含的 Mixin 配置与目标类。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Text("modFile", true, "模组文件名"),
                CapabilityParam.Choice("format", new[] { "txt", "json", "csv" }, "txt", "输出格式"),
            });

        yield return new CapabilityDescriptor(
            "mod.entries",
            Group,
            "入口点列表",
            "列出模组的所有入口点。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Text("modFile", true, "模组文件名"),
                CapabilityParam.Choice("format", new[] { "txt", "json", "csv" }, "txt", "输出格式"),
            });

        yield return new CapabilityDescriptor(
            "mod.resources",
            Group,
            "资源文件列表",
            "列出模组 JAR 内的资源文件（纹理、模型、语言等）。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Text("modFile", true, "模组文件名"),
                CapabilityParam.Choice("filter", new[] { "all", "textures", "models", "lang", "sounds" }, "all", "过滤类型"),
                CapabilityParam.Choice("format", new[] { "txt", "json", "csv" }, "txt", "输出格式"),
            });
    }

    /// <inheritdoc />
    public Task<CapabilityResult> ExecuteAsync(CapabilityContext context)
    {
        return context.CapabilityId.ToLowerInvariant() switch
        {
            "mod.checkdependencies" => Task.FromResult(CheckDependencies(context)),
            "mod.detectduplicates" => Task.FromResult(DetectDuplicates(context)),
            "mod.metadata" => Task.FromResult(Metadata(context)),
            "mod.inspectjar" => Task.FromResult(InspectJar(context)),
            "mod.dependencies" => Task.FromResult(Dependencies(context)),
            "mod.dependencygraph" => Task.FromResult(DependencyGraph(context)),
            "mod.mixins" => Task.FromResult(Mixins(context)),
            "mod.entries" => Task.FromResult(Entries(context)),
            "mod.resources" => Task.FromResult(Resources(context)),
            "mod.validateall" => Task.FromResult(ValidateAll(context)),
            "mod.sharecode" => Task.FromResult(ShareCode(context)),
            "mod.opensource" => Task.FromResult(OpenSource(context)),
            _ => Task.FromResult(CapabilityResult.Fail("CAP_UNSUPPORTED", "未实现：" + context.CapabilityId)),
        };
    }

    // ------------------------------------------------------------ 依赖检查

    private static CapabilityResult CheckDependencies(CapabilityContext context)
    {
        var modsDir = ModSupport.ModsDir(context, out var instanceId);
        if (modsDir.Length == 0)
            return CapabilityResult.Fail("MOD_NO_INSTANCE", "未找到可用实例，请先安装或指定 instanceId");

        var level = context.Get("level", "all").ToLowerInvariant();
        if (level is not ("all" or "error" or "warning" or "info"))
            return CapabilityResult.Fail("MOD_BAD_LEVEL", "level 只能是 all / error / warning / info");

        var summarizeOnly = context.GetBool("summarizeOnly", false);

        IReadOnlyList<ModIssue> issues;
        try
        {
            issues = ModDependencyChecker.Check(modsDir);
        }
        catch (Exception ex)
        {
            return CapabilityResult.Fail("MOD_CHECK_FAILED", "依赖检查失败：" + ex.Message);
        }

        var filtered = new List<ModIssue>();
        foreach (var issue in issues)
        {
            var matched = level switch
            {
                "error" => issue.Level == ModIssueLevel.Error,
                "warning" => issue.Level == ModIssueLevel.Warning,
                "info" => issue.Level == ModIssueLevel.Info,
                _ => true,
            };

            if (matched)
                filtered.Add(issue);
        }

        var summary = ModDependencyChecker.Summarize(filtered);
        if (summarizeOnly || filtered.Count == 0)
            return CapabilityResult.Success(summary);

        var detail = string.Join("；", filtered.Take(6).Select(i => i.Message));
        if (filtered.Count > 6)
            detail += " 等 " + filtered.Count.ToString(CultureInfo.InvariantCulture) + " 条";

        return CapabilityResult.Success(summary + "；" + detail);
    }

    // ------------------------------------------------------------ 重复检测

    private static CapabilityResult DetectDuplicates(CapabilityContext context)
    {
        var modsDir = ModSupport.ModsDir(context, out var instanceId);
        if (modsDir.Length == 0)
            return CapabilityResult.Fail("MOD_NO_INSTANCE", "未找到可用实例，请先安装或指定 instanceId");

        var key = context.Get("key", "modId").ToLowerInvariant();
        if (key is not ("modid" or "name"))
            return CapabilityResult.Fail("MOD_BAD_KEY", "key 只能是 modId 或 name");

        var includeDisabled = context.GetBool("includeDisabled", true);
        var detail = context.GetBool("detail", true);

        var mods = ModSupport.SafeListMods(instanceId);
        var groups = new Dictionary<string, List<ModInfo>>(StringComparer.OrdinalIgnoreCase);

        foreach (var info in mods)
        {
            if (!includeDisabled && !info.Enabled)
                continue;

            var meta = ModSupport.Describe(modsDir, info.FileName);
            string groupKey;
            if (meta is null)
                groupKey = "?" + info.BaseName;
            else if (key == "name")
                groupKey = meta.Name.Length == 0 ? meta.ModId : meta.Name;
            else
                groupKey = meta.ModId.Length == 0 ? "?" + info.BaseName : meta.ModId;

            if (!groups.TryGetValue(groupKey, out var bucket))
            {
                bucket = new List<ModInfo>();
                groups[groupKey] = bucket;
            }

            bucket.Add(info);
        }

        var duplicates = groups.Where(g => g.Value.Count > 1).ToList();
        if (duplicates.Count == 0)
            return CapabilityResult.Success("未发现重复模组");

        var lines = new List<string>();
        foreach (var group in duplicates)
        {
            var files = string.Join("、", group.Value.Select(m =>
                m.FileName + (m.Enabled ? "" : "（已停用）") + " " + ModSupport.SizeText(m.SizeBytes)));
            lines.Add(group.Key + " × " + group.Value.Count.ToString(CultureInfo.InvariantCulture)
                      + (detail ? "：" + files : ""));
        }

        return CapabilityResult.Success(
            "发现 " + duplicates.Count.ToString(CultureInfo.InvariantCulture) + " 组重复：" + string.Join("；", lines));
    }

    // ------------------------------------------------------------ 元数据

    private static CapabilityResult Metadata(CapabilityContext context)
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
        if (meta is null)
            return CapabilityResult.Fail("MOD_UNREADABLE", "无法识别该 jar 的模组信息：" + fileName);

        var includeDependencies = context.GetBool("includeDependencies", true);
        var includeHash = context.GetBool("includeHash", false);
        var format = context.Get("format", "text").ToLowerInvariant();
        if (format is not ("text" or "json"))
            return CapabilityResult.Fail("MOD_BAD_FORMAT", "format 只能是 text 或 json");

        var fullPath = Path.Combine(modsDir, fileName);
        long size = 0;
        var modified = "";
        var enabled = !fileName.EndsWith(".disabled", StringComparison.OrdinalIgnoreCase);

        try
        {
            var info = new FileInfo(fullPath);
            size = info.Length;
            modified = info.LastWriteTime.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
        }
        catch (Exception)
        {
            // 读不到文件属性时保留默认值，元数据本身仍可返回
        }

        var hash = includeHash ? HashOf(fullPath) : "";

        if (format == "json")
        {
            var payload = JsonSerializer.Serialize(new
            {
                file = fileName,
                modId = meta.ModId,
                name = meta.Name,
                version = meta.Version,
                loader = meta.Loader,
                enabled,
                sizeBytes = size,
                modifiedAt = modified,
                sha256 = hash,
                dependsOn = includeDependencies ? meta.DependsOn : Array.Empty<string>(),
            }, new JsonSerializerOptions { WriteIndented = false });

            return CapabilityResult.Success(payload);
        }

        var text = fileName + " — " + meta.Name + " " + meta.Version
                   + "（模组 id " + meta.ModId + "，加载器 " + meta.Loader + "，"
                   + (enabled ? "已启用" : "已停用") + "）"
                   + "；体积 " + ModSupport.SizeText(size)
                   + (modified.Length > 0 ? "，修改于 " + modified : "")
                   + (hash.Length > 0 ? "，SHA-256 " + hash : "");

        if (includeDependencies)
        {
            var deps = meta.DependsOn.Count == 0
                ? "无依赖"
                : "依赖 " + string.Join("、", meta.DependsOn);
            text += "；" + deps;
        }

        return CapabilityResult.Success(text);
    }

    /// <summary>计算文件 SHA-256；读不到时返回空串。</summary>
    private static string HashOf(string path)
    {
        try
        {
            using var stream = File.OpenRead(path);
            return Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
        }
        catch (Exception)
        {
            return "";
        }
    }

    // ------------------------------------------------------------ JAR 结构解析

    private static CapabilityResult InspectJar(CapabilityContext context)
    {
        var modsDir = ModSupport.ModsDir(context, out _);
        if (modsDir.Length == 0)
            return CapabilityResult.Fail("MOD_NO_INSTANCE", "未找到可用实例，请先安装或指定 instanceId");

        var requested = context.Get("modFile");
        if (requested.Length == 0)
            return CapabilityResult.Fail("MOD_NO_FILE", "缺少 modFile：模组文件名");

        var fileName = ModSupport.ResolveFile(modsDir, requested);
        if (fileName is null)
            return CapabilityResult.Fail("MOD_NOT_FOUND", "模组不存在：" + requested);

        var path = Path.Combine(modsDir, fileName);
        var format = context.Get("format", "txt").ToLowerInvariant();

        if (context.DryRun)
            return CapabilityResult.Planned("将解析 " + fileName + " 的 JAR 结构");

        try
        {
            using var archive = System.IO.Compression.ZipFile.OpenRead(path);
            var entries = archive.Entries.Select(entry => entry.FullName).ToList();

            var manifest = ReadEntry(archive, "META-INF/MANIFEST.MF");
            var fabric = ReadEntry(archive, "fabric.mod.json");
            var quilt = ReadEntry(archive, "quilt.mod.json");
            var modsToml = ReadEntry(archive, "META-INF/mods.toml");
            var mcmod = ReadEntry(archive, "mcmod.info");
            var mixinConfigs = entries.Count(name => name.EndsWith(".mixins.json", StringComparison.OrdinalIgnoreCase)
                                                     || name.EndsWith(".mixin.json", StringComparison.OrdinalIgnoreCase));

            var loader = fabric.Length > 0 ? "fabric"
                : quilt.Length > 0 ? "quilt"
                : modsToml.Length > 0 ? "forge/neoforge"
                : mcmod.Length > 0 ? "forge(legacy)"
                : "unknown";

            var rows = new List<IReadOnlyList<string>>
            {
                new[] { "文件", fileName },
                new[] { "体积", ModSupport.SizeText(new FileInfo(path).Length) },
                new[] { "条目数", entries.Count.ToString(CultureInfo.InvariantCulture) },
                new[] { "推断加载器", loader },
                new[] { "MANIFEST", manifest.Length > 0 ? "有（" + manifest.Length + " 字符）" : "无" },
                new[] { "fabric.mod.json", fabric.Length > 0 ? "有" : "无" },
                new[] { "mods.toml", modsToml.Length > 0 ? "有" : "无" },
                new[] { "mcmod.info", mcmod.Length > 0 ? "有" : "无" },
                new[] { "Mixin 配置", mixinConfigs.ToString(CultureInfo.InvariantCulture) + " 个" },
                new[] { "类文件", entries.Count(name => name.EndsWith(".class", StringComparison.OrdinalIgnoreCase))
                    .ToString(CultureInfo.InvariantCulture) + " 个" },
            };

            var body = LogTarget.Table(format, "JAR 结构 " + fileName,
                new[] { "项目", "值" }, rows);

            return CapabilityResult.Success("解析完成：" + fileName + Environment.NewLine + body);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return CapabilityResult.Fail("MOD_INSPECT_FAILED", "解析 JAR 失败：" + ex.Message);
        }
    }

    private static CapabilityResult Dependencies(CapabilityContext context)
    {
        var modsDir = ModSupport.ModsDir(context, out var instanceId);
        if (modsDir.Length == 0)
            return CapabilityResult.Fail("MOD_NO_INSTANCE", "未找到可用实例，请先安装或指定 instanceId");

        var mode = context.Get("mode", "tree").ToLowerInvariant();
        var requested = context.Get("modFile");
        var format = context.Get("format", "txt").ToLowerInvariant();

        var mods = ModSupport.SafeListMods(instanceId);
        if (mods.Count == 0)
            return CapabilityResult.Fail("MOD_EMPTY", "实例里没有模组");

        if (context.DryRun)
            return CapabilityResult.Planned("将分析 " + mods.Count.ToString(CultureInfo.InvariantCulture)
                + " 个模组的依赖（mode=" + mode + "）");

        var findings = Instances.ModDependencyChecker.Check(modsDir);
        var rows = new List<IReadOnlyList<string>>();

        if (mode == "missing" || mode == "conflicts")
        {
            foreach (var finding in findings)
            {
                var isWanted = mode == "missing"
                    ? finding.Level == ModIssueLevel.Error
                    : finding.Level == ModIssueLevel.Warning;
                if (!isWanted)
                    continue;
                rows.Add(new[]
                {
                    finding.Level.ToString(),
                    LogSupport.Clip(finding.Message, 260),
                });
            }

            var body = LogTarget.Table(format, mode == "missing" ? "缺失依赖" : "依赖冲突",
                new[] { "级别", "说明" }, rows);
            return CapabilityResult.Success("共 " + rows.Count.ToString(CultureInfo.InvariantCulture)
                + " 条" + Environment.NewLine + body);
        }

        var targets = requested.Length > 0
            ? mods.Where(mod => mod.FileName.Contains(requested, StringComparison.OrdinalIgnoreCase)
                                || mod.BaseName.Contains(requested, StringComparison.OrdinalIgnoreCase)).ToList()
            : mods.ToList();

        if (targets.Count == 0)
            return CapabilityResult.Fail("MOD_NOT_FOUND", "找不到模组：" + requested);

        foreach (var mod in targets)
        {
            var descriptor = ModSupport.Describe(modsDir, mod.FileName);
            var deps = descriptor?.DependsOn ?? Array.Empty<string>();
            rows.Add(new[]
            {
                mod.BaseName,
                deps.Count == 0 ? "（无声明依赖）" : string.Join(", ", deps.Take(6)),
            });
        }

        var table = LogTarget.Table(format, "依赖清单",
            new[] { "模组", "声明依赖" }, rows);

        return CapabilityResult.Success("分析 " + targets.Count.ToString(CultureInfo.InvariantCulture)
            + " 个模组，整体问题 " + findings.Count.ToString(CultureInfo.InvariantCulture)
            + " 条" + Environment.NewLine + table);
    }

    private static CapabilityResult DependencyGraph(CapabilityContext context)
    {
        var modsDir = ModSupport.ModsDir(context, out var instanceId);
        if (modsDir.Length == 0)
            return CapabilityResult.Fail("MOD_NO_INSTANCE", "未找到可用实例，请先安装或指定 instanceId");

        var format = context.Get("format", "dot").ToLowerInvariant();
        var mods = ModSupport.SafeListMods(instanceId);
        if (mods.Count == 0)
            return CapabilityResult.Fail("MOD_EMPTY", "实例里没有模组");

        if (context.DryRun)
            return CapabilityResult.Planned("将输出 " + mods.Count.ToString(CultureInfo.InvariantCulture)
                + " 个模组的依赖图（" + format + "）");

        var declared = new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var mod in mods)
        {
            var descriptor = ModSupport.Describe(modsDir, mod.FileName);
            declared[descriptor?.ModId ?? mod.BaseName] = descriptor?.DependsOn ?? Array.Empty<string>();
        }

        if (format == "dot")
        {
            var builder = new System.Text.StringBuilder();
            builder.AppendLine("digraph mods {");
            builder.AppendLine("  rankdir=LR;");
            foreach (var pair in declared)
            {
                builder.AppendLine("  \"" + pair.Key + "\";");
                foreach (var dependency in pair.Value)
                    builder.AppendLine("  \"" + pair.Key + "\" -> \"" + dependency + "\";");
            }
            builder.AppendLine("}");

            return CapabilityResult.Success("依赖图（DOT）：" + Environment.NewLine + builder.ToString());
        }

        var rows = declared
            .Select(pair => (IReadOnlyList<string>)new[]
            {
                pair.Key,
                pair.Value.Count.ToString(CultureInfo.InvariantCulture),
                pair.Value.Count == 0 ? "—" : string.Join(", ", pair.Value.Take(5)),
            })
            .OrderByDescending(row => int.Parse(row[1], CultureInfo.InvariantCulture))
            .ToList();

        var body = LogTarget.Table(format, "依赖图", new[] { "模组", "出边", "依赖" }, rows);
        return CapabilityResult.Success("共 " + declared.Count.ToString(CultureInfo.InvariantCulture)
            + " 个节点" + Environment.NewLine + body);
    }

    private static CapabilityResult Mixins(CapabilityContext context)
    {
        var modsDir = ModSupport.ModsDir(context, out _);
        if (modsDir.Length == 0)
            return CapabilityResult.Fail("MOD_NO_INSTANCE", "未找到可用实例，请先安装或指定 instanceId");

        var requested = context.Get("modFile");
        if (requested.Length == 0)
            return CapabilityResult.Fail("MOD_NO_FILE", "缺少 modFile：模组文件名");

        var fileName = ModSupport.ResolveFile(modsDir, requested);
        if (fileName is null)
            return CapabilityResult.Fail("MOD_NOT_FOUND", "模组不存在：" + requested);

        var format = context.Get("format", "txt").ToLowerInvariant();
        var path = Path.Combine(modsDir, fileName);

        if (context.DryRun)
            return CapabilityResult.Planned("将列出 " + fileName + " 里的 Mixin 配置");

        try
        {
            using var archive = System.IO.Compression.ZipFile.OpenRead(path);
            var configs = archive.Entries
                .Where(entry => entry.FullName.EndsWith(".mixins.json", StringComparison.OrdinalIgnoreCase)
                                || entry.FullName.EndsWith(".mixin.json", StringComparison.OrdinalIgnoreCase))
                .ToList();

            if (configs.Count == 0)
                return CapabilityResult.Success(fileName + " 里没有 Mixin 配置（可能不是 Mixin 模组）");

            var rows = new List<IReadOnlyList<string>>();
            foreach (var config in configs)
            {
                var text = ReadEntry(archive, config.FullName);
                var packages = System.Text.RegularExpressions.Regex.Matches(text, "\"([a-zA-Z0-9_.$]+)\"")
                    .Select(match => match.Groups[1].Value)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .Take(8)
                    .ToList();

                rows.Add(new[]
                {
                    config.FullName,
                    text.Length.ToString(CultureInfo.InvariantCulture),
                    string.Join(", ", packages),
                });
            }

            var body = LogTarget.Table(format, "Mixin 配置 " + fileName,
                new[] { "配置", "字符数", "引用" }, rows);

            return CapabilityResult.Success("共 " + configs.Count.ToString(CultureInfo.InvariantCulture)
                + " 个 Mixin 配置" + Environment.NewLine + body);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return CapabilityResult.Fail("MOD_MIXINS_FAILED", "读取 Mixin 失败：" + ex.Message);
        }
    }

    private static CapabilityResult Entries(CapabilityContext context)
    {
        var modsDir = ModSupport.ModsDir(context, out _);
        if (modsDir.Length == 0)
            return CapabilityResult.Fail("MOD_NO_INSTANCE", "未找到可用实例，请先安装或指定 instanceId");

        var requested = context.Get("modFile");
        if (requested.Length == 0)
            return CapabilityResult.Fail("MOD_NO_FILE", "缺少 modFile：模组文件名");

        var fileName = ModSupport.ResolveFile(modsDir, requested);
        if (fileName is null)
            return CapabilityResult.Fail("MOD_NOT_FOUND", "模组不存在：" + requested);

        var format = context.Get("format", "txt").ToLowerInvariant();
        var path = Path.Combine(modsDir, fileName);

        if (context.DryRun)
            return CapabilityResult.Planned("将列出 " + fileName + " 的入口点");

        try
        {
            using var archive = System.IO.Compression.ZipFile.OpenRead(path);
            var rows = new List<IReadOnlyList<string>>();

            var fabric = ReadEntry(archive, "fabric.mod.json");
            if (fabric.Length > 0)
            {
                using var document = System.Text.Json.JsonDocument.Parse(fabric);
                if (document.RootElement.TryGetProperty("entrypoints", out var entrypoints))
                {
                    foreach (var group in entrypoints.EnumerateObject())
                    {
                        foreach (var item in group.Value.EnumerateArray())
                        {
                            var name = item.ValueKind == System.Text.Json.JsonValueKind.String
                                ? item.GetString() ?? ""
                                : item.TryGetProperty("value", out var value) ? value.GetString() ?? "" : "";
                            if (name.Length > 0)
                                rows.Add(new[] { group.Name, name });
                        }
                    }
                }
            }

            var toml = ReadEntry(archive, "META-INF/mods.toml");
            if (toml.Length > 0)
            {
                foreach (var line in toml.Split('\n'))
                {
                    if (line.Contains("modId", StringComparison.OrdinalIgnoreCase)
                        || line.Contains("displayName", StringComparison.OrdinalIgnoreCase))
                        rows.Add(new[] { "mods.toml", line.Trim() });
                }
            }

            if (rows.Count == 0)
                return CapabilityResult.Success(fileName + " 里没有识别到入口点声明");

            var body = LogTarget.Table(format, "入口点 " + fileName,
                new[] { "类型", "入口" }, rows);

            return CapabilityResult.Success("共 " + rows.Count.ToString(CultureInfo.InvariantCulture)
                + " 个入口点" + Environment.NewLine + body);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException
                                       or System.Text.Json.JsonException)
        {
            return CapabilityResult.Fail("MOD_ENTRIES_FAILED", "读取入口点失败：" + ex.Message);
        }
    }

    private static CapabilityResult Resources(CapabilityContext context)
    {
        var modsDir = ModSupport.ModsDir(context, out _);
        if (modsDir.Length == 0)
            return CapabilityResult.Fail("MOD_NO_INSTANCE", "未找到可用实例，请先安装或指定 instanceId");

        var requested = context.Get("modFile");
        if (requested.Length == 0)
            return CapabilityResult.Fail("MOD_NO_FILE", "缺少 modFile：模组文件名");

        var fileName = ModSupport.ResolveFile(modsDir, requested);
        if (fileName is null)
            return CapabilityResult.Fail("MOD_NOT_FOUND", "模组不存在：" + requested);

        var filter = context.Get("filter", "all").ToLowerInvariant();
        var format = context.Get("format", "txt").ToLowerInvariant();
        var path = Path.Combine(modsDir, fileName);

        if (context.DryRun)
            return CapabilityResult.Planned("将列出 " + fileName + " 里的资源文件（" + filter + "）");

        try
        {
            using var archive = System.IO.Compression.ZipFile.OpenRead(path);
            var prefix = filter switch
            {
                "textures" => "assets/",
                "models" => "assets/",
                "lang" => "assets/",
                "sounds" => "assets/",
                _ => "",
            };

            var suffix = filter switch
            {
                "textures" => ".png",
                "models" => ".json",
                "lang" => ".json",
                "sounds" => ".ogg",
                _ => "",
            };

            var matched = archive.Entries
                .Where(entry => entry.FullName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
                                && (suffix.Length == 0
                                    || entry.FullName.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)))
                .Where(entry => filter != "lang"
                                || entry.FullName.Contains("/lang/", StringComparison.OrdinalIgnoreCase))
                .OrderBy(entry => entry.FullName, StringComparer.OrdinalIgnoreCase)
                .ToList();

            var rows = matched.Take(500)
                .Select(entry => (IReadOnlyList<string>)new[]
                {
                    entry.FullName,
                    ModSupport.SizeText(entry.Length),
                })
                .ToList();

            var body = LogTarget.Table(format, "资源文件 " + fileName,
                new[] { "路径", "体积" }, rows);

            return CapabilityResult.Success("命中 " + matched.Count.ToString(CultureInfo.InvariantCulture)
                + " 个资源文件" + Environment.NewLine + body);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return CapabilityResult.Fail("MOD_RESOURCES_FAILED", "读取资源失败：" + ex.Message);
        }
    }

    private static CapabilityResult ValidateAll(CapabilityContext context)
    {
        var modsDir = ModSupport.ModsDir(context, out var instanceId);
        if (modsDir.Length == 0)
            return CapabilityResult.Fail("MOD_NO_INSTANCE", "未找到可用实例，请先安装或指定 instanceId");

        var mode = context.Get("mode", "quick").ToLowerInvariant();
        var format = context.Get("format", "txt").ToLowerInvariant();

        var mods = ModSupport.SafeListMods(instanceId);
        if (mods.Count == 0)
            return CapabilityResult.Fail("MOD_EMPTY", "实例里没有模组");

        if (context.DryRun)
            return CapabilityResult.Planned("将校验 " + mods.Count.ToString(CultureInfo.InvariantCulture)
                + " 个模组（mode=" + mode + "）");

        var rows = new List<IReadOnlyList<string>>();
        foreach (var mod in mods)
        {
            if (context.Cancellation.IsCancellationRequested)
                return CapabilityResult.Fail("CAP_CANCELLED", "操作已取消");

            var path = Path.Combine(modsDir, mod.FileName);
            var problems = new List<string>();

            if (!File.Exists(path))
            {
                problems.Add("文件缺失");
            }
            else
            {
                try
                {
                    using var archive = System.IO.Compression.ZipFile.OpenRead(path);
                    var hasMeta = archive.Entries.Any(entry =>
                        entry.FullName is "fabric.mod.json" or "quilt.mod.json"
                            or "META-INF/mods.toml" or "mcmod.info");
                    if (!hasMeta)
                        problems.Add("无模组元数据");
                    if (mode != "quick" && new FileInfo(path).Length == 0)
                        problems.Add("空文件");
                }
                catch (Exception ex) when (ex is IOException or InvalidDataException)
                {
                    problems.Add("JAR 损坏：" + ex.Message);
                }
            }

            var descriptor = ModSupport.Describe(modsDir, mod.FileName);
            if (descriptor is null || descriptor.ModId.Length == 0)
                problems.Add("无法解析 modId");

            if (problems.Count > 0)
                rows.Add(new[] { mod.FileName, string.Join("；", problems) });
        }

        var body = LogTarget.Table(format, "模组校验 " + instanceId,
            new[] { "文件", "问题" }, rows);

        return rows.Count == 0
            ? CapabilityResult.Success("校验 " + mods.Count.ToString(CultureInfo.InvariantCulture)
                + " 个模组，全部通过")
            : CapabilityResult.Fail("MOD_VALIDATE_FAILED",
                "校验 " + mods.Count.ToString(CultureInfo.InvariantCulture) + " 个模组，发现 "
                + rows.Count.ToString(CultureInfo.InvariantCulture) + " 个有问题"
                + Environment.NewLine + body);
    }

    private static string ReadEntry(System.IO.Compression.ZipArchive archive, string name)
    {
        var entry = archive.GetEntry(name);
        if (entry is null)
            return "";
        using var stream = entry.Open();
        using var reader = new StreamReader(stream, System.Text.Encoding.UTF8);
        return reader.ReadToEnd();
    }
}
