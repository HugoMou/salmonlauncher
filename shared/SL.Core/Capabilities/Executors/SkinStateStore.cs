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
using System.IO;
using System.Text;
using System.Text.Json;

namespace SL.Core.Capabilities.Executors;

/// <summary>本机皮肤偏好：手臂模型、披风开关与当前应用的皮肤名。</summary>
internal sealed record SkinPreference
{
    /// <summary>手臂模型：classic（经典 4px）/ slim（细臂 3px，Alex）。</summary>
    public string Model { get; init; } = "classic";

    /// <summary>披风是否显示。</summary>
    public bool CapeEnabled { get; init; }

    /// <summary>当前设为本机的皮肤名（不含扩展名）；空串表示未设置。</summary>
    public string AppliedSkin { get; init; } = "";

    /// <summary>最后一次修改时间。</summary>
    public DateTimeOffset UpdatedAt { get; init; } = DateTimeOffset.Now;
}

/// <summary>
/// 皮肤偏好的落盘位置与读写。文件放在数据目录 skins\skin-settings.json，
/// 与按账户分目录的皮肤文件互不干扰；文件缺失或损坏时回落到默认值，不抛异常。
/// </summary>
internal static class SkinStateStore
{
    private static readonly object Gate = new();

    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    /// <summary>偏好文件完整路径。</summary>
    public static string SettingsPath => Path.Combine(Boot.Runtime.Root, "skins", "skin-settings.json");

    /// <summary>缓存目录（内容可安全删除）。</summary>
    public static string CacheDir => Path.Combine(Boot.Runtime.Root, "skins", "cache");

    /// <summary>导出目录。</summary>
    public static string ExportDir => Path.Combine(Boot.Runtime.Root, "skins", "exports");

    /// <summary>读取偏好；任何异常都回落到默认值，保证执行器不会因坏文件失败。</summary>
    public static SkinPreference Load()
    {
        lock (Gate)
        {
            try
            {
                var path = SettingsPath;
                if (!File.Exists(path))
                    return new SkinPreference();
                var text = File.ReadAllText(path);
                return JsonSerializer.Deserialize<SkinPreference>(text) ?? new SkinPreference();
            }
            catch (Exception)
            {
                return new SkinPreference();
            }
        }
    }

    /// <summary>原子写入偏好（先写 .tmp 再替换）。</summary>
    public static void Save(SkinPreference preference)
    {
        lock (Gate)
        {
            var path = SettingsPath;
            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);

            var payload = preference with { UpdatedAt = DateTimeOffset.Now };
            var tmp = path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(payload, Options), new UTF8Encoding(false));
            File.Move(tmp, path, overwrite: true);
        }
    }
}
