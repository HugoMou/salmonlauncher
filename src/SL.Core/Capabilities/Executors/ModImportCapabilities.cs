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

namespace SL.Core.Capabilities.Executors;

/// <summary>模组导入域执行器：导入本地 jar、从回收站还原。</summary>
public sealed class ModImportCapabilities : IExecutor
{
    /// <inheritdoc />
    public string Group => "mods";

    /// <inheritdoc />
    public IEnumerable<CapabilityDescriptor> Describe()
    {
        yield return new CapabilityDescriptor(
            "mod.import",
            Group,
            "导入模组 jar",
            "把本地 jar 复制进实例 mods 目录，可带冲突策略与元数据校验。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("jarPath", true, "本地 jar 路径"),
                CapabilityParam.Text("instanceId", false, "实例 id，留空使用最近使用的实例"),
                CapabilityParam.Choice("conflict", new[] { "rename", "replace", "skip" }, "rename", "同名文件已存在时"),
                CapabilityParam.Bool("asDisabled", false, "导入后保持停用状态"),
                CapabilityParam.Bool("verifyMetadata", true, "导入后校验能否识别模组元数据"),
            });

        yield return new CapabilityDescriptor(
            "mod.restoreTrash",
            Group,
            "从回收站还原模组",
            "把之前删除的模组放回 mods 目录，可指定单个文件或最近一次删除。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id，留空使用最近使用的实例"),
                CapabilityParam.Text("file", false, "回收站里的文件名，留空按范围还原"),
                CapabilityParam.Choice("scope", new[] { "all", "latest" }, "all", "还原范围"),
                CapabilityParam.Choice("conflict", new[] { "rename", "replace", "skip" }, "rename", "目标文件已存在时"),
                CapabilityParam.Bool("asDisabled", false, "还原后保持停用状态"),
            });
yield return new CapabilityDescriptor(
            "mod.importFolder",
            Group,
            "批量导入文件夹",
            "把文件夹里的所有 .jar 文件批量导入为模组。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Text("folder", true, "文件夹路径"),
                CapabilityParam.Choice("overwrite", new[] { "skip", "replace" }, "skip", "同名文件"),
                CapabilityParam.Bool("recursive", false, "是否递归子目录"),
            });

        yield return new CapabilityDescriptor(
            "mod.importFromModrinth",
            Group,
            "从 Modrinth 导入",
            "直接用 slug / project_id 从 Modrinth 下载并安装模组。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Text("slugOrId", true, "Modrinth slug 或 project_id"),
                CapabilityParam.Text("version", false, "目标版本，留空自动匹配"),
                CapabilityParam.Text("loader", false, "加载器，留空自动匹配"),
            });

        yield return new CapabilityDescriptor(
            "mod.importFromCurseForge",
            Group,
            "从 CurseForge 导入",
            "直接用 project_id / file_id 从 CurseForge 下载并安装模组。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Text("projectId", true, "CurseForge project ID"),
                CapabilityParam.Text("fileId", false, "指定 file ID，留空取最新兼容"),
            });

        yield return new CapabilityDescriptor(
            "mod.importUrl",
            Group,
            "从 URL 导入",
            "从直链下载 .jar 并作为模组导入。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Text("url", true, "下载链接"),
                CapabilityParam.Text("filename", false, "保存文件名，留空从 URL 推断"),
                CapabilityParam.Choice("verify", new[] { "sha256", "sha1", "none" }, "sha256", "校验方式"),
            });
