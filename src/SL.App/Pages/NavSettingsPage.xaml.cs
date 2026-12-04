// SalmonLauncher (SL) — a Minecraft Java edition launcher
// Copyright (C) 2026 Hugo Mou
//
// This program is free software: you can redistribute it and/or modify it under
// the terms of the GNU General Public License as published by the Free Software
// Foundation, either version 3 of the License, or (at your option) any later version.
//
// This program is distributed in the hope that it will be useful, but WITHOUT ANY
// WARRANTY; without even the implied warranty of MERCHANTABILITY OR FITNESS FOR A
// PARTICULAR PURPOSE. See the GNU General Public License for more details.
//
// You should have received a copy of the GNU General Public License along with
// this program. If not, see <https://www.gnu.org/licenses/>.
//
// SPDX-License-Identifier: GPL-3.0-or-later
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using SL.App.Infrastructure;
using SL.App.Localization;
using SL.App.Navigation;
using SL.Core.Settings;

namespace SL.App.Pages;

/// <summary>Navigation bar customization page: pin, hide, reorder nav items.</summary>
public sealed partial class NavSettingsPage : Page
{
    private bool _loading;

    public NavSettingsPage()
    {
        InitializeComponent();
        LoadConfig();
    }

    protected override void OnNavigatedTo(Microsoft.UI.Xaml.Navigation.NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        LoadConfig();
    }

    private void LoadConfig()
    {
        _loading = true;

        var allItems = new List<NavItemViewModel>();
        foreach (var group in NavGroups.All)
        {
            foreach (var item in group.Items)
            {
                allItems.Add(new NavItemViewModel(item.Key, Loc.T(item.Label), item.Glyph));
                if (item.Children != null)
                {
                    foreach (var child in item.Children)
                        allItems.Add(new NavItemViewModel(child.Key, Loc.T(child.Label), child.Glyph));
                }
            }
        }

        var cfg = AppServices.Settings.Current;
        var customOrder = cfg.CustomNavOrder ?? [];
        var hidden = cfg.HiddenNavItems ?? [];

        // Build display list: custom order first (pinned), then remaining visible items
        var pinned = customOrder
            .Where(k => allItems.Any(i => i.Key == k) && !hidden.Contains(k))
            .Select(k => allItems.First(i => i.Key == k))
            .ToList();

        var remaining = allItems
            .Where(i => !customOrder.Contains(i.Key) && !hidden.Contains(i.Key))
            .ToList();

        var display = new List<NavItemViewModel>();
        display.AddRange(pinned);
        if (pinned.Count > 0 && remaining.Count > 0)
        {
            // Add a separator
            display.Add(new NavItemViewModel("---", Loc.T("─────────── 常用区结束 ───────────"), "\uE8EF") { CanPin = false, CanHide = false });
        }
        display.AddRange(remaining);

        NavList.ItemsSource = display;
        NavEmptyText.Visibility = display.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        // Hidden list
        var hiddenItems = hidden
            .Where(k => allItems.Any(i => i.Key == k))
            .Select(k => allItems.First(i => i.Key == k))
            .ToList();

        HiddenList.ItemsSource = hiddenItems;
        HiddenEmptyText.Visibility = hiddenItems.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        _loading = false;
    }

    private void OnPinClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is NavItemViewModel vm && !_loading)
        {
            var cfg = AppServices.Settings.Current;
            var order = new List<string>(cfg.CustomNavOrder ?? []);
            if (!order.Contains(vm.Key))
            {
                order.Insert(0, vm.Key);
                AppServices.Settings.Update(c => c.CustomNavOrder = order);
                LoadConfig();
            }
        }
    }

    private void OnHideClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is NavItemViewModel vm && !_loading)
        {
            var cfg = AppServices.Settings.Current;
            var hidden = new List<string>(cfg.HiddenNavItems ?? []);
            var order = new List<string>(cfg.CustomNavOrder ?? []);
            if (!hidden.Contains(vm.Key))
            {
                hidden.Add(vm.Key);
                order.Remove(vm.Key);
                AppServices.Settings.Update(c =>
                {
                    c.HiddenNavItems = hidden;
                    c.CustomNavOrder = order;
                });
                LoadConfig();
            }
        }
    }

    private void OnRestoreClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is NavItemViewModel vm && !_loading)
        {
            var cfg = AppServices.Settings.Current;
            var hidden = new List<string>(cfg.HiddenNavItems ?? []);
            hidden.Remove(vm.Key);
            AppServices.Settings.Update(c => c.HiddenNavItems = hidden);
            LoadConfig();
        }
    }

    private void OnResetClick(object sender, RoutedEventArgs e)
    {
        if (!_loading)
        {
            AppServices.Settings.Update(c =>
            {
                c.CustomNavOrder = [];
                c.HiddenNavItems = [];
            });
            LoadConfig();
        }
    }

    private sealed class NavItemViewModel
    {
        public string Key { get; }
        public string Label { get; }
        public string Glyph { get; }
        public bool CanPin { get; set; } = true;
        public bool CanHide { get; set; } = true;

        public NavItemViewModel(string key, string label, string glyph)
        {
            Key = key;
            Label = label;
            Glyph = glyph;
        }
    }
}