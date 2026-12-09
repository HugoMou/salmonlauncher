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
using SL.Core.Instances;
using SL.Core.Logging;

namespace SL.Core.Capabilities.Executors;

/// <summary>
/// 资源包维护执行器：删除（回收站或永久）、重命名、完整性校验、容量统计。
/// 删除是不可逆动作，因此声明为 Destructive；其余写盘能力为 Confirm。
/// </summary>
public sealed class ResourcePackMaintenanceCapabilities : IExecutor
{
    private const PackDomain Domain = PackDomain.ResourcePack;

    /// <inheritdoc />
    public string Group => "resourcepacks";

    /// <inheritdoc />
    public IEnumerable<CapabilityDescriptor> Describe()
    {
        yield return new CapabilityDescriptor(
            "respack.delete",
            Group,
            "删除资源包",
            "把资源包移进回收站或永久删除；cascade=with-cache 时连同图标缓存与加载顺序一起清理。",
            CapabilityRisk.Destructive,
            new[]
            {
                CapabilityParam.Text("name", true, "资源包文件名或显示名"),
                CapabilityParam.Text("instanceId", false, "实例 id，留空使用最近使用的实例"),
                CapabilityParam.Choice("mode", new[] { "safe", "force" }, "safe", "safe 移进回收站，force 永久删除"),
                CapabilityParam.Choice("cascade", new[] { "pack", "with-cache" }, "with-cache", "只删包，或连缓存与顺序记录一起删"),
                CapabilityParam.Choice("report", new[] { "txt", "json", "csv", "md" }, "txt", "结果输出格式"),
                CapabilityParam.Bool("includeIcon", true, "同时删除图标缓存"),
                CapabilityParam.Choice("purge", new[] { "keep", "empty" }, "keep", "keep 保留回收站内容，empty 连回收站一起清空"),
                CapabilityParam.Choice("scope", new[] { "instance", "global" }, "instance", "只处理一个实例或全部实例"),
            });

        yield return new CapabilityDescriptor(
            "respack.rename",
            Group,
            "重命名资源包",
            "按后缀、前缀、时间戳或手动名字重命名资源包，可保留备份并同步加载顺序与 options.txt。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("name", true, "资源包文件名或显示名"),
                CapabilityParam.Text("newName", false, "scheme=manual 时的目标名字"),
                CapabilityParam.Text("instanceId", false, "实例 id，留空使用最近使用的实例"),
                CapabilityParam.Choice("scheme", new[] { "suffix", "prefix", "timestamp", "manual" }, "suffix", "命名方案"),
                CapabilityParam.Choice("mode", new[] { "safe", "force" }, "safe", "safe 遇到同名停下，force 覆盖同名"),
                CapabilityParam.Bool("updateOptions", true, "同步加载顺序与 options.txt 里的旧名字"),
                CapabilityParam.Bool("keepBackup", true, "重命名前把原文件复制进回收站"),
                CapabilityParam.Choice("report", new[] { "quiet", "verbose" }, "quiet", "结果详细程度"),
            });

