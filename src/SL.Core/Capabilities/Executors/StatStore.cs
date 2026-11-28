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
using System.Text.RegularExpressions;
using SL.Core.Instances;

namespace SL.Core.Capabilities.Executors;

/// <summary>一份实例日志解析出来的会话：起点、终点、命中标记数与文件名。</summary>
/// <param name="File">日志文件名</param>
/// <param name="Start">第一条带时间戳的行</param>
/// <param name="End">最后一条带时间戳的行</param>
/// <param name="Markers">命中启动标记的行数</param>
/// <param name="SizeBytes">日志体积</param>
internal sealed record LogSession(string File, DateTimeOffset Start, DateTimeOffset End, int Markers, long SizeBytes)
{
    /// <summary>这段会话的时长（异常值按 0 / 12 小时截断）。</summary>
    public TimeSpan Duration
    {
        get
        {
            var span = End - Start;
            if (span <= TimeSpan.Zero)
                return TimeSpan.Zero;
            return span > TimeSpan.FromHours(12) ? TimeSpan.FromHours(12) : span;
        }
    }
}

/// <summary>一个实例的磁盘分区体积。</summary>
/// <param name="Total">整实例体积</param>
/// <param name="Mods">mods 目录体积</param>
/// <param name="Saves">saves 目录体积</param>
/// <param name="Config">config 目录体积</param>
/// <param name="Logs">logs 目录体积</param>
/// <param name="Backups">实例内 backups 目录体积</param>
internal sealed record InstanceSizes(long Total, long Mods, long Saves, long Config, long Logs, long Backups);

/// <summary>一个资源文件的统计项（模组、资源包、光影包共用）。</summary>
/// <param name="Name">文件名</param>
/// <param name="SizeBytes">体积</param>
/// <param name="Enabled">是否启用（没有 .disabled 后缀）</param>
/// <param name="ModifiedAt">最后修改时间</param>
/// <param name="Scope">所属范围：mods / resourcepacks / shaderpacks</param>
internal sealed record AssetStat(string Name, long SizeBytes, bool Enabled, DateTimeOffset ModifiedAt, string Scope);

/// <summary>
/// 统计取数层：一切数字都来自真实磁盘与实例日志，不读取演示数据。
/// 负责实例体积、模组清单、日志会话解析与健康评分，导出与快照落在 数据目录/stats。
/// </summary>
internal static class StatStore
{
    /// <summary>统计数据根目录（导出与快照）。</summary>
    public static string StatsRoot => Path.Combine(Boot.Runtime.Root, "stats");

    /// <summary>导出报表目录。</summary>
    public static string ExportsDir => Path.Combine(StatsRoot, "exports");

    /// <summary>快照目录。</summary>
    public static string SnapshotsDir => Path.Combine(StatsRoot, "snapshots");

    /// <summary>导出索引文件。</summary>
    public static string IndexPath => Path.Combine(StatsRoot, "index.json");

    /// <summary>实例目录。</summary>
    public static string DirOf(string instanceId) => Path.Combine(Boot.Runtime.InstancesDir, instanceId);

    /// <summary>磁盘上的全部实例 id。</summary>
    public static IReadOnlyList<string> InstanceIds()
        => InstanceRegistry.List().Select(i => i.InstanceId).ToList();

