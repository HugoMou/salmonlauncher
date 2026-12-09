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
using Microsoft.UI.Xaml.Navigation;
using SL.App.Infrastructure;
using SL.App.Localization;
using SL.App.Notify;
using SL.App.Themes;
using SL.Core.Logging;
using Windows.Storage.Pickers;
using WinRT.Interop;

namespace SL.App.Pages;

/// <summary>Appearance page: black / white theme (follow system by default), accent colour, image wallpapers and custom background.</summary>
public sealed partial class AppearancePage : Page
{
    private bool _loading;

    public AppearancePage()
    {
        InitializeComponent();
        LoadConfig();
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        LoadConfig();
    }

    private void OnRootLoaded(object sender, RoutedEventArgs e)
    {
        SubtitleText.Text = Loc.T("黑白两种主题、配色、背景壁纸与自定义背景，全部即时生效并自动保存。");
        ThemeTitleText.Text = Loc.T("主题");
        ThemeModeLabel.Text = Loc.T("主题模式");
        ModeSystem.Content = Loc.T("跟随系统");
        ModeLight.Content = Loc.T("浅色");
        ModeDark.Content = Loc.T("深色");
        ThemeHintText.Text = Loc.T("浅色即白色主题,深色即黑色主题;选「跟随系统」时随 Windows 的浅色/深色设置切换。");
        WindowBackdropLabel.Text = Loc.T("窗口背景");
        MicaTitleText.Text = Loc.T("云母材质 (Mica)");
        MicaDescText.Text = Loc.T("Windows 11 半透明云母背景，默认开启；关闭后使用不透明背景。");
        AnimationLabel.Text = Loc.T("界面动效");
        AnimTitleText.Text = Loc.T("卡片动效与页面转场");
        AnimDescText.Text = Loc.T("卡片悬停反馈与页面切换动画，默认开启；关闭后界面切换更直接。");

        AccentLabel.Text = Loc.T("配色");
        WallpaperTitleText.Text = Loc.T("背景壁纸");
        WallpaperDescText.Text = Loc.T("内置壁纸或自定义图片；选「无背景」恢复纯色底。图片会铺满整个窗口（含标题栏区域）。");
        CustomWallpaperText.Text = Loc.T("自定义背景图片…");

        MicaToggle.OnContent = Loc.T("开");
        MicaToggle.OffContent = Loc.T("关");
        AnimToggle.OnContent = Loc.T("开");
        AnimToggle.OffContent = Loc.T("关");

        BuildAccentList();
        BuildWallpaperList();
    }

    private void LoadConfig()
    {
        _loading = true;
        var c = AppServices.Settings.Current;

        ModeSystem.IsChecked = c.Theme == SL.Core.Settings.ThemePref.FollowSystem;
        ModeLight.IsChecked = c.Theme == SL.Core.Settings.ThemePref.Light;
        ModeDark.IsChecked = c.Theme == SL.Core.Settings.ThemePref.Dark;

        MicaToggle.IsOn = c.UseMicaBackdrop;
        AnimToggle.IsOn = c.EnableCardAnimation;

        HighlightAccent(c.AccentColor);
        HighlightWallpaper(c.WallpaperId);
        UpdateThemeSummary(c);
        _loading = false;
    }

    /// <summary>Shows the currently active theme to confirm the switch result.</summary>
    private void UpdateThemeSummary(SL.Core.Settings.AppConfig c)
    {
        var mode = c.Theme switch
        {
            SL.Core.Settings.ThemePref.Light => Loc.T("浅色"),
            SL.Core.Settings.ThemePref.Dark => Loc.T("深色"),
            _ => Loc.T("跟随系统"),
        };
        ThemeCurrentText.Text = string.Format(Loc.T("当前主题：{0}"), mode);
    }

    // ---------------------------------------------------------------- 配色

    private void BuildAccentList()
    {
        AccentList.Items.Clear();
        foreach (var hex in ThemeManager.Accents)
        {
            var border = new Border
            {
                Width = 34,
                Height = 34,
                CornerRadius = new CornerRadius(17),
                Background = new SolidColorBrush(ThemeManager.FromHex(hex)),
                Tag = hex,
                Margin = new Thickness(0, 0, 10, 10),
            };
            border.Child = new Border
            {
                CornerRadius = new CornerRadius(17),
                BorderThickness = new Thickness(0),
                BorderBrush = (Brush)Application.Current.Resources["Brush.Fg"],
            };
            border.PointerPressed += OnAccentClick;
            AccentList.Items.Add(border);
        }
        HighlightAccent(AppServices.Settings.Current.AccentColor);
    }

    private void HighlightAccent(string hex)
    {
        foreach (var item in AccentList.Items)
        {
            if (item is Border border && border.Tag is string tag)
            {
                var selected = string.Equals(tag, hex, StringComparison.OrdinalIgnoreCase);
                border.Child = new Border
                {
                    CornerRadius = new CornerRadius(17),
                    BorderThickness = selected ? new Thickness(3) : new Thickness(0),
                    BorderBrush = (Brush)Application.Current.Resources["Brush.Fg"],
                };
                border.Opacity = selected ? 1 : 0.75;
            }
        }
    }

