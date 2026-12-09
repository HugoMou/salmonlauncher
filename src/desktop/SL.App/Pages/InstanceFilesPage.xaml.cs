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
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Navigation;
using SL.Core.Instances;
using SL.Core.Logging;
using SL.App.Localization;
using SL.App.Dialogs;
using SL.App.Instances;
using SL.App.Infrastructure;
using SL.App.Notify;
using SL.Core.Text;

namespace SL.App.Pages;

/// <summary>File row inside an instance (shared by resource packs / shaders / worlds).</summary>
public sealed class InstanceFileRow
{
    public InstanceFileRow(string name, string detail, string glyph, string actionText, string path,
        ImageSource? icon = null, bool canOpenDetail = false)
    {
        Name = name;
        Detail = detail;
        Glyph = glyph;
        ActionText = actionText;
        Path = path;
        Icon = icon;
        CanOpenDetail = canOpenDetail;
    }

    public string Name { get; }
    public string Detail { get; }
    public string Glyph { get; }
    public string ActionText { get; }
    public string Path { get; }

    /// <summary>存档行可以跳到「世界详情」页；其它行不显示那个按钮。</summary>
    public bool CanOpenDetail { get; }

    public Visibility DetailVisibility
        => CanOpenDetail ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>资源包 / 光影包 / 世界自带的缩略图；没有时为 null，界面回退到字形图标。</summary>
    public ImageSource? Icon { get; }

    public Visibility ActionVisibility
        => ActionText.Length == 0 ? Visibility.Collapsed : Visibility.Visible;

    public Visibility IconVisibility
        => Icon is null ? Visibility.Collapsed : Visibility.Visible;

    public Visibility GlyphVisibility
        => Icon is null ? Visibility.Visible : Visibility.Collapsed;
}

/// <summary>Instance files page: shared by the resource pack / shader / world views; the category is determined by the route key.</summary>
public sealed partial class InstanceFilesPage : Page
{
    private readonly ObservableCollection<InstancePick> _picks = [];
    private readonly ObservableCollection<InstanceFileRow> _rows = [];

    private string _routeKey = "inst.packs";
    private string _subDir = "resourcepacks";
    private bool _isSaves;
    private bool _syncing;

    public InstanceFilesPage()
    {
        InitializeComponent();
        InstanceBox.ItemsSource = _picks;
        FileList.ItemsSource = _rows;
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        _routeKey = e.Parameter as string ?? "inst.packs";
        (_subDir, _isSaves, TitleText.Text) = _routeKey switch
        {
            "inst.shaders" => ("shaderpacks", false, Loc.T("光影")),
            "inst.saves" => ("saves", true, Loc.T("存档")),
            _ => ("resourcepacks", false, Loc.T("资源包")),
        };
        BackupButton.Visibility = _isSaves ? Visibility.Visible : Visibility.Collapsed;
        RestoreButton.Visibility = _isSaves ? Visibility.Visible : Visibility.Collapsed;
        Reload();
    }

    private void Reload()
    {
        _syncing = true;
        var all = InstanceContext.Refresh();
        _picks.Clear();
        foreach (var info in all)
            _picks.Add(new InstancePick(info));
        InstanceBox.SelectedItem = _picks.FirstOrDefault(p => p.Id == InstanceContext.CurrentId);
        _syncing = false;

        _rows.Clear();
        if (InstanceContext.CurrentId.Length == 0)
        {
            StatusText.Text = Loc.T("尚未安装实例 · 请先安装一个版本");
            return;
        }

        if (_isSaves)
            LoadSaves();
        else
            LoadFiles();
    }

    private async void LoadSaves()
    {
        var saves = InstanceRegistry.ListSaves(InstanceContext.CurrentId);
        foreach (var save in saves)
        {
            var dir = System.IO.Path.Combine(InstanceRegistry.InstanceDirOf(InstanceContext.CurrentId), "saves", save.Name);
            var icon = await LoadPackThumbnailAsync(dir, true).ConfigureAwait(true);
            _rows.Add(new InstanceFileRow(save.Name,
                string.Format(Loc.T("最近游玩 {0} · {1} MB"), DateText.Short(save.LastPlayed), save.SizeMb),
                "\uE74E",
                Loc.T("打开"),
                dir,
                icon,
                canOpenDetail: true));
        }

        StatusText.Text = saves.Count == 0
            ? string.Format(Loc.T("实例 {0} 暂无存档 · 进入游戏创建世界后会出现在这里"), InstanceContext.CurrentId)
            : string.Format(Loc.T("实例 {0} · 共 {1} 个存档"), InstanceContext.CurrentId, saves.Count);
    }

    /// <summary>存档行 → 世界详情页（带上实例 id 与存档目录名）。</summary>
    private void OnOpenDetail(object sender, RoutedEventArgs e)
    {
        if (sender is not Button button || button.Tag is not InstanceFileRow row)
            return;

        WorldDetailContext.Select(InstanceContext.CurrentId, row.Name);
        AppServices.Nav.Navigate("inst.world");
    }

    /// <summary>
    /// 读取资源包 / 光影包 / 世界自带的缩略图：
    /// 目录取 pack.png 或 icon.png，zip 取包内 pack.png。失败返回 null。
    /// </summary>
    private static async Task<ImageSource?> LoadPackThumbnailAsync(string path, bool isWorld)
    {
        try
        {
            byte[]? bytes = null;

            if (System.IO.Directory.Exists(path))
            {
                foreach (var name in new[] { isWorld ? "icon.png" : "pack.png", "pack.png", "icon.png" })
                {
                    var candidate = System.IO.Path.Combine(path, name);
                    if (System.IO.File.Exists(candidate))
                    {
                        bytes = await System.IO.File.ReadAllBytesAsync(candidate).ConfigureAwait(false);
                        break;
                    }
                }
            }
            else if (System.IO.File.Exists(path))
            {
                using var archive = System.IO.Compression.ZipFile.OpenRead(path);
                foreach (var name in new[] { "pack.png", "icon.png" })
                {
                    var entry = archive.Entries.FirstOrDefault(e =>
                        e.FullName.Replace('\\', '/').Equals(name, StringComparison.OrdinalIgnoreCase));
                    if (entry is null)
                        continue;

                    await using var stream = entry.Open();
                    using var buffer = new MemoryStream();
                    await stream.CopyToAsync(buffer).ConfigureAwait(false);
                    bytes = buffer.ToArray();
                    break;
                }
            }

            if (bytes is null || bytes.Length == 0)
                return null;

            var bitmap = new BitmapImage();
            using var ras = new Windows.Storage.Streams.InMemoryRandomAccessStream();
            using (var writer = new Windows.Storage.Streams.DataWriter(ras.GetOutputStreamAt(0)))
            {
                writer.WriteBytes(bytes);
                await writer.StoreAsync().AsTask().ConfigureAwait(false);
            }

            await bitmap.SetSourceAsync(ras).AsTask().ConfigureAwait(false);
            return bitmap;
        }
        catch (Exception ex)
        {
            AppLog.Warn("InstanceFiles", "读取缩略图失败(" +
                                         System.IO.Path.GetFileName(path) + "):" + ex.Message);
            return null;
        }
    }

    private async void LoadFiles()
    {
        var dir = System.IO.Path.Combine(InstanceRegistry.InstanceDirOf(InstanceContext.CurrentId), _subDir);
        var files = new List<System.IO.FileInfo>();
        if (System.IO.Directory.Exists(dir))
        {
            try
            {
                files.AddRange(System.IO.Directory
                    .EnumerateFiles(dir, "*", System.IO.SearchOption.TopDirectoryOnly)
                    .Select(p => new System.IO.FileInfo(p))
                    .OrderByDescending(f => f.LastWriteTime));
            }
            catch (Exception ex)
            {
                AppLog.Warn("InstanceFiles", "枚举目录失败:" + ex.Message);
            }
        }

        foreach (var file in files)
        {
            var sizeText = file.Length >= 1 << 20
                ? $"{file.Length / (1024.0 * 1024.0):F1} MB"
                : $"{file.Length / 1024.0:F0} KB";

            var icon = await LoadPackThumbnailAsync(file.FullName, _isSaves).ConfigureAwait(true);
            _rows.Add(new InstanceFileRow(file.Name,
                $"{sizeText} · {file.LastWriteTime:yyyy-MM-dd HH:mm}",
                _isSaves ? "\uE74E" : "\uE8F1",
                Loc.T("删除"),
                file.FullName,
                icon));
        }

        StatusText.Text = files.Count == 0
            ? string.Format(Loc.T("实例 {0} 的 {1} 目录为空 · 可从下载页安装"), InstanceContext.CurrentId, _subDir)
            : string.Format(Loc.T("实例 {0} · {1} 共 {2} 个文件"), InstanceContext.CurrentId, _subDir, files.Count);
    }

    private void OnInstanceChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncing || InstanceBox.SelectedItem is not InstancePick pick)
            return;
        InstanceContext.Select(pick.Id);
        Reload();
    }

    private void OnRefresh(object sender, RoutedEventArgs e) => Reload();

    private async void OnRowAction(object sender, RoutedEventArgs e)
    {
        if (sender is not Button button || button.Tag is not InstanceFileRow row)
            return;

        if (_isSaves)
        {
            try
            {
                Process.Start(new ProcessStartInfo { FileName = row.Path, UseShellExecute = true });
            }
            catch (Exception ex)
            {
                AppLog.Warn("InstanceFiles", "打开存档失败:" + ex.Message);
            }
            return;
        }

        if (!await AppServices.Dialogs.ConfirmAsync(Loc.T("删除文件"),
                string.Format(Loc.T("将删除「{0}」,该操作不可撤销。"), row.Name), MsgMark.Warning).ConfigureAwait(true))
            return;

        try
        {
            System.IO.File.Delete(row.Path);
            AppServices.Notify.Publish(NotifyKind.Info, Loc.T("已删除:") + row.Name);
        }
        catch (Exception ex)
        {
            AppLog.Error("InstanceFiles", ex);
            AppServices.Notify.Publish(NotifyKind.Error, Loc.T("删除失败:") + ex.Message);
        }
        Reload();
    }

    private async void OnBackup(object sender, RoutedEventArgs e)
    {
        if (InstanceContext.CurrentId.Length == 0)
            return;
        try
        {
            var path = InstanceRegistry.BackupSaves(InstanceContext.CurrentId);
            if (path is null)
            {
                await AppServices.Dialogs.AlertAsync(Loc.T("没有可备份的存档"), Loc.T("saves 目录为空。"), MsgMark.Info)
                    .ConfigureAwait(true);
                return;
            }
            AppServices.Notify.Publish(NotifyKind.Success, Loc.T("存档已备份:") + System.IO.Path.GetFileName(path));
            StatusText.Text = Loc.T("已备份到 ") + path;
        }
        catch (Exception ex)
        {
            AppLog.Error("InstanceFiles", ex);
            AppServices.Notify.Publish(NotifyKind.Error, Loc.T("备份失败:") + ex.Message);
        }
    }

    /// <summary>Pick one of this instance's save backups and restore it; the current saves are moved aside.</summary>
    private async void OnRestoreBackup(object sender, RoutedEventArgs e)
    {
        if (InstanceContext.CurrentId.Length == 0)
            return;

        try
        {
            var backups = InstanceRegistry.ListBackups(InstanceContext.CurrentId);
            if (backups.Count == 0)
            {
                await AppServices.Dialogs.AlertAsync(
                    Loc.T("还没有备份"),
                    Loc.T("先点「备份全部」创建一份存档备份，之后才能还原。"),
                    MsgMark.Info).ConfigureAwait(true);
                return;
            }

            var labels = backups
                .Select(b => $"{b.Name} · {b.SizeBytes / 1024.0 / 1024.0:0.0} MB · {b.CreatedAt:yyyy-MM-dd HH:mm}")
                .ToList();

            var index = await AppServices.Dialogs.ChooseAsync(
                Loc.T("还原存档备份"),
                Loc.T("将用选中的备份替换当前存档；现有存档会先移动到 backups 目录，随时可以找回。"),
                labels).ConfigureAwait(true);

            if (index is not { } pick || pick < 0 || pick >= backups.Count)
                return;

            var chosen = backups[pick];
            var parked = InstanceRegistry.RestoreBackup(InstanceContext.CurrentId, chosen.Path);

            AppServices.Notify.Publish(NotifyKind.Success, Loc.T("存档已还原:") + chosen.Name);
            StatusText.Text = parked.Length > 0
                ? string.Format(Loc.T("已还原 {0} · 原存档已移到 {1}"), chosen.Name, System.IO.Path.GetFileName(parked))
                : string.Format(Loc.T("已还原 {0}"), chosen.Name);

            Reload();
        }
        catch (Exception ex)
        {
            AppLog.Error("InstanceFiles", ex);
            AppServices.Notify.Publish(NotifyKind.Error, Loc.T("还原失败:") + ex.Message);
        }
    }

    private void OnOpenDir(object sender, RoutedEventArgs e)
    {
        if (InstanceContext.CurrentId.Length == 0)
            return;
        try
        {
            var dir = System.IO.Path.Combine(InstanceRegistry.InstanceDirOf(InstanceContext.CurrentId), _subDir);
            System.IO.Directory.CreateDirectory(dir);
            Process.Start(new ProcessStartInfo { FileName = dir, UseShellExecute = true });
        }
        catch (Exception ex)
        {
            AppLog.Warn("InstanceFiles", "打开目录失败:" + ex.Message);
        }
    }
}