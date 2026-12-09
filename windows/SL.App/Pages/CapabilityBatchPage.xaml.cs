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
using System.ComponentModel;
using System.Runtime.CompilerServices;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using SL.App.Capabilities;
using SL.App.Infrastructure;
using SL.App.Localization;
using SL.App.Notify;
using SL.Core.Capabilities;
using SL.Core.Logging;

namespace SL.App.Pages;

/// <summary>
/// 批量执行页：从收藏或最近执行里挑一批能力，按顺序逐个调用（默认参数），可全程试运行。
/// </summary>
public sealed partial class CapabilityBatchPage : Page
{
    private readonly ObservableCollection<BatchRow> _rows = [];
    private bool _loaded;
    private bool _running;
    private bool _stopRequested;

    public CapabilityBatchPage()
    {
        InitializeComponent();
        BatchList.ItemsSource = _rows;
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);

        if (SourceBox.SelectedIndex < 0)
            SourceBox.SelectedIndex = 0;

        Reload();
    }

    private void Reload()
    {
        _rows.Clear();

        IReadOnlyList<CapabilityDescriptor> source;
        try
        {
            source = SourceBox.SelectedIndex == 1
                ? CapabilityBridge.RecentAbilities()
                : CapabilityBridge.FavoriteAbilities();
        }
        catch (Exception ex)
        {
            AppLog.Warn("CapabilityBatch", "读取执行来源失败:" + ex.Message);
            source = [];
        }

        foreach (var descriptor in source)
            _rows.Add(new BatchRow(descriptor));

        _loaded = true;
        RefreshListState();
    }
    private void RefreshListState()
    {
        var selected = _rows.Count(row => row.IsSelected);

        SourceStatusText.Text = string.Format(
            Loc.T("{0} 项 / 已选 {1} 项"),
            _rows.Count,
            selected);

        if (_rows.Count == 0)
        {
            EmptyTitle.Text = SourceBox.SelectedIndex == 1
                ? Loc.T("还没有最近执行")
                : Loc.T("还没有收藏");
            EmptyDescription.Text = SourceBox.SelectedIndex == 1
                ? Loc.T("先去执行几个能力，它们就会出现在这里。")
                : Loc.T("在能力详情页点「收藏」，它就会出现在这里。");
            EmptyState.Visibility = Visibility.Visible;
        }
        else
        {
            EmptyState.Visibility = Visibility.Collapsed;
        }

        if (!_running)
            StatusText.Text = _rows.Count == 0 ? Loc.T("还没有可执行的能力。") : Loc.T("还没有开始执行。");
    }

    private void OnSourceChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_loaded || _running)
            return;

        SummaryCard.Visibility = Visibility.Collapsed;
        Reload();
    }

    private void OnReload(object sender, RoutedEventArgs e)
    {
        if (_running)
            return;

        SummaryCard.Visibility = Visibility.Collapsed;
        Reload();
    }

    private void OnSelectAll(object sender, RoutedEventArgs e)
    {
        if (_running)
            return;

        foreach (var row in _rows)
            row.IsSelected = !row.NeedsArgs || row.Args is not null;

        RefreshListState();
    }

    private void OnSelectNone(object sender, RoutedEventArgs e)
    {
        if (_running)
            return;

        foreach (var row in _rows)
            row.IsSelected = false;

        RefreshListState();
    }

    private void OnStop(object sender, RoutedEventArgs e)
    {
        if (!_running)
            return;

        _stopRequested = true;
        StatusText.Text = Loc.T("正在停止：当前项结束后不再继续。");
    }

    private async void OnStart(object sender, RoutedEventArgs e)
    {
        if (_running)
            return;

        var plan = _rows.Where(row => row.IsSelected).ToList();
        if (plan.Count == 0)
        {
            AppServices.Notify.Publish(NotifyKind.Warning, Loc.T("先选中至少一项再开始执行。"));
            return;
        }

        _running = true;
        _stopRequested = false;
        BusyRing.IsActive = true;
        StopButton.IsEnabled = true;
        SourceBox.IsEnabled = false;

        var dryRun = DryRunSwitch.IsOn;
        var keepGoing = ContinueSwitch.IsOn;

        foreach (var row in _rows)
        {
            row.StatusText = row.IsSelected
                ? Loc.T("等待")
                : row.NeedsArgs && row.Args is null ? Loc.T("需填参数") : string.Empty;
        }

        int ok = 0, failed = 0, skipped = 0;

        try
        {
            for (var index = 0; index < plan.Count; index++)
            {
                var row = plan[index];

                if (_stopRequested)
                {
                    row.StatusText = Loc.T("跳过");
                    skipped++;
                    continue;
                }

                if (row.NeedsArgs && row.Args is null)
                {
                    row.StatusText = Loc.T("跳过：需填参数");
                    skipped++;
                    continue;
                }

                row.StatusText = Loc.T("执行中");
                StatusText.Text = string.Format(
                    Loc.T("正在执行 {0}/{1}：{2}"),
                    index + 1,
                    plan.Count,
                    row.Name);

                CapabilityResult result;
                try
                {
                    result = await CapabilityBridge.RunAsync(row.Descriptor, row.Args, dryRun);
                }
                catch (Exception ex)
                {
                    AppLog.Warn("CapabilityBatch", "批量执行失败:" + ex.Message);
                    result = CapabilityResult.Fail("BATCH_ERROR", ex.Message);
                }

                if (result.Ok)
                {
                    ok++;
                    row.StatusText = dryRun ? Loc.T("✓ 可执行") : Loc.T("✓ 成功");
                }
                else if (result.Code == "USER_CANCELLED")
                {
                    skipped++;
                    row.StatusText = Loc.T("取消");
                }
                else
                {
                    failed++;
                    row.StatusText = result.Code.Length > 0 ? "✗ " + result.Code : "✗ " + Loc.T("失败");

                    if (!keepGoing)
                    {
                        for (var rest = index + 1; rest < plan.Count; rest++)
                        {
                            plan[rest].StatusText = Loc.T("跳过");
                            skipped++;
                        }

                        break;
                    }
                }
            }
        }
        finally
        {
            _running = false;
            BusyRing.IsActive = false;
            StopButton.IsEnabled = false;
            SourceBox.IsEnabled = true;

            var attempted = ok + failed + skipped;
            SummaryText.Text = dryRun
                ? string.Format(Loc.T("试运行 {0} 项：{1} 可执行 / {2} 失败 / {3} 跳过"), attempted, ok, failed, skipped)
                : string.Format(Loc.T("实际执行 {0} 项：{1} 成功 / {2} 失败 / {3} 跳过"), attempted, ok, failed, skipped);

            SummaryDetailText.Text = dryRun
                ? Loc.T("试运行只计算不写数据；确认无误后关掉「仅试运行」再跑一次。")
                : Loc.T("每一项的结果都写进了执行历史，可在执行历史页复盘。");

            SummaryCard.Visibility = Visibility.Visible;
            RefreshListState();
            StatusText.Text = Loc.T("本轮执行结束。");

            AppServices.Notify.Publish(
                failed > 0 ? NotifyKind.Warning : NotifyKind.Info,
                failed > 0
                    ? string.Format(Loc.T("批量执行结束：{0} 项失败"), failed)
                    : Loc.T("批量执行结束"));
        }
    }

    private void OnBack(object sender, RoutedEventArgs e) => AppServices.Nav.Navigate("tools.features");

    /// <summary>批量列表中的一行：可勾选，并就地显示执行状态。</summary>
    private sealed class BatchRow : INotifyPropertyChanged
    {
        private bool _isSelected = true;
        private string _statusText = string.Empty;

        public BatchRow(CapabilityDescriptor descriptor)
        {
            Descriptor = descriptor;

            try
            {
                Preset = CapabilityPresets.Load(descriptor.Id).FirstOrDefault();
            }
            catch (Exception ex)
            {
                AppLog.Warn("CapabilityBatch", "读取参数预设失败:" + ex.Message);
            }

            NeedsArgs = descriptor.Params.Any(p => p.Required);
            _isSelected = !NeedsArgs || Preset is not null;
            _statusText = Preset is null && NeedsArgs ? Loc.T("需填参数") : string.Empty;
        }

        public CapabilityDescriptor Descriptor { get; }

        /// <summary>执行时使用的参数：优先用该能力最新保存的一份预设。</summary>
        public CapabilityPreset? Preset { get; }

        public Dictionary<string, string>? Args => Preset?.Args;

        /// <summary>该能力是否需要必填参数（没有预设时无法批量执行）。</summary>
        public bool NeedsArgs { get; }

        public string PresetText => Preset is not null
            ? string.Format(Loc.T("用预设「{0}」"), Preset.Name)
            : string.Empty;

        public string Glyph => CapabilityGroups.GlyphOf(Descriptor.Group);

        public string Name => Loc.T(Descriptor.Name);

        public string Id => Descriptor.Id;

        public string Detail => Descriptor.Id + " · "
            + (Descriptor.Params.Count == 0
                ? Loc.T("无参数")
                : string.Join(" · ", Descriptor.Params.Select(p => p.Required ? p.Name + "*" : p.Name)));

        public string VariantText => Loc.Count(Descriptor.VariantCount(), "变体");

        public bool IsSelected
        {
            get => _isSelected;
            set
            {
                if (_isSelected == value)
                    return;

                _isSelected = value;
                Raise();
            }
        }

        public string StatusText
        {
            get => _statusText;
            set
            {
                if (_statusText == value)
                    return;

                _statusText = value;
                Raise();
            }
        }

        public event PropertyChangedEventHandler? PropertyChanged;

        private void Raise([CallerMemberName] string? name = null)
            => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}
