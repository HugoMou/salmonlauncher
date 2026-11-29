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
using System.Text.Json;
using SL.Core.Logging;
using SL.Data;

namespace SL.App.Capabilities;

/// <summary>一次能力执行的记录（持久化在 <c>config/capability-history.json</c>）。</summary>
public sealed class CapabilityRunRecord
{
    public string AbilityId { get; set; } = "";

    public string Name { get; set; } = "";

    public string Group { get; set; } = "";

    public bool Ok { get; set; }

    public bool DryRun { get; set; }

    public string Code { get; set; } = "";

    public string Message { get; set; } = "";

    public DateTimeOffset At { get; set; }

    public int DurationMs { get; set; }
}

/// <summary>
/// 能力执行历史：每次真正执行（含试运行）都留一条记录，最新的在前。
/// 单独存一个文件而放进 settings.json，避免历史变化触发设置「已改动」的重导航。
/// </summary>
public static class CapabilityHistory
{
    /// <summary>最多保留的记录条数。</summary>
    public const int MaxRecords = 200;

    private static readonly object Sync = new();

    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    private static string FilePath => Path.Combine(AppPaths.ConfigDir, "capability-history.json");

    /// <summary>读取全部记录（最新的在前）；文件不存在或损坏时返回空列表。</summary>
    public static IReadOnlyList<CapabilityRunRecord> Load()
    {
        lock (Sync)
        {
            return LoadUnlocked();
        }
    }

    /// <summary>追加一条记录，超出上限时丢弃最旧的。</summary>
    public static void Append(CapabilityRunRecord record)
    {
        if (record is null)
            return;

        lock (Sync)
        {
            var list = LoadUnlocked().ToList();
            list.Insert(0, record);

            if (list.Count > MaxRecords)
                list.RemoveRange(MaxRecords, list.Count - MaxRecords);

            SaveUnlocked(list);
        }
    }

    /// <summary>清空历史。</summary>
    public static void Clear()
    {
        lock (Sync)
        {
            try
            {
                if (File.Exists(FilePath))
                    File.Delete(FilePath);
            }
            catch (Exception ex)
            {
                AppLog.Warn("CapabilityHistory", "清空执行历史失败:" + ex.Message);
            }
        }
    }

    private static IReadOnlyList<CapabilityRunRecord> LoadUnlocked()
    {
        try
        {
            if (!File.Exists(FilePath))
                return [];

            var text = File.ReadAllText(FilePath);

            if (string.IsNullOrWhiteSpace(text))
                return [];

            var list = JsonSerializer.Deserialize<List<CapabilityRunRecord>>(text, Options);

            if (list is null)
                return [];

            return list
                .Where(item => item is not null && !string.IsNullOrWhiteSpace(item.AbilityId))
                .Take(MaxRecords)
                .ToList();
        }
        catch (Exception ex)
        {
            AppLog.Warn("CapabilityHistory", "读取执行历史失败:" + ex.Message);
            return [];
        }
    }

    private static void SaveUnlocked(IReadOnlyList<CapabilityRunRecord> records)
    {
        try
        {
            Directory.CreateDirectory(AppPaths.ConfigDir);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(records, Options));
        }
        catch (Exception ex)
        {
            AppLog.Warn("CapabilityHistory", "写入执行历史失败:" + ex.Message);
        }
    }
}
