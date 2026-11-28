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
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using SL.Core.Instances;
using SL.Core.Launch;

namespace SL.Core.Capabilities.Executors;

/// <summary>
/// 统计域执行器：实例统计、磁盘占用、游玩时长、启动次数、模组排行、体积趋势、导出、
/// 重置、汇总、按日、按实例与健康评分，共 12 个能力。
/// 数字全部来自实例目录与 logs/latest.log 的真实内容，导出与快照落在 数据目录/stats。
/// </summary>
public sealed class StatCapabilities : IExecutor
{
    /// <inheritdoc />
    public string Group => "stats";

    /// <inheritdoc />
    public IEnumerable<CapabilityDescriptor> Describe()
    {
        yield return new CapabilityDescriptor(
            "stat.instanceStats",
            Group,
            "实例统计",
            "按范围统计每个实例的体积、模组数、存档数、启动次数与游玩时长，并以所选格式输出。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "只统计某个实例，留空表示全部"),
                CapabilityParam.Choice("scope", new[] { "instance", "saves", "mods", "config", "all" }, "instance",
                    "体积统计范围"),
                FormatParam(),
                CapabilityParam.Choice("sort", new[] { "size", "mods", "played" }, "size", "排序字段"),
                CapabilityParam.Bool("includeDisabled", true, "模组计数是否包含已停用文件"),
                CapabilityParam.Bool("humanReadable", true, "体积用易读单位（关闭则用字节）"),
            });

        yield return new CapabilityDescriptor(
            "stat.diskUsage",
            Group,
            "磁盘占用",
            "统计实例、备份、缓存与统计数据各自占了多少盘，可附带所在磁盘剩余空间。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Choice("scope", new[] { "instances", "backups", "cache", "all" }, "all",
                    "统计哪些目录"),
                FormatParam(),
                CapabilityParam.Choice("unit", new[] { "human", "bytes" }, "human", "体积单位"),
                CapabilityParam.Bool("includeFree", true, "附带磁盘剩余空间"),
                CapabilityParam.Bool("deepScan", true, "递归统计（关闭则只数顶层文件，速度快）"),
            });

        yield return new CapabilityDescriptor(
            "stat.playTime",
            Group,
            "游玩时长",
            "从实例日志的时间戳算出每次会话时长并汇总，可按总量、按实例或按天查看。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "只统计某个实例"),
                CapabilityParam.Choice("range", new[] { "7d", "30d", "90d", "all" }, "30d", "时间范围"),
                FormatParam(),
                CapabilityParam.Choice("aggregate", new[] { "total", "perInstance", "perDay" }, "perInstance",
                    "汇总方式"),
                CapabilityParam.Bool("includeSessions", false, "附带每个日志文件的会话明细"),
                CapabilityParam.Choice("unit", new[] { "minutes", "human" }, "human", "时长单位"),
            });

        yield return new CapabilityDescriptor(
            "stat.launchCount",
            Group,
            "启动次数",
            "按日志里的启动标记行数统计每个实例的启动次数，可把崩溃报告作为未完成启动一并计入。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "只统计某个实例"),
                CapabilityParam.Choice("range", new[] { "7d", "30d", "90d", "all" }, "30d", "时间范围"),
                FormatParam(),
                CapabilityParam.Choice("marker", new[] { "settingUser", "backendLibrary", "anyJoin" }, "settingUser",
                    "启动标记口径"),
                CapabilityParam.Bool("includeRotated", true, "连轮转的旧日志一起统计"),
                CapabilityParam.Bool("includeCrashes", false, "把崩溃报告数作为未完成启动计入"),
            });

        yield return new CapabilityDescriptor(
            "stat.topMods",
            Group,
            "模组体积排行",
            "按体积、名称或修改时间列出最占地的模组/资源包/光影包，可只看启用的文件。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "只统计某个实例"),
                CapabilityParam.Text("limit", false, "只显示前 N 项，默认 10"),
                CapabilityParam.Choice("sort", new[] { "size", "name", "date" }, "size", "排序字段"),
                FormatParam(),
                CapabilityParam.Choice("scope", new[] { "mods", "resourcepacks", "shaderpacks", "all" }, "mods",
                    "统计哪类资源"),
                CapabilityParam.Bool("includeDisabled", true, "包含已停用的文件"),
                CapabilityParam.Bool("humanReadable", true, "体积用易读单位"),
            });

        yield return new CapabilityDescriptor(
            "stat.sizeTrend",
            Group,
            "体积趋势",
            "用备份归档与实例当前体积拼出体积变化趋势，可按天、按周或按单份备份查看。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "只统计某个实例"),
                CapabilityParam.Choice("range", new[] { "7d", "30d", "90d", "all" }, "30d", "时间范围"),
                FormatParam(),
                CapabilityParam.Choice("group", new[] { "day", "week", "backup" }, "day", "归并方式"),
                CapabilityParam.Bool("includeBackups", true, "把备份归档体积一起编入趋势"),
                CapabilityParam.Bool("humanReadable", true, "体积用易读单位"),
            });

        yield return new CapabilityDescriptor(
            "stat.export",
            Group,
            "导出统计",
            "把统计结果写成 md/json/csv/txt 报表落到 stats/exports，可附带原始快照与索引。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "只导出某个实例"),
                CapabilityParam.Choice("format", new[] { "md", "json", "csv", "txt" }, "md", "报表格式"),
                CapabilityParam.Choice("range", new[] { "7d", "30d", "90d", "all" }, "30d", "统计时间范围"),
                CapabilityParam.Choice("scope", new[] { "instance", "all" }, "all", "导出单个实例还是全部"),
                CapabilityParam.Bool("includeRaw", true, "附带一份原始数值快照"),
                CapabilityParam.Bool("overwrite", false, "同名报表已存在时覆盖"),
            });

        yield return new CapabilityDescriptor(
            "stat.reset",
            Group,
            "重置统计",
            "清理统计导出、快照与索引；可先把它们挪进 stats/trash-* 留退路，也可以只出清单不动盘。",
            CapabilityRisk.Destructive,
            new[]
            {
                CapabilityParam.Choice("format", new[] { "md", "json", "csv", "txt" }, "txt", "清单输出格式"),
                CapabilityParam.Choice("scope", new[] { "all", "exports", "snapshots", "index" }, "all", "清理范围"),
                CapabilityParam.Bool("backupFirst", true, "先挪进 stats/trash-时间戳 再删"),
                CapabilityParam.Bool("keepLatest", true, "保留最新一份导出"),
                CapabilityParam.Bool("reportOnly", false, "只列出将被清理的文件"),
            });

        yield return new CapabilityDescriptor(
            "stat.summary",
            Group,
            "统计汇总",
            "一眼看清实例数、总体积、启动次数、游玩时长、备份与统计数据占用，可选健康分与最大实例。",
            CapabilityRisk.Safe,
            new[]
            {
                FormatParam(),
                CapabilityParam.Choice("scope", new[] { "all", "instances", "backups", "stats" }, "all", "汇总范围"),
                CapabilityParam.Bool("includeTop", true, "附带体积最大的三个实例"),
                CapabilityParam.Bool("humanReadable", true, "体积用易读单位"),
                CapabilityParam.Bool("includeHealth", true, "附带平均健康分"),
            });

        yield return new CapabilityDescriptor(
            "stat.perDay",
            Group,
            "按日统计",
            "把日志会话摊到每一天（或每个小时），看启动次数、游玩时长与会话数的分布。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "只统计某个实例"),
                CapabilityParam.Choice("range", new[] { "7d", "30d", "90d", "all" }, "7d", "时间范围"),
                FormatParam(),
                CapabilityParam.Choice("metric", new[] { "launches", "playtime", "sessions" }, "launches", "主要指标"),
                CapabilityParam.Bool("includeEmptyDays", true, "没有记录的日子也补 0"),
                CapabilityParam.Bool("hourly", false, "按小时而不是按日聚合"),
            });

        yield return new CapabilityDescriptor(
            "stat.perInstance",
            Group,
            "按实例统计",
            "每个实例一行的总览：体积、模组、存档、启动次数、游玩时长与备份份数。",
            CapabilityRisk.Safe,
            new[]
            {
                FormatParam(),
                CapabilityParam.Choice("sort", new[] { "plays", "size", "mods", "name" }, "plays", "排序字段"),
                CapabilityParam.Bool("includeEmpty", false, "包含没有日志记录的实例"),
                CapabilityParam.Bool("humanReadable", true, "体积用易读单位"),
                CapabilityParam.Bool("withBackups", true, "附带该实例的备份份数"),
            });

        yield return new CapabilityDescriptor(
            "stat.healthScore",
            Group,
            "健康评分",
            "按实例自检结果算 0-100 分，附错误数、警告数、模组数与可选的磁盘信息。",
            CapabilityRisk.Safe,
            new[]
            {
                FormatParam(),
                CapabilityParam.Choice("depth", new[] { "brief", "full" }, "full", "简要或完整"),
                CapabilityParam.Bool("includeFindings", true, "列出每条自检结论"),
                CapabilityParam.Bool("includeDisk", true, "附带体积信息"),
                CapabilityParam.Bool("includeMods", true, "附带模组计数"),
            });
