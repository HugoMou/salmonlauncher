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
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;
using SL.App.Infrastructure;
using SL.App.Notify;
using SL.Core.Capabilities;
using SL.Core.Capabilities.Executors;
using SL.Core.Logging;
using SL.App.Localization;
using Windows.ApplicationModel.DataTransfer;

namespace SL.App.Pages;

/// <summary>
/// 服务器清单页：收藏常用服务器、批量 Ping 出在线人数与延迟、复制地址、编辑与删除。
/// 数据落在 <c>config\servers.json</c>，与能力层 srv.* 共用同一个 <see cref="ServerStore"/>。
/// </summary>
public sealed partial class ServersPage : Page
{
    private static readonly TimeSpan PingTimeout = TimeSpan.FromSeconds(3);

    private readonly ObservableCollection<ServerRow> _rows = new();
    private readonly List<ServerRow> _all = new();

    public ServersPage()
    {
        InitializeComponent();
        ServerList.ItemsSource = _rows;
        Loaded += (_, _) => Reload();
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        Reload();
    }

    // ------------------------------------------------------------ 加载

    private void Reload()
    {
        try
        {
            _all.Clear();
            foreach (var entry in ServerStore.Load())
                _all.Add(new ServerRow(entry));

            // 收藏优先，其次按最近连接时间倒序
            var ordered = _all
                .OrderByDescending(row => row.Favorite)
                .ThenByDescending(row => row.Entry.LastConnectedAt)
                .ToList();

            _all.Clear();
            _all.AddRange(ordered);
            ApplyFilter();
        }
        catch (Exception ex)
        {
            AppLog.Error("Servers", ex);
            AppServices.Notify.Publish(NotifyKind.Error, string.Format(Loc.T("读取服务器清单失败：{0}"), ex.Message));
        }
    }

