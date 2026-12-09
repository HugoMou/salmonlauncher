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
using SL.App.Notify;
using SL.Core.Capabilities.Executors;
using SL.Core.Instances;
using SL.App.Localization;
using SL.Core.Logging;

namespace SL.App.Pages;

/// <summary>
/// 备份中心：列出 backups 目录里的归档，支持新建、还原、定位与删除。
/// 归档布局与命名全部由 <see cref="BackupStore"/> 负责，这里只做界面编排。
/// </summary>
public sealed partial class BackupsPage : Page
{
    private static readonly (string Id, string Name)[] Scopes =
    [
        ("all", Loc.T("整包（存档 + 模组 + 配置）")),
        ("saves", Loc.T("只备份存档")),
        ("mods", Loc.T("只备份模组")),
        ("config", Loc.T("只备份配置")),
    ];

    private readonly ObservableCollection<BackupRow> _rows = [];
    private List<BackupRow> _all = [];
    private bool _busy;

    public BackupsPage()
    {
        InitializeComponent();
        BackupList.ItemsSource = _rows;
        Loaded += (_, _) => Reload();
    }

    // ------------------------------------------------------------ 载入

    private void Reload()
    {
        try
        {
            _all = BackupStore.List().Select(entry => new BackupRow(entry)).ToList();
        }
        catch (Exception ex)
        {
            AppLog.Error("Backups", ex);
            _all = [];
            AppServices.Notify.Publish(NotifyKind.Error, string.Format(Loc.T("读取备份目录失败：{0}"), ex.Message));
        }

        ApplyFilter();
    }

