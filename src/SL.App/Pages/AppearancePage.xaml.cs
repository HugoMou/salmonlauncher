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

    private void OnRootLoaded(object sender, RoutedEventArgs e)
    {
        SubtitleText.Text = Loc.T("只提供黑、白两种主题,默认跟随系统;所有改动立即生效并自动保存。");
        ThemeTitleText.Text = Loc.T("主题");
        ThemeModeLabel.Text = Loc.T("主题模式");
        ModeSystem.Content = Loc.T("跟随系统");
        ModeLight.Content = Loc.T("浅色");
        ModeDark.Content = Loc.T("深色");
        ThemeHintText.Text = Loc.T("浅色即白色主题,深色即黑色主题;选「跟随系统」时随 Windows 的浅色/深色设置切换。");
        WindowBackdropLabel.Text = Loc.T("窗口背景");
        MicaTitleText.Text = Loc.T("云母材质 (Mica)");
        MicaDescText.Text = Loc.T("Windows 11 半透明云母背景，默认开启；关闭后使用不透明背景。");
        AnimationLabel.Text = Loc.T("界面动效");
        AnimTitleText.Text = Loc.T("卡片动效与页面转场");
        AnimDescText.Text = Loc.T("卡片悬停反馈与页面切换动画，默认开启；关闭后界面切换更直接。");

        MicaToggle.OnContent = Loc.T("开");
        MicaToggle.OffContent = Loc.T("关");
        AnimToggle.OnContent = Loc.T("开");
        AnimToggle.OffContent = Loc.T("关");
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
