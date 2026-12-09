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
using Android.Content;
using Android.Graphics;
using Android.Views;
using Android.Widget;

namespace SL.Android.Ui;

/// <summary>安卓版通用配色与控件构造：与桌面版一致的黑白 + 鲑鱼色强调。</summary>
internal static class Skin
{
    public static readonly Color Bg = Color.ParseColor("#0B0D10");
    public static readonly Color Panel = Color.ParseColor("#14171C");
    public static readonly Color Line = Color.ParseColor("#232830");
    public static readonly Color Text = Color.ParseColor("#F2F4F7");
    public static readonly Color Muted = Color.ParseColor("#A8B0BC");
    public static readonly Color Dim = Color.ParseColor("#6E7684");
    public static readonly Color Accent = Color.ParseColor("#FF6F5E");
    public static readonly Color AccentSoft = Color.ParseColor("#3A2724");
    public static readonly Color Ok = Color.ParseColor("#4ADE80");
    public static readonly Color Warn = Color.ParseColor("#FBBF24");
    public static readonly Color Danger = Color.ParseColor("#F87171");

    public static int Dp(Context ctx, int dp) => (int)(dp * ctx.Resources!.DisplayMetrics!.Density);

    public static TextView Title(Context ctx, string text, int size = 22) => Styled(ctx, text, size, Text, bold: true);

    public static TextView Caption(Context ctx, string text, Color? color = null)
        => Styled(ctx, text, 12, color ?? Muted);

    public static TextView Body(Context ctx, string text, Color? color = null)
        => Styled(ctx, text, 14, color ?? Text);

    /// <summary>构造统一风格的文本控件（绑定里 TextColors 只读，用 SetTextColor）。</summary>
    public static TextView Styled(Context ctx, string text, float size, Color color, bool bold = false)
    {
        var view = new TextView(ctx) { Text = text, TextSize = size };
        view.SetTextColor(color);
        if (bold)
            view.SetTypeface(Typeface.Create(Typeface.SansSerif, TypefaceStyle.Bold), TypefaceStyle.Normal);
        return view;
    }

    public static Button Primary(Context ctx, string text)
    {
        var button = new Button(ctx) { Text = text };
        button.SetTextColor(Text);
        button.SetBackgroundColor(Accent);
        return button;
    }

    public static Button Secondary(Context ctx, string text)
    {
        var button = new Button(ctx) { Text = text };
        button.SetTextColor(Text);
        button.SetBackgroundColor(Panel);
        return button;
    }

    /// <summary>带边框的卡片容器。</summary>
    public static LinearLayout Card(Context ctx)
    {
        var card = new LinearLayout(ctx)
        {
            Orientation = Orientation.Vertical,
        };
        card.SetPadding(Dp(ctx, 16), Dp(ctx, 14), Dp(ctx, 16), Dp(ctx, 14));
        card.SetBackgroundColor(Panel);
        var lp = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        lp.BottomMargin = Dp(ctx, 10);
        card.LayoutParameters = lp;
        return card;
    }

    public static Space Gap(Context ctx, int dp)
        => new Space(ctx) { LayoutParameters = new LinearLayout.LayoutParams(1, Dp(ctx, dp)) };

    public static ScrollView Scroller(Context ctx, out LinearLayout content)
    {
        var scroll = new ScrollView(ctx)
        {
            LayoutParameters = new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent),
        };
        content = new LinearLayout(ctx) { Orientation = Orientation.Vertical };
        content.SetPadding(Dp(ctx, 18), Dp(ctx, 18), Dp(ctx, 18), Dp(ctx, 18));
        scroll.AddView(content);
        return scroll;
    }
}