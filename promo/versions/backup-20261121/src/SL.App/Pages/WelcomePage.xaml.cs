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
using SL.App.Settings;
using SL.Core.Boot;

namespace SL.App.Pages;

/// <summary>首次启动引导页：语言、主题、首个实例引导。</summary>
public sealed partial class WelcomePage : Page
{
    public WelcomePage()
    {
        InitializeComponent();
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
    }

    private void OnSkip(object sender, RoutedEventArgs e)
    {
        AppServices.Settings.Current.OnboardingCompleted = true;
        AppServices.Notify.Publish(NotifyKind.Info, Loc.T("欢迎使用 SalmonLauncher"));
        AppServices.Nav.Navigate("launch.home");
    }

    private void OnGetStarted(object sender, RoutedEventArgs e)
    {
        AppServices.Settings.Current.OnboardingCompleted = true;
        AppServices.Notify.Publish(NotifyKind.Info, Loc.T("欢迎使用 SalmonLauncher"));
        AppServices.Nav.Navigate("dl.game");
    }
}
