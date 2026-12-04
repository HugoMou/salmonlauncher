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
using SL.App.Dialogs;
using SL.App.Infrastructure;
using SL.App.Localization;

namespace SL.App.Pages;

/// <summary>Data management page: local data overview and clearing all launcher data with a cooling-off period.</summary>
public sealed partial class DataPage : Page
{
    public DataPage() => InitializeComponent();

    // ---------------------------------------------------------- Clear all data

    /// <summary>Optional categories to clear as well: checked means deleted; unchecked keeps the corresponding top-level entries per TopEntries.</summary>
    private sealed record ScopeOption(string Label, string Detail, string[] TopEntries);

    private static readonly ScopeOption[] Scopes =
    [
        new(Loc.T("实例与存档"), Loc.T("mods、存档、资源包、光影"), ["instances"]),
        new(Loc.T("游戏本体与依赖"), Loc.T("versions、libraries、assets;之后仍可重新下载"), ["versions", "libraries", "assets"]),
        new(Loc.T("Java 运行时"), Loc.T("已下载的 Temurin 等 JDK"), ["java"]),
        new(Loc.T("下载与图片缓存"), Loc.T("cache 下的元数据与缩略图"), ["cache"]),
    ];

    /// <summary>Clear all data: choose the additional scope first, confirm after a 10-second cooling-off period, then clear and exit.</summary>
    private async void OnClearAllData(object sender, RoutedEventArgs e)
    {
        try
        {
            // Step 1: choose what to clear in addition to launcher data (selecting nothing clears only launcher data)
            var keep = await ShowScopeAsync().ConfigureAwait(true);
            if (keep is null)
                return;

            // Step 2: 10-second cooling-off period; confirmation is blocked until the countdown ends
            if (!await ShowCooldownAsync(keep).ConfigureAwait(true))
                return;

            List<string> failed;
            try
            {
                failed = SL.Core.Boot.DataReset.Purge(keep);
            }
            catch (Exception ex)
            {
                // Half-deleted state must be reported: the marker makes the next start finish the job.
                Core.Logging.AppLog.Error("Data", ex);
                await AppServices.Dialogs.AlertAsync(
                    Loc.T("清除数据时出错"),
                    Loc.T("部分数据可能已被删除。下次启动时启动器会继续完成清除；如仍有问题，请手动删除数据目录。")
                    + "\n\n" + ex.Message,
                    MsgMark.Error).ConfigureAwait(true);
                return;
            }

            if (failed.Count > 0)
            {
                await AppServices.Dialogs.AlertAsync(
                    Loc.T("部分文件被占用"),
                    string.Format(Loc.T("还有 {0} 项未能删除(通常是游戏或 Java 仍在运行)。\n这些残留会在下次启动时自动继续清除。"), failed.Count),
                    MsgMark.Warning).ConfigureAwait(true);
            }

            Application.Current.Exit();
        }
        catch (Exception ex)
        {
            Core.Logging.AppLog.Error("Data", ex);
        }
    }

    /// <summary>Step 1: check the data to clear as well; returns the top-level entries to keep, or null if canceled.</summary>
    private async Task<List<string>?> ShowScopeAsync()
    {
        var panel = new StackPanel { Spacing = 12 };
        panel.Children.Add(new TextBlock
        {
            Text = Loc.T("启动器自身的数据一定会清除:设置、账户与令牌、日志、主题、联机设置。下面这些是可自由勾选的顺带清除项,不勾选的会保留下来:"),
            TextWrapping = TextWrapping.Wrap,
            FontSize = 12.5,
            Opacity = 0.85,
        });

        var checks = new CheckBox[Scopes.Length];
        for (var i = 0; i < Scopes.Length; i++)
        {
            checks[i] = new CheckBox
            {
                IsChecked = true,
                Content = new StackPanel
                {
                    Spacing = 1,
                    Children =
                    {
                        new TextBlock { Text = Loc.T(Scopes[i].Label), FontSize = 13.5 },
                        new TextBlock { Text = Loc.T(Scopes[i].Detail), FontSize = 12, Opacity = 0.7 },
                    },
                },
            };
            panel.Children.Add(checks[i]);
        }

        var dialog = new ContentDialog
        {
            Title = Loc.T("清除启动器数据"),
            Content = panel,
            PrimaryButtonText = Loc.T("下一步"),
            CloseButtonText = Loc.T("取消"),
            DefaultButton = ContentDialogButton.Primary,
        };
        var result = await AppServices.Dialogs.ShowCustomAsync(dialog).ConfigureAwait(true);
        if (result != ContentDialogResult.Primary)
            return null;

        var keep = new List<string>();
        for (var i = 0; i < Scopes.Length; i++)
        {
            if (checks[i].IsChecked != true)
                keep.AddRange(Scopes[i].TopEntries);
        }
        return keep;
    }