    private void ApplyFilter()
    {
        var keyword = SearchBox.Text?.Trim() ?? "";
        _rows.Clear();

        foreach (var row in _all)
        {
            if (keyword.Length > 0
                && row.Name.IndexOf(keyword, StringComparison.OrdinalIgnoreCase) < 0
                && row.Address.IndexOf(keyword, StringComparison.OrdinalIgnoreCase) < 0)
                continue;

            _rows.Add(row);
        }

        CountText.Text = keyword.Length == 0
            ? string.Format(Loc.T("共 {0} 台服务器"), _all.Count)
            : string.Format(Loc.T("匹配 {0} / {1} 台"), _rows.Count, _all.Count);

        EmptyState.Visibility = _all.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnSearchChanged(object sender, TextChangedEventArgs e) => ApplyFilter();

    // ------------------------------------------------------------ 添加 / 编辑

    private async void OnAdd(object sender, RoutedEventArgs e)
    {
        try
        {
            var name = new TextBox { PlaceholderText = Loc.T("显示名称（留空则用地址）"), CornerRadius = new CornerRadius(6) };
            var address = new TextBox { PlaceholderText = "play.example.com 或 play.example.com:25565", CornerRadius = new CornerRadius(6) };
            var hint = new TextBlock
            {
                FontSize = 12,
                Foreground = (Brush)Application.Current.Resources["Brush.FgDim"],
                TextWrapping = TextWrapping.Wrap,
                Visibility = Visibility.Collapsed,
            };

            var body = new StackPanel { Spacing = 10 };
            body.Children.Add(name);
            body.Children.Add(address);
            body.Children.Add(hint);

            var dialog = new ContentDialog
            {
                XamlRoot = XamlRoot,
                Title = Loc.T("添加服务器"),
                Content = body,
                PrimaryButtonText = Loc.T("保存"),
                CloseButtonText = Loc.T("取消"),
                DefaultButton = ContentDialogButton.Primary,
            };

            var result = await AppServices.Dialogs.ShowCustomAsync(dialog).ConfigureAwait(true);
            if (result != ContentDialogResult.Primary)
                return;

            var rawAddress = address.Text?.Trim() ?? "";
            if (rawAddress.Length == 0)
            {
                AppServices.Notify.Publish(NotifyKind.Error, Loc.T("地址不能为空"));
                return;
            }

            if (!ServerAddress.TryParse(rawAddress, out var endpoint, out var addressError))
            {
                AppServices.Notify.Publish(NotifyKind.Error, string.Format(Loc.T("地址无效：{0}"), addressError));
                return;
            }

            var display = name.Text?.Trim() ?? "";
            if (display.Length == 0)
                display = endpoint.Text;

            var save = ServerStore.Update(servers =>
            {
                if (ServerStore.Find(servers, display) is not null)
                    return CapabilityResult.Fail("SRV_SAME_NAME", string.Format(Loc.T("已存在同名服务器：{0}"), display));

                if (ServerStore.FindByAddress(servers, endpoint.Text) is not null)
                    return CapabilityResult.Fail("SRV_SAME_ADDRESS", string.Format(Loc.T("该地址已在清单里：{0}"), endpoint.Text));

                servers.Add(new ServerEntry
                {
                    Name = display,
                    Address = endpoint.Text,
                    AddedAt = DateTimeOffset.Now,
                });

                return CapabilityResult.Success(string.Format(Loc.T("已添加 {0}"), display));
            });

            if (!save.Ok)
            {
                AppServices.Notify.Publish(NotifyKind.Error, save.Message);
                return;
            }

            AppServices.Notify.Publish(NotifyKind.Success, save.Message);
            Reload();
            _ = PingRowAsync(_all.FirstOrDefault(row => row.Name == display));
        }
        catch (Exception ex)
        {
            AppLog.Error("Servers", ex);
            AppServices.Notify.Publish(NotifyKind.Error, string.Format(Loc.T("添加失败：{0}"), ex.Message));
        }
    }

    private async void OnEdit(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not ServerRow row)
            return;

        try
        {
            var name = new TextBox { Text = row.Name, CornerRadius = new CornerRadius(6) };
            var address = new TextBox { Text = row.Address, CornerRadius = new CornerRadius(6) };

            var body = new StackPanel { Spacing = 10 };
            body.Children.Add(new TextBlock { Text = Loc.T("名称"), FontSize = 12 });
            body.Children.Add(name);
            body.Children.Add(new TextBlock { Text = Loc.T("地址"), FontSize = 12 });
            body.Children.Add(address);

            var dialog = new ContentDialog
            {
                XamlRoot = XamlRoot,
                Title = "编辑服务器",
                Content = body,
                PrimaryButtonText = Loc.T("保存"),
                CloseButtonText = Loc.T("取消"),
                DefaultButton = ContentDialogButton.Primary,
            };

            if (await AppServices.Dialogs.ShowCustomAsync(dialog).ConfigureAwait(true) != ContentDialogResult.Primary)
                return;

            var newName = name.Text?.Trim() ?? "";
            var rawAddress = address.Text?.Trim() ?? "";
            if (newName.Length == 0 || rawAddress.Length == 0)
            {
                AppServices.Notify.Publish(NotifyKind.Error, "名称与地址都不能为空");
                return;
            }

            if (!ServerAddress.TryParse(rawAddress, out var endpoint, out var addressError))
            {
                AppServices.Notify.Publish(NotifyKind.Error, string.Format(Loc.T("地址无效：{0}"), addressError));
                return;
            }

            var oldName = row.Name;
            var save = ServerStore.Update(servers =>
            {
                var target = ServerStore.Find(servers, oldName);
                if (target is null)
                    return CapabilityResult.Fail("SRV_NOT_FOUND", "清单里已经找不到 " + oldName);

                if (!string.Equals(oldName, newName, StringComparison.OrdinalIgnoreCase)
                    && ServerStore.Find(servers, newName) is not null)
                    return CapabilityResult.Fail("SRV_SAME_NAME", "已存在同名服务器：" + newName);

                target.Name = newName;
                target.Address = endpoint.Text;
                return CapabilityResult.Success("已更新 " + newName);
            });

            if (!save.Ok)
            {
                AppServices.Notify.Publish(NotifyKind.Error, save.Message);
                return;
            }

            AppServices.Notify.Publish(NotifyKind.Success, save.Message);
            Reload();
        }
        catch (Exception ex)
        {
            AppLog.Error("Servers", ex);
            AppServices.Notify.Publish(NotifyKind.Error, "编辑失败：" + ex.Message);
        }
    }

