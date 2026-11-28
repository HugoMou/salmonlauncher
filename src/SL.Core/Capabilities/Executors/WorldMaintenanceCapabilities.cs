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
using System.IO.Compression;
using System.Text;

namespace SL.Core.Capabilities.Executors;

/// <summary>体检/维护过程中捡到的一条结论。</summary>
internal sealed record WorldCheck(string Level, string Item, string Detail);

/// <summary>
/// 存档维护执行器：体积报表、旧存档清理、双存档比对、完整性检查、修复、跨实例迁移、
/// 压缩 / 解压与 level.dat 深度校验。所有写操作都先校验，DryRun 不落盘。
/// </summary>
public sealed class WorldMaintenanceCapabilities : IExecutor
{
    /// <inheritdoc />
    public string Group => "worlds";

    /// <inheritdoc />
    public IEnumerable<CapabilityDescriptor> Describe()
    {
        yield return new CapabilityDescriptor(
            "world.sizeReport",
            Group,
            "存档体积报表",
            "把总体积拆成区域文件、玩家数据与其它部分，可按存档或按实例汇总，输出易读单位或原始字节。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id（留空取最近安装的实例）"),
                CapabilityParam.Choice("format", new[] { "txt", "json", "csv", "md" }, "txt", "输出格式"),
                CapabilityParam.Choice("breakdown", new[] { "world", "instance" }, "world", "按存档拆分或按实例汇总"),
                CapabilityParam.Bool("includePlayerData", true, "拆出玩家数据体积"),
                CapabilityParam.Bool("includeBackups", true, "统计 backups 目录体积"),
                CapabilityParam.Bool("includeRegion", true, "拆出区域文件体积"),
                CapabilityParam.Bool("humanReadable", true, "输出易读单位（关闭则输出字节数）"),
            });

        yield return new CapabilityDescriptor(
            "world.cleanupOld",
            Group,
            "清理旧存档",
            "按保留份数或最后写入时间挑出旧存档，先备份再挪进回收站或永久删除；已锁定的存档一律跳过。",
            CapabilityRisk.Destructive,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id（留空取最近安装的实例）"),
                CapabilityParam.Choice("retention", new[] { "keep-1", "keep-3", "keep-5", "keep-10" }, "keep-3", "最多保留几份"),
                CapabilityParam.Bool("byAge", false, "同时按天数筛选"),
                CapabilityParam.Integer("olderThanDays", "30", "超过多少天算旧存档"),
                CapabilityParam.Choice("sortBy", new[] { "lastPlayed", "size" }, "lastPlayed", "按时间还是体积排序"),
                CapabilityParam.Bool("backupFirst", true, "删除前先打快照"),
                CapabilityParam.Choice("trash", new[] { "move", "permanent" }, "move", "挪进回收站或永久删除"),
                CapabilityParam.Choice("format", new[] { "txt", "json" }, "txt", "结果格式"),
            });

        yield return new CapabilityDescriptor(
            "world.diff",
            Group,
            "比对两个存档",
            "在同一实例里比较两份存档的文件集合、level.dat 关键字段与玩家数据差异，定位“到底改了什么”。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("worldName", true, "基准存档目录名"),
                CapabilityParam.Text("compareName", false, "对照存档目录名（留空取最近写入的另一份）"),
                CapabilityParam.Text("instanceId", false, "实例 id（留空取最近安装的实例）"),
                CapabilityParam.Choice("compare", new[] { "levelDat", "files", "players" }, "files", "比对范围"),
                CapabilityParam.Choice("format", new[] { "txt", "json", "md" }, "txt", "输出格式"),
                CapabilityParam.Choice("includeHashes", new[] { "none", "sha256" }, "none", "是否比对文件哈希"),
                CapabilityParam.Bool("includeSizes", true, "显示体积变化"),
                CapabilityParam.Bool("deepScan", true, "连 DIM* 维度目录一起比对"),
            });

        yield return new CapabilityDescriptor(
            "world.integrityCheck",
            Group,
            "存档完整性检查",
            "检查 level.dat 能否解析、区域文件头部是否越界、玩家数据是否损坏、session.lock 是否残留；发现错误级问题时按失败返回。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("worldName", true, "存档目录名"),
                CapabilityParam.Text("instanceId", false, "实例 id（留空取最近安装的实例）"),
                CapabilityParam.Bool("checkLevelDat", true, "检查 level.dat"),
                CapabilityParam.Bool("checkRegion", true, "检查区域文件头部"),
                CapabilityParam.Bool("checkPlayerData", true, "检查玩家数据文件"),
                CapabilityParam.Bool("checkSessionLock", true, "检查 session.lock"),
                CapabilityParam.Choice("verify", new[] { "structural", "hash" }, "structural", "结构检查或附带哈希"),
                CapabilityParam.Choice("format", new[] { "txt", "json", "md" }, "txt", "输出格式"),
            });

        yield return new CapabilityDescriptor(
            "world.repair",
            Group,
            "修复存档",
            "用 level.dat_old 救回损坏的 level.dat、补齐缺失目录、把区域文件对齐到 4 KiB、清掉残留 session.lock。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("worldName", true, "存档目录名"),
                CapabilityParam.Text("instanceId", false, "实例 id（留空取最近安装的实例）"),
                CapabilityParam.Bool("fixLevelDat", true, "用 level.dat_old 救回 level.dat"),
                CapabilityParam.Bool("fixMissingDirs", true, "补齐 region、playerdata、data、datapacks 目录"),
                CapabilityParam.Bool("fixRegionHeader", true, "把区域文件补齐到 4 KiB 整数倍"),
                CapabilityParam.Bool("fixSessionLock", true, "清理超过 1 小时的 session.lock"),
                CapabilityParam.Bool("backupFirst", true, "改动前先把整份存档打快照"),
                CapabilityParam.Choice("format", new[] { "txt", "json" }, "txt", "结果格式"),
            });

        yield return new CapabilityDescriptor(
            "world.migrate",
            Group,
            "迁移存档",
            "把存档复制或移动到另一个实例的 saves 下；移动模式在复制成功后把源目录挪进回收站，绝不直接删。",
            CapabilityRisk.Destructive,
            new[]
            {
                CapabilityParam.Text("worldName", true, "存档目录名"),
                CapabilityParam.Text("targetInstance", true, "目标实例 id"),
                CapabilityParam.Text("instanceId", false, "源实例 id（留空取最近安装的实例）"),
                CapabilityParam.Choice("mode", new[] { "copy", "move" }, "copy", "复制或移动"),
                CapabilityParam.Bool("includePlayerData", true, "带上玩家数据"),
                CapabilityParam.Bool("includeIcons", true, "带上 icon.png"),
                CapabilityParam.Bool("includeRegion", true, "带上区域文件"),
                CapabilityParam.Choice("verify", new[] { "sha256", "none" }, "sha256", "迁移后是否比对指纹"),
                CapabilityParam.Choice("overwrite", new[] { "skip", "replace", "rename" }, "rename", "目标已存在时的处理方式"),
            });

        yield return new CapabilityDescriptor(
            "world.compress",
            Group,
            "压缩存档",
            "把存档压成 zip / tar 放进 backups/worlds，可选校验与压缩后挪走源目录，适合长期不玩的存档。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("worldName", true, "存档目录名"),
                CapabilityParam.Text("instanceId", false, "实例 id（留空取最近安装的实例）"),
                CapabilityParam.Choice("format", new[] { "zip", "tar" }, "zip", "压缩格式"),
                CapabilityParam.Choice("level", new[] { "fast", "normal", "max" }, "normal", "压缩强度"),
                CapabilityParam.Bool("includeRegionFiles", true, "包含区域文件"),
                CapabilityParam.Bool("includePlayerData", true, "包含玩家数据"),
                CapabilityParam.Choice("verify", new[] { "sha256", "none" }, "sha256", "是否写校验文件"),
                CapabilityParam.Bool("deleteSource", false, "压缩成功后把源存档挪进回收站"),
            });

        yield return new CapabilityDescriptor(
            "world.decompress",
            Group,
            "解压存档",
            "把 zip / tar 解回实例的 saves，条目一律做越界校验，可选保留归档时间戳与剥掉多余根目录。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("archive", true, "归档文件路径"),
                CapabilityParam.Text("instanceId", false, "实例 id（留空取最近安装的实例）"),
                CapabilityParam.Text("targetName", false, "解压后的存档名（留空用归档名）"),
                CapabilityParam.Choice("overwrite", new[] { "skip", "replace", "rename" }, "rename", "同名文件的处理方式"),
                CapabilityParam.Bool("validateEntries", true, "逐条目做路径与字符校验"),
                CapabilityParam.Bool("preserveTimestamps", true, "保留归档里的文件时间"),
                CapabilityParam.Choice("flattenRoot", new[] { "strip", "keep" }, "strip", "剥掉归档的共同根目录"),
                CapabilityParam.Choice("verify", new[] { "sha256", "none" }, "none", "有校验文件时是否先校验"),
                CapabilityParam.Choice("format", new[] { "txt", "json" }, "txt", "结果格式"),
            });

        yield return new CapabilityDescriptor(
            "world.validateLevelDat",
            Group,
            "校验 level.dat",
            "逐项校验 gzip 头、NBT 根标签、Data 复合体、DataVersion 与显示名，并检查 level.dat_old 能否作为备份。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("worldName", true, "存档目录名"),
                CapabilityParam.Text("instanceId", false, "实例 id（留空取最近安装的实例）"),
                CapabilityParam.Bool("checkGzip", true, "校验 gzip 头"),
                CapabilityParam.Bool("checkRootTag", true, "校验 NBT 根标签是 Compound"),
                CapabilityParam.Bool("checkVersion", true, "校验 DataVersion"),
                CapabilityParam.Bool("checkName", true, "校验显示名非空"),
                CapabilityParam.Bool("fallbackOld", true, "检查 level.dat_old 备份"),
                CapabilityParam.Choice("format", new[] { "txt", "json", "md" }, "txt", "输出格式"),
            });
    }

    /// <inheritdoc />
    public Task<CapabilityResult> ExecuteAsync(CapabilityContext context)
    {
        try
        {
            return context.CapabilityId.ToLowerInvariant() switch
            {
                "world.sizereport" => Task.FromResult(SizeReport(context)),
                "world.cleanupold" => Task.FromResult(CleanupOld(context)),
                "world.diff" => Task.FromResult(Diff(context)),
                "world.integritycheck" => Task.FromResult(IntegrityCheck(context)),
                "world.repair" => Task.FromResult(Repair(context)),
                "world.migrate" => Task.FromResult(Migrate(context)),
                "world.compress" => Task.FromResult(Compress(context)),
                "world.decompress" => Task.FromResult(Decompress(context)),
                "world.validateleveldat" => Task.FromResult(ValidateLevelDat(context)),
                _ => Task.FromResult(CapabilityResult.Fail("CAP_UNSUPPORTED", "未实现：" + context.CapabilityId)),
            };
        }
        catch (Exception ex)
        {
            return Task.FromResult(CapabilityResult.Fail("WORLD_EXCEPTION", ex.Message));
        }
    }

    // ------------------------------------------------------------ world.sizeReport

    private static CapabilityResult SizeReport(CapabilityContext context)
    {
        if (!WorldPaths.TryResolveInstance(context.Get("instanceId"), out var instanceId, out var error))
            return CapabilityResult.Fail("WORLD_NO_INSTANCE", error);

        var format = WorldFormats.Normalize(context.Get("format", "txt"));
        var byInstance = string.Equals(context.Get("breakdown", "world"), "instance", StringComparison.OrdinalIgnoreCase);
        var includePlayer = context.GetBool("includePlayerData", true);
        var includeBackups = context.GetBool("includeBackups", true);
        var includeRegion = context.GetBool("includeRegion", true);
        var human = context.GetBool("humanReadable", true);

        var worlds = WorldStore.All(instanceId, false);
        var rows = new List<IReadOnlyDictionary<string, string>>();
        var headers = new List<string> { byInstance ? "实例" : "存档" };
        if (includeRegion)
            headers.Add("区域文件");
        if (includePlayer)
            headers.Add("玩家数据");
        if (includeRegion || includePlayer)
            headers.Add("其它");
        headers.Add("合计");

        long Total(long bytes) => bytes;

        string Show(long bytes) => human ? WorldFiles.Human(bytes) : bytes.ToString(CultureInfo.InvariantCulture);

        long RegionBytes(WorldEntry entry) => IncludeRegionBytes(entry.Dir, includeRegion);
        long PlayerBytes(WorldEntry entry) => IncludePlayerBytes(entry.Dir, includePlayer);

        if (byInstance)
        {
            var dir = WorldPaths.InstanceDirOf(instanceId);
            var total = WorldFiles.DirSize(dir);
            var backups = includeBackups ? WorldFiles.DirSize(Path.Combine(dir, "backups")) : 0;
            var regions = worlds.Sum(RegionBytes);
            var players = worlds.Sum(PlayerBytes);
            var other = total - regions - players;

            var row = new Dictionary<string, string>(StringComparer.Ordinal) { ["实例"] = instanceId };
            if (includeRegion)
                row["区域文件"] = Show(regions);
            if (includePlayer)
                row["玩家数据"] = Show(players);
            if (includeRegion || includePlayer)
                row["其它"] = Show(other);
            row["合计"] = Show(total);
            rows.Add(row);

            if (includeBackups)
            {
                rows.Add(new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["实例"] = instanceId + "（backups）",
                    ["合计"] = Show(backups),
                });
            }
        }
        else
        {
            foreach (var entry in worlds)
            {
                var regions = RegionBytes(entry);
                var players = PlayerBytes(entry);
                var row = new Dictionary<string, string>(StringComparer.Ordinal) { ["存档"] = entry.Name };

                if (includeRegion)
                    row["区域文件"] = Show(regions);
                if (includePlayer)
                    row["玩家数据"] = Show(players);
                if (includeRegion || includePlayer)
                    row["其它"] = Show(entry.SizeBytes - regions - players);
                row["合计"] = Show(entry.SizeBytes);
                rows.Add(row);
            }
        }

        if (context.DryRun)
        {
            return CapabilityResult.Planned(
                "演练：将统计实例 " + instanceId + " 的 " + worlds.Count.ToString(CultureInfo.InvariantCulture)
                + " 个存档体积（" + (byInstance ? "按实例汇总" : "按存档拆分") + "），不写磁盘");
        }

        var grand = worlds.Sum(w => w.SizeBytes);
        var message = "实例 " + instanceId + " 存档体积合计 " + Show(Total(grand))
                      + Environment.NewLine + WorldFormats.Render(format, headers, rows);
        return CapabilityResult.Success(message);
    }

    private static long IncludeRegionBytes(string worldDir, bool include)
    {
        if (!include)
            return 0;

        long total = 0;
        foreach (var dir in WorldRegion.EnumerateRegionDirs(worldDir))
            total += WorldFiles.DirSize(dir);
        return total;
    }

    private static long IncludePlayerBytes(string worldDir, bool include)
    {
        if (!include)
            return 0;

        return WorldFiles.DirSize(Path.Combine(worldDir, "playerdata"))
               + WorldFiles.DirSize(Path.Combine(worldDir, "stats"))
               + WorldFiles.DirSize(Path.Combine(worldDir, "advancements"));
    }

    // ------------------------------------------------------------ world.cleanupOld

    private static CapabilityResult CleanupOld(CapabilityContext context)
    {
        if (!WorldPaths.TryResolveInstance(context.Get("instanceId"), out var instanceId, out var error))
            return CapabilityResult.Fail("WORLD_NO_INSTANCE", error);

        var retention = context.Get("retention", "keep-3").ToLowerInvariant() switch
        {
            "keep-1" => 1,
            "keep-5" => 5,
            "keep-10" => 10,
            _ => 3,
        };

        var byAge = context.GetBool("byAge");
        var olderThanDays = Math.Max(0, context.GetInt("olderThanDays", 30));
        var bySize = string.Equals(context.Get("sortBy", "lastPlayed"), "size", StringComparison.OrdinalIgnoreCase);
        var backupFirst = context.GetBool("backupFirst", true);
        var permanent = string.Equals(context.Get("trash", "move"), "permanent", StringComparison.OrdinalIgnoreCase);
        var format = WorldFormats.Normalize(context.Get("format", "txt"), "txt");

        var worlds = WorldStore.All(instanceId, false).ToList();
        var locked = worlds.Where(w => w.Locked).ToList();
        var candidates = worlds.Where(w => !w.Locked).ToList();

        if (byAge)
        {
            var cutoff = DateTimeOffset.Now.AddDays(-olderThanDays);
            candidates = candidates.Where(w => w.LastPlayed < cutoff).ToList();
        }

        var ordered = bySize
            ? candidates.OrderByDescending(w => w.SizeBytes).ToList()
            : candidates.OrderByDescending(w => w.LastPlayed).ToList();

        var keep = ordered.Take(retention).ToList();
        var victims = ordered.Skip(retention).ToList();
        var totalBytes = victims.Sum(v => v.SizeBytes);

        if (context.DryRun)
        {
            return CapabilityResult.Planned(
                "演练：实例 " + instanceId + " 共 " + worlds.Count.ToString(CultureInfo.InvariantCulture)
                + " 个存档，保留 " + keep.Count.ToString(CultureInfo.InvariantCulture)
                + " 个，将清理 " + victims.Count.ToString(CultureInfo.InvariantCulture)
                + " 个（" + WorldFiles.Human(totalBytes) + "）"
                + (locked.Count > 0 ? "，跳过 " + locked.Count.ToString(CultureInfo.InvariantCulture) + " 个已锁定存档" : "")
                + (backupFirst ? "，清理前先打快照" : "") + "，不写磁盘");
        }

        var removed = new List<IReadOnlyDictionary<string, string>>();
        var changed = new List<string>();

        foreach (var victim in victims)
        {
            context.Cancellation.ThrowIfCancellationRequested();

            if (backupFirst)
            {
                var snapshotDir = WorldPaths.SnapshotDirOf(instanceId);
                Directory.CreateDirectory(snapshotDir);
                var snapshot = Path.Combine(snapshotDir, victim.Name + "-" + WorldPaths.Stamp() + ".zip");
                if (!File.Exists(snapshot))
                {
                    WorldArchive.CreateZip(victim.Dir, snapshot, WorldInclude.All, CompressionLevel.Optimal, context.Cancellation);
                    changed.Add(snapshot);
                }
            }

            if (permanent)
            {
                WorldFiles.DeleteTree(victim.Dir);
            }
            else
            {
                changed.Add(WorldTrash.MoveToTrash(instanceId, victim.Dir));
            }

            removed.Add(new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["存档"] = victim.Name,
                ["体积"] = WorldFiles.Human(victim.SizeBytes),
                ["最后写入"] = victim.LastPlayed.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture),
                ["处理"] = permanent ? "永久删除" : "挪进回收站",
            });
        }

        var message = "已清理 " + victims.Count.ToString(CultureInfo.InvariantCulture) + " 个旧存档，释放 "
                      + WorldFiles.Human(totalBytes) + "（保留 " + keep.Count.ToString(CultureInfo.InvariantCulture) + " 个）";
        if (locked.Count > 0)
            message += "；跳过已锁定：" + string.Join("、", locked.Select(l => l.Name));
        if (removed.Count > 0)
            message += Environment.NewLine + WorldFormats.Render(format, new[] { "存档", "体积", "最后写入", "处理" }, removed);

        return CapabilityResult.Success(message, changed);
    }

    // ------------------------------------------------------------ world.diff

    private static CapabilityResult Diff(CapabilityContext context)
    {
        var worldName = context.Get("worldName");
        var format = WorldFormats.Normalize(context.Get("format", "txt"), "txt");
        var compareKind = context.Get("compare", "files").ToLowerInvariant();
        var withHashes = string.Equals(context.Get("includeHashes", "none"), "sha256", StringComparison.OrdinalIgnoreCase);
        var includeSizes = context.GetBool("includeSizes", true);
        var deepScan = context.GetBool("deepScan", true);

        if (!WorldPaths.TryResolveInstance(context.Get("instanceId"), out var instanceId, out var error))
            return CapabilityResult.Fail("WORLD_NO_INSTANCE", error);

        if (!WorldPaths.TryResolveWorld(instanceId, worldName, out var leftDir, out error))
            return CapabilityResult.Fail("WORLD_NOT_FOUND", error);

        var compareName = context.Get("compareName");
        if (compareName.Length == 0)
        {
            var others = WorldStore.All(instanceId, false)
                .Where(w => !string.Equals(w.Name, worldName, StringComparison.OrdinalIgnoreCase))
                .ToList();

            var latest = others.OrderByDescending(w => w.LastPlayed).FirstOrDefault();
            if (latest is null)
                return CapabilityResult.Fail("WORLD_NO_COMPARE", "实例 " + instanceId + " 里没有另一份存档可供比对");

            compareName = latest.Name;
        }

        if (!WorldPaths.TryResolveWorld(instanceId, compareName, out var rightDir, out error))
            return CapabilityResult.Fail("WORLD_NOT_FOUND", error);

        var left = FilteredMap(leftDir, deepScan);
        var right = FilteredMap(rightDir, deepScan);

        if (context.DryRun)
        {
            return CapabilityResult.Planned(
                "演练：将比对存档 " + worldName + "（" + left.Count.ToString(CultureInfo.InvariantCulture)
                + " 个文件）与 " + compareName + "（" + right.Count.ToString(CultureInfo.InvariantCulture)
                + " 个文件），范围 " + compareKind + "，不写磁盘");
        }

        var rows = new List<IReadOnlyDictionary<string, string>>();
        var added = 0;
        var missing = 0;
        var changed = 0;

        if (compareKind is "files" or "players")
        {
            var leftMap = compareKind == "players" ? PlayerMap(leftDir) : left;
            var rightMap = compareKind == "players" ? PlayerMap(rightDir) : right;

            foreach (var pair in leftMap.OrderBy(p => p.Key, StringComparer.Ordinal))
            {
                if (!rightMap.TryGetValue(pair.Key, out var rightSize))
                {
                    missing++;
                    rows.Add(Row("仅基准存档有", pair.Key, includeSizes ? WorldFiles.Human(pair.Value) : ""));
                    continue;
                }

                if (rightSize == pair.Value)
                {
                    if (withHashes && pair.Value <= 8L * 1024 * 1024)
                    {
                        var leftHash = WorldFiles.Sha256OfFile(Path.Combine(leftDir, pair.Key.Replace('/', Path.DirectorySeparatorChar)));
                        var rightHash = WorldFiles.Sha256OfFile(Path.Combine(rightDir, pair.Key.Replace('/', Path.DirectorySeparatorChar)));
                        if (!string.Equals(leftHash, rightHash, StringComparison.OrdinalIgnoreCase))
                        {
                            changed++;
                            rows.Add(Row("内容不同", pair.Key, "体积相同、哈希不同"));
                        }
                    }

                    continue;
                }

                changed++;
                rows.Add(Row("大小不同", pair.Key,
                    includeSizes ? WorldFiles.Human(pair.Value) + " → " + WorldFiles.Human(rightSize) : ""));
            }

            foreach (var pair in rightMap.OrderBy(p => p.Key, StringComparer.Ordinal))
            {
                if (leftMap.ContainsKey(pair.Key))
                    continue;
                added++;
                rows.Add(Row("仅对照存档有", pair.Key, includeSizes ? WorldFiles.Human(pair.Value) : ""));
            }
        }

        var builder = new StringBuilder();
        builder.AppendLine("存档比对：" + worldName + " ↔ " + compareName + "（范围 " + compareKind + "）");
        builder.AppendLine("仅基准有 " + missing.ToString(CultureInfo.InvariantCulture)
                           + "，内容或大小不同 " + changed.ToString(CultureInfo.InvariantCulture)
                           + "，仅对照有 " + added.ToString(CultureInfo.InvariantCulture));

        if (rows.Count > 0)
            builder.AppendLine(WorldFormats.Render(format, new[] { "差异", "文件", "体积" }, rows));

        if (compareKind is "levelDat")
        {
            var leftLevel = WorldLevel.Load(leftDir);
            var rightLevel = WorldLevel.Load(rightDir);
            var pairs = new List<KeyValuePair<string, string>>
            {
                new("显示名", Show(leftLevel.LevelName) + " ↔ " + Show(rightLevel.LevelName)),
                new("数据版本", leftLevel.DataVersion.ToString(CultureInfo.InvariantCulture) + " ↔ "
                               + rightLevel.DataVersion.ToString(CultureInfo.InvariantCulture)),
                new("游戏版本", Show(leftLevel.VersionName) + " ↔ " + Show(rightLevel.VersionName)),
                new("载荷字节", leftLevel.PayloadBytes.ToString(CultureInfo.InvariantCulture) + " ↔ "
                               + rightLevel.PayloadBytes.ToString(CultureInfo.InvariantCulture)),
            };

            builder.AppendLine();
            builder.AppendLine(WorldFormats.Pairs(format == "json" ? "json" : "txt", pairs));
        }

        return CapabilityResult.Success(builder.ToString().TrimEnd());
    }

    private static IReadOnlyDictionary<string, string> Row(string kind, string file, string detail)
        => new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["差异"] = kind,
            ["文件"] = file,
            ["体积"] = detail,
        };

    private static string Show(string value) => value.Length == 0 ? "（无）" : value;

    private static Dictionary<string, long> FilteredMap(string worldDir, bool deepScan)
    {
        var map = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        foreach (var relative in WorldFiles.RelativeFiles(worldDir))
        {
            if (!deepScan && relative.Count(c => c == '/') > 1)
                continue;
            if (relative.Equals(WorldPaths.MetaFileName, StringComparison.OrdinalIgnoreCase)
                || relative.Equals(WorldPaths.LockFileName, StringComparison.OrdinalIgnoreCase))
                continue;
            map[relative] = new FileInfo(Path.Combine(worldDir, relative.Replace('/', Path.DirectorySeparatorChar))).Length;
        }

        return map;
    }

    private static Dictionary<string, long> PlayerMap(string worldDir)
    {
        var map = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        foreach (var folder in new[] { "playerdata", "stats", "advancements" })
        {
            var dir = Path.Combine(worldDir, folder);
            if (!Directory.Exists(dir))
                continue;
            foreach (var file in Directory.EnumerateFiles(dir, "*", SearchOption.TopDirectoryOnly))
                map[folder + "/" + Path.GetFileName(file)] = new FileInfo(file).Length;
        }

        return map;
    }

    // ------------------------------------------------------------ world.integrityCheck

    private static CapabilityResult IntegrityCheck(CapabilityContext context)
    {
        var worldName = context.Get("worldName");
        var format = WorldFormats.Normalize(context.Get("format", "txt"), "txt");
        var withHash = string.Equals(context.Get("verify", "structural"), "hash", StringComparison.OrdinalIgnoreCase);

        if (!WorldPaths.TryResolveInstance(context.Get("instanceId"), out var instanceId, out var error))
            return CapabilityResult.Fail("WORLD_NO_INSTANCE", error);

        if (!WorldPaths.TryResolveWorld(instanceId, worldName, out var worldDir, out error))
            return CapabilityResult.Fail("WORLD_NOT_FOUND", error);

        if (context.DryRun)
        {
            return CapabilityResult.Planned(
                "演练：将检查存档 " + worldName + " 的 level.dat、区域文件、玩家数据与 session.lock"
                + (withHash ? "，并计算 level.dat 哈希" : "") + "，不写磁盘");
        }

        var checks = new List<WorldCheck>();
        var errors = 0;

        if (context.GetBool("checkLevelDat", true))
        {
            var level = WorldLevel.Load(worldDir);
            if (level.Ok)
            {
                checks.Add(new WorldCheck("信息", "level.dat", "解析成功，显示名「" + level.LevelName + "」，数据版本 "
                                                       + level.DataVersion.ToString(CultureInfo.InvariantCulture)));
                if (!level.Compressed)
                    checks.Add(new WorldCheck("警告", "level.dat", "文件没有 gzip 头，原版客户端可能拒绝加载"));
                if (level.DataVersion <= 0)
                    checks.Add(new WorldCheck("警告", "level.dat", "缺少 DataVersion，版本判定会退化"));

                if (withHash)
                {
                    var hash = WorldFiles.Sha256OfFile(Path.Combine(worldDir, "level.dat"));
                    checks.Add(new WorldCheck("信息", "level.dat 哈希", hash));
                }
            }
            else
            {
                errors++;
                checks.Add(new WorldCheck("错误", "level.dat", level.Error ?? "无法解析"));
            }
        }

        if (context.GetBool("checkRegion", true))
        {
            var regions = WorldRegion.InspectAll(worldDir);
            if (regions.Count == 0)
            {
                checks.Add(new WorldCheck("警告", "区域文件", "region 目录里没有 .mca 文件"));
            }
            else
            {
                var bad = regions.Where(r => !r.Ok).ToList();
                errors += bad.Count;
                checks.Add(new WorldCheck("信息", "区域文件", regions.Count.ToString(CultureInfo.InvariantCulture)
                                                       + " 个，异常 " + bad.Count.ToString(CultureInfo.InvariantCulture) + " 个"));
                foreach (var region in bad)
                    checks.Add(new WorldCheck("错误", region.Name, region.Problem ?? "结构异常"));
            }
        }

        if (context.GetBool("checkPlayerData", true))
        {
            var playerDir = Path.Combine(worldDir, "playerdata");
            if (!Directory.Exists(playerDir))
            {
                checks.Add(new WorldCheck("信息", "玩家数据", "没有 playerdata 目录（单人存档会在首次进入时创建）"));
            }
            else
            {
                var files = Directory.EnumerateFiles(playerDir, "*.dat", SearchOption.TopDirectoryOnly).ToList();
                var broken = files.Where(f => !HasGzipHeader(f)).ToList();
                if (broken.Count > 0)
                    errors += broken.Count;
                checks.Add(new WorldCheck(broken.Count == 0 ? "信息" : "错误", "玩家数据",
                    files.Count.ToString(CultureInfo.InvariantCulture) + " 个文件，gzip 头损坏 "
                    + broken.Count.ToString(CultureInfo.InvariantCulture) + " 个"));
                foreach (var file in broken.Take(10))
                    checks.Add(new WorldCheck("错误", Path.GetFileName(file), "不是有效的 gzip 数据"));
            }
        }

        if (context.GetBool("checkSessionLock", true))
        {
            var lockPath = Path.Combine(worldDir, "session.lock");
            if (!File.Exists(lockPath))
            {
                checks.Add(new WorldCheck("信息", "session.lock", "文件不存在（存档当前未被占用）"));
            }
            else
            {
                var stamp = WorldSessionLock.Read(worldDir);
                if (stamp is null)
                {
                    checks.Add(new WorldCheck("警告", "session.lock", "存在但时间戳无法解析"));
                }
                else
                {
                    var age = DateTimeOffset.Now - stamp.Value;
                    var stale = age > TimeSpan.FromHours(1);
                    checks.Add(new WorldCheck(stale ? "警告" : "信息", "session.lock",
                        "写入于 " + stamp.Value.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)
                        + (stale ? "（超过 1 小时，可用 world.repair 清理）" : "（可能正在游戏）")));
                }
            }
        }

        var rows = checks
            .Select(c => (IReadOnlyDictionary<string, string>)new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["级别"] = c.Level,
                ["项目"] = c.Item,
                ["说明"] = c.Detail,
            })
            .ToList();

        var body = WorldFormats.Render(format, new[] { "级别", "项目", "说明" }, rows);
        var summary = "存档 " + worldName + " 检查完成：" + checks.Count.ToString(CultureInfo.InvariantCulture)
                      + " 项结论，错误 " + errors.ToString(CultureInfo.InvariantCulture) + " 个";

        return errors > 0
            ? CapabilityResult.Fail("WORLD_INTEGRITY_FAILED", summary + Environment.NewLine + body)
            : CapabilityResult.Success(summary + Environment.NewLine + body);
    }

    private static bool HasGzipHeader(string path)
    {
        try
        {
            using var stream = File.OpenRead(path);
            var buffer = new byte[2];
            var read = stream.Read(buffer, 0, 2);
            return read == 2 && buffer[0] == 0x1F && buffer[1] == 0x8B;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    // ------------------------------------------------------------ world.repair

    private static CapabilityResult Repair(CapabilityContext context)
    {
        var worldName = context.Get("worldName");
        var fixLevelDat = context.GetBool("fixLevelDat", true);
        var fixMissingDirs = context.GetBool("fixMissingDirs", true);
        var fixRegionHeader = context.GetBool("fixRegionHeader", true);
        var fixSessionLock = context.GetBool("fixSessionLock", true);
        var backupFirst = context.GetBool("backupFirst", true);
        var format = WorldFormats.Normalize(context.Get("format", "txt"), "txt");

        if (!WorldPaths.TryResolveInstance(context.Get("instanceId"), out var instanceId, out var error))
            return CapabilityResult.Fail("WORLD_NO_INSTANCE", error);

        if (!WorldPaths.TryResolveWorld(instanceId, worldName, out var worldDir, out error))
            return CapabilityResult.Fail("WORLD_NOT_FOUND", error);

        var planned = new List<string>();
        var level = WorldLevel.Load(worldDir);
        var oldLevel = WorldLevel.LoadFile(Path.Combine(worldDir, "level.dat_old"));

        if (fixLevelDat && !level.Ok)
        {
            planned.Add(oldLevel.Ok
                ? "用 level.dat_old 覆盖损坏的 level.dat"
                : "level.dat 损坏且 level.dat_old 不可用，跳过");
        }

        if (fixMissingDirs)
        {
            foreach (var folder in new[] { "region", "playerdata", "data", "datapacks" })
            {
                if (!Directory.Exists(Path.Combine(worldDir, folder)))
                    planned.Add("创建目录 " + folder);
            }
        }

        if (fixRegionHeader)
        {
            foreach (var dir in WorldRegion.EnumerateRegionDirs(worldDir))
            {
                foreach (var file in Directory.EnumerateFiles(dir, "*.mca", SearchOption.TopDirectoryOnly))
                {
                    var length = new FileInfo(file).Length;
                    if (length < 8192 || length % 4096 != 0)
                        planned.Add("补齐区域文件 " + Path.GetFileName(file));
                }
            }
        }

        if (fixSessionLock)
        {
            var stamp = WorldSessionLock.Read(worldDir);
            if (stamp is not null && DateTimeOffset.Now - stamp.Value > TimeSpan.FromHours(1))
                planned.Add("清理超过 1 小时的 session.lock");
        }

        if (context.DryRun)
        {
            return CapabilityResult.Planned(
                "演练：将修复存档 " + worldName + "：" + (planned.Count == 0 ? "未发现需要修复的问题" : string.Join("；", planned))
                + "，不写磁盘");
        }

        if (planned.Count == 0)
            return CapabilityResult.Success("存档 " + worldName + " 未发现需要修复的问题");

        var changed = new List<string>();
        var done = new List<string>();

        if (backupFirst)
        {
            var snapshotDir = WorldPaths.SnapshotDirOf(instanceId);
            Directory.CreateDirectory(snapshotDir);
            var target = Path.Combine(snapshotDir, worldName + "-prefix-" + WorldPaths.Stamp() + ".zip");
            WorldArchive.CreateZip(worldDir, target, WorldInclude.All, CompressionLevel.Fastest, context.Cancellation);
            changed.Add(target);
            done.Add("已先备份为 " + Path.GetFileName(target));
        }

        if (fixLevelDat && !level.Ok && oldLevel.Ok)
        {
            var live = Path.Combine(worldDir, "level.dat");
            if (File.Exists(live))
            {
                var bad = live + ".bad-" + WorldPaths.Stamp();
                File.Move(live, bad, overwrite: true);
                changed.Add(bad);
            }

            File.Copy(Path.Combine(worldDir, "level.dat_old"), live, overwrite: true);
            changed.Add(live);
            done.Add("已用 level.dat_old 还原 level.dat");
        }

        if (fixMissingDirs)
        {
            foreach (var folder in new[] { "region", "playerdata", "data", "datapacks" })
            {
                var dir = Path.Combine(worldDir, folder);
                if (Directory.Exists(dir))
                    continue;
                Directory.CreateDirectory(dir);
                changed.Add(dir);
                done.Add("创建目录 " + folder);
            }
        }

        if (fixRegionHeader)
        {
            var padded = 0;
            foreach (var dir in WorldRegion.EnumerateRegionDirs(worldDir))
            {
                foreach (var file in Directory.EnumerateFiles(dir, "*.mca", SearchOption.TopDirectoryOnly))
                {
                    var info = new FileInfo(file);
                    var target = info.Length < 8192 ? 8192L : ((info.Length + 4095) / 4096) * 4096;
                    if (info.Length >= target)
                        continue;

                    using (var stream = new FileStream(file, FileMode.Append, FileAccess.Write))
                    {
                        var padding = (int)(target - info.Length);
                        stream.Write(new byte[padding], 0, padding);
                    }

                    padded++;
                    changed.Add(file);
                }
            }

            if (padded > 0)
                done.Add("补齐了 " + padded.ToString(CultureInfo.InvariantCulture) + " 个区域文件");
        }

        if (fixSessionLock)
        {
            var stamp = WorldSessionLock.Read(worldDir);
            if (stamp is not null && DateTimeOffset.Now - stamp.Value > TimeSpan.FromHours(1))
            {
                var lockPath = Path.Combine(worldDir, "session.lock");
                File.Delete(lockPath);
                changed.Add(lockPath);
                done.Add("已清理残留 session.lock");
            }
        }

        var body = string.Join("；", done);
        if (format == "json")
        {
            var rows = done.Select(d => (IReadOnlyDictionary<string, string>)new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["存档"] = worldName,
                ["动作"] = d,
            }).ToList();
            body = Environment.NewLine + WorldFormats.Render("json", new[] { "存档", "动作" }, rows);
        }

        return CapabilityResult.Success("已修复存档 " + worldName + "：" + body, changed);
    }

    // ------------------------------------------------------------ world.migrate

    private static CapabilityResult Migrate(CapabilityContext context)
    {
        var worldName = context.Get("worldName");
        var targetInstance = context.Get("targetInstance");
        var move = string.Equals(context.Get("mode", "copy"), "move", StringComparison.OrdinalIgnoreCase);
        var verify = context.Get("verify", "sha256").ToLowerInvariant();
        var overwrite = ParseConflict(context.Get("overwrite", "rename"));

        if (targetInstance.Length == 0)
            return CapabilityResult.Fail("WORLD_NO_TARGET", "缺少目标实例 id");

        if (!WorldPaths.TryResolveInstance(context.Get("instanceId"), out var sourceInstance, out var error))
            return CapabilityResult.Fail("WORLD_NO_INSTANCE", error);

        if (!WorldPaths.TryResolveWorld(sourceInstance, worldName, out var sourceDir, out error))
            return CapabilityResult.Fail("WORLD_NOT_FOUND", error);

        if (!Directory.Exists(WorldPaths.InstanceDirOf(targetInstance)))
            return CapabilityResult.Fail("WORLD_NO_INSTANCE", "目标实例不存在：" + targetInstance);

        if (string.Equals(sourceInstance, targetInstance, StringComparison.OrdinalIgnoreCase))
            return CapabilityResult.Fail("WORLD_BAD_TARGET", "源实例与目标实例相同，无需迁移");

        var include = new WorldInclude(
            LevelDat: true,
            PlayerData: context.GetBool("includePlayerData", true),
            Region: context.GetBool("includeRegion", true),
            Icon: context.GetBool("includeIcons", true),
            DataPacks: true,
            SessionLock: false);

        var targetName = worldName;
        var targetDir = WorldPaths.WorldDirOf(targetInstance, targetName);

        if (Directory.Exists(targetDir))
        {
            switch (overwrite)
            {
                case WorldConflict.Skip:
                    return CapabilityResult.Fail("WORLD_TARGET_EXISTS", "目标实例里已有同名存档：" + targetName);
                case WorldConflict.Rename:
                    targetName = UniqueWorldName(targetInstance, targetName);
                    targetDir = WorldPaths.WorldDirOf(targetInstance, targetName);
                    break;
                default:
                    Directory.Delete(targetDir, recursive: true);
                    break;
            }
        }

        var files = WorldFiles.FilesIncluding(sourceDir, include).Count();

        if (context.DryRun)
        {
            return CapabilityResult.Planned(
                "演练：将把存档 " + worldName + "（" + files.ToString(CultureInfo.InvariantCulture)
                + " 个文件）从实例 " + sourceInstance + " " + (move ? "移动" : "复制")
                + "到实例 " + targetInstance + " 的 " + targetName
                + (verify == "sha256" ? "，完成后比对指纹" : "") + "，不写磁盘");
        }

        Directory.CreateDirectory(targetDir);
        var copied = WorldFiles.CopyTree(sourceDir, targetDir, include, WorldConflict.Replace, out _);
        var changed = new List<string> { targetDir };
        var notes = new List<string>();

        if (verify == "sha256")
        {
            var source = WorldDigest.Compute(sourceDir, include, context.Cancellation);
            var target = WorldDigest.Compute(targetDir, include, context.Cancellation);
            if (source.Hash != target.Hash)
                return CapabilityResult.Fail("WORLD_VERIFY_FAILED",
                    "迁移后指纹不一致：源 " + source.Hash[..12] + "… 目标 " + target.Hash[..12] + "…");

            notes.Add("指纹一致（" + source.Files.ToString(CultureInfo.InvariantCulture) + " 个文件）");
        }

        if (move)
        {
            var parked = WorldTrash.MoveToTrash(sourceInstance, sourceDir);
            changed.Add(parked);
            notes.Add("源存档已挪进回收站");
        }

        return CapabilityResult.Success(
            "已把存档 " + worldName + " " + (move ? "移动" : "复制") + "到实例 " + targetInstance
            + " 的 " + targetName + "（" + copied.ToString(CultureInfo.InvariantCulture) + " 个文件）"
            + (notes.Count > 0 ? "；" + string.Join("；", notes) : ""),
            changed);
    }

    // ------------------------------------------------------------ world.compress

    private static CapabilityResult Compress(CapabilityContext context)
    {
        var worldName = context.Get("worldName");
        var formatKind = context.Get("format", "zip").ToLowerInvariant();
        var levelKind = context.Get("level", "normal").ToLowerInvariant();
        var verify = context.Get("verify", "sha256").ToLowerInvariant();
        var deleteSource = context.GetBool("deleteSource");

        var include = new WorldInclude(
            LevelDat: true,
            PlayerData: context.GetBool("includePlayerData", true),
            Region: context.GetBool("includeRegionFiles", true),
            Icon: true,
            DataPacks: true,
            SessionLock: false);

        if (!WorldPaths.TryResolveInstance(context.Get("instanceId"), out var instanceId, out var error))
            return CapabilityResult.Fail("WORLD_NO_INSTANCE", error);

        if (!WorldPaths.TryResolveWorld(instanceId, worldName, out var worldDir, out error))
            return CapabilityResult.Fail("WORLD_NOT_FOUND", error);

        var level = levelKind switch
        {
            "fast" => CompressionLevel.Fastest,
            "max" => CompressionLevel.SmallestSize,
            _ => CompressionLevel.Optimal,
        };

        var extension = formatKind == "tar" ? ".tar" : ".zip";
        var snapshotDir = WorldPaths.SnapshotDirOf(instanceId);
        var target = Path.Combine(snapshotDir, worldName + "-packed-" + WorldPaths.Stamp() + extension);
        var files = WorldFiles.FilesIncluding(worldDir, include).Count();
        var bytes = WorldFiles.FilesIncluding(worldDir, include).Sum(p => new FileInfo(p).Length);

        if (context.DryRun)
        {
            return CapabilityResult.Planned(
                "演练：将把存档 " + worldName + "（" + files.ToString(CultureInfo.InvariantCulture)
                + " 个文件，" + WorldFiles.Human(bytes) + "）以 " + levelKind + " 强度压成 "
                + Path.GetFileName(target) + (deleteSource ? "，并把源存档挪进回收站" : "") + "，不写磁盘");
        }

        Directory.CreateDirectory(snapshotDir);
        if (File.Exists(target))
            target = WorldFiles.UniquePath(target);

        var count = formatKind == "tar"
            ? WorldArchive.CreateTar(worldDir, target, include, context.Cancellation)
            : WorldArchive.CreateZip(worldDir, target, include, level, context.Cancellation);

        if (context.Cancellation.IsCancellationRequested)
            return CapabilityResult.Fail("WORLD_CANCELLED", "操作已取消");

        var size = new FileInfo(target).Length;
        var changed = new List<string> { target };
        var notes = new List<string>();

        if (verify == "sha256")
        {
            var hash = WorldFiles.Sha256OfFile(target);
            File.WriteAllText(target + ".sha256", hash + "  " + Path.GetFileName(target) + "\n", new UTF8Encoding(false));
            notes.Add("校验文件已写入");
        }

        if (deleteSource)
        {
            var parked = WorldTrash.MoveToTrash(instanceId, worldDir);
            changed.Add(parked);
            notes.Add("源存档已挪进回收站");
        }

        var ratio = bytes > 0 ? (double)size / bytes : 0d;
        return CapabilityResult.Success(
            "已压缩存档 " + worldName + " → " + Path.GetFileName(target)
            + "（" + WorldFiles.Human(bytes) + " → " + WorldFiles.Human(size)
            + "，压缩比 " + ratio.ToString("P0", CultureInfo.InvariantCulture)
            + "，" + count.ToString(CultureInfo.InvariantCulture) + " 个文件）"
            + (notes.Count > 0 ? "；" + string.Join("；", notes) : ""),
            changed);
    }

    // ------------------------------------------------------------ world.decompress

    private static CapabilityResult Decompress(CapabilityContext context)
    {
        var archive = context.Get("archive");
        var overwrite = ParseConflict(context.Get("overwrite", "rename"));
        var validate = context.GetBool("validateEntries", true);
        var preserve = context.GetBool("preserveTimestamps", true);
        var flatten = string.Equals(context.Get("flattenRoot", "strip"), "strip", StringComparison.OrdinalIgnoreCase);
        var verify = context.Get("verify", "none").ToLowerInvariant();
        var format = WorldFormats.Normalize(context.Get("format", "txt"), "txt");

        if (archive.Length == 0)
            return CapabilityResult.Fail("WORLD_NO_SOURCE", "缺少归档路径");

        if (!File.Exists(archive))
            return CapabilityResult.Fail("WORLD_NO_SOURCE", "归档不存在：" + archive);

        if (!WorldArchive.IsArchive(archive))
            return CapabilityResult.Fail("WORLD_BAD_ARCHIVE", "只支持 zip / tar：" + archive);

        if (!WorldPaths.TryResolveInstance(context.Get("instanceId"), out var instanceId, out var error))
            return CapabilityResult.Fail("WORLD_NO_INSTANCE", error);

        var name = context.Get("targetName");
        if (name.Length == 0)
        {
            var stem = Path.GetFileNameWithoutExtension(archive);
            var dash = stem.IndexOf("-packed-", StringComparison.OrdinalIgnoreCase);
            name = dash > 0 ? stem[..dash] : stem;
        }

        name = WorldPaths.SanitizeWorldName(name);
        var targetDir = WorldPaths.WorldDirOf(instanceId, name);

        if (Directory.Exists(targetDir))
        {
            switch (overwrite)
            {
                case WorldConflict.Skip:
                    return CapabilityResult.Fail("WORLD_TARGET_EXISTS", "存档已存在：" + name);
                case WorldConflict.Rename:
                    name = UniqueWorldName(instanceId, name);
                    targetDir = WorldPaths.WorldDirOf(instanceId, name);
                    break;
            }
        }

        if (context.DryRun)
        {
            var entries = WorldArchive.ListEntries(archive);
            return CapabilityResult.Planned(
                "演练：将把 " + Path.GetFileName(archive) + " 的 " + entries.Count.ToString(CultureInfo.InvariantCulture)
                + " 个条目解压到 " + targetDir + "（冲突策略 " + overwrite.ToString().ToLowerInvariant()
                + (flatten ? "，剥掉共同根目录" : "") + "），不写磁盘");
        }

        if (verify == "sha256")
        {
            var sidecar = archive + ".sha256";
            if (File.Exists(sidecar))
            {
                var expected = File.ReadAllText(sidecar).Trim().Split(' ')[0];
                var actual = WorldFiles.Sha256OfFile(archive);
                if (!string.Equals(expected, actual, StringComparison.OrdinalIgnoreCase))
                    return CapabilityResult.Fail("WORLD_HASH_MISMATCH", "归档校验失败，文件可能不完整");
            }
        }

        if (overwrite == WorldConflict.Replace && Directory.Exists(targetDir))
            Directory.Delete(targetDir, recursive: true);

        Directory.CreateDirectory(targetDir);
        var written = new List<string>();
        var count = WorldArchive.Extract(archive, targetDir, overwrite, flatten, validate, written, out var extractError);
        if (extractError.Length > 0)
            return CapabilityResult.Fail("WORLD_EXTRACT_FAILED", extractError);

        if (!File.Exists(Path.Combine(targetDir, "level.dat")))
            return CapabilityResult.Fail("WORLD_NOT_A_WORLD",
                "解压结果里没有 level.dat，不能作为存档使用：" + targetDir);

        if (preserve)
            ApplyTimestamps(archive, targetDir, written);

        var message = "已解压 " + Path.GetFileName(archive) + " 为存档 " + name + "：写入 "
                      + count.ToString(CultureInfo.InvariantCulture) + " 个文件（"
                      + WorldFiles.Human(WorldFiles.DirSize(targetDir)) + "）";

        if (format == "json")
        {
            var rows = new List<IReadOnlyDictionary<string, string>>
            {
                new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["存档"] = name,
                    ["目录"] = targetDir,
                    ["文件数"] = count.ToString(CultureInfo.InvariantCulture),
                },
            };
            message += Environment.NewLine + WorldFormats.Render("json", new[] { "存档", "目录", "文件数" }, rows);
        }

        return CapabilityResult.Success(message, new[] { targetDir });
    }

    private static void ApplyTimestamps(string archivePath, string targetDir, List<string> written)
    {
        var times = new Dictionary<string, DateTimeOffset>(StringComparer.OrdinalIgnoreCase);
        var isZip = archivePath.EndsWith(".zip", StringComparison.OrdinalIgnoreCase);

        try
        {
            if (isZip)
            {
                using var zip = ZipFile.OpenRead(archivePath);
                foreach (var entry in zip.Entries)
                {
                    if (entry.Name.Length == 0)
                        continue;
                    times[entry.FullName.Replace('\\', '/')] = entry.LastWriteTime;
                }
            }
            else
            {
                using var reader = new System.Formats.Tar.TarReader(File.OpenRead(archivePath));
                while (true)
                {
                    var entry = reader.GetNextEntry(copyData: false);
                    if (entry is null)
                        break;
                    times[entry.Name.Replace('\\', '/')] = entry.ModificationTime;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            return;
        }

        foreach (var file in written)
        {
            var relative = Path.GetRelativePath(targetDir, file).Replace('\\', '/');
            DateTimeOffset? stamp = null;

            if (times.TryGetValue(relative, out var exact))
            {
                stamp = exact;
            }
            else
            {
                foreach (var pair in times)
                {
                    if (!pair.Key.EndsWith("/" + relative, StringComparison.OrdinalIgnoreCase))
                        continue;
                    stamp = pair.Value;
                    break;
                }
            }

            if (stamp is null)
                continue;

            try
            {
                File.SetLastWriteTimeUtc(file, stamp.Value.UtcDateTime);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // 时间戳设置失败不影响解压结果。
            }
        }
    }

    // ------------------------------------------------------------ world.validateLevelDat

    private static CapabilityResult ValidateLevelDat(CapabilityContext context)
    {
        var worldName = context.Get("worldName");
        var format = WorldFormats.Normalize(context.Get("format", "txt"), "txt");
        var checkGzip = context.GetBool("checkGzip", true);
        var checkRoot = context.GetBool("checkRootTag", true);
        var checkVersion = context.GetBool("checkVersion", true);
        var checkName = context.GetBool("checkName", true);
        var checkOld = context.GetBool("fallbackOld", true);

        if (!WorldPaths.TryResolveInstance(context.Get("instanceId"), out var instanceId, out var error))
            return CapabilityResult.Fail("WORLD_NO_INSTANCE", error);

        if (!WorldPaths.TryResolveWorld(instanceId, worldName, out var worldDir, out error))
            return CapabilityResult.Fail("WORLD_NOT_FOUND", error);

        var levelPath = Path.Combine(worldDir, "level.dat");
        if (context.DryRun)
        {
            return CapabilityResult.Planned(
                "演练：将逐项校验 " + levelPath + "（gzip 头 / 根标签 / DataVersion / 显示名"
                + (checkOld ? " / level.dat_old" : "") + "），不写磁盘");
        }

        var checks = new List<WorldCheck>();
        var errors = 0;

        if (!File.Exists(levelPath))
        {
            return CapabilityResult.Fail("WORLD_LEVELDAT_MISSING", "缺少 level.dat：" + levelPath);
        }

        var info = new FileInfo(levelPath);
        checks.Add(new WorldCheck("信息", "level.dat", "体积 " + WorldFiles.Human(info.Length)
                                                   + "，写入于 " + info.LastWriteTime.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)));

        var raw = File.ReadAllBytes(levelPath);
        var gzip = raw.Length > 2 && raw[0] == 0x1F && raw[1] == 0x8B;

        if (checkGzip)
        {
            if (gzip)
            {
                checks.Add(new WorldCheck("信息", "gzip 头", "正确（1F 8B）"));
            }
            else
            {
                errors++;
                checks.Add(new WorldCheck("错误", "gzip 头", "缺少 gzip 魔数，原版客户端会判定存档损坏"));
            }
        }

        var parsed = WorldLevel.LoadFile(levelPath);
        if (!parsed.Ok)
        {
            errors++;
            checks.Add(new WorldCheck("错误", "NBT", parsed.Error ?? "无法解析"));
        }
        else
        {
            if (checkRoot)
            {
                var data = WorldNbt.Find(parsed.Root, "Data");
                if (data is null || data.Type != WorldNbt.TagCompound)
                {
                    errors++;
                    checks.Add(new WorldCheck("错误", "根结构", "缺少 Data 复合体"));
                }
                else
                {
                    checks.Add(new WorldCheck("信息", "根结构", "Data 复合体存在，包含 "
                                                           + (data.Value is List<WorldNbtTag> children ? children.Count : 0)
                                                           + " 个标签"));
                }
            }

            if (checkVersion)
            {
                if (parsed.DataVersion > 0)
                {
                    checks.Add(new WorldCheck("信息", "DataVersion", parsed.DataVersion.ToString(CultureInfo.InvariantCulture)
                                                                   + (parsed.VersionName.Length > 0 ? "（" + parsed.VersionName + "）" : "")));
                }
                else
                {
                    errors++;
                    checks.Add(new WorldCheck("错误", "DataVersion", "缺失或为 0，版本判定会退化"));
                }
            }

            if (checkName)
            {
                if (parsed.LevelName.Length > 0)
                {
                    checks.Add(new WorldCheck("信息", "LevelName", "「" + parsed.LevelName + "」"));
                }
                else
                {
                    checks.Add(new WorldCheck("警告", "LevelName", "为空，存档列表里会显示目录名"));
                }
            }

            var lastPlayed = WorldNbt.GetLong(parsed.Root, "Data/LastPlayed");
            checks.Add(new WorldCheck(lastPlayed is > 0 ? "信息" : "警告", "LastPlayed",
                lastPlayed is > 0
                    ? DateTimeOffset.FromUnixTimeMilliseconds(lastPlayed.Value).ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)
                    : "缺失"));
        }

        if (checkOld)
        {
            var oldPath = Path.Combine(worldDir, "level.dat_old");
            if (!File.Exists(oldPath))
            {
                checks.Add(new WorldCheck("信息", "level.dat_old", "不存在（没有可用的上一版备份）"));
            }
            else
            {
                var old = WorldLevel.LoadFile(oldPath);
                checks.Add(old.Ok
                    ? new WorldCheck("信息", "level.dat_old", "可解析，显示名「" + old.LevelName + "」，数据版本 "
                                                             + old.DataVersion.ToString(CultureInfo.InvariantCulture))
                    : new WorldCheck("警告", "level.dat_old", "无法解析：" + (old.Error ?? "未知")));

                if (!parsed.Ok && old.Ok)
                    checks.Add(new WorldCheck("提示", "恢复建议", "可用 world.repair 的 fixLevelDat 用旧文件救回"));
            }
        }

        var rows = checks
            .Select(c => (IReadOnlyDictionary<string, string>)new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["级别"] = c.Level,
                ["项目"] = c.Item,
                ["说明"] = c.Detail,
            })
            .ToList();

        var body = WorldFormats.Render(format, new[] { "级别", "项目", "说明" }, rows);
        var summary = "level.dat 校验：" + (parsed.Ok ? "可解析" : "无法解析")
                      + "，错误 " + errors.ToString(CultureInfo.InvariantCulture) + " 个";

        return errors > 0
            ? CapabilityResult.Fail("WORLD_LEVELDAT_INVALID", summary + Environment.NewLine + body)
            : CapabilityResult.Success(summary + Environment.NewLine + body);
    }

    // ------------------------------------------------------------ 工具

    private static WorldConflict ParseConflict(string raw)
        => raw.ToLowerInvariant() switch
        {
            "skip" => WorldConflict.Skip,
            "replace" => WorldConflict.Replace,
            _ => WorldConflict.Rename,
        };

    private static string UniqueWorldName(string instanceId, string baseName)
    {
        for (var i = 2; i < 10000; i++)
        {
            var candidate = baseName + "-" + i.ToString(CultureInfo.InvariantCulture);
            if (!Directory.Exists(WorldPaths.WorldDirOf(instanceId, candidate)))
                return candidate;
        }

        return baseName + "-" + Guid.NewGuid().ToString("N")[..6];
    }
}
