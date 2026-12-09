// SalmonLauncher (SL) — a Minecraft Java edition launcher
// Copyright (C) 2026 Hugo Mou
//
// This program is free software: you can redistribute it and/or modify it under
// the terms of the GNU General Public License as published by the Free Software
// Foundation, either version 3 of the License, or (at your option) any later version.
//
// This program is distributed in the hope that it will be useful, but WITHOUT ANY
// WARRANTY; without even the implied warranty of MERCHANTABILITY or FITNESS FOR
// A PARTICULAR PURPOSE. See the GNU General Public License for more details.
//
// You should have received a copy of the GNU General Public License along with
// this program. If not, see <https://www.gnu.org/licenses/>.
//
// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using SL.App.Infrastructure;
using SL.Core.Capabilities.Executors;
using SL.App.Localization;
using SL.Core.Logging;

namespace SL.App.Pages;

/// <summary>
/// 快捷键页：直接把 <see cref="KeyBindingStore"/> 的绑定表摆出来，
/// 支持按组合键 / 动作名搜索、删除单条、一键换预设与导出键位表。
/// </summary>
public sealed partial class KeysPage : Microsoft.UI.Xaml.Controls.Page
{
    private readonly ObservableCollection<KeyRow> _rows = new();
    private readonly List<KeyRow> _all = new();

    public KeysPage()
    {
        InitializeComponent();
        KeyList.ItemsSource = _rows;
        Loaded += (_, _) => Reload();
    }

    private void Reload()
    {
        _all.Clear();

        IReadOnlyList<KeyBinding> bindings;
        try
        {
            bindings = KeyBindingStore.Snapshot();
        }
        catch (Exception ex)
        {
            AppLog.Error("Keys", ex);
            bindings = Array.Empty<KeyBinding>();
        }

        var conflicts = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (var conflict in KeyBindingStore.Conflicts(bindings))
                conflicts.Add(conflict.Channel + "|" + conflict.Chord);
        }
        catch (Exception ex)
        {
            AppLog.Warn("Keys", "冲突检测失败:" + ex.Message);
        }

        foreach (var binding in bindings.OrderBy(b => b.Chord, StringComparer.OrdinalIgnoreCase))
        {
            var conflict = conflicts.Contains(binding.Channel + "|" + binding.Chord);
            _all.Add(new KeyRow
            {
                Chord = binding.Chord,
                ActionId = binding.Action,
                ActionName = NameOf(binding.Action),
                Detail = binding.Action
                         + (string.IsNullOrWhiteSpace(binding.Source) ? "" : " · 来源 " + binding.Source)
                         + (conflict ? string.Format(Loc.T(" · 组合键重复")) : ""),
                ScopeText = binding.Scope == "global" ? Loc.T("全局") : binding.Scope == "instance" ? Loc.T("实例") : Loc.T("页面"),
                Conflict = conflict,
            });
        }

