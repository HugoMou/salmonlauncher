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
using SL.App.Dialogs;
using SL.App.Infrastructure;
using SL.App.Localization;
using SL.App.Navigation;
using SL.App.Notify;

namespace SL.App.Pages;

/// <summary>执行历史页里的一行记录。</summary>
public sealed class HistoryRow
{
    public HistoryRow(CapabilityRunRecord record)
    {
        Record = record;
    }

    public CapabilityRunRecord Record { get; }

    public string Name => string.IsNullOrWhiteSpace(Record.Name) ? Record.AbilityId : Record.Name;

    public string Detail
    {
        get
        {
            var parts = new List<string> { Record.AbilityId };

            if (!string.IsNullOrWhiteSpace(Record.Group))
                parts.Add(CapabilityGroups.NameOf(Record.Group));

            if (!string.IsNullOrWhiteSpace(Record.Code))
                parts.Add(Record.Code);

            if (!string.IsNullOrWhiteSpace(Record.Message))
                parts.Add(Record.Message);

            return string.Join(" · ", parts);
        }
    }

    public string Glyph => Record.DryRun ? "\uE9D9" : "\uE73E";

    public string TimeText => Record.At.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss");

    public string CostText => Record.DurationMs + " ms";

    public Visibility OkVisibility => Record.Ok ? Visibility.Visible : Visibility.Collapsed;

    public Visibility FailVisibility => Record.Ok ? Visibility.Collapsed : Visibility.Visible;

    public Visibility DryRunVisibility => Record.DryRun ? Visibility.Visible : Visibility.Collapsed;
}

/// <summary>
/// 执行历史页：按时间倒序展示最近的执行记录，可刷新、清空，也能直接回到对应能力的独立界面。
/// </summary>
public sealed partial class CapabilityHistoryPage : Page
{
    private readonly ObservableCollection<HistoryRow> _rows = [];

    public CapabilityHistoryPage()
    {
        InitializeComponent();
        HistoryList.ItemsSource = _rows;
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        Reload();
    }

    private void Reload()
    {
        _rows.Clear();

        var failed = 0;

        try
        {
            foreach (var record in CapabilityHistory.Load())
            {
                _rows.Add(new HistoryRow(record));

                if (!record.Ok)
                    failed++;
            }
        }
        catch (Exception ex)
        {
            SL.Core.Logging.AppLog.Warn("CapabilityHistoryPage", "读取执行历史失败:" + ex.Message);
        }

        TotalText.Text = _rows.Count + " " + Loc.T("条记录");
        OkText.Text = (_rows.Count - failed) + " " + Loc.T("条成功");
        FailText.Text = failed + " " + Loc.T("条失败");
        HintText.Text = string.Format(Loc.T("最多保留 {0} 条。"), CapabilityHistory.MaxRecords);
        EmptyState.Visibility = _rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnRefresh(object sender, RoutedEventArgs e) => Reload();

    private async void OnClear(object sender, RoutedEventArgs e)
    {
        var confirmed = await AppServices.Dialogs
            .ConfirmAsync(Loc.T("清空执行历史"), Loc.T("清空后这次记录无法恢复，确定继续？"), MsgMark.Warning)
            .ConfigureAwait(true);

        if (!confirmed)
            return;

        CapabilityHistory.Clear();
        Reload();
        AppServices.Notify.Publish(NotifyKind.Info, Loc.T("已清空执行历史"));
    }

    private void OnOpenRecord(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: HistoryRow row })
            return;

        AppServices.Nav.Navigate(PageCatalog.AbilityRoutePrefix + row.Record.AbilityId);
    }

    private void OnBack(object sender, RoutedEventArgs e) => AppServices.Nav.Navigate("tools.features");
}
