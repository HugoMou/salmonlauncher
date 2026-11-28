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
using System.Text.RegularExpressions;
using SL.Core.Tools;

namespace SL.Core.Capabilities.Executors;

/// <summary>一个实例的启动耗时记录。</summary>
/// <param name="InstanceId">实例 id</param>
/// <param name="Seconds">本次启动耗时（秒）</param>
/// <param name="LoggedAt">日志最后写入时间</param>
/// <param name="File">数据来源日志</param>
public sealed record ToolLaunchTimingRecord(string InstanceId, double Seconds, DateTimeOffset LoggedAt, string File);

/// <summary>
/// 启动耗时统计：从实例 logs/latest.log 里读原版输出的 “Done (12.345s)!”，
/// 只解析文本，不启动游戏、不改任何文件。
/// </summary>
public static class ToolLaunchTiming
{
    /// <summary>原版完成加载时打印的那一行。</summary>
    private static readonly Regex DoneRegex = new(
        @"Done \(\s*([0-9]+(?:\.[0-9]+)?)\s*s\s*\)!",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    /// <summary>单个日志最多看这么多行（只看尾部）。</summary>
    private const int TailLines = 8000;

    /// <summary>逐个实例收集耗时记录；没有日志或没有 Done 行的实例自动跳过。</summary>
    public static IReadOnlyList<ToolLaunchTimingRecord> Collect(
        IEnumerable<string> instanceIds,
        CancellationToken cancellation)
    {
        var records = new List<ToolLaunchTimingRecord>();

        foreach (var instanceId in instanceIds)
        {
            cancellation.ThrowIfCancellationRequested();

            if (string.IsNullOrWhiteSpace(instanceId))
                continue;

            var file = LogReader.LatestInstanceLog(instanceId);
            if (file is null)
                continue;

            var tail = LogReader.ReadTail(file, TailLines);
            if (tail is null)
                continue;

            double? seconds = null;
            foreach (var line in tail.Lines)
            {
                var match = DoneRegex.Match(line);
                if (!match.Success)
                    continue;
                if (!double.TryParse(match.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var value))
                    continue;
                if (value <= 0)
                    continue;

                // 同一份日志里可能出现多次加载：取最后一条
                seconds = value;
            }

            if (seconds is null)
                continue;

            DateTimeOffset loggedAt;
            try
            {
                loggedAt = new DateTimeOffset(File.GetLastWriteTime(file));
            }
            catch (IOException)
            {
                loggedAt = DateTimeOffset.MinValue;
            }

            records.Add(new ToolLaunchTimingRecord(instanceId, seconds.Value, loggedAt, file));
        }

        return records;
    }

    /// <summary>一句话统计：条数、最快、最慢、平均。</summary>
    public static string Summarize(IReadOnlyList<ToolLaunchTimingRecord> records)
    {
        if (records.Count == 0)
            return "暂无启动耗时记录（启动一次游戏后即可统计）";

        var fastest = records[0];
        var slowest = records[0];
        foreach (var record in records)
        {
            if (record.Seconds < fastest.Seconds)
                fastest = record;
            if (record.Seconds > slowest.Seconds)
                slowest = record;
        }

        var average = records.Average(record => record.Seconds);
        return string.Create(
            CultureInfo.InvariantCulture,
            $"{records.Count} 条记录：最快 {fastest.Seconds:0.0}s（{fastest.InstanceId}），最慢 {slowest.Seconds:0.0}s（{slowest.InstanceId}），平均 {average:0.0}s");
    }
}
