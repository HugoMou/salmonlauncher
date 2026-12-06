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

/// <summary>命令面板里的一条结果：要么是页面跳转，要么是可执行能力。</summary>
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

    /// <summary>页面跳转行。</summary>
    public PaletteRow(SL.App.Navigation.PageSpec page, string glyph)
    {
        PageKey = page.Key;
        PageTitle = page.Title;
        PageDetail = "页面 · " + page.Key + " · " + page.Description;
        Glyph = glyph;
    }

    public CapabilityDescriptor? Descriptor { get; }
    public string? PageKey { get; }
    public string? PageTitle { get; }
    public string? PageDetail { get; }
    public string Glyph { get; }

    public string Name => Descriptor is null ? (PageTitle ?? "") : Loc.T(Descriptor.Name);
    public string Detail => Descriptor is null ? PageDetail ?? "" : Descriptor.Group + " / " + Descriptor.Id;
    public string VariantText => Descriptor?.VariantCount().ToString() ?? "";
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
            foreach (var page in CommandPalettePages(keyword))
                _rows.Add(new PaletteRow(page.Spec, page.Glyph));

            foreach (var descriptor in CommandPaletteSearch(keyword))
                _rows.Add(new PaletteRow(descriptor));
        }
        catch (Exception ex)
        {
            Core.Logging.AppLog.Warn("CommandPalette", "搜索失败:" + ex.Message);
        }

        HintText.Text = _rows.Count == 0
            ? Loc.T("没有匹配的页面或能力 · 换个关键字")
            : string.Format(Loc.T("共 {0} 个结果 · 回车或双击执行第一项"), _rows.Count);

        if (_rows.Count > 0)
            ResultList.SelectedIndex = 0;
    }

    /// <summary>标题或描述命中关键字的页面，最多 8 条，排在能力前面。</summary>
    private static IReadOnlyList<(SL.App.Navigation.PageSpec Spec, string Glyph)> CommandPalettePages(string keyword)
    {
        var hit = new List<(SL.App.Navigation.PageSpec, string)>();
        var query = keyword.Trim();

        foreach (var spec in SL.App.Navigation.PageCatalog.All.Values)
        {
            if (query.Length > 0
                && spec.Title.IndexOf(query, StringComparison.OrdinalIgnoreCase) < 0
                && spec.Description.IndexOf(query, StringComparison.OrdinalIgnoreCase) < 0
                && spec.Key.IndexOf(query, StringComparison.OrdinalIgnoreCase) < 0)
                continue;

            hit.Add((spec, "\uE8A7"));
            if (hit.Count >= 8)
                break;
        }

        return hit;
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

            if (row.PageKey is { Length: > 0 } key)
            {
                Infrastructure.AppServices.Nav.Navigate(key);
                return;
            }

            if (row.Descriptor is { } descriptor)
                await CapabilityBridge.RunAsync(descriptor).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            Core.Logging.AppLog.Error("CommandPalette", ex);
        }
    }
}