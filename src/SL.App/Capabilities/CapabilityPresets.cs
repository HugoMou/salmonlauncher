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

/// <summary>某个能力下保存的一组参数值。</summary>
public sealed class CapabilityPreset
{
    public string Name { get; set; } = "";

    public Dictionary<string, string> Args { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public DateTimeOffset SavedAt { get; set; }
}

/// <summary>
/// 参数预设：把能力详情页当前填好的参数存成有名字的一份，下次直接载入。
/// 按能力 id 分组保存在 <c>config/capability-presets.json</c>。
/// </summary>
public static class CapabilityPresets
{
    /// <summary>单个能力最多保存的预设条数。</summary>
    public const int MaxPerAbility = 12;

    /// <summary>预设名最大长度。</summary>
    public const int MaxNameLength = 40;

    private static readonly object Sync = new();

    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    private static string FilePath => Path.Combine(AppPaths.ConfigDir, "capability-presets.json");

    /// <summary>读取该能力已保存的预设（新的在前）。</summary>
    public static IReadOnlyList<CapabilityPreset> Load(string abilityId)
    {
        if (string.IsNullOrWhiteSpace(abilityId))
            return [];

        lock (Sync)
        {
            var all = LoadAllUnlocked();

            return all.TryGetValue(abilityId, out var list) && list is not null
                ? list.Where(item => item is not null && !string.IsNullOrWhiteSpace(item.Name)).ToList()
                : [];
        }
    }

    /// <summary>
    /// 保存一份预设；同名预设会被覆盖（并提到最前）。返回 <c>true</c> 表示写入成功。
    /// </summary>
    public static bool Save(string abilityId, string name, IReadOnlyDictionary<string, string> args)
    {
        if (string.IsNullOrWhiteSpace(abilityId))
            return false;

        var trimmed = (name ?? string.Empty).Trim();

        if (trimmed.Length == 0)
            return false;

        if (trimmed.Length > MaxNameLength)
            trimmed = trimmed[..MaxNameLength];

        lock (Sync)
        {
            var all = LoadAllUnlocked();

            if (!all.TryGetValue(abilityId, out var list) || list is null)
                list = [];

            list.RemoveAll(item => item is not null
                && string.Equals(item.Name, trimmed, StringComparison.OrdinalIgnoreCase));

            list.Insert(0, new CapabilityPreset
            {
                Name = trimmed,
                Args = new Dictionary<string, string>(
                    args ?? new Dictionary<string, string>(),
                    StringComparer.OrdinalIgnoreCase),
                SavedAt = DateTimeOffset.Now,
            });

            if (list.Count > MaxPerAbility)
                list.RemoveRange(MaxPerAbility, list.Count - MaxPerAbility);

            all[abilityId] = list;

            return SaveAllUnlocked(all);
        }
    }

    /// <summary>删除指定名字的预设；返回 <c>true</c> 表示确实删掉了一条。</summary>
    public static bool Delete(string abilityId, string name)
    {
        if (string.IsNullOrWhiteSpace(abilityId) || string.IsNullOrWhiteSpace(name))
            return false;

        lock (Sync)
        {
            var all = LoadAllUnlocked();

            if (!all.TryGetValue(abilityId, out var list) || list is null)
                return false;

            var removed = list.RemoveAll(item => item is not null
                && string.Equals(item.Name, name.Trim(), StringComparison.OrdinalIgnoreCase));

            if (removed == 0)
                return false;

            if (list.Count == 0)
                all.Remove(abilityId);
            else
                all[abilityId] = list;

            SaveAllUnlocked(all);
            return true;
        }
    }

    /// <summary>清空该能力的全部预设。</summary>
    public static void Clear(string abilityId)
    {
        if (string.IsNullOrWhiteSpace(abilityId))
            return;

        lock (Sync)
        {
            var all = LoadAllUnlocked();

            if (!all.Remove(abilityId))
                return;

            SaveAllUnlocked(all);
        }
    }

    private static Dictionary<string, List<CapabilityPreset>> LoadAllUnlocked()
    {
        try
        {
            if (!File.Exists(FilePath))
                return new Dictionary<string, List<CapabilityPreset>>(StringComparer.OrdinalIgnoreCase);

            var text = File.ReadAllText(FilePath);

            if (string.IsNullOrWhiteSpace(text))
                return new Dictionary<string, List<CapabilityPreset>>(StringComparer.OrdinalIgnoreCase);

            var data = JsonSerializer.Deserialize<Dictionary<string, List<CapabilityPreset>>>(text, Options);

            if (data is null)
                return new Dictionary<string, List<CapabilityPreset>>(StringComparer.OrdinalIgnoreCase);

            return new Dictionary<string, List<CapabilityPreset>>(data, StringComparer.OrdinalIgnoreCase);
        }
        catch (Exception ex)
        {
            AppLog.Warn("CapabilityPresets", "读取参数预设失败:" + ex.Message);
            return new Dictionary<string, List<CapabilityPreset>>(StringComparer.OrdinalIgnoreCase);
        }
    }

    private static bool SaveAllUnlocked(Dictionary<string, List<CapabilityPreset>> data)
    {
        try
        {
            Directory.CreateDirectory(AppPaths.ConfigDir);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(data, Options));
            return true;
        }
        catch (Exception ex)
        {
            AppLog.Warn("CapabilityPresets", "写入参数预设失败:" + ex.Message);
            return false;
        }
    }
}
