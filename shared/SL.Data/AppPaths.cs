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
using System.Reflection;

namespace SL.Data;

/// <summary>
/// Launcher local directory layout. All persisted data is stored under this root, organized into subdirectories by function.
/// The data access layer only provides paths and directory initialization; it does not care about their purpose.
/// </summary>
public static class AppPaths
{
    /// <summary>可选的数据目录覆盖：设置 SL_DATA_DIR 环境变量后，设置/实例/日志都写到这里。</summary>
    private static readonly string? Override = ResolveOverride();

    private static string? ResolveOverride()
    {
        try
        {
            var value = Environment.GetEnvironmentVariable("SL_DATA_DIR");
            return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
        }
        catch
        {
            return null;
        }
    }

    /// <summary>检测是否为便携模式：若可执行文件同目录存在 portable 标记文件，则使用 exe 所在目录下的 data 文件夹作为数据根目录。</summary>
    private static bool IsPortableMode()
    {
        try
        {
            var asm = Assembly.GetEntryAssembly() ?? typeof(AppPaths).Assembly;
            var exeDir = Path.GetDirectoryName(asm.Location);
            if (string.IsNullOrEmpty(exeDir)) return false;
            var marker = Path.Combine(exeDir, "portable");
            return File.Exists(marker);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>获取便携模式的数据根目录（exe 同级的 data 文件夹）。</summary>
    private static string GetPortableRoot()
    {
        try
        {
            var asm = Assembly.GetEntryAssembly() ?? typeof(AppPaths).Assembly;
            var exeDir = Path.GetDirectoryName(asm.Location);
            if (string.IsNullOrEmpty(exeDir)) return "";
            return Path.Combine(exeDir, "data");
        }
        catch
        {
            return "";
        }
    }

    public static string Root { get; } = Override ??
#if ANDROID
        AppPathsAndroid.Root;
#else
        (IsPortableMode() ? GetPortableRoot() : Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "SalmonLauncher"));
#endif

    public static string ConfigDir => Path.Combine(Root, "config");
    public static string ImageCacheDir => Path.Combine(Root, "cache", "images");
    public static string MetaDir => Path.Combine(Root, "cache", "meta");
    public static string LogDir => Path.Combine(Root, "logs");
    public static string InstancesDir => Path.Combine(Root, "instances");
    public static string LibrariesDir => Path.Combine(Root, "libraries");
    public static string AssetsDir => Path.Combine(Root, "assets");

    public static string SettingsFile => Path.Combine(ConfigDir, "settings.json");

    public static void EnsureBaseDirectories()
    {
        Directory.CreateDirectory(ConfigDir);
        Directory.CreateDirectory(ImageCacheDir);
        Directory.CreateDirectory(MetaDir);
        Directory.CreateDirectory(LogDir);
        Directory.CreateDirectory(InstancesDir);
        Directory.CreateDirectory(LibrariesDir);
        Directory.CreateDirectory(AssetsDir);
    }
}
