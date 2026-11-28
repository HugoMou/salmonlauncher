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
using SL.App.Notify;
using SL.Core.Capabilities;
using SL.Core.Instances;

namespace SL.App.Pages;

/// <summary>功能中心里的一行能力。</summary>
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

    public string Name => Descriptor.Name;
    public string Id => Descriptor.Id;

    public string Detail
    {
        get
        {
            var paramText = Descriptor.Params.Count == 0
                ? "无参数"
                : string.Join(" · ", Descriptor.Params.Select(p => p.Name));
            return Descriptor.Group + " / " + Descriptor.Id + " · " + paramText;
        }
    }

    public string VariantText => Descriptor.VariantCount() + " 变体";

    public string ActionText => Descriptor.Risk == CapabilityRisk.Safe
        ? Loc.T("执行")
        : Loc.T("确认执行");
}

/// <summary>功能中心：浏览与执行全部注册能力。</summary>
public sealed partial class FeatureCenterPage : Page
{
    private readonly ObservableCollection<AbilityRow> _rows = [];

    public FeatureCenterPage()
    {
        InitializeComponent();
        AbilityList.ItemsSource = _rows;
        Loaded += (_, _) => Reload();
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

        RefreshList(SearchBox.Text);
    }

    private void RefreshList(string keyword)
    {
        _rows.Clear();

        try
        {
            foreach (var descriptor in CapabilityBridge.Search(keyword, 400))
                _rows.Add(new AbilityRow(descriptor));
        }
        catch (Exception ex)
        {
            Core.Logging.AppLog.Warn("FeatureCenter", "搜索能力失败:" + ex.Message);
        }

        StatusText.Text = _rows.Count == 0
            ? Loc.T("没有匹配的能力 · 换个关键字试试")
            : string.Format(Loc.T("当前显示 {0} 个能力 · 点击右侧按钮直接执行"), _rows.Count);
    }

    private void OnSearchChanged(object sender, TextChangedEventArgs e)
        => RefreshList(SearchBox.Text);

    private void OnRefresh(object sender, RoutedEventArgs e) => Reload();

    private async void OnUndo(object sender, RoutedEventArgs e)
        => await CapabilityBridge.UndoLastAsync().ConfigureAwait(true);

    private async void OnRunAbility(object sender, RoutedEventArgs e)
    {
        if (sender is not Button button || button.Tag is not AbilityRow row)
            return;

        var descriptor = row.Descriptor;

        try
        {
            // 需要实例作用域的能力：自动补当前实例
            var args = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var param in descriptor.Params)
            {
                if (param.Name.Equals("instanceId", StringComparison.OrdinalIgnoreCase)
                    && param.DefaultValue.Length == 0)
                {
                    var instanceId = SL.App.Instances.InstanceContext.CurrentId;
                    if (instanceId.Length == 0)
                        instanceId = InstanceRegistry.Latest()?.InstanceId ?? "";
                    if (instanceId.Length > 0)
                        args["instanceId"] = instanceId;
                }
            }

            var result = await CapabilityBridge.RunAsync(descriptor, args).ConfigureAwait(true);

            if (!result.Ok && result.Code is "CAP_MISSING_ARG" or "INST_NO_SOURCE")
            {
                AppServices.Notify.Publish(NotifyKind.Info,
                    Loc.T("该能力需要更多参数，请在命令面板或对应页面执行。"));
            }
        }
        catch (Exception ex)
        {
            Core.Logging.AppLog.Error("FeatureCenter", ex);
            AppServices.Notify.Publish(NotifyKind.Error, ex.Message);
        }
    }
}