    // ------------------------------------------------------------ 删除 / 收藏 / 复制

    private async void OnDelete(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not ServerRow row)
            return;

        try
        {
            var dialog = new ContentDialog
            {
                XamlRoot = XamlRoot,
                Title = "删除服务器",
                Content = "确定要从清单里移除「" + row.Name + "」吗？",
                PrimaryButtonText = "删除",
                CloseButtonText = Loc.T("取消"),
                DefaultButton = ContentDialogButton.Close,
            };

            if (await AppServices.Dialogs.ShowCustomAsync(dialog).ConfigureAwait(true) != ContentDialogResult.Primary)
                return;

            var result = ServerStore.Update(servers =>
            {
                var index = servers.FindIndex(s => string.Equals(s.Name, row.Name, StringComparison.OrdinalIgnoreCase));
                if (index < 0)
                    return CapabilityResult.Fail("SRV_NOT_FOUND", "清单里已经找不到 " + row.Name);

                servers.RemoveAt(index);
                return CapabilityResult.Success("已删除 " + row.Name);
            });

            AppServices.Notify.Publish(result.Ok ? NotifyKind.Success : NotifyKind.Error, result.Message);
            Reload();
        }
        catch (Exception ex)
        {
            AppLog.Error("Servers", ex);
            AppServices.Notify.Publish(NotifyKind.Error, "删除失败：" + ex.Message);
        }
    }

    private void OnToggleFavorite(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not ServerRow row)
            return;

        try
        {
            var wanted = !row.Favorite;
            var result = ServerStore.Update(servers =>
            {
                var target = ServerStore.Find(servers, row.Name);
                if (target is null)
                    return CapabilityResult.Fail("SRV_NOT_FOUND", "清单里已经找不到 " + row.Name);

                target.Favorite = wanted;
                return CapabilityResult.Success((wanted ? "已收藏 " : "已取消收藏 ") + row.Name);
            });

            if (!result.Ok)
            {
                AppServices.Notify.Publish(NotifyKind.Error, result.Message);
                return;
            }

            row.Favorite = wanted;
            AppServices.Notify.Publish(NotifyKind.Info, result.Message);
            Reload();
        }
        catch (Exception ex)
        {
            AppLog.Error("Servers", ex);
            AppServices.Notify.Publish(NotifyKind.Error, "收藏失败：" + ex.Message);
        }
    }

    private void OnCopy(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not ServerRow row)
            return;

        try
        {
            var package = new DataPackage();
            package.SetText(row.Address);
            Clipboard.SetContent(package);
            AppServices.Notify.Publish(NotifyKind.Info, "已复制地址：" + row.Address);
        }
        catch (Exception ex)
        {
            AppLog.Error("Servers", ex);
            AppServices.Notify.Publish(NotifyKind.Error, "复制失败：" + ex.Message);
        }
    }

    // ------------------------------------------------------------ Ping

    private async void OnPing(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not ServerRow row)
            return;

        await PingRowAsync(row);
    }

    private async void OnRefreshAll(object sender, RoutedEventArgs e)
    {
        if (_rows.Count == 0)
        {
            AppServices.Notify.Publish(NotifyKind.Info, "清单里还没有服务器");
            return;
        }

        RefreshButton.IsEnabled = false;
        try
        {
            // 并发 4 台一批，避免一次开几十个 TCP 连接
            var batch = new List<Task>();
            foreach (var row in _rows.ToList())
            {
                batch.Add(PingRowAsync(row));
                if (batch.Count >= 4)
                {
                    await Task.WhenAll(batch);
                    batch.Clear();
                }
            }

            if (batch.Count > 0)
                await Task.WhenAll(batch);
        }
        finally
        {
            RefreshButton.IsEnabled = true;
        }
    }

    private async Task PingRowAsync(ServerRow? row)
    {
        if (row is null)
            return;

        if (!ServerAddress.TryParse(row.Address, out var endpoint, out _))
        {
            row.SetOffline(Loc.T("地址无效"));
            return;
        }

        row.SetPending();

        try
        {
            var ping = await ServerPing.QueryAsync(endpoint, PingTimeout, CancellationToken.None);
            row.SetOnline(ping);
        }
        catch (OperationCanceledException)
        {
            row.SetOffline(Loc.T("连接超时"));
        }
        catch (Exception ex)
        {
            row.SetOffline(ex.Message.Length > 40 ? ex.Message[..40] : ex.Message);
        }
    }
}

