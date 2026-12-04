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
namespace SL.Data.Settings;

using SL.Data.Storage;

/// <summary>Data carrier for global settings (kept independent from the business-layer config model so fields can evolve).</summary>
public class AppSettings
{
    /// <summary>"dark" | "light" | "system"</summary>
    public string ThemeMode { get; set; } = "system";



    /// <summary>Maximum download concurrency</summary>
    public int TransferConcurrency { get; set; } = 6;

    /// <summary>Phase 5: offline account name (in-game player name)</summary>
    public string AccountName { get; set; } = "Rio";

    /// <summary>Account type: "offline" / "msa" (Microsoft account).</summary>
    public string AccountType { get; set; } = "offline";

    /// <summary>Game memory allocation (MB)</summary>
    public int MemoryMb { get; set; } = 4096;

    /// <summary>Extra JVM arguments (space-separated, inserted before the main class)</summary>
    public string JvmExtraArgs { get; set; } = "";

    /// <summary>User-chosen JAVA_HOME; empty means auto-detect.</summary>
    public string JavaHome { get; set; } = "";

    /// <summary>Page key the user last stayed on; used to restore the landing page.</summary>
    public string LastPageKey { get; set; } = "";

    /// <summary>Game window width (pixels)</summary>
    public int GameWidth { get; set; } = 854;

    /// <summary>Game window height (pixels)</summary>
    public int GameHeight { get; set; } = 480;

    /// <summary>Download source: "auto" (official primary source + mirror fallback) / "bmclapi" (mirror preferred)</summary>
    public string DownloadSource { get; set; } = "auto";

    /// <summary>Use the domestic mirror for Modrinth (search and file downloads)</summary>
    public bool ModrinthMirror { get; set; } = true;

    /// <summary>Whether the user agreement has been read and accepted</summary>
    public bool TermsAccepted { get; set; }

    /// <summary>UI language: "auto" (follow the system) or zh-Hans / zh-Hant / en / ja</summary>
    public string Language { get; set; } = "auto";

    /// <summary>Whether onboarding (first-run setup) has completed; reset to false after clearing data to run the guide again</summary>
    public bool OnboardingCompleted { get; set; }

    /// <summary>Launcher version whose release notes were last shown</summary>
    public string? LastSeenVersion { get; set; }

    /// <summary>
    /// Release tag already announced by the startup update check, so the same version is never
    /// announced again on every launch.
    /// </summary>
    public string? LastUpdateNoticeTag { get; set; }

    /// <summary>Check GitHub releases for a newer launcher build at startup</summary>
    public bool CheckLauncherUpdateOnStart { get; set; } = true;

    /// <summary>Version of the user agreement the user accepted</summary>
    public string? TermsVersion { get; set; }

    /// <summary>Currently selected instance, shared across pages</summary>
    public string? ActiveInstanceId { get; set; }

    /// <summary>Currently selected account ("msa:&lt;uuid&gt;" / "offline:&lt;name&gt;"); empty means none</summary>
    public string? ActiveAccountId { get; set; }

    /// <summary>Card / page transition animations (PCL-style micro interaction); on by default.</summary>
    public bool EnableCardAnimation { get; set; } = true;

    /// <summary>最近执行过的能力 id（新的在前，最多 12 条）</summary>
    public List<string> RecentAbilities { get; set; } = [];

    /// <summary>收藏的能力 id（最多 50 条）</summary>
    public List<string> FavoriteAbilities { get; set; } = [];

    /// <summary>Use Windows 11 Mica window backdrop when available; on by default for the modern look.</summary>
    public bool UseMicaBackdrop { get; set; } = true;

    /// <summary>自定义导航栏设置：用户固定/隐藏/重排的页面 key 列表（顺序即优先级）。</summary>
    public List<string> CustomNavOrder { get; set; } = [];

    /// <summary>隐藏的导航项 key 列表。</summary>
    public List<string> HiddenNavItems { get; set; } = [];

    /// <summary>背景壁纸 id（"none" 或内置壁纸 id；"custom" 表示用 CustomWallpaperPath）。</summary>
    public string? WallpaperId { get; set; }

    /// <summary>自定义背景壁纸的本地图片路径（WallpaperId == "custom" 时生效）。</summary>
    public string? CustomWallpaperPath { get; set; }

    /// <summary>强调色（"#RRGGBB"）。</summary>
    public string? AccentColor { get; set; }
}

/// <summary>Read/write entry point for the settings file (atomic persistence).</summary>
public sealed class AppSettingsStore
{
    private readonly string _path;

    public AppSettingsStore(string path) => _path = path;

    public AppSettings Load() => AtomicJsonFile.Load<AppSettings>(_path);

    public void Save(AppSettings settings) => AtomicJsonFile.Save(_path, settings);
}
