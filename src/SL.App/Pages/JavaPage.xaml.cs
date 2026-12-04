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
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using SL.App.Infrastructure;
using SL.App.Localization;
using SL.App.Notify;
using SL.Core.Java;
using SL.Core.Launch;
using SL.Core.Logging;

namespace SL.App.Pages;

/// <summary>
/// Java 运行环境管理页：列出本机扫到的所有 Java，允许指定默认运行时或下载缺失版本。
/// 选择的 JAVA_HOME 存在 <c>AppConfig.JavaHome</c>，启动时由 <see cref="JavaFetch"/> 优先使用。
/// </summary>
public sealed partial class JavaPage : Page
{
    private readonly ObservableCollection<JavaRow> _rows = [];
    private bool _scanning;

    public JavaPage()
    {
        InitializeComponent();
        JavaList.ItemsSource = _rows;
        Loaded += (_, _) => _ = ScanAsync();
    }

    // ------------------------------------------------------------ 扫描

    private async void OnScan(object sender, RoutedEventArgs e) => await ScanAsync();

    private async Task ScanAsync()
    {
        if (_scanning)
            return;

        _scanning = true;
        ScanButton.IsEnabled = false;

        try
        {
            JavaRuntime.Invalidate();
            var installs = await JavaScan.ScanAsync(CancellationToken.None);

            // 数据目录下自动下载的运行时也并进来（JavaScan 未必覆盖）
            var all = installs.ToList();
            foreach (var runtime in JavaRuntime.Detect(forceRefresh: true))
            {
                if (all.Any(j => string.Equals(j.HomePath, runtime.Path, StringComparison.OrdinalIgnoreCase)))
                    continue;

                all.Add(new JavaInstall(runtime.Path, runtime.Version, runtime.IsJdk ? "JDK" : "JRE", "x64"));
            }

            var preferred = AppServices.Settings.Current.JavaHome;

            _rows.Clear();
            foreach (var install in all
                         .OrderByDescending(j => j.MajorVersion)
                         .ThenBy(j => j.HomePath, StringComparer.OrdinalIgnoreCase))
            {
                _rows.Add(new JavaRow(install, string.Equals(install.HomePath, preferred, StringComparison.OrdinalIgnoreCase)));
            }

            EmptyState.Visibility = _rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            JavaList.Visibility = _rows.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
            RefreshPreferredText();
        }
        catch (Exception ex)
        {
            AppLog.Error("Java", ex);
            AppServices.Notify.Publish(NotifyKind.Error, string.Format(Loc.T("扫描 Java 失败：{0}"), ex.Message));
        }
        finally
        {
            _scanning = false;
            ScanButton.IsEnabled = true;
        }
    }

    private void RefreshPreferredText()
    {
        var home = AppServices.Settings.Current.JavaHome;
        if (!string.IsNullOrWhiteSpace(home))
        {
            PreferredText.Text = string.Format(Loc.T("手动指定：{0}"), home);
            return;
        }

        var best = _rows.FirstOrDefault();
        PreferredText.Text = best is null
            ? Loc.T("自动选择：当前没有可用 Java")
            : string.Format(Loc.T("自动选择：Java {0}（{1}）"), best.MajorText, best.Path);
    }

    // ------------------------------------------------------------ 选择 / 清理

    private void OnUseThis(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not JavaRow row)
            return;

        AppServices.Settings.Update(config => config.JavaHome = row.Install.HomePath);
        JavaRuntime.Invalidate();

        foreach (var item in _rows)
            item.SetPreferred(string.Equals(item.Install.HomePath, row.Install.HomePath, StringComparison.OrdinalIgnoreCase));

