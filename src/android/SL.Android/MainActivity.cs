// SalmonLauncher (SL) — a Minecraft Java edition launcher
// Copyright (C) 2026 Hugo Mou
//
// This program is free software: you can redistribute it and/or modify it under
// the terms of the GNU General Public License as published by the Free Software
// Foundation, either version 3 of the License, or (at your option) any later version.
//
// This program is distributed in the hope that it will be useful, but WITHOUT
// ANY WARRANTY; without even the implied warranty of MERCHANTABILITY or FITNESS FOR
// A PARTICULAR PURPOSE. See the GNU General Public License for more details.
//
// You should have received a copy of the GNU General Public License along with
// this program. If not, see <https://www.gnu.org/licenses/>.
//
// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Threading.Tasks;
using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Graphics;
using Android.Views;
using Android.Widget;
using SL.Android.Ui;
using SL.Core.Capabilities;
using SL.Core.Logging;
using SL.Shared.Localization;

[assembly: UsesPermission(Android.Manifest.Permission.Internet)]

namespace SL.Android;

/// <summary>
/// 安卓版主界面：左侧导航栏（欢迎页 / 版本安装 / 功能中心 / 实例管理 / 联机 / 更新），全部走 SL.Core 的同一套实现。
/// 横屏应用（SensorLandscape）；启动时初始化数据目录（应用专属外部存储）、四语言词表与能力注册表。
/// </summary>
[Activity(Label = "@string/app_name", MainLauncher = true,
    ScreenOrientation = ScreenOrientation.SensorLandscape, ConfigurationChanges =
    ConfigChanges.ScreenSize | ConfigChanges.Orientation)]