        ApplyFilter();
    }

    private static string NameOf(string action)
    {
        try
        {
            return KeyActions.NameOf(action);
        }
        catch
        {
            return action;
        }
    }

    private void ApplyFilter()
    {
        var keyword = (SearchBox.Text ?? "").Trim();

        _rows.Clear();
        foreach (var row in _all)
        {
            if (keyword.Length > 0
                && row.Chord.IndexOf(keyword, StringComparison.OrdinalIgnoreCase) < 0
                && row.ActionName.IndexOf(keyword, StringComparison.OrdinalIgnoreCase) < 0
                && row.ActionId.IndexOf(keyword, StringComparison.OrdinalIgnoreCase) < 0)
                continue;

            _rows.Add(row);
        }

        EmptyState.Visibility = _all.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        var conflicts = _all.Count(r => r.Conflict);
        CountText.Text = conflicts == 0
            ? string.Format(Loc.T("共 {0} 条绑定"), _all.Count)
            : string.Format(Loc.T("共 {0} 条绑定 · {1} 处冲突"), _all.Count, conflicts);
    }

    private void OnSearchChanged(object sender, TextChangedEventArgs e) => ApplyFilter();

    private async void OnConflicts(object sender, RoutedEventArgs e)
    {
        List<KeyConflict> conflicts;
        try
        {
            conflicts = KeyBindingStore.Conflicts(KeyBindingStore.Snapshot()).ToList();
        }
        catch (Exception ex)
        {
            AppLog.Error("Keys", ex);
            await ShowAsync(Loc.T("检测失败"), ex.Message);
            return;
        }

        if (conflicts.Count == 0)
        {
            await ShowAsync(Loc.T("没有冲突"), Loc.T("每一条组合键在它所在的通道里都是唯一的。"));
            return;
        }

        var lines = conflicts
            .Select(c => c.Chord + " → " + string.Join(" / ", c.Actions.Select(NameOf))
                         + string.Format(Loc.T("（{0}{1}）"), c.Channel, c.Hard ? Loc.T("，强制冲突") : ""))
            .Take(20);
        await ShowAsync(string.Format(Loc.T("发现 {0} 处冲突"), conflicts.Count), string.Join(Environment.NewLine, lines));
    }

    private async void OnPreset(object sender, RoutedEventArgs e)
    {
        var picker = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch };
        foreach (var id in KeyPresets.Ids)
            picker.Items.Add(new ComboBoxItem { Content = KeyPresets.NameOf(id), Tag = id });
        picker.SelectedIndex = 0;

        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = Loc.T("应用键位预设"),
            Content = picker,
            PrimaryButtonText = Loc.T("应用"),
            CloseButtonText = Loc.T("取消"),
            DefaultButton = ContentDialogButton.Primary,
        };

        if (await AppServices.Dialogs.ShowCustomAsync(dialog).ConfigureAwait(true) != ContentDialogResult.Primary)
            return;

        var preset = (picker.SelectedItem as ComboBoxItem)?.Tag as string ?? "default";

        try
        {
            KeyBindingStore.ReplaceAll(KeyPresets.Build(preset, "global"));
            KeyBindingStore.TrySave(out var problem);
            if (problem is { Length: > 0 })
                await ShowAsync(Loc.T("保存失败"), problem);
        }
        catch (Exception ex)
        {
            AppLog.Error("Keys", ex);
            await ShowAsync(Loc.T("应用失败"), ex.Message);
        }

        Reload();
    }

    private async void OnReset(object sender, RoutedEventArgs e)
    {
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = Loc.T("恢复默认键位"),
            Content = Loc.T("会把当前绑定表换成启动器默认预设，自定义的绑定会丢失。"),
            PrimaryButtonText = "恢复",
            CloseButtonText = Loc.T("取消"),
            DefaultButton = ContentDialogButton.Primary,
        };

        if (await AppServices.Dialogs.ShowCustomAsync(dialog).ConfigureAwait(true) != ContentDialogResult.Primary)
            return;

        try
        {
            KeyBindingStore.ReplaceAll(KeyPresets.Build("default", "global"));
            KeyBindingStore.TrySave(out _);
        }
        catch (Exception ex)
        {
            AppLog.Error("Keys", ex);
        }

        Reload();
    }

    private async void OnExport(object sender, RoutedEventArgs e)
    {
        try
        {
            var rows = KeyBindingStore.Snapshot();
            var text = string.Join(
                Environment.NewLine,
                rows.Select(r => r.Chord + "\t" + r.Action + "\t" + r.Scope + "\t" + (r.Enabled ? "on" : "off")));

            var path = Path.Combine(SL.Core.Boot.Runtime.Root, "keys", "bindings-export.txt");
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            await File.WriteAllTextAsync(path, text);

            Process.Start(new ProcessStartInfo("explorer.exe", "/select,\"" + path + "\"") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            AppLog.Error("Keys", ex);
            await ShowAsync("导出失败", ex.Message);
        }
    }

    private void OnDelete(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: KeyRow row })
            return;

        try
        {
            var rows = KeyBindingStore.Snapshot()
                .Where(b => !(b.Chord == row.Chord && b.Action == row.ActionId))
                .ToList();
            KeyBindingStore.ReplaceAll(rows);
            KeyBindingStore.TrySave(out _);
        }
        catch (Exception ex)
        {
            AppLog.Error("Keys", ex);
        }

        Reload();
    }

    // 统一走对话框服务：WinUI 同一个窗口只允许一个 ContentDialog，直接 ShowAsync 会抛异常。
    private async System.Threading.Tasks.Task ShowAsync(string title, string message)
    {
        await AppServices.Dialogs.AlertAsync(title, message).ConfigureAwait(true);
    }
}

/// <summary>快捷键列表里的一行。</summary>
public sealed class KeyRow
{
    public string Chord { get; init; } = "";
    public string ActionId { get; init; } = "";
    public string ActionName { get; init; } = "";
    public string Detail { get; init; } = "";
    public string ScopeText { get; init; } = "";
    public bool Conflict { get; init; }
}