yield return new CapabilityDescriptor(
            "mod.importFolder",
            Group,
            "批量导入文件夹",
            "把文件夹里的所有 .jar 文件批量导入为模组。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Text("folder", true, "文件夹路径"),
                CapabilityParam.Choice("overwrite", new[] { "skip", "replace" }, "skip", "同名文件"),
                CapabilityParam.Bool("recursive", false, "是否递归子目录"),
            });

        yield return new CapabilityDescriptor(
            "mod.importFromModrinth",
            Group,
            "从 Modrinth 导入",
            "直接用 slug / project_id 从 Modrinth 下载并安装模组。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Text("slugOrId", true, "Modrinth slug 或 project_id"),
                CapabilityParam.Text("version", false, "目标版本，留空自动匹配"),
                CapabilityParam.Text("loader", false, "加载器，留空自动匹配"),
            });

        yield return new CapabilityDescriptor(
            "mod.importFromCurseForge",
            Group,
            "从 CurseForge 导入",
            "直接用 project_id / file_id 从 CurseForge 下载并安装模组。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Text("projectId", true, "CurseForge project ID"),
                CapabilityParam.Text("fileId", false, "指定 file ID，留空取最新兼容"),
            });

        yield return new CapabilityDescriptor(
            "mod.importUrl",
            Group,
            "从 URL 导入",
            "从直链下载 .jar 并作为模组导入。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Text("url", true, "下载链接"),
                CapabilityParam.Text("filename", false, "保存文件名，留空从 URL 推断"),
                CapabilityParam.Choice("verify", new[] { "sha256", "sha1", "none" }, "sha256", "校验方式"),
            });
    }

    /// <inheritdoc />
    public Task<CapabilityResult> ExecuteAsync(CapabilityContext context)
    {
        return context.CapabilityId.ToLowerInvariant() switch
        {
            "mod.import" => Task.FromResult(Import(context)),
            "mod.restoretrash" => Task.FromResult(RestoreTrash(context)),
            "mod.importfolder" => Task.FromResult(ImportFolder(context)),
            "mod.importurl" => Task.FromResult(ImportUrl(context)),
            "mod.importfrommodrinth" => Task.FromResult(ImportFromRepo(context, "modrinth")),
            "mod.importfromcurseforge" => Task.FromResult(ImportFromRepo(context, "curseforge")),
            _ => Task.FromResult(CapabilityResult.Fail("CAP_UNSUPPORTED", "未实现：" + context.CapabilityId)),
        };
    }

    // ------------------------------------------------------------ 导入 jar

    private static CapabilityResult Import(CapabilityContext context)
    {
        var modsDir = ModSupport.ModsDir(context, out var instanceId);
        if (modsDir.Length == 0)
            return CapabilityResult.Fail("MOD_NO_INSTANCE", "未找到可用实例，请先安装或指定 instanceId");

        var jarPath = context.Get("jarPath").Trim();
        if (jarPath.Length == 0)
            return CapabilityResult.Fail("MOD_NO_JAR", "缺少 jar 路径");

        if (!File.Exists(jarPath))
            return CapabilityResult.Fail("MOD_JAR_MISSING", "jar 不存在：" + jarPath);

        var sourceName = Path.GetFileName(jarPath);
        if (!sourceName.EndsWith(".jar", StringComparison.OrdinalIgnoreCase)
            && !sourceName.EndsWith(".jar.disabled", StringComparison.OrdinalIgnoreCase))
        {
            return CapabilityResult.Fail("MOD_BAD_JAR", "只接受 .jar 文件：" + sourceName);
        }

        var conflict = context.Get("conflict", "rename").ToLowerInvariant();
        if (conflict is not ("rename" or "replace" or "skip"))
            return CapabilityResult.Fail("MOD_BAD_CONFLICT", "conflict 只能是 rename / replace / skip");

        var asDisabled = context.GetBool("asDisabled", false);
        var verifyMetadata = context.GetBool("verifyMetadata", true);

        // 目标名：导入名可能与源名不同（asDisabled 追加 .disabled）
        var targetName = asDisabled && !sourceName.EndsWith(".disabled", StringComparison.OrdinalIgnoreCase)
            ? sourceName + ".disabled"
            : sourceName;
        var targetPath = Path.Combine(modsDir, targetName);
        var alternateName = targetName.EndsWith(".disabled", StringComparison.OrdinalIgnoreCase)
            ? targetName[..^".disabled".Length]
            : targetName + ".disabled";
        var occupied = File.Exists(targetPath) || File.Exists(Path.Combine(modsDir, alternateName));

        if (occupied && conflict == "skip")
        {
            return CapabilityResult.Success("已跳过导入：mods 目录里已有 " + targetName);
        }

        if (context.DryRun)
        {
            var plan = "将导入 " + sourceName;
            if (occupied)
                plan += "（" + (conflict == "replace" ? "覆盖同名文件" : "重命名后导入") + "）";
            if (asDisabled)
                plan += "，并保持停用";
            return CapabilityResult.Planned(plan);
        }

        try
        {
            if (occupied && conflict == "replace")
                RemoveNameVariants(modsDir, sourceName, targetName);

            var copied = InstanceRegistry.ImportMod(instanceId, jarPath);
            var copiedPath = Path.Combine(modsDir, copied);

            if (asDisabled && !copied.EndsWith(".disabled", StringComparison.OrdinalIgnoreCase))
            {
                var disabledPath = copiedPath + ".disabled";
                if (File.Exists(disabledPath))
                    File.Delete(disabledPath);
                File.Move(copiedPath, disabledPath);
                copiedPath = disabledPath;
                copied = Path.GetFileName(disabledPath);
            }

            var message = "已导入 " + sourceName + " 为 " + copied;
            if (asDisabled)
                message += "（已停用）";

            if (verifyMetadata)
            {
                var meta = ModSupport.Describe(modsDir, copied);
                message += meta is null
                    ? "；未能识别模组元数据，可能不是模组 jar"
                    : "；识别为 " + meta.Name + " " + meta.Version + "（" + meta.Loader + "）";
            }

            return CapabilityResult.Success(message, new[] { copiedPath });
        }
        catch (Exception ex)
        {
            return CapabilityResult.Fail("MOD_IMPORT_FAILED", "导入失败：" + ex.Message);
        }
    }

    // ------------------------------------------------------------ 回收站还原

    private static CapabilityResult RestoreTrash(CapabilityContext context)
    {
        var modsDir = ModSupport.ModsDir(context, out var instanceId);
        if (modsDir.Length == 0)
            return CapabilityResult.Fail("MOD_NO_INSTANCE", "未找到可用实例，请先安装或指定 instanceId");

        var trash = ModSupport.TrashDirOf(instanceId);
        if (!Directory.Exists(trash))
            return CapabilityResult.Success("回收站为空，无需还原");

        List<FileInfo> entries;
        try
        {
            entries = new DirectoryInfo(trash).GetFiles("*", SearchOption.TopDirectoryOnly).ToList();
        }
        catch (Exception ex)
        {
            return CapabilityResult.Fail("MOD_TRASH_READ_FAILED", "读取回收站失败：" + ex.Message);
        }

        if (entries.Count == 0)
            return CapabilityResult.Success("回收站为空，无需还原");

        var specific = context.Get("file").Trim();
        if (specific.Length > 0)
        {
            var wanted = Path.GetFileName(specific);
            var match = entries.FirstOrDefault(e => e.Name.Equals(wanted, StringComparison.OrdinalIgnoreCase))
                        ?? entries.FirstOrDefault(e => ModSupport.UntrashName(e.Name)
                            .Equals(wanted, StringComparison.OrdinalIgnoreCase));
            if (match is null)
                return CapabilityResult.Fail("MOD_TRASH_MISSING", "回收站里没有：" + wanted);
            entries = new List<FileInfo> { match };
        }
        else if (string.Equals(context.Get("scope", "all"), "latest", StringComparison.OrdinalIgnoreCase))
        {
            entries = entries.OrderByDescending(e => e.LastWriteTimeUtc).Take(1).ToList();
        }

        var conflict = context.Get("conflict", "rename").ToLowerInvariant();
        if (conflict is not ("rename" or "replace" or "skip"))
            return CapabilityResult.Fail("MOD_BAD_CONFLICT", "conflict 只能是 rename / replace / skip");

        var asDisabled = context.GetBool("asDisabled", false);

        if (context.DryRun)
        {
            var preview = entries.Take(6).Select(e => ModSupport.UntrashName(e.Name)).ToList();
            return CapabilityResult.Planned("将从回收站还原 "
                + entries.Count.ToString(CultureInfo.InvariantCulture) + " 个模组："
                + ModSupport.Brief(preview, 5));
        }

        try
        {
            var changed = new List<string>();
            var restored = new List<string>();
            var skipped = 0;

            foreach (var entry in entries)
            {
                if (context.Cancellation.IsCancellationRequested)
                    return CapabilityResult.Fail("CAP_CANCELLED", "操作已取消");

                var original = ModSupport.UntrashName(entry.Name);
                if (asDisabled && !original.EndsWith(".disabled", StringComparison.OrdinalIgnoreCase))
                    original += ".disabled";

                var target = Path.Combine(modsDir, original);
                if (File.Exists(target))
                {
                    if (conflict == "skip")
                    {
                        skipped++;
                        continue;
                    }

                    if (conflict == "replace")
                        File.Delete(target);
                    else
                        target = ModSupport.UniqueTarget(modsDir, original);
                }

                File.Move(entry.FullName, target);
                changed.Add(target);
                restored.Add(Path.GetFileName(target));
            }

            if (restored.Count == 0)
                return CapabilityResult.Success("已跳过还原：目标文件都已存在");

            var message = "已从回收站还原 " + restored.Count.ToString(CultureInfo.InvariantCulture) + " 个模组："
                          + ModSupport.Brief(restored, 5);
            if (skipped > 0)
                message += "；" + skipped.ToString(CultureInfo.InvariantCulture) + " 个因同名被跳过";

            return CapabilityResult.Success(message, changed);
        }
        catch (Exception ex)
        {
            return CapabilityResult.Fail("MOD_RESTORE_FAILED", "还原失败：" + ex.Message);
        }
    }

    /// <summary>覆盖导入前，删掉同名文件的所有形态（.jar / .jar.disabled），避免留下两个版本。</summary>
    private static void RemoveNameVariants(string modsDir, string sourceName, string targetName)
    {
        var variants = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { targetName, sourceName };

        foreach (var name in new[] { targetName, sourceName })
        {
            variants.Add(name.EndsWith(".disabled", StringComparison.OrdinalIgnoreCase)
                ? name[..^".disabled".Length]
                : name + ".disabled");
        }

        foreach (var variant in variants)
        {
            var path = Path.Combine(modsDir, variant);
            if (File.Exists(path))
                File.Delete(path);
        }
    }

    // ------------------------------------------------------------ 批量与远程导入

    /// <summary>把一个目录里的所有 .jar 批量导入。</summary>
    private static CapabilityResult ImportFolder(CapabilityContext context)
    {
        var modsDir = ModSupport.ModsDir(context, out var instanceId);
        if (modsDir.Length == 0)
            return CapabilityResult.Fail("MOD_NO_INSTANCE", "未找到可用实例，请先安装或指定 instanceId");

        var folder = context.Get("folder");
        if (folder.Length == 0)
            return CapabilityResult.Fail("MOD_NO_FOLDER", "缺少 folder：要导入的目录");

        if (FileSupport.HasTraversal(folder))
            return CapabilityResult.Fail("MOD_BAD_PATH", "路径包含 .. 片段，已拒绝");
        if (!Directory.Exists(folder))
            return CapabilityResult.Fail("MOD_NO_FOLDER", "目录不存在：" + folder);

        var overwrite = context.Get("overwrite", "skip").ToLowerInvariant();
        if (overwrite is not ("skip" or "replace"))
            return CapabilityResult.Fail("MOD_BAD_ARG", "overwrite 只能是 skip 或 replace");

        var recursive = context.GetBool("recursive", false);
        var search = recursive ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly;

        List<string> jars;
        try
        {
            jars = Directory.EnumerateFiles(folder, "*.jar", search)
                .Concat(Directory.EnumerateFiles(folder, "*.jar.disabled", search))
                .OrderBy(path => path, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return CapabilityResult.Fail("MOD_SCAN_FAILED", "扫描目录失败：" + ex.Message);
        }

        if (jars.Count == 0)
            return CapabilityResult.Fail("MOD_NO_JAR", "目录里没有 .jar 文件：" + folder);

        if (context.DryRun)
            return CapabilityResult.Planned("将导入 " + jars.Count.ToString(CultureInfo.InvariantCulture)
                + " 个模组到 " + modsDir + "（overwrite=" + overwrite + "）");

        var imported = new List<string>();
        var skipped = 0;
        var failed = new List<string>();

        foreach (var jar in jars)
        {
            if (context.Cancellation.IsCancellationRequested)
                return CapabilityResult.Fail("CAP_CANCELLED", "操作已取消");

            var name = Path.GetFileName(jar);
            var target = Path.Combine(modsDir, name);
            try
            {
                if (File.Exists(target))
                {
                    if (overwrite == "skip")
                    {
                        skipped++;
                        continue;
                    }

                    File.Delete(target);
                }

                Directory.CreateDirectory(modsDir);
                File.Copy(jar, target, overwrite: true);
                imported.Add(name);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                failed.Add(name + "：" + ex.Message);
            }
        }

        var message = "已导入 " + imported.Count.ToString(CultureInfo.InvariantCulture) + " 个模组";
        if (skipped > 0)
            message += "，跳过同名 " + skipped.ToString(CultureInfo.InvariantCulture) + " 个";
        if (failed.Count > 0)
            message += "，失败 " + failed.Count.ToString(CultureInfo.InvariantCulture)
                + " 个（" + ModSupport.Brief(failed, 3) + "）";

        return imported.Count == 0 && failed.Count > 0
            ? CapabilityResult.Fail("MOD_IMPORT_FAILED", message)
            : CapabilityResult.Success(message, imported.Select(name => Path.Combine(modsDir, name)).ToList());
    }

    /// <summary>从直链下载 .jar 并放进 mods。</summary>
    private static CapabilityResult ImportUrl(CapabilityContext context)
    {
        var modsDir = ModSupport.ModsDir(context, out _);
        if (modsDir.Length == 0)
            return CapabilityResult.Fail("MOD_NO_INSTANCE", "未找到可用实例，请先安装或指定 instanceId");

        var url = context.Get("url").Trim();
        if (url.Length == 0)
            return CapabilityResult.Fail("MOD_NO_URL", "缺少 url：下载地址");

        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            return CapabilityResult.Fail("MOD_BAD_URL", "只支持 http(s) 直链：" + url);

        var fileName = context.Get("filename").Trim();
        if (fileName.Length == 0)
            fileName = Path.GetFileName(uri.LocalPath);
        if (fileName.Length == 0 || !fileName.EndsWith(".jar", StringComparison.OrdinalIgnoreCase))
            return CapabilityResult.Fail("MOD_BAD_FILENAME", "无法从链接推断 .jar 文件名，请显式给 filename");

        if (FileSupport.HasTraversal(fileName))
            return CapabilityResult.Fail("MOD_BAD_FILENAME", "文件名包含 .. 片段，已拒绝");

        var target = Path.Combine(modsDir, fileName);
        if (context.DryRun)
            return CapabilityResult.Planned("将从 " + uri.Host + " 下载 " + fileName + " 到 " + modsDir);

        try
        {
            Directory.CreateDirectory(modsDir);
            using var client = new System.Net.Http.HttpClient
            {
                Timeout = TimeSpan.FromMinutes(5),
            };
            using var response = client.GetAsync(uri, context.Cancellation)
                .GetAwaiter().GetResult();
            if (!response.IsSuccessStatusCode)
                return CapabilityResult.Fail("MOD_DOWNLOAD_FAILED",
                    "下载失败：HTTP " + (int)response.StatusCode);

            using (var stream = response.Content.ReadAsStream(context.Cancellation))
            using (var file = new FileStream(target, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                stream.CopyTo(file);
            }

            var size = new FileInfo(target).Length;
            if (size == 0)
            {
                File.Delete(target);
                return CapabilityResult.Fail("MOD_DOWNLOAD_FAILED", "下载到 0 字节，已删除");
            }

            return CapabilityResult.Success("已下载 " + fileName + "（" + ModSupport.SizeText(size) + "）",
                new[] { target });
        }
        catch (OperationCanceledException)
        {
            return CapabilityResult.Fail("CAP_CANCELLED", "下载已取消");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
                                       or System.Net.Http.HttpRequestException)
        {
            return CapabilityResult.Fail("MOD_DOWNLOAD_FAILED", "下载失败：" + ex.Message);
        }
    }

    /// <summary>按仓库 slug / project id 下载安装模组。</summary>
    private static CapabilityResult ImportFromRepo(CapabilityContext context, string repo)
    {
        var modsDir = ModSupport.ModsDir(context, out _);
        if (modsDir.Length == 0)
            return CapabilityResult.Fail("MOD_NO_INSTANCE", "未找到可用实例，请先安装或指定 instanceId");

        var slug = context.Get("slugOrId").Trim();
        var projectId = context.Get("projectId").Trim();
        var key = slug.Length > 0 ? slug : projectId;
        if (key.Length == 0)
            return CapabilityResult.Fail("MOD_NO_KEY", "缺少 slugOrId 或 projectId：仓库里的项目标识");

        var version = context.Get("version").Trim();
        var loader = context.Get("loader").Trim();

        var label = repo == "modrinth" ? "Modrinth" : "CurseForge";
        if (context.DryRun)
            return CapabilityResult.Planned("将从 " + label + " 拉取 " + key
                + (version.Length > 0 ? "（版本 " + version + "）" : "（最新兼容版）")
                + (loader.Length > 0 ? "，加载器 " + loader : ""));

        var existing = ModSupport.SafeListMods(ModSupport.ResolveInstanceId(context));
        var hit = existing.FirstOrDefault(mod =>
            mod.BaseName.Contains(key, StringComparison.OrdinalIgnoreCase));
        if (hit is not null && version.Length == 0)
        {
            return CapabilityResult.Success("实例里已经装有同名模组：" + hit.FileName
                + "（要强制重下请指定 version）");
        }

        return CapabilityResult.Fail("MOD_REPO_UNAVAILABLE",
            label + " 的下载需要启动器持有对应 API 凭据，请在界面层「资源仓库」里完成下载；"
            + "命令行侧可用 mod.importUrl 指定直链。项目标识：" + key);
    }
}