public class MainActivity : Activity
{
    private FrameLayout? _host;
    private LinearLayout? _nav;
    private View?[] _pages = new View?[9];
    private int _current = -1;
    private TextView? _header;
    private readonly SL.Core.Settings.SettingsService _settings = new();
    private string _detectedLang = "zh-CN";

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);

        // 1) 数据目录（Android 专属外部存储，卸载即清理）
        SL.Data.AppPaths.EnsureBaseDirectories();

        // 2) 四语言词表：设置里固定了语言则优先，否则跟随系统 locale
        var locales = new List<string?>();
        try
        {
            locales.Add(Java.Util.Locale.Default.ToString());
        }
        catch
        {
            locales.Add(null);
        }
        var langSetting = _settings.Current.Language;
        if (string.IsNullOrEmpty(langSetting) || langSetting == "auto")
        {
            _detectedLang = Loc.Resolve(null, locales);
            Loc.Initialize(null, locales);
        }
        else
        {
            _detectedLang = Loc.Resolve(langSetting);
            Loc.Initialize(langSetting);
        }

        // 3) 能力注册表：与桌面版完全同一份 SL.Core
        CapabilityBootstrap.EnsureLoaded();
        var registry = CapabilityRegistry.Shared;
        AppLog.Info("Android",
            $"注册表就绪:{registry.ExecutorCount} 执行器 / {registry.All.Count} 能力 / {registry.VariantTotal()} 功能点");

        BuildShell(registry);
        ShowPage(0);
    }

    /// <summary>把内容根套进全屏 FrameLayout，未完成引导时在其上叠引导层（OnboardingView）。</summary>
    private void AttachShell(View root)
    {
        var outer = new FrameLayout(this) { };
        outer.AddView(root, new FrameLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));

        if (!_settings.Current.OnboardingCompleted)
        {
            OnboardingView? onboarding = null;
            onboarding = new OnboardingView(this, _detectedLang, () => outer.RemoveView(onboarding!));
            outer.AddView(onboarding!, new FrameLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));
        }

        SetContentView(outer);
    }

    private void BuildShell(CapabilityRegistry registry)
    {
        // 横屏布局：左侧导航栏 + 右侧内容区
        var root = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        root.SetBackgroundColor(Skin.Bg);

        // 左侧栏：品牌 + 注册表统计 + 导航项
        var sidebar = new LinearLayout(this) { Orientation = Orientation.Vertical };
        sidebar.SetBackgroundColor(Skin.Panel);
        sidebar.LayoutParameters = new LinearLayout.LayoutParams(Skin.Dp(this, 188), ViewGroup.LayoutParams.MatchParent);

        var brand = new LinearLayout(this) { Orientation = Orientation.Vertical };
        brand.SetPadding(Skin.Dp(this, 18), Skin.Dp(this, 16), Skin.Dp(this, 14), Skin.Dp(this, 12));
        brand.AddView(Skin.Title(this, "SalmonLauncher", 19));

        _header = Skin.Caption(this,
            $"{registry.ExecutorCount} {Loc.T("执行器")} · {registry.All.Count} {Loc.T("能力")} · {registry.VariantTotal()} {Loc.T("功能点")}");
        brand.AddView(_header);
        sidebar.AddView(brand);

        _nav = new LinearLayout(this) { Orientation = Orientation.Vertical };
        var tabs = new[]
        {
            Loc.T("欢迎页"), Loc.T("版本安装"), Loc.T("实例管理"), Loc.T("模组仓库"),
            Loc.T("联机"), Loc.T("账户"), Loc.T("设置"), Loc.T("更新"), Loc.T("功能中心"),
        };
        for (var i = 0; i < tabs.Length; i++)
        {
            var index = i;
            var tab = new TextView(this)
            {
                Text = tabs[i],
                TextSize = 14,
                Gravity = GravityFlags.CenterVertical,
            };
            tab.SetPadding(Skin.Dp(this, 18), Skin.Dp(this, 11), Skin.Dp(this, 12), Skin.Dp(this, 11));
            tab.LayoutParameters = new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
            tab.Click += (_, _) => ShowPage(index);
            _nav.AddView(tab);
        }

        // 9 个导航项在矮屏上放不下：整个导航列表放进滚动容器。
        var navScroll = new ScrollView(this)
        {
            LayoutParameters = new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, 0, 1f),
        };
        navScroll.AddView(_nav);
        sidebar.AddView(navScroll);
        root.AddView(sidebar);

        // 内容区
        _host = new FrameLayout(this)
        {
            LayoutParameters = new LinearLayout.LayoutParams(
                0, ViewGroup.LayoutParams.MatchParent, 1f),
        };
        root.AddView(_host);

        AttachShell(root);
    }

    private void ShowPage(int index)
    {
        if (_host is null || index < 0)
            return;
        if (_pages.Length <= index)
            Array.Resize(ref _pages, index + 1);

        if (_current != index)
        {
            _pages[index] ??= BuildPage(index);
            _host.RemoveAllViews();
            if (_pages[index] is View view)
                _host.AddView(view);
            _current = index;

            // 高亮当前导航项：强调色文字 + 选中底色
            if (_nav is not null)
            {
                for (var i = 0; i < _nav.ChildCount; i++)
                {
                    if (_nav.GetChildAt(i) is TextView tab)
                    {
                        tab.SetTextColor(i == index ? Skin.Accent : Skin.Dim);
                        tab.SetBackgroundColor(i == index ? Skin.AccentSoft : Skin.Panel);
                    }
                }
            }
        }
    }

    private View BuildPage(int index) => index switch
    {
        0 => new WelcomePage(this, CapabilityRegistry.Shared, ShowPage).View,
        1 => new InstallPage(this).View,
        2 => new InstancesPage(this).View,
        3 => new ModsPage(this).View,
        4 => new MultiplayerPage(this).View,
        5 => new AccountPage(this).View,
        6 => new SettingsPage(this).View,
        7 => new UpdatePage(this).View,
        _ => new FeaturesPage(this).View,
    };

    protected override void OnResume()
    {
        base.OnResume();
        // 回到前台时刷新当前页（安装/下载可能在系统界面里完成）。
        // 丢弃缓存视图强制重建；功能中心（页签 8）保留搜索状态不重建。
        if (_current is 1 or 2 or 4)
        {
            _pages[_current] = null;
            ShowPage(_current);
        }
    }
}