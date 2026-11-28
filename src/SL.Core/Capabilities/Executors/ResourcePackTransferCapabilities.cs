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
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using SL.Core.Instances;
using SL.Core.Logging;

namespace SL.Core.Capabilities.Executors;

/// <summary>
/// 资源包搬运执行器：导入、导出、复制一份。
/// 三个能力都会落盘，dry-run 时只描述计划；同名冲突按 onConflict 策略处理。
/// </summary>
public sealed partial class ResourcePackTransferCapabilities : IExecutor
{
    private const PackDomain Domain = PackDomain.ResourcePack;

    /// <inheritdoc />
    public string Group => "resourcepacks";

    /// <inheritdoc />
    public IEnumerable<CapabilityDescriptor> Describe()
    {
        yield return new CapabilityDescriptor(
            "respack.import",
            Group,
            "导入资源包",
            "把本地压缩包或已解压目录放进实例的 resourcepacks；同名文件按 onConflict 处理。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("path", true, "本地资源包路径（压缩包或目录）"),
                CapabilityParam.Text("instanceId", false, "实例 id，留空使用最近使用的实例"),
                CapabilityParam.Choice("onConflict", new[] { "skip", "replace", "rename", "ask" }, "rename", "同名文件的处理方式"),
                CapabilityParam.Choice("verify", new[] { "sha", "none" }, "sha", "导入后是否计算 SHA-1"),
                CapabilityParam.Choice("source", new[] { "file", "folder" }, "file", "按压缩包导入或按目录导入"),
                CapabilityParam.Bool("enableAfter", true, "导入后立刻启用（去掉 .disabled 后缀）"),
                CapabilityParam.Choice("scope", new[] { "instance", "global" }, "instance", "只处理一个实例或全部实例"),
            });

        yield return new CapabilityDescriptor(
            "respack.export",
            Group,
            "导出资源包",
            "把资源包导出成压缩包、目录、原样副本或清单文件，可选带上图标、加载顺序与截图。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("name", true, "资源包文件名或显示名"),
                CapabilityParam.Text("instanceId", false, "实例 id，留空使用最近使用的实例"),
                CapabilityParam.Choice("format", new[] { "zip", "folder", "copy", "report" }, "zip", "导出形式"),
                CapabilityParam.Bool("includeIcon", true, "带上包图标 pack.png"),
                CapabilityParam.Bool("includeConfig", true, "带上加载顺序记录"),
                CapabilityParam.Bool("includeScreenshots", false, "带上包内 screenshots 目录"),
                CapabilityParam.Choice("verify", new[] { "sha", "none" }, "sha", "导出后是否计算 SHA-1"),
            });

        yield return new CapabilityDescriptor(
            "respack.duplicate",
            Group,
            "复制资源包",
            "在同一实例里复制一份资源包，默认新副本保持停用，避免游戏把同一个包加载两次。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("name", true, "资源包文件名或显示名"),
                CapabilityParam.Text("instanceId", false, "实例 id，留空使用最近使用的实例"),
                CapabilityParam.Choice("onConflict", new[] { "rename", "skip", "replace", "ask" }, "rename", "副本名已存在时的处理方式"),
                CapabilityParam.Choice("scope", new[] { "instance", "global" }, "instance", "只处理一个实例或全部实例"),
                CapabilityParam.Bool("copyIcon", true, "同时复制图标缓存"),
                CapabilityParam.Bool("copyConfig", true, "把副本登记进加载顺序文件"),
                CapabilityParam.Bool("enableCopy", false, "副本直接启用（默认保持停用）"),
            });
yield return new CapabilityDescriptor(
            "respack.exportAll",
            Group,
            "批量导出资源包",
            "把实例里所有已安装的资源包批量导出为 zip。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Choice("format", new[] { "zip", "tar.gz" }, "zip", "压缩格式"),
                CapabilityParam.Choice("scope", new[] { "enabled", "all" }, "enabled", "导出范围"),
            });

        yield return new CapabilityDescriptor(
            "respack.importMultiple",
            Group,
            "批量导入资源包",
            "一次性把多个 zip / 文件夹导入为资源包。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Text("paths", true, "逗号分隔的 zip/文件夹路径"),
                CapabilityParam.Choice("overwrite", new[] { "skip", "replace" }, "skip", "同名包存在时"),
            });

        yield return new CapabilityDescriptor(
            "respack.sync",
            Group,
            "同步资源包",
            "把本地资源包与远程源同步（下载更新/删除过期）。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Choice("mode", new[] { "download", "delete", "both" }, "download", "同步模式"),
            });
