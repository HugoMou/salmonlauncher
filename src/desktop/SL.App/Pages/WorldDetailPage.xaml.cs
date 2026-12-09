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
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Navigation;
using SL.App.Dialogs;
using SL.App.Capabilities;
using SL.App.Infrastructure;
using SL.App.Localization;
using SL.App.Instances;
using SL.App.Notify;
using SL.Core.Capabilities;
using SL.Core.Capabilities.Executors;
using SL.Core.Logging;
using SL.Core.Text;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage.Streams;

namespace SL.App.Pages;

/// <summary>
/// 世界详情页：单个存档的元数据、区域文件、玩家数据与目录维护。
/// 入口是存档列表页（<c>inst.saves</c>），通过 <see cref="WorldDetailContext"/> 传实例 id 与目录名；
/// 直接从侧栏进入时没有上下文，就退化成「当前实例的世界列表」。
/// </summary>
public sealed partial class WorldDetailPage : Microsoft.UI.Xaml.Controls.Page
{
    private readonly ObservableCollection<DetailRow> _info = new();
    private readonly ObservableCollection<RegionRow> _regions = new();
    private readonly ObservableCollection<PlayerRow> _players = new();
    private readonly ObservableCollection<WorldPick> _worlds = new();

    private string _instanceId = "";
    private string _worldName = "";
    private string _worldDir = "";
    private string _pickerInstanceId = "";

    public WorldDetailPage()
    {
        InitializeComponent();
        InfoList.ItemsSource = _info;
        RegionList.ItemsSource = _regions;
        PlayerList.ItemsSource = _players;
        WorldList.ItemsSource = _worlds;
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);

        // 取走上下文后就清空：从侧栏再进来时应该回到「世界列表」，而不是停在上次那个存档。
        var requestedInstance = WorldDetailContext.InstanceId ?? "";
        var requestedWorld = WorldDetailContext.WorldName ?? "";
        WorldDetailContext.Clear();