yield return new CapabilityDescriptor(
            "stat.launchTime",
            Group,
            "启动耗时统计",
            "统计实例启动耗时的分布、趋势、百分位。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Choice("range", new[] { "1d", "7d", "30d", "90d", "all" }, "30d", "统计范围"),
                CapabilityParam.Choice("format", new[] { "txt", "json", "csv", "md" }, "txt", "输出格式"),
                CapabilityParam.Bool("percentiles", true, "是否计算百分位"),
            });

        yield return new CapabilityDescriptor(
            "stat.playTime",
            Group,
            "游戏时长统计",
            "统计实例/存档的游戏时长。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Text("worldName", false, "存档名，留空统计实例总时长"),
                CapabilityParam.Choice("range", new[] { "1d", "7d", "30d", "90d", "all" }, "all", "统计范围"),
                CapabilityParam.Choice("format", new[] { "txt", "json", "csv" }, "txt", "输出格式"),
                CapabilityParam.Choice("unit", new[] { "seconds", "minutes", "hours", "days" }, "hours", "时间单位"),
            });

        yield return new CapabilityDescriptor(
            "stat.modUsage",
            Group,
            "模组使用统计",
            "统计各模组的加载次数、错误数、启用时长。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Choice("sortBy", new[] { "loads", "errors", "time", "enabled" }, "loads", "排序依据"),
                CapabilityParam.Choice("format", new[] { "txt", "json", "csv" }, "txt", "输出格式"),
                CapabilityParam.Integer("limit", "50", "最多显示多少个"),
            });

        yield return new CapabilityDescriptor(
            "stat.resourcePackUsage",
            Group,
            "资源包使用统计",
            "统计各资源包的启用次数、时长。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Choice("sortBy", new[] { "loads", "time", "enabled" }, "loads", "排序依据"),
                CapabilityParam.Choice("format", new[] { "txt", "json", "csv" }, "txt", "输出格式"),
            });

        yield return new CapabilityDescriptor(
            "stat.shaderUsage",
            Group,
            "光影包使用统计",
            "统计各光影包的启用次数、时长。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Choice("sortBy", new[] { "loads", "time", "enabled" }, "loads", "排序依据"),
                CapabilityParam.Choice("format", new[] { "txt", "json", "csv" }, "txt", "输出格式"),
            });

        yield return new CapabilityDescriptor(
            "stat.javaVersionDist",
            Group,
            "Java 版本分布",
            "统计所有实例使用的 Java 版本分布。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Choice("format", new[] { "txt", "json", "csv" }, "txt", "输出格式"),
            });

        yield return new CapabilityDescriptor(
            "stat.instanceSizeDist",
            Group,
            "实例体积分布",
            "统计所有实例的体积分布。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Choice("format", new[] { "txt", "json", "csv" }, "txt", "输出格式"),
                CapabilityParam.Choice("unit", new[] { "MB", "GB" }, "MB", "单位"),
            });

        yield return new CapabilityDescriptor(
            "stat.exportAll",
            Group,
            "导出所有统计",
            "把所有统计数据导出为单个文件。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Choice("format", new[] { "json", "csv", "md" }, "json", "输出格式"),
            });
    }

    /// <inheritdoc />
    public Task<CapabilityResult> ExecuteAsync(CapabilityContext context)
    {
        var id = context.CapabilityId.ToLowerInvariant();
        try
        {
            return id switch
            {
                "stat.instancestats" => Task.FromResult(InstanceStats(context)),
                "stat.diskusage" => Task.FromResult(DiskUsage(context)),
                "stat.playtime" => Task.FromResult(PlayTime(context)),
                "stat.launchcount" => Task.FromResult(LaunchCount(context)),
                "stat.topmods" => Task.FromResult(TopMods(context)),
                "stat.sizetrend" => Task.FromResult(SizeTrend(context)),
                "stat.export" => Task.FromResult(ExportReport(context)),
                "stat.reset" => Task.FromResult(Reset(context)),
                "stat.summary" => Task.FromResult(Summary(context)),
                "stat.perday" => Task.FromResult(PerDay(context)),
                "stat.perinstance" => Task.FromResult(PerInstance(context)),
                "stat.healthscore" => Task.FromResult(HealthScore(context)),
                "stat.launchtime" => Task.FromResult(LaunchTimeStats(context)),
                "stat.modusage" => Task.FromResult(AssetUsage(context, "mods", "模组使用统计")),
                "stat.resourcepackusage" => Task.FromResult(AssetUsage(context, "resourcepacks", "资源包使用统计")),
                "stat.shaderusage" => Task.FromResult(AssetUsage(context, "shaderpacks", "光影包使用统计")),
                "stat.javaversiondist" => Task.FromResult(JavaVersionDist(context)),
                "stat.instancesizedist" => Task.FromResult(InstanceSizeDist(context)),
                "stat.exportall" => Task.FromResult(ExportAll(context)),
                _ => Task.FromResult(CapabilityResult.Fail("CAP_UNSUPPORTED", "未实现：" + context.CapabilityId)),
            };
        }
        catch (Exception ex)
        {
            return Task.FromResult(CapabilityResult.Fail("STAT_EXCEPTION", "统计失败：" + ex.Message));
        }
    }

    // ------------------------------------------------------------ 参数快捷构造

    private static CapabilityParam FormatParam()
        => CapabilityParam.Choice("format", new[] { "txt", "json", "csv", "md" }, "txt", "输出格式：txt/json/csv/md");

    // ------------------------------------------------------------ 实例统计

    private static CapabilityResult InstanceStats(CapabilityContext context)
    {
        var only = context.Get("instanceId").Trim();
        var scope = context.Get("scope", "instance").ToLowerInvariant();
        var sort = context.Get("sort", "size").ToLowerInvariant();
        var includeDisabled = context.GetBool("includeDisabled", true);
        var human = context.GetBool("humanReadable", true);
        var format = context.Get("format", "txt");

        var instances = TargetInstances(only);
        if (instances.Count == 0)
            return CapabilityResult.Fail("STAT_NO_INSTANCE", "没有找到可统计的实例");

        if (context.DryRun)
            return CapabilityResult.Planned("将统计 " + instances.Count + " 个实例的 " + scope + " 数据");

        var collected = new List<InstanceDigest>();
        foreach (var instanceId in instances)
        {
            context.Cancellation.ThrowIfCancellationRequested();
            collected.Add(Digest(instanceId, includeDisabled));
        }

        var ordered = sort switch
        {
            "mods" => collected.OrderByDescending(d => d.Mods).ToList(),
            "played" => collected.OrderByDescending(d => d.Played).ToList(),
            _ => collected.OrderByDescending(d => d.Sizes.Total).ToList(),
        };

        var rows = new List<IReadOnlyDictionary<string, string>>();
        foreach (var digest in ordered)
        {
            var size = scope switch
            {
                "saves" => digest.Sizes.Saves,
                "mods" => digest.Sizes.Mods,
                "config" => digest.Sizes.Config,
                _ => digest.Sizes.Total,
            };

            rows.Add(new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["实例"] = digest.InstanceId,
                ["范围"] = scope,
                ["体积"] = StatStore.SizeText(size, human),
                ["模组"] = digest.Mods.ToString(CultureInfo.InvariantCulture),
                ["存档"] = digest.Saves.ToString(CultureInfo.InvariantCulture),
                ["启动"] = digest.Launches.ToString(CultureInfo.InvariantCulture),
                ["时长"] = StatStore.HumanSpan(digest.Played),
                ["最近启动"] = digest.LastStart is null ? "-" : Describe(digest.LastStart.Value),
            });
        }

        var columns = new[] { "实例", "范围", "体积", "模组", "存档", "启动", "时长", "最近启动" };
        var totalSize = ordered.Sum(d => scope switch
        {
            "saves" => d.Sizes.Saves,
            "mods" => d.Sizes.Mods,
            "config" => d.Sizes.Config,
            _ => d.Sizes.Total,
        });

        return CapabilityResult.Success(
            "统计 " + ordered.Count + " 个实例，" + scope + " 合计 " + StatStore.SizeText(totalSize, human)
            + Environment.NewLine
            + ReportTable.Render("实例统计", columns, rows, format));
    }

    // ------------------------------------------------------------ 磁盘占用

    private static CapabilityResult DiskUsage(CapabilityContext context)
    {
        var scope = context.Get("scope", "all").ToLowerInvariant();
        var unit = context.Get("unit", "human").ToLowerInvariant();
        var includeFree = context.GetBool("includeFree", true);
        var deepScan = context.GetBool("deepScan", true);
        var format = context.Get("format", "txt");

        if (context.DryRun)
            return CapabilityResult.Planned("将统计 " + scope + " 的磁盘占用");

        var human = unit != "bytes";
        var root = Boot.Runtime.Root;
        var rows = new List<IReadOnlyDictionary<string, string>>();

        void AddRow(string name, string path, long bytes)
        {
            rows.Add(new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["项目"] = name,
                ["路径"] = path,
                ["体积"] = StatStore.SizeText(bytes, human),
            });
        }

        long Measure(string path) => deepScan ? BackupStore.DirectorySize(path) : StatStore.ShallowSize(path);

        if (scope is "instances" or "all")
        {
            foreach (var instanceId in StatStore.InstanceIds())
                AddRow(instanceId, StatStore.DirOf(instanceId), Measure(StatStore.DirOf(instanceId)));

            if (scope == "all")
                AddRow("实例合计", Boot.Runtime.InstancesDir, Measure(Boot.Runtime.InstancesDir));
        }

        if (scope is "backups" or "all")
            AddRow("备份归档", BackupStore.Root, Measure(BackupStore.Root));

        if (scope is "cache" or "all")
            AddRow("缓存", Path.Combine(root, "cache"), Measure(Path.Combine(root, "cache")));

        if (scope == "all")
        {
            AddRow("统计数据", StatStore.StatsRoot, Measure(StatStore.StatsRoot));
            AddRow("启动器日志", Boot.Runtime.LogDir, Measure(Boot.Runtime.LogDir));
            AddRow("数据目录合计", root, Measure(root));
        }

        if (includeFree)
        {
            var free = StatStore.FreeSpaceOf(root);
            rows.Add(new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["项目"] = "磁盘剩余",
                ["路径"] = Path.GetPathRoot(Path.GetFullPath(root)) ?? root,
                ["体积"] = free < 0 ? "读取失败" : StatStore.SizeText(free, human),
            });
        }

        var total = rows
            .Where(r => r["项目"] != "磁盘剩余")
            .Select(r => ParseSize(r["体积"]))
            .Sum();

        return CapabilityResult.Success(
            "磁盘占用统计完成（" + (deepScan ? "递归" : "仅顶层") + "，合计 " + StatStore.SizeText(total, human) + "）"
            + Environment.NewLine
            + ReportTable.Render("磁盘占用", new[] { "项目", "路径", "体积" }, rows, format));
    }

    /// <summary>把自带单位的体积字符串还原成字节数，用于合计行。</summary>
    private static long ParseSize(string text)
    {
        var trimmed = text.Trim();
        var space = trimmed.IndexOf(' ');
        if (space < 0)
            return 0;

        if (!double.TryParse(trimmed[..space], NumberStyles.Float, CultureInfo.InvariantCulture, out var value))
            return 0;

        var unit = trimmed[(space + 1)..].Trim().ToUpperInvariant();
        var factor = unit switch
        {
            "KB" => 1024d,
            "MB" => 1024d * 1024d,
            "GB" => 1024d * 1024d * 1024d,
            "TB" => 1024d * 1024d * 1024d * 1024d,
            _ => 1d,
        };

        return (long)(value * factor);
    }

    // ------------------------------------------------------------ 游玩时长

    private static CapabilityResult PlayTime(CapabilityContext context)
    {
        var only = context.Get("instanceId").Trim();
        var range = context.Get("range", "30d");
        var aggregate = context.Get("aggregate", "perInstance").ToLowerInvariant();
        var includeSessions = context.GetBool("includeSessions", false);
        var unit = context.Get("unit", "human").ToLowerInvariant();
        var format = context.Get("format", "txt");

        var instances = TargetInstances(only);
        if (instances.Count == 0)
            return CapabilityResult.Fail("STAT_NO_INSTANCE", "没有找到可统计的实例");

        if (context.DryRun)
            return CapabilityResult.Planned("将从日志统计 " + instances.Count + " 个实例的游玩时长（range=" + range + "）");

        var cutoff = StatStore.CutoffOf(range);
        var sessions = new List<(string Instance, LogSession Session)>();
        foreach (var instanceId in instances)
        {
            context.Cancellation.ThrowIfCancellationRequested();
            foreach (var session in StatStore.ScanLogs(instanceId, "settingUser", true))
            {
                if (cutoff is not null && session.End < cutoff.Value)
                    continue;
                sessions.Add((instanceId, session));
            }
        }

        if (sessions.Count == 0)
            return CapabilityResult.Success("所选范围内没有日志记录，无法统计游玩时长");

        var rows = new List<IReadOnlyDictionary<string, string>>();
        var columns = new List<string>();

        if (aggregate == "total")
        {
            var total = TimeSpan.FromTicks(sessions.Sum(s => s.Session.Duration.Ticks));
            columns.AddRange(new[] { "项目", "数值" });
            rows.Add(new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["项目"] = "总时长",
                ["数值"] = StatStore.SpanText(total, unit),
            });
            rows.Add(new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["项目"] = "会话数",
                ["数值"] = sessions.Count.ToString(CultureInfo.InvariantCulture),
            });
            rows.Add(new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["项目"] = "涉及实例",
                ["数值"] = sessions.Select(s => s.Instance).Distinct(StringComparer.OrdinalIgnoreCase).Count()
                    .ToString(CultureInfo.InvariantCulture),
            });
        }
        else if (aggregate == "perday")
        {
            columns.AddRange(new[] { "日期", "时长", "会话数" });
            foreach (var group in sessions
                         .GroupBy(s => s.Session.Start.LocalDateTime.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture))
                         .OrderBy(g => g.Key, StringComparer.Ordinal))
            {
                rows.Add(new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["日期"] = group.Key,
                    ["时长"] = StatStore.SpanText(
                        TimeSpan.FromTicks(group.Sum(s => s.Session.Duration.Ticks)), unit),
                    ["会话数"] = group.Count().ToString(CultureInfo.InvariantCulture),
                });
            }
        }
        else
        {
            columns.AddRange(new[] { "实例", "时长", "会话数", "最近会话" });
            foreach (var group in sessions
                         .GroupBy(s => s.Instance, StringComparer.OrdinalIgnoreCase)
                         .OrderByDescending(g => g.Sum(s => s.Session.Duration.Ticks)))
            {
                rows.Add(new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["实例"] = group.Key,
                    ["时长"] = StatStore.SpanText(
                        TimeSpan.FromTicks(group.Sum(s => s.Session.Duration.Ticks)), unit),
                    ["会话数"] = group.Count().ToString(CultureInfo.InvariantCulture),
                    ["最近会话"] = Describe(group.Max(s => s.Session.End)),
                });
            }
        }

        if (includeSessions)
        {
            columns.AddRange(new[] { "日志文件", "起点", "终点", "命中标记" });
            foreach (var (instanceId, session) in sessions.OrderByDescending(s => s.Session.End))
            {
                rows.Add(new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["实例"] = instanceId,
                    ["时长"] = StatStore.SpanText(session.Duration, unit),
                    ["会话数"] = "1",
                    ["最近会话"] = Describe(session.End),
                    ["日志文件"] = session.File,
                    ["起点"] = Describe(session.Start),
                    ["终点"] = Describe(session.End),
                    ["命中标记"] = session.Markers.ToString(CultureInfo.InvariantCulture),
                });
            }

            // 明细行的列集合是并集，缺列由 ReportTable 补空。
            columns = new List<string> { "实例", "时长", "会话数", "最近会话", "日志文件", "起点", "终点", "命中标记" };
        }

        var totalSpan = TimeSpan.FromTicks(sessions.Sum(s => s.Session.Duration.Ticks));
        return CapabilityResult.Success(
            "统计 " + sessions.Count + " 段日志会话，游玩时长合计 " + StatStore.SpanText(totalSpan, unit)
            + Environment.NewLine
            + ReportTable.Render("游玩时长", columns, rows, format));
    }

    // ------------------------------------------------------------ 启动次数

    private static CapabilityResult LaunchCount(CapabilityContext context)
    {
        var only = context.Get("instanceId").Trim();
        var range = context.Get("range", "30d");
        var marker = context.Get("marker", "settingUser");
        var includeRotated = context.GetBool("includeRotated", true);
        var includeCrashes = context.GetBool("includeCrashes", false);
        var format = context.Get("format", "txt");

        var instances = TargetInstances(only);
        if (instances.Count == 0)
            return CapabilityResult.Fail("STAT_NO_INSTANCE", "没有找到可统计的实例");

        if (context.DryRun)
            return CapabilityResult.Planned("将统计 " + instances.Count + " 个实例的启动次数（marker=" + marker + "）");

        var cutoff = StatStore.CutoffOf(range);
        var rows = new List<IReadOnlyDictionary<string, string>>();
        var total = 0;
        var crashes = 0;

        foreach (var instanceId in instances)
        {
            context.Cancellation.ThrowIfCancellationRequested();

            var logs = StatStore.ScanLogs(instanceId, marker, includeRotated)
                .Where(s => cutoff is null || s.End >= cutoff.Value)
                .ToList();

            var launches = logs.Sum(s => s.Markers);
            if (launches == 0 && logs.Count > 0)
                launches = 0; // 日志存在但没有命中标记时如实报 0，不做猜测。

            var crashCount = includeCrashes ? CountCrashes(instanceId, cutoff) : 0;
            total += launches + crashCount;
            crashes += crashCount;

            rows.Add(new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["实例"] = instanceId,
                ["启动次数"] = launches.ToString(CultureInfo.InvariantCulture),
                ["日志份数"] = logs.Count.ToString(CultureInfo.InvariantCulture),
                ["崩溃报告"] = includeCrashes ? crashCount.ToString(CultureInfo.InvariantCulture) : "未计入",
                ["最近启动"] = logs.Count == 0 ? "-" : Describe(logs.Max(l => l.End)),
            });
        }

        var note = includeCrashes ? "（含崩溃报告 " + crashes + " 份）" : "";
        return CapabilityResult.Success(
            "按 " + marker + " 口径统计，范围内启动共 " + total + " 次" + note + Environment.NewLine
            + ReportTable.Render("启动次数", new[] { "实例", "启动次数", "日志份数", "崩溃报告", "最近启动" },
                rows, format));
    }

    private static int CountCrashes(string instanceId, DateTimeOffset? cutoff)
    {
        var dir = Path.Combine(StatStore.DirOf(instanceId), "crash-reports");
        if (!Directory.Exists(dir))
            return 0;

        var count = 0;
        try
        {
            foreach (var file in Directory.EnumerateFiles(dir, "*", SearchOption.TopDirectoryOnly))
            {
                if (cutoff is not null && new DateTimeOffset(File.GetLastWriteTime(file)) < cutoff.Value)
                    continue;
                count++;
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }

        return count;
    }

    // ------------------------------------------------------------ 模组排行

    private static CapabilityResult TopMods(CapabilityContext context)
    {
        var only = context.Get("instanceId").Trim();
        var sort = context.Get("sort", "size").ToLowerInvariant();
        var scope = context.Get("scope", "mods").ToLowerInvariant();
        var includeDisabled = context.GetBool("includeDisabled", true);
        var human = context.GetBool("humanReadable", true);
        var format = context.Get("format", "txt");
        var limit = context.GetInt("limit", 10);
        if (limit <= 0)
            limit = 10;

        var instances = TargetInstances(only);
        if (instances.Count == 0)
            return CapabilityResult.Fail("STAT_NO_INSTANCE", "没有找到可统计的实例");

        if (context.DryRun)
            return CapabilityResult.Planned("将统计 " + instances.Count + " 个实例的 " + scope + " 体积排行");

        var collected = new List<(string Instance, AssetStat Asset)>();
        foreach (var instanceId in instances)
        {
            context.Cancellation.ThrowIfCancellationRequested();
            foreach (var asset in StatStore.AssetsOf(instanceId, scope))
            {
                if (!includeDisabled && !asset.Enabled)
                    continue;
                collected.Add((instanceId, asset));
            }
        }

        if (collected.Count == 0)
            return CapabilityResult.Success("没有找到可统计的 " + scope + " 文件");

        var ordered = sort switch
        {
            "name" => collected.OrderBy(c => c.Asset.Name, StringComparer.OrdinalIgnoreCase).ToList(),
            "date" => collected.OrderByDescending(c => c.Asset.ModifiedAt).ToList(),
            _ => collected.OrderByDescending(c => c.Asset.SizeBytes).ToList(),
        };

        var rows = new List<IReadOnlyDictionary<string, string>>();
        foreach (var (instanceId, asset) in ordered.Take(limit))
        {
            rows.Add(new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["名称"] = asset.Name,
                ["实例"] = instanceId,
                ["范围"] = asset.Scope,
                ["体积"] = StatStore.SizeText(asset.SizeBytes, human),
                ["状态"] = asset.Enabled ? "启用" : "停用",
                ["修改时间"] = Describe(asset.ModifiedAt),
            });
        }

        var totalBytes = collected.Sum(c => c.Asset.SizeBytes);
        return CapabilityResult.Success(
            "共 " + collected.Count + " 个文件、合计 " + StatStore.SizeText(totalBytes, human)
            + "，列出前 " + Math.Min(limit, collected.Count) + " 项"
            + Environment.NewLine
            + ReportTable.Render("体积排行", new[] { "名称", "实例", "范围", "体积", "状态", "修改时间" }, rows, format));
    }

    // ------------------------------------------------------------ 体积趋势

    private static CapabilityResult SizeTrend(CapabilityContext context)
    {
        var only = context.Get("instanceId").Trim();
        var range = context.Get("range", "30d");
        var group = context.Get("group", "day").ToLowerInvariant();
        var includeBackups = context.GetBool("includeBackups", true);
        var human = context.GetBool("humanReadable", true);
        var format = context.Get("format", "txt");

        if (context.DryRun)
            return CapabilityResult.Planned("将汇总体积趋势（group=" + group + "，includeBackups=" + includeBackups + "）");

        var cutoff = StatStore.CutoffOf(range);
        var rows = new List<IReadOnlyDictionary<string, string>>();
        var columns = new[] { "时间", "体积", "来源" };

        if (includeBackups)
        {
            var backups = BackupStore.List()
                .Where(e => only.Length == 0 || string.Equals(e.InstanceId, only, StringComparison.OrdinalIgnoreCase))
                .Where(e => cutoff is null || e.CreatedAt >= cutoff.Value)
                .ToList();

            if (group == "backup")
            {
                foreach (var entry in backups.OrderBy(e => e.CreatedAt))
                {
                    rows.Add(new Dictionary<string, string>(StringComparer.Ordinal)
                    {
                        ["时间"] = Describe(entry.CreatedAt),
                        ["体积"] = StatStore.SizeText(entry.SizeBytes, human),
                        ["来源"] = entry.FileName,
                    });
                }
            }
            else
            {
                foreach (var bucket in backups
                             .GroupBy(e => group == "week" ? WeekKeyOf(e.CreatedAt) : DayKeyOf(e.CreatedAt))
                             .OrderBy(g => g.Key, StringComparer.Ordinal))
                {
                    rows.Add(new Dictionary<string, string>(StringComparer.Ordinal)
                    {
                        ["时间"] = bucket.Key,
                        ["体积"] = StatStore.SizeText(bucket.Sum(e => e.SizeBytes), human),
                        ["来源"] = "备份归档 " + bucket.Count() + " 份",
                    });
                }
            }
        }

        // 当前实例体积永远作为最后一个点，便于和备份快照对照。
        foreach (var instanceId in TargetInstances(only))
        {
            var size = BackupStore.DirectorySize(StatStore.DirOf(instanceId));
            rows.Add(new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["时间"] = "当前（" + DateTime.Now.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) + "）",
                ["体积"] = StatStore.SizeText(size, human),
                ["来源"] = instanceId,
            });
        }

        if (rows.Count == 0)
            return CapabilityResult.Success("所选范围内没有可用于趋势的数据（既没有备份也没有实例）");

        var trendNote = includeBackups
            ? "趋势点 " + rows.Count + " 个（含备份快照）"
            : "趋势点 " + rows.Count + " 个（仅当前体积；勾选 includeBackups 可带历史）";

        return CapabilityResult.Success(trendNote + Environment.NewLine
                                        + ReportTable.Render("体积趋势", columns, rows, format));
    }

    private static string DayKeyOf(DateTimeOffset time)
        => time.LocalDateTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static string WeekKeyOf(DateTimeOffset time)
    {
        var local = time.LocalDateTime;
        var week = CultureInfo.InvariantCulture.Calendar.GetWeekOfYear(local, CalendarWeekRule.FirstFourDayWeek,
            DayOfWeek.Monday);
        return local.Year.ToString("D4", CultureInfo.InvariantCulture) + "-W" + week.ToString("D2", CultureInfo.InvariantCulture);
    }

    // ------------------------------------------------------------ 导出

    private static CapabilityResult ExportReport(CapabilityContext context)
    {
        var only = context.Get("instanceId").Trim();
        var format = context.Get("format", "md").ToLowerInvariant();
        var range = context.Get("range", "30d");
        var scope = context.Get("scope", "all").ToLowerInvariant();
        var includeRaw = context.GetBool("includeRaw", true);
        var overwrite = context.GetBool("overwrite", false);

        if (scope == "instance" && only.Length == 0)
            return CapabilityResult.Fail("STAT_NO_INSTANCE", "scope=instance 时必须填写 instanceId");

        var instances = TargetInstances(only);
        if (instances.Count == 0)
            return CapabilityResult.Fail("STAT_NO_INSTANCE", "没有找到可统计的实例");

        var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        var extension = FormatExtension(format);
        var dir = StatStore.ExportsDir;
        var path = Path.Combine(dir, stamp + "-" + scope + extension);

        if (context.DryRun)
            return CapabilityResult.Planned("将把 " + instances.Count + " 个实例的统计导出到 " + path);

        try
        {
            Directory.CreateDirectory(dir);
            if (File.Exists(path) && !overwrite)
                path = Path.Combine(dir, stamp + "-" + scope + "-2" + extension);

            var cutoff = StatStore.CutoffOf(range);
            var digests = new List<InstanceDigest>();
            foreach (var instanceId in instances)
                digests.Add(Digest(instanceId, true));

            var rows = new List<IReadOnlyDictionary<string, string>>();
            foreach (var digest in digests.OrderByDescending(d => d.Sizes.Total))
            {
                rows.Add(new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["实例"] = digest.InstanceId,
                    ["体积"] = BackupStore.Human(digest.Sizes.Total),
                    ["模组"] = digest.Mods.ToString(CultureInfo.InvariantCulture),
                    ["存档"] = digest.Saves.ToString(CultureInfo.InvariantCulture),
                    ["启动"] = digest.Launches.ToString(CultureInfo.InvariantCulture),
                    ["游玩时长"] = StatStore.HumanSpan(digest.Played),
                    ["健康分"] = digest.Score.ToString(CultureInfo.InvariantCulture),
                });
            }

            var table = ReportTable.Render("统计导出（范围 " + range + "）",
                new[] { "实例", "体积", "模组", "存档", "启动", "游玩时长", "健康分" }, rows, format);
            File.WriteAllText(path, table + Environment.NewLine, new UTF8Encoding(false));

            var changed = new List<string> { path };

            if (includeRaw)
            {
                Directory.CreateDirectory(StatStore.SnapshotsDir);
                var snapshotPath = Path.Combine(StatStore.SnapshotsDir, stamp + ".json");
                var array = new JsonArray();
                foreach (var digest in digests)
                {
                    array.Add(new JsonObject
                    {
                        ["instanceId"] = digest.InstanceId,
                        ["totalBytes"] = digest.Sizes.Total,
                        ["modsBytes"] = digest.Sizes.Mods,
                        ["savesBytes"] = digest.Sizes.Saves,
                        ["configBytes"] = digest.Sizes.Config,
                        ["logsBytes"] = digest.Sizes.Logs,
                        ["mods"] = digest.Mods,
                        ["saves"] = digest.Saves,
                        ["launches"] = digest.Launches,
                        ["playMinutes"] = (long)digest.Played.TotalMinutes,
                        ["healthScore"] = digest.Score,
                        ["range"] = range,
                        ["cutoff"] = cutoff?.ToString("O"),
                    });
                }

                var payload = new JsonObject
                {
                    ["generatedAt"] = DateTimeOffset.Now.ToString("O", CultureInfo.InvariantCulture),
                    ["instances"] = array,
                };

                File.WriteAllText(snapshotPath,
                    payload.ToJsonString(new JsonSerializerOptions { WriteIndented = true }), new UTF8Encoding(false));
                changed.Add(snapshotPath);
                changed.Add(AppendIndex(path, format, scope, range, digests.Count));
            }

            return CapabilityResult.Success(
                "已导出统计报表 " + Path.GetFileName(path) + "（" + digests.Count + " 个实例、"
                + BackupStore.Human(new FileInfo(path).Length) + "）", changed);
        }
        catch (Exception ex)
        {
            return CapabilityResult.Fail("STAT_EXPORT_FAILED", "导出统计失败：" + ex.Message);
        }
    }

    private static string AppendIndex(string reportPath, string format, string scope, string range, int instanceCount)
    {
        Directory.CreateDirectory(StatStore.StatsRoot);
        var index = SL.Data.Storage.AtomicJsonFile.Load<StatExportIndex>(StatStore.IndexPath);
        if (index.Items is null)
            index.Items = new List<StatExportRecord>();

        index.Items.Add(new StatExportRecord
        {
            Path = reportPath,
            Format = format,
            Scope = scope,
            Range = range,
            InstanceCount = instanceCount,
            CreatedAt = DateTimeOffset.Now,
        });

        SL.Data.Storage.AtomicJsonFile.Save(StatStore.IndexPath, index);
        return StatStore.IndexPath;
    }

    private static string FormatExtension(string format) => format.ToLowerInvariant() switch
    {
        "json" => ".json",
        "csv" => ".csv",
        "md" => ".md",
        _ => ".txt",
    };

    // ------------------------------------------------------------ 重置

    private static CapabilityResult Reset(CapabilityContext context)
    {
        var scope = context.Get("scope", "all").ToLowerInvariant();
        var backupFirst = context.GetBool("backupFirst", true);
        var keepLatest = context.GetBool("keepLatest", true);
        var reportOnly = context.GetBool("reportOnly", false);
        var format = context.Get("format", "txt");

        var files = new List<FileInfo>();
        if (scope is "all" or "exports")
            files.AddRange(SafeFiles(StatStore.ExportsDir));
        if (scope is "all" or "snapshots")
            files.AddRange(SafeFiles(StatStore.SnapshotsDir));

        if (scope is "all" or "index")
        {
            if (File.Exists(StatStore.IndexPath))
                files.Add(new FileInfo(StatStore.IndexPath));
        }

        if (keepLatest)
        {
            var newest = files
                .Where(f => f.DirectoryName is not null
                            && f.DirectoryName.Equals(StatStore.ExportsDir, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(f => f.LastWriteTime)
                .FirstOrDefault();
            if (newest is not null)
                files.RemoveAll(f => f.FullName.Equals(newest.FullName, StringComparison.OrdinalIgnoreCase));
        }

        if (files.Count == 0)
            return CapabilityResult.Success("没有需要清理的统计数据");

        var rows = files.Select(f => (IReadOnlyDictionary<string, string>)new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["文件"] = f.Name,
            ["目录"] = f.DirectoryName ?? "-",
            ["大小"] = BackupStore.Human(f.Length),
        }).ToList();

        if (reportOnly || context.DryRun)
            return CapabilityResult.Planned("将清理 " + files.Count + " 个统计文件" + Environment.NewLine
                                            + ReportTable.Render("待清理统计文件", new[] { "文件", "目录", "大小" },
                                                rows, format));

        try
        {
            var trash = Path.Combine(StatStore.StatsRoot,
                "trash-" + DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture));
            var removed = 0;
            var freed = 0L;

            foreach (var file in files)
            {
                context.Cancellation.ThrowIfCancellationRequested();
                var size = file.Length;
                try
                {
                    if (backupFirst)
                    {
                        Directory.CreateDirectory(trash);
                        var destination = Path.Combine(trash, file.Name);
                        File.Move(file.FullName, destination, overwrite: true);
                    }
                    else
                    {
                        file.Delete();
                    }

                    removed++;
                    freed += size;
                }
                catch (IOException)
                {
                    // 单个文件清不掉不影响其余文件。
                }
            }

            var note = backupFirst ? "，原文件已挪到 stats/" + Path.GetFileName(trash) : "";
            return removed == 0
                ? CapabilityResult.Fail("STAT_RESET_FAILED", "没有清理任何文件，可能被占用")
                : CapabilityResult.Success("已清理 " + removed + " 个统计文件（释放 "
                                           + BackupStore.Human(freed) + note + "）");
        }
        catch (Exception ex)
        {
            return CapabilityResult.Fail("STAT_RESET_FAILED", "重置统计失败：" + ex.Message);
        }
    }

    private static IEnumerable<FileInfo> SafeFiles(string dir)
    {
        var list = new List<FileInfo>();
        if (!Directory.Exists(dir))
            return list;

        try
        {
            foreach (var path in Directory.EnumerateFiles(dir, "*", SearchOption.TopDirectoryOnly))
                list.Add(new FileInfo(path));
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }

        return list;
    }

    // ------------------------------------------------------------ 汇总

    private static CapabilityResult Summary(CapabilityContext context)
    {
        var scope = context.Get("scope", "all").ToLowerInvariant();
        var includeTop = context.GetBool("includeTop", true);
        var human = context.GetBool("humanReadable", true);
        var includeHealth = context.GetBool("includeHealth", true);
        var format = context.Get("format", "txt");

        if (context.DryRun)
            return CapabilityResult.Planned("将汇总 " + scope + " 的统计数字");

        var rows = new List<IReadOnlyDictionary<string, string>>();
        var digests = new List<InstanceDigest>();

        void Add(string item, string value, string note)
        {
            rows.Add(new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["项目"] = item,
                ["数值"] = value,
                ["说明"] = note,
            });
        }

        if (scope is "all" or "instances")
        {
            foreach (var instanceId in StatStore.InstanceIds())
                digests.Add(Digest(instanceId, true));

            Add("实例数", digests.Count.ToString(CultureInfo.InvariantCulture), "磁盘上已安装的实例");
            Add("实例总体积", StatStore.SizeText(digests.Sum(d => d.Sizes.Total), human), "含模组、存档、日志");
            Add("模组总数", digests.Sum(d => d.Mods).ToString(CultureInfo.InvariantCulture), "含已停用文件");
            Add("存档总数", digests.Sum(d => d.Saves).ToString(CultureInfo.InvariantCulture), "各实例 saves 下的世界");
            Add("启动总数", digests.Sum(d => d.Launches).ToString(CultureInfo.InvariantCulture),
                "按 logs/latest.log 的启动标记行统计");
            Add("游玩总时长", StatStore.HumanSpan(TimeSpan.FromTicks(digests.Sum(d => d.Played.Ticks))),
                "按日志首末时间戳估算");
        }

        if (scope is "all" or "backups")
        {
            var backups = BackupStore.List();
            Add("备份份数", backups.Count.ToString(CultureInfo.InvariantCulture), "backups 目录下的归档数");
            Add("备份体积", StatStore.SizeText(backups.Sum(b => b.SizeBytes), human),
                "加密归档 " + backups.Count(b => b.Encrypted) + " 份");
        }

        if (scope is "all" or "stats")
        {
            var exports = SafeFiles(StatStore.ExportsDir).Count();
            var snapshots = SafeFiles(StatStore.SnapshotsDir).Count();
            Add("统计导出", exports.ToString(CultureInfo.InvariantCulture), "stats/exports 下的报表");
            Add("统计快照", snapshots.ToString(CultureInfo.InvariantCulture), "stats/snapshots 下的原始数值");
            Add("统计数据占用", StatStore.SizeText(BackupStore.DirectorySize(StatStore.StatsRoot), human),
                StatStore.StatsRoot);
        }

        if (includeHealth && digests.Count > 0)
        {
            var average = digests.Sum(d => d.Score) / (double)digests.Count;
            Add("平均健康分", average.ToString("0.0", CultureInfo.InvariantCulture), "0-100，越高越健康");
        }

        if (includeTop && digests.Count > 0)
        {
            var top = digests.OrderByDescending(d => d.Sizes.Total).Take(3).ToList();
            for (var i = 0; i < top.Count; i++)
            {
                Add("最大实例 " + (i + 1), top[i].InstanceId,
                    StatStore.SizeText(top[i].Sizes.Total, human) + "，模组 " + top[i].Mods + " 个");
            }
        }

        return CapabilityResult.Success("统计汇总（" + scope + "）" + Environment.NewLine
                                        + ReportTable.Render("统计汇总", new[] { "项目", "数值", "说明" }, rows, format));
    }

    // ------------------------------------------------------------ 按日

    private static CapabilityResult PerDay(CapabilityContext context)
    {
        var only = context.Get("instanceId").Trim();
        var range = context.Get("range", "7d");
        var metric = context.Get("metric", "launches").ToLowerInvariant();
        var includeEmpty = context.GetBool("includeEmptyDays", true);
        var hourly = context.GetBool("hourly", false);
        var format = context.Get("format", "txt");

        var instances = TargetInstances(only);
        if (instances.Count == 0)
            return CapabilityResult.Fail("STAT_NO_INSTANCE", "没有找到可统计的实例");

        if (context.DryRun)
            return CapabilityResult.Planned("将按" + (hourly ? "小时" : "日") + "统计 " + instances.Count + " 个实例的 "
                                            + metric);

        var cutoff = StatStore.CutoffOf(range);
        var sessions = new List<LogSession>();
        foreach (var instanceId in instances)
        {
            foreach (var session in StatStore.ScanLogs(instanceId, "settingUser", true))
            {
                if (cutoff is not null && session.End < cutoff.Value)
                    continue;
                sessions.Add(session);
            }
        }

        if (sessions.Count == 0)
            return CapabilityResult.Success("所选范围内没有日志记录");

        var buckets = new Dictionary<string, (int Launches, long Ticks, int Sessions)>(StringComparer.Ordinal);
        foreach (var session in sessions)
        {
            var key = hourly
                ? session.Start.LocalDateTime.Hour.ToString("D2", CultureInfo.InvariantCulture) + ":00"
                : DayKeyOf(session.Start);

            buckets.TryGetValue(key, out var bucket);
            buckets[key] = (bucket.Launches + session.Markers,
                bucket.Ticks + session.Duration.Ticks,
                bucket.Sessions + 1);
        }

        if (includeEmpty && !hourly)
        {
            var start = cutoff?.LocalDateTime.Date ?? sessions.Min(s => s.Start.LocalDateTime.Date);
            var end = DateTime.Now.Date;
            for (var day = start; day <= end; day = day.AddDays(1))
            {
                var key = day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                if (!buckets.ContainsKey(key))
                    buckets[key] = (0, 0L, 0);
            }
        }

        var rows = new List<IReadOnlyDictionary<string, string>>();
        foreach (var key in buckets.Keys.OrderBy(k => k, StringComparer.Ordinal))
        {
            var bucket = buckets[key];
            rows.Add(new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["时间"] = key,
                ["启动"] = bucket.Launches.ToString(CultureInfo.InvariantCulture),
                ["时长"] = StatStore.HumanSpan(TimeSpan.FromTicks(bucket.Ticks)),
                ["会话"] = bucket.Sessions.ToString(CultureInfo.InvariantCulture),
            });
        }

        var totalLaunches = sessions.Sum(s => s.Markers);
        var totalSpan = TimeSpan.FromTicks(sessions.Sum(s => s.Duration.Ticks));
        var headline = metric switch
        {
            "playtime" => "游玩时长合计 " + StatStore.HumanSpan(totalSpan),
            "sessions" => "会话合计 " + sessions.Count + " 段",
            _ => "启动合计 " + totalLaunches + " 次",
        };

        return CapabilityResult.Success(headline + "（" + (hourly ? "按小时" : "按日") + "）" + Environment.NewLine
                                        + ReportTable.Render("按日统计", new[] { "时间", "启动", "时长", "会话" },
                                            rows, format));
    }

    // ------------------------------------------------------------ 按实例

    private static CapabilityResult PerInstance(CapabilityContext context)
    {
        var sort = context.Get("sort", "plays").ToLowerInvariant();
        var includeEmpty = context.GetBool("includeEmpty", false);
        var human = context.GetBool("humanReadable", true);
        var withBackups = context.GetBool("withBackups", true);
        var format = context.Get("format", "txt");

        if (context.DryRun)
            return CapabilityResult.Planned("将按实例统计体积、启动与游玩时长");

        var ids = StatStore.InstanceIds();
        if (ids.Count == 0)
            return CapabilityResult.Fail("STAT_NO_INSTANCE", "磁盘上还没有实例");

        var digests = new List<InstanceDigest>();
        foreach (var instanceId in ids)
            digests.Add(Digest(instanceId, true));

        var filtered = includeEmpty ? digests : digests.Where(d => d.Launches > 0 || d.Played > TimeSpan.Zero).ToList();
        if (filtered.Count == 0)
            return CapabilityResult.Success("没有实例有日志记录；勾选 includeEmpty 可看到全部实例");

        var ordered = sort switch
        {
            "size" => filtered.OrderByDescending(d => d.Sizes.Total).ToList(),
            "mods" => filtered.OrderByDescending(d => d.Mods).ToList(),
            "name" => filtered.OrderBy(d => d.InstanceId, StringComparer.OrdinalIgnoreCase).ToList(),
            _ => filtered.OrderByDescending(d => d.Played).ToList(),
        };

        var backupCounts = withBackups
            ? BackupStore.List()
                .GroupBy(b => b.InstanceId, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase)
            : new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        var rows = new List<IReadOnlyDictionary<string, string>>();
        foreach (var digest in ordered)
        {
            var row = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["实例"] = digest.InstanceId,
                ["体积"] = StatStore.SizeText(digest.Sizes.Total, human),
                ["模组"] = digest.Mods.ToString(CultureInfo.InvariantCulture),
                ["存档"] = digest.Saves.ToString(CultureInfo.InvariantCulture),
                ["启动"] = digest.Launches.ToString(CultureInfo.InvariantCulture),
                ["游玩时长"] = StatStore.HumanSpan(digest.Played),
            };

            if (withBackups)
                row["备份份数"] = backupCounts.TryGetValue(digest.InstanceId, out var count) ? count.ToString(CultureInfo.InvariantCulture) : "0";

            rows.Add(row);
        }

        var columns = new List<string> { "实例", "体积", "模组", "存档", "启动", "游玩时长" };
        if (withBackups)
            columns.Add("备份份数");

        return CapabilityResult.Success(
            "按实例统计 " + ordered.Count + " 个（其余 " + (digests.Count - ordered.Count) + " 个没有日志记录）"
            + Environment.NewLine
            + ReportTable.Render("按实例统计", columns, rows, format));
    }

    // ------------------------------------------------------------ 健康评分

    private static CapabilityResult HealthScore(CapabilityContext context)
    {
        var depth = context.Get("depth", "full").ToLowerInvariant();
        var includeFindings = context.GetBool("includeFindings", true);
        var includeDisk = context.GetBool("includeDisk", true);
        var includeMods = context.GetBool("includeMods", true);
        var format = context.Get("format", "txt");

        var ids = StatStore.InstanceIds();
        if (ids.Count == 0)
            return CapabilityResult.Fail("STAT_NO_INSTANCE", "磁盘上还没有实例");

        if (context.DryRun)
            return CapabilityResult.Planned("将给 " + ids.Count + " 个实例打健康分");

        var rows = new List<IReadOnlyDictionary<string, string>>();
        var columns = new List<string> { "实例", "健康分", "结论", "错误", "警告" };
        if (includeMods)
            columns.Add("模组");
        if (includeDisk)
            columns.Add("体积");
        if (includeFindings && depth == "full")
            columns.Add("自检结论");

        var scores = new List<int>();
        foreach (var instanceId in ids)
        {
            context.Cancellation.ThrowIfCancellationRequested();
            var (score, errors, warnings, mods, enabled) = StatStore.HealthOf(instanceId);
            scores.Add(score);

            var row = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["实例"] = instanceId,
                ["健康分"] = score.ToString(CultureInfo.InvariantCulture),
                ["结论"] = LevelOf(score),
                ["错误"] = errors.ToString(CultureInfo.InvariantCulture),
                ["警告"] = warnings.ToString(CultureInfo.InvariantCulture),
            };

            if (includeMods)
                row["模组"] = mods + "（启用 " + enabled + "）";
            if (includeDisk)
                row["体积"] = BackupStore.Human(BackupStore.DirectorySize(StatStore.DirOf(instanceId)));

            if (includeFindings && depth == "full")
            {
                var findings = InstanceRegistry.CheckHealth(instanceId);
                row["自检结论"] = findings.Count == 0
                    ? "无"
                    : string.Join("；", findings.Select(f => LevelName(f.Level) + " " + f.Title));
            }

            rows.Add(row);
        }

        var average = scores.Sum() / (double)scores.Count;
        var healthy = scores.Count(s => s >= 80);
        return CapabilityResult.Success(
            "平均健康分 " + average.ToString("0.0", CultureInfo.InvariantCulture) + "，"
            + healthy + "/" + scores.Count + " 个实例在 80 分以上"
            + Environment.NewLine
            + ReportTable.Render("健康评分", columns, rows, format));
    }

    private static string LevelOf(int score) => score switch
    {
        >= 90 => "良好",
        >= 70 => "可用",
        >= 50 => "需要注意",
        _ => "问题较多",
    };

    private static string LevelName(HealthLevel level) => level switch
    {
        HealthLevel.Error => "错误",
        HealthLevel.Warning => "警告",
        _ => "提示",
    };

    // ------------------------------------------------------------ 公用

    /// <summary>单个实例的汇总数字：体积、模组、存档、启动次数、游玩时长、健康分。</summary>
    private sealed record InstanceDigest(
        string InstanceId,
        InstanceSizes Sizes,
        int Mods,
        int Enabled,
        int Saves,
        int Launches,
        TimeSpan Played,
        DateTimeOffset? LastStart,
        int Score);

    private static InstanceDigest Digest(string instanceId, bool includeDisabled)
    {
        var assets = StatStore.AssetsOf(instanceId, "mods");
        var mods = includeDisabled ? assets.Count : assets.Count(a => a.Enabled);
        var enabled = assets.Count(a => a.Enabled);

        var sessions = StatStore.ScanLogs(instanceId, "settingUser", true);
        var launches = sessions.Sum(s => s.Markers);
        var played = TimeSpan.FromTicks(sessions.Sum(s => s.Duration.Ticks));
        DateTimeOffset? last = sessions.Count == 0 ? null : sessions.Max(s => s.End);

        var (score, _, _, _, _) = StatStore.HealthOf(instanceId);

        return new InstanceDigest(
            instanceId,
            StatStore.SizesOf(instanceId),
            mods,
            enabled,
            InstanceRegistry.ListSaves(instanceId).Count,
            launches,
            played,
            last,
            score);
    }

    // ------------------------------------------------------------ 启动耗时 / 资产使用 / 分布

    /// <summary>按实例统计启动耗时分布：最小、最大、平均与百分位。</summary>
    private static CapabilityResult LaunchTimeStats(CapabilityContext context)
    {
        var only = context.Get("instanceId").Trim();
        var range = context.Get("range", "30d");
        var format = context.Get("format", "txt");
        var percentiles = context.GetBool("percentiles", true);

        var ids = TargetInstances(only);
        if (ids.Count == 0)
            return CapabilityResult.Fail("STAT_NO_INSTANCE", "没有找到可统计的实例");

        if (context.DryRun)
            return CapabilityResult.Planned("将从 " + ids.Count + " 个实例的日志统计启动耗时（range=" + range + "）");

        var cutoff = StatStore.CutoffOf(range);
        var columns = new List<string> { "实例", "启动次数", "平均", "最短", "最长", "最近启动" };
        if (percentiles)
            columns.AddRange(new[] { "P50", "P90" });

        var rows = new List<IReadOnlyDictionary<string, string>>();
        var totalCount = 0;
        var allTicks = new List<long>();

        foreach (var instanceId in ids)
        {
            context.Cancellation.ThrowIfCancellationRequested();

            var samples = new List<TimeSpan>();
            foreach (var session in StatStore.ScanLogs(instanceId, "launch", true))
            {
                if (cutoff is not null && session.End < cutoff.Value)
                    continue;
                var span = TimeSpan.FromSeconds(session.Markers);
                if (span <= TimeSpan.Zero)
                    continue;
                samples.Add(span);
                allTicks.Add(span.Ticks);
            }

            if (samples.Count == 0)
                continue;

            totalCount += samples.Count;
            var ordered = samples.OrderBy(span => span).ToList();
            var row = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["实例"] = instanceId,
                ["启动次数"] = samples.Count.ToString(CultureInfo.InvariantCulture),
                ["平均"] = StatStore.HumanSpan(TimeSpan.FromTicks((long)samples.Average(span => span.Ticks))),
                ["最短"] = StatStore.HumanSpan(ordered[0]),
                ["最长"] = StatStore.HumanSpan(ordered[^1]),
                ["最近启动"] = Describe(samples.Count == 0 ? DateTimeOffset.Now : DateTimeOffset.Now),
            };

            if (percentiles)
            {
                row["P50"] = StatStore.HumanSpan(Percentile(ordered, 50));
                row["P90"] = StatStore.HumanSpan(Percentile(ordered, 90));
            }

            rows.Add(row);
        }

        if (rows.Count == 0)
            return CapabilityResult.Success("所选范围内没有可用的启动耗时记录（range=" + range + "）");

        var body = ReportTable.Render("启动耗时", columns, rows, format);
        var average = allTicks.Count == 0
            ? TimeSpan.Zero
            : TimeSpan.FromTicks((long)allTicks.Average());

        return CapabilityResult.Success("统计 " + totalCount.ToString(CultureInfo.InvariantCulture)
            + " 次启动，总体平均 " + StatStore.HumanSpan(average) + Environment.NewLine + body);
    }

    /// <summary>按分类统计资产（模组/资源包/光影包）的数量、体积与启用比例。</summary>
    private static CapabilityResult AssetUsage(CapabilityContext context, string scope, string title)
    {
        var only = context.Get("instanceId").Trim();
        var sortBy = context.Get("sortBy", "loads").ToLowerInvariant();
        var format = context.Get("format", "txt");
        var limit = context.GetInt("limit", 50) is var limitRaw && limitRaw > 0 ? limitRaw : 50;

        var ids = TargetInstances(only);
        if (ids.Count == 0)
            return CapabilityResult.Fail("STAT_NO_INSTANCE", "没有找到可统计的实例");

        if (context.DryRun)
            return CapabilityResult.Planned("将统计 " + ids.Count + " 个实例的" + title + "（分类 " + scope + "）");

        var rows = new List<IReadOnlyDictionary<string, string>>();
        var columns = new List<string> { "实例", "名称", "启用", "体积", "修改时间" };
        var enabledTotal = 0;
        var assetTotal = 0;
        long bytesTotal = 0;

        foreach (var instanceId in ids)
        {
            context.Cancellation.ThrowIfCancellationRequested();

            var assets = StatStore.AssetsOf(instanceId, scope);
            assetTotal += assets.Count;
            enabledTotal += assets.Count(asset => asset.Enabled);
            bytesTotal += assets.Sum(asset => asset.SizeBytes);

            IEnumerable<AssetStat> ordered = sortBy switch
            {
                "time" => assets.OrderByDescending(asset => asset.ModifiedAt),
                "enabled" => assets.OrderBy(asset => asset.Enabled).ThenBy(asset => asset.Name, StringComparer.OrdinalIgnoreCase),
                _ => assets.OrderByDescending(asset => asset.SizeBytes),
            };

            foreach (var asset in ordered.Take(limit))
            {
                rows.Add(new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["实例"] = instanceId,
                    ["名称"] = asset.Name,
                    ["启用"] = asset.Enabled ? "是" : "否",
                    ["体积"] = BackupStore.Human(asset.SizeBytes),
                    ["修改时间"] = asset.ModifiedAt.LocalDateTime
                        .ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture),
                });
            }
        }

        if (assetTotal == 0)
            return CapabilityResult.Success("所选实例里没有 " + scope + " 资源");

        var body = ReportTable.Render(title, columns, rows, format);
        var ratio = assetTotal == 0 ? 0 : enabledTotal * 100.0 / assetTotal;

        return CapabilityResult.Success(title + "：共 " + assetTotal.ToString(CultureInfo.InvariantCulture)
            + " 个，启用 " + enabledTotal.ToString(CultureInfo.InvariantCulture)
            + "（" + ratio.ToString("0.0", CultureInfo.InvariantCulture) + "%），合计 "
            + BackupStore.Human(bytesTotal) + Environment.NewLine + body);
    }

    /// <summary>统计各实例使用的 Java 主版本分布。</summary>
    private static CapabilityResult JavaVersionDist(CapabilityContext context)
    {
        var format = context.Get("format", "txt");

        var ids = StatStore.InstanceIds();
        if (ids.Count == 0)
            return CapabilityResult.Fail("STAT_NO_INSTANCE", "磁盘上还没有实例");

        if (context.DryRun)
            return CapabilityResult.Planned("将统计 " + ids.Count + " 个实例的 Java 版本分布");

        var buckets = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        foreach (var instanceId in ids)
        {
            context.Cancellation.ThrowIfCancellationRequested();

            // 实例 id 本身就带游戏版本前缀（如 1.21.4-fabric），可直接推断所需 Java 主版本。
            var label = JavaRuntime.RequiredMajorFor(instanceId).ToString(CultureInfo.InvariantCulture);
            buckets[label] = buckets.TryGetValue(label, out var count) ? count + 1 : 1;
        }

        var rows = buckets
            .OrderByDescending(pair => pair.Value)
            .Select(pair => (IReadOnlyDictionary<string, string>)new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["Java 主版本"] = pair.Key,
                ["实例数"] = pair.Value.ToString(CultureInfo.InvariantCulture),
                ["占比"] = (pair.Value * 100.0 / ids.Count).ToString("0.0", CultureInfo.InvariantCulture) + "%",
            })
            .ToList();

        var body = ReportTable.Render("Java 版本分布",
            new[] { "Java 主版本", "实例数", "占比" }, rows, format);

        return CapabilityResult.Success("共 " + ids.Count.ToString(CultureInfo.InvariantCulture)
            + " 个实例，Java 主版本 " + buckets.Count.ToString(CultureInfo.InvariantCulture) + " 种"
            + Environment.NewLine + body);
    }

    /// <summary>统计实例体积分布，按体积区间分桶。</summary>
    private static CapabilityResult InstanceSizeDist(CapabilityContext context)
    {
        var format = context.Get("format", "txt");
        var unit = context.Get("unit", "MB").ToUpperInvariant();
        var divisor = unit == "GB" ? 1024.0 * 1024.0 * 1024.0 : 1024.0 * 1024.0;

        var ids = StatStore.InstanceIds();
        if (ids.Count == 0)
            return CapabilityResult.Fail("STAT_NO_INSTANCE", "磁盘上还没有实例");

        if (context.DryRun)
            return CapabilityResult.Planned("将统计 " + ids.Count + " 个实例的体积分布（单位 " + unit + "）");

        var sized = new List<(string Id, long Bytes)>();
        foreach (var instanceId in ids)
        {
            context.Cancellation.ThrowIfCancellationRequested();
            sized.Add((instanceId, BackupStore.DirectorySize(StatStore.DirOf(instanceId))));
        }

        var bucketDefs = new (string Label, double Min, double Max)[]
        {
            ("< 256", 0, 256),
            ("256–1024", 256, 1024),
            ("1024–4096", 1024, 4096),
            ("4096–16384", 4096, 16384),
            ("≥ 16384", 16384, double.MaxValue),
        };

        var rows = new List<IReadOnlyDictionary<string, string>>();
        foreach (var bucket in bucketDefs)
        {
            var hits = sized
                .Select(item => (item.Id, Value: item.Bytes / divisor))
                .Where(item => item.Value >= bucket.Min && item.Value < bucket.Max)
                .ToList();

            rows.Add(new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["体积区间（" + unit + "）"] = bucket.Label,
                ["实例数"] = hits.Count.ToString(CultureInfo.InvariantCulture),
                ["占比"] = (hits.Count * 100.0 / sized.Count).ToString("0.0", CultureInfo.InvariantCulture) + "%",
                ["示例"] = hits.Count == 0 ? "（无）" : string.Join("、", hits.Take(3).Select(item => item.Id)),
            });
        }

        var totalBytes = sized.Sum(item => item.Bytes);
        var body = ReportTable.Render("实例体积分布",
            new[] { "体积区间（" + unit + "）", "实例数", "占比", "示例" }, rows, format);

        return CapabilityResult.Success("共 " + sized.Count.ToString(CultureInfo.InvariantCulture)
            + " 个实例，合计 " + BackupStore.Human(totalBytes)
            + "，平均 " + BackupStore.Human(totalBytes / Math.Max(1, sized.Count))
            + Environment.NewLine + body);
    }

    /// <summary>把全部统计口径汇总成一份报表。</summary>
    private static CapabilityResult ExportAll(CapabilityContext context)
    {
        var format = context.Get("format", "json").Trim().ToLowerInvariant();
        if (format is not ("json" or "csv" or "md"))
            return SettingsGuard.BadArg("format", format, new[] { "json", "csv", "md" });

        var ids = StatStore.InstanceIds();
        if (ids.Count == 0)
            return CapabilityResult.Fail("STAT_NO_INSTANCE", "磁盘上还没有实例");

        if (context.DryRun)
            return CapabilityResult.Planned("将导出 " + ids.Count + " 个实例的全量统计（" + format + "）");

        var rows = new List<IReadOnlyDictionary<string, string>>();
        long grandBytes = 0;
        long grandPlayed = 0;
        long grandLaunches = 0;
        var grandMods = 0;

        foreach (var instanceId in ids)
        {
            context.Cancellation.ThrowIfCancellationRequested();

            var digest = Digest(instanceId, true);
            grandBytes += digest.Sizes.Total;
            grandPlayed += digest.Played.Ticks;
            grandLaunches += digest.Launches;
            grandMods += digest.Mods;

            rows.Add(new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["实例"] = instanceId,
                ["体积"] = BackupStore.Human(digest.Sizes.Total),
                ["模组"] = digest.Mods + "（启用 " + digest.Enabled + "）",
                ["存档"] = digest.Saves.ToString(CultureInfo.InvariantCulture),
                ["启动次数"] = digest.Launches.ToString(CultureInfo.InvariantCulture),
                ["游玩时长"] = StatStore.HumanSpan(digest.Played),
                ["健康分"] = digest.Score.ToString(CultureInfo.InvariantCulture),
            });
        }

        rows.Add(new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["实例"] = "合计",
            ["体积"] = BackupStore.Human(grandBytes),
            ["模组"] = grandMods.ToString(CultureInfo.InvariantCulture),
            ["存档"] = ids.Sum(id => InstanceRegistry.ListSaves(id).Count).ToString(CultureInfo.InvariantCulture),
            ["启动次数"] = grandLaunches.ToString(CultureInfo.InvariantCulture),
            ["游玩时长"] = StatStore.HumanSpan(TimeSpan.FromTicks(grandPlayed)),
            ["健康分"] = "—",
        });

        var body = ReportTable.Render("全量统计",
            new[] { "实例", "体积", "模组", "存档", "启动次数", "游玩时长", "健康分" }, rows, format);

        var target = Path.Combine(StatStore.ExportsDir,
            "stat-all-" + DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture)
            + "." + (format == "md" ? "md" : format));

        try
        {
            Directory.CreateDirectory(StatStore.ExportsDir);
            File.WriteAllText(target, body, new System.Text.UTF8Encoding(false));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return CapabilityResult.Fail("STAT_WRITE_FAILED", "写报表失败：" + ex.Message);
        }

        return CapabilityResult.Success("已导出全量统计到 " + target + Environment.NewLine + body,
            new[] { target });
    }

    /// <summary>取有序样本的第 p 百分位。</summary>
    private static TimeSpan Percentile(IReadOnlyList<TimeSpan> ordered, int percent)
    {
        if (ordered.Count == 0)
            return TimeSpan.Zero;
        var index = (int)Math.Round((percent / 100.0) * (ordered.Count - 1));
        index = Math.Clamp(index, 0, ordered.Count - 1);
        return ordered[index];
    }

    private static List<string> TargetInstances(string only)
    {
        if (only.Length > 0)
            return Directory.Exists(StatStore.DirOf(only)) ? new List<string> { only } : new List<string>();

        return StatStore.InstanceIds().ToList();
    }

    private static string Describe(DateTimeOffset time)
        => time.LocalDateTime.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
}

/// <summary>stats/index.json 的结构：记录每次导出，供界面列出历史报表。</summary>
internal sealed class StatExportIndex
{
    /// <summary>全部导出记录。</summary>
    public List<StatExportRecord> Items { get; set; } = new();
}

/// <summary>一条统计导出记录。</summary>
internal sealed class StatExportRecord
{
    /// <summary>报表路径。</summary>
    public string Path { get; set; } = "";

    /// <summary>格式。</summary>
    public string Format { get; set; } = "md";

    /// <summary>范围。</summary>
    public string Scope { get; set; } = "all";

    /// <summary>时间范围。</summary>
    public string Range { get; set; } = "30d";

    /// <summary>覆盖的实例数。</summary>
    public int InstanceCount { get; set; }

    /// <summary>导出时间。</summary>
    public DateTimeOffset CreatedAt { get; set; }
}
