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

/// <summary>Language page: UI language selection, applied immediately without a restart.</summary>
public sealed partial class LanguagePage : Page
{
    private bool _loading;

    public LanguagePage()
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

        LanguageBox.ItemsSource = Loc.Languages
            .Select(l => l.Code == Loc.AutoCode
                ? $"{l.Name} ({Loc.DisplayName(Loc.DetectSystem())})"
                : l.Name)
            .ToList();
        var langIndex = 0;
        for (var i = 0; i < Loc.Languages.Count; i++)
        {
            if (Loc.Languages[i].Code == c.Language)
            {
                langIndex = i;
                break;
            }
        }
        LanguageBox.SelectedIndex = langIndex;
        _loading = false;
    }

    /// <summary>Switch UI language: save settings and refresh the whole visual tree in place (menus / pages / tooltips).</summary>
    private void OnLanguageChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || LanguageBox.SelectedIndex < 0 || LanguageBox.SelectedIndex >= Loc.Languages.Count)
            return;

        var code = Loc.Languages[LanguageBox.SelectedIndex].Code;
        if (code == AppServices.Settings.Current.Language)
            return;

        AppServices.Settings.Update(c => c.Language = code);
        Loc.SwitchTo(code, App.Window.Content as DependencyObject);
    }
}
