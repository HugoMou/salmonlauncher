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
using Android.Text;
using SL.Core.Capabilities;
using SL.Shared.Localization;

namespace SL.Android.Ui;

/// <summary>
/// 功能中心：把注册表里的全部能力（与 Windows 版同一份，465 个）列出来，
/// 支持按 id / 名称 / 描述搜索；点进详情页填参数执行。
/// Windows 版的每个功能都注册为能力，所以这一页就是「全部功能」的安卓入口。
/// </summary>
internal sealed class FeaturesPage
{
    private readonly Activity _activity;
    private readonly LinearLayout _content;
    private readonly LinearLayout _list;
    private readonly TextView _status;
    private EditText? _search;
    private IReadOnlyList<CapabilityDescriptor> _all = Array.Empty<CapabilityDescriptor>();

    public FeaturesPage(Activity activity)
    {
        _activity = activity;
        var scroll = Skin.Scroller(activity, out _content);
        View = scroll;

        _content.AddView(Skin.Title(activity, Loc.T("功能中心")));
        _content.AddView(Skin.Caption(activity,
            Loc.T("桌面版的每个功能都是一个能力：这里列出全部能力，搜索后点开即可填参数执行。")));
        _content.AddView(Skin.Gap(activity, 10));

        _search = new EditText(activity)
        {
            Hint = Loc.T("搜索能力 id / 名称 / 说明"),
            InputType = InputTypes.ClassText | InputTypes.TextVariationNormal,
        };
        _search.SetTextColor(Skin.Text);
        _search.SetHintTextColor(Skin.Dim);
        _search.TextChanged += (_, _) => ApplyFilter();
        _content.AddView(_search);

        _status = Skin.Caption(activity, "");
        _status.SetPadding(0, Skin.Dp(activity, 8), 0, Skin.Dp(activity, 8));
        _content.AddView(_status);

        _list = new LinearLayout(activity) { Orientation = Orientation.Vertical };
        _content.AddView(_list);

        _all = CapabilityRegistry.Shared.All
            .OrderBy(d => d.Group, StringComparer.OrdinalIgnoreCase)
            .ThenBy(d => d.Id, StringComparer.Ordinal)
            .ToList();
        ApplyFilter();
    }

    public View View { get; }

    private void ApplyFilter()
    {
        var keyword = _search?.Text?.Trim() ?? "";
        IEnumerable<CapabilityDescriptor> rows = _all;
        if (keyword.Length > 0)
        {
            rows = rows.Where(d =>
                d.Id.Contains(keyword, StringComparison.OrdinalIgnoreCase) ||
                d.Name.Contains(keyword, StringComparison.OrdinalIgnoreCase) ||
                Loc.T(d.Name).Contains(keyword, StringComparison.OrdinalIgnoreCase) ||
                d.Description.Contains(keyword, StringComparison.OrdinalIgnoreCase) ||
                Loc.T(d.Description).Contains(keyword, StringComparison.OrdinalIgnoreCase));
        }

        _list.RemoveAllViews();
        var items = rows.ToList();
        _status.Text = string.Format(Loc.T("共 {0} 个能力"), items.Count);

        string? currentGroup = null;
        foreach (var descriptor in items)
        {
            if (!string.Equals(descriptor.Group, currentGroup, StringComparison.OrdinalIgnoreCase))
            {
                currentGroup = descriptor.Group;
                _list.AddView(GroupHeader(descriptor.Group));
            }
            _list.AddView(BuildRow(descriptor));
        }
    }

    private View GroupHeader(string group)
    {
        var header = Skin.Caption(_activity, group, Skin.Accent);
        header.SetTypeface(Typeface.Create(Typeface.SansSerif, TypefaceStyle.Bold), TypefaceStyle.Normal);
        header.SetPadding(0, Skin.Dp(_activity, 12), 0, Skin.Dp(_activity, 4));
        return header;
    }

    private View BuildRow(CapabilityDescriptor descriptor)
    {
        var card = Skin.Card(_activity);
        card.Clickable = true;

        var head = new LinearLayout(_activity) { Orientation = Orientation.Horizontal };
        var name = Skin.Body(_activity, Loc.T(descriptor.Name));
        name.SetTypeface(Typeface.Create(Typeface.SansSerif, TypefaceStyle.Bold), TypefaceStyle.Normal);
        name.LayoutParameters = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f);
        head.AddView(name);

        var risk = descriptor.Risk switch
        {
            CapabilityRisk.Safe => Loc.T("安全"),
            CapabilityRisk.Confirm => Loc.T("需确认"),
            _ => Loc.T("危险"),
        };
        var riskColor = descriptor.Risk switch
        {
            CapabilityRisk.Safe => Skin.Ok,
            CapabilityRisk.Confirm => Skin.Warn,
            _ => Skin.Danger,
        };
        head.AddView(Skin.Caption(_activity, risk, riskColor));
        card.AddView(head);

        card.AddView(Skin.Caption(_activity, Loc.T(descriptor.Description)));
        card.AddView(Skin.Caption(_activity, descriptor.Id, Skin.Dim));

        card.Click += (_, _) =>
        {
            var intent = new Intent(_activity, typeof(AbilityDetailActivity));
            intent.PutExtra("abilityId", descriptor.Id);
            _activity.StartActivity(intent);
        };
        return card;
    }
}