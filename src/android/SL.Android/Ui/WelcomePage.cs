// SalmonLauncher (SL) — a Minecraft Java edition launcher
// Copyright (C) 2026 Hugo Mou
//
// This program is free software: you can redistribute it and/or modify it under
// the terms of the GNU General Public License as published by the Free Software
// Foundation, either version 3 of the License, or (at your option) any later version.
//
// This program is distributed in the hope that it will be useful, but WITHOUT
// ANY WARRANTY; without even the implied warranty of MERCHANTABILITY or FITNESS
// FOR A PARTICULAR PURPOSE. See the GNU General Public License for more details.
//
// You should have received a copy of the GNU General Public License along with
// this program. If not, see <https://www.gnu.org/licenses/>.
//
// SPDX-License-Identifier: GPL-3.0-or-later
using Android.Graphics;
using Android.Views;
using Android.Widget;
using SL.Core.Capabilities;
using SL.Shared.Localization;

namespace SL.Android.Ui;

/// <summary>
/// 安卓版欢迎页（第一个页签）：品牌问候、注册表统计与三个快速入口。
/// 桌面版有 HomePage，安卓版此前缺一个对应的着陆页 —— 本页即补齐。
/// navigate(int tabIndex) 由 MainActivity 注入，用于一键跳转。
/// </summary>
public sealed class WelcomePage
{
    public View View => _root!;

    private readonly ViewGroup? _root;

    public WelcomePage(Activity activity, CapabilityRegistry registry, Action<int> navigate)
    {
        var scroll = new ScrollView(activity) { FillViewport = true };
        var root = new LinearLayout(activity) { Orientation = Orientation.Vertical };
        root.SetPadding(Skin.Dp(activity, 20), Skin.Dp(activity, 24), Skin.Dp(activity, 20), Skin.Dp(activity, 20));
        scroll.AddView(root);

        // 品牌区
        root.AddView(Skin.Title(activity, "SalmonLauncher"));
        root.AddView(Skin.Caption(activity,
            Loc.T("Minecraft Java 版启动器 · 桌面/安卓同源核心")));
        root.AddView(MakeSpacer(activity, 14));

        // 统计卡片
        var stats = new LinearLayout(activity) { Orientation = Orientation.Vertical };
        stats.SetBackgroundColor(Skin.Panel);
        stats.SetPadding(Skin.Dp(activity, 16), Skin.Dp(activity, 14), Skin.Dp(activity, 16), Skin.Dp(activity, 14));
        stats.AddView(Skin.Body(activity,
            $"{registry.ExecutorCount} {Loc.T("执行器")} · {registry.All.Count} {Loc.T("能力")} · {registry.VariantTotal()} {Loc.T("功能点")}"));
        stats.AddView(MakeSpacer(activity, 6));
        stats.AddView(Skin.Caption(activity, Loc.T("与 Windows 桌面版共享同一份 SL.Core 能力注册表")));
        root.AddView(Card(activity, stats));
        root.AddView(MakeSpacer(activity, 16));

        // 快速入口
        root.AddView(Skin.Body(activity, Loc.T("快速开始")));
        root.AddView(MakeSpacer(activity, 8));
        root.AddView(MakeAction(activity, Loc.T("安装一个 Minecraft 版本"), () => navigate(1)));
        root.AddView(MakeSpacer(activity, 6));
        root.AddView(MakeAction(activity, Loc.T("浏览全部 465 个能力"), () => navigate(2)));
        root.AddView(MakeSpacer(activity, 6));
        root.AddView(MakeAction(activity, Loc.T("下载 Campfire 开始联机"), () => navigate(4)));
        root.AddView(MakeSpacer(activity, 6));
        root.AddView(MakeAction(activity, Loc.T("检查应用更新（从 GitHub 下载 APK）"), () => navigate(5)));
        root.AddView(MakeSpacer(activity, 16));

        // 使用提示
        root.AddView(Skin.Caption(activity, Loc.T("提示：先在「版本安装」下载游戏，再到「实例管理」确认实例健康，最后在「联机」配置 Campfire。")));

        _root = scroll;
    }

    private static View Card(Activity a, View content)
    {
        var wrap = new FrameLayout(a) { LayoutParameters = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent) };
        wrap.AddView(content);
        return wrap;
    }

    private static View MakeSpacer(Activity a, int dp)
    {
        return new View(a) { LayoutParameters = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, Skin.Dp(a, dp)) };
    }

    private static View MakeAction(Activity a, string label, Action onClick)
    {
        var btn = new Button(a) { Text = label };
        btn.SetTextColor(Skin.Accent);
        btn.SetAllCaps(false);
        btn.LayoutParameters = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        btn.Click += (_, _) => onClick();
        return btn;
    }
}
