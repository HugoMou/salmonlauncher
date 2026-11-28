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
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using SL.App.Infrastructure;
using SL.App.Localization;

namespace SL.App.Pages;

/// <summary>Appearance page: black / white theme (follow system by default), Mica backdrop and UI animations.</summary>
public sealed partial class AppearancePage : Page
{
    private bool _loading;

    public AppearancePage()
    {
        InitializeComponent();
        LoadConfig();
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        LoadConfig();
    }

    private void LoadConfig()
    {
        _loading = true;
        var c = AppServices.Settings.Current;

        ModeSystem.IsChecked = c.Theme == SL.Core.Settings.ThemePref.FollowSystem;
        ModeLight.IsChecked = c.Theme == SL.Core.Settings.ThemePref.Light;
        ModeDark.IsChecked = c.Theme == SL.Core.Settings.ThemePref.Dark;

        MicaToggle.IsOn = c.UseMicaBackdrop;
        AnimToggle.IsOn = c.EnableCardAnimation;

        UpdateThemeSummary(c);
        _loading = false;
    }

    /// <summary>Shows the currently active theme to confirm the switch result.</summary>
    private void UpdateThemeSummary(SL.Core.Settings.AppConfig c)
    {
        var mode = c.Theme switch
        {
            SL.Core.Settings.ThemePref.Light => Loc.T("浅色"),
            SL.Core.Settings.ThemePref.Dark => Loc.T("深色"),
            _ => Loc.T("跟随系统"),
        };
        ThemeCurrentText.Text = string.Format(Loc.T("当前主题：{0}"), mode);
    }

    private void OnModeChecked(object sender, RoutedEventArgs e)
    {
        if (_loading)
            return;
        var pref = ReferenceEquals(sender, ModeLight) ? SL.Core.Settings.ThemePref.Light
            : ReferenceEquals(sender, ModeDark) ? SL.Core.Settings.ThemePref.Dark
            : SL.Core.Settings.ThemePref.FollowSystem;
        AppServices.Settings.Update(c => c.Theme = pref);
        UpdateThemeSummary(AppServices.Settings.Current);
    }

    private void OnMicaToggled(object sender, RoutedEventArgs e)
    {
        if (_loading)
            return;
        AppServices.Settings.Update(c => c.UseMicaBackdrop = MicaToggle.IsOn);
    }

    private void OnAnimToggled(object sender, RoutedEventArgs e)
    {
        if (_loading)
            return;
        AppServices.Settings.Update(c => c.EnableCardAnimation = AnimToggle.IsOn);
    }
}
