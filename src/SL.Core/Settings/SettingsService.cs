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
using SL.Core.Boot;

namespace SL.Core.Settings;

/// <summary>
/// Settings service: wraps the atomic JSON store of the Data layer.
/// The UI and other modules always change configuration through this class, keeping persistence and change notification consistent.
/// </summary>
public sealed class SettingsService : ISettingsService
{
    private readonly Data.Settings.AppSettingsStore _store;
    private AppConfig _current;

    public event Action<AppConfig>? Changed;

    public SettingsService()
    {
        Boot.Runtime.EnsureBaseDirectories();
        _store = new Data.Settings.AppSettingsStore(Boot.Runtime.SettingsFile);
        _current = Map(_store.Load());
    }

    public AppConfig Current => _current;

    public void Update(Action<AppConfig> mutate)
    {
        AppConfig before = Clone(_current);
        mutate(_current);

        // atomic write (no fatal exception on failure, only a log entry: losing config must not interrupt the user operation)
        try
        {
            _store.Save(Map(_current));
        }
        catch (Exception ex)
        {
            Logging.AppLog.Error("Settings", ex);
        }

        if (!ConfigEquals(before, _current))
            Changed?.Invoke(_current);
    }

    private static AppConfig Map(Data.Settings.AppSettings s) => new()
    {
        Theme = s.ThemeMode switch
        {
            "light" => ThemePref.Light,
            "system" => ThemePref.FollowSystem,
            _ => ThemePref.Dark,
        },
        TransferConcurrency = Math.Clamp(s.TransferConcurrency, 2, 16),
        AccountName = string.IsNullOrWhiteSpace(s.AccountName) ? "Rio" : s.AccountName,
        AccountType = s.AccountType == "msa" ? "msa" : "offline",
        MemoryMb = Math.Clamp(s.MemoryMb, 512, 32768),
        JvmExtraArgs = s.JvmExtraArgs ?? "",
        JavaHome = s.JavaHome ?? "",
        LastPageKey = s.LastPageKey ?? "",
        GameWidth = Math.Clamp(s.GameWidth, 320, 7680),
        GameHeight = Math.Clamp(s.GameHeight, 240, 4320),
        DownloadSource = s.DownloadSource == "bmclapi" ? "bmclapi" : "auto",
        ModrinthMirror = s.ModrinthMirror,
        TermsAccepted = s.TermsAccepted,
        Language = string.IsNullOrWhiteSpace(s.Language) ? "auto" : s.Language,
        OnboardingCompleted = s.OnboardingCompleted,
        LastSeenVersion = s.LastSeenVersion ?? "",
        LastUpdateNoticeTag = s.LastUpdateNoticeTag ?? "",
        CheckLauncherUpdateOnStart = s.CheckLauncherUpdateOnStart,
        TermsVersion = s.TermsVersion ?? "",
        ActiveInstanceId = s.ActiveInstanceId ?? "",
        ActiveAccountId = s.ActiveAccountId ?? "",
        EnableCardAnimation = s.EnableCardAnimation,
        UseMicaBackdrop = s.UseMicaBackdrop,
        RecentAbilities = (s.RecentAbilities ?? []).Select(id => id ?? "").Where(id => id.Length > 0).Take(12).ToList(),
        FavoriteAbilities = (s.FavoriteAbilities ?? []).Select(id => id ?? "").Where(id => id.Length > 0).Take(50).ToList(),
        CustomNavOrder = (s.CustomNavOrder ?? []).Select(id => id ?? "").Where(id => id.Length > 0).ToList(),
        HiddenNavItems = (s.HiddenNavItems ?? []).Select(id => id ?? "").Where(id => id.Length > 0).ToList(),
        WallpaperId = s.WallpaperId ?? "none",
        CustomWallpaperPath = s.CustomWallpaperPath ?? "",
        AccentColor = s.AccentColor ?? "#FA8072",
    };

