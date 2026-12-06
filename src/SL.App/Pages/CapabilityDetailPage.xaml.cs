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
using System.Globalization;
using System.Text.Json;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;
using SL.App.Capabilities;
using SL.App.Dialogs;
using SL.App.Infrastructure;
using SL.App.Localization;
using SL.App.Navigation;
using SL.App.Notify;
using SL.App.Themes;
using SL.Core.Capabilities;
using SL.Core.Logging;
using SL.Core.Text;

namespace SL.App.Pages;

/// <summary>
/// 单个能力的独立界面：按 <see cref="CapabilityParam"/> 定义动态生成参数编辑器，
/// 支持执行、试运行、重置为默认、撤销上一步，并展示执行结果。
/// </summary>
public sealed partial class CapabilityDetailPage : Page
{
    private const int MaxDetailLength = 4000;

    private static readonly JsonSerializerOptions DetailJsonOptions = new() { WriteIndented = true };

    private readonly List<ParamEditor> _editors = [];
    private CapabilityDescriptor? _descriptor;
    private readonly List<CapabilityPreset> _presets = [];
    private bool _busy;

    public CapabilityDetailPage()
    {
        InitializeComponent();
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        LoadCapability(ParseAbilityKey(e.Parameter as string));
    }

    /// <summary>从路由 key（<c>fn.&lt;abilityId&gt;</c>）里取出能力 id。</summary>
    private static string ParseAbilityKey(string? key)
    {
        if (string.IsNullOrWhiteSpace(key))
            return string.Empty;

        var text = key.Trim();

        if (text.StartsWith(PageCatalog.AbilityRoutePrefix, StringComparison.OrdinalIgnoreCase))
            return text[PageCatalog.AbilityRoutePrefix.Length..];

        if (text.StartsWith(PageCatalog.GroupRoutePrefix, StringComparison.OrdinalIgnoreCase))
            return text[PageCatalog.GroupRoutePrefix.Length..];

        return text;
    }

    private void LoadCapability(string abilityId)
    {
        _descriptor = null;
        _editors.Clear();
        ParamPanel.Children.Clear();
        ResultCard.Visibility = Visibility.Collapsed;
        ActionStatusText.Text = Loc.T("试运行只计算结果，不会真实写入；「撤销上一步」回滚最近一次可撤销的操作。");

        if (abilityId.Length == 0)
        {
            ShowMissing(
                Loc.T("没有拿到能力 id"),
                Loc.T("请从功能中心的分组页点「打开」进入。"));
            return;
        }

        CapabilityDescriptor? descriptor = null;

        try
        {
            descriptor = CapabilityBridge.Registry.Find(abilityId)
                ?? CapabilityBridge.Registry.All
                    .FirstOrDefault(d => d.Id.Equals(abilityId, StringComparison.OrdinalIgnoreCase));
        }
        catch (Exception ex)
        {
            Core.Logging.AppLog.Error("CapabilityDetail", ex);
        }

        if (descriptor is null)
        {
            ShowMissing(
                string.Format(Loc.T("没有找到能力「{0}」"), abilityId),
                Loc.T("它可能已被移除，或路由参数不对。"));
            return;
        }

        Render(descriptor);
    }

    private void Render(CapabilityDescriptor descriptor)
    {
        _descriptor = descriptor;

        MissingCard.Visibility = Visibility.Collapsed;
        ParamCard.Visibility = Visibility.Visible;
        ActionCard.Visibility = Visibility.Visible;

        TitleText.Text = Loc.T(descriptor.Name);
        IdText.Text = descriptor.Id;
        GroupBadgeText.Text = string.Equals(CapabilityGroups.NameOf(descriptor.Group), descriptor.Group, System.StringComparison.OrdinalIgnoreCase)
            ? descriptor.Group
            : CapabilityGroups.NameOf(descriptor.Group) + " · " + descriptor.Group;
        VariantText.Text = Loc.Count(descriptor.VariantCount(), "变体");
        DescText.Text = Loc.T(descriptor.Description);

        RiskSafeBadge.Visibility = descriptor.Risk == CapabilityRisk.Safe
            ? Visibility.Visible
            : Visibility.Collapsed;
        RiskConfirmBadge.Visibility = descriptor.Risk == CapabilityRisk.Confirm
            ? Visibility.Visible
            : Visibility.Collapsed;
        RiskDangerBadge.Visibility = descriptor.Risk == CapabilityRisk.Destructive
            ? Visibility.Visible
            : Visibility.Collapsed;

        BackButton.Content = "← " + CapabilityGroups.NameOf(descriptor.Group);
        UpdateFavoriteButton();
        RefreshPresets();
        RefreshLastRun(descriptor.Id);

        var paramCount = descriptor.Params.Count;
        var hint = paramCount == 1
            ? Loc.T("共 1 个参数，必填项带 * 标记；不填的可选参数会使用能力自带的默认值。")
            : string.Format(Loc.T("共 {0} 个参数，必填项带 * 标记；不填的可选参数会使用能力自带的默认值。"), paramCount);
        ParamHintText.Text = paramCount == 0
            ? Loc.T("该能力没有参数，直接执行即可。")
            : hint;

        foreach (var param in descriptor.Params)
            AddParamEditor(param);

        HintText.Text = string.Format(
            Loc.T("这是「{0}」的独立界面：参数只对本次执行生效，不会改动其它能力的设置。"),
            descriptor.Id);
    }