    private void ApplyFilter()
    {
        var keyword = (SearchBox?.Text ?? "").Trim();
        IEnumerable<BackupRow> view = _all;

        if (keyword.Length > 0)
        {
            view = view.Where(row =>
                row.Entry.FileName.Contains(keyword, StringComparison.OrdinalIgnoreCase)
                || row.Entry.InstanceId.Contains(keyword, StringComparison.OrdinalIgnoreCase)
                || row.Entry.Label.Contains(keyword, StringComparison.OrdinalIgnoreCase));
        }

        _rows.Clear();
        foreach (var row in view)
            _rows.Add(row);

        if (CountText is not null)
            CountText.Text = string.Format(Loc.T("共 {0} 个备份"), _rows.Count);

        if (EmptyState is not null)
            EmptyState.Visibility = _all.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        if (BackupList is not null)
            BackupList.Visibility = _rows.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private void OnSearchChanged(object sender, TextChangedEventArgs e) => ApplyFilter();

    private void OnRefresh(object sender, RoutedEventArgs e) => Reload();

    private void OnOpenFolder(object sender, RoutedEventArgs e)
    {
        try
        {
            var root = BackupStore.EnsureRoot();
            Process.Start(new ProcessStartInfo("explorer.exe", "\"" + root + "\"") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            AppLog.Error("Backups", ex);
            AppServices.Notify.Publish(NotifyKind.Error, string.Format(Loc.T("打不开备份目录：{0}"), ex.Message));
        }
    }

    // ------------------------------------------------------------ 新建

    private async void OnCreate(object sender, RoutedEventArgs e)
    {
        try { await OnCreateAsync(); }
        catch (Exception ex) { AppLog.Error("Backups", ex); await AppServices.Dialogs.AlertAsync(Loc.T("新建失败"), ex.Message); }
    }

    private async Task OnCreateAsync()
    {
        if (_busy)
            return;

        var instances = InstanceRegistry.List();
        if (instances.Count == 0)
        {
            AppServices.Notify.Publish(NotifyKind.Error, Loc.T("还没有实例，先去「资源 → 游戏版本」安装一个"));
            return;
        }

        var instanceBox = new ComboBox
        {
            ItemsSource = instances.Select(i => i.InstanceId).ToList(),
            SelectedIndex = 0,
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };

        var scopeBox = new ComboBox
        {
            ItemsSource = Scopes.Select(s => s.Name).ToList(),
            SelectedIndex = 0,
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };

        var labelBox = new TextBox
        {
            PlaceholderText = Loc.T("标签（可空），例如 before-shaders"),
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };

        var panel = new StackPanel { Spacing = 10, Width = 360 };
        panel.Children.Add(new TextBlock { Text = Loc.T("实例"), FontSize = 12 });
        panel.Children.Add(instanceBox);
        panel.Children.Add(new TextBlock { Text = Loc.T("范围"), FontSize = 12 });
        panel.Children.Add(scopeBox);
        panel.Children.Add(new TextBlock { Text = Loc.T("标签"), FontSize = 12 });
        panel.Children.Add(labelBox);

        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = Loc.T("新建备份"),
            Content = panel,
            PrimaryButtonText = Loc.T("开始打包"),
            CloseButtonText = Loc.T("取消"),
            DefaultButton = ContentDialogButton.Primary,
        };

        if (await AppServices.Dialogs.ShowCustomAsync(dialog).ConfigureAwait(true) != ContentDialogResult.Primary)
            return;

        var instanceId = instanceBox.SelectedItem as string ?? "";
        var scopeIndex = Math.Max(0, scopeBox.SelectedIndex);
        var scope = Scopes[scopeIndex].Id;
        var label = labelBox.Text.Trim();

        if (instanceId.Length == 0)
            return;

        _busy = true;
        CreateButton.IsEnabled = false;

        try
        {
            var result = await Task.Run(() => CreateBackup(instanceId, scope, label));
            AppServices.Notify.Publish(result.Ok ? NotifyKind.Success : NotifyKind.Error, result.Message);
        }
        catch (Exception ex)
        {
            AppLog.Error("Backups", ex);
            AppServices.Notify.Publish(NotifyKind.Error, string.Format(Loc.T("备份失败：{0}"), ex.Message));
        }
        finally
        {
            _busy = false;
            CreateButton.IsEnabled = true;
            Reload();
        }
    }

    private static (bool Ok, string Message) CreateBackup(string instanceId, string scope, string label)
    {
        var instanceDir = InstanceRegistry.InstanceDirOf(instanceId);
        if (!Directory.Exists(instanceDir))
            return (false, string.Format(Loc.T("实例目录不存在：{0}"), instanceDir));

        var includeLogs = scope == "all";
        var entries = BackupStore.ScopeEntries(instanceDir, instanceId, scope, includeLogs);
        if (entries.Count == 0)
            return (false, Loc.T("这个范围内没有可打包的内容（空实例？）"));

        var target = BackupStore.UniquePath(BackupStore.BuildName(instanceId, label), BackupStore.ArchiveExtension);
        var (files, bytes) = BackupStore.WriteZip(entries, target, "optimal", CancellationToken.None);
        BackupStore.WriteSidecar(target);

        return (true, string.Format(Loc.T("已备份 {0} 个文件（{1}）→ {2}"), files.ToString(CultureInfo.InvariantCulture), BackupStore.Human(bytes), Path.GetFileName(target)));
            
    }

    // ------------------------------------------------------------ 还原

    private async void OnRestore(object sender, RoutedEventArgs e)
    {
        if (_busy || (sender as FrameworkElement)?.Tag is not BackupRow row)
            return;

        if (row.Entry.Encrypted)
        {
            AppServices.Notify.Publish(NotifyKind.Error, Loc.T("这是口令加密的备份，请用「功能中心」里的 backup.restore 解密还原"));
            return;
        }

        var instanceDir = InstanceRegistry.InstanceDirOf(row.Entry.InstanceId);
        if (!Directory.Exists(instanceDir))
        {
            AppServices.Notify.Publish(NotifyKind.Error, string.Format(Loc.T("找不到实例目录：{0}"), row.Entry.InstanceId));
            return;
        }

        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = Loc.T("还原备份"),
            Content = string.Format(Loc.T("将把 {0} 解压回实例「{1}」，同名文件会被覆盖。还原前会自动给当前状态再存一份。"), row.Entry.FileName, row.Entry.InstanceId
                ),
            PrimaryButtonText = Loc.T("还原"),
            CloseButtonText = Loc.T("取消"),
            DefaultButton = ContentDialogButton.Close,
        };

        if (await AppServices.Dialogs.ShowCustomAsync(dialog).ConfigureAwait(true) != ContentDialogResult.Primary)
            return;

        _busy = true;

        try
        {
            var message = await Task.Run(() =>
            {
                // 先给当前状态留一份安全点，误还原也能退回去
                var guardEntries = BackupStore.ScopeEntries(instanceDir, row.Entry.InstanceId, "all", false);
                if (guardEntries.Count > 0)
                {
                    var guardPath = BackupStore.UniquePath(
                        BackupStore.BuildName(row.Entry.InstanceId, "before-restore"), BackupStore.ArchiveExtension);
                    BackupStore.WriteZip(guardEntries, guardPath, "optimal", CancellationToken.None);
                }

                var (restored, skipped) = BackupStore.ExtractZip(row.Entry.FullPath, instanceDir, "all", true);
                return string.Format(Loc.T("已还原 {0} 个文件{1}"), restored.ToString(CultureInfo.InvariantCulture), skipped > 0 ? string.Format(Loc.T("，跳过 {0} 个"), skipped.ToString(CultureInfo.InvariantCulture)) : "");
                    
            });

            AppServices.Notify.Publish(NotifyKind.Success, message);
        }
        catch (Exception ex)
        {
            AppLog.Error("Backups", ex);
            AppServices.Notify.Publish(NotifyKind.Error, string.Format(Loc.T("还原失败：{0}"), ex.Message));
        }
        finally
        {
            _busy = false;
            Reload();
        }
    }

