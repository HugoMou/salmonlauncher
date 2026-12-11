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
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Navigation;
using SL.App.Localization;

namespace SL.App.Pages;

/// <summary>Launch dashboard home: large launch button, instance selection, account status, and shortcuts.</summary>
public sealed partial class HomePage : Page
{
    private readonly HomeVM _vm = new();

    public HomePage()
    {
        InitializeComponent();
        Root.DataContext = _vm;
        VersionBadgeText.Text = $"v{SL.Core.Boot.Runtime.AppVersion}";
        _vm.PropertyChanged += (_, _) => SyncStatusDot();
        SyncStatusDot();
        ApplyLocalization();
    }

    private void ApplyLocalization()
    {
        PageTitleText.Text = Loc.T("启动面板");
        PageSubtitleText.Text = Loc.T("选好实例与账户，一键进入世界。");
        AllInstancesHeaderText.Text = Loc.T("全部实例");
        QuickAccessHeaderText.Text = Loc.T("快捷入口");
        DownloadGameText.Text = Loc.T("下载游戏");
        InstallVersionText.Text = Loc.T("安装新版本");
        MultiplayerText.Text = Loc.T("联机");
        PlayWithFriendsText.Text = Loc.T("与好友开玩");
        CrashDiagText.Text = Loc.T("崩溃诊断");
        AutoAnalyzeLogsText.Text = Loc.T("自动分析日志");
        AppLogsText.Text = Loc.T("应用日志");
        RunHistoryText.Text = Loc.T("运行记录");
        LaunchSettingsHeaderText.Text = Loc.T("启动设置");
        MemoryLabelText.Text = Loc.T("内存");
        WindowLabelText.Text = Loc.T("窗口");
        JvmArgsLabelText.Text = Loc.T("JVM 参数");
        CancelLaunchButton.Content = Loc.T("取消");
        AccountBox.PlaceholderText = Loc.T("选择账户");
    }

    /// <summary>状态点语义：选中实例=就绪（绿），未选=待配置（灰）。</summary>
    private void SyncStatusDot()
    {
        try
        {
            var ready = _vm.SelectedInstance is not null && !_vm.Busy;
            var key = ready ? "Brush.Success" : "Brush.FgFaint";
            if (Application.Current.Resources.TryGetValue(key, out var brush)
                && brush is Microsoft.UI.Xaml.Media.Brush fill)
            {
                StatusDot.Fill = fill;
            }
        }
        catch (Exception ex)
        {
            Core.Logging.AppLog.Warn("Home", "更新状态点失败:" + ex.Message);
        }
    }

    /// <summary>Picking an instance on the launch panel updates the shared instance used by every instance page.</summary>
    private void OnInstanceSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_vm.SelectedInstance is { } row)
        {
            SL.App.Instances.InstanceContext.Select(row.Id);
            VersionBadgeBox.Text = row.Badge;
        }
        else
        {
            VersionBadgeBox.Text = "MC";
        }

        SyncSelectionMark();
        SyncStatusDot();
    }

    /// <summary>「全部实例」卡片上只给当前实例打勾。</summary>
    private void SyncSelectionMark()
    {
        if (_vm.Instances is not { } rows)
            return;

        foreach (var row in rows)
            row.IsSelected = ReferenceEquals(row, _vm.SelectedInstance);
    }

    /// <summary>版本方块右侧的齿轮：直接跳到当前实例的设置页。</summary>
    private void OnOpenInstanceSettings(object sender, RoutedEventArgs e)
        => Infrastructure.AppServices.Nav.Navigate("inst.cfg");

    /// <summary>点「全部实例」里的卡片：切到那个实例（不自动启动，避免误触）。</summary>
    private void OnPickInstance(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: InstanceRow row })
            return;

        _vm.SelectedInstance = row;
        SL.App.Instances.InstanceContext.Select(row.Id);
        VersionBadgeBox.Text = row.Badge;
        SyncStatusDot();
    }

    /// <summary>Open the selected instance's folder in Explorer; jumps to the instances root when none is selected.</summary>
    private void OnOpenInstanceFolder(object sender, RoutedEventArgs e)
        => OpenInstanceFolder(_vm.SelectedInstance);

    private void OpenInstanceFolder(InstanceRow? row)
    {
        try
        {
            var root = SL.Core.Boot.Runtime.InstancesDir;
            var target = row is { } picked
                ? SL.Core.Instances.InstanceRegistry.InstanceDirOf(picked.Id)
                : root;

            if (!Directory.Exists(target))
                target = root;

            Directory.CreateDirectory(target);
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", $"\"{target}\"")
            {
                UseShellExecute = true,
            });
        }
        catch (Exception ex)
        {
            Core.Logging.AppLog.Warn("Home", "打开实例目录失败:" + ex.Message);
        }
    }

    /// <summary>Persist JVM arguments only when the text box loses focus, not on every keystroke.</summary>
    private void OnJvmArgsLostFocus(object sender, RoutedEventArgs e)
    {
        if (sender is TextBox box)
            _vm.SetJvmArgs(box.Text);
    }

    /// <summary>Right-click menu on an instance card: folder, settings, duplicate, delete.</summary>
    private void OnInstanceRightTapped(object sender, RightTappedRoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: InstanceRow row } target)
            return;

        var menu = new MenuFlyout();

        var open = new MenuFlyoutItem { Text = Loc.T("打开游戏目录") };
        open.Click += (_, _) => OpenInstanceFolder(row);
        menu.Items.Add(open);

        var settings = new MenuFlyoutItem { Text = Loc.T("实例设置") };
        settings.Click += (_, _) => OpenInstanceSettings(row);
        menu.Items.Add(settings);

        menu.Items.Add(new MenuFlyoutSeparator());

        var copy = new MenuFlyoutItem { Text = Loc.T("复制实例") };
        copy.Click += async (_, _) => await _vm.DuplicateAsync(row);
        menu.Items.Add(copy);

        var delete = new MenuFlyoutItem { Text = Loc.T("删除实例") };
        delete.Click += async (_, _) => await _vm.DeleteAsync(row);
        menu.Items.Add(delete);

        menu.ShowAt(target);
        e.Handled = true;
    }

    private void OpenInstanceSettings(InstanceRow row)
    {
        _vm.SelectedInstance = row;
        SL.App.Instances.InstanceContext.Select(row.Id);
        Infrastructure.AppServices.Nav.Navigate("inst.cfg");
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        _vm.Refresh();
    }
}
