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
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using SL.App.Infrastructure;
using SL.Core.Capabilities.Executors;
using SL.App.Localization;
using SL.Core.Logging;

namespace SL.App.Pages;

/// <summary>
/// 崩溃规则库页：把 <see cref="RuleLibrary"/> 的规则表摆成可编辑的列表。
/// 作用域分「全局」与「当前实例」两套，规则存在对应作用域的 rules 文件里。
/// </summary>
public sealed partial class RulesPage : Microsoft.UI.Xaml.Controls.Page
{
    private static readonly string[] Categories = { "oom", "mod", "java", "gpu", "network", "other" };
    private static readonly string[] Severities = { "error", "warn", "info" };

    private readonly ObservableCollection<RuleRow> _rows = new();
    private readonly List<RuleRow> _all = new();
    private RuleStore? _store;
    private bool _loading;

    public RulesPage()
    {
        InitializeComponent();
        RuleList.ItemsSource = _rows;

        ScopeBox.Items.Add(new ComboBoxItem { Content = Loc.T("全局规则"), Tag = "global" });
        ScopeBox.Items.Add(new ComboBoxItem { Content = Loc.T("当前实例"), Tag = "instance" });
        ScopeBox.SelectedIndex = 0;

        Loaded += (_, _) => Reload();
    }

    private string Scope
        => (ScopeBox.SelectedItem as ComboBoxItem)?.Tag as string ?? "global";

    private string InstanceId
        => SL.App.Instances.InstanceContext.CurrentId.Length > 0
            ? SL.App.Instances.InstanceContext.CurrentId
            : Infrastructure.AppServices.Settings?.Current?.ActiveInstanceId ?? "";

    private void Reload()
    {
        _loading = true;
        try
        {
            _store = RuleLibrary.LoadChecked(Scope, InstanceId, out var failure);
            _all.Clear();

            if (failure is not null)
                AppLog.Warn("Rules", "规则库读取失败:" + failure.Message);
            else if (_store is not null)
            {
                foreach (var rule in RuleLibrary.All(_store))
                    _all.Add(RuleRow.From(rule));
            }
        }
        catch (Exception ex)
        {
            AppLog.Error("Rules", ex);
        }
        finally
        {
            _loading = false;
        }

        ApplyFilter();
    }

    private void ApplyFilter()
    {
        var keyword = (SearchBox.Text ?? "").Trim();

        _rows.Clear();
        foreach (var row in _all)
        {
            if (keyword.Length > 0
                && row.Title.IndexOf(keyword, StringComparison.OrdinalIgnoreCase) < 0
                && row.Detail.IndexOf(keyword, StringComparison.OrdinalIgnoreCase) < 0
                && row.CategoryText.IndexOf(keyword, StringComparison.OrdinalIgnoreCase) < 0)
                continue;

            _rows.Add(row);
        }

        EmptyState.Visibility = _all.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        var user = _all.Count(r => !r.Builtin);
        var builtin = _all.Count - user;
        var off = _all.Count(r => !r.Enabled);
        CountText.Text = string.Format(
            Loc.T("共 {0} 条 · 自定义 {1} · 内置 {2} · 停用 {3}"),
            _all.Count, user, builtin, off);
    }

    private void OnSearchChanged(object sender, TextChangedEventArgs e) => ApplyFilter();