    // 日志行形如：[12Nov2025 14:03:12.345] [main/INFO]: ...
    private static readonly Regex StampPattern = new(
        "^\\[(?<day>[0-9]{2}[A-Za-z]{3}[0-9]{4})\\s+(?<time>[0-9]{2}:[0-9]{2}:[0-9]{2})",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    /// <summary>实例的分区体积。</summary>
    public static InstanceSizes SizesOf(string instanceId)
    {
        var dir = DirOf(instanceId);
        return new InstanceSizes(
            BackupStore.DirectorySize(dir),
            BackupStore.DirectorySize(Path.Combine(dir, "mods")),
            BackupStore.DirectorySize(Path.Combine(dir, "saves")),
            BackupStore.DirectorySize(Path.Combine(dir, "config")),
            BackupStore.DirectorySize(Path.Combine(dir, "logs")),
            BackupStore.DirectorySize(Path.Combine(dir, "backups")));
    }

    /// <summary>按范围取体积；未知范围返回 0。</summary>
    public static long ScopeSize(string instanceId, string scope)
    {
        var sizes = SizesOf(instanceId);
        return scope.ToLowerInvariant() switch
        {
            "saves" => sizes.Saves,
            "mods" => sizes.Mods,
            "config" => sizes.Config,
            "all" => sizes.Total,
            _ => sizes.Total,
        };
    }

    /// <summary>只数顶层文件的体积（deepScan 关闭时用，避免遍历整棵目录树）。</summary>
    public static long ShallowSize(string dir)
    {
        if (!Directory.Exists(dir))
            return 0;

        var total = 0L;
        try
        {
            foreach (var file in Directory.EnumerateFiles(dir, "*", SearchOption.TopDirectoryOnly))
            {
                try
                {
                    total += new FileInfo(file).Length;
                }
                catch (IOException)
                {
                }
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }

        return total;
    }

    /// <summary>列出某一范围内可统计的资源文件（mods / resourcepacks / shaderpacks）。</summary>
    public static IReadOnlyList<AssetStat> AssetsOf(string instanceId, string scope)
    {
        var list = new List<AssetStat>();
        foreach (var area in AreasOf(scope))
            Collect(instanceId, area, list);

        return list;
    }

    private static IEnumerable<string> AreasOf(string scope) => scope.ToLowerInvariant() switch
    {
        "mods" => new[] { "mods" },
        "resourcepacks" => new[] { "resourcepacks" },
        "shaderpacks" => new[] { "shaderpacks" },
        _ => new[] { "mods", "resourcepacks", "shaderpacks" },
    };

    private static void Collect(string instanceId, string area, List<AssetStat> list)
    {
        var dir = Path.Combine(DirOf(instanceId), area);
        if (!Directory.Exists(dir))
            return;

        IEnumerable<string> files;
        try
        {
            files = Directory.EnumerateFiles(dir, "*", SearchOption.TopDirectoryOnly);
        }
        catch (IOException)
        {
            return;
        }
        catch (UnauthorizedAccessException)
        {
            return;
        }

        foreach (var path in files)
        {
            var name = Path.GetFileName(path);
            var extension = Path.GetExtension(path).ToLowerInvariant();
            var disabled = name.EndsWith(".disabled", StringComparison.OrdinalIgnoreCase);
            var enabled = !disabled;

            if (area == "mods")
            {
                if (extension is not (".jar" or ".disabled"))
                    continue;
            }
            else
            {
                if (disabled || extension is not (".zip" or ".jar"))
                    continue;
            }

            long size = 0L;
            DateTimeOffset modified = DateTimeOffset.MinValue;
            try
            {
                var info = new FileInfo(path);
                size = info.Length;
                modified = new DateTimeOffset(info.LastWriteTime);
            }
            catch (IOException)
            {
                continue;
            }

            var display = disabled ? name[..^".disabled".Length] : name;
            list.Add(new AssetStat(display, size, enabled, modified, area));
        }
    }

    /// <summary>
    /// 解析一个实例的日志，得到每次会话的时间跨度与启动标记命中数。
    /// 默认只读 latest.log；<paramref name="includeRotated"/> 为真时连轮转的 .log / .log.gz 一起读。
    /// </summary>
    public static IReadOnlyList<LogSession> ScanLogs(string instanceId, string marker, bool includeRotated)
    {
        var dir = Path.Combine(DirOf(instanceId), "logs");
        var list = new List<LogSession>();
        if (!Directory.Exists(dir))
            return list;

        IEnumerable<string> files;
        try
        {
            files = Directory.EnumerateFiles(dir, "*", SearchOption.TopDirectoryOnly).ToList();
        }
        catch (IOException)
        {
            return list;
        }
        catch (UnauthorizedAccessException)
        {
            return list;
        }

        foreach (var path in files)
        {
            var name = Path.GetFileName(path);
            var compressed = name.EndsWith(".gz", StringComparison.OrdinalIgnoreCase);
            var stem = compressed ? name[..^3] : name;
            if (!stem.EndsWith(".log", StringComparison.OrdinalIgnoreCase))
                continue;
            if (!includeRotated && !name.Equals("latest.log", StringComparison.OrdinalIgnoreCase))
                continue;

            var session = ParseLog(path, name, marker);
            if (session is not null)
                list.Add(session);
        }

        return list.OrderBy(s => s.Start).ToList();
    }

    private static LogSession? ParseLog(string path, string name, string marker)
    {
        var lines = ReadLines(path);
        if (lines.Count == 0)
            return null;

        var tokens = MarkerTokens(marker);
        DateTimeOffset? first = null;
        DateTimeOffset? last = null;
        var markers = 0;

        foreach (var line in lines)
        {
            if (line.Length == 0)
                continue;

            var match = StampPattern.Match(line);
            if (match.Success)
            {
                var stamp = match.Groups["day"].Value + " " + match.Groups["time"].Value;
                if (DateTime.TryParseExact(stamp, "ddMMMyyyy HH:mm:ss", CultureInfo.InvariantCulture,
                        DateTimeStyles.None, out var parsed))
                {
                    var point = new DateTimeOffset(DateTime.SpecifyKind(parsed, DateTimeKind.Local));
                    first ??= point;
                    last = point;
                }
            }

            foreach (var token in tokens)
            {
                if (line.Contains(token, StringComparison.OrdinalIgnoreCase))
                {
                    markers++;
                    break;
                }
            }
        }

        if (first is null)
            return null;

        long size = 0L;
        try
        {
            size = new FileInfo(path).Length;
        }
        catch (IOException)
        {
        }

        return new LogSession(name, first.Value, last ?? first.Value, markers, size);
    }

    private static List<string> ReadLines(string path)
    {
        var lines = new List<string>();
        Stream? stream = null;
        try
        {
            stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            if (path.EndsWith(".gz", StringComparison.OrdinalIgnoreCase))
                stream = new GZipStream(stream, CompressionMode.Decompress);

            using var reader = new StreamReader(stream);
            while (reader.ReadLine() is { } line)
                lines.Add(line);
        }
        catch (IOException)
        {
            return lines;
        }
        catch (InvalidDataException)
        {
            return lines;
        }
        finally
        {
            if (stream is not null)
            {
                try
                {
                    stream.Dispose();
                }
                catch (IOException)
                {
                }
            }
        }

        return lines;
    }

    /// <summary>启动标记：不同启动器写的日志行不一样，所以给出多种可选口径。</summary>
    public static IReadOnlyList<string> MarkerTokens(string marker) => marker.ToLowerInvariant() switch
    {
        "backendlibrary" => new[] { "Backend library:" },
        "anyjoin" => new[] { "Setting user:", "Started serving on", "Connecting to " },
        _ => new[] { "Setting user:" },
    };

    /// <summary>时间范围换算成起点；all 返回 null。</summary>
    public static DateTimeOffset? CutoffOf(string range) => range.ToLowerInvariant() switch
    {
        "7d" => DateTimeOffset.Now.AddDays(-7),
        "30d" => DateTimeOffset.Now.AddDays(-30),
        "90d" => DateTimeOffset.Now.AddDays(-90),
        _ => null,
    };

    /// <summary>健康评分：100 分制，错误扣 30，警告扣 8，模组过多按比例扣。</summary>
    public static (int Score, int Errors, int Warnings, int Mods, int Enabled) HealthOf(string instanceId)
    {
        var findings = InstanceRegistry.CheckHealth(instanceId);
        var errors = findings.Count(f => f.Level == HealthLevel.Error);
        var warnings = findings.Count(f => f.Level == HealthLevel.Warning);
        var mods = InstanceRegistry.ListMods(instanceId);
        var enabled = mods.Count(m => m.Enabled);

        var score = 100 - errors * 30 - warnings * 8 - Math.Max(0, enabled - 80) / 2;
        return (Math.Clamp(score, 0, 100), errors, warnings, mods.Count, enabled);
    }

    /// <summary>把时长格式化成 12 小时 30 分 这种。</summary>
    public static string HumanSpan(TimeSpan span)
    {
        if (span <= TimeSpan.Zero)
            return "0 分钟";

        var hours = (int)span.TotalHours;
        var minutes = span.Minutes;
        if (hours == 0)
            return minutes + " 分钟";
        return minutes == 0 ? hours + " 小时" : hours + " 小时 " + minutes + " 分";
    }

    /// <summary>时长按 unit 输出：human 或 minutes。</summary>
    public static string SpanText(TimeSpan span, string unit)
        => unit.ToLowerInvariant() == "minutes"
            ? ((int)span.TotalMinutes).ToString(CultureInfo.InvariantCulture) + " 分钟"
            : HumanSpan(span);

    /// <summary>体积按 unit 输出：human 或字节。</summary>
    public static string SizeText(long bytes, bool human)
        => human ? BackupStore.Human(bytes) : bytes.ToString(CultureInfo.InvariantCulture) + " 字节";

    /// <summary>实例所在磁盘的剩余空间；拿不到返回 -1。</summary>
    public static long FreeSpaceOf(string dir)
    {
        try
        {
            var root = Path.GetPathRoot(Path.GetFullPath(dir));
            if (string.IsNullOrEmpty(root))
                return -1;
            var drive = new DriveInfo(root);
            return drive.IsReady ? drive.AvailableFreeSpace : -1;
        }
        catch (IOException)
        {
            return -1;
        }
        catch (ArgumentException)
        {
            return -1;
        }
        catch (UnauthorizedAccessException)
        {
            return -1;
        }
    }
}
