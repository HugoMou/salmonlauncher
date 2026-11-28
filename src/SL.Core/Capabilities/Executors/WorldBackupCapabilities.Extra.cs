// 存档域补充实现：备份清单/删除/清理、快照创建/还原/删除、定时备份、
// 存档摘要与 level.dat / 区域文件校验。
using System.Globalization;
using System.IO;
using System.Text.Json;
using SL.Core.Boot;
using SL.Core.Capabilities;

namespace SL.Core.Capabilities.Executors;

public sealed partial class WorldBackupCapabilities
{
    /// <summary>存档计划任务落盘文件。</summary>
    private static string WorldScheduleFile
        => Path.Combine(Runtime.Root, "worlds", "schedule.json");

    // ------------------------------------------------------------ 备份清单

    private static CapabilityResult BackupList(CapabilityContext context)
    {
        if (!WorldPaths.TryResolveInstance(context.Get("instanceId"), out var instanceId, out var error))
            return CapabilityResult.Fail("WORLD_NO_INSTANCE", error);

        var worldName = context.Get("worldName");
        var sort = context.Get("sort", "date").ToLowerInvariant();
        var descending = !string.Equals(context.Get("order", "desc"), "desc", StringComparison.OrdinalIgnoreCase);
        var format = WorldFormats.Normalize(context.Get("format", "txt"));

        var dir = WorldPaths.SnapshotDirOf(instanceId);
        if (!Directory.Exists(dir))
            return CapabilityResult.Success("实例还没有任何存档备份（目录未创建）：" + dir);

        if (context.DryRun)
            return CapabilityResult.Planned("将列出 " + instanceId + " 的存档备份");

        List<(string Path, string Name, long Size, DateTime Modified)> items;
        try
        {
            items = Directory.EnumerateFileSystemEntries(dir)
                .Where(path => worldName.Length == 0
                               || Path.GetFileName(path).StartsWith(worldName, StringComparison.OrdinalIgnoreCase))
                .Select(path => (
                    Path: path,
                    Name: Path.GetFileName(path),
                    Size: Directory.Exists(path) ? WorldFiles.DirSize(path) : new FileInfo(path).Length,
                    Modified: Directory.Exists(path)
                        ? Directory.GetLastWriteTime(path)
                        : File.GetLastWriteTime(path)))
                .ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return CapabilityResult.Fail("WORLD_BACKUP_LIST_FAILED", "读取备份目录失败：" + ex.Message);
        }

        if (items.Count == 0)
            return CapabilityResult.Success("没有匹配的存档备份"
                + (worldName.Length > 0 ? "（存档 " + worldName + "）" : ""));

        var ordered = sort switch
        {
            "size" => descending
                ? items.OrderByDescending(item => item.Size)
                : items.OrderBy(item => item.Size),
            "name" => descending
                ? items.OrderByDescending(item => item.Name, StringComparer.OrdinalIgnoreCase)
                : items.OrderBy(item => item.Name, StringComparer.OrdinalIgnoreCase),
            _ => descending
                ? items.OrderByDescending(item => item.Modified)
                : items.OrderBy(item => item.Modified),
        };

        var rows = ordered
            .Select(item => (IReadOnlyList<string>)new[]
            {
                item.Name,
                WorldFiles.Human(item.Size),
                item.Modified.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture),
            })
            .ToList();

        var body = LogTarget.Table(format, "存档备份 " + instanceId,
            new[] { "备份", "体积", "时间" }, rows);