    private void OnAccentClick(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        if (_loading || sender is not Border border || border.Tag is not string hex)
            return;
        AppServices.Settings.Update(c => ThemeManager.SelectAccent(c, hex));
        HighlightAccent(hex);
    }

    // ---------------------------------------------------------------- 背景壁纸

    private void BuildWallpaperList()
    {
        WallpaperList.Items.Clear();
        var thumb = new Thickness(0, 0, 10, 10);

        var none = new Border
        {
            Width = 120,
            Height = 68,
            CornerRadius = new CornerRadius(8),
            Background = (Brush)Application.Current.Resources["Brush.Card"],
            BorderBrush = (Brush)Application.Current.Resources["Brush.Border"],
            BorderThickness = new Thickness(1),
            Tag = "none",
            Margin = thumb,
            Child = new TextBlock
            {
                Text = Loc.T("无背景"),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = (Brush)Application.Current.Resources["Brush.FgDim"],
            },
        };
        none.PointerPressed += OnWallpaperClick;
        WallpaperList.Items.Add(none);

        foreach (var w in ThemeWallpapers.Builtin)
        {
            if (string.IsNullOrWhiteSpace(w.Image))
                continue; // 没有图片的条目不生成缩略图，避免 Uri 空串崩溃
            var image = new Border
            {
                Width = 120,
                Height = 68,
                CornerRadius = new CornerRadius(8),
                BorderThickness = new Thickness(1),
                BorderBrush = (Brush)Application.Current.Resources["Brush.Border"],
                Tag = w.Id,
                Margin = thumb,
                Child = new Image
                {
                    Source = new BitmapImage(new Uri(w.Image ?? "")),
                    Stretch = Stretch.UniformToFill,
                },
            };
            image.PointerPressed += OnWallpaperClick;
            WallpaperList.Items.Add(image);
        }
        HighlightWallpaper(AppServices.Settings.Current.WallpaperId);
    }

    private void HighlightWallpaper(string id)
    {
        foreach (var item in WallpaperList.Items)
        {
            if (item is Border border && border.Tag is string tag)
            {
                var selected = string.Equals(tag, id, StringComparison.OrdinalIgnoreCase);
                border.BorderBrush = selected
                    ? (Brush)Application.Current.Resources["Brush.Accent"]
                    : (Brush)Application.Current.Resources["Brush.Border"];
                border.BorderThickness = selected ? new Thickness(2) : new Thickness(1);
            }
        }
    }

    private void OnWallpaperClick(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        if (_loading || sender is not Border border || border.Tag is not string id)
            return;
        AppServices.Settings.Update(c =>
        {
            c.WallpaperId = id;
            if (id != "custom")
                c.CustomWallpaperPath = "";
        });
        ThemeWallpapers.ThemeSettings.Load(AppServices.Settings.Current.WallpaperId, AppServices.Settings.Current.CustomWallpaperPath);
        App.Window.ApplyTheme();
        HighlightWallpaper(id);
    }

    private async void OnCustomWallpaperClick(object sender, RoutedEventArgs e)
    {
        try
        {
            var picker = new FileOpenPicker();
            InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(App.Window));
            picker.SuggestedStartLocation = PickerLocationId.PicturesLibrary;
            picker.FileTypeFilter.Add(".png");
            picker.FileTypeFilter.Add(".jpg");
            picker.FileTypeFilter.Add(".jpeg");
            picker.FileTypeFilter.Add(".bmp");

            var file = await picker.PickSingleFileAsync();
            if (file is null)
                return;

            AppServices.Settings.Update(c =>
            {
                c.WallpaperId = "custom";
                c.CustomWallpaperPath = file.Path;
            });
            ThemeWallpapers.ThemeSettings.Load(AppServices.Settings.Current.WallpaperId, AppServices.Settings.Current.CustomWallpaperPath);
            App.Window.ApplyTheme();
            HighlightWallpaper("custom");
            AppServices.Notify.Publish(NotifyKind.Success, Loc.T("已设置自定义背景"));
        }
        catch (Exception ex)
        {
            AppLog.Error("Appearance", ex);
            AppServices.Notify.Publish(NotifyKind.Error, Loc.T("设置自定义背景失败：") + ex.Message);
        }
    }

    private void OnModeChecked(object sender, RoutedEventArgs e)
    {
        if (_loading)
            return;
        var pref = ReferenceEquals(sender, ModeLight) ? SL.Core.Settings.ThemePref.Light
            : ReferenceEquals(sender, ModeDark) ? SL.Core.Settings.ThemePref.Dark
            : SL.Core.Settings.ThemePref.FollowSystem;
        AppServices.Settings.Update(c => c.Theme = pref);
        UpdateThemeSummary(AppServices.Settings.Current);
    }

    private void OnMicaToggled(object sender, RoutedEventArgs e)
    {
        if (_loading)
            return;
        AppServices.Settings.Update(c => c.UseMicaBackdrop = MicaToggle.IsOn);
    }

    private void OnAnimToggled(object sender, RoutedEventArgs e)
    {
        if (_loading)
            return;
        AppServices.Settings.Update(c => c.EnableCardAnimation = AnimToggle.IsOn);
    }
}
