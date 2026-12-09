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

namespace SL.App.Pages;

/// <summary>
/// 最近执行页：把「最近执行」卡片拆成独立页面，可搜索、打开、收藏与清空。
/// </summary>
public sealed partial class RecentPage : Page
{
    private readonly ObservableCollection<GroupAbilityRow> _rows = [];
    private readonly List<GroupAbilityRow> _all = [];
    private bool _loaded;

    public RecentPage()
    {
        InitializeComponent();
        RecentList.ItemsSource = _rows;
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
            foreach (var descriptor in CapabilityBridge.RecentAbilities())
                _all.Add(new GroupAbilityRow(descriptor));
        }
        catch (Exception ex)
        {
            SL.Core.Logging.AppLog.Warn("RecentPage", "读取最近执行失败:" + ex.Message);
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

        CountText.Text = Loc.Count(_all.Count, "项");
        SlotText.Text = _all.Count + " / " + CapabilityBridge.MaxRecent;
        FilterStatusText.Text = _all.Count == 0
            ? string.Empty
            : string.Format(Loc.T("{0} / {1} 项"), _rows.Count, _all.Count);

        if (_all.Count == 0)
        {
            EmptyTitle.Text = Loc.T("还没有最近执行");
            EmptyDescription.Text = Loc.T("在能力详情页执行一次，这里就会记下它。");
            EmptyState.Visibility = Visibility.Visible;
            return;
        }

        if (_rows.Count == 0)
        {
            EmptyTitle.Text = Loc.T("没有匹配的记录");
            EmptyDescription.Text = Loc.T("换个关键字试试，或清空搜索框。");
            EmptyState.Visibility = Visibility.Visible;
        }
        else
        {
            EmptyState.Visibility = Visibility.Collapsed;
        }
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

    private void OnFavorite(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: GroupAbilityRow row })
            return;

        if (CapabilityBridge.IsFavorite(row.Id))
        {
            AppServices.Notify.Publish(NotifyKind.Info, Loc.T("已加入收藏"));
            return;
        }

        CapabilityBridge.ToggleFavorite(row.Id);
        AppServices.Notify.Publish(NotifyKind.Info, Loc.T("已加入收藏"));
    }

    private void OnClearRecent(object sender, RoutedEventArgs e)
    {
        if (_all.Count == 0)
            return;

        CapabilityBridge.ClearRecent();
        SearchBox.Text = string.Empty;
        Reload();
        AppServices.Notify.Publish(NotifyKind.Info, Loc.T("已清空最近执行"));
    }

    private void OnOpenHistory(object sender, RoutedEventArgs e) => AppServices.Nav.Navigate("tools.history");

    private void OnBack(object sender, RoutedEventArgs e) => AppServices.Nav.Navigate("tools.features");
}
