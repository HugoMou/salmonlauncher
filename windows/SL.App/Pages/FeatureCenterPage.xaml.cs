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

/// <summary>功能中心搜索结果里的一行能力。</summary>
public sealed class AbilityRow
{
    public AbilityRow(CapabilityDescriptor descriptor)
    {
        Descriptor = descriptor;
        Glyph = descriptor.Risk switch
        {
            CapabilityRisk.Destructive => "\uE74D",
            CapabilityRisk.Confirm => "\uE7BA",
            _ => "\uE73E",
        };
    }

    public CapabilityDescriptor Descriptor { get; }
    public string Glyph { get; }

    public string Name => Loc.T(Descriptor.Name);
    public string Id => Descriptor.Id;

    public string Detail
    {
        get
        {
            var paramText = Descriptor.Params.Count == 0
                ? Loc.T("无参数")
                : string.Join(" · ", Descriptor.Params.Select(p => p.Name));
            var groupName = CapabilityGroups.NameOf(Descriptor.Group);
            return groupName + " · " + Descriptor.Id + " · " + paramText;
        }
    }

    public string VariantText => Loc.Count(Descriptor.VariantCount(), "变体");

    public Visibility SafeVisibility => Descriptor.Risk == CapabilityRisk.Safe
        ? Visibility.Visible
        : Visibility.Collapsed;

    public Visibility ConfirmVisibility => Descriptor.Risk == CapabilityRisk.Confirm
        ? Visibility.Visible
        : Visibility.Collapsed;

    public Visibility DestructiveVisibility => Descriptor.Risk == CapabilityRisk.Destructive
        ? Visibility.Visible
        : Visibility.Collapsed;
}

/// <summary>功能中心里的一个分组入口卡片。</summary>
public sealed class GroupCard
{
    public GroupCard(string group, int abilities, int features)
    {
        Group = group;
        Name = CapabilityGroups.NameOf(group);
        Glyph = CapabilityGroups.GlyphOf(group);
        Subtitle = Loc.Count(abilities, "个能力") + " · " + Loc.Count(features, "个功能点");
    }

    public string Group { get; }
    public string Name { get; }
    public string Glyph { get; }
    public string Subtitle { get; }
}

/// <summary>
/// 功能中心 Hub：只做目录、统计与全局搜索，不再平铺全部能力。
/// 每个分组进入 <see cref="CapabilityGroupPage"/>，每个能力进入 <see cref="CapabilityDetailPage"/>。
/// </summary>
public sealed partial class FeatureCenterPage : Page
{
    private readonly ObservableCollection<AbilityRow> _rows = [];
    private readonly ObservableCollection<AbilityRow> _recent = [];
    private readonly ObservableCollection<AbilityRow> _favorites = [];
    private readonly ObservableCollection<GroupCard> _groups = [];

    public FeatureCenterPage()
    {
        InitializeComponent();
        AbilityList.ItemsSource = _rows;
        RecentList.ItemsSource = _recent;
        FavoriteList.ItemsSource = _favorites;
        GroupList.ItemsSource = _groups;
        // 首次载入由 OnNavigatedTo 统一驱动，避免首次进入时重复遍历注册表。
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        Reload();
    }

    private void Reload()
    {
        try
        {
            var stats = CapabilityBridge.Stats();
            ExecutorCountText.Text = stats.Executors.ToString();
            AbilityCountText.Text = stats.Abilities.ToString();
            FeatureCountText.Text = stats.Features.ToString();
        }
        catch (Exception ex)
        {
            Core.Logging.AppLog.Warn("FeatureCenter", "读取能力统计失败:" + ex.Message);
        }

        RebuildGroups();
        RebuildFavorites();
        RebuildRecent();
        RefreshSearch(SearchBox.Text);
    }

    /// <summary>「收藏」只在有记录时出现；已被移除的能力会被跳过。</summary>
    private void RebuildFavorites()
    {
        _favorites.Clear();

        try
        {
            foreach (var descriptor in CapabilityBridge.FavoriteAbilities())
                _favorites.Add(new AbilityRow(descriptor));
        }
        catch (Exception ex)
        {
            Core.Logging.AppLog.Warn("FeatureCenter", "读取收藏失败:" + ex.Message);
        }

        FavoriteCard.Visibility = _favorites.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        FavoriteStatusText.Text = _favorites.Count == 0
            ? string.Empty
            : string.Format(Loc.T("{0} / {1} 项"), _favorites.Count, CapabilityBridge.MaxFavorite);
    }

    private void OnOpenFavorites(object sender, RoutedEventArgs e) => AppServices.Nav.Navigate("tools.favorites");

