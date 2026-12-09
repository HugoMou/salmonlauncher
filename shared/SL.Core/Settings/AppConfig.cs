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
namespace SL.Core.Settings;

/// <summary>Theme preference. FollowSystem means follow the Windows light/dark system setting.</summary>
public enum ThemePref
{
    Dark = 0,
    Light = 1,
    FollowSystem = 2,
}

/// <summary>Business-layer configuration model (the only config shape visible to the presentation layer).</summary>
public sealed class AppConfig
{
    /// <summary>Black/white theme: FollowSystem (default) / Light / Dark.</summary>
    public ThemePref Theme { get; set; } = ThemePref.FollowSystem;

    public int TransferConcurrency { get; set; } = 6;

    /// <summary>Stage 5: the current offline account name (in-game player name).</summary>
    public string AccountName { get; set; } = "Rio";

    /// <summary>Account type: "offline" or "msa" (Microsoft premium; the session lives in the accounts\accounts.json store).</summary>
    public string AccountType { get; set; } = "offline";

    /// <summary>Multi-account: active account Id ("msa:&lt;uuid&gt;" / "offline:&lt;name&gt;"); an empty string means none is selected.</summary>
    public string ActiveAccountId { get; set; } = "";

    /// <summary>Game memory allocation (MB), range 512–32768</summary>
    public int MemoryMb { get; set; } = 4096;

    /// <summary>Extra JVM arguments (space-separated, inserted before the main class)</summary>
    public string JvmExtraArgs { get; set; } = "";

    /// <summary>用户手动指定的 JAVA_HOME；为空时自动探测（见 JavaFetch.EnsureJavaAsync）</summary>
    public string JavaHome { get; set; } = "";

    /// <summary>上次停留的页面 key；启动时回到这一页（为空则回启动面板）</summary>
    public string LastPageKey { get; set; } = "";

    /// <summary>Game window width (pixels)</summary>
    public int GameWidth { get; set; } = 854;

    /// <summary>Game window height (pixels)</summary>
    public int GameHeight { get; set; } = 480;

    /// <summary>Download source: "auto" (official primary + mirror fallback) / "bmclapi" (mirror first)</summary>
    public string DownloadSource { get; set; } = "auto";

    /// <summary>Use a China mirror for Modrinth (search and file downloads)</summary>
    public bool ModrinthMirror { get; set; } = true;

    /// <summary>Whether the user agreement has been read and accepted</summary>
    public bool TermsAccepted { get; set; }

    /// <summary>UI language: "auto" (follow the system) or zh-Hans / zh-Hant / en / ja</summary>
    public string Language { get; set; } = "auto";

    /// <summary>Whether the welcome page (first-run setup) has been completed; false after a fresh install or a data reset</summary>
    public bool OnboardingCompleted { get; set; }

    /// <summary>Launcher version whose release notes were last shown, so an update announcement appears once</summary>
    public string LastSeenVersion { get; set; } = "";

    /// <summary>
    /// Release tag already announced by the startup update check. Kept so a newer version is announced
    /// once instead of on every launch.
    /// </summary>
    public string LastUpdateNoticeTag { get; set; } = "";

    /// <summary>Check the project's GitHub releases for a newer launcher build at startup</summary>
    public bool CheckLauncherUpdateOnStart { get; set; } = true;

    /// <summary>Agreed version of the user agreement; a newer agreement asks the user to read it again</summary>
    public string TermsVersion { get; set; } = "";

    /// <summary>Instance selected by the user, shared by the launch panel and all instance pages</summary>
    public string ActiveInstanceId { get; set; } = "";

    /// <summary>Use Windows 11 Mica window backdrop when available; on by default for the modern look.</summary>
    public bool UseMicaBackdrop { get; set; } = true;

    /// <summary>Card / page transition animations (PCL-style micro interaction); on by default.</summary>
    public bool EnableCardAnimation { get; set; } = true;

    /// <summary>最近执行过的能力 id（新的在前，最多 12 条），功能中心据此显示「最近执行」。</summary>
    public List<string> RecentAbilities { get; set; } = [];

    /// <summary>收藏的能力 id（最多 50 条），功能中心与能力详情页据此显示「收藏」。</summary>
    public List<string> FavoriteAbilities { get; set; } = [];

    /// <summary>自定义导航栏设置：用户固定/隐藏/重排的页面 key 列表（顺序即优先级）。</summary>
    public List<string> CustomNavOrder { get; set; } = [];

    /// <summary>隐藏的导航项 key 列表。</summary>
    public List<string> HiddenNavItems { get; set; } = [];

    /// <summary>背景壁纸 id（"none" 或 ThemeWallpapers.Builtin 里的 id；"custom" 表示用 CustomWallpaperPath）。</summary>
    public string WallpaperId { get; set; } = "none";

    /// <summary>自定义背景壁纸的本地图片路径（WallpaperId == "custom" 时生效）。</summary>
    public string CustomWallpaperPath { get; set; } = "";

    /// <summary>强调色（"#RRGGBB"，默认鲑鱼色）。</summary>
    public string AccentColor { get; set; } = "#FA8072";
}

public interface ISettingsService
{
    /// <summary>Current configuration (modify in place through Update so that saving and change events are triggered)</summary>
    AppConfig Current { get; }

    /// <summary>Modify the configuration and persist it atomically; any field change raises Changed</summary>
    void Update(Action<AppConfig> mutate);

    event Action<AppConfig>? Changed;
}