    private void ShowMissing(string title, string description)
    {
        _descriptor = null;

        TitleText.Text = Loc.T("未找到能力");
        IdText.Text = string.Empty;
        GroupBadgeText.Text = Loc.T("未知分组");
        DescText.Text = description;
        VariantText.Text = Loc.Count(0, "变体");
        RiskSafeBadge.Visibility = Visibility.Collapsed;
        RiskConfirmBadge.Visibility = Visibility.Collapsed;
        RiskDangerBadge.Visibility = Visibility.Collapsed;
        HintText.Text = string.Empty;
        BackButton.Content = "← " + Loc.T("功能中心");
        LastRunCard.Visibility = Visibility.Collapsed;

        MissingTitle.Text = title;
        MissingDescription.Text = description;
        MissingCard.Visibility = Visibility.Visible;
        ParamCard.Visibility = Visibility.Collapsed;
        ActionCard.Visibility = Visibility.Collapsed;
        ResultCard.Visibility = Visibility.Collapsed;
    }

    private void AddParamEditor(CapabilityParam param)
    {
        var editor = BuildEditor(param);

        var row = new Grid { ColumnSpacing = 16, Margin = new Thickness(0, 2, 0, 2) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(260) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var labels = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };

        labels.Children.Add(new TextBlock
        {
            Text = param.Required ? param.Name + " *" : param.Name,
            FontSize = 12.5,
            FontWeight = FontWeights.SemiBold,
            TextWrapping = TextWrapping.Wrap,
            Foreground = ThemeBrush("Brush.Fg"),
        });

        labels.Children.Add(new TextBlock
        {
            Text = KindText(param.Kind) + (param.Required ? Loc.T(" · 必填") : Loc.T(" · 可选")),
            FontSize = 12,
            Foreground = ThemeBrush("Brush.FgFaint"),
        });

        if (!string.IsNullOrWhiteSpace(param.Description))
        {
            labels.Children.Add(new TextBlock
            {
                Text = Loc.T(param.Description),
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap,
                Foreground = ThemeBrush("Brush.FgFaint"),
            });
        }

        Grid.SetColumn(labels, 0);
        row.Children.Add(labels);

        Grid.SetColumn(editor, 1);
        row.Children.Add(editor);

        ParamPanel.Children.Add(row);
        _editors.Add(new ParamEditor(param, editor));
    }

    private static string KindText(CapabilityParamKind kind) => kind switch
    {
        CapabilityParamKind.Bool => Loc.T("开关"),
        CapabilityParamKind.Choice => Loc.T("单选"),
        CapabilityParamKind.Integer => Loc.T("整数"),
        _ => Loc.T("文本"),
    };

