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
using System.Collections.ObjectModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using SL.App.Capabilities;
using SL.App.Infrastructure;
using SL.App.Localization;
using SL.App.Navigation;
using SL.App.Notify;
using SL.Core.Capabilities;

namespace SL.App.Pages;

/// <summary>
/// 收藏页：把收藏的能力单独做成一个常驻入口，可搜索、打开、取消收藏与一键清空。
/// </summary>
public sealed partial class FavoritesPage : Page
{
    private readonly ObservableCollection<GroupAbilityRow> _rows = [];
    private readonly List<GroupAbilityRow> _all = [];
    private bool _loaded;

    public FavoritesPage()
    {
        InitializeComponent();
        FavoriteList.ItemsSource = _rows;
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        Reload();
    }

    private void Reload()
    {
        _all.Clear();

        try
        {
            foreach (var descriptor in CapabilityBridge.FavoriteAbilities())
                _all.Add(new GroupAbilityRow(descriptor));
        }
        catch (Exception ex)
        {
            SL.Core.Logging.AppLog.Warn("FavoritesPage", "读取收藏失败:" + ex.Message);
        }

        _loaded = true;
        ApplyFilter();
    }

    private void ApplyFilter()
    {
        var keyword = SearchBox.Text.Trim();

        _rows.Clear();

        foreach (var row in _all)
        {
            if (keyword.Length > 0 && !Matches(row, keyword))
                continue;

            _rows.Add(row);
        }

        var groups = _all
            .Select(row => row.Descriptor.Group)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Count();

        CountText.Text = Loc.Count(_all.Count, "个收藏");
        GroupCountText.Text = Loc.Count(groups, "个分组");

        if (_all.Count == 0)
        {
            EmptyTitle.Text = Loc.T("还没有收藏");
            EmptyDescription.Text = Loc.T("在能力详情页点「收藏」，它就会出现在这里。");
            EmptyState.Visibility = Visibility.Visible;
            FilterStatusText.Text = string.Empty;
            return;
        }

        if (_rows.Count == 0)
        {
            EmptyTitle.Text = Loc.T("没有匹配的收藏");
            EmptyDescription.Text = Loc.T("换个关键字试试，或清空搜索框。");
            EmptyState.Visibility = Visibility.Visible;
        }
        else
        {
            EmptyState.Visibility = Visibility.Collapsed;
        }

        FilterStatusText.Text = string.Format(Loc.T("{0} / {1} 项"), _rows.Count, _all.Count);
    }

    private static bool Matches(GroupAbilityRow row, string keyword)
        => row.Name.Contains(keyword, StringComparison.OrdinalIgnoreCase)
            || row.Id.Contains(keyword, StringComparison.OrdinalIgnoreCase)
            || row.Descriptor.Group.Contains(keyword, StringComparison.OrdinalIgnoreCase)
            || row.Descriptor.Description.Contains(keyword, StringComparison.OrdinalIgnoreCase)
            || Loc.T(row.Descriptor.Description).Contains(keyword, StringComparison.OrdinalIgnoreCase);

    private void OnSearchChanged(object sender, TextChangedEventArgs e)
    {
        if (_loaded)
            ApplyFilter();
    }

    private void OnOpenAbility(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: GroupAbilityRow row })
            return;

        AppServices.Nav.Navigate(PageCatalog.AbilityRoutePrefix + row.Id);
    }

    private void OnUnfavorite(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: GroupAbilityRow row })
            return;

        CapabilityBridge.ToggleFavorite(row.Id);
        Reload();
        AppServices.Notify.Publish(NotifyKind.Info, Loc.T("已取消收藏"));
    }

    private void OnClearFavorites(object sender, RoutedEventArgs e)
    {
        if (_all.Count == 0)
            return;

        CapabilityBridge.ClearFavorites();
        SearchBox.Text = string.Empty;
        Reload();
        AppServices.Notify.Publish(NotifyKind.Info, Loc.T("已清空收藏"));
    }

    private void OnBack(object sender, RoutedEventArgs e) => AppServices.Nav.Navigate("tools.features");
}