        yield return new CapabilityDescriptor(
            "respack.validate",
            Group,
            "校验资源包",
            "逐个检查压缩包可读性、pack.mcmeta、pack_format 与空文件，可选计算 SHA-1。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("name", false, "资源包名，留空校验目录下全部包"),
                CapabilityParam.Text("instanceId", false, "实例 id，留空使用最近使用的实例"),
                CapabilityParam.Choice("depth", new[] { "1", "3", "all" }, "1", "扫描深度"),
                CapabilityParam.Choice("verify", new[] { "sha", "none" }, "none", "是否计算 SHA-1"),
                CapabilityParam.Choice("format", new[] { "txt", "json", "csv", "md" }, "txt", "输出格式"),
                CapabilityParam.Bool("includeIcon", true, "检查包图标"),
                CapabilityParam.Bool("strict", false, "严格模式：缺清单或图标也算问题"),
            });

        yield return new CapabilityDescriptor(
            "respack.sizeReport",
            Group,
            "资源包容量统计",
            "统计资源包占用空间，可把图标缓存与回收站一起算进来，支持按目录分组。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id，留空使用最近使用的实例"),
                CapabilityParam.Choice("format", new[] { "txt", "json", "csv", "md" }, "txt", "输出格式"),
                CapabilityParam.Choice("depth", new[] { "1", "3", "all" }, "1", "统计深度"),
                CapabilityParam.Choice("group", new[] { "flat", "folder" }, "flat", "逐个列出或按子目录分组"),
                CapabilityParam.Bool("includeIcon", false, "把图标缓存算进来"),
                CapabilityParam.Bool("includeCache", false, "把回收站算进来"),
            });
    }

    /// <inheritdoc />
    public Task<CapabilityResult> ExecuteAsync(CapabilityContext context)
    {
        return context.CapabilityId.ToLowerInvariant() switch
        {
            "respack.delete" => Task.FromResult(DeletePack(context)),
            "respack.rename" => Task.FromResult(RenamePack(context)),
            "respack.validate" => Task.FromResult(ValidatePacks(context)),
            "respack.sizereport" => Task.FromResult(SizeReport(context)),
            _ => Task.FromResult(CapabilityResult.Fail("CAP_UNSUPPORTED", "未实现：" + context.CapabilityId)),
        };
    }

    // ------------------------------------------------------------ 删除

    private static CapabilityResult DeletePack(CapabilityContext context)
    {
        var requested = context.Get("name").Trim().Trim('"');
        if (requested.Length == 0)
            return CapabilityResult.Fail("RESPACK_NO_NAME", "缺少资源包名（name）");

        if (!ResourcePackSupport.TryFormat(context.Get("report", "txt"), out var report))
            return ResourcePackSupport.BadFormat(Domain);

        var mode = context.Get("mode", "safe").Trim().ToLowerInvariant();
        if (mode is not ("safe" or "force"))
            return CapabilityResult.Fail("RESPACK_BAD_OPTION", "mode 只能是 safe / force");

        var cascade = context.Get("cascade", "with-cache").Trim().ToLowerInvariant();
        if (cascade is not ("pack" or "with-cache"))
            return CapabilityResult.Fail("RESPACK_BAD_OPTION", "cascade 只能是 pack / with-cache");

        var purge = context.Get("purge", "keep").Trim().ToLowerInvariant();
        if (purge is not ("keep" or "empty"))
            return CapabilityResult.Fail("RESPACK_BAD_OPTION", "purge 只能是 keep / empty");

        var includeIcon = context.GetBool("includeIcon", true);
        var targets = ResourcePackSupport.TargetInstances(context);

        return ResourcePackSupport.AcrossInstances(targets, instanceId =>
            DeleteOne(context, instanceId, requested, mode, cascade, purge, includeIcon, report));
    }

    private static CapabilityResult DeleteOne(
        CapabilityContext context,
        string instanceId,
        string requested,
        string mode,
        string cascade,
        string purge,
        bool includeIcon,
        string report)
    {
        var fileName = ResourcePackSupport.Resolve(Domain, instanceId, requested);
        if (fileName is null)
            return ResourcePackSupport.NoPack(Domain, requested);

        var dir = ResourcePackSupport.DirOf(Domain, instanceId);
        var sourcePath = Path.Combine(dir, fileName);
        var isDirectory = Directory.Exists(sourcePath);
        var size = isDirectory ? ResourcePackSupport.FolderSize(sourcePath) : new FileInfo(sourcePath).Length;
        var baseName = ResourcePackSupport.DisplayName(fileName);

        if (context.DryRun)
        {
            return CapabilityResult.Planned("（演练）将" + (mode == "force" ? "永久删除" : "移进回收站")
                + "资源包「" + fileName + "」（" + ResourcePackSupport.SizeText(size) + "）"
                + (cascade == "with-cache" ? "，并清理缓存与加载顺序" : "")
                + (includeIcon ? "，含图标缓存" : "")
                + (purge == "empty" ? "，最后清空回收站" : ""));
        }

        var changed = new List<string>();
        var trashPath = "";

        try
        {
            if (mode == "force")
            {
                if (isDirectory)
                    Directory.Delete(sourcePath, recursive: true);
                else
                    File.Delete(sourcePath);
                changed.Add(sourcePath);
            }
            else
            {
                trashPath = ResourcePackSupport.MoveToTrash(Domain, instanceId, fileName) ?? "";
                if (trashPath.Length == 0)
                    return ResourcePackSupport.NoPack(Domain, requested);
                changed.Add(trashPath);
            }
        }
        catch (Exception ex)
        {
            return CapabilityResult.Fail("RESPACK_DELETE_FAILED", "删除资源包失败：" + ex.Message);
        }

        if (cascade == "with-cache")
        {
            if (includeIcon)
            {
                var icon = Path.Combine(ResourcePackSupport.IconDirOf(Domain, instanceId), baseName + ".png");
                if (File.Exists(icon))
                {
                    try
                    {
                        File.Delete(icon);
                        changed.Add(icon);
                    }
                    catch (Exception ex)
                    {
                        AppLog.Warn("PackCaps", "删除图标缓存失败：" + ex.Message);
                    }
                }
            }

            var order = ResourcePackSupport.ReadOrder(Domain, instanceId).ToList();
            if (order.RemoveAll(item => item.Equals(fileName, StringComparison.OrdinalIgnoreCase)) > 0)
            {
                ResourcePackSupport.WriteOrder(Domain, instanceId, order);
                changed.Add(ResourcePackSupport.OrderFileOf(Domain, instanceId));
            }

            if (ResourcePackSupport.TouchOptionsTxt(instanceId, fileName, false))
                changed.Add(Path.Combine(InstanceRegistry.InstanceDirOf(instanceId), "options.txt"));
        }

        var purgedCount = 0;
        if (purge == "empty")
        {
            var trash = ResourcePackSupport.TrashDirOf(Domain, instanceId);
            if (Directory.Exists(trash))
            {
                try
                {
                    purgedCount = Directory.EnumerateFileSystemEntries(trash).Count();
                    Directory.Delete(trash, recursive: true);
                    changed.Add(trash);
                }
                catch (Exception ex)
                {
                    AppLog.Warn("PackCaps", "清空回收站失败：" + ex.Message);
                }
            }
        }

        var rows = new List<string[]>
        {
            new[] { "实例", instanceId },
            new[] { "删除", fileName },
            new[] { "方式", mode == "force" ? "永久删除" : "移进回收站" },
            new[] { "大小", ResourcePackSupport.SizeText(size) },
            new[] { "回收站", trashPath.Length > 0 ? trashPath : "（未使用）" },
            new[] { "清空回收站", purgedCount > 0 ? purgedCount.ToString(CultureInfo.InvariantCulture) + " 项" : "未执行" },
        };

        var text = ResourcePackSupport.Structure(report, "删除资源包", new[] { "项", "值" }, rows);
        var message = "已" + (mode == "force" ? "永久删除" : "移进回收站") + "资源包「" + fileName
                      + "」（" + ResourcePackSupport.SizeText(size) + "）";

        return CapabilityResult.Success(report == "txt" ? message + "\n" + text : text, changed);
    }

    // ------------------------------------------------------------ 重命名

    private static CapabilityResult RenamePack(CapabilityContext context)
    {
        var requested = context.Get("name").Trim().Trim('"');
        if (requested.Length == 0)
            return CapabilityResult.Fail("RESPACK_NO_NAME", "缺少资源包名（name）");

        var scheme = context.Get("scheme", "suffix").Trim().ToLowerInvariant();
        if (scheme is not ("suffix" or "prefix" or "timestamp" or "manual"))
            return CapabilityResult.Fail("RESPACK_BAD_OPTION", "scheme 只能是 suffix / prefix / timestamp / manual");

        var mode = context.Get("mode", "safe").Trim().ToLowerInvariant();
        if (mode is not ("safe" or "force"))
            return CapabilityResult.Fail("RESPACK_BAD_OPTION", "mode 只能是 safe / force");

        var report = context.Get("report", "quiet").Trim().ToLowerInvariant();
        if (report is not ("quiet" or "verbose"))
            return CapabilityResult.Fail("RESPACK_BAD_OPTION", "report 只能是 quiet / verbose");

        var instanceId = ResourcePackSupport.ResolveInstanceId(context);
        if (instanceId.Length == 0)
            return ResourcePackSupport.NoInstance(Domain);

        var fileName = ResourcePackSupport.Resolve(Domain, instanceId, requested);
        if (fileName is null)
            return ResourcePackSupport.NoPack(Domain, requested);

        var dir = ResourcePackSupport.DirOf(Domain, instanceId);
        var sourcePath = Path.Combine(dir, fileName);
        var isDirectory = Directory.Exists(sourcePath);
        if (!isDirectory && !File.Exists(sourcePath))
            return ResourcePackSupport.NoPack(Domain, requested);

        var newName = BuildNewName(fileName, isDirectory, scheme, context.Get("newName"));
        if (newName is null)
        {
            return CapabilityResult.Fail("RESPACK_BAD_NAME",
                scheme == "manual"
                    ? "scheme=manual 时必须给出不含路径分隔符的 newName"
                    : "无法生成新的资源包名");
        }

        if (newName.Equals(fileName, StringComparison.OrdinalIgnoreCase))
            return CapabilityResult.Success("新名字与原名相同，未做改动：" + fileName);

        var force = mode == "force";
        var targetPath = Path.Combine(dir, newName);
        var exists = File.Exists(targetPath) || Directory.Exists(targetPath);

        if (exists && !force)
            return CapabilityResult.Fail("RESPACK_TARGET_EXISTS", "目标名字已存在：" + newName + "；mode=force 可覆盖");

        var updateOptions = context.GetBool("updateOptions", true);
        var keepBackup = context.GetBool("keepBackup", true);

        if (context.DryRun)
        {
            return CapabilityResult.Planned("（演练）将把「" + fileName + "」重命名为「" + newName + "」"
                + (keepBackup ? "，原文件先进回收站" : "")
                + (updateOptions ? "，并同步加载顺序与 options.txt" : "")
                + (exists ? "（目标已存在，" + (force ? "将被覆盖" : "已拒绝") + "）" : ""));
        }

        var changed = new List<string>();

        if (keepBackup)
        {
            try
            {
                var backup = ResourcePackSupport.MoveToTrash(Domain, instanceId, fileName);
                if (backup is not null)
                {
                    changed.Add(backup);
                    // 回收站里已经有一份副本，把原文件还原后继续重命名
                    ResourcePackSupport.CopyEntry(backup, sourcePath, isDirectory);
                }
            }
            catch (Exception ex)
            {
                AppLog.Warn("PackCaps", "备份原名失败：" + ex.Message);
            }
        }

        try
        {
            if (exists)
            {
                if (isDirectory)
                    Directory.Delete(targetPath, recursive: true);
                else
                    File.Delete(targetPath);
            }

            if (isDirectory)
                Directory.Move(sourcePath, targetPath);
            else
                File.Move(sourcePath, targetPath);

            changed.Add(targetPath);
        }
        catch (Exception ex)
        {
            return CapabilityResult.Fail("RESPACK_RENAME_FAILED", "重命名失败：" + ex.Message);
        }

        if (updateOptions)
        {
            var order = ResourcePackSupport.ReadOrder(Domain, instanceId).ToList();
            for (var i = 0; i < order.Count; i++)
            {
                if (order[i].Equals(fileName, StringComparison.OrdinalIgnoreCase))
                    order[i] = newName;
            }

            ResourcePackSupport.WriteOrder(Domain, instanceId, order);
            changed.Add(ResourcePackSupport.OrderFileOf(Domain, instanceId));

            ResourcePackSupport.TouchOptionsTxt(instanceId, fileName, false);
            if (ResourcePackSupport.IsEnabledName(newName) && ResourcePackSupport.TouchOptionsTxt(instanceId, newName, true))
                changed.Add(Path.Combine(InstanceRegistry.InstanceDirOf(instanceId), "options.txt"));
        }

        var message = "已在实例 " + instanceId + " 把「" + fileName + "」重命名为「" + newName + "」";
        if (report == "quiet")
            return CapabilityResult.Success(message, changed);

        var rows = new List<string[]>
        {
            new[] { "实例", instanceId },
            new[] { "原名", fileName },
            new[] { "新名", newName },
            new[] { "方案", scheme },
            new[] { "覆盖同名", force ? "是" : "否" },
            new[] { "备份", keepBackup ? "回收站已留副本" : "未备份" },
            new[] { "同步配置", updateOptions ? "已同步" : "未同步" },
        };

        return CapabilityResult.Success(message + "\n"
            + ResourcePackSupport.Structure("txt", "重命名结果", new[] { "项", "值" }, rows), changed);
    }

    /// <summary>按命名方案算出目标文件名；manual 缺名字时返回 null。</summary>
    private static string? BuildNewName(string fileName, bool isDirectory, string scheme, string manual)
    {
        var enabled = ResourcePackSupport.IsEnabledName(fileName);
        var plain = enabled ? fileName : fileName[..^ResourcePackSupport.DisabledSuffix.Length];

        var extension = isDirectory ? "" : Path.GetExtension(plain);
        var stem = isDirectory ? plain : Path.GetFileNameWithoutExtension(plain);

        var newStem = scheme switch
        {
            "manual" => manual.Trim(),
            "prefix" => "renamed-" + stem,
            "timestamp" => stem + "-" + DateTime.Now.ToString("yyyyMMdd-HHmm", CultureInfo.InvariantCulture),
            _ => stem + "-renamed",
        };

        if (newStem.Length == 0)
            return null;
        if (newStem.IndexOfAny(new[] { '/', '\\' }) >= 0)
            return null;

        var result = newStem + extension;
        if (!enabled)
            result += ResourcePackSupport.DisabledSuffix;

        return result;
    }

    // ------------------------------------------------------------ 校验

    private static CapabilityResult ValidatePacks(CapabilityContext context)
    {
        if (!ResourcePackSupport.TryFormat(context.Get("format", "txt"), out var format))
            return ResourcePackSupport.BadFormat(Domain);

        var instanceId = ResourcePackSupport.ResolveInstanceId(context);
        if (instanceId.Length == 0)
            return ResourcePackSupport.NoInstance(Domain);

        var depth = ResourcePackSupport.DepthLimit(context.Get("depth", "1"));
        var verify = !context.Get("verify", "none").Equals("none", StringComparison.OrdinalIgnoreCase);
        var includeIcon = context.GetBool("includeIcon", true);
        var strict = context.GetBool("strict", false);

        var requested = context.Get("name").Trim().Trim('"');
        var all = ResourcePackSupport.Entries(Domain, instanceId, true, depth);

        var targets = new List<PackEntry>();
        if (requested.Length == 0)
        {
            targets.AddRange(all);
        }
        else
        {
            var fileName = ResourcePackSupport.Resolve(Domain, instanceId, requested);
            if (fileName is null)
                return ResourcePackSupport.NoPack(Domain, requested);

            var match = all.FirstOrDefault(entry =>
                entry.FileName.Equals(fileName, StringComparison.OrdinalIgnoreCase));
            if (match is not null)
            {
                targets.Add(match);
            }
            else
            {
                var path = Path.Combine(ResourcePackSupport.DirOf(Domain, instanceId), fileName);
                targets.Add(new PackEntry(fileName, ResourcePackSupport.DisplayName(fileName),
                    Directory.Exists(path), 0, ResourcePackSupport.IsEnabledName(fileName),
                    new DateTimeOffset(Directory.GetLastWriteTime(path))));
            }
        }

        if (targets.Count == 0)
            return ResourcePackSupport.Text(context, "资源包目录是空的，没有可校验的对象");

        var dir = ResourcePackSupport.DirOf(Domain, instanceId);
        var rows = new List<string[]>();
        var problemCount = 0;

        foreach (var entry in targets)
        {
            context.Cancellation.ThrowIfCancellationRequested();

            var path = Path.Combine(dir, entry.FileName.Replace('/', Path.DirectorySeparatorChar));
            var problems = new List<string>();
            var meta = ResourcePackSupport.ReadMeta(Domain, path, entry.IsDirectory);

            if (!entry.IsDirectory)
            {
                try
                {
                    using var archive = ZipFile.OpenRead(path);
                    var empty = 0;
                    foreach (var item in archive.Entries)
                    {
                        if (!item.FullName.EndsWith("/", StringComparison.Ordinal) && item.Length == 0)
                            empty++;
                    }

                    if (empty > 0)
                        problems.Add(empty.ToString(CultureInfo.InvariantCulture) + " 个空文件");
                }
                catch (Exception ex)
                {
                    problems.Add("压缩包打不开（" + ex.Message + "）");
                }
            }

            if (!meta.HasManifest && strict)
                problems.Add("缺少 pack.mcmeta");

            if (meta.HasManifest && meta.PackFormat <= 0)
                problems.Add("pack_format 读不到");

            if (meta.PackFormat > 99)
                problems.Add("pack_format 超出常见范围（" + meta.PackFormat.ToString(CultureInfo.InvariantCulture) + "）");

            var iconText = "未检查";
            if (includeIcon)
            {
                var icon = ResourcePackSupport.ReadIconBytes(path, entry.IsDirectory);
                if (icon is null)
                {
                    iconText = "无 pack.png";
                    if (strict)
                        problems.Add("缺少 pack.png");
                }
                else if (ResourcePackSupport.TryPngSize(icon, out var width, out var height))
                {
                    iconText = width.ToString(CultureInfo.InvariantCulture) + "×"
                               + height.ToString(CultureInfo.InvariantCulture);
                }
                else
                {
                    iconText = "非 PNG";
                    if (strict)
                        problems.Add("pack.png 不是有效 PNG");
                }
            }

            problemCount += problems.Count;

            rows.Add(new[]
            {
                entry.FileName,
                problems.Count == 0 ? "通过" : "有问题",
                meta.HasManifest ? "有清单" : "无清单",
                meta.PackFormat > 0 ? meta.PackFormat.ToString(CultureInfo.InvariantCulture) : "-",
                iconText,
                verify && !entry.IsDirectory ? ResourcePackSupport.Sha1Of(path) : "-",
                problems.Count == 0 ? "-" : string.Join("；", problems),
            });
        }

        var text = ResourcePackSupport.Structure(format,
            "资源包校验（" + (problemCount == 0 ? "全部通过" : "发现 "
            + problemCount.ToString(CultureInfo.InvariantCulture) + " 项问题") + "）",
            new[] { "文件", "结论", "清单", "pack_format", "图标", "SHA-1", "问题" },
            rows);

        if (problemCount > 0)
            return CapabilityResult.Fail("RESPACK_VALIDATE_FAILED", text);

        return ResourcePackSupport.Text(context, text);
    }

    // ------------------------------------------------------------ 容量统计

    private static CapabilityResult SizeReport(CapabilityContext context)
    {
        if (!ResourcePackSupport.TryFormat(context.Get("format", "txt"), out var format))
            return ResourcePackSupport.BadFormat(Domain);

        var instanceId = ResourcePackSupport.ResolveInstanceId(context);
        if (instanceId.Length == 0)
            return ResourcePackSupport.NoInstance(Domain);

        var depth = ResourcePackSupport.DepthLimit(context.Get("depth", "1"));
        var group = context.Get("group", "flat").Trim().ToLowerInvariant();
        if (group is not ("flat" or "folder"))
            return CapabilityResult.Fail("RESPACK_BAD_OPTION", "group 只能是 flat / folder");

        var includeIcon = context.GetBool("includeIcon", false);
        var includeCache = context.GetBool("includeCache", false);

        var entries = ResourcePackSupport.Entries(Domain, instanceId, true, depth);
        var rows = new List<string[]>();
        var total = 0L;

        if (group == "flat")
        {
            foreach (var entry in ResourcePackSupport.Sort(entries, "size", true))
            {
                rows.Add(new[]
                {
                    entry.FileName,
                    entry.IsDirectory ? "目录" : "压缩包",
                    ResourcePackSupport.SizeText(entry.SizeBytes),
                    entry.SizeBytes.ToString(CultureInfo.InvariantCulture),
                });

                total += entry.SizeBytes;
            }
        }
        else
        {
            foreach (var bucket in entries
                         .GroupBy(entry => entry.FileName.Contains('/')
                             ? entry.FileName[..entry.FileName.IndexOf('/')]
                             : "（顶层）")
                         .OrderByDescending(g => g.Sum(entry => entry.SizeBytes)))
            {
                var bytes = bucket.Sum(entry => entry.SizeBytes);
                rows.Add(new[]
                {
                    bucket.Key,
                    bucket.Count().ToString(CultureInfo.InvariantCulture) + " 个包",
                    ResourcePackSupport.SizeText(bytes),
                    bytes.ToString(CultureInfo.InvariantCulture),
                });

                total += bytes;
            }
        }

        if (includeIcon)
        {
            var iconDir = ResourcePackSupport.IconDirOf(Domain, instanceId);
            var bytes = Directory.Exists(iconDir) ? ResourcePackSupport.FolderSize(iconDir) : 0;
            rows.Add(new[] { "图标缓存", "icons/" + ResourcePackSupport.DirName(Domain), ResourcePackSupport.SizeText(bytes), bytes.ToString(CultureInfo.InvariantCulture) });
            total += bytes;
        }

        if (includeCache)
        {
            var trash = ResourcePackSupport.TrashDirOf(Domain, instanceId);
            var bytes = Directory.Exists(trash) ? ResourcePackSupport.FolderSize(trash) : 0;
            rows.Add(new[] { "回收站", ResourcePackSupport.TrashFolder, ResourcePackSupport.SizeText(bytes), bytes.ToString(CultureInfo.InvariantCulture) });
            total += bytes;
        }

        rows.Add(new[] { "合计", group == "flat" ? "逐个统计" : "按目录分组", ResourcePackSupport.SizeText(total), total.ToString(CultureInfo.InvariantCulture) });

        var text = ResourcePackSupport.Structure(format,
            "实例 " + instanceId + " 资源包占用",
            new[] { "对象", "说明", "大小", "字节" },
            rows);

        return ResourcePackSupport.Text(context, text);
    }
}
