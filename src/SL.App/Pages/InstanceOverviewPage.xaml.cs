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
using System.Diagnostics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using SL.Core.Account;
using SL.Core.Instances;
using SL.Core.Launch;
using SL.Core.Logging;
using SL.App.Localization;
using SL.App.Dialogs;
using SL.App.Instances;
using SL.App.Infrastructure;
using SL.App.Notify;
using SL.Core.Text;

namespace SL.App.Pages;

/// <summary>Instance list row (used by the overview page drop-down).</summary>
public sealed class InstancePick
{
    public InstancePick(InstanceInfo info)
    {
        Info = info;
        Id = info.InstanceId;
    }

    public InstanceInfo Info { get; }
    public string Id { get; }

    public override string ToString() => Id;
}

/// <summary>Instance overview page: instance info, counts, and quick actions.</summary>
public sealed partial class InstanceOverviewPage : Page
{
    private readonly ObservableCollection<InstancePick> _picks = [];
    private InstanceInfo? _current;
    private bool _syncing;

    public InstanceOverviewPage()
    {
        InitializeComponent();
        InstanceBox.ItemsSource = _picks;
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        InstanceContext.Changed -= OnContextChanged;
        InstanceContext.Changed += OnContextChanged;
        Reload(selectCurrent: true);
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        base.OnNavigatedFrom(e);
        InstanceContext.Changed -= OnContextChanged;
    }

    /// <summary>Another page changed the shared instance: reload so both views stay consistent.</summary>
    private void OnContextChanged()
    {
        // Reload can itself raise the shared-instance notification; without this guard a reload
        // triggered by that notification would queue another reload indefinitely.
        if (_reloading)
            return;

        _ui.TryEnqueue(() =>
        {
            if (_reloading)
                return;
            Reload(selectCurrent: true);
        });
    }

    /// <summary>True while Reload runs, so notification-driven reloads cannot nest.</summary>
    private bool _reloading;

    private readonly Microsoft.UI.Dispatching.DispatcherQueue _ui =
        Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread();

    private void Reload(bool selectCurrent)
    {
        if (_reloading)
            return;

        _reloading = true;
        try
        {
            ReloadCore(selectCurrent);
        }
        finally
        {
            _reloading = false;
        }
    }

    private void ReloadCore(bool selectCurrent)
    {
        _syncing = true;
        var all = InstanceContext.Refresh();
        _picks.Clear();
        foreach (var info in all)
            _picks.Add(new InstancePick(info));

        _current = all.FirstOrDefault(i => i.InstanceId == InstanceContext.CurrentId);
        InstanceBox.SelectedItem = _picks.FirstOrDefault(p => p.Id == InstanceContext.CurrentId);
        _syncing = false;

        if (_current is null)
        {
            StatusText.Text = Loc.T("尚未安装实例 · 前往「资源 → 游戏版本」安装一个");
            InstanceId.Text = Loc.T("无实例");
            InstalledText.Text = "";
            ModCount.Text = "—";
            SaveCount.Text = "—";
            SizeText.Text = "—";
            return;
        }

        InstanceId.Text = _current.InstanceId;
        InstalledText.Text = string.Format(Loc.T("安装于 {0} · 目录 {1}"), DateText.Short(_current.InstalledAt), InstanceRegistry.InstanceDirOf(_current.InstanceId));
        var mods = InstanceRegistry.ListMods(_current.InstanceId);
        ModCount.Text = $"{mods.Count(m => m.Enabled)} / {mods.Count}";
        SaveCount.Text = InstanceRegistry.ListSaves(_current.InstanceId).Count.ToString();
        SizeText.Text = $"{_current.SizeMb} MB";
        StatusText.Text = string.Format(Loc.T("共 {0} 个实例 · 当前查看 {1}"), all.Count, _current.InstanceId);
    }

