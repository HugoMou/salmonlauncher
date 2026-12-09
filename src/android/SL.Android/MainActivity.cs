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
/// 安卓版主界面：底部五个页签（欢迎页 / 版本安装 / 功能中心 / 实例管理 / 联机），全部走 SL.Core 的同一套实现。
/// 横屏应用（SensorLandscape）；启动时初始化数据目录（应用专属外部存储）、四语言词表与能力注册表。
/// </summary>
[Activity(Label = "@string/app_name", MainLauncher = true,
    ScreenOrientation = ScreenOrientation.SensorLandscape, ConfigurationChanges =
    ConfigChanges.ScreenSize | ConfigChanges.Orientation)]
public class MainActivity : Activity
{
    private FrameLayout? _host;
    private LinearLayout? _nav;
    private View?[] _pages = new View?[5];
    private int _current = -1;
    private TextView? _header;

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);

        // 1) 数据目录（Android 专属外部存储，卸载即清理）
        SL.Data.AppPaths.EnsureBaseDirectories();

        // 2) 四语言词表：跟随系统 locale
        var locales = new List<string?>();
        try
        {
            locales.Add(Java.Util.Locale.Default.ToString());
        }
        catch
        {
            locales.Add(null);
        }
        Loc.Initialize(null, locales);

        // 3) 能力注册表：与桌面版完全同一份 SL.Core
        CapabilityBootstrap.EnsureLoaded();
        var registry = CapabilityRegistry.Shared;
        AppLog.Info("Android",
            $"注册表就绪:{registry.ExecutorCount} 执行器 / {registry.All.Count} 能力 / {registry.VariantTotal()} 功能点");

        BuildShell(registry);
        ShowPage(0);
    }

    private void BuildShell(CapabilityRegistry registry)
    {
        var root = new LinearLayout(this) { Orientation = Orientation.Vertical };
        root.SetBackgroundColor(Skin.Bg);

        // 顶栏：品牌 + 注册表统计
        var header = new LinearLayout(this) { Orientation = Orientation.Vertical };
        header.SetPadding(Skin.Dp(this, 18), Skin.Dp(this, 14), Skin.Dp(this, 18), Skin.Dp(this, 12));
        header.SetBackgroundColor(Skin.Panel);

        var title = Skin.Title(this, "SalmonLauncher");
        header.AddView(title);

        _header = Skin.Caption(this,
            $"{registry.ExecutorCount} {Loc.T("执行器")} · {registry.All.Count} {Loc.T("能力")} · {registry.VariantTotal()} {Loc.T("功能点")}");
        header.AddView(_header);
        root.AddView(header);

        // 内容区
        _host = new FrameLayout(this)
        {
            LayoutParameters = new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, 0, 1f),
        };
        root.AddView(_host);

        // 底部导航
        _nav = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        _nav.SetBackgroundColor(Skin.Panel);
        var tabs = new[] { Loc.T("欢迎页"), Loc.T("版本安装"), Loc.T("功能中心"), Loc.T("实例管理"), Loc.T("联机"), Loc.T("更新") };
        for (var i = 0; i < tabs.Length; i++)
        {
            var index = i;
            var tab = new TextView(this)
            {
                Text = tabs[i],
                TextSize = 13,
                Gravity = GravityFlags.Center,
            };
            tab.SetPadding(0, Skin.Dp(this, 14), 0, Skin.Dp(this, 14));
            tab.LayoutParameters = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f);
            tab.Click += (_, _) => ShowPage(index);
            _nav.AddView(tab);
        }
        root.AddView(_nav);

        SetContentView(root);
    }

    private void ShowPage(int index)
    {
        if (_host is null || _pages.Length <= index)
            return;

        if (_current != index)
        {
            _pages[index] ??= BuildPage(index);
            _host.RemoveAllViews();
            if (_pages[index] is View view)
                _host.AddView(view);
            _current = index;

            // 高亮当前页签
            if (_nav is not null)
            {
                for (var i = 0; i < _nav.ChildCount; i++)
                {
                    if (_nav.GetChildAt(i) is TextView tab)
                        tab.SetTextColor(i == index ? Skin.Accent : Skin.Dim);
                }
            }
        }
    }

    private View BuildPage(int index) => index switch
    {
        0 => new WelcomePage(this, CapabilityRegistry.Shared, ShowPage).View,
        1 => new InstallPage(this).View,
        2 => new FeaturesPage(this).View,
        3 => new InstancesPage(this).View,
        4 => new MultiplayerPage(this).View,
        _ => new UpdatePage(this).View,
    };

    protected override void OnResume()
    {
        base.OnResume();
        // 回到前台时刷新当前页（安装/下载可能在系统界面里完成）。
        // 旧实现「if (_current == 1 …) ShowPage(1)」是空操作：_current 已等于索引，ShowPage 直接跳过重建。
        // 现在：丢弃缓存视图强制重建，但保留功能中心（页签 2）的搜索状态。
        if (_current is 1 or 3 or 4)
        {
            _pages[_current] = null;
            ShowPage(_current);
        }
    }
}