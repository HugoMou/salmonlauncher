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

namespace SL.Core.Boot;

/// <summary>
/// The business layer single entry point for local directories. The presentation layer depends only on this type,
/// never touching Data-layer path types, which keeps the one-way Pres → Core → Data dependency.
/// </summary>
public static class Runtime
{
    public const string AppName = "SalmonLauncher";

    /// <summary>Version string for display and reporting: read from the assembly info so it is not written twice alongside the project file version.</summary>
    public static string AppVersion { get; } = ResolveVersion();

    private static string ResolveVersion()
    {
        var asm = Assembly.GetEntryAssembly() ?? typeof(Runtime).Assembly;
        var info = asm.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (!string.IsNullOrWhiteSpace(info))
            return info.Split('+')[0];
        return asm.GetName().Version is { } v ? v.ToString(3) : "1.0.0";
    }

    public static string Root => Data.AppPaths.Root;
    public static string LogDir => Data.AppPaths.LogDir;
    public static string MetaDir => Data.AppPaths.MetaDir;
    public static string ImageCacheDir => Data.AppPaths.ImageCacheDir;
    private static string? _instancesDirOverride;

    /// <summary>
    /// 测试或受限环境专用：覆盖实例根目录。设置后所有经过 Runtime.InstancesDir
    /// 的路径（实例增删、能力执行器、导入导出）都落在这个目录，不再触碰真实数据根。
    /// </summary>
    public static string? InstancesDirOverride
    {
        get => _instancesDirOverride;
        set => _instancesDirOverride = string.IsNullOrWhiteSpace(value) ? null : value;
    }

    public static string InstancesDir => _instancesDirOverride ?? Data.AppPaths.InstancesDir;
    public static string LibrariesDir => Data.AppPaths.LibrariesDir;
    public static string AssetsDir => Data.AppPaths.AssetsDir;
    public static string SettingsFile => Data.AppPaths.SettingsFile;

    public static void EnsureBaseDirectories() => Data.AppPaths.EnsureBaseDirectories();
}
