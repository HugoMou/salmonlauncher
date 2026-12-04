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

namespace SL.App.Themes;

/// <summary>
/// 内置主题壁纸清单：主题 = 黑白两种（跟随系统/浅色/深色），配色不再可选，
/// 背景壁纸可选内置几张，也可以指向任意本地图片路径，还可以完全关闭。
/// </summary>
public static class ThemeWallpapers
{
    /// <summary>内置壁纸（id 稳定，界面按 id 展示缩略图）。</summary>
    public static IReadOnlyList<WallpaperInfo> Builtin { get; } = new List<WallpaperInfo>
    {
        new("none", "无背景", "\uE7BF", null),
        new("salmon-dusk", "暮色鲑鱼", "\uE7BE", "ms-appx:///Assets/Themes/salmon-dusk.png"),
        new("deep-space", "深空", "\uE7CD", "ms-appx:///Assets/Themes/deep-space.png"),
        new("aurora", "极光", "\uE9D9", "ms-appx:///Assets/Themes/aurora.png"),
        new("forest", "森林", "\uE8B5", "ms-appx:///Assets/Themes/forest.png"),
        new("ocean", "海洋", "\uE7A8", "ms-appx:///Assets/Themes/ocean.png"),
        new("sunset", "日落", "\uE7C2", "ms-appx:///Assets/Themes/sunset.png"),
    };

    /// <summary>当前壁纸 id；用户自定义路径存在时优先返回 custom。</summary>
    public static string Current
    {
        get => ThemeSettings.WallpaperId;
        set => ThemeSettings.WallpaperId = value;
    }

    /// <summary>解析当前壁纸来源（内置 id / custom 路径 / none）。</summary>
    public static string? ResolveImage()
    {
        var id = Current;
        if (string.IsNullOrWhiteSpace(id) || id == "none")
            return null;

        if (id == "custom")
            return ThemeSettings.CustomPath;

        var builtin = Builtin.FirstOrDefault(b => string.Equals(b.Id, id, StringComparison.Ordinal));
        return builtin?.Image;
    }

    /// <summary>把自定义图片路径规范化成可直接交给 ImageBrush 的 uri；失败返回 null。</summary>
    public static string? NormalizeCustom(string raw)
    {
        var path = (raw ?? "").Trim();
        if (path.Length == 0)
            return null;

        try
        {
            if (Uri.TryCreate(path, UriKind.Absolute, out _))
                return path;

            var full = Path.GetFullPath(path);
            if (!File.Exists(full))
                return null;
            return new Uri(full).AbsoluteUri;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>内置壁纸展示信息。</summary>
    public sealed record WallpaperInfo(string Id, string Name, string Glyph, string? Image);

    /// <summary>主题壁纸设置（settings.json 的 WallpaperId / CustomWallpaperPath）。</summary>
    public static class ThemeSettings
    {
        private static string? _wallpaperId;
        private static string? _customPath;

        public static string WallpaperId
        {
            get
            {
                var v = _wallpaperId;
                if (string.IsNullOrWhiteSpace(v))
                    return "none";
                return v;
            }
            set => _wallpaperId = value;
        }

        public static string CustomPath
        {
            get => _customPath ?? "";
            set => _customPath = value;
        }

        public static void Load(string? wallpaperId, string? customPath)
        {
            _wallpaperId = wallpaperId;
            _customPath = customPath;
        }

        public static (string WallpaperId, string CustomPath) Snapshot()
            => (WallpaperId, CustomPath);
    }
}