    private static Data.Settings.AppSettings Map(AppConfig c) => new()
    {
        ThemeMode = c.Theme switch
        {
            ThemePref.Light => "light",
            ThemePref.FollowSystem => "system",
            _ => "dark",
        },
        TransferConcurrency = Math.Clamp(c.TransferConcurrency, 2, 16),
        AccountName = c.AccountName,
        AccountType = c.AccountType,
        MemoryMb = Math.Clamp(c.MemoryMb, 512, 32768),
        JvmExtraArgs = c.JvmExtraArgs,
        JavaHome = c.JavaHome,
        LastPageKey = c.LastPageKey,
        GameWidth = Math.Clamp(c.GameWidth, 320, 7680),
        GameHeight = Math.Clamp(c.GameHeight, 240, 4320),
        DownloadSource = c.DownloadSource,
        ModrinthMirror = c.ModrinthMirror,
        TermsAccepted = c.TermsAccepted,
        Language = c.Language,
        OnboardingCompleted = c.OnboardingCompleted,
        LastSeenVersion = c.LastSeenVersion,
        LastUpdateNoticeTag = c.LastUpdateNoticeTag,
        CheckLauncherUpdateOnStart = c.CheckLauncherUpdateOnStart,
        TermsVersion = c.TermsVersion,
        ActiveInstanceId = c.ActiveInstanceId,
        ActiveAccountId = c.ActiveAccountId,
        EnableCardAnimation = c.EnableCardAnimation,
        UseMicaBackdrop = c.UseMicaBackdrop,
        RecentAbilities = (c.RecentAbilities ?? []).Take(12).ToList(),
        FavoriteAbilities = (c.FavoriteAbilities ?? []).Take(50).ToList(),
        CustomNavOrder = c.CustomNavOrder,
        HiddenNavItems = c.HiddenNavItems,
        WallpaperId = c.WallpaperId,
        CustomWallpaperPath = c.CustomWallpaperPath,
        AccentColor = c.AccentColor,
    };

    private static AppConfig Clone(AppConfig c) => new()
    {
        Theme = c.Theme,
        TransferConcurrency = c.TransferConcurrency,
        AccountName = c.AccountName,
        AccountType = c.AccountType,
        MemoryMb = c.MemoryMb,
        JvmExtraArgs = c.JvmExtraArgs,
        JavaHome = c.JavaHome,
        LastPageKey = c.LastPageKey,
        GameWidth = c.GameWidth,
        GameHeight = c.GameHeight,
        DownloadSource = c.DownloadSource,
        ModrinthMirror = c.ModrinthMirror,
        TermsAccepted = c.TermsAccepted,
        Language = c.Language,
        OnboardingCompleted = c.OnboardingCompleted,
        LastSeenVersion = c.LastSeenVersion,
        LastUpdateNoticeTag = c.LastUpdateNoticeTag,
        CheckLauncherUpdateOnStart = c.CheckLauncherUpdateOnStart,
        TermsVersion = c.TermsVersion,
        ActiveInstanceId = c.ActiveInstanceId,
        ActiveAccountId = c.ActiveAccountId,
        EnableCardAnimation = c.EnableCardAnimation,
        UseMicaBackdrop = c.UseMicaBackdrop,
        RecentAbilities = (c.RecentAbilities ?? []).Take(12).ToList(),
        FavoriteAbilities = (c.FavoriteAbilities ?? []).Take(50).ToList(),
        CustomNavOrder = c.CustomNavOrder,
        HiddenNavItems = c.HiddenNavItems,
        WallpaperId = c.WallpaperId,
        CustomWallpaperPath = c.CustomWallpaperPath,
        AccentColor = c.AccentColor,
    };

    private static bool ConfigEquals(AppConfig a, AppConfig b)
        => a.Theme == b.Theme
           && a.TransferConcurrency == b.TransferConcurrency
           && a.AccountName == b.AccountName
           && a.AccountType == b.AccountType
           && a.ActiveAccountId == b.ActiveAccountId
           && a.MemoryMb == b.MemoryMb
           && a.JvmExtraArgs == b.JvmExtraArgs
           && a.JavaHome == b.JavaHome
           && a.LastPageKey == b.LastPageKey
           && a.GameWidth == b.GameWidth
           && a.GameHeight == b.GameHeight
           && a.DownloadSource == b.DownloadSource
           && a.ModrinthMirror == b.ModrinthMirror
           && a.TermsAccepted == b.TermsAccepted
           && a.Language == b.Language
           && a.OnboardingCompleted == b.OnboardingCompleted
           && a.LastSeenVersion == b.LastSeenVersion
           && a.LastUpdateNoticeTag == b.LastUpdateNoticeTag
           && a.CheckLauncherUpdateOnStart == b.CheckLauncherUpdateOnStart
           && a.TermsVersion == b.TermsVersion
           && a.ActiveInstanceId == b.ActiveInstanceId
           && a.ActiveAccountId == b.ActiveAccountId
           && a.EnableCardAnimation == b.EnableCardAnimation
           && a.UseMicaBackdrop == b.UseMicaBackdrop
           && Enumerable.SequenceEqual(a.CustomNavOrder ?? [], b.CustomNavOrder ?? [])
           && Enumerable.SequenceEqual(a.HiddenNavItems ?? [], b.HiddenNavItems ?? [])
            && a.WallpaperId == b.WallpaperId
            && a.CustomWallpaperPath == b.CustomWallpaperPath
            && a.AccentColor == b.AccentColor;
}