    private static FrameworkElement BuildEditor(CapabilityParam param)
    {
        switch (param.Kind)
        {
            case CapabilityParamKind.Bool:
            {
                var toggle = new ToggleSwitch
                {
                    OnContent = Loc.T("开"),
                    OffContent = Loc.T("关"),
                    HorizontalAlignment = HorizontalAlignment.Left,
                };
                toggle.IsOn = ParseBool(param.DefaultValue);
                return toggle;
            }

            case CapabilityParamKind.Choice:
            {
                var combo = new ComboBox
                {
                    ItemsSource = param.Options.ToList(),
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    MinWidth = 220,
                };
                combo.SelectedItem = param.Options
                    .FirstOrDefault(o => string.Equals(o, param.DefaultValue, StringComparison.OrdinalIgnoreCase))
                    ?? param.Options.FirstOrDefault();
                return combo;
            }

            case CapabilityParamKind.Integer:
            {
                var number = new NumberBox
                {
                    SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Inline,
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    MinWidth = 220,
                    Value = ParseInteger(param.DefaultValue),
                };
                return number;
            }

            default:
            {
                var text = new TextBox
                {
                    Text = ResolveTextDefault(param),
                    TextWrapping = TextWrapping.Wrap,
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    MinWidth = 220,
                };
                return text;
            }
        }
    }

    private static void ResetEditor(CapabilityParam param, FrameworkElement editor)
    {
        switch (param.Kind)
        {
            case CapabilityParamKind.Bool when editor is ToggleSwitch toggle:
                toggle.IsOn = ParseBool(param.DefaultValue);
                break;

            case CapabilityParamKind.Choice when editor is ComboBox combo:
                combo.SelectedItem = param.Options
                    .FirstOrDefault(o => string.Equals(o, param.DefaultValue, StringComparison.OrdinalIgnoreCase))
                    ?? param.Options.FirstOrDefault();
                break;

            case CapabilityParamKind.Integer when editor is NumberBox number:
                number.Value = ParseInteger(param.DefaultValue);
                break;

            case CapabilityParamKind.Text when editor is TextBox text:
                text.Text = ResolveTextDefault(param);
                break;
        }
    }

    private static string ReadEditor(CapabilityParam param, FrameworkElement editor)
    {
        switch (param.Kind)
        {
            case CapabilityParamKind.Bool when editor is ToggleSwitch toggle:
                return toggle.IsOn ? "true" : "false";

            case CapabilityParamKind.Choice when editor is ComboBox combo:
                return combo.SelectedItem is string choice ? choice : string.Empty;

            case CapabilityParamKind.Integer when editor is NumberBox number:
                // 参数按整数语义使用：取整并避免科学计数法（"1E+06" 会被能力端当成非法数字）。
                return double.IsNaN(number.Value)
                    ? "0"
                    : Math.Round(number.Value).ToString("0", CultureInfo.InvariantCulture);

            case CapabilityParamKind.Text when editor is TextBox text:
                return text.Text.Trim();

            default:
                return string.Empty;
        }
    }

    private Dictionary<string, string> CollectArgs()
    {
        var args = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (var item in _editors)
        {
            var value = ReadEditor(item.Param, item.Editor);

            // 选填文本留空时交给能力自己处理默认值
            if (item.Param.Kind == CapabilityParamKind.Text
                && !item.Param.Required
                && value.Length == 0)
                continue;

            args[item.Param.Name] = value;
        }

        return args;
    }

    private static bool ParseBool(string value)
        => bool.TryParse(value, out var parsed) && parsed;

    private static double ParseInteger(string value)
        => double.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : 0;

    /// <summary>文本参数默认值；<c>instanceId</c> 留空时自动填当前实例。</summary>
    private static string ResolveTextDefault(CapabilityParam param)
    {
        if (!string.IsNullOrEmpty(param.DefaultValue))
            return param.DefaultValue;

        return param.Name.Equals("instanceId", StringComparison.OrdinalIgnoreCase)
            ? CurrentInstanceId()
            : string.Empty;
    }

    private static string CurrentInstanceId()
    {
        try
        {
            var current = SL.App.Instances.InstanceContext.CurrentId;
            if (!string.IsNullOrEmpty(current))
                return current;

            return SL.Core.Instances.InstanceRegistry.Latest()?.InstanceId ?? string.Empty;
        }
        catch (Exception ex)
        {
            Core.Logging.AppLog.Warn("CapabilityDetail", "读取当前实例失败:" + ex.Message);
            return string.Empty;
        }
    }

    private static Brush ThemeBrush(string key)
    {
        try
        {
            var resources = Application.Current.Resources;
            var dictKey = ThemeManager.IsDark ? "Default" : "Light";

            if (resources.ThemeDictionaries.TryGetValue(dictKey, out var dict)
                && dict is ResourceDictionary theme
                && theme.TryGetValue(key, out var value)
                && value is Brush brush)
                return brush;
        }
        catch
        {
            // 主题字典还没准备好时退回中性灰
        }

        return new SolidColorBrush(Microsoft.UI.Colors.Gray);
    }

