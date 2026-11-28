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

namespace SL.App.Pages;

/// <summary>Download settings page: download concurrency and Modrinth mirror preference.</summary>
public sealed partial class DownloadSettingsPage : Page
{
    private bool _loading;

    public DownloadSettingsPage()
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
        ConcurrencyBox.Value = c.TransferConcurrency;
        MirrorToggle.IsOn = c.ModrinthMirror;
        _loading = false;
    }

    private void OnConcurrencyChanged(NumberBox sender, NumberBoxValueChangedEventArgs args)
    {
        if (_loading || double.IsNaN(args.NewValue))
            return;
        AppServices.Settings.Update(c => c.TransferConcurrency = (int)Math.Clamp(args.NewValue, 2, 16));
    }

    private void OnMirrorToggled(object sender, RoutedEventArgs e)
    {
        if (_loading)
            return;
        AppServices.Settings.Update(c => c.ModrinthMirror = MirrorToggle.IsOn);
    }
}