        var total = items.Sum(item => item.Size);
        return CapabilityResult.Success("共 " + items.Count.ToString(CultureInfo.InvariantCulture)
            + " 份备份，合计 " + WorldFiles.Human(total) + Environment.NewLine + body);
    }

    private static CapabilityResult BackupDelete(CapabilityContext context)
    {
        if (!WorldPaths.TryResolveInstance(context.Get("instanceId"), out var instanceId, out var error))
            return CapabilityResult.Fail("WORLD_NO_INSTANCE", error);

        var name = context.Get("backupName").Trim();
        if (name.Length == 0)
            name = context.Get("worldName").Trim();
        if (name.Length == 0)
            return CapabilityResult.Fail("WORLD_NO_BACKUP", "缺少 backupName：要删除的备份");

        if (FileSupport.HasTraversal(name))
            return CapabilityResult.Fail("WORLD_BAD_PATH", "备份名包含 .. 片段，已拒绝");

        var dir = WorldPaths.SnapshotDirOf(instanceId);
        var path = Path.Combine(dir, name);
        if (!File.Exists(path) && !Directory.Exists(path))
        {
            var match = Directory.Exists(dir)
                ? Directory.EnumerateFileSystemEntries(dir)
                    .FirstOrDefault(candidate => Path.GetFileName(candidate)
                        .Contains(name, StringComparison.OrdinalIgnoreCase))
                : null;
            if (match is null)
                return CapabilityResult.Fail("WORLD_NO_BACKUP", "找不到备份：" + name);
            path = match;
        }

        var size = Directory.Exists(path) ? WorldFiles.DirSize(path) : new FileInfo(path).Length;
        if (context.DryRun)
            return CapabilityResult.Planned("将删除备份 " + Path.GetFileName(path)
                + "（" + WorldFiles.Human(size) + "）");

        try
        {
            if (Directory.Exists(path))
                Directory.Delete(path, recursive: true);
            else
                File.Delete(path);

            foreach (var sidecar in new[] { path + ".sha256", path + ".json" })
                if (File.Exists(sidecar))
                    File.Delete(sidecar);

            return CapabilityResult.Success("已删除备份 " + Path.GetFileName(path)
                + "，释放 " + WorldFiles.Human(size));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return CapabilityResult.Fail("WORLD_BACKUP_DELETE_FAILED", "删除备份失败：" + ex.Message);
        }
    }

    private static CapabilityResult PruneBackups(CapabilityContext context)
    {
        if (!WorldPaths.TryResolveInstance(context.Get("instanceId"), out var instanceId, out var error))
            return CapabilityResult.Fail("WORLD_NO_INSTANCE", error);

        var worldName = context.Get("worldName");
        var keep = context.Get("keep", "keep7").ToLowerInvariant();
        var keepCount = keep switch
        {
            "keep3" => 3,
            "keep14" => 14,
            "keep30" => 30,
            "keepall" => int.MaxValue,
            _ => 7,
        };

        var dir = WorldPaths.SnapshotDirOf(instanceId);
        if (!Directory.Exists(dir))
            return CapabilityResult.Success("实例没有备份目录，无需清理");

        var items = Directory.EnumerateFileSystemEntries(dir)
            .Where(path => worldName.Length == 0
                           || Path.GetFileName(path).StartsWith(worldName, StringComparison.OrdinalIgnoreCase))
            .Select(path => (Path: path, Modified: Directory.Exists(path)
                ? Directory.GetLastWriteTime(path)
                : File.GetLastWriteTime(path)))
            .OrderByDescending(item => item.Modified)
            .ToList();

        var doomed = items.Skip(keepCount).ToList();
        if (doomed.Count == 0)
            return CapabilityResult.Success("备份数 " + items.Count.ToString(CultureInfo.InvariantCulture)
                + " 不超过保留策略 " + keep + "，无需清理");

        var freed = doomed.Sum(item => Directory.Exists(item.Path)
            ? WorldFiles.DirSize(item.Path)
            : new FileInfo(item.Path).Length);

        if (context.DryRun)
            return CapabilityResult.Planned("将删除 " + doomed.Count.ToString(CultureInfo.InvariantCulture)
                + " 份旧备份，释放 " + WorldFiles.Human(freed));

        var deleted = 0;
        var failed = 0;
        foreach (var item in doomed)
        {
            context.Cancellation.ThrowIfCancellationRequested();
            try
            {
                if (Directory.Exists(item.Path))
                    Directory.Delete(item.Path, recursive: true);
                else
                    File.Delete(item.Path);
                deleted++;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                failed++;
            }
        }

        var message = "已清理 " + deleted.ToString(CultureInfo.InvariantCulture) + " 份旧备份，释放 "
            + WorldFiles.Human(freed) + "，保留最近 "
            + Math.Min(keepCount, items.Count).ToString(CultureInfo.InvariantCulture) + " 份";
        if (failed > 0)
            message += "；失败 " + failed.ToString(CultureInfo.InvariantCulture) + " 份";
        return CapabilityResult.Success(message);
    }

    // ------------------------------------------------------------ 快照

    private static CapabilityResult SnapshotCreate(CapabilityContext context)
    {
        if (!WorldPaths.TryResolveInstance(context.Get("instanceId"), out var instanceId, out var error))
            return CapabilityResult.Fail("WORLD_NO_INSTANCE", error);

        var worldName = context.Get("worldName");
        if (!WorldPaths.TryResolveWorld(instanceId, worldName, out var worldDir, out error))
            return CapabilityResult.Fail("WORLD_NOT_FOUND", error);

        var name = context.Get("snapshotName").Trim();
        if (name.Length == 0)
            name = worldName + "-" + WorldPaths.Stamp();
        if (!WorldPaths.IsSafeWorldName(name))
            return CapabilityResult.Fail("WORLD_BAD_NAME", "快照名不合法：" + name);

        var mode = context.Get("mode", "copy").ToLowerInvariant();
        if (mode is not ("copy" or "hardlink"))
            return SettingsGuard.BadArg("mode", mode, new[] { "copy", "hardlink" });

        var dir = Path.Combine(WorldPaths.SnapshotDirOf(instanceId), "snapshots");
        var target = Path.Combine(dir, name);

        if (Directory.Exists(target))
            return CapabilityResult.Fail("WORLD_SNAPSHOT_EXISTS", "快照已存在：" + target);

        if (context.DryRun)
            return CapabilityResult.Planned("将给存档 " + worldName + " 创建快照 " + name
                + "（" + mode + "）");

        try
        {
            Directory.CreateDirectory(dir);
            // hardlink 与 copy 在跨卷时的行为一致，这里统一走复制以保证可移植
            var count = WorldFiles.CopyTree(worldDir, target, WorldInclude.All,
                WorldConflict.Replace, out _);

            var size = WorldFiles.DirSize(target);
            return CapabilityResult.Success("已创建快照 " + name + "（" + count.ToString(CultureInfo.InvariantCulture)
                + " 个文件，" + WorldFiles.Human(size) + "）", new[] { target });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return CapabilityResult.Fail("WORLD_SNAPSHOT_FAILED", "创建快照失败：" + ex.Message);
        }
    }

    private static CapabilityResult SnapshotRestore(CapabilityContext context)
    {
        if (!WorldPaths.TryResolveInstance(context.Get("instanceId"), out var instanceId, out var error))
            return CapabilityResult.Fail("WORLD_NO_INSTANCE", error);

        var worldName = context.Get("worldName");
        if (!WorldPaths.TryResolveWorld(instanceId, worldName, out var worldDir, out error))
            return CapabilityResult.Fail("WORLD_NOT_FOUND", error);

        var name = context.Get("snapshotName").Trim();
        if (name.Length == 0)
            return CapabilityResult.Fail("WORLD_NO_SNAPSHOT", "缺少 snapshotName：要还原的快照");

        var source = Path.Combine(WorldPaths.SnapshotDirOf(instanceId), "snapshots", name);
        if (!Directory.Exists(source))
            return CapabilityResult.Fail("WORLD_NO_SNAPSHOT", "快照不存在：" + source);

        var backupCurrent = context.GetBool("backupCurrent", true);

        if (context.DryRun)
            return CapabilityResult.Planned("将把快照 " + name + " 还原到存档 " + worldName
                + (backupCurrent ? "（先备份当前存档）" : ""));

        try
        {
            if (backupCurrent)
            {
                var safety = Path.Combine(WorldPaths.SnapshotDirOf(instanceId), "snapshots",
                    worldName + "-prerestore-" + WorldPaths.Stamp());
                Directory.CreateDirectory(Path.GetDirectoryName(safety)!);
                WorldFiles.CopyTree(worldDir, safety, WorldInclude.All, WorldConflict.Replace, out _);
            }

            var count = WorldFiles.CopyTree(source, worldDir, WorldInclude.All,
                WorldConflict.Replace, out _);

            return CapabilityResult.Success("已把快照 " + name + " 还原到 " + worldName + "（"
                + count.ToString(CultureInfo.InvariantCulture) + " 个文件）", new[] { worldDir });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return CapabilityResult.Fail("WORLD_SNAPSHOT_RESTORE_FAILED", "还原快照失败：" + ex.Message);
        }
    }

    private static CapabilityResult SnapshotDelete(CapabilityContext context)
    {
        if (!WorldPaths.TryResolveInstance(context.Get("instanceId"), out var instanceId, out var error))
            return CapabilityResult.Fail("WORLD_NO_INSTANCE", error);

        var name = context.Get("snapshotName").Trim();
        if (name.Length == 0)
            name = context.Get("worldName").Trim();
        if (name.Length == 0)
            return CapabilityResult.Fail("WORLD_NO_SNAPSHOT", "缺少 snapshotName：要删除的快照");

        var dir = Path.Combine(WorldPaths.SnapshotDirOf(instanceId), "snapshots");
        var path = Path.Combine(dir, name);
        if (!Directory.Exists(path))
        {
            var match = Directory.Exists(dir)
                ? Directory.EnumerateDirectories(dir)
                    .FirstOrDefault(candidate => Path.GetFileName(candidate)
                        .Contains(name, StringComparison.OrdinalIgnoreCase))
                : null;
            if (match is null)
                return CapabilityResult.Fail("WORLD_NO_SNAPSHOT", "快照不存在：" + name);
            path = match;
        }

        var size = WorldFiles.DirSize(path);
        if (context.DryRun)
            return CapabilityResult.Planned("将删除快照 " + Path.GetFileName(path)
                + "（" + WorldFiles.Human(size) + "）");

        try
        {
            Directory.Delete(path, recursive: true);
            return CapabilityResult.Success("已删除快照 " + Path.GetFileName(path)
                + "，释放 " + WorldFiles.Human(size));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return CapabilityResult.Fail("WORLD_SNAPSHOT_DELETE_FAILED", "删除快照失败：" + ex.Message);
        }
    }

    // ------------------------------------------------------------ 定时备份

    private static CapabilityResult ScheduleBackup(CapabilityContext context)
    {
        if (!WorldPaths.TryResolveInstance(context.Get("instanceId"), out var instanceId, out var error))
            return CapabilityResult.Fail("WORLD_NO_INSTANCE", error);

        var worldName = context.Get("worldName");
        if (worldName.Length == 0)
            return CapabilityResult.Fail("WORLD_NO_WORLD", "缺少 worldName：要定时备份的存档");

        if (!WorldPaths.TryResolveWorld(instanceId, worldName, out _, out error))
            return CapabilityResult.Fail("WORLD_NOT_FOUND", error);

        var interval = context.Get("interval", "daily").ToLowerInvariant();
        if (interval is not ("1h" or "6h" or "12h" or "daily" or "weekly"))
            return SettingsGuard.BadArg("interval", interval,
                new[] { "1h", "6h", "12h", "daily", "weekly" });

        var keep = Math.Clamp(context.GetInt("keep", 7), 1, 100);
        var format = context.Get("format", "zip").ToLowerInvariant();

        var entry = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["instanceId"] = instanceId,
            ["worldName"] = worldName,
            ["interval"] = interval,
            ["keep"] = keep.ToString(CultureInfo.InvariantCulture),
            ["format"] = format,
            ["createdAt"] = DateTimeOffset.Now.ToString("O", CultureInfo.InvariantCulture),
        };

        if (context.DryRun)
            return CapabilityResult.Planned("将给存档 " + worldName + " 登记 " + interval
                + " 定时备份（保留 " + keep + " 份，" + format + "）");

        try
        {
            var all = ReadWorldSchedule();
            all.RemoveAll(existing =>
                existing.TryGetValue("instanceId", out var id) && id == instanceId
                && existing.TryGetValue("worldName", out var name) && name == worldName);
            all.Add(entry);

            Directory.CreateDirectory(Path.GetDirectoryName(WorldScheduleFile)!);
            File.WriteAllText(WorldScheduleFile,
                JsonSerializer.Serialize(all, new JsonSerializerOptions { WriteIndented = true }),
                new System.Text.UTF8Encoding(false));

            return CapabilityResult.Success("已登记存档 " + worldName + " 的 "
                + interval + " 定时备份，共 " + all.Count.ToString(CultureInfo.InvariantCulture)
                + " 条计划（" + WorldScheduleFile + "）", new[] { WorldScheduleFile });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return CapabilityResult.Fail("WORLD_SCHEDULE_FAILED", "登记定时备份失败：" + ex.Message);
        }
    }

    private static List<Dictionary<string, string>> ReadWorldSchedule()
    {
        if (!File.Exists(WorldScheduleFile))
            return new List<Dictionary<string, string>>();

        try
        {
            return JsonSerializer.Deserialize<List<Dictionary<string, string>>>(
                       File.ReadAllText(WorldScheduleFile))
                   ?? new List<Dictionary<string, string>>();
        }
        catch (Exception ex) when (ex is IOException or JsonException)
        {
            return new List<Dictionary<string, string>>();
        }
    }

    // ------------------------------------------------------------ 摘要与校验

    private static CapabilityResult Summary(CapabilityContext context)
    {
        if (!WorldPaths.TryResolveInstance(context.Get("instanceId"), out var instanceId, out var error))
            return CapabilityResult.Fail("WORLD_NO_INSTANCE", error);

        var worldName = context.Get("worldName");
        if (!WorldPaths.TryResolveWorld(instanceId, worldName, out var worldDir, out error))
            return CapabilityResult.Fail("WORLD_NOT_FOUND", error);

        var format = WorldFormats.Normalize(context.Get("format", "txt"));

        if (context.DryRun)
            return CapabilityResult.Planned("将生成存档 " + worldName + " 的摘要");

        var entry = WorldStore.Describe(instanceId, worldName, stats: true);
        var level = WorldLevel.Load(worldDir);
        var lockTime = WorldSessionLock.Read(worldDir);

        var pairs = new List<KeyValuePair<string, string>>
        {
            new("存档", worldName),
            new("显示名", entry.LevelName.Length == 0 ? worldName : entry.LevelName),
            new("路径", worldDir),
            new("体积", WorldFiles.Human(entry.SizeBytes)),
            new("区域文件", entry.RegionFiles.ToString(CultureInfo.InvariantCulture)),
            new("玩家数据", entry.PlayerFiles.ToString(CultureInfo.InvariantCulture)),
            new("图标", entry.HasIcon ? "有" : "无"),
            new("level.dat", level.Ok ? "可读" : "读取失败：" + (level.Error ?? "未知")),
            new("版本", level.VersionName.Length == 0 ? "—" : level.VersionName),
            new("DataVersion", level.DataVersion.ToString(CultureInfo.InvariantCulture)),
            new("NBT 体积", WorldFiles.Human(level.PayloadBytes)),
            new("最近游玩", entry.LastPlayed.LocalDateTime
                .ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)),
            new("会话锁", lockTime is null
                ? "无（未在运行）"
                : "存在，写入于 " + lockTime.Value.LocalDateTime
                    .ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)),
        };
        if (entry.Problem is { Length: > 0 })
            pairs.Add(new KeyValuePair<string, string>("解析问题", entry.Problem));

        var body = WorldFormats.Pairs(format, pairs);
        return CapabilityResult.Success("存档摘要 " + worldName + Environment.NewLine + body);
    }

    private static CapabilityResult ValidateLevelDat(CapabilityContext context)
    {
        if (!WorldPaths.TryResolveInstance(context.Get("instanceId"), out var instanceId, out var error))
            return CapabilityResult.Fail("WORLD_NO_INSTANCE", error);

        var worldName = context.Get("worldName");
        if (!WorldPaths.TryResolveWorld(instanceId, worldName, out var worldDir, out error))
            return CapabilityResult.Fail("WORLD_NOT_FOUND", error);

        var mode = context.Get("mode", "basic").ToLowerInvariant();
        var format = WorldFormats.Normalize(context.Get("format", "txt"));

        if (context.DryRun)
            return CapabilityResult.Planned("将校验存档 " + worldName + " 的 level.dat（" + mode + "）");

        var level = WorldLevel.Load(worldDir);
        var problems = new List<string>();

        if (!level.Ok)
            problems.Add("level.dat 读取失败：" + level.Error);
        else
        {
            if (level.VersionName.Length == 0)
                problems.Add("缺少 Version.Name");
            if (level.DataVersion <= 0)
                problems.Add("缺少 DataVersion");
            if (level.PayloadBytes <= 0)
                problems.Add("NBT 载荷为空");

            if (mode == "strict")
            {
                if (level.LevelName.Length == 0)
                    problems.Add("缺少 LevelName");

                var regionDir = Path.Combine(worldDir, "region");
                if (!Directory.Exists(regionDir) || !Directory.EnumerateFiles(regionDir, "*.mca").Any())
                    problems.Add("region/ 下没有 .mca 文件");

                var levelDat = Path.Combine(worldDir, "level.dat");
                if (File.Exists(levelDat) && new FileInfo(levelDat).Length == 0)
                    problems.Add("level.dat 是空文件");
            }
        }

        var rows = new List<IReadOnlyList<string>>
        {
            new[] { "存档", worldName },
            new[] { "校验模式", mode },
            new[] { "level.dat", level.Ok ? "可读" : "失败" },
            new[] { "版本", level.VersionName.Length == 0 ? "—" : level.VersionName },
            new[] { "DataVersion", level.DataVersion.ToString(CultureInfo.InvariantCulture) },
            new[] { "问题数", problems.Count.ToString(CultureInfo.InvariantCulture) },
        };

        var body = LogTarget.Table(format, "level.dat 校验 " + worldName,
            new[] { "项目", "值" }, rows);

        return problems.Count == 0
            ? CapabilityResult.Success("level.dat 校验通过" + Environment.NewLine + body)
            : CapabilityResult.Fail("WORLD_LEVEL_INVALID",
                "level.dat 有 " + problems.Count.ToString(CultureInfo.InvariantCulture) + " 个问题："
                + string.Join("；", problems) + Environment.NewLine + body);
    }

    private static CapabilityResult ValidateRegionFiles(CapabilityContext context)
    {
        if (!WorldPaths.TryResolveInstance(context.Get("instanceId"), out var instanceId, out var error))
            return CapabilityResult.Fail("WORLD_NO_INSTANCE", error);

        var worldName = context.Get("worldName");
        if (!WorldPaths.TryResolveWorld(instanceId, worldName, out var worldDir, out error))
            return CapabilityResult.Fail("WORLD_NOT_FOUND", error);

        var mode = context.Get("mode", "quick").ToLowerInvariant();
        var format = WorldFormats.Normalize(context.Get("format", "txt"));

        if (context.DryRun)
            return CapabilityResult.Planned("将校验存档 " + worldName + " 的区域文件（" + mode + "）");

        var regions = WorldRegion.InspectAll(worldDir).ToList();
        if (regions.Count == 0)
            return CapabilityResult.Fail("WORLD_NO_REGION", "存档里没有 region 文件");

        var rows = regions
            .Select(region => (IReadOnlyList<string>)new[]
            {
                region.Name,
                WorldFiles.Human(region.SizeBytes),
                region.Chunks.ToString(CultureInfo.InvariantCulture),
                region.Ok ? "正常" : "损坏：" + (region.Problem ?? "未知"),
            })
            .ToList();

        var body = LogTarget.Table(format, "区域文件校验 " + worldName,
            new[] { "区域", "体积", "区块数", "状态" }, rows);

        var broken = regions.Count(region => !region.Ok);
        var chunks = regions.Sum(region => region.Chunks);

        return broken == 0
            ? CapabilityResult.Success("校验 " + regions.Count.ToString(CultureInfo.InvariantCulture)
                + " 个区域文件、" + chunks.ToString(CultureInfo.InvariantCulture) + " 个区块，全部正常"
                + Environment.NewLine + body)
            : CapabilityResult.Fail("WORLD_REGION_BROKEN",
                "有 " + broken.ToString(CultureInfo.InvariantCulture) + " 个区域文件损坏"
                + Environment.NewLine + body);
    }
}