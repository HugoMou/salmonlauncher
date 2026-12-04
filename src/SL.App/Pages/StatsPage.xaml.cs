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
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using SL.App.Infrastructure;
using SL.App.Notify;
using SL.Core.Capabilities.Executors;
using SL.App.Localization;
using SL.Core.Logging;

namespace SL.App.Pages;

/// <summary>
/// 运行统计页：每个实例的磁盘占用分解、游玩时长、会话次数与日志健康度。
/// 数据全部来自 <see cref="StatStore"/>，不额外落盘。
/// </summary>
public sealed partial class StatsPage : Page
{
    private readonly ObservableCollection<StatRow> _rows = [];
    private bool _busy;

    public StatsPage()
    {
        InitializeComponent();
        StatsList.ItemsSource = _rows;
        Loaded += (_, _) => _ = LoadAsync();
    }

    private async void OnRefresh(object sender, RoutedEventArgs e) => await LoadAsync();

    private async Task LoadAsync()
    {
        if (_busy)
            return;

        _busy = true;
        RefreshButton.IsEnabled = false;

        try
        {
            var rows = await Task.Run(() =>
            {
                var list = new List<StatRow>();

                foreach (var instanceId in StatStore.InstanceIds())
                {
                    try
                    {
                        var sizes = StatStore.SizesOf(instanceId);
                        var sessions = StatStore.ScanLogs(instanceId, "anyjoin", true);
                        var span = TimeSpan.Zero;
                        foreach (var session in sessions)
                            span += session.Duration;

                        var health = StatStore.HealthOf(instanceId);
                        list.Add(new StatRow(instanceId, sizes, sessions.Count, span,
                            health.Score, health.Errors, health.Warnings));
                    }
                    catch (Exception ex)
                    {
                        AppLog.Warn("Stats", "统计实例 " + instanceId + " 失败：" + ex.Message);
                    }
                }

                return list;
            });

            _rows.Clear();
            foreach (var row in rows.OrderByDescending(r => r.Sizes.Total))
                _rows.Add(row);

            var totalSize = rows.Sum(r => r.Sizes.Total);
            var totalSpan = TimeSpan.FromTicks(rows.Sum(r => r.Playtime.Ticks));
            var totalSessions = rows.Sum(r => r.SessionCount);

            TotalInstances.Text = rows.Count.ToString(CultureInfo.InvariantCulture);
            TotalSize.Text = StatStore.SizeText(totalSize, true);
            TotalPlaytime.Text = StatStore.HumanSpan(totalSpan);
            TotalSessions.Text = totalSessions.ToString(CultureInfo.InvariantCulture);

            EmptyState.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            StatsList.Visibility = rows.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        }
        catch (Exception ex)
        {
            AppLog.Error("Stats", ex);
            AppServices.Notify.Publish(NotifyKind.Error, "读取统计失败：" + ex.Message);
        }
        finally
        {
            _busy = false;
            RefreshButton.IsEnabled = true;
        }
    }
}

/// <summary>单个实例的统计行。</summary>
public sealed class StatRow
{
    public StatRow(string instanceId, InstanceSizes sizes, int sessionCount, TimeSpan playtime,
        int healthScore, int errors, int warnings)
    {
        InstanceId = instanceId;
        Sizes = sizes;
        SessionCount = sessionCount;
        Playtime = playtime;
        HealthScore = healthScore;
        Errors = errors;
        Warnings = warnings;
    }

    public string InstanceId { get; }

    public InstanceSizes Sizes { get; }

    public int SessionCount { get; }

    public TimeSpan Playtime { get; }

    public int HealthScore { get; }

    public int Errors { get; }

    public int Warnings { get; }

    public string SizeText => StatStore.SizeText(Sizes.Total, true);

    public string PlaytimeText => StatStore.HumanSpan(Playtime);

    public string SessionText => string.Format(Loc.T("{0} 次会话"), SessionCount);

    public string HealthText => HealthScore >= 85
        ? string.Format(Loc.T("健康 {0}"), HealthScore.ToString(CultureInfo.InvariantCulture))
        : string.Format(Loc.T("注意 {0}"), HealthScore.ToString(CultureInfo.InvariantCulture));

    public string Breakdown
    {
        get
        {
            var parts = new List<string>
            {
                string.Format(Loc.T("模组 {0}"), StatStore.SizeText(Sizes.Mods, true)),
                string.Format(Loc.T("存档 {0}"), StatStore.SizeText(Sizes.Saves, true)),
                string.Format(Loc.T("配置 {0}"), StatStore.SizeText(Sizes.Config, true)),
                string.Format(Loc.T("日志 {0}"), StatStore.SizeText(Sizes.Logs, true)),
                string.Format(Loc.T("备份 {0}"), StatStore.SizeText(Sizes.Backups, true)),
            };

            if (Errors > 0 || Warnings > 0)
            {
                parts.Add(string.Format(Loc.T("{0} 错 / {1} 警"), Errors.ToString(CultureInfo.InvariantCulture),
                    Warnings.ToString(CultureInfo.InvariantCulture)));
            }

            return string.Join(" · ", parts);
        }
    }
}