    // ------------------------------------------------------------ 定位 / 删除

    private void OnReveal(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not BackupRow row)
            return;

        try
        {
            Process.Start(new ProcessStartInfo("explorer.exe", "/select,\"" + row.Entry.FullPath + "\"")
            {
                UseShellExecute = true,
            });
        }
        catch (Exception ex)
        {
            AppLog.Error("Backups", ex);
        }
    }

    private async void OnDelete(object sender, RoutedEventArgs e)
    {
        if (_busy || (sender as FrameworkElement)?.Tag is not BackupRow row)
            return;

        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = Loc.T("删除备份"),
            Content = string.Format(Loc.T("确定删除 {0} 吗？此操作不可撤销。"), row.Entry.FileName),
            PrimaryButtonText = Loc.T("删除"),
            CloseButtonText = Loc.T("取消"),
            DefaultButton = ContentDialogButton.Close,
        };

        if (await AppServices.Dialogs.ShowCustomAsync(dialog).ConfigureAwait(true) != ContentDialogResult.Primary)
            return;

        try
        {
            var ok = BackupStore.TryDelete(row.Entry.FullPath);
            AppServices.Notify.Publish(ok ? NotifyKind.Success : NotifyKind.Error,
                ok ? string.Format(Loc.T("已删除 {0}"), row.Entry.FileName) : Loc.T("删除失败，文件可能被占用"));
        }
        catch (Exception ex)
        {
            AppLog.Error("Backups", ex);
            AppServices.Notify.Publish(NotifyKind.Error, string.Format(Loc.T("删除失败：{0}"), ex.Message));
        }
        finally
        {
            Reload();
        }
    }
}

/// <summary>备份行的展示模型：把 <see cref="BackupEntry"/> 摊平成界面直接可绑定的字段。</summary>
public sealed class BackupRow
{
    public BackupRow(BackupEntry entry) => Entry = entry;

    public BackupEntry Entry { get; }

    public string FileName => Entry.FileName;

    public string Title => Entry.InstanceId.Length == 0 ? Entry.FileName : Entry.InstanceId;

    public string Detail
    {
        get
        {
            var time = Entry.CreatedAt == default
                ? Loc.T("时间未知")
                : Entry.CreatedAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
            var label = Entry.Label.Length == 0 ? Loc.T("无标签") : Entry.Label;
            return time + " · " + label + " · " + Entry.FileName;
        }
    }

    public string SizeText => BackupStore.Human(Entry.SizeBytes);

    public string Glyph => Entry.Encrypted ? "\uE72E" : "\uE7B8";

    public Visibility EncryptedVisibility => Entry.Encrypted ? Visibility.Visible : Visibility.Collapsed;
}