    private void SetBusy(bool busy)
    {
        _busy = busy;
        BusyRing.IsActive = busy;
        BusyRing.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        RunButton.IsEnabled = !busy;
        DryRunButton.IsEnabled = !busy;
        ResetButton.IsEnabled = !busy;
        UndoButton.IsEnabled = !busy;
    }

    /// <summary>「最近一次执行」只在有历史记录时出现，给这个能力的上一次结果一个锚点。</summary>
    private void RefreshLastRun(string abilityId)
    {
        LastRunCard.Visibility = Visibility.Collapsed;
        LastRunText.Text = string.Empty;

        try
        {
            var record = CapabilityHistory.Load()
                .FirstOrDefault(item => string.Equals(item.AbilityId, abilityId, StringComparison.OrdinalIgnoreCase));

            if (record is null)
                return;

            var parts = new List<string>
            {
                record.Ok ? Loc.T("成功") : Loc.T("失败"),
                record.DryRun ? Loc.T("试运行") : Loc.T("实际执行"),
                record.DurationMs + " ms",
                DateText.Long(record.At),
            };

            if (!string.IsNullOrWhiteSpace(record.Code))
                parts.Add(record.Code);

            if (!string.IsNullOrWhiteSpace(record.Message))
                parts.Add(record.Message);

            LastRunText.Text = string.Join(" · ", parts);
            LastRunCard.Visibility = Visibility.Visible;
        }
        catch (Exception ex)
        {
            Core.Logging.AppLog.Warn("CapabilityDetail", "读取最近执行失败:" + ex.Message);
        }
    }

    private void OnOpenHistory(object sender, RoutedEventArgs e) => AppServices.Nav.Navigate("tools.history");

    private async Task ExecuteAsync(bool dryRun)
    {
        if (_descriptor is null || _busy)
            return;

        var descriptor = _descriptor;
        SetBusy(true);
        ActionStatusText.Text = dryRun
            ? Loc.T("正在试运行…")
            : Loc.T("正在执行…");

        try
        {
            var result = await CapabilityBridge.RunAsync(descriptor, CollectArgs(), dryRun)
                .ConfigureAwait(true);
            ShowResult(result, dryRun);
            RefreshLastRun(descriptor.Id);
        }
        catch (Exception ex)
        {
            Core.Logging.AppLog.Error("CapabilityDetail", ex);
            AppServices.Notify.Publish(NotifyKind.Error, ex.Message);
            ActionStatusText.Text = ex.Message;
        }
        finally
        {
            SetBusy(false);
        }
    }

    private void ShowResult(CapabilityResult result, bool dryRun)
    {
        ResultCard.Visibility = Visibility.Visible;

        ResultCodeBadge.Background = ThemeBrush(result.Ok ? "Brush.SuccessSoft" : "Brush.DangerSoft");
        ResultCodeText.Foreground = ThemeBrush(result.Ok ? "Brush.Success" : "Brush.Danger");
        ResultCodeText.Text = result.Code.Length == 0 ? (result.Ok ? "OK" : "FAIL") : result.Code;
        ResultMessageText.Text = result.Message;

        var paths = result.ChangedPaths;
        ResultPathsLabel.Visibility = paths.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        ResultPathsText.Visibility = paths.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        ResultPathsText.Text = string.Join(Environment.NewLine, paths);

        var payload = new
        {
            ok = result.Ok,
            code = result.Code,
            message = result.Message,
            changedPaths = paths,
            undoToken = result.UndoToken,
            dryRun,
        };

        var json = JsonSerializer.Serialize(payload, DetailJsonOptions);
        if (json.Length > MaxDetailLength)
            json = json[..MaxDetailLength] + Environment.NewLine + Loc.T("…（结果过长，已截断）");

        ResultDetailBox.Text = json;
        ResultDetailBox.Visibility = Visibility.Visible;
        ResultDetailLabel.Visibility = Visibility.Visible;

        ActionStatusText.Text = dryRun
            ? Loc.T("已试运行：只计算结果，没有真实写入。")
            : string.IsNullOrEmpty(result.UndoToken)
                ? Loc.T("已执行。")
                : Loc.T("已执行，可点「撤销上一步」回滚。");
    }

