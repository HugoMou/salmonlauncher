// SalmonLauncher (SL) — a Minecraft Java edition launcher
// Copyright (C) 2026 Hugo Mou
//
// This program is free software: you can redistribute it and/or modify it under
// the terms of the GNU General Public License as published by the Free Software
// Foundation, either version 3 of the License, or (at your option) any later version.
//
// This program is distributed in the hope that it will be useful, but WITHOUT
// ANY WARRANTY; without even the implied warranty of MERCHANTABILITY or FITNESS FOR
// A PARTICULAR PURPOSE. See the GNU General Public License for more details.
//
// You should have received a copy of the GNU General Public License along with
// this program. If not, see <https://www.gnu.org/licenses/>.
//
// SPDX-License-Identifier: GPL-3.0-or-later
#if ANDROID
namespace SL.Data;

/// <summary>
/// Android 数据根目录：应用专属外部存储（Android/data/&lt;包名&gt;/files），
/// 由系统管理卸载时自动清理，普通应用无需存储权限。
/// </summary>
internal static partial class AppPathsAndroid
{
    public static string Root { get; } = ResolveRoot();

    private static string ResolveRoot()
    {
        try
        {
            var context = Android.App.Application.Context;
            var dir = context.GetExternalFilesDir(null)?.AbsolutePath;
            if (!string.IsNullOrEmpty(dir))
                return dir;
        }
        catch
        {
            // 落到下面的回退
        }

        var fallback = Environment.GetFolderPath(Environment.SpecialFolder.Personal);
        return string.IsNullOrEmpty(fallback) ? "/data/local/tmp/salmonlauncher" : fallback;
    }
}
#endif
