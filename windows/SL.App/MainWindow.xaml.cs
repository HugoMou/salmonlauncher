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
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Windowing;
using SL.App.Dialogs;
using SL.App.Infrastructure;
using SL.App.Localization;
using SL.App.Navigation;
using SL.App.Notify;
using SL.App.Pages;
using SL.App.Themes;
using Windows.Graphics;
using Windows.Storage;
using Windows.Storage.Streams;
using System.Runtime.InteropServices;

namespace SL.App;

public sealed partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();

        Title = "SalmonLauncher";
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);
        ApplyBackdropPreference();
        AppServices.Settings.Changed += _ => DispatcherQueue.TryEnqueue(ApplyBackdropPreference);

        var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
        var scale = GetDpiForWindow(hwnd) / 96.0;
        if (scale <= 0)
            scale = 1.0;

        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.PreferredMinimumWidth = (int)(980 * scale);
            presenter.PreferredMinimumHeight = (int)(640 * scale);
        }

        var area = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary).WorkArea;
        var width = System.Math.Min((int)(1180 * scale), area.Width - 24);
        var height = System.Math.Min((int)(780 * scale), area.Height - 24);
        AppWindow.Resize(new SizeInt32(width, height));

        // 居中并确保整窗落在工作区内：窗口位置被系统恢复到屏幕外时，底部按钮会点不到
        var x = area.X + System.Math.Max(0, (area.Width - width) / 2);
        var y = area.Y + System.Math.Max(0, (area.Height - height) / 2);
        AppWindow.Move(new PointInt32(x, y));
        SetWindowIcon();

        BuildMenu();
        Loc.ApplyTo(RootGrid);
        NotifyHost.ItemsSource = AppServices.Notify.Items;
        RefreshPaneAccount();
        AppServices.Settings.Changed += _ => DispatcherQueue.TryEnqueue(RefreshPaneAccount);

        RootGrid.Loaded += async (_, _) =>
        {
            AppServices.Dialogs.Attach(RootGrid.XamlRoot);
            Loc.ApplyTo(RootGrid);

            // Headless modpack import (scriptable + used to exercise the importer without the window).
            if (Diagnostics.PackImportCli.IsEnabled)
            {
                await Task.Delay(300);
                var code = await Diagnostics.PackImportCli.RunAsync();
                Application.Current.Exit();
                Environment.ExitCode = code;
                return;
            }

            // Documentation screenshot pass: render every page and quit. Kept ahead of the normal
            // startup dialogs so the frames show pages, not a changelog overlay.
            if (Diagnostics.ScreenCapture.IsEnabled)
            {
                await Task.Delay(600);

                var target = Diagnostics.ScreenCapture.RequestedPage;
                if (target is not null
                    && target.StartsWith("onboard-", StringComparison.OrdinalIgnoreCase)
                    && int.TryParse(target["onboard-".Length..], out var step))
                {
                    Onboarding.ShowStepForCapture(step);
                    await Task.Delay(1200);
                    await Diagnostics.ScreenCapture.CaptureAsync(
                        RootGrid,
                        Path.Combine(Diagnostics.ScreenCapture.RequestedFolder!, $"onboard-{step}.png"));
                }
                else
                {
                    await Diagnostics.ScreenCapture.RunAsync(RootGrid, Diagnostics.ScreenCapture.RequestedFolder!);
                }

                Application.Current.Exit();
                return;
            }

            if (AppServices.Settings.Current.OnboardingCompleted)
            {
                await EnsureTermsAsync();
                await ShowWhatsNewAsync();
                await CheckLauncherUpdateAsync();
            }
            else
            {
                Onboarding.Visibility = Visibility.Visible;
            }
        };
        Onboarding.Completed += async () => await EnsureTermsAsync();
        AppServices.Nav.CurrentChanged += () => DispatcherQueue.TryEnqueue(SyncShell);
        ThemeManager.ThemeChanged += () => DispatcherQueue.TryEnqueue(ApplyTheme);
        Loc.Changed += () => DispatcherQueue.TryEnqueue(OnLanguageChanged);

        ApplyAnimationPreference();
        RegisterCommandPaletteShortcut();
        AppServices.Settings.Changed += _ => DispatcherQueue.TryEnqueue(ApplyAnimationPreference);
        AppServices.Nav.Attach(NavFrame);
        SyncShell();
        ApplyTheme();
    }

    // ---------------------------------------------------------- 命令面板

    /// <summary>注册全局快捷键：Ctrl+K 打开命令面板，Ctrl+Z 撤销上一步。</summary>
    private void RegisterCommandPaletteShortcut()
    {
        try
        {
            var palette = new Microsoft.UI.Xaml.Input.KeyboardAccelerator
            {
                Key = Windows.System.VirtualKey.K,
                Modifiers = Windows.System.VirtualKeyModifiers.Control,
            };
            palette.Invoked += async (_, args) =>
            {
                args.Handled = true;
                await ShowCommandPaletteAsync();
            };
            RootGrid.KeyboardAccelerators.Add(palette);

            var undo = new Microsoft.UI.Xaml.Input.KeyboardAccelerator
            {
                Key = Windows.System.VirtualKey.Z,
                Modifiers = Windows.System.VirtualKeyModifiers.Control,
            };
            undo.Invoked += async (_, args) =>
            {
                args.Handled = true;
                await Capabilities.CapabilityBridge.UndoLastAsync();
            };
            RootGrid.KeyboardAccelerators.Add(undo);
        }
        catch (Exception ex)
        {
            Core.Logging.AppLog.Warn("Shell", "注册快捷键失败:" + ex.Message);
        }
    }

    /// <summary>标题栏的搜索按钮：等同 Ctrl+K。</summary>
    private async void OnSearchClick(object sender, RoutedEventArgs e) => await ShowCommandPaletteAsync();

    /// <summary>打开命令面板。</summary>
    private async Task ShowCommandPaletteAsync()
    {
        try
        {
            var dialog = new Controls.CommandPaletteDialog { XamlRoot = RootGrid.XamlRoot };
            await AppServices.Dialogs.ShowCustomAsync(dialog);
        }
        catch (Exception ex)
        {
            Core.Logging.AppLog.Warn("Shell", "打开命令面板失败:" + ex.Message);
        }
    }

    /// <summary>卡片动效总开关：关闭后页面切换不再播放转场动画。</summary>
    private void ApplyAnimationPreference()
    {
        try
        {
            if (AppServices.Settings.Current.EnableCardAnimation)
            {
                if (NavFrame.ContentTransitions is null || NavFrame.ContentTransitions.Count == 0)
                {
                    var transitions = new Microsoft.UI.Xaml.Media.Animation.TransitionCollection
                    {
                        new Microsoft.UI.Xaml.Media.Animation.NavigationThemeTransition(),
                    };
                    NavFrame.ContentTransitions = transitions;
                }
            }
            else
            {
                NavFrame.ContentTransitions = null;
            }
        }
        catch (Exception ex)
        {
            Core.Logging.AppLog.Warn("Shell", "应用动效设置失败:" + ex.Message);
        }
    }

    // ---------------------------------------------------------- Window icon

    /// <summary>
    /// Apply window backdrop from settings. Mica is opt-in and only available on Windows 11+;
    /// the default is the normal palette background (no Mica).
    /// </summary>
    private void ApplyBackdropPreference()
    {
        try
        {
            var wantMica = AppServices.Settings.Current.UseMicaBackdrop;
            if (wantMica)
            {
                if (Environment.OSVersion.Version.Build < 22000)
                {
                    Core.Logging.AppLog.Info("Shell", "系统版本低于 Windows 11，Mica 不可用，使用普通背景");
                    SystemBackdrop = null;
                }
                else if (SystemBackdrop is not MicaBackdrop)
                {
                    SystemBackdrop = new MicaBackdrop();
                }
            }
            else
            {
                SystemBackdrop = null;
            }
        }
        catch (Exception ex)
        {
            Core.Logging.AppLog.Warn("Shell", "应用窗口背景失败:" + ex.Message);
            SystemBackdrop = null;
        }

        // Re-evaluate content surface for the current wallpaper/backdrop combination.
    }

    /// <summary>Taskbar / Alt+Tab icon: bundled Assets\Logo.ico (with multiple sizes from 16 to 256).</summary>
    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);

    private void SetWindowIcon()
    {
        try
        {
            var icon = System.IO.Path.Combine(AppContext.BaseDirectory, "Assets", "Logo.ico");
            if (System.IO.File.Exists(icon))
                AppWindow.SetIcon(icon);
        }
        catch (Exception ex)
        {
            Core.Logging.AppLog.Warn("Shell", "设置窗口图标失败:" + ex.Message);
        }
    }

    // ---------------------------------------------------------- First-launch agreement

    private async Task EnsureTermsAsync()
    {
        var settings = AppServices.Settings.Current;

        // Accepting an older revision of the agreement does not cover the current one, so ask again
        // when the stored version is stale. An empty value means the user accepted before the
        // version was recorded, which also needs confirming once.
        var upToDate = settings.TermsAccepted
                       && string.Equals(settings.TermsVersion, TermsPage.CurrentTermsVersion,
                           StringComparison.OrdinalIgnoreCase);
        if (upToDate)
            return;

        var outdated = settings.TermsAccepted && !upToDate;

        var agreed = await AppServices.Dialogs.ConfirmAsync(
            Loc.T("用户协议与免责声明"),
            (outdated
                ? Loc.T("用户协议已更新，请阅读并确认新版本后继续使用。") + "\n\n"
                : "")
            + Loc.T("SalmonLauncher 为第三方免费工具,与 Mojang Studios、Microsoft 无隶属或授权关系;Minecraft 是 Mojang Studios 的商标。")
            + "\n\n"
            + Loc.T("本软件不含任何统计、埋点或广告组件,不会收集你的设备信息、游戏行为或个人信息。仅在排查问题时,你主动分享的日志文件会被读取。")
            + "\n\n"
            + $"{Loc.T("版本")} {Core.Boot.Runtime.AppVersion} · {Loc.T("条款版本")} {TermsPage.CurrentTermsVersion} · {Loc.T("使用本软件即表示你已阅读并接受以下全部条款。")}",
            MsgMark.Info,
            Loc.T("同意并继续"),
            Loc.T("关闭")).ConfigureAwait(true);

        if (!agreed)
        {
            Application.Current.Exit();
            return;
        }

        AppServices.Settings.Update(c =>
        {
            c.TermsAccepted = true;
            c.TermsVersion = TermsPage.CurrentTermsVersion;
        });
        AppServices.Notify.Publish(NotifyKind.Success, Loc.T("同意并继续"));
    }

    // ---------------------------------------------------------- Update announcement

    /// <summary>Show the release notes once per launcher version.</summary>
    private async Task ShowWhatsNewAsync()
    {
        try
        {
            var lastSeen = AppServices.Settings.Current.LastSeenVersion;

            // 首次安装：只记录版本，不弹公告
            if (WhatsNew.IsFirstInstall(lastSeen))
            {
                WhatsNew.MarkSeen();
                return;
            }

            if (!WhatsNew.ShouldShow(lastSeen))
                return;

            // Record it before showing: if the window is closed while the dialog is open, or the
            // user never dismisses it, the announcement must not appear again on every launch.
            WhatsNew.MarkSeen();

            var dialog = new WhatsNewDialog(WhatsNew.Version, WhatsNew.Items);
            await AppServices.Dialogs.ShowCustomAsync(dialog);
        }
        catch (Exception ex)
        {
            Core.Logging.AppLog.Warn("Shell", "显示更新公告失败:" + ex.Message);
        }
    }

    /// <summary>
    /// Query the release page at startup when the user left the option on. This only notifies:
    /// nothing is downloaded or installed until the user confirms in Settings.
    /// </summary>
    private async Task CheckLauncherUpdateAsync()
    {
        if (!AppServices.Settings.Current.CheckLauncherUpdateOnStart)
            return;

        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            var release = await LauncherUpdater.GetLatestAsync(timeout.Token);
            if (!LauncherUpdater.IsNewer(release))
                return;

            // Announce a given release once. Without this the same "new version available" notice
            // would pop up on every launch until the user installs it.
            var tag = release.Tag ?? "";
            if (string.IsNullOrWhiteSpace(tag))
                return;
            if (string.Equals(AppServices.Settings.Current.LastUpdateNoticeTag, tag, StringComparison.OrdinalIgnoreCase))
                return;

            AppServices.Settings.Update(c => c.LastUpdateNoticeTag = tag);
            AppServices.Notify.Publish(NotifyKind.Info,
                string.Format(Loc.T("发现新版本 {0}，可在「外观与设置 → 软件更新」中安装"), tag));
        }
        catch (Exception ex)
        {
            // A failed background check is silent by design: it must never block startup.
            Core.Logging.AppLog.Info("Shell", "启动时检查更新未完成:" + ex.Message);
        }
    }

    // ---------------------------------------------------------- Navigation menu

    private void BuildMenu()
    {
        NavView.MenuItems.Clear();
        var cfg = AppServices.Settings.Current;
        var customOrder = cfg.CustomNavOrder ?? [];
        var hidden = cfg.HiddenNavItems ?? [];

        // Build a flat list of all nav items with their group titles
        var allItems = new List<(string GroupTitle, NavGroups.Item Item)>();
        foreach (var group in NavGroups.All)
        {
            foreach (var item in group.Items)
            {
                allItems.Add((group.Title, item));
                if (item.Children != null)
                {
                    foreach (var child in item.Children)
                        allItems.Add((group.Title, child));
                }
            }
        }

        // Filter out hidden items
        var visibleItems = allItems.Where(x => !hidden.Contains(x.Item.Key)).ToList();

        // Sort: custom order first (pinned), then remaining in original order
        var ordered = visibleItems
            .OrderBy(x => customOrder.IndexOf(x.Item.Key) >= 0 ? customOrder.IndexOf(x.Item.Key) : int.MaxValue)
            .ThenBy(x => Array.IndexOf(allItems.Select(a => a.Item.Key).ToArray(), x.Item.Key))
            .ToList();

        // Group by group title and build menu
        var grouped = ordered.GroupBy(x => x.GroupTitle).ToDictionary(g => g.Key, g => g.Select(x => x.Item).ToList());

        foreach (var group in NavGroups.All)
        {
            if (!grouped.TryGetValue(group.Title, out var items) || items.Count == 0)
                continue;

            NavView.MenuItems.Add(new NavigationViewItemHeader
            {
                Content = Loc.T(group.Title),
                MinHeight = 28,
                FontSize = 12,
                Margin = new Thickness(14, 8, 0, 2),
                Opacity = 0.75,
            });
            foreach (var item in items)
                NavView.MenuItems.Add(BuildNavItem(item));
        }
    }

    /// <summary>
    /// 造一条导航项；带子项时做成可展开的「更多」，父项本身不参与导航（Tag 留空）。
    /// </summary>
    private static NavigationViewItem BuildNavItem(NavGroups.Item item)
    {
        var node = new NavigationViewItem
        {
            Content = Loc.T(item.Label),
            Tag = item.Children is null ? item.Key : null,
            Icon = new FontIcon { Glyph = item.Glyph },
            MinHeight = 34,
            FontSize = 13,
            Margin = new Thickness(6, 1, 6, 1),
            Padding = new Thickness(10, 0, 10, 0),
            CornerRadius = new CornerRadius(7),
        };

        if (item.Children is { Length: > 0 } children)
        {
            foreach (var child in children)
                node.MenuItems.Add(BuildNavItem(child));
        }

        return node;
    }

    private void OnNavItemInvoked(NavigationView sender, NavigationViewItemInvokedEventArgs args)
    {
        if (args.InvokedItemContainer?.Tag is string key)
            AppServices.Nav.Navigate(key);
    }

    private void OnAccountClick(object sender, RoutedEventArgs e)
        => AppServices.Nav.Navigate("st.account");

    /// <summary>Fill the pane footer with the active account and build version.</summary>
    private void RefreshPaneAccount()
    {
        var settings = AppServices.Settings.Current;
        var repo = SL.Core.Account.AccountStore.Load();
        var active = repo.Accounts.FirstOrDefault(a => a.Id == repo.ActiveId);
        PaneAccountGlyph.Glyph = active?.Kind == "msa" ? "\uE8EA" : "\uE77B";
        PaneAccountName.Text = active?.Name ?? settings.AccountName;
        PaneAccountDetail.Text = active is null
            ? Loc.T("离线账户")
            : active.Kind == "msa" ? Loc.T("正版账户") : Loc.T("离线账户");
        PaneVersionText.Text = $"{Loc.T("版本")} {SL.Core.Boot.Runtime.AppVersion}";
    }

    /// <summary>Navigation changed -> sync the title-bar context and NavigationView selection.</summary>
    private void SyncShell()
    {
        var key = AppServices.Nav.CurrentKey;
        var spec = PageCatalog.Get(key);

        PageTitleText.Text = Loc.T(spec.Title);

        var item = FindItem(NavView.MenuItems, key);
        if (item is not null && !ReferenceEquals(NavView.SelectedItem, item))
            NavView.SelectedItem = item;

        // 选中的是被收进「更多」的二级页面时，把父项自动展开，否则用户看不到自己在哪儿。
        if (item is not null && FindParent(NavView.MenuItems, item) is { } parent)
            NavView.Expand(parent);
    }

    private static NavigationViewItem? FindParent(IList<object> items, NavigationViewItem target)
    {
        foreach (var obj in items)
        {
            if (obj is not NavigationViewItem nvi)
                continue;
            foreach (var child in nvi.MenuItems)
            {
                if (ReferenceEquals(child, target))
                    return nvi;
            }

            if (FindParent(nvi.MenuItems, target) is { } deeper)
                return deeper;
        }

        return null;
    }

    private static NavigationViewItem? FindItem(IList<object> items, string tag)
    {
        foreach (var obj in items)
        {
            if (obj is not NavigationViewItem nvi)
                continue;
            if (Equals(nvi.Tag, tag))
                return nvi;
            if (nvi.MenuItems.Count > 0 && FindItem(nvi.MenuItems, tag) is { } inner)
                return inner;
        }
        return null;
    }

    // ---------------------------------------------------------- Language

    private void OnLanguageChanged()
    {
        BuildMenu();
        SyncShell();
        Loc.ApplyTo(RootGrid);
        AppServices.Nav.ReloadCurrent();
    }

    // ---------------------------------------------------------- Theme and wallpaper

    public void ApplyTheme()
    {
        RootGrid.RequestedTheme = ThemeManager.IsDark ? ElementTheme.Dark : ElementTheme.Light;
        WallpaperScrim.Background = ThemedBrush("Brush.WallpaperScrim");

        // 背景壁纸：内置壁纸 / 自定义图片 / 无背景；壁纸层独立于深浅色主题。
        var image = ThemeWallpapers.ResolveImage();
        if (!string.IsNullOrEmpty(image))
        {
            WallpaperBrush.ImageSource = new BitmapImage(new Uri(image));
            WallpaperLayer.Visibility = Visibility.Visible;
        }
        else
        {
            WallpaperBrush.ImageSource = null;
            WallpaperLayer.Visibility = Visibility.Collapsed;
        }

        var useMica = AppServices.Settings.Current.UseMicaBackdrop && SystemBackdrop is not null;
        SetContentBackground(ThemedBrush(useMica ? "Brush.PageBgMica" : "Brush.PageBg"));
    }

    /// <summary>The top notification area and page area share one background layer to keep the wallpaper from showing a color band under the title.</summary>
    private void SetContentBackground(Brush? brush)
    {
        ContentRoot.Background = brush;
        PageHost.Background = brush;
    }

    /// <summary>Get a brush from the current theme dictionary.</summary>
    private static Brush? ThemedBrush(string key)
    {
        var resources = Application.Current.Resources;
        var dictKey = ThemeManager.IsDark ? "Default" : "Light";
        if (resources.ThemeDictionaries.TryGetValue(dictKey, out var dict)
            && dict is ResourceDictionary rd
            && rd.TryGetValue(key, out var value)
            && value is Brush brush)
            return brush;
        return null;
    }
}