    private async void OnRun(object sender, RoutedEventArgs e)
        => await ExecuteAsync(false);

    private async void OnDryRun(object sender, RoutedEventArgs e)
        => await ExecuteAsync(true);

    /// <summary>刷新收藏按钮的文案：已收藏显示「取消收藏」。</summary>
    private void UpdateFavoriteButton()
    {
        var favorite = _descriptor is not null && CapabilityBridge.IsFavorite(_descriptor.Id);
        FavoriteButton.Content = favorite ? Loc.T("取消收藏") : Loc.T("收藏");
    }

    private void OnToggleFavorite(object sender, RoutedEventArgs e)
    {
        if (_descriptor is null)
            return;

        var favorite = CapabilityBridge.ToggleFavorite(_descriptor.Id);
        UpdateFavoriteButton();
        RefreshPresets();
        AppServices.Notify.Publish(
            NotifyKind.Info,
            favorite ? Loc.T("已加入收藏") : Loc.T("已取消收藏"));
    }

    private void OnReset(object sender, RoutedEventArgs e)
    {
        foreach (var item in _editors)
            ResetEditor(item.Param, item.Editor);

        ActionStatusText.Text = Loc.T("参数已重置为默认值。");
    }

    private async void OnUndo(object sender, RoutedEventArgs e)
    {
        if (_busy)
            return;

        SetBusy(true);

        try
        {
            // CapabilityBridge 内部已经给出成功/无操作的通知
            await CapabilityBridge.UndoLastAsync().ConfigureAwait(true);
            ActionStatusText.Text = Loc.T("已尝试撤销最近一步操作。");
        }
        catch (Exception ex)
        {
            Core.Logging.AppLog.Error("CapabilityDetail", ex);
            AppServices.Notify.Publish(NotifyKind.Error, ex.Message);
        }
        finally
        {
            SetBusy(false);
        }
    }

    private void OnBack(object sender, RoutedEventArgs e)
    {
        if (_descriptor is null)
        {
            AppServices.Nav.Navigate("tools.features");
            return;
        }

        AppServices.Nav.Navigate(PageCatalog.GroupRoutePrefix + _descriptor.Group);
    }

    // ---------------------------------------------------------------- 参数预设

    private void RefreshPresets()
    {
        _presets.Clear();
        PresetBox.ItemsSource = null;

        if (_descriptor is null)
        {
            PresetCard.Visibility = Visibility.Collapsed;
            return;
        }

        PresetCard.Visibility = Visibility.Visible;

        if (_descriptor.Params.Count == 0)
        {
            PresetBox.IsEnabled = false;
            PresetStatusText.Text = Loc.T("该能力没有参数，不需要参数预设。");
            return;
        }

        PresetBox.IsEnabled = true;

        try
        {
            _presets.AddRange(CapabilityPresets.Load(_descriptor.Id));
        }
        catch (Exception ex)
        {
            Core.Logging.AppLog.Warn("CapabilityDetail", "读取参数预设失败:" + ex.Message);
        }

        PresetBox.ItemsSource = _presets.Select(p => p.Name).ToList();

        PresetStatusText.Text = _presets.Count == 0
            ? Loc.T("还没有预设：填好参数后点「保存当前」即可存一份。")
            : string.Format(Loc.T("已保存 {0} 份预设（最多 {1} 份）。"), _presets.Count, CapabilityPresets.MaxPerAbility);
    }

    private void OnPresetSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        var preset = SelectedPreset();

        if (preset is null)
            return;