    private void OnScopeChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_loading && IsLoaded)
            Reload();
    }

    private async void OnCreate(object sender, RoutedEventArgs e)
    {
        try { await OnCreateAsync(); }
        catch (Exception ex) { AppLog.Error("Rules", ex); await ShowAsync("新建失败", ex.Message); }
    }

    private async Task OnCreateAsync()
    {
        var draft = new RuleEntry { Enabled = true, Severity = "warn", Category = "other" };
        if (!await EditAsync(Loc.T("新建规则"), draft, isNew: true))
            return;

        SaveStore(store =>
        {
            draft.Id = RuleLibrary.NextRuleId(store, draft.Title);
            draft.CreatedAt = DateTimeOffset.Now;
            store.UserRules.Add(draft);
        });
    }

    private async void OnEdit(object sender, RoutedEventArgs e)
    {
        try { await OnEditAsync(sender); }
        catch (Exception ex) { AppLog.Error("Rules", ex); await ShowAsync("编辑失败", ex.Message); }
    }

    private async Task OnEditAsync(object sender)
    {
        if (sender is not FrameworkElement { Tag: RuleRow row })
            return;

        if (row.Builtin)
        {
            await ShowAsync(Loc.T("内置规则不可编辑"), Loc.T("内置规则的正则由程序维护，只能在这里停用它。"));
            return;
        }

        var target = _store?.UserRules.FirstOrDefault(r => r.Id == row.Id);
        if (target is null)
            return;

        var draft = new RuleEntry
        {
            Id = target.Id,
            Pattern = target.Pattern,
            Title = target.Title,
            Category = target.Category,
            Severity = target.Severity,
            Suggestion = target.Suggestion,
            Enabled = target.Enabled,
            CreatedAt = target.CreatedAt,
        };

        if (!await EditAsync(Loc.T("编辑规则"), draft, isNew: false))
            return;

        SaveStore(store =>
        {
            var live = store.UserRules.FirstOrDefault(r => r.Id == draft.Id);
            if (live is null)
                return;
            live.Pattern = draft.Pattern;
            live.Title = draft.Title;
            live.Category = draft.Category;
            live.Severity = draft.Severity;
            live.Suggestion = draft.Suggestion;
            live.Enabled = draft.Enabled;
        });
    }

    private async void OnDelete(object sender, RoutedEventArgs e)
    {
        try { await OnDeleteAsync(sender); }
        catch (Exception ex) { AppLog.Error("Rules", ex); await ShowAsync("删除失败", ex.Message); }
    }

    private async Task OnDeleteAsync(object sender)
    {
        if (sender is not FrameworkElement { Tag: RuleRow row })
            return;

        if (row.Builtin)
        {
            await ShowAsync(Loc.T("内置规则不可删除"), Loc.T("内置规则只能停用，这样升级后还能恢复。"));
            return;
        }

        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = Loc.T("删除规则"),
            Content = string.Format(Loc.T("要删除「{0}」吗？"), row.Title),
            PrimaryButtonText = Loc.T("删除"),
            CloseButtonText = Loc.T("取消"),
            DefaultButton = ContentDialogButton.Close,
        };

        if (await AppServices.Dialogs.ShowCustomAsync(dialog).ConfigureAwait(true) != ContentDialogResult.Primary)
            return;

        SaveStore(store => store.UserRules.RemoveAll(r => r.Id == row.Id));
    }

    private void OnToggleRule(object sender, RoutedEventArgs e)
    {
        if (_loading || sender is not ToggleSwitch { Tag: RuleRow row } toggle)
            return;

        var enabled = toggle.IsOn;
        if (enabled == row.Enabled)
            return;

        SaveStore(store =>
        {
            if (row.Builtin)
            {
                if (enabled)
                    store.DisabledBuiltin.Remove(row.Id);
                else
                    store.DisabledBuiltin.Add(row.Id);
                return;
            }

            var live = store.UserRules.FirstOrDefault(r => r.Id == row.Id);
            if (live is not null)
                live.Enabled = enabled;
        });
    }

    private async void OnResetBuiltin(object sender, RoutedEventArgs e)
    {
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = Loc.T("重置内置规则"),
            Content = Loc.T("会把被停用的内置规则重新启用，自定义规则不动。"),
            PrimaryButtonText = Loc.T("重置"),
            CloseButtonText = Loc.T("取消"),
            DefaultButton = ContentDialogButton.Primary,
        };

        if (await AppServices.Dialogs.ShowCustomAsync(dialog).ConfigureAwait(true) != ContentDialogResult.Primary)
            return;

        SaveStore(store => store.DisabledBuiltin.Clear());
    }

    private async void OnExport(object sender, RoutedEventArgs e)
    {
        if (_store is null)
            return;

        try
        {
            var rules = _store.UserRules.Select(r => new
            {
                r.Id,
                r.Title,
                r.Pattern,
                r.Category,
                r.Severity,
                r.Suggestion,
                r.Enabled,
            });

            var path = Path.Combine(SL.Core.Boot.Runtime.Root, "rules", "rules-export.json");
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var json = JsonSerializer.Serialize(rules, new JsonSerializerOptions { WriteIndented = true });
            await File.WriteAllTextAsync(path, json);
            System.Diagnostics.Process.Start(
                new System.Diagnostics.ProcessStartInfo("explorer.exe", "/select,\"" + path + "\"") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            AppLog.Error("Rules", ex);
            await ShowAsync("导出失败", ex.Message);
        }
    }

    private async void OnImport(object sender, RoutedEventArgs e)
    {
        var picker = new Windows.Storage.Pickers.FileOpenPicker();
        WinRT.Interop.InitializeWithWindow.Initialize(
            picker,
            WinRT.Interop.WindowNative.GetWindowHandle(SL.App.App.Window));
        picker.FileTypeFilter.Add(".json");

        var file = await picker.PickSingleFileAsync();
        if (file is null)
            return;

        try
        {
            var text = await File.ReadAllTextAsync(file.Path);
            using var doc = JsonDocument.Parse(text);
            if (doc.RootElement.ValueKind != JsonValueKind.Array)
            {
                await ShowAsync("导入失败", "规则文件应该是一个 JSON 数组。");
                return;
            }

            var imported = 0;
            SaveStore(store =>
            {
                foreach (var item in doc.RootElement.EnumerateArray())
                {
                    var title = ReadText(item, "Title", ReadText(item, "title", ""));
                    var pattern = ReadText(item, "Pattern", ReadText(item, "pattern", ""));
                    if (title.Length == 0 || pattern.Length == 0)
                        continue;

                    if (RuleLibrary.TryBuild(pattern, false, out var error) is null)
                    {
                        AppLog.Warn("Rules", "跳过无效正则：" + pattern + "（" + error + "）");
                        continue;
                    }

                    var rule = new RuleEntry
                    {
                        Id = RuleLibrary.NextRuleId(store, title),
                        Title = title,
                        Pattern = pattern,
                        Category = RuleLibrary.NormalizeCategory(ReadText(item, "Category", "other")),
                        Severity = RuleLibrary.NormalizeSeverity(ReadText(item, "Severity", "warn")),
                        Suggestion = ReadText(item, "Suggestion", ""),
                        Enabled = true,
                        CreatedAt = DateTimeOffset.Now,
                    };
                    store.UserRules.Add(rule);
                    imported++;
                }
            });

            await ShowAsync("导入完成", "新增 " + imported + " 条规则。");
        }
        catch (Exception ex)
        {
            AppLog.Error("Rules", ex);
            await ShowAsync("导入失败", ex.Message);
        }
    }

    private static string ReadText(JsonElement element, string name, string fallback)
    {
        foreach (var property in element.EnumerateObject())
        {
            if (!property.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
                continue;
            return property.Value.ValueKind == JsonValueKind.String
                ? property.Value.GetString() ?? fallback
                : fallback;
        }

        return fallback;
    }

    private void SaveStore(Action<RuleStore> mutate)
    {
        if (_store is null)
            return;

        try
        {
            mutate(_store);
            if (!RuleLibrary.Save(_store, out var error))
                AppLog.Warn("Rules", "规则保存失败:" + error);
        }
        catch (Exception ex)
        {
            AppLog.Error("Rules", ex);
        }

        Reload();
    }

    /// <summary>新建 / 编辑共用的表单对话框；返回 true 表示用户点了保存。</summary>
    private async Task<bool> EditAsync(string title, RuleEntry draft, bool isNew)
    {
        var titleBox = new TextBox { Header = "标题", Text = draft.Title, PlaceholderText = "一眼看懂的问题名称" };
        var patternBox = new TextBox
        {
            Header = "正则",
            Text = draft.Pattern,
            PlaceholderText = "例如 OutOfMemoryError|GC overhead limit exceeded",
            AcceptsReturn = false,
        };
        var category = new ComboBox { Header = "分类", HorizontalAlignment = HorizontalAlignment.Stretch };
        foreach (var item in Categories)
            category.Items.Add(new ComboBoxItem { Content = RuleLibrary.CategoryLabel(item), Tag = item });
        category.SelectedIndex = Math.Max(0, Array.IndexOf(Categories, RuleLibrary.NormalizeCategory(draft.Category)));

        var severity = new ComboBox { Header = "级别", HorizontalAlignment = HorizontalAlignment.Stretch };
        foreach (var item in Severities)
            severity.Items.Add(new ComboBoxItem { Content = RuleLibrary.SeverityLabel(item), Tag = item });
        severity.SelectedIndex = Math.Max(0, Array.IndexOf(Severities, RuleLibrary.NormalizeSeverity(draft.Severity)));

        var suggestion = new TextBox
        {
            Header = "修复建议",
            Text = draft.Suggestion,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            Height = 90,
        };

        var panel = new StackPanel { Spacing = 10, Width = 420 };
        panel.Children.Add(titleBox);
        panel.Children.Add(patternBox);
        panel.Children.Add(category);
        panel.Children.Add(severity);
        panel.Children.Add(suggestion);

        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = title,
            Content = panel,
            PrimaryButtonText = "保存",
            CloseButtonText = Loc.T("取消"),
            DefaultButton = ContentDialogButton.Primary,
        };

        if (await AppServices.Dialogs.ShowCustomAsync(dialog).ConfigureAwait(true) != ContentDialogResult.Primary)
            return false;

        var pattern = patternBox.Text.Trim();
        if (RuleLibrary.TryBuild(pattern, false, out var error) is null)
        {
            await ShowAsync("正则有问题", error);
            return false;
        }

        draft.Title = titleBox.Text.Trim().Length == 0 ? "未命名规则" : titleBox.Text.Trim();
        draft.Pattern = pattern;
        draft.Category = (category.SelectedItem as ComboBoxItem)?.Tag as string ?? "other";
        draft.Severity = (severity.SelectedItem as ComboBoxItem)?.Tag as string ?? "warn";
        draft.Suggestion = suggestion.Text.Trim();
        return true;
    }

    // 统一走对话框服务：WinUI 同一个窗口只允许一个 ContentDialog，直接 ShowAsync 会抛异常。
    private async Task ShowAsync(string title, string message)
    {
        await AppServices.Dialogs.AlertAsync(title, message).ConfigureAwait(true);
    }

    /// <summary>列表里的一行规则。</summary>
    public sealed class RuleRow
    {
        public string Id { get; init; } = "";
        public string Title { get; init; } = "";
        public string Detail { get; init; } = "";
        public string CategoryText { get; init; } = "";
        public string SeverityText { get; init; } = "";
        public string HitsText { get; init; } = "";
        public bool Enabled { get; init; }
        public bool Builtin { get; init; }
        public Brush SeverityBrush { get; init; } = new SolidColorBrush(Colors.Gray);

        public static RuleRow From(RuleEntry rule) => new()
        {
            Id = rule.Id,
            Title = rule.Builtin ? rule.Title + "（内置）" : rule.Title,
            Detail = rule.Pattern,
            CategoryText = RuleLibrary.CategoryLabel(rule.Category),
            SeverityText = RuleLibrary.SeverityLabel(rule.Severity),
            HitsText = rule.Hits > 0 ? "命中 " + rule.Hits : "未命中",
            Enabled = rule.Enabled,
            Builtin = rule.Builtin,
            SeverityBrush = BrushOf(rule.Severity),
        };

        private static Brush BrushOf(string severity) => RuleLibrary.NormalizeSeverity(severity) switch
        {
            "error" => new SolidColorBrush(Colors.IndianRed),
            "info" => new SolidColorBrush(Colors.SteelBlue),
            _ => new SolidColorBrush(Colors.Goldenrod),
        };
    }
}
