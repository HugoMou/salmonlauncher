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

/// <summary>
/// 纯代码构造的 Spinner 适配器（TextView 行），不依赖任何内置布局资源常量。
/// </summary>
internal sealed class SimpleStringAdapter : BaseAdapter<string>
{
    private readonly Context _context;
    private readonly IReadOnlyList<string> _items;

    public SimpleStringAdapter(Context context, IReadOnlyList<string> items)
    {
        _context = context;
        _items = items;
    }

    public override string this[int position] => _items[position];
    public override int Count => _items.Count;
    public override long GetItemId(int position) => position;

    public override View GetView(int position, View? convertView, ViewGroup? parent)
    {
        var view = convertView as TextView ?? new TextView(_context);
        view.Text = _items[position];
        view.TextSize = 14;
        view.SetTextColor(Skin.Text);
        view.SetPadding(Skin.Dp(_context, 4), Skin.Dp(_context, 10), Skin.Dp(_context, 4), Skin.Dp(_context, 10));
        return view;
    }
}