        PresetStatusText.Text = string.Format(
            Loc.T("预设「{0}」保存于 {1}。"),
            preset.Name,
            DateText.Short(preset.SavedAt));
    }

    private CapabilityPreset? SelectedPreset()
    {
        if (PresetBox.SelectedItem is not string name)
            return null;

        return _presets.FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));
    }

    private void OnLoadPreset(object sender, RoutedEventArgs e)
    {
        var preset = SelectedPreset();

        if (preset is null)
        {
            ActionStatusText.Text = Loc.T("先在预设下拉框里选一份要载入的预设。");
            return;
        }

        foreach (var item in _editors)
        {
            if (preset.Args.TryGetValue(item.Param.Name, out var value) && !string.IsNullOrEmpty(value))
                ApplyValue(item.Param, item.Editor, value);
        }

        ActionStatusText.Text = string.Format(Loc.T("已载入预设「{0}」。"), preset.Name);
    }

    private async void OnSavePreset(object sender, RoutedEventArgs e)
    {
        try { await OnSavePresetAsync(); }
        catch (Exception ex) { AppLog.Error("CapabilityDetail", ex); AppServices.Notify.Publish(NotifyKind.Error, ex.Message); }
    }

    private async Task OnSavePresetAsync()
    {
        if (_descriptor is null)
            return;

        if (_descriptor.Params.Count == 0)
        {
            ActionStatusText.Text = Loc.T("该能力没有参数，不需要参数预设。");
            return;
        }

        var suggested = SelectedPreset()?.Name
            ?? string.Format(Loc.T("预设 {0}"), DateText.Short(DateTime.Now));

        var name = await AskPresetNameAsync(suggested).ConfigureAwait(true);

        if (string.IsNullOrWhiteSpace(name))
            return;

        if (!CapabilityPresets.Save(_descriptor.Id, name, CollectArgs()))
        {
            AppServices.Notify.Publish(NotifyKind.Error, Loc.T("保存参数预设失败，请检查配置目录是否可写。"));
            return;
        }

        RefreshPresets();
        PresetBox.SelectedItem = name;
        ActionStatusText.Text = string.Format(Loc.T("已保存预设「{0}」。"), name);
    }

    private async void OnDeletePreset(object sender, RoutedEventArgs e)
    {
        try { await OnDeletePresetAsync(); }
        catch (Exception ex) { AppLog.Error("CapabilityDetail", ex); AppServices.Notify.Publish(NotifyKind.Error, ex.Message); }
    }

    private async Task OnDeletePresetAsync()
    {
        if (_descriptor is null)
            return;

        var preset = SelectedPreset();

        if (preset is null)
        {
            ActionStatusText.Text = Loc.T("先在预设下拉框里选一份要删除的预设。");
            return;
        }

        var confirmed = await AppServices.Dialogs
            .ConfirmAsync(
                Loc.T("删除参数预设"),
                string.Format(Loc.T("确定删除预设「{0}」吗？"), preset.Name),
                MsgMark.Warning)
            .ConfigureAwait(true);

        if (!confirmed)
            return;

        CapabilityPresets.Delete(_descriptor.Id, preset.Name);
        RefreshPresets();
        ActionStatusText.Text = string.Format(Loc.T("已删除预设「{0}」。"), preset.Name);
    }

    private async Task<string?> AskPresetNameAsync(string suggested)
    {
        var box = new TextBox
        {
            Text = suggested,
            PlaceholderText = Loc.T("预设名称"),
            MaxLength = CapabilityPresets.MaxNameLength,
        };

        var dialog = new ContentDialog
        {
            Title = Loc.T("保存参数预设"),
            Content = box,
            PrimaryButtonText = Loc.T("保存"),
            CloseButtonText = Loc.T("取消"),
            DefaultButton = ContentDialogButton.Primary,
        };

        if (XamlRoot is not null)
            dialog.XamlRoot = XamlRoot;

        var result = await dialog.ShowAsync();

        return result == ContentDialogResult.Primary ? box.Text.Trim() : null;
    }

    /// <summary>把一条字符串值写回对应参数的编辑器。</summary>
    private static void ApplyValue(CapabilityParam param, FrameworkElement editor, string value)
    {
        switch (param.Kind)
        {
            case CapabilityParamKind.Bool when editor is ToggleSwitch toggle:
                toggle.IsOn = ParseBool(value);
                break;

            case CapabilityParamKind.Choice when editor is ComboBox combo:
            {
                var match = param.Options.FirstOrDefault(o => string.Equals(o, value, StringComparison.OrdinalIgnoreCase));
                if (match is not null)
                    combo.SelectedItem = match;
                break;
            }

            case CapabilityParamKind.Integer when editor is NumberBox number:
                number.Value = ParseInteger(value);
                break;

            case CapabilityParamKind.Text when editor is TextBox text:
                text.Text = value;
                break;
        }
    }

    /// <summary>一个参数对应的编辑器及其读写器。</summary>
    private sealed class ParamEditor
    {
        public ParamEditor(CapabilityParam param, FrameworkElement editor)
        {
            Param = param;
            Editor = editor;
        }

        public CapabilityParam Param { get; }
        public FrameworkElement Editor { get; }
    }
}