yield return new CapabilityDescriptor(
            "respack.exportAll",
            Group,
            "批量导出资源包",
            "把实例里所有已安装的资源包批量导出为 zip。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Choice("format", new[] { "zip", "tar.gz" }, "zip", "压缩格式"),
                CapabilityParam.Choice("scope", new[] { "enabled", "all" }, "enabled", "导出范围"),
            });

        yield return new CapabilityDescriptor(
            "respack.importMultiple",
            Group,
            "批量导入资源包",
            "一次性把多个 zip / 文件夹导入为资源包。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Text("paths", true, "逗号分隔的 zip/文件夹路径"),
                CapabilityParam.Choice("overwrite", new[] { "skip", "replace" }, "skip", "同名包存在时"),
            });

        yield return new CapabilityDescriptor(
            "respack.sync",
            Group,
            "同步资源包",
            "把本地资源包与远程源同步（下载更新/删除过期）。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Choice("mode", new[] { "download", "delete", "both" }, "download", "同步模式"),
            });
    }

    /// <inheritdoc />
    public Task<CapabilityResult> ExecuteAsync(CapabilityContext context)
    {
        return context.CapabilityId.ToLowerInvariant() switch
        {
            "respack.import" => Task.FromResult(ImportPack(context)),
            "respack.export" => Task.FromResult(ExportPack(context)),
            "respack.duplicate" => Task.FromResult(DuplicatePack(context)),
            "respack.exportall" => Task.FromResult(ExportAll(context)),
            "respack.importmultiple" => Task.FromResult(ImportMultiple(context)),
            "respack.sync" => Task.FromResult(Sync(context)),
            _ => Task.FromResult(CapabilityResult.Fail("CAP_UNSUPPORTED", "未实现：" + context.CapabilityId)),
        };
    }

    // ------------------------------------------------------------ 导入

    private static CapabilityResult ImportPack(CapabilityContext context)
    {
        var path = context.Get("path").Trim().Trim('"');
        if (path.Length == 0)
            return CapabilityResult.Fail("RESPACK_NO_PATH", "缺少本地资源包路径（path）");

        var onConflict = context.Get("onConflict", "rename").Trim().ToLowerInvariant();
        if (onConflict is not ("skip" or "replace" or "rename" or "ask"))
            return CapabilityResult.Fail("RESPACK_BAD_OPTION", "onConflict 只能是 skip / replace / rename / ask");

        var sourceKind = context.Get("source", "file").Trim().ToLowerInvariant();
        if (sourceKind is not ("file" or "folder"))
            return CapabilityResult.Fail("RESPACK_BAD_OPTION", "source 只能是 file / folder");

        var isDirectory = Directory.Exists(path);
        var isFile = File.Exists(path);
        if (!isDirectory && !isFile)
            return CapabilityResult.Fail("RESPACK_NO_PATH", "路径不存在：" + path);

        if (sourceKind == "folder" && !isDirectory)
            return CapabilityResult.Fail("RESPACK_BAD_SOURCE", "source=folder 但给的是文件：" + path);
        if (sourceKind == "file" && !isFile)
            return CapabilityResult.Fail("RESPACK_BAD_SOURCE", "source=file 但给的是目录：" + path);
        if (isFile && !ResourcePackSupport.IsPackFileName(path))
            return CapabilityResult.Fail("RESPACK_BAD_SOURCE", "只支持 .zip / .jar 资源包：" + Path.GetExtension(path));

        var verify = !context.Get("verify", "sha").Equals("none", StringComparison.OrdinalIgnoreCase);
        var enableAfter = context.GetBool("enableAfter", true);
        var targets = ResourcePackSupport.TargetInstances(context);

        return ResourcePackSupport.AcrossInstances(targets, instanceId =>
            ImportOne(context, instanceId, path, isDirectory, onConflict, verify, enableAfter));
    }

    private static CapabilityResult ImportOne(
        CapabilityContext context,
        string instanceId,
        string sourcePath,
        bool isDirectory,
        string onConflict,
        bool verify,
        bool enableAfter)
    {
        var dir = ResourcePackSupport.DirOf(Domain, instanceId);
        var baseName = isDirectory
            ? new DirectoryInfo(sourcePath).Name
            : Path.GetFileName(sourcePath);

        var targetName = TargetNameFor(baseName, isDirectory);
        var targetPath = Path.Combine(dir, targetName);
        var exists = File.Exists(targetPath) || Directory.Exists(targetPath);

        if (context.DryRun)
        {
            var action = exists ? "按 " + onConflict + " 策略写入" : "新建";
            return CapabilityResult.Planned("（演练）将把「" + baseName + "」" + action
                + "到实例 " + instanceId + " 的 " + ResourcePackSupport.DirName(Domain)
                + "，" + (enableAfter ? "导入后启用" : "导入后保持停用")
                + (verify ? "，并计算 SHA-1" : ""));
        }

        if (exists)
        {
            switch (onConflict)
            {
                case "skip":
                    return CapabilityResult.Success("实例 " + instanceId + " 已有同名资源包，按 skip 未导入：" + targetName);
                case "replace":
                    try
                    {
                        if (Directory.Exists(targetPath))
                            Directory.Delete(targetPath, recursive: true);
                        else
                            File.Delete(targetPath);
                    }
                    catch (Exception ex)
                    {
                        return CapabilityResult.Fail("RESPACK_IMPORT_FAILED", "覆盖同名资源包失败：" + ex.Message);
                    }

                    break;
                default:
                    targetPath = ResourcePackSupport.UniqueTarget(dir, targetName);
                    targetName = Path.GetFileName(targetPath);
                    break;
            }
        }

        try
        {
            Directory.CreateDirectory(dir);
            ResourcePackSupport.CopyEntry(sourcePath, targetPath, isDirectory);
        }
        catch (Exception ex)
        {
            return CapabilityResult.Fail("RESPACK_IMPORT_FAILED", "导入资源包失败：" + ex.Message);
        }

        var changed = new List<string> { targetPath };
        var message = "已把「" + sourcePath + "」导入实例 " + instanceId + "：" + targetName;

        if (!enableAfter && ResourcePackSupport.IsEnabledName(targetName))
        {
            var disabledName = targetName + ResourcePackSupport.DisabledSuffix;
            try
            {
                if (Directory.Exists(targetPath))
                    Directory.Move(targetPath, Path.Combine(dir, disabledName));
                else
                    File.Move(targetPath, Path.Combine(dir, disabledName));

                changed.Add(Path.Combine(dir, disabledName));
                message += "（按要求保持停用）";
            }
            catch (Exception ex)
            {
                AppLog.Warn("PackCaps", "导入后停用失败：" + ex.Message);
                message += "（停用失败：" + ex.Message + "）";
            }
        }

        if (verify && !isDirectory)
            message += "；SHA-1 " + ResourcePackSupport.Sha1Of(targetPath);

        return CapabilityResult.Success(message, changed);
    }

    /// <summary>导入后的目标文件名：目录沿用目录名，文件缺扩展名时补 .zip。</summary>
    private static string TargetNameFor(string baseName, bool isDirectory)
    {
        if (isDirectory)
            return baseName;

        var ext = Path.GetExtension(baseName);
        return ext.Length > 0 ? baseName : baseName + ".zip";
    }

    // ------------------------------------------------------------ 导出

    private static CapabilityResult ExportPack(CapabilityContext context)
    {
        var requested = context.Get("name").Trim().Trim('"');
        if (requested.Length == 0)
            return CapabilityResult.Fail("RESPACK_NO_NAME", "缺少资源包名（name）");

        var format = context.Get("format", "zip").Trim().ToLowerInvariant();
        if (format is not ("zip" or "folder" or "copy" or "report"))
            return CapabilityResult.Fail("RESPACK_BAD_FORMAT", "format 只能是 zip / folder / copy / report");

        var instanceId = ResourcePackSupport.ResolveInstanceId(context);
        if (instanceId.Length == 0)
            return ResourcePackSupport.NoInstance(Domain);

        var fileName = ResourcePackSupport.Resolve(Domain, instanceId, requested);
        if (fileName is null)
            return ResourcePackSupport.NoPack(Domain, requested);

        var sourcePath = Path.Combine(ResourcePackSupport.DirOf(Domain, instanceId), fileName);
        var isDirectory = Directory.Exists(sourcePath);
        if (!isDirectory && !File.Exists(sourcePath))
            return ResourcePackSupport.NoPack(Domain, requested);

        var includeIcon = context.GetBool("includeIcon", true);
        var includeConfig = context.GetBool("includeConfig", true);
        var includeScreenshots = context.GetBool("includeScreenshots", false);
        var verify = !context.Get("verify", "sha").Equals("none", StringComparison.OrdinalIgnoreCase);

        var outDir = ResourcePackSupport.ExportDirOf(instanceId);
        var baseName = ResourcePackSupport.DisplayName(fileName);

        var targetName = format switch
        {
            "folder" => baseName,
            "copy" => isDirectory ? baseName : Path.GetFileName(fileName),
            "report" => baseName + "-export.json",
            _ => baseName + ".zip",
        };

        var targetPath = Path.Combine(outDir, targetName);

        if (context.DryRun)
        {
            return CapabilityResult.Planned("（演练）将把实例 " + instanceId + " 的资源包「" + fileName + "」以 "
                + format + " 形式导出到 " + targetPath
                + "；图标 " + (includeIcon ? "带" : "不带")
                + "、加载顺序 " + (includeConfig ? "带" : "不带")
                + "、截图 " + (includeScreenshots ? "带" : "不带")
                + (verify ? "，导出后计算 SHA-1" : ""));
        }

        try
        {
            Directory.CreateDirectory(outDir);
            if (File.Exists(targetPath))
                File.Delete(targetPath);
            else if (Directory.Exists(targetPath))
                Directory.Delete(targetPath, recursive: true);
        }
        catch (Exception ex)
        {
            return CapabilityResult.Fail("RESPACK_EXPORT_FAILED", "清理同名导出失败：" + ex.Message);
        }

        try
        {
            switch (format)
            {
                case "report":
                    WriteReport(targetPath, instanceId, fileName, sourcePath, isDirectory, includeIcon,
                        includeConfig, includeScreenshots);
                    break;

                case "copy":
                    ResourcePackSupport.CopyEntry(sourcePath, targetPath, isDirectory);
                    break;

                case "folder":
                    ExportFolder(targetPath, sourcePath, isDirectory, includeScreenshots);
                    break;

                default:
                    ExportZip(targetPath, sourcePath, isDirectory, includeIcon, includeConfig,
                        includeScreenshots, instanceId, fileName, baseName);
                    break;
            }
        }
        catch (Exception ex)
        {
            return CapabilityResult.Fail("RESPACK_EXPORT_FAILED", "导出资源包失败：" + ex.Message);
        }

        var message = "已把「" + fileName + "」以 " + format + " 形式导出到 " + targetPath;
        if (verify && File.Exists(targetPath))
            message += "；SHA-1 " + ResourcePackSupport.Sha1Of(targetPath);

        return CapabilityResult.Success(message, new[] { targetPath });
    }

    private static void ExportZip(
        string targetPath,
        string sourcePath,
        bool isDirectory,
        bool includeIcon,
        bool includeConfig,
        bool includeScreenshots,
        string instanceId,
        string fileName,
        string baseName)
    {
        using var zip = ZipFile.Open(targetPath, ZipArchiveMode.Create);

        if (isDirectory)
        {
            foreach (var file in Directory.EnumerateFiles(sourcePath, "*", SearchOption.AllDirectories))
            {
                var relative = Path.GetRelativePath(sourcePath, file).Replace('\\', '/');
                if (!includeScreenshots && relative.StartsWith("screenshots/", StringComparison.OrdinalIgnoreCase))
                    continue;

                zip.CreateEntryFromFile(file, relative);
            }
        }
        else
        {
            using var source = ZipFile.OpenRead(sourcePath);
            foreach (var entry in source.Entries)
            {
                if (!includeScreenshots
                    && entry.FullName.StartsWith("screenshots/", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (entry.FullName.EndsWith("/", StringComparison.Ordinal))
                {
                    zip.CreateEntry(entry.FullName);
                    continue;
                }

                var created = zip.CreateEntry(entry.FullName);
                using var input = entry.Open();
                using var output = created.Open();
                input.CopyTo(output);
            }
        }

        if (includeIcon)
        {
            var icon = ResourcePackSupport.ReadIconBytes(sourcePath, isDirectory);
            if (icon is { Length: > 0 })
            {
                var entry = zip.CreateEntry("pack.png");
                using var stream = entry.Open();
                stream.Write(icon, 0, icon.Length);
            }
        }

        if (!includeConfig)
            return;

        var order = ResourcePackSupport.ReadOrder(Domain, instanceId);
        var position = order.ToList().FindIndex(item => item.Equals(fileName, StringComparison.OrdinalIgnoreCase));

        var note = zip.CreateEntry("sl-export.txt");
        using var writer = new StreamWriter(note.Open(), new UTF8Encoding(false));
        writer.WriteLine("package=" + baseName);
        writer.WriteLine("exportedAt=" + DateTimeOffset.Now.ToString("O", CultureInfo.InvariantCulture));
        writer.WriteLine("loadOrderPosition=" + (position >= 0
            ? (position + 1).ToString(CultureInfo.InvariantCulture)
            : "未登记"));
    }

    private static void ExportFolder(
        string targetPath,
        string sourcePath,
        bool isDirectory,
        bool includeScreenshots)
    {
        if (!isDirectory)
        {
            using var archive = ZipFile.OpenRead(sourcePath);
            Directory.CreateDirectory(targetPath);

            foreach (var entry in archive.Entries)
            {
                if (!includeScreenshots
                    && entry.FullName.StartsWith("screenshots/", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var destination = Path.Combine(targetPath, entry.FullName.Replace('/', Path.DirectorySeparatorChar));
                if (entry.FullName.EndsWith("/", StringComparison.Ordinal))
                {
                    Directory.CreateDirectory(destination);
                    continue;
                }

                var folder = Path.GetDirectoryName(destination);
                if (!string.IsNullOrEmpty(folder))
                    Directory.CreateDirectory(folder);

                entry.ExtractToFile(destination, overwrite: true);
            }

            return;
        }

        ResourcePackSupport.CopyEntry(sourcePath, targetPath, true);

        if (includeScreenshots)
            return;

        var screenshots = Path.Combine(targetPath, "screenshots");
        if (Directory.Exists(screenshots))
            Directory.Delete(screenshots, recursive: true);
    }

    private static void WriteReport(
        string targetPath,
        string instanceId,
        string fileName,
        string sourcePath,
        bool isDirectory,
        bool includeIcon,
        bool includeConfig,
        bool includeScreenshots)
    {
        var meta = ResourcePackSupport.ReadMeta(Domain, sourcePath, isDirectory);
        var payload = new Dictionary<string, object>
        {
            ["instanceId"] = instanceId,
            ["fileName"] = fileName,
            ["displayName"] = ResourcePackSupport.DisplayName(fileName),
            ["enabled"] = ResourcePackSupport.IsEnabledName(fileName),
            ["isDirectory"] = isDirectory,
            ["sizeBytes"] = isDirectory ? ResourcePackSupport.FolderSize(sourcePath) : new FileInfo(sourcePath).Length,
            ["packFormat"] = meta.PackFormat,
            ["description"] = meta.Description,
            ["hasManifest"] = meta.HasManifest,
            ["sha1"] = isDirectory ? "" : ResourcePackSupport.Sha1Of(sourcePath),
            ["includeIcon"] = includeIcon,
            ["includeConfig"] = includeConfig,
            ["includeScreenshots"] = includeScreenshots,
            ["exportedAt"] = DateTimeOffset.Now.ToString("O", CultureInfo.InvariantCulture),
        };

        File.WriteAllText(targetPath,
            JsonSerializer.Serialize(payload, new JsonSerializerOptions { WriteIndented = true }),
            new UTF8Encoding(false));
    }

    // ------------------------------------------------------------ 复制

    private static CapabilityResult DuplicatePack(CapabilityContext context)
    {
        var requested = context.Get("name").Trim().Trim('"');
        if (requested.Length == 0)
            return CapabilityResult.Fail("RESPACK_NO_NAME", "缺少资源包名（name）");

        var onConflict = context.Get("onConflict", "rename").Trim().ToLowerInvariant();
        if (onConflict is not ("rename" or "skip" or "replace" or "ask"))
            return CapabilityResult.Fail("RESPACK_BAD_OPTION", "onConflict 只能是 rename / skip / replace / ask");

        var targets = ResourcePackSupport.TargetInstances(context);
        return ResourcePackSupport.AcrossInstances(targets, instanceId =>
            DuplicateOne(context, instanceId, requested, onConflict));
    }

    private static CapabilityResult DuplicateOne(
        CapabilityContext context,
        string instanceId,
        string requested,
        string onConflict)
    {
        var fileName = ResourcePackSupport.Resolve(Domain, instanceId, requested);
        if (fileName is null)
            return ResourcePackSupport.NoPack(Domain, requested);

        var dir = ResourcePackSupport.DirOf(Domain, instanceId);
        var sourcePath = Path.Combine(dir, fileName);
        var isDirectory = Directory.Exists(sourcePath);
        if (!isDirectory && !File.Exists(sourcePath))
            return ResourcePackSupport.NoPack(Domain, requested);

        var copyIcon = context.GetBool("copyIcon", true);
        var copyConfig = context.GetBool("copyConfig", true);
        var enableCopy = context.GetBool("enableCopy", false);

        var baseName = ResourcePackSupport.DisplayName(fileName);
        var extension = isDirectory ? "" : Path.GetExtension(ResourcePackSupport.IsEnabledName(fileName)
            ? fileName
            : fileName[..^ResourcePackSupport.DisabledSuffix.Length]);

        var copyName = baseName + "-copy" + extension;
        if (!enableCopy)
            copyName += ResourcePackSupport.DisabledSuffix;

        if (context.DryRun)
        {
            return CapabilityResult.Planned("（演练）将把「" + fileName + "」复制为「" + copyName
                + "」，onConflict=" + onConflict
                + (copyIcon ? "，含图标缓存" : "")
                + (copyConfig ? "，登记加载顺序" : ""));
        }

        var targetPath = Path.Combine(dir, copyName);
        if (File.Exists(targetPath) || Directory.Exists(targetPath))
        {
            switch (onConflict)
            {
                case "skip":
                    return CapabilityResult.Success("副本已存在，按 skip 未复制：" + copyName);
                case "replace":
                    try
                    {
                        if (Directory.Exists(targetPath))
                            Directory.Delete(targetPath, recursive: true);
                        else
                            File.Delete(targetPath);
                    }
                    catch (Exception ex)
                    {
                        return CapabilityResult.Fail("RESPACK_COPY_FAILED", "覆盖旧副本失败：" + ex.Message);
                    }

                    break;
                default:
                    targetPath = ResourcePackSupport.UniqueTarget(dir, copyName);
                    copyName = Path.GetFileName(targetPath);
                    break;
            }
        }

        try
        {
            ResourcePackSupport.CopyEntry(sourcePath, targetPath, isDirectory);
        }
        catch (Exception ex)
        {
            return CapabilityResult.Fail("RESPACK_COPY_FAILED", "复制资源包失败：" + ex.Message);
        }

        var changed = new List<string> { targetPath };
        var message = "已在实例 " + instanceId + " 复制出「" + copyName + "」";

        if (copyIcon)
        {
            var iconDir = ResourcePackSupport.IconDirOf(Domain, instanceId);
            var sourceIcon = Path.Combine(iconDir, baseName + ".png");
            if (File.Exists(sourceIcon))
            {
                try
                {
                    var targetIcon = Path.Combine(iconDir, ResourcePackSupport.DisplayName(copyName) + ".png");
                    File.Copy(sourceIcon, targetIcon, overwrite: true);
                    changed.Add(targetIcon);
                    message += "，已复制图标缓存";
                }
                catch (Exception ex)
                {
                    AppLog.Warn("PackCaps", "复制图标缓存失败：" + ex.Message);
                }
            }
        }

        if (copyConfig)
        {
            var order = ResourcePackSupport.ReadOrder(Domain, instanceId).ToList();
            order.RemoveAll(item => item.Equals(copyName, StringComparison.OrdinalIgnoreCase));

            var position = order.FindIndex(item => item.Equals(fileName, StringComparison.OrdinalIgnoreCase));
            if (position >= 0)
                order.Insert(position + 1, copyName);
            else
                order.Add(copyName);

            ResourcePackSupport.WriteOrder(Domain, instanceId, order);
            changed.Add(ResourcePackSupport.OrderFileOf(Domain, instanceId));
            message += "，已登记进加载顺序";
        }

        return CapabilityResult.Success(message, changed);
    }
}
