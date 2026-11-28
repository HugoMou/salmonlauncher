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
using SL.Core.Instances;

namespace SL.Core.Capabilities.Executors;

/// <summary>
/// 存档总览执行器：列存档、看单存档详情、按关键字检索、排序展示、跨实例汇总。
/// 全部是只读能力，DryRun 只做校验并返回计划。
/// </summary>
public sealed class WorldCapabilities : IExecutor
{
    /// <inheritdoc />
    public string Group => "worlds";

    /// <inheritdoc />
    public IEnumerable<CapabilityDescriptor> Describe()
    {
        yield return new CapabilityDescriptor(
            "world.list",
            Group,
            "列出存档",
            "读取实例 saves 目录，输出存档名、显示名、体积、最后写入时间；可选附带图标、锁定与区域文件统计。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id（留空取最近安装的实例）"),
                CapabilityParam.Choice("format", new[] { "txt", "json", "csv", "md" }, "txt", "输出格式"),
                CapabilityParam.Choice("sort", new[] { "recent", "name", "size" }, "recent", "排序依据"),
                CapabilityParam.Bool("includeStats", true, "统计区域文件与玩家文件数量"),
                CapabilityParam.Bool("includeIcon", true, "显示是否有 icon.png"),
                CapabilityParam.Bool("includeLock", true, "显示锁定状态"),
            });

        yield return new CapabilityDescriptor(
            "world.info",
            Group,
            "查看存档详情",
            "解析 level.dat 输出显示名、数据版本、游戏版本、体积、图标与玩家数据统计，full 深度会逐个检查区域文件。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("worldName", true, "存档目录名"),
                CapabilityParam.Text("instanceId", false, "实例 id（留空取最近安装的实例）"),
                CapabilityParam.Choice("format", new[] { "txt", "json", "md" }, "txt", "输出格式"),
                CapabilityParam.Choice("depth", new[] { "summary", "full" }, "summary", "摘要或完整检查"),
                CapabilityParam.Bool("includeLevelDat", true, "附带 level.dat 解析结果"),
                CapabilityParam.Bool("includePlayerData", true, "附带玩家数据统计"),
                CapabilityParam.Bool("includeRegionMap", true, "附带区域文件清单"),
                CapabilityParam.Bool("includeIcon", true, "附带图标信息"),
            });

        yield return new CapabilityDescriptor(
            "world.search",
            Group,
            "检索存档",
            "按存档名或 level.dat 里的显示名检索，支持包含/前缀/正则三种匹配方式。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("keyword", true, "检索关键字（正则模式下是正则表达式）"),
                CapabilityParam.Text("instanceId", false, "实例 id（留空取最近安装的实例）"),
                CapabilityParam.Choice("field", new[] { "name", "levelName", "both" }, "both", "在哪个字段上匹配"),
                CapabilityParam.Choice("matchMode", new[] { "contains", "prefix", "regex" }, "contains", "匹配方式"),
                CapabilityParam.Bool("caseSensitive", false, "区分大小写"),
                CapabilityParam.Choice("format", new[] { "txt", "json", "csv" }, "txt", "输出格式"),
                CapabilityParam.Bool("includeMeta", true, "附带标签与备注"),
            });

        yield return new CapabilityDescriptor(
            "world.sort",
            Group,
            "排序展示存档",
            "按最后写入时间、名称或体积排序，输出可直接贴进工单的清单。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id（留空取最近安装的实例）"),
                CapabilityParam.Choice("field", new[] { "lastPlayed", "name", "size" }, "lastPlayed", "排序字段"),
                CapabilityParam.Choice("order", new[] { "asc", "desc" }, "desc", "升序或降序"),
                CapabilityParam.Choice("format", new[] { "txt", "json", "csv", "md" }, "txt", "输出格式"),
                CapabilityParam.Bool("includeSize", true, "输出体积列"),
                CapabilityParam.Bool("includeLevelName", true, "输出显示名列"),
            });

        yield return new CapabilityDescriptor(
            "world.summary",
            Group,
            "存档汇总",
            "跨实例汇总存档数量、总体积、快照、标签与解析健康状况，用来一眼看出存档家底。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id（留空汇总全部实例）"),
                CapabilityParam.Choice("format", new[] { "txt", "json", "md" }, "txt", "输出格式"),
                CapabilityParam.Bool("includeInstances", true, "按实例分组明细"),
                CapabilityParam.Bool("includeBackups", true, "统计快照数量与体积"),
                CapabilityParam.Bool("includeTags", true, "统计标签分布"),
                CapabilityParam.Bool("includeIntegrity", true, "统计 level.dat 解析失败数"),
                CapabilityParam.Bool("includeSizes", true, "统计体积"),
            });
    }

    /// <inheritdoc />
    public Task<CapabilityResult> ExecuteAsync(CapabilityContext context)
    {
        try
        {
            return context.CapabilityId.ToLowerInvariant() switch
            {
                "world.list" => Task.FromResult(List(context)),
                "world.info" => Task.FromResult(Info(context)),
                "world.search" => Task.FromResult(Search(context)),
                "world.sort" => Task.FromResult(Sort(context)),
                "world.summary" => Task.FromResult(Summary(context)),
                _ => Task.FromResult(CapabilityResult.Fail("CAP_UNSUPPORTED", "未实现：" + context.CapabilityId)),
            };
        }
        catch (Exception ex)
        {
            return Task.FromResult(CapabilityResult.Fail("WORLD_EXCEPTION", ex.Message));
        }
    }

    // ------------------------------------------------------------ world.list

    private static CapabilityResult List(CapabilityContext context)
    {
        var stats = context.GetBool("includeStats", true);
        var includeIcon = context.GetBool("includeIcon", true);
        var includeLock = context.GetBool("includeLock", true);
        var sort = context.Get("sort", "recent").ToLowerInvariant();
        var format = WorldFormats.Normalize(context.Get("format", "txt"));

        if (!WorldPaths.TryResolveInstance(context.Get("instanceId"), out var instanceId, out var error))
            return CapabilityResult.Fail("WORLD_NO_INSTANCE", error);

        var entries = WorldStore.All(instanceId, stats);
        entries = sort switch
        {
            "name" => entries.OrderBy(e => e.Name, StringComparer.OrdinalIgnoreCase).ToList(),
            "size" => entries.OrderByDescending(e => e.SizeBytes).ToList(),
            _ => entries.OrderByDescending(e => e.LastPlayed).ToList(),
        };

        if (context.DryRun)
        {
            return CapabilityResult.Planned(
                "演练：将读取实例 " + instanceId + " 的 " + WorldPaths.SavesDirOf(instanceId)
                + "，按 " + sort + " 排序列出 " + entries.Count.ToString(CultureInfo.InvariantCulture) + " 个存档，不写磁盘");
        }

        var headers = new List<string> { "存档", "显示名", "大小", "最后写入" };
        if (includeIcon)
            headers.Add("图标");
        if (includeLock)
            headers.Add("锁定");
        if (stats)
        {
            headers.Add("区域文件");
            headers.Add("玩家文件");
        }

        var rows = new List<IReadOnlyDictionary<string, string>>();
        foreach (var entry in entries)
        {
            var row = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["存档"] = entry.Name,
                ["显示名"] = entry.LevelName.Length > 0 ? entry.LevelName : "（未解析）",
                ["大小"] = WorldFiles.Human(entry.SizeBytes),
                ["最后写入"] = entry.LastPlayed.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture),
            };

            if (includeIcon)
                row["图标"] = entry.HasIcon ? "有" : "无";
            if (includeLock)
                row["锁定"] = entry.Locked ? "是" : "否";
            if (stats)
            {
                row["区域文件"] = entry.RegionFiles.ToString(CultureInfo.InvariantCulture);
                row["玩家文件"] = entry.PlayerFiles.ToString(CultureInfo.InvariantCulture);
            }

            rows.Add(row);
        }

        var total = entries.Sum(e => e.SizeBytes);
        var message = "实例 " + instanceId + " 下共 " + entries.Count.ToString(CultureInfo.InvariantCulture)
                      + " 个存档，合计 " + WorldFiles.Human(total) + Environment.NewLine
                      + WorldFormats.Render(format, headers, rows);

        return CapabilityResult.Success(message);
    }

    // ------------------------------------------------------------ world.info

    private static CapabilityResult Info(CapabilityContext context)
    {
        var worldName = context.Get("worldName");
        var format = WorldFormats.Normalize(context.Get("format", "txt"));
        var full = string.Equals(context.Get("depth", "summary"), "full", StringComparison.OrdinalIgnoreCase);
        var includeLevelDat = context.GetBool("includeLevelDat", true);
        var includePlayerData = context.GetBool("includePlayerData", true);
        var includeRegion = context.GetBool("includeRegionMap", true);
        var includeIcon = context.GetBool("includeIcon", true);

        if (!WorldPaths.TryResolveInstance(context.Get("instanceId"), out var instanceId, out var error))
            return CapabilityResult.Fail("WORLD_NO_INSTANCE", error);

        if (!WorldPaths.TryResolveWorld(instanceId, worldName, out var worldDir, out error))
            return CapabilityResult.Fail("WORLD_NOT_FOUND", error);

        var level = WorldLevel.Load(worldDir);
        var meta = WorldMetaStore.Load(worldDir);
        var lockTime = WorldSessionLock.Read(worldDir);
        var files = WorldFiles.RelativeFiles(worldDir);

        if (context.DryRun)
        {
            return CapabilityResult.Planned(
                "演练：将读取 " + worldDir + "（" + files.Count.ToString(CultureInfo.InvariantCulture)
                + " 个文件，" + WorldFiles.Human(WorldFiles.DirSize(worldDir)) + "）并输出详情，不写磁盘");
        }

        var pairs = new List<KeyValuePair<string, string>>
        {
            new("存档目录", worldDir),
            new("实例", instanceId),
            new("体积", WorldFiles.Human(WorldFiles.DirSize(worldDir))),
            new("文件数", files.Count.ToString(CultureInfo.InvariantCulture)),
            new("标签", meta.Tags.Count == 0 ? "（无）" : string.Join("、", meta.Tags)),
            new("备注", meta.Note ?? "（无）"),
            new("启动器锁定", meta.Locked ? "是" : "否"),
        };

        if (includeLevelDat)
        {
            pairs.Add(new("level.dat", level.Ok ? "解析成功" : "解析失败：" + (level.Error ?? "未知")));
            if (level.Ok)
            {
                pairs.Add(new("显示名", level.LevelName));
                pairs.Add(new("数据版本", level.DataVersion.ToString(CultureInfo.InvariantCulture)));
                pairs.Add(new("游戏版本", level.VersionName.Length > 0 ? level.VersionName : "（未写入）"));
                pairs.Add(new("压缩方式", level.Compressed ? "gzip" : "未压缩"));
                pairs.Add(new("NBT 载荷", WorldFiles.Human(level.PayloadBytes)));
                var lastPlayed = WorldNbt.GetLong(level.Root, "Data/LastPlayed");
                if (lastPlayed is { } millis && millis > 0)
                    pairs.Add(new("游戏内最后游玩", DateTimeOffset.FromUnixTimeMilliseconds(millis).ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)));
            }
        }

        if (includeIcon)
        {
            var iconPath = Path.Combine(worldDir, "icon.png");
            pairs.Add(new("图标", File.Exists(iconPath)
                ? "icon.png（" + WorldFiles.Human(new FileInfo(iconPath).Length) + "）"
                : "（无）"));
        }

        if (includePlayerData)
        {
            var playerDir = Path.Combine(worldDir, "playerdata");
            var players = Directory.Exists(playerDir)
                ? Directory.EnumerateFiles(playerDir, "*.dat", SearchOption.TopDirectoryOnly).Count()
                : 0;
            var statsDir = Path.Combine(worldDir, "stats");
            var stats = Directory.Exists(statsDir)
                ? Directory.EnumerateFiles(statsDir, "*.json", SearchOption.TopDirectoryOnly).Count()
                : 0;
            pairs.Add(new("玩家数据", players.ToString(CultureInfo.InvariantCulture) + " 个 playerdata 文件 / "
                                     + stats.ToString(CultureInfo.InvariantCulture) + " 个 stats 文件"));
            pairs.Add(new("session.lock", lockTime is null
                ? (File.Exists(Path.Combine(worldDir, "session.lock")) ? "存在（时间戳无法解析）" : "（无）")
                : "存在，时间戳 " + lockTime.Value.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)));
        }

        var builder = new System.Text.StringBuilder();
        builder.AppendLine(WorldFormats.Pairs(format, pairs));

        if (includeRegion)
        {
            var regions = WorldRegion.InspectAll(worldDir);
            builder.AppendLine();
            builder.AppendLine("区域文件：" + regions.Count.ToString(CultureInfo.InvariantCulture) + " 个");

            if (regions.Count > 0)
            {
                var headers = full
                    ? new List<string> { "文件", "大小", "区块", "状态" }
                    : new List<string> { "文件", "区块" };
                var rows = new List<IReadOnlyDictionary<string, string>>();

                foreach (var region in regions)
                {
                    var row = new Dictionary<string, string>(StringComparer.Ordinal)
                    {
                        ["文件"] = region.Name,
                        ["区块"] = region.Chunks.ToString(CultureInfo.InvariantCulture),
                    };

                    if (full)
                    {
                        row["大小"] = WorldFiles.Human(region.SizeBytes);
                        row["状态"] = region.Ok ? "正常" : "异常：" + (region.Problem ?? "");
                    }

                    rows.Add(row);
                }

                builder.AppendLine(WorldFormats.Render(format == "json" ? "json" : full ? "txt" : "txt", headers, rows));
            }
        }

        return CapabilityResult.Success(builder.ToString().TrimEnd());
    }

    // ------------------------------------------------------------ world.search

    private static CapabilityResult Search(CapabilityContext context)
    {
        var keyword = context.Get("keyword");
        var field = context.Get("field", "both").ToLowerInvariant();
        var mode = context.Get("matchMode", "contains").ToLowerInvariant();
        var caseSensitive = context.GetBool("caseSensitive");
        var includeMeta = context.GetBool("includeMeta", true);
        var format = WorldFormats.Normalize(context.Get("format", "txt"));

        if (keyword.Length == 0)
            return CapabilityResult.Fail("WORLD_BAD_QUERY", "缺少检索关键字");

        if (!WorldPaths.TryResolveInstance(context.Get("instanceId"), out var instanceId, out var error))
            return CapabilityResult.Fail("WORLD_NO_INSTANCE", error);

        var comparison = caseSensitive ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        System.Text.RegularExpressions.Regex? regex = null;

        if (mode == "regex")
        {
            var options = caseSensitive
                ? System.Text.RegularExpressions.RegexOptions.None
                : System.Text.RegularExpressions.RegexOptions.IgnoreCase;
            try
            {
                regex = new System.Text.RegularExpressions.Regex(keyword, options, TimeSpan.FromSeconds(2));
            }
            catch (ArgumentException ex)
            {
                return CapabilityResult.Fail("WORLD_BAD_QUERY", "正则表达式非法：" + ex.Message);
            }
        }

        var all = WorldStore.All(instanceId, false);
        var hits = new List<WorldEntry>();

        foreach (var entry in all)
        {
            var candidates = new List<string>();
            if (field is "name" or "both")
                candidates.Add(entry.Name);
            if (field is "levelName" or "both")
                candidates.Add(entry.LevelName);

            var matched = candidates.Any(candidate => regex is not null
                ? regex.IsMatch(candidate)
                : mode == "prefix"
                    ? candidate.StartsWith(keyword, comparison)
                    : candidate.Contains(keyword, comparison));

            if (matched)
                hits.Add(entry);
        }

        if (context.DryRun)
        {
            return CapabilityResult.Planned(
                "演练：将在实例 " + instanceId + " 的 " + all.Count.ToString(CultureInfo.InvariantCulture)
                + " 个存档里匹配 " + mode + "「" + keyword + "」，命中 "
                + hits.Count.ToString(CultureInfo.InvariantCulture) + " 个，不写磁盘");
        }

        var headers = new List<string> { "存档", "显示名", "大小", "最后写入" };
        if (includeMeta)
        {
            headers.Add("标签");
            headers.Add("备注");
        }

        var rows = new List<IReadOnlyDictionary<string, string>>();
        foreach (var entry in hits)
        {
            var row = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["存档"] = entry.Name,
                ["显示名"] = entry.LevelName.Length > 0 ? entry.LevelName : "（未解析）",
                ["大小"] = WorldFiles.Human(entry.SizeBytes),
                ["最后写入"] = entry.LastPlayed.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture),
            };

            if (includeMeta)
            {
                row["标签"] = entry.Tags.Count == 0 ? "" : string.Join("/", entry.Tags);
                row["备注"] = entry.Note;
            }

            rows.Add(row);
        }

        var message = "在实例 " + instanceId + " 的 " + all.Count.ToString(CultureInfo.InvariantCulture)
                      + " 个存档中命中 " + hits.Count.ToString(CultureInfo.InvariantCulture) + " 个"
                      + (hits.Count > 0 ? Environment.NewLine + WorldFormats.Render(format, headers, rows) : "");
        return CapabilityResult.Success(message);
    }

    // ------------------------------------------------------------ world.sort

    private static CapabilityResult Sort(CapabilityContext context)
    {
        var field = context.Get("field", "lastPlayed").ToLowerInvariant();
        var descending = !string.Equals(context.Get("order", "desc"), "asc", StringComparison.OrdinalIgnoreCase);
        var includeSize = context.GetBool("includeSize", true);
        var includeLevelName = context.GetBool("includeLevelName", true);
        var format = WorldFormats.Normalize(context.Get("format", "txt"));

        if (!WorldPaths.TryResolveInstance(context.Get("instanceId"), out var instanceId, out var error))
            return CapabilityResult.Fail("WORLD_NO_INSTANCE", error);

        var entries = WorldStore.All(instanceId, false).ToList();
        var ordered = field switch
        {
            "name" => descending
                ? entries.OrderByDescending(e => e.Name, StringComparer.OrdinalIgnoreCase).ToList()
                : entries.OrderBy(e => e.Name, StringComparer.OrdinalIgnoreCase).ToList(),
            "size" => descending
                ? entries.OrderByDescending(e => e.SizeBytes).ToList()
                : entries.OrderBy(e => e.SizeBytes).ToList(),
            _ => descending
                ? entries.OrderByDescending(e => e.LastPlayed).ToList()
                : entries.OrderBy(e => e.LastPlayed).ToList(),
        };

        if (context.DryRun)
        {
            return CapabilityResult.Planned(
                "演练：将对实例 " + instanceId + " 的 " + ordered.Count.ToString(CultureInfo.InvariantCulture)
                + " 个存档按 " + field + (descending ? " 降序" : " 升序") + " 排列，不写磁盘");
        }

        var headers = new List<string> { "序号", "存档" };
        if (includeLevelName)
            headers.Add("显示名");
        if (includeSize)
            headers.Add("大小");
        headers.Add("最后写入");

        var rows = new List<IReadOnlyDictionary<string, string>>();
        for (var i = 0; i < ordered.Count; i++)
        {
            var entry = ordered[i];
            var row = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["序号"] = (i + 1).ToString(CultureInfo.InvariantCulture),
                ["存档"] = entry.Name,
                ["最后写入"] = entry.LastPlayed.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture),
            };

            if (includeLevelName)
                row["显示名"] = entry.LevelName.Length > 0 ? entry.LevelName : "（未解析）";
            if (includeSize)
                row["大小"] = WorldFiles.Human(entry.SizeBytes);

            rows.Add(row);
        }

        return CapabilityResult.Success(
            "实例 " + instanceId + " 按 " + field + (descending ? " 降序" : " 升序") + " 排列："
            + ordered.Count.ToString(CultureInfo.InvariantCulture) + " 个存档" + Environment.NewLine
            + WorldFormats.Render(format, headers, rows));
    }

    // ------------------------------------------------------------ world.summary

    private static CapabilityResult Summary(CapabilityContext context)
    {
        var includeInstances = context.GetBool("includeInstances", true);
        var includeBackups = context.GetBool("includeBackups", true);
        var includeTags = context.GetBool("includeTags", true);
        var includeIntegrity = context.GetBool("includeIntegrity", true);
        var includeSizes = context.GetBool("includeSizes", true);
        var format = WorldFormats.Normalize(context.Get("format", "txt"));

        var requested = context.Get("instanceId");
        List<string> instanceIds;

        if (requested.Length > 0)
        {
            if (!WorldPaths.TryResolveInstance(requested, out var single, out var singleError))
                return CapabilityResult.Fail("WORLD_NO_INSTANCE", singleError);
            instanceIds = new List<string> { single };
        }
        else
        {
            instanceIds = InstanceRegistry.List().Select(i => i.InstanceId).ToList();
            if (instanceIds.Count == 0 && WorldPaths.TryResolveInstance("", out var fallback, out _))
                instanceIds.Add(fallback);
        }

        if (instanceIds.Count == 0)
            return CapabilityResult.Fail("WORLD_NO_INSTANCE", "本机还没有已安装实例");

        var worlds = new List<WorldEntry>();
        foreach (var id in instanceIds)
            worlds.AddRange(WorldStore.All(id, false));

        var snapshotCount = 0;
        var snapshotBytes = 0L;

        foreach (var id in instanceIds)
        {
            var snapshotDir = WorldPaths.SnapshotDirOf(id);
            if (!Directory.Exists(snapshotDir))
                continue;

            foreach (var file in Directory.EnumerateFileSystemEntries(snapshotDir))
            {
                snapshotCount++;
                snapshotBytes += Directory.Exists(file)
                    ? WorldFiles.DirSize(file)
                    : new FileInfo(file).Length;
            }
        }

        if (context.DryRun)
        {
            return CapabilityResult.Planned(
                "演练：将汇总 " + instanceIds.Count.ToString(CultureInfo.InvariantCulture) + " 个实例、"
                + worlds.Count.ToString(CultureInfo.InvariantCulture) + " 个存档、"
                + snapshotCount.ToString(CultureInfo.InvariantCulture) + " 份快照，不写磁盘");
        }

        var totalBytes = worlds.Sum(w => w.SizeBytes);
        var broken = worlds.Count(w => !w.LevelDatOk);
        var tagGroups = worlds.SelectMany(w => w.Tags)
            .GroupBy(t => t, StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(g => g.Count())
            .ToList();

        var pairs = new List<KeyValuePair<string, string>>
        {
            new("实例数", instanceIds.Count.ToString(CultureInfo.InvariantCulture)),
            new("存档数", worlds.Count.ToString(CultureInfo.InvariantCulture)),
        };

        if (includeSizes)
        {
            pairs.Add(new("存档总体积", WorldFiles.Human(totalBytes)));
            if (worlds.Count > 0)
                pairs.Add(new("平均单个存档", WorldFiles.Human(totalBytes / worlds.Count)));
        }

        if (includeBackups)
        {
            pairs.Add(new("快照份数", snapshotCount.ToString(CultureInfo.InvariantCulture)));
            if (includeSizes)
                pairs.Add(new("快照总体积", WorldFiles.Human(snapshotBytes)));
        }

        if (includeIntegrity)
        {
            pairs.Add(new("level.dat 解析失败", broken.ToString(CultureInfo.InvariantCulture) + " 个"));
            pairs.Add(new("带 session.lock", worlds.Count(w => w.HasSessionLock).ToString(CultureInfo.InvariantCulture) + " 个"));
        }

        if (includeTags)
        {
            pairs.Add(new("已打标签的存档", worlds.Count(w => w.Tags.Count > 0).ToString(CultureInfo.InvariantCulture) + " 个"));
            pairs.Add(new("标签种类", tagGroups.Count.ToString(CultureInfo.InvariantCulture)));
            if (tagGroups.Count > 0)
                pairs.Add(new("标签分布", string.Join("、", tagGroups.Select(g => g.Key + "×" + g.Count().ToString(CultureInfo.InvariantCulture)))));
        }

        var builder = new System.Text.StringBuilder();
        builder.AppendLine(WorldFormats.Pairs(format, pairs));

        if (includeInstances && instanceIds.Count > 1)
        {
            builder.AppendLine();
            var headers = new List<string> { "实例", "存档数" };
            if (includeSizes)
                headers.Add("总体积");
            if (includeIntegrity)
                headers.Add("解析失败");

            var rows = new List<IReadOnlyDictionary<string, string>>();
            foreach (var id in instanceIds)
            {
                var own = worlds.Where(w => string.Equals(w.InstanceId, id, StringComparison.Ordinal)).ToList();
                var row = new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["实例"] = id,
                    ["存档数"] = own.Count.ToString(CultureInfo.InvariantCulture),
                };

                if (includeSizes)
                    row["总体积"] = WorldFiles.Human(own.Sum(w => w.SizeBytes));
                if (includeIntegrity)
                    row["解析失败"] = own.Count(w => !w.LevelDatOk).ToString(CultureInfo.InvariantCulture);

                rows.Add(row);
            }

            builder.AppendLine(WorldFormats.Render(format == "json" ? "json" : "txt", headers, rows));
        }

        return CapabilityResult.Success(builder.ToString().TrimEnd());
    }
}
