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
using Microsoft.UI.Xaml.Navigation;
using SL.App.Dialogs;
using SL.App.Infrastructure;
using SL.App.Localization;

namespace SL.App.Pages;

/// <summary>Software update page: current version, update check, download/install and start-up check preference.</summary>
public sealed partial class UpdatePage : Page
{
    private bool _loading;
    private LauncherRelease? _launcherRelease;
    private bool _updating;
    private CancellationTokenSource? _updateCts;

    public UpdatePage()
    {
        InitializeComponent();
        LoadConfig();
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        LoadConfig();
    }

    private void LoadConfig()
    {
        _loading = true;
        var c = AppServices.Settings.Current;

        AutoUpdateToggle.IsOn = c.CheckLauncherUpdateOnStart;
        UpdateVersionText.Text = $"v{SL.Core.Boot.Runtime.AppVersion}";
        UpdateStateText.Text = _launcherRelease is null
            ? Loc.T("尚未检查更新。")
            : LauncherUpdater.IsNewer(_launcherRelease)
                ? string.Format(Loc.T("发现新版本 {0}。"), _launcherRelease.Tag)
                : Loc.T("已是最新版本。");
        UpdateActions.Visibility = _launcherRelease is not null && LauncherUpdater.IsNewer(_launcherRelease)
            ? Visibility.Visible
            : Visibility.Collapsed;

        _loading = false;
    }

    private void OnAutoUpdateToggled(object sender, RoutedEventArgs e)
    {
        if (_loading)
            return;
        AppServices.Settings.Update(c => c.CheckLauncherUpdateOnStart = AutoUpdateToggle.IsOn);
    }

    private async void OnCheckLauncherUpdate(object sender, RoutedEventArgs e)
    {
        if (_updating)
            return;

        _updating = true;
        CheckUpdateButton.IsEnabled = false;
        UpdateStateText.Text = Loc.T("正在查询 GitHub 发布页…");

        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            _launcherRelease = await LauncherUpdater.GetLatestAsync(timeout.Token);
            UpdateStateText.Text = LauncherUpdater.IsNewer(_launcherRelease)
                ? string.Format(Loc.T("发现新版本 {0}。"), _launcherRelease.Tag)
                : Loc.T("已是最新版本。");
            UpdateActions.Visibility = LauncherUpdater.IsNewer(_launcherRelease)
                ? Visibility.Visible
                : Visibility.Collapsed;
        }
        catch (Exception ex)
        {
            UpdateStateText.Text = Loc.T("检查更新失败：") + DescribeUpdateError(ex);
            UpdateActions.Visibility = Visibility.Collapsed;
            _launcherRelease = null;
        }
        finally
        {
            _updating = false;
            CheckUpdateButton.IsEnabled = true;
        }
    }

    private async void OnOpenReleasePage(object sender, RoutedEventArgs e)
    {
        try
        {
            var url = _launcherRelease?.PageUrl.ToString() ?? LauncherUpdater.LatestPageUrl;
            await Windows.System.Launcher.LaunchUriAsync(new Uri(url));
        }
        catch (Exception ex)
        {
            UpdateStateText.Text = Loc.T("打开发布页失败：") + ex.Message;
        }
    }

    private async void OnInstallLauncherUpdate(object sender, RoutedEventArgs e)
    {
        if (_updating || _launcherRelease is not { } release)
            return;

        bool confirmed;
        try
        {
            confirmed = await AppServices.Dialogs.ConfirmAsync(
                Loc.T("下载并安装更新"),
                string.Format(Loc.T("将下载 {0}（{1}），下载完成后启动安装程序。安装只替换程序文件，设置、账户、实例与存档不会被删除。是否继续？"),
                    release.FileName, FormatSize(release.Size)),
                MsgMark.Question,
                Loc.T("下载并安装"),
                Loc.T("取消"));
        }
        catch (Exception ex)
        {
            Core.Logging.AppLog.Warn("Update", "确认对话框失败:" + ex.Message);
            return;
        }
        if (!confirmed)
            return;

        _updating = true;
        _updateCts = new CancellationTokenSource();
        CheckUpdateButton.IsEnabled = false;
        UpdateActions.Visibility = Visibility.Collapsed;
        UpdateProgressBar.Visibility = Visibility.Visible;
        UpdateProgressBar.Value = 0;
        UpdateStateText.Text = Loc.T("正在下载安装包…");

        try
        {
            var progress = new Progress<DownloadProgressInfo>(info =>
            {
                var total = info.Total > 0 ? info.Total : release.Size;
                if (total > 0)
                {
                    var percent = Math.Clamp(info.Received * 100d / total, 0, 100);
                    UpdateProgressBar.Value = percent;
                    UpdateStateText.Text = string.Format(Loc.T("正在下载安装包… {0}% · {1}"),
                        (int)percent, FormatSpeed(info.BytesPerSecond));
                }
            });

            var installer = await LauncherUpdater.DownloadInstallerAsync(release, progress, _updateCts.Token);
            UpdateProgressBar.Value = 100;
            UpdateStateText.Text = Loc.T("下载完成，正在启动安装程序…");
            LauncherUpdater.ClearOldInstallers(keep: installer);
            LauncherUpdater.RunInstaller(installer, silent: false);

            UpdateStateText.Text = Loc.T("安装程序已启动，按提示完成后重新打开启动器即可。");
        }
        catch (OperationCanceledException)
        {
            UpdateStateText.Text = Loc.T("已取消更新。");
        }
        catch (Exception ex)
        {
            UpdateStateText.Text = Loc.T("更新失败：") + DescribeUpdateError(ex);
        }
        finally
        {
            _updating = false;
            _updateCts?.Dispose();
            _updateCts = null;
            CheckUpdateButton.IsEnabled = true;
            UpdateProgressBar.Visibility = Visibility.Collapsed;
        }
    }

    private static string DescribeUpdateError(Exception ex) => ex switch
    {
        HttpRequestException => Loc.T("无法连接 GitHub，请检查网络后重试。"),
        TaskCanceledException => Loc.T("请求超时，请检查网络后重试。"),
        InvalidDataException => ex.Message,
        UnauthorizedAccessException => Loc.T("没有写入权限，无法保存安装包。"),
        IOException => Loc.T("读写文件失败：") + ex.Message,
        _ => ex.Message,
    };

    private static string FormatSize(long bytes)
        => bytes >= 1024L * 1024L ? $"{bytes / 1024d / 1024d:0.0} MB" : $"{bytes / 1024d:0} KB";

    private static string FormatSpeed(double bytesPerSecond)
        => bytesPerSecond >= 1024d * 1024d
            ? $"{bytesPerSecond / 1024d / 1024d:0.0} MB/s"
            : bytesPerSecond >= 1024d
                ? $"{bytesPerSecond / 1024d:0} KB/s"
                : $"{bytesPerSecond:0} B/s";
}