/// <summary>服务器列表里的一行：把 <see cref="ServerEntry"/> 包装成可通知的属性。</summary>
public sealed class ServerRow : INotifyPropertyChanged
{
    private static readonly SolidColorBrush OnlineBrush = new(Colors.SeaGreen);
    private static readonly SolidColorBrush OfflineBrush = new(Colors.IndianRed);
    private static readonly SolidColorBrush PendingBrush = new(Colors.Goldenrod);
    private static readonly SolidColorBrush UnknownBrush = new(Colors.Gray);

    private string _statusText = Loc.T("尚未刷新");
    private string _playersText = "—";
    private string _latencyText = "";
    private Brush _statusBrush = UnknownBrush;

    public ServerRow(ServerEntry entry) => Entry = entry;

    public ServerEntry Entry { get; }

    public string Name => Entry.Name;

    public string Address => Entry.Address;

    public bool Favorite
    {
        get => Entry.Favorite;
        set
        {
            Entry.Favorite = value;
            Raise(nameof(Favorite));
            Raise(nameof(FavoriteGlyph));
            Raise(nameof(FavoriteVisibility));
        }
    }

    public string FavoriteGlyph => "\uE735";

    public Visibility FavoriteVisibility => Entry.Favorite ? Visibility.Visible : Visibility.Collapsed;

    public string StatusText
    {
        get => _statusText;
        private set
        {
            _statusText = value;
            Raise(nameof(StatusText));
        }
    }

    public string PlayersText
    {
        get => _playersText;
        private set
        {
            _playersText = value;
            Raise(nameof(PlayersText));
        }
    }

    public string LatencyText
    {
        get => _latencyText;
        private set
        {
            _latencyText = value;
            Raise(nameof(LatencyText));
        }
    }

    public Brush StatusBrush
    {
        get => _statusBrush;
        private set
        {
            _statusBrush = value;
            Raise(nameof(StatusBrush));
        }
    }

    public void SetPending()
    {
        StatusBrush = PendingBrush;
        StatusText = Loc.T("正在刷新…");
        LatencyText = "";
    }

    public void SetOnline(ServerPingResult ping)
    {
        StatusBrush = OnlineBrush;
        StatusText = ping.Motd.Length > 0 ? ping.Motd : string.Format(Loc.T("在线 · {0}"), ping.Version);
        PlayersText = ping.Online + " / " + ping.MaxPlayers;
        LatencyText = ping.LatencyMs + " ms";
    }

    public void SetOffline(string reason)
    {
        StatusBrush = OfflineBrush;
        StatusText = string.Format(Loc.T("离线或无法连接 · {0}"), reason);
        PlayersText = "—";
        LatencyText = "";
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void Raise([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