    private void OnClearFavorites(object sender, RoutedEventArgs e)
    {
        CapabilityBridge.ClearFavorites();
        RebuildFavorites();
        AppServices.Notify.Publish(NotifyKind.Info, Loc.T("已清空收藏"));
    }

    /// <summary>「最近执行」只在有记录时出现；记录里已被移除的能力会被跳过。</summary>
    private void RebuildRecent()
    {
        _recent.Clear();

        try
        {
            foreach (var descriptor in CapabilityBridge.RecentAbilities())
                _recent.Add(new AbilityRow(descriptor));
        }
        catch (Exception ex)
        {
            Core.Logging.AppLog.Warn("FeatureCenter", "读取最近执行失败:" + ex.Message);
        }

        RecentCard.Visibility = _recent.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        RecentStatusText.Text = _recent.Count == 0
            ? string.Empty
            : string.Format(Loc.T("{0} / {1} 项"), _recent.Count, CapabilityBridge.MaxRecent);
    }

    private void OnOpenRecent(object sender, RoutedEventArgs e) => AppServices.Nav.Navigate("tools.recent");

    private void OnOpenBatch(object sender, RoutedEventArgs e) => AppServices.Nav.Navigate("tools.batch");

    private void OnClearRecent(object sender, RoutedEventArgs e)
    {
        CapabilityBridge.ClearRecent();
        RebuildRecent();
        AppServices.Notify.Publish(NotifyKind.Info, Loc.T("已清空最近执行"));
    }

    private void RebuildGroups()
    {
        _groups.Clear();

        try
        {
            var groups = CapabilityBridge.Registry.ByGroup()
                .Select(g => new
                {
                    Group = g.Key,
                    Abilities = g.Count(),
                    Features = g.Sum(d => d.VariantCount()),
                })
                .OrderBy(g => CapabilityGroups.OrderOf(g.Group))
                .ThenBy(g => CapabilityGroups.NameOf(g.Group), StringComparer.CurrentCulture)
                .ToList();

            foreach (var group in groups)
                _groups.Add(new GroupCard(group.Group, group.Abilities, group.Features));
        }
        catch (Exception ex)
        {
            Core.Logging.AppLog.Warn("FeatureCenter", "读取能力分组失败:" + ex.Message);
        }
    }

    private void RefreshSearch(string keyword)
    {
        var text = keyword.Trim();

        if (text.Length == 0)
        {
            _rows.Clear();
            SearchResultCard.Visibility = Visibility.Collapsed;
            GroupSection.Visibility = Visibility.Visible;
            StatusText.Text = string.Format(Loc.T("共 {0} 个分组"), _groups.Count);
            return;
        }

        _rows.Clear();

        try
        {
            foreach (var descriptor in CapabilityBridge.Search(text, 100))
                _rows.Add(new AbilityRow(descriptor));
        }
        catch (Exception ex)
        {
            Core.Logging.AppLog.Warn("FeatureCenter", "搜索能力失败:" + ex.Message);
        }

        SearchResultCard.Visibility = Visibility.Visible;
        GroupSection.Visibility = Visibility.Collapsed;
        StatusText.Text = _rows.Count == 0
            ? Loc.T("没有匹配的能力")
            : string.Format(Loc.T("找到 {0} 个能力"), _rows.Count);
    }

    private void OnSearchChanged(object sender, TextChangedEventArgs e)
        => RefreshSearch(SearchBox.Text);

    private void OnRefresh(object sender, RoutedEventArgs e) => Reload();

    private void OnOpenHistory(object sender, RoutedEventArgs e) => AppServices.Nav.Navigate("tools.history");

    private async void OnUndo(object sender, RoutedEventArgs e)
    {
        UndoButton.IsEnabled = false;

        try
        {
            // CapabilityBridge 内部已经给出成功/无操作的通知
            await CapabilityBridge.UndoLastAsync().ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            Core.Logging.AppLog.Error("FeatureCenter", ex);
            AppServices.Notify.Publish(NotifyKind.Error, ex.Message);
        }
        finally
        {
            UndoButton.IsEnabled = true;
        }
    }

    private void OnOpenGroup(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string group } && group.Length > 0)
            AppServices.Nav.Navigate(PageCatalog.GroupRoutePrefix + group);
    }

    private void OnOpenAbility(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: AbilityRow row })
            AppServices.Nav.Navigate(PageCatalog.AbilityRoutePrefix + row.Id);
    }

    private void OnSearchItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is AbilityRow row)
            AppServices.Nav.Navigate(PageCatalog.AbilityRoutePrefix + row.Id);
    }
}