    private void OnInstanceChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncing || InstanceBox.SelectedItem is not InstancePick pick)
            return;
        InstanceContext.Select(pick.Id);
        Reload(selectCurrent: true);
    }

    private async void OnLaunch(object sender, RoutedEventArgs e)
    {
        if (_current is null)
        {
            await AppServices.Dialogs.AlertAsync(Loc.T("尚未安装实例"), Loc.T("请先到「资源 → 游戏版本」安装一个实例。"),
                MsgMark.Info).ConfigureAwait(true);
            return;
        }

        var cfg = AppServices.Settings.Current;
        var repo = AccountStore.Load();
        var active = repo.Accounts.FirstOrDefault(a => a.Id == repo.ActiveId);
        var accountName = active?.Name ?? cfg.AccountName;
        LaunchPipeline.LaunchIdentity? identity = null;

        if (active?.Kind == "msa" && active.Session is { } session)
        {
            try
            {
                session = await MsAuth.EnsureFreshAsync(session, _ => { }).ConfigureAwait(true);
                AccountStore.UpsertMsa(session);
                identity = new LaunchPipeline.LaunchIdentity(session.Name, session.Uuid,
                    session.MinecraftAccessToken, "msa");
                accountName = session.Name;
            }
            catch (Exception ex)
            {
                AppLog.Error("InstanceOverview", ex);
                AppServices.Notify.Publish(NotifyKind.Warning, Loc.T("正版会话续签失败,将回退为离线启动"));
            }
        }

        StatusText.Text = Loc.T("正在启动…");
        try
        {
            var result = await LaunchPipeline.StartAsync(_current.InstanceId, accountName, cfg.MemoryMb,
                CancellationToken.None, identity, cfg.JvmExtraArgs, cfg.GameWidth, cfg.GameHeight)
                .ConfigureAwait(true);
            if (result.Success)
                AppServices.Notify.Publish(NotifyKind.Success, string.Format(Loc.T("已启动 {0}(PID {1})"), _current.InstanceId, result.ProcessId));
            else
                AppServices.Notify.Publish(NotifyKind.Error, Loc.T("启动失败:") + (result.Error ?? Loc.T("未知原因")));
            StatusText.Text = result.Success ? Loc.T("游戏运行中") : Loc.T("启动失败:") + (result.Error ?? Loc.T("未知原因"));
        }
        catch (Exception ex)
        {
            AppLog.Error("InstanceOverview", ex);
            AppServices.Notify.Publish(NotifyKind.Error, Loc.T("启动失败:") + ex.Message);
        }
    }

    private void OnOpenDir(object sender, RoutedEventArgs e)
    {
        if (_current is null)
            return;
        OpenPath(InstanceRegistry.InstanceDirOf(_current.InstanceId));
    }

    /// <summary>
    /// Copy the current instance under a new name, so a mod setup can be tried without touching the
    /// original. Version files are shared; mods, saves, config and options are copied.
    /// </summary>
    /// <summary>Run the instance health check and show every finding with its remedy.</summary>
    private async void OnCheckHealth(object sender, RoutedEventArgs e)
    {
        if (_current is null)
            return;

        try
        {
            var findings = InstanceRegistry.CheckHealth(_current.InstanceId);

            var panel = new StackPanel { Spacing = 12, MinWidth = 420 };
            foreach (var f in findings)
            {
                var level = f.Level switch
                {
                    HealthLevel.Error => Loc.T("错误"),
                    HealthLevel.Warning => Loc.T("警告"),
                    _ => Loc.T("提示"),
                };

                var box = new StackPanel { Spacing = 3 };
                box.Children.Add(new TextBlock
                {
                    Text = $"[{level}] {f.Title}",
                    FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                    TextWrapping = TextWrapping.Wrap,
                });
                box.Children.Add(new TextBlock
                {
                    Text = f.Detail,
                    FontSize = 12,
                    Opacity = 0.8,
                    TextWrapping = TextWrapping.Wrap,
                });
                box.Children.Add(new TextBlock
                {
                    Text = Loc.T("处理建议:") + f.Remedy,
                    FontSize = 12,
                    TextWrapping = TextWrapping.Wrap,
                    Foreground = (Microsoft.UI.Xaml.Media.Brush?)Application.Current.Resources["TextFillColorSecondaryBrush"],
                });

                panel.Children.Add(box);
            }

            var dialog = new ContentDialog
            {
                Title = string.Format(Loc.T("检查实例「{0}」"), _current.InstanceId),
                Content = new ScrollViewer
                {
                    Content = panel,
                    MaxHeight = 460,
                    VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                },
                PrimaryButtonText = Loc.T("知道了"),
                DefaultButton = ContentDialogButton.Primary,
            };

            await AppServices.Dialogs.ShowCustomAsync(dialog);
        }
        catch (Exception ex)
        {
            AppLog.Error("InstanceOverview", ex);
            AppServices.Notify.Publish(NotifyKind.Error, Loc.T("检查失败:") + ex.Message);
        }
    }

    private async void OnDuplicateInstance(object sender, RoutedEventArgs e)
    {
        if (_current is null)
            return;

        try
        {
            var confirmed = await AppServices.Dialogs.ConfirmAsync(
                Loc.T("复制实例"),
                string.Format(Loc.T("将把实例「{0}」的模组、存档与配置复制到一个新实例。游戏版本文件是共享的，不会重复占用空间。是否继续？"), _current.InstanceId),
                MsgMark.Question,
                Loc.T("复制"),
                Loc.T("取消")).ConfigureAwait(true);

            if (!confirmed)
                return;

            StatusText.Text = Loc.T("正在复制实例…");

            var created = await Task.Run(() => InstanceRegistry.DuplicateInstance(_current.InstanceId)).ConfigureAwait(true);

            AppServices.Notify.Publish(NotifyKind.Success, string.Format(Loc.T("已复制为 {0}"), created));
            InstanceContext.Select(created);
            Reload(selectCurrent: true);
        }
        catch (Exception ex)
        {
            AppLog.Error("InstanceOverview", ex);
            AppServices.Notify.Publish(NotifyKind.Error, Loc.T("复制失败:") + ex.Message);
            Reload(selectCurrent: true);
        }
    }

    private async void OnBackupSaves(object sender, RoutedEventArgs e)
    {
        if (_current is null)
            return;
        try
        {
            var path = InstanceRegistry.BackupSaves(_current.InstanceId);
            if (path is null)
            {
                await AppServices.Dialogs.AlertAsync(Loc.T("没有可备份的存档"),
                    Loc.T("该实例的 saves 目录为空;进入游戏创建世界后再来备份。"), MsgMark.Info).ConfigureAwait(true);
                return;
            }
            AppServices.Notify.Publish(NotifyKind.Success, Loc.T("存档已备份:") + System.IO.Path.GetFileName(path));
            StatusText.Text = Loc.T("已备份到 ") + path;
        }
        catch (Exception ex)
        {
            AppLog.Error("InstanceOverview", ex);
            AppServices.Notify.Publish(NotifyKind.Error, Loc.T("备份失败:") + ex.Message);
        }
    }

    private void OnOpenMods(object sender, RoutedEventArgs e) => AppServices.Nav.Navigate("inst.mods");

    private void OnOpenLogs(object sender, RoutedEventArgs e) => AppServices.Nav.Navigate("inst.logs");

    private void OnOpenCfg(object sender, RoutedEventArgs e) => AppServices.Nav.Navigate("inst.cfg");

    private void OnOpenShots(object sender, RoutedEventArgs e) => AppServices.Nav.Navigate("inst.shots");

    /// <summary>把当前实例整包导出成 zip，导出后直接在资源管理器里选中它。</summary>
    private async void OnExportInstance(object sender, RoutedEventArgs e)
    {
        if (_current is null)
        {
            return;
        }

        var id = _current.InstanceId;
        try
        {
            var path = await Task.Run(() => InstanceRegistry.ExportInstanceZip(id)).ConfigureAwait(true);
            if (string.IsNullOrEmpty(path))
            {
                AppServices.Notify.Publish(NotifyKind.Warning, Loc.T("导出没有产生文件，请检查实例目录是否完整"));
                return;
            }

            AppServices.Notify.Publish(NotifyKind.Success, Loc.T("已导出:") + System.IO.Path.GetFileName(path));
            try
            {
                Process.Start(new ProcessStartInfo("explorer.exe", "/select,\"" + path + "\"") { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                AppLog.Warn("InstanceOverview", "定位导出文件失败:" + ex.Message);
            }
        }
        catch (Exception ex)
        {
            AppLog.Error("InstanceOverview", ex);
            AppServices.Notify.Publish(NotifyKind.Error, Loc.T("导出失败:") + ex.Message);
        }
    }

    /// <summary>从实例 zip 还原出一个新实例，完成后刷新下拉框。</summary>
    private async void OnImportInstance(object sender, RoutedEventArgs e)
    {
        try
        {
            var picker = new Windows.Storage.Pickers.FileOpenPicker();
            picker.FileTypeFilter.Add(".zip");
            var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(App.Window);
            WinRT.Interop.InitializeWithWindow.Initialize(picker, hwnd);

            var file = await picker.PickSingleFileAsync();
            if (file is null)
            {
                return;
            }

            var created = await Task.Run(() => InstanceRegistry.ImportInstanceZip(file.Path)).ConfigureAwait(true);
            AppServices.Notify.Publish(NotifyKind.Success, string.Format(Loc.T("已导入为新实例 {0}"), created));
            Reload(true);
        }
        catch (Exception ex)
        {
            AppLog.Error("InstanceOverview", ex);
            AppServices.Notify.Publish(NotifyKind.Error, Loc.T("导入失败:") + ex.Message);
        }
    }

    private void OnRevealInstance(object sender, RoutedEventArgs e)
    {
        if (_current is null)
        {
            return;
        }

        try
        {
            var dir = InstanceRegistry.InstanceDirOf(_current.InstanceId);
            Process.Start(new ProcessStartInfo("explorer.exe", "/select,\"" + dir + "\"") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            AppLog.Warn("InstanceOverview", "定位实例失败:" + ex.Message);
        }
    }

    private static void OpenPath(string path)
    {
        try
        {
            Process.Start(new ProcessStartInfo { FileName = path, UseShellExecute = true });
        }
        catch (Exception ex)
        {
            AppLog.Warn("InstanceOverview", "打开目录失败:" + ex.Message);
        }
    }
}