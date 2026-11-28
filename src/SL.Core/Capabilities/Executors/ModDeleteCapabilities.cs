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

/// <summary>模组删除域执行器：单删、批量删（含重复版本清理）、清空回收站。</summary>
public sealed class ModDeleteCapabilities : IExecutor
{
    /// <inheritdoc />
    public string Group => "mods";

    /// <inheritdoc />
    public IEnumerable<CapabilityDescriptor> Describe()
    {
        yield return new CapabilityDescriptor(
            "mod.delete",
            Group,
            "删除模组",
            "删除单个模组文件，可先移入实例回收站以便还原。",
            CapabilityRisk.Destructive,
            new[]
            {
                CapabilityParam.Text("file", true, "模组文件名（可省略 .disabled 后缀）"),
                CapabilityParam.Text("instanceId", false, "实例 id，留空使用最近使用的实例"),
                CapabilityParam.Bool("moveToTrash", true, "移入回收站而不是彻底删除"),
                CapabilityParam.Bool("cascadeDependents", false, "一并删除依赖它的模组"),
                CapabilityParam.Bool("removeConfig", false, "同时删除 config 目录下该模组的配置文件"),
            });

        yield return new CapabilityDescriptor(
            "mod.bulkDelete",
            Group,
            "批量删除模组",
            "清理已停用的模组，或每个模组只保留一个版本。",
            CapabilityRisk.Destructive,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id，留空使用最近使用的实例"),
                CapabilityParam.Choice("scope", new[] { "disabled", "duplicates" }, "disabled", "清理范围"),
                CapabilityParam.Bool("moveToTrash", true, "移入回收站而不是彻底删除"),
                CapabilityParam.Choice("keepOnDuplicate", new[] { "newest", "oldest" }, "newest", "重复版本里保留哪一个"),
            });

        yield return new CapabilityDescriptor(
            "mod.clearTrash",
            Group,
            "清空模组回收站",
            "彻底删除回收站里的模组文件，可按时间保留最近一次删除。",
            CapabilityRisk.Destructive,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id，留空使用最近使用的实例"),
                CapabilityParam.Choice("olderThan", new[] { "all", "d1", "d7", "d30" }, "all", "只清理这个时间之前的条目"),
                CapabilityParam.Bool("keepLatest", false, "保留最近一次删除，方便后悔"),
            });
yield return new CapabilityDescriptor(
            "mod.moveToTrash",
            Group,
            "移入回收站",
            "把模组移入实例回收站而非永久删除。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Text("modFile", true, "模组文件名"),
                CapabilityParam.Bool("includeConfig", true, "是否同时移入关联配置"),
            });

        yield return new CapabilityDescriptor(
            "mod.restoreFromTrash",
            Group,
            "从回收站还原",
            "把回收站里的模组还原到 mods 目录。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Text("modFile", true, "回收站里的文件名"),
            });

        yield return new CapabilityDescriptor(
            "mod.emptyTrash",
            Group,
            "清空回收站",
            "永久删除回收站里的所有模组文件。",
            CapabilityRisk.Destructive,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Bool("force", false, "不再二次确认"),
            });

        yield return new CapabilityDescriptor(
            "mod.removeConfig",
            Group,
            "清理孤立配置",
            "删除没有对应模组文件的配置文件。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Bool("dryRun", true, "只预览不删除"),
            });
yield return new CapabilityDescriptor(
            "mod.moveToTrash",
            Group,
            "移入回收站",
            "把模组移入实例回收站而非永久删除。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Text("modFile", true, "模组文件名"),
                CapabilityParam.Bool("includeConfig", true, "是否同时移入关联配置"),
            });

        yield return new CapabilityDescriptor(
            "mod.restoreFromTrash",
            Group,
            "从回收站还原",
            "把回收站里的模组还原到 mods 目录。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Text("modFile", true, "回收站里的文件名"),
            });

        yield return new CapabilityDescriptor(
            "mod.emptyTrash",
            Group,
            "清空回收站",
            "永久删除回收站里的所有模组文件。",
            CapabilityRisk.Destructive,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Bool("force", false, "不再二次确认"),
            });

        yield return new CapabilityDescriptor(
            "mod.removeConfig",
            Group,
            "清理孤立配置",
            "删除没有对应模组文件的配置文件。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Bool("dryRun", true, "只预览不删除"),
            });
    }

    /// <inheritdoc />
    public Task<CapabilityResult> ExecuteAsync(CapabilityContext context)
    {
        return context.CapabilityId.ToLowerInvariant() switch
        {
            "mod.delete" => Task.FromResult(Delete(context)),
            "mod.bulkdelete" => Task.FromResult(BulkDelete(context)),
            "mod.cleartrash" => Task.FromResult(ClearTrash(context)),
            "mod.movetotrash" => Task.FromResult(MoveToTrash(context)),
            "mod.restorefromtrash" => Task.FromResult(RestoreFromTrash(context)),
            "mod.emptytrash" => Task.FromResult(EmptyTrash(context)),
            "mod.removeconfig" => Task.FromResult(RemoveConfig(context)),
            _ => Task.FromResult(CapabilityResult.Fail("CAP_UNSUPPORTED", "未实现：" + context.CapabilityId)),
        };
    }

    // ------------------------------------------------------------ 单个删除

    private static CapabilityResult Delete(CapabilityContext context)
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

        var toTrash = context.GetBool("moveToTrash", true);
        var cascade = context.GetBool("cascadeDependents", false);
        var removeConfig = context.GetBool("removeConfig", false);
        var dependents = cascade ? ModSupport.DependentsOf(modsDir, fileName) : Array.Empty<string>();

        if (context.DryRun)
        {
            var plan = "将删除 " + fileName + (toTrash ? "（移入回收站）" : "（彻底删除）");
            if (dependents.Count > 0)
                plan += "，并删除依赖方 " + ModSupport.Brief(dependents, 3);
            if (removeConfig)
                plan += "，并清理对应的配置文件";
            return CapabilityResult.Planned(plan);
        }

        try
        {
            var changed = new List<string>();
            var removed = new List<string>();

            // 元数据必须在移走文件之前读，否则 jar 已经不在 mods 目录里
            var meta = removeConfig ? ModSupport.Describe(modsDir, fileName) : null;

            RemoveOne(instanceId, modsDir, fileName, toTrash, changed, removed);

            if (removeConfig)
            {
                var configDir = Path.Combine(InstanceRegistry.InstanceDirOf(instanceId), "config");
                var configKey = meta is null || meta.ModId.Length == 0
                    ? ModSupport.ModBaseName(fileName)
                    : meta.ModId;
                changed.AddRange(RemoveConfigFiles(configDir, configKey));
            }

            foreach (var dependent in dependents)
            {
                if (context.Cancellation.IsCancellationRequested)
                    return CapabilityResult.Fail("CAP_CANCELLED", "操作已取消");

                var file = ModSupport.ResolveFile(modsDir, dependent);
                if (file is null)
                    continue;
                RemoveOne(instanceId, modsDir, file, toTrash, changed, removed);
            }

            return CapabilityResult.Success(
                "已删除 " + removed.Count.ToString(CultureInfo.InvariantCulture) + " 个模组："
                + ModSupport.Brief(removed, 5), changed);
        }
        catch (Exception ex)
        {
            return CapabilityResult.Fail("MOD_DELETE_FAILED", "删除失败：" + ex.Message);
        }
    }

    // ------------------------------------------------------------ 批量删除

    private static CapabilityResult BulkDelete(CapabilityContext context)
    {
        var modsDir = ModSupport.ModsDir(context, out var instanceId);
        if (modsDir.Length == 0)
            return CapabilityResult.Fail("MOD_NO_INSTANCE", "未找到可用实例，请先安装或指定 instanceId");

        var scope = context.Get("scope", "disabled").ToLowerInvariant();
        if (scope is not ("disabled" or "duplicates"))
            return CapabilityResult.Fail("MOD_BAD_SCOPE", "scope 只能是 disabled 或 duplicates");

        var toTrash = context.GetBool("moveToTrash", true);
        var keepNewest = !string.Equals(context.Get("keepOnDuplicate", "newest"), "oldest",
            StringComparison.OrdinalIgnoreCase);

        var mods = ModSupport.SafeListMods(instanceId);
        var targets = new List<string>();

        if (scope == "duplicates")
        {
            var groups = new Dictionary<string, List<ModInfo>>(StringComparer.OrdinalIgnoreCase);
            foreach (var info in mods)
            {
                var meta = ModSupport.Describe(modsDir, info.FileName);
                var key = meta is null || meta.ModId.Length == 0 ? "?" + info.BaseName : meta.ModId;
                if (!groups.TryGetValue(key, out var bucket))
                {
                    bucket = new List<ModInfo>();
                    groups[key] = bucket;
                }

                bucket.Add(info);
            }

            foreach (var group in groups.Values)
            {
                if (group.Count <= 1)
                    continue;

                var keep = keepNewest
                    ? group.OrderByDescending(m => m.ModifiedAt).First()
                    : group.OrderBy(m => m.ModifiedAt).First();

                foreach (var item in group)
                {
                    if (!ReferenceEquals(item, keep))
                        targets.Add(item.FileName);
                }
            }
        }
        else
        {
            foreach (var info in mods)
            {
                if (!info.Enabled)
                    targets.Add(info.FileName);
            }
        }

        if (targets.Count == 0)
        {
            var nothing = scope == "duplicates" ? "没有重复版本的模组" : "没有已停用的模组";
            return CapabilityResult.Success(nothing + "，无需清理");
        }

        if (context.DryRun)
        {
            return CapabilityResult.Planned("将删除 " + targets.Count.ToString(CultureInfo.InvariantCulture)
                + " 个模组" + (toTrash ? "（移入回收站）" : "（彻底删除）") + "：" + ModSupport.Brief(targets, 5));
        }

        try
        {
            var changed = new List<string>();
            var removed = new List<string>();

            foreach (var target in targets)
            {
                if (context.Cancellation.IsCancellationRequested)
                    return CapabilityResult.Fail("CAP_CANCELLED", "操作已取消");

                var file = ModSupport.ResolveFile(modsDir, target);
                if (file is null)
                    continue;
                RemoveOne(instanceId, modsDir, file, toTrash, changed, removed);
            }

            return CapabilityResult.Success(
                "已清理 " + removed.Count.ToString(CultureInfo.InvariantCulture) + " 个模组："
                + ModSupport.Brief(removed, 5), changed);
        }
        catch (Exception ex)
        {
            return CapabilityResult.Fail("MOD_BULKDELETE_FAILED", "批量删除失败：" + ex.Message);
        }
    }

    // ------------------------------------------------------------ 清空回收站

    private static CapabilityResult ClearTrash(CapabilityContext context)
    {
        var olderThan = context.Get("olderThan", "all").ToLowerInvariant();
        if (olderThan is not ("all" or "d1" or "d7" or "d30"))
            return CapabilityResult.Fail("MOD_BAD_WINDOW", "olderThan 只能是 all / d1 / d7 / d30");

        ModSupport.ModsDir(context, out var instanceId);
        if (instanceId.Length == 0)
            return CapabilityResult.Fail("MOD_NO_INSTANCE", "未找到可用实例，请先安装或指定 instanceId");

        var trash = ModSupport.TrashDirOf(instanceId);
        if (!Directory.Exists(trash))
            return CapabilityResult.Success("回收站为空，无需清理");

        var keepLatest = context.GetBool("keepLatest", false);

        List<FileInfo> files;
        try
        {
            files = new DirectoryInfo(trash).GetFiles("*", SearchOption.TopDirectoryOnly).ToList();
        }
        catch (Exception ex)
        {
            return CapabilityResult.Fail("MOD_TRASH_READ_FAILED", "读取回收站失败：" + ex.Message);
        }

        if (files.Count == 0)
            return CapabilityResult.Success("回收站为空，无需清理");

        var threshold = olderThan switch
        {
            "d1" => DateTime.UtcNow.AddDays(-1),
            "d7" => DateTime.UtcNow.AddDays(-7),
            "d30" => DateTime.UtcNow.AddDays(-30),
            _ => DateTime.MaxValue,
        };

        var selected = new List<FileInfo>();
        foreach (var file in files.OrderByDescending(f => f.LastWriteTimeUtc))
        {
            if (olderThan == "all" || file.LastWriteTimeUtc < threshold)
                selected.Add(file);
        }

        if (keepLatest && selected.Count > 0)
            selected.Remove(selected.OrderByDescending(f => f.LastWriteTimeUtc).First());

        if (selected.Count == 0)
        {
            return CapabilityResult.Success(keepLatest
                ? "回收站只保留了最近一次删除，没有可清理的条目"
                : "没有符合条件的回收站条目");
        }

        var freed = selected.Sum(f => f.Length);

        if (context.DryRun)
        {
            return CapabilityResult.Planned("将清空回收站 " + selected.Count.ToString(CultureInfo.InvariantCulture)
                + " 个文件，释放 " + ModSupport.SizeText(freed));
        }

        try
        {
            var changed = new List<string>();
            foreach (var file in selected)
            {
                if (context.Cancellation.IsCancellationRequested)
                    return CapabilityResult.Fail("CAP_CANCELLED", "操作已取消");

                file.Delete();
                changed.Add(file.FullName);
            }

            return CapabilityResult.Success(
                "已清空 " + changed.Count.ToString(CultureInfo.InvariantCulture) + " 个回收站文件，释放 "
                + ModSupport.SizeText(freed), changed);
        }
        catch (Exception ex)
        {
            return CapabilityResult.Fail("MOD_TRASH_CLEAR_FAILED", "清空回收站失败：" + ex.Message);
        }
    }

    // ------------------------------------------------------------ 公用步骤

    /// <summary>删除一个模组文件：进回收站或彻底删除；同时记录变更路径与实际删除的文件名。</summary>
    private static void RemoveOne(
        string instanceId, string modsDir, string fileName, bool toTrash,
        List<string> changed, List<string> removed)
    {
        var path = Path.Combine(modsDir, fileName);
        if (!File.Exists(path))
            return;

        if (toTrash)
        {
            var trash = ModSupport.TrashDirOf(instanceId);
            Directory.CreateDirectory(trash);
            var target = ModSupport.UniqueTarget(trash, ModSupport.TrashNameFor(fileName));
            File.Move(path, target);
            changed.Add(target);
        }
        else
        {
            File.Delete(path);
        }

        changed.Add(path);
        removed.Add(fileName);
    }

    /// <summary>删除 config 目录里与模组 id 同名的配置文件，返回被删除的路径。</summary>
    private static IReadOnlyList<string> RemoveConfigFiles(string configDir, string modId)
    {
        var deleted = new List<string>();
        if (modId.Length == 0 || !Directory.Exists(configDir))
            return deleted;

        var extensions = new[] { ".toml", ".json", ".json5", ".cfg", ".properties", ".yaml", ".yml" };

        try
        {
            foreach (var path in Directory.EnumerateFiles(configDir, "*", SearchOption.TopDirectoryOnly))
            {
                var name = Path.GetFileName(path);
                if (!name.StartsWith(modId, StringComparison.OrdinalIgnoreCase))
                    continue;

                var ext = Path.GetExtension(name).ToLowerInvariant();
                if (!extensions.Contains(ext))
                    continue;

                File.Delete(path);
                deleted.Add(path);
            }
        }
        catch (Exception)
        {
            // 配置文件不是关键产物：清理失败时保留原状，不影响模组删除结果
        }

        return deleted;
    }

    // ------------------------------------------------------------ 回收站与外置配置

    /// <summary>把指定模组移入回收站，可选连带配置文件。</summary>
    private static CapabilityResult MoveToTrash(CapabilityContext context)
    {
        var modsDir = ModSupport.ModsDir(context, out var instanceId);
        if (modsDir.Length == 0)
            return CapabilityResult.Fail("MOD_NO_INSTANCE", "未找到可用实例，请先安装或指定 instanceId");

        var requested = context.Get("modFile");
        if (requested.Length == 0)
            requested = context.Get("file");
        if (requested.Length == 0)
            return CapabilityResult.Fail("MOD_NO_FILE", "缺少 modFile：要移入回收站的模组");

        var fileName = ModSupport.ResolveFile(modsDir, requested);
        if (fileName is null)
            return CapabilityResult.Fail("MOD_NOT_FOUND", "模组不存在：" + requested);

        var includeConfig = context.GetBool("includeConfig", true);

        if (context.DryRun)
            return CapabilityResult.Planned("将把 " + fileName + " 移入回收站"
                + (includeConfig ? "，并带上同名配置" : ""));

        try
        {
            var changed = new List<string>();
            var removed = new List<string>();

            // 元数据要在文件被移走之前读出来
            var meta = includeConfig ? ModSupport.Describe(modsDir, fileName) : null;
            RemoveOne(instanceId, modsDir, fileName, toTrash: true, changed, removed);

            if (includeConfig)
            {
                var configDir = Path.Combine(InstanceRegistry.InstanceDirOf(instanceId), "config");
                var key = meta is null || meta.ModId.Length == 0
                    ? ModSupport.ModBaseName(fileName)
                    : meta.ModId;
                changed.AddRange(RemoveConfigFiles(configDir, key));
            }

            return CapabilityResult.Success("已把 " + fileName + " 移入回收站"
                + (includeConfig ? "（含配置）" : ""), changed);
        }
        catch (Exception ex)
        {
            return CapabilityResult.Fail("MOD_TRASH_FAILED", "移入回收站失败：" + ex.Message);
        }
    }

    /// <summary>把回收站里的某个模组还原回 mods 目录。</summary>
    private static CapabilityResult RestoreFromTrash(CapabilityContext context)
    {
        var modsDir = ModSupport.ModsDir(context, out var instanceId);
        if (modsDir.Length == 0)
            return CapabilityResult.Fail("MOD_NO_INSTANCE", "未找到可用实例，请先安装或指定 instanceId");

        var requested = context.Get("modFile");
        if (requested.Length == 0)
            requested = context.Get("file");
        if (requested.Length == 0)
            return CapabilityResult.Fail("MOD_NO_FILE", "缺少 modFile：回收站里的文件名");

        var trash = ModSupport.TrashDirOf(instanceId);
        if (!Directory.Exists(trash))
            return CapabilityResult.Fail("MOD_TRASH_EMPTY", "回收站是空的：" + trash);

        var candidates = new DirectoryInfo(trash)
            .GetFiles("*", SearchOption.TopDirectoryOnly)
            .Where(file => file.Name.Contains(requested, StringComparison.OrdinalIgnoreCase)
                           || ModSupport.UntrashName(file.Name)
                               .Contains(requested, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(file => file.LastWriteTimeUtc)
            .ToList();

        if (candidates.Count == 0)
            return CapabilityResult.Fail("MOD_NOT_FOUND", "回收站里找不到：" + requested);

        var pick = candidates[0];
        var restoredName = ModSupport.UntrashName(pick.Name);
        var target = ModSupport.UniqueTarget(modsDir, restoredName);

        if (context.DryRun)
            return CapabilityResult.Planned("将把 " + pick.Name + " 还原为 " + Path.GetFileName(target));

        try
        {
            Directory.CreateDirectory(modsDir);
            if (File.Exists(target))
                return CapabilityResult.Fail("MOD_TARGET_EXISTS", "目标已存在：" + target);

            File.Move(pick.FullName, target);
            return CapabilityResult.Success("已还原为 " + Path.GetFileName(target), new[] { target });
        }
        catch (Exception ex)
        {
            return CapabilityResult.Fail("MOD_RESTORE_FAILED", "还原失败：" + ex.Message);
        }
    }

    /// <summary>彻底清空回收站。</summary>
    private static CapabilityResult EmptyTrash(CapabilityContext context)
    {
        ModSupport.ModsDir(context, out var instanceId);
        if (instanceId.Length == 0)
            return CapabilityResult.Fail("MOD_NO_INSTANCE", "未找到可用实例，请先安装或指定 instanceId");

        var trash = ModSupport.TrashDirOf(instanceId);
        if (!Directory.Exists(trash))
            return CapabilityResult.Success("回收站为空，无需清空");

        List<FileInfo> files;
        try
        {
            files = new DirectoryInfo(trash).GetFiles("*", SearchOption.TopDirectoryOnly).ToList();
        }
        catch (Exception ex)
        {
            return CapabilityResult.Fail("MOD_TRASH_READ_FAILED", "读取回收站失败：" + ex.Message);
        }

        if (files.Count == 0)
            return CapabilityResult.Success("回收站为空，无需清空");

        var freed = files.Sum(file => file.Length);
        if (context.DryRun)
            return CapabilityResult.Planned("将永久删除回收站里的 " + files.Count.ToString(CultureInfo.InvariantCulture)
                + " 个文件，释放 " + ModSupport.SizeText(freed));

        var deleted = 0;
        var failed = 0;
        foreach (var file in files)
        {
            if (context.Cancellation.IsCancellationRequested)
                return CapabilityResult.Fail("CAP_CANCELLED", "操作已取消");

            try
            {
                file.Delete();
                deleted++;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                failed++;
            }
        }

        var message = "已清空回收站，删除 " + deleted.ToString(CultureInfo.InvariantCulture)
            + " 个文件，释放 " + ModSupport.SizeText(freed);
        if (failed > 0)
            message += "，失败 " + failed.ToString(CultureInfo.InvariantCulture) + " 个";
        return CapabilityResult.Success(message);
    }

    /// <summary>清理没有对应模组的孤立配置文件。</summary>
    private static CapabilityResult RemoveConfig(CapabilityContext context)
    {
        ModSupport.ModsDir(context, out var instanceId);
        if (instanceId.Length == 0)
            return CapabilityResult.Fail("MOD_NO_INSTANCE", "未找到可用实例，请先安装或指定 instanceId");

        var configDir = Path.Combine(InstanceRegistry.InstanceDirOf(instanceId), "config");
        if (!Directory.Exists(configDir))
            return CapabilityResult.Success("实例没有 config 目录，无需清理");

        var mods = ModSupport.SafeListMods(instanceId);
        var known = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var mod in mods)
        {
            known.Add(ModSupport.ModBaseName(mod.FileName));
            var meta = ModSupport.Describe(ModSupport.ModsDir(context, out _), mod.FileName);
            if (meta is not null && meta.ModId.Length > 0)
                known.Add(meta.ModId);
        }

        var orphans = new List<FileInfo>();
        try
        {
            foreach (var file in new DirectoryInfo(configDir)
                         .GetFiles("*", SearchOption.AllDirectories))
            {
                if (file.Extension is not (".toml" or ".json" or ".cfg" or ".properties" or ".yaml"))
                    continue;

                var stem = Path.GetFileNameWithoutExtension(file.Name);
                // 只处理看起来像模组配置的文件，避免误删原版/整合包自身的配置
                if (!file.Name.Contains('-') && !file.Name.Contains('_'))
                    continue;
                if (known.Any(name => stem.StartsWith(name, StringComparison.OrdinalIgnoreCase)))
                    continue;

                orphans.Add(file);
            }
        }
        catch (Exception ex)
        {
            return CapabilityResult.Fail("MOD_CONFIG_READ_FAILED", "扫描配置目录失败：" + ex.Message);
        }

        if (orphans.Count == 0)
            return CapabilityResult.Success("没有发现孤立配置文件");

        var bytes = orphans.Sum(file => file.Length);
        if (context.DryRun)
            return CapabilityResult.Planned("将清理 " + orphans.Count.ToString(CultureInfo.InvariantCulture)
                + " 个孤立配置文件（" + ModSupport.SizeText(bytes) + "）");

        var deleted = 0;
        var changed = new List<string>();
        foreach (var file in orphans)
        {
            if (context.Cancellation.IsCancellationRequested)
                return CapabilityResult.Fail("CAP_CANCELLED", "操作已取消");

            try
            {
                file.Delete();
                changed.Add(file.FullName);
                deleted++;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // 单个失败继续
            }
        }

        return CapabilityResult.Success("已清理 " + deleted.ToString(CultureInfo.InvariantCulture)
            + " 个孤立配置文件，释放 " + ModSupport.SizeText(bytes)
            + "（示例：" + ModSupport.Brief(orphans.Select(file => file.Name).ToList(), 3) + "）", changed);
    }
}