    /// <summary>Step 2: 10-second cooling-off period; consequences are explained and the confirm button is locked until the countdown ends.</summary>
    private async Task<bool> ShowCooldownAsync(IReadOnlyList<string> keep)
    {
        bool Kept(ScopeOption s) => s.TopEntries.All(e => keep.Contains(e, StringComparer.OrdinalIgnoreCase));
        var kept = Scopes.Where(Kept).Select(s => Loc.T(s.Label)).ToList();
        var removed = Scopes.Where(s => !Kept(s)).Select(s => Loc.T(s.Label)).ToList();

        var panel = new StackPanel { Spacing = 10 };
        panel.Children.Add(new TextBlock
        {
            Text = Loc.T("将删除:启动器自身的设置、账户与令牌、日志、主题、联机设置")
                   + (removed.Count > 0 ? Loc.T("、") + string.Join(Loc.T("、"), removed) : "") + Loc.T("。"),
            TextWrapping = TextWrapping.Wrap,
            FontSize = 12.5,
        });
        if (kept.Count > 0)
        {
            panel.Children.Add(new TextBlock
            {
                Text = Loc.T("将保留:") + string.Join(Loc.T("、"), kept) + Loc.T("。"),
                TextWrapping = TextWrapping.Wrap,
                FontSize = 12.5,
                Opacity = 0.8,
            });
        }

        var instruction = new TextBlock
        {
            Text = Loc.T("现在进入 10 秒冷静期:倒计时结束前下方按钮无法点击。10 秒之后,如果你仍然点击它,就会开始清除数据;期间随时可以点「取消」退出。"),
            TextWrapping = TextWrapping.Wrap,
            FontSize = 12.5,
            Opacity = 0.9,
        };
        panel.Children.Add(instruction);

        var countdown = new TextBlock
        {
            Text = Loc.T("冷静期剩余 10 秒…"),
            FontSize = 13,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
        };
        panel.Children.Add(countdown);

        var dialog = new ContentDialog
        {
            Title = Loc.T("10 秒冷静期"),
            Content = panel,
            PrimaryButtonText = Loc.T("请等待 10 秒"),
            CloseButtonText = Loc.T("取消"),
            DefaultButton = ContentDialogButton.Close,
        };
        dialog.IsPrimaryButtonEnabled = false;

        var remain = 10;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        timer.Tick += (_, _) =>
        {
            remain--;
            if (remain > 0)
            {
                countdown.Text = string.Format(Loc.T("冷静期剩余 {0} 秒…"), remain);
                return;
            }
            timer.Stop();
            countdown.Text = Loc.T("冷静期结束,现在可以确认。");
            instruction.Text = Loc.T("10 秒冷静期已结束:现在点击下方按钮,就会立即开始清除数据。");
            dialog.PrimaryButtonText = Loc.T("仍要清除,开始");
            dialog.IsPrimaryButtonEnabled = true;
        };
        dialog.Opened += (_, _) => timer.Start();
        dialog.Closed += (_, _) => timer.Stop();

        var result = await AppServices.Dialogs.ShowCustomAsync(dialog).ConfigureAwait(true);
        return result == ContentDialogResult.Primary;
    }
}
