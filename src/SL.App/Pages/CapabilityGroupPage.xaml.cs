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
using SL.Core.Capabilities;

namespace SL.App.Pages;

/// <summary>分组页里的一行能力。</summary>
public sealed class GroupAbilityRow
{
    public GroupAbilityRow(CapabilityDescriptor descriptor)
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

    public string Detail => Descriptor.Id + " · " + ParamSummary;

    public string ParamSummary => Descriptor.Params.Count == 0
        ? Loc.T("无参数")
        : string.Join(" · ", Descriptor.Params.Select(p => p.Required ? p.Name + "*" : p.Name));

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

/// <summary>
/// 能力分组页：展示某一个分组（registry 里的 <c>Group</c>）下的全部能力，
/// 每个能力再进入各自的独立界面。
/// </summary>
public sealed partial class CapabilityGroupPage : Page
{
    private readonly ObservableCollection<GroupAbilityRow> _rows = [];
    private readonly List<GroupAbilityRow> _all = [];
    private string _group = string.Empty;

    public CapabilityGroupPage()
    {
        InitializeComponent();
        AbilityList.ItemsSource = _rows;
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        _group = ParseGroupKey(e.Parameter as string);
        LoadGroup();
    }

    /// <summary>从路由 key（<c>fn.group.&lt;group&gt;</c>）里取出分组 id。</summary>
    private static string ParseGroupKey(string? key)
    {
        if (string.IsNullOrWhiteSpace(key))
            return string.Empty;

        var text = key.Trim();

        if (text.StartsWith(PageCatalog.GroupRoutePrefix, StringComparison.OrdinalIgnoreCase))
            return text[PageCatalog.GroupRoutePrefix.Length..];

        if (text.StartsWith(PageCatalog.AbilityRoutePrefix, StringComparison.OrdinalIgnoreCase))
            return text[PageCatalog.AbilityRoutePrefix.Length..];

        return text;
    }

    private void LoadGroup()
    {
        _all.Clear();

        if (_group.Length == 0)
        {
            TitleText.Text = Loc.T("能力分组");
            GroupIdText.Text = Loc.T("未指定分组");
            CountText.Text = Loc.Count(0, "个能力");
            FeatureText.Text = Loc.Count(0, "个功能点");
            SubtitleText.Text = Loc.T("没有拿到分组参数，请从功能中心的分组卡片进入。");
            ShowEmpty(Loc.T("没有指定分组"), Loc.T("回到功能中心，点一个分组卡片再进来。"));
            FilterStatusText.Text = string.Empty;
            return;
        }

        IGrouping<string, CapabilityDescriptor>? found = null;

        try
        {
            found = CapabilityBridge.Registry.ByGroup()
                .FirstOrDefault(g => g.Key.Equals(_group, StringComparison.OrdinalIgnoreCase));
        }
        catch (Exception ex)
        {
            Core.Logging.AppLog.Warn("CapabilityGroup", "读取分组失败:" + ex.Message);
        }

        var groupName = CapabilityGroups.NameOf(_group);
        TitleText.Text = groupName;
        GroupIdText.Text = _group;
        SubtitleText.Text = Loc.T("该分组下的每个能力都有独立界面：编辑参数、试运行、执行并查看结果。");

        if (found is null)
        {
            CountText.Text = Loc.Count(0, "个能力");
            FeatureText.Text = Loc.Count(0, "个功能点");
            ShowEmpty(
                string.Format(Loc.T("没有找到分组「{0}」"), groupName),
                Loc.T("这个分组可能还没注册能力，回到功能中心看看其它分组。"));
            FilterStatusText.Text = string.Empty;
            return;
        }

        foreach (var descriptor in found.OrderBy(d => d.Name, StringComparer.CurrentCulture))
            _all.Add(new GroupAbilityRow(descriptor));

        CountText.Text = Loc.Count(_all.Count, "个能力");
        FeatureText.Text = Loc.Count(_all.Sum(r => r.Descriptor.VariantCount()), "个功能点");

        ApplyFilter(SearchBox.Text);
    }

    private void ApplyFilter(string keyword)
    {
        var text = keyword.Trim();
        _rows.Clear();

        foreach (var row in _all)
        {
            if (text.Length == 0 || Matches(row, text))
                _rows.Add(row);
        }

        if (_all.Count == 0)
        {
            ShowEmpty(
                Loc.T("该分组没有可用的能力"),
                Loc.T("换一个分组，或回到功能中心全局搜索。"));
            FilterStatusText.Text = string.Empty;
        }
        else if (_rows.Count == 0)
        {
            ShowEmpty(
                Loc.T("没有匹配的能力"),
                Loc.T("换个关键字，或清空搜索框查看全部。"));
            FilterStatusText.Text = Loc.T("0 项");
        }
        else
        {
            EmptyState.Visibility = Visibility.Collapsed;
            AbilityList.Visibility = Visibility.Visible;
            FilterStatusText.Text = _rows.Count == _all.Count
                ? string.Format(Loc.T("全部 {0} 项"), _all.Count)
                : string.Format(Loc.T("{0} / {1} 项"), _rows.Count, _all.Count);
        }
    }

    private static bool Matches(GroupAbilityRow row, string keyword)
    {
        var d = row.Descriptor;

        if (d.Id.Contains(keyword, StringComparison.OrdinalIgnoreCase)
            || d.Name.Contains(keyword, StringComparison.OrdinalIgnoreCase)
            || d.Description.Contains(keyword, StringComparison.OrdinalIgnoreCase)
            || d.Group.Contains(keyword, StringComparison.OrdinalIgnoreCase)
            || Loc.T(d.Name).Contains(keyword, StringComparison.OrdinalIgnoreCase)
            || Loc.T(d.Description).Contains(keyword, StringComparison.OrdinalIgnoreCase))
            return true;

        foreach (var param in d.Params)
        {
            if (param.Name.Contains(keyword, StringComparison.OrdinalIgnoreCase)
                || Loc.T(param.Description).Contains(keyword, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }

    private void ShowEmpty(string title, string description)
    {
        EmptyTitle.Text = title;
        EmptyDescription.Text = description;
        EmptyState.Visibility = Visibility.Visible;
        AbilityList.Visibility = Visibility.Collapsed;
    }

    private void OnSearchChanged(object sender, TextChangedEventArgs e)
        => ApplyFilter(SearchBox.Text);

    private void OnBack(object sender, RoutedEventArgs e)
        => AppServices.Nav.Navigate("tools.features");

    private void OnOpenAbility(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: GroupAbilityRow row })
            AppServices.Nav.Navigate(PageCatalog.AbilityRoutePrefix + row.Id);
    }
}
