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
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using SL.App.Capabilities;
using SL.App.Localization;
using SL.Core.Capabilities;

namespace SL.App.Controls;

/// <summary>命令面板里的一条能力（供列表绑定）。</summary>
public sealed class PaletteRow
{
    public PaletteRow(CapabilityDescriptor descriptor)
    {
        Descriptor = descriptor;
        Glyph = descriptor.Risk switch
        {
            CapabilityRisk.Destructive => "\uE74D",
            CapabilityRisk.Confirm => "\uE7BA",
            _ => "\uE73E",
        };
    }

    public CapabilityDescriptor Descriptor { get; }
    public string Glyph { get; }

    public string Name => Descriptor.Name;
    public string Detail => Descriptor.Group + " / " + Descriptor.Id;
    public string VariantText => Descriptor.VariantCount().ToString();
}

/// <summary>
/// 命令面板（Ctrl+K）：搜索全部已注册能力并直接执行。
/// </summary>
public sealed partial class CommandPaletteDialog : ContentDialog
{
    private readonly ObservableCollection<PaletteRow> _rows = [];

    public CommandPaletteDialog()
    {
        InitializeComponent();
        ResultList.ItemsSource = _rows;

        Loaded += (_, _) =>
        {
            Refresh("");
            QueryBox.Focus(FocusState.Programmatic);
        };
    }

    private void Refresh(string keyword)
    {
        _rows.Clear();

        try
        {
            foreach (var descriptor in CommandPaletteSearch(keyword))
                _rows.Add(new PaletteRow(descriptor));
        }
        catch (Exception ex)
        {
            Core.Logging.AppLog.Warn("CommandPalette", "搜索失败:" + ex.Message);
        }

        HintText.Text = _rows.Count == 0
            ? Loc.T("没有匹配的能力 · 换个关键字")
            : string.Format(Loc.T("共 {0} 个能力 · 回车或双击执行第一项"), _rows.Count);

        if (_rows.Count > 0)
            ResultList.SelectedIndex = 0;
    }

    private static IReadOnlyList<CapabilityDescriptor> CommandPaletteSearch(string keyword)
        => CapabilityBridge.Search(keyword, 120);

    private void OnQueryChanged(object sender, TextChangedEventArgs e)
        => Refresh(QueryBox.Text);

    private void OnQueryKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == Windows.System.VirtualKey.Enter)
        {
            e.Handled = true;
            if (ResultList.SelectedItem is PaletteRow row)
                _ = RunAsync(row);
        }
        else if (e.Key == Windows.System.VirtualKey.Down)
        {
            if (ResultList.SelectedIndex < _rows.Count - 1)
                ResultList.SelectedIndex++;
            e.Handled = true;
        }
        else if (e.Key == Windows.System.VirtualKey.Up)
        {
            if (ResultList.SelectedIndex > 0)
                ResultList.SelectedIndex--;
            e.Handled = true;
        }
    }

    private async void OnResultClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is PaletteRow row)
            await RunAsync(row);
    }

    private async Task RunAsync(PaletteRow row)
    {
        try
        {
            Hide();
            await CapabilityBridge.RunAsync(row.Descriptor).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            Core.Logging.AppLog.Error("CommandPalette", ex);
        }
    }
}