        _ = InitializeAsync(requestedInstance, requestedWorld);
    }

    // ============================== 初始化 ==============================

    private async Task InitializeAsync(string requestedInstance, string worldName)
    {
        try
        {
            if (worldName.Length > 0 &&
                WorldPaths.TryResolveInstance(requestedInstance, out var instanceId, out _) &&
                await LoadDetailAsync(instanceId, worldName))
            {
                return;
            }

            await ShowPickerAsync();
        }
        catch (Exception ex)
        {
            AppLog.Error("WorldDetail", ex);
            await AppServices.Dialogs.AlertAsync(Loc.T("打开世界详情失败"), ex.Message, MsgMark.Warning);
        }
    }

    // ============================== 世界列表 ==============================

    private async Task ShowPickerAsync()
    {
        PickerPane.Visibility = Visibility.Visible;
        DetailPane.Visibility = Visibility.Collapsed;
        _worlds.Clear();
        PickerEmpty.Visibility = Visibility.Collapsed;
        WorldListCard.Visibility = Visibility.Collapsed;

        if (!WorldPaths.TryResolveInstance(InstanceContext.CurrentId, out var instanceId, out var error))
        {
            PickerHint.Text = error;
            PickerEmpty.Visibility = Visibility.Visible;
            return;
        }

        _pickerInstanceId = instanceId;

        IReadOnlyList<WorldEntry> entries;
        try
        {
            entries = await Task.Run(() => WorldStore.All(instanceId, stats: false));
        }
        catch (Exception ex)
        {
            AppLog.Error("WorldDetail", ex);
            PickerHint.Text = string.Format(Loc.T("读取存档列表失败：{0}"), ex.Message);
            PickerEmpty.Visibility = Visibility.Visible;
            WorldListCard.Visibility = Visibility.Collapsed;
            return;
        }

        foreach (var entry in entries)
        {
            var icon = entry.HasIcon ? await LoadBitmapAsync(Path.Combine(entry.Dir, "icon.png")) : null;
            _worlds.Add(new WorldPick
            {
                Name = entry.Name,
                Title = entry.LevelName.Length > 0 ? entry.LevelName : entry.Name,
                Detail = string.Format(
                    Loc.T("目录名 {0} · {1}{2} · 最近写入 {3}"),
                    entry.Name,
                    WorldFiles.Human(entry.SizeBytes),
                    entry.LevelDatOk ? "" : Loc.T(" · level.dat 异常"),
                    entry.LastPlayed),
                Icon = icon,
                IconVisibility = icon is null ? Visibility.Collapsed : Visibility.Visible,
                GlyphVisibility = icon is null ? Visibility.Visible : Visibility.Collapsed,
            });
        }

        PickerHint.Text = string.Format(
            Loc.T("请从存档页选一个世界，或直接点下面列表里的一项 · 实例 {0} · 共 {1} 个存档"),
            instanceId,
            _worlds.Count);
        PickerEmpty.Visibility = _worlds.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        WorldListCard.Visibility = _worlds.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private async void OnWorldClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is not WorldPick pick)
            return;

        if (_pickerInstanceId.Length == 0)
            return;

        await LoadDetailAsync(_pickerInstanceId, pick.Name);
    }

    private async void OnBackToList(object sender, RoutedEventArgs e)
    {
        WorldDetailContext.Clear();
        await ShowPickerAsync();
    }

    // ============================== 详情读取 ==============================

    private async Task<bool> LoadDetailAsync(string instanceId, string worldName)
    {
        var result = await Task.Run(() => BuildSnapshot(instanceId, worldName));
        if (result.Snapshot is null)
        {
            AppLog.Warn("WorldDetail", "读取世界失败：" + result.Error);
            await AppServices.Dialogs.AlertAsync(Loc.T("无法打开这个存档"), result.Error, MsgMark.Warning);
            return false;
        }

        await ApplyAsync(result.Snapshot);
        return true;
    }

    private static SnapshotResult BuildSnapshot(string instanceId, string worldName)
    {
        try
        {
            if (!WorldPaths.TryResolveWorld(instanceId, worldName, out var dir, out var error))
                return new SnapshotResult(null, error);

            var level = WorldLevel.Load(dir);
            var meta = WorldMetaStore.Load(dir);
            var sessionLock = WorldSessionLock.Read(dir);
            var lastWrite = File.Exists(Path.Combine(dir, "level.dat"))
                ? new DateTimeOffset(File.GetLastWriteTime(Path.Combine(dir, "level.dat")))
                : new DateTimeOffset(Directory.GetLastWriteTime(dir));

            var regions = new List<RegionRow>();
            long regionBytes = 0;
            try
            {
                foreach (var regionDir in WorldRegion.EnumerateRegionDirs(dir))
                {
                    var prefix = Path.GetRelativePath(dir, regionDir).Replace('\\', '/');
                    foreach (var file in Directory.EnumerateFiles(regionDir, "*.mca", SearchOption.TopDirectoryOnly))
                    {
                        var info = WorldRegion.Inspect(file);
                        regionBytes += info.SizeBytes;
                        regions.Add(new RegionRow
                        {
                            Name = prefix + "/" + info.Name,
                            SizeText = WorldFiles.Human(info.SizeBytes),
                            ChunksText = string.Format(Loc.T("{0} 个区块"), info.Chunks),
                            StatusText = info.Ok ? Loc.T("正常") : info.Problem ?? Loc.T("异常"),
                        });
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                AppLog.Warn("WorldDetail", "枚举区域文件失败:" + ex.Message);
            }

            var players = new List<PlayerRow>();
            var playerDir = Path.Combine(dir, "playerdata");
            if (Directory.Exists(playerDir))
            {
                try
                {
                    foreach (var file in Directory.EnumerateFiles(playerDir, "*.dat", SearchOption.TopDirectoryOnly))
                    {
                        var info = new FileInfo(file);
                        players.Add(new PlayerRow
                        {
                            Name = Path.GetFileNameWithoutExtension(file),
                            SizeText = WorldFiles.Human(info.Length),
                        });
                        if (players.Count >= 200)
                            break;
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    AppLog.Warn("WorldDetail", "枚举玩家数据失败:" + ex.Message);
                }
            }

            byte[]? icon = null;
            var iconPath = Path.Combine(dir, "icon.png");
            if (File.Exists(iconPath))
            {
                try
                {
                    icon = File.ReadAllBytes(iconPath);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    AppLog.Warn("WorldDetail", "读取图标失败:" + ex.Message);
                }
            }

            long size = 0;
            var fileCount = 0;
            try
            {
                size = WorldFiles.DirSize(dir);
                fileCount = WorldFiles.RelativeFiles(dir).Count;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                AppLog.Warn("WorldDetail", "统计目录失败:" + ex.Message);
            }

            return new SnapshotResult(
                new WorldSnapshot
                {
                    InstanceId = instanceId,
                    WorldName = worldName,
                    Dir = dir,
                    Level = level,
                    Meta = meta,
                    LastWrite = lastWrite,
                    SessionLock = sessionLock,
                    SizeBytes = size,
                    FileCount = fileCount,
                    Regions = regions,
                    RegionBytes = regionBytes,
                    Players = players,
                    Icon = icon,
                },
                "");
        }
        catch (Exception ex)
        {
            AppLog.Error("WorldDetail", ex);
            return new SnapshotResult(null, ex.Message);
        }
    }

    private async Task ApplyAsync(WorldSnapshot snapshot)
    {
        _instanceId = snapshot.InstanceId;
        _worldName = snapshot.WorldName;
        _worldDir = snapshot.Dir;

        var level = snapshot.Level;
        var meta = snapshot.Meta;

        NameText.Text = level.Ok && level.LevelName.Length > 0 ? level.LevelName : snapshot.WorldName;
        SubText.Text = string.Format(Loc.T("实例 {0} · 目录名 {1} · {2}"), snapshot.InstanceId, snapshot.WorldName, snapshot.Dir);

        LockBadge.Visibility = meta.Locked ? Visibility.Visible : Visibility.Collapsed;

        var tagText = meta.Tags.Count > 0 ? string.Format(Loc.T("标签：{0}"), string.Join(" · ", meta.Tags)) : "";
        var noteText = string.IsNullOrWhiteSpace(meta.Note) ? "" : string.Format(Loc.T("备注：{0}"), meta.Note);
        TagsText.Text = string.Join("    ", new[] { tagText, noteText }.Where(s => s.Length > 0));
        TagsText.Visibility = TagsText.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

        // 图标
        var iconBytes = snapshot.Icon;
        BitmapImage? icon = null;
        if (iconBytes is { Length: > 0 })
            icon = await BuildBitmapAsync(iconBytes);
        IconImage.Source = icon;
        IconImage.Visibility = icon is null ? Visibility.Collapsed : Visibility.Visible;
        IconGlyph.Visibility = icon is null ? Visibility.Visible : Visibility.Collapsed;

        // 基本信息
        _info.Clear();
        _info.Add(new DetailRow(Loc.T("目录路径"), snapshot.Dir));
        _info.Add(new DetailRow(Loc.T("level.dat"),
            level.Ok
                ? (level.Compressed ? Loc.T("已压缩（gzip）") : Loc.T("未压缩")) + string.Format(Loc.T(" · NBT 载荷 {0}"), WorldFiles.Human(level.PayloadBytes))
                : string.Format(Loc.T("读取失败：{0}"), level.Error ?? Loc.T("未知原因"))));
        _info.Add(new DetailRow(Loc.T("游戏版本"),
            level.Ok && level.VersionName.Length > 0
                ? level.VersionName + " · DataVersion " + level.DataVersion
                : Loc.T("未知（level.dat 不可用）")));
        _info.Add(new DetailRow(Loc.T("最后写入"), DateText.Short(snapshot.LastWrite)));
        _info.Add(new DetailRow(Loc.T("体积"), WorldFiles.Human(snapshot.SizeBytes) + " · " + snapshot.FileCount + " " + Loc.T("个文件")));
        _info.Add(new DetailRow(Loc.T("区域文件"),
            string.Format(Loc.T("{0} 个 · 共 {1}"), snapshot.Regions.Count, WorldFiles.Human(snapshot.RegionBytes))));
        _info.Add(new DetailRow(Loc.T("玩家数据"), string.Format(Loc.T("{0} 个 playerdata 文件"), snapshot.Players.Count)));
        _info.Add(new DetailRow(Loc.T("会话锁"),
            snapshot.SessionLock is { } lockAt
                ? DateText.Short(lockAt) + " " + Loc.T("写入 session.lock")
                : Loc.T("没有 session.lock")));
        _info.Add(new DetailRow(Loc.T("启动器锁定"), meta.Locked ? Loc.T("已锁定") : Loc.T("未锁定")));
        _info.Add(new DetailRow(Loc.T("标签"), meta.Tags.Count > 0 ? string.Join(" · ", meta.Tags) : Loc.T("无")));
        _info.Add(new DetailRow(Loc.T("备注"), string.IsNullOrWhiteSpace(meta.Note) ? Loc.T("无") : meta.Note));
        _info.Add(new DetailRow(Loc.T("元数据更新时间"), meta.UpdatedAt == default
            ? Loc.T("无")
            : DateText.Short(meta.UpdatedAt)));

        // 区域文件
        _regions.Clear();
        foreach (var row in snapshot.Regions)
            _regions.Add(row);
        RegionSummary.Text = string.Format(Loc.T("{0} 个 · 共 {1}"), snapshot.Regions.Count, WorldFiles.Human(snapshot.RegionBytes));
        RegionEmpty.Visibility = snapshot.Regions.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        // 玩家数据
        _players.Clear();
        foreach (var row in snapshot.Players)
            _players.Add(row);
        PlayerSummary.Text = snapshot.Players.Count == 0
            ? Loc.T("还没有 playerdata · 进入世界并被保存一次后才会生成")
            : string.Format(Loc.T("共 {0} 个玩家数据文件（最多显示 200 个）"), snapshot.Players.Count);

        StatusText.Text = Loc.T("数据读自本地文件 · 刷新可重新读取（改动会实时反映）");

        PickerPane.Visibility = Visibility.Collapsed;
        DetailPane.Visibility = Visibility.Visible;
    }

    // ============================== 操作 ==============================

    private void OnOpenDir(object sender, RoutedEventArgs e)
    {
        if (_worldDir.Length == 0 || !Directory.Exists(_worldDir))
            return;

        try
        {
            Process.Start(new ProcessStartInfo("explorer.exe", _worldDir) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            AppLog.Warn("WorldDetail", "打开目录失败:" + ex.Message);
        }
    }

    private async void OnCopyPath(object sender, RoutedEventArgs e)
    {
        if (_worldDir.Length == 0)
            return;

        try
        {
            var package = new DataPackage();
            package.SetText(_worldDir);
            Clipboard.SetContent(package);
            AppServices.Notify.Publish(NotifyKind.Success, Loc.T("已复制存档路径"));
        }
        catch (Exception ex)
        {
            AppLog.Warn("WorldDetail", "复制路径失败:" + ex.Message);
            await AppServices.Dialogs.AlertAsync(Loc.T("复制失败"), ex.Message, MsgMark.Warning);
        }
    }

    private async void OnRefresh(object sender, RoutedEventArgs e)
    {
        if (_worldName.Length == 0)
            await ShowPickerAsync();
        else
            await LoadDetailAsync(_instanceId, _worldName);
    }

    private async void OnBackup(object sender, RoutedEventArgs e)
    {
        if (_worldName.Length == 0)
            return;

        var descriptor = CapabilityBridge.Registry.Find("world.backup");
        if (descriptor is null)
        {
            await AppServices.Dialogs.AlertAsync(Loc.T("备份不可用"), Loc.T("当前构建里没有 world.backup 能力，暂时只能手动复制存档目录。"), MsgMark.Warning);
            return;
        }

        try
        {
            var args = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["worldName"] = _worldName,
                ["instanceId"] = _instanceId,
                ["compress"] = "zip",
                ["includeLevelDat"] = "true",
                ["includePlayerData"] = "true",
                ["includeRegionFiles"] = "true",
                ["includeIcons"] = "true",
                ["verify"] = "sha256",
            };

            var result = await CapabilityBridge.RunAsync(descriptor, args);
            if (result.Ok)
                await LoadDetailAsync(_instanceId, _worldName);
        }
        catch (Exception ex)
        {
            AppLog.Error("WorldDetail", ex);
            await AppServices.Dialogs.AlertAsync(Loc.T("备份失败"), ex.Message, MsgMark.Warning);
        }
    }

    private async void OnDelete(object sender, RoutedEventArgs e)
    {
        if (_worldName.Length == 0)
            return;

        var descriptor = CapabilityBridge.Registry.Find("world.delete");
        if (descriptor is null)
        {
            await AppServices.Dialogs.AlertAsync(Loc.T("删除不可用"), Loc.T("当前构建里没有 world.delete 能力，为安全起见请到目录里手动处理。"), MsgMark.Warning);
            return;
        }

        var ok = await AppServices.Dialogs.ConfirmAsync(
            Loc.T("删除这个世界？"),
            string.Format(
                Loc.T("会把「{0}」挪进实例回收站（trash/worlds），挪之前先打一份 zip 快照，随时可以拿回来。\n\n只会影响 {1} 这个实例下的这一份存档。"),
                NameText.Text,
                _instanceId),
            MsgMark.Warning,
            Loc.T("继续"),
            Loc.T("取消"));

        if (!ok)
            return;

        var typed = await AppServices.Dialogs.PromptAsync(
            Loc.T("输入存档名确认"),
            string.Format(Loc.T("请原样输入存档目录名「{0}」，确认删除。"), _worldName),
            "");

        if (typed is null)
            return;

        if (!typed.Equals(_worldName, StringComparison.OrdinalIgnoreCase))
        {
            await AppServices.Dialogs.AlertAsync(Loc.T("名字不匹配"), string.Format(Loc.T("输入的存档名和「{0}」不一致，已取消删除。"), _worldName), MsgMark.Warning);
            return;
        }

        try
        {
            var args = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["worldName"] = _worldName,
                ["instanceId"] = _instanceId,
                ["confirmName"] = typed,
                ["trash"] = "move",
                ["backupFirst"] = "true",
                ["includePlayerData"] = "true",
                ["includeIcons"] = "true",
                ["confirm"] = "strict",
                ["format"] = "txt",
            };

            var result = await CapabilityBridge.RunAsync(descriptor, args);
            if (!result.Ok)
                return;

            WorldDetailContext.Clear();
            _worldName = "";
            _worldDir = "";
            await ShowPickerAsync();
        }
        catch (Exception ex)
        {
            AppLog.Error("WorldDetail", ex);
            await AppServices.Dialogs.AlertAsync("删除失败", ex.Message, MsgMark.Warning);
        }
    }

    // ============================== 图标 ==============================

    private static async Task<BitmapImage?> LoadBitmapAsync(string path)
    {
        try
        {
            if (!File.Exists(path))
                return null;

            var bytes = await File.ReadAllBytesAsync(path);
            return await BuildBitmapAsync(bytes);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppLog.Warn("WorldDetail", "读取图标失败:" + ex.Message);
            return null;
        }
    }

    private static async Task<BitmapImage?> BuildBitmapAsync(byte[] bytes)
    {
        try
        {
            var bitmap = new BitmapImage();
            using var ras = new InMemoryRandomAccessStream();
            using (var writer = new DataWriter(ras.GetOutputStreamAt(0)))
            {
                writer.WriteBytes(bytes);
                await writer.StoreAsync().AsTask();
            }

            await bitmap.SetSourceAsync(ras).AsTask();
            return bitmap;
        }
        catch (Exception ex)
        {
            AppLog.Warn("WorldDetail", "解码图标失败:" + ex.Message);
            return null;
        }
    }

    // ============================== 数据结构 ==============================

    /// <summary>读盘结果：成功时带上快照，失败时带上原因。</summary>
    private sealed record SnapshotResult(WorldSnapshot? Snapshot, string Error);

    /// <summary>一次读盘得到的完整世界快照。</summary>
    private sealed class WorldSnapshot
    {
        public required string InstanceId { get; init; }
        public required string WorldName { get; init; }
        public required string Dir { get; init; }
        public required WorldLevelData Level { get; init; }
        public required WorldMeta Meta { get; init; }
        public required DateTimeOffset LastWrite { get; init; }
        public DateTimeOffset? SessionLock { get; init; }
        public long SizeBytes { get; init; }
        public int FileCount { get; init; }
        public required IReadOnlyList<RegionRow> Regions { get; init; }
        public long RegionBytes { get; init; }
        public required IReadOnlyList<PlayerRow> Players { get; init; }
        public byte[]? Icon { get; init; }
    }

    /// <summary>基本信息里的一行。</summary>
    public sealed class DetailRow
    {
        public DetailRow()
        {
        }

        public DetailRow(string label, string value)
        {
            Label = label;
            Value = value;
        }

        public string Label { get; init; } = "";
        public string Value { get; init; } = "";
    }

    /// <summary>区域文件列表里的一行。</summary>
    public sealed class RegionRow
    {
        public string Name { get; init; } = "";
        public string SizeText { get; init; } = "";
        public string ChunksText { get; init; } = "";
        public string StatusText { get; init; } = "";
    }

    /// <summary>玩家数据列表里的一行。</summary>
    public sealed class PlayerRow
    {
        public string Name { get; init; } = "";
        public string SizeText { get; init; } = "";
    }

    /// <summary>世界列表里的一行。</summary>
    public sealed class WorldPick
    {
        public string Name { get; init; } = "";
        public string Title { get; init; } = "";
        public string Detail { get; init; } = "";
        public BitmapImage? Icon { get; init; }
        public Visibility IconVisibility { get; init; } = Visibility.Collapsed;
        public Visibility GlyphVisibility { get; init; } = Visibility.Visible;
    }
}