        RefreshPreferredText();
        AppServices.Notify.Publish(NotifyKind.Success, string.Format(Loc.T("已把 Java {0} 设为默认"), row.Install.MajorVersion.ToString(CultureInfo.InvariantCulture)));
    }

    private void OnClearPreferred(object sender, RoutedEventArgs e)
    {
        AppServices.Settings.Update(config => config.JavaHome = "");
        JavaRuntime.Invalidate();

        foreach (var item in _rows)
            item.SetPreferred(false);

        RefreshPreferredText();
        AppServices.Notify.Publish(NotifyKind.Info, Loc.T("已恢复自动选择 Java"));
    }

    private void OnReveal(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not JavaRow row)
            return;

        try
        {
            Process.Start(new ProcessStartInfo("explorer.exe", "\"" + row.Install.HomePath + "\"")
            {
                UseShellExecute = true,
            });
        }
        catch (Exception ex)
        {
            AppLog.Error("Java", ex);
        }
    }

    // ------------------------------------------------------------ 手动指定

    private async void OnPickManual(object sender, RoutedEventArgs e)
    {
        try { await OnPickManualAsync(sender, e); }
        catch (Exception ex) { AppLog.Error("Java", ex); await AppServices.Dialogs.AlertAsync("指定失败", ex.Message); }
    }

    private async Task OnPickManualAsync(object sender, RoutedEventArgs e)
    {
        var box = new TextBox
        {
            PlaceholderText = @"例如 C:\Program Files\Eclipse Adoptium\jdk-21.0.4.7-hotspot",
            Text = AppServices.Settings.Current.JavaHome,
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };

        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = Loc.T("手动指定 JAVA_HOME"),
            Content = new StackPanel
            {
                Spacing = 8,
                Width = 420,
                Children =
                {
                    new TextBlock
                    {
                        Text = Loc.T("填 java.exe 所在目录的上一层（该目录下应有 bin\\java.exe）。留空表示恢复自动扫描"),
                        FontSize = 12,
                        TextWrapping = TextWrapping.Wrap,
                    },
                    box,
                },
            },
            PrimaryButtonText = Loc.T("保存"),
            CloseButtonText = Loc.T("取消"),
            DefaultButton = ContentDialogButton.Primary,
        };

        if (await AppServices.Dialogs.ShowCustomAsync(dialog).ConfigureAwait(true) != ContentDialogResult.Primary)
            return;

        var home = box.Text.Trim().Trim('"');
        if (home.Length == 0)
        {
            OnClearPreferred(sender, e);
            return;
        }

        if (!File.Exists(System.IO.Path.Combine(home, "bin", "java.exe")))
        {
            AppServices.Notify.Publish(NotifyKind.Error, Loc.T("这个目录下没有 bin\\java.exe，检查一下路径"));
            return;
        }

        AppServices.Settings.Update(config => config.JavaHome = home);
        JavaRuntime.Invalidate();
        await ScanAsync();
        AppServices.Notify.Publish(NotifyKind.Success, string.Format(Loc.T("已把 {0} 设为默认 Java"), home));
    }

    // ------------------------------------------------------------ 下载
    private async void OnDownload(object sender, RoutedEventArgs e)
    {
        if (_scanning)
            return;

        _scanning = true;
        DownloadButton.IsEnabled = false;
        ScanButton.IsEnabled = false;

        try
        {
            AppServices.Notify.Publish(NotifyKind.Info, Loc.T("开始下载 Java 21（Adoptium Temurin），首次可能要几分钟…"));
            var path = await JavaRuntime.EnsureAsync(21, JavaRuntime.RuntimeRoot, CancellationToken.None);
            if (string.IsNullOrEmpty(path))
                AppServices.Notify.Publish(NotifyKind.Error, "下载失败，检查网络后重试");
            else
                AppServices.Notify.Publish(NotifyKind.Success, "Java 21 就绪：" + path);
        }
        catch (Exception ex)
        {
            AppLog.Error("Java", ex);
            AppServices.Notify.Publish(NotifyKind.Error, "下载 Java 失败：" + ex.Message);
        }
        finally
        {
            _scanning = false;
            DownloadButton.IsEnabled = true;
            ScanButton.IsEnabled = true;
            await ScanAsync();
        }
    }
}

/// <summary>单个 Java 安装的展示模型。</summary>
public sealed class JavaRow : System.ComponentModel.INotifyPropertyChanged
{
    private bool _preferred;

    public JavaRow(JavaInstall install, bool preferred)
    {
        Install = install;
        _preferred = preferred;
    }

    public JavaInstall Install { get; }

    public string MajorText => Install.MajorVersion > 0
        ? Install.MajorVersion.ToString(CultureInfo.InvariantCulture)
        : "?";

    public string Title => "Java " + (Install.MajorVersion > 0 ? Install.MajorVersion.ToString(CultureInfo.InvariantCulture) : "未知")
        + " · " + Install.VersionText;

    public string Detail
    {
        get
        {
            var vendor = Install.Vendor.Length == 0 ? "未知发行版" : Install.Vendor;
            var arch = Install.Architecture.Length == 0 ? "x64" : Install.Architecture;
            return vendor + " · " + arch;
        }
    }

    public string Path => Install.HomePath;

    public string Badge => _preferred ? "当前默认" : "";

    public string PreferredGlyph => _preferred ? "\uE735" : "";

    public void SetPreferred(bool preferred)
    {
        _preferred = preferred;
        // 行模板是一次性绑定的展示字段，直接刷新整行数据源代价小，这里靠重新赋值触发绑定
        Raise(nameof(Badge));
        Raise(nameof(PreferredGlyph));
    }

    /// <inheritdoc />
    public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;    private void Raise(string name) =>
        PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(name));
}
