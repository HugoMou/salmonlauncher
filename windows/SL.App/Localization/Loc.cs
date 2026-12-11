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
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using SL.Shared.Localization;

namespace SL.App.Localization;

/// <summary>
/// Windows 壳对共享词表（SL.Shared 的 Loc）的适配：平台相关的系统语言探测与
/// 视觉树就地替换只在这里；词表本身与 Loc.T/Count 在 SL.Shared 里，
/// Android 壳直接引用共享实现。
/// </summary>
public static class Loc
{
    public const string AutoCode = SL.Shared.Localization.Loc.AutoCode;
    public const string SourceLang = SL.Shared.Localization.Loc.SourceLang;

    public static IReadOnlyList<LanguageOption> Languages => SL.Shared.Localization.Loc.Languages;

    public static string Setting => SL.Shared.Localization.Loc.Setting;

    public static string Current => SL.Shared.Localization.Loc.Current;

    public static event Action? Changed
    {
        add => SL.Shared.Localization.Loc.Changed += value;
        remove => SL.Shared.Localization.Loc.Changed -= value;
    }

    public static string DisplayName(string code) => SL.Shared.Localization.Loc.DisplayName(code);

    /// <summary>Initialize (called once at startup); follows the Windows system languages when set to auto.</summary>
    public static void Initialize(string? setting)
    {
        string[]? languages = null;
        try
        {
            languages = [.. Windows.System.UserProfile.GlobalizationPreferences.Languages];
        }
        catch
        {
            languages = null;
        }
        SL.Shared.Localization.Loc.Initialize(setting, languages);
    }

    /// <summary>Translate a Simplified Chinese source string.</summary>
    public static string T(string source) => SL.Shared.Localization.Loc.T(source);

    /// <summary>Formats a count with its unit, singular at exactly 1.</summary>
    public static string Count(int count, string unit) => SL.Shared.Localization.Loc.Count(count, unit);

    /// <summary>Whether the current language's text is translated (for self-checks).</summary>
    public static int TranslatedCount => SL.Shared.Localization.Loc.TranslatedCount;

    /// <summary>Resolve the Windows system languages to a supported language code.</summary>
    public static string DetectSystem()
    {
        try
        {
            return SL.Shared.Localization.Loc.DetectSystem(
                Windows.System.UserProfile.GlobalizationPreferences.Languages);
        }
        catch
        {
            return SourceLang;
        }
    }

    /// <summary>Apply the current language to an already-loaded visual tree in place.</summary>
    public static void ApplyTo(DependencyObject? root)
    {
        if (root is null)
            return;
        Walk(root, SL.Shared.Localization.Loc.T);
    }

    /// <summary>Switch language and update the whole tree in place (without rebuilding pages).</summary>
    public static void SwitchTo(string setting, DependencyObject? root)
    {
        string[]? languages = null;
        try
        {
            languages = [.. Windows.System.UserProfile.GlobalizationPreferences.Languages];
        }
        catch
        {
            languages = null;
        }

        var old = Current;
        var oldMap = MapOf(old);
        var oldHant = old == "zh-Hant";

        SL.Shared.Localization.Loc.Initialize(setting, languages);

        if (root is not null)
        {
            Walk(root, v =>
            {
                var zh = ToSource(v, old, oldMap, oldHant);
                return SL.Shared.Localization.Loc.T(zh);
            });
        }

        SL.Shared.Localization.Loc.NotifyChanged();
    }

    private static Dictionary<string, string>? MapOf(string lang) => SL.Shared.Localization.Loc.MapOfPublic(lang);

    private static string ToSource(string value, string oldLang, Dictionary<string, string>? oldMap, bool oldHant)
    {
        if (oldLang == SourceLang || string.IsNullOrEmpty(value))
            return value;
        if (oldHant)
            return SL.Shared.Localization.Loc.FromHant(value);
        if (oldMap is not null)
        {
            foreach (var kv in oldMap)
            {
                if (kv.Value == value)
                    return kv.Key;
            }
        }
        return value;
    }

    private static void Walk(DependencyObject node, Func<string, string> convert)
    {
        switch (node)
        {
            case TextBlock tb when tb.Text is { Length: > 0 } text:
            {
                var next = convert(text);
                if (!ReferenceEquals(next, text) && next != text)
                    tb.Text = next;
                break;
            }
            case TextBox box when !string.IsNullOrEmpty(box.PlaceholderText):
            {
                var next = convert(box.PlaceholderText);
                if (next != box.PlaceholderText)
                    box.PlaceholderText = next;
                break;
            }
            case ToggleSwitch toggle:
            {
                if (toggle.OnContent is string on && on.Length > 0)
                {
                    var next = convert(on);
                    if (next != on)
                        toggle.OnContent = next;
                }
                if (toggle.OffContent is string off && off.Length > 0)
                {
                    var next = convert(off);
                    if (next != off)
                        toggle.OffContent = next;
                }
                break;
            }
            case ComboBox combo when !string.IsNullOrEmpty(combo.PlaceholderText):
            {
                var next = convert(combo.PlaceholderText);
                if (next != combo.PlaceholderText)
                    combo.PlaceholderText = next;
                break;
            }
            case AutoSuggestBox suggest when !string.IsNullOrEmpty(suggest.PlaceholderText):
            {
                var next = convert(suggest.PlaceholderText);
                if (next != suggest.PlaceholderText)
                    suggest.PlaceholderText = next;
                break;
            }
            case ContentControl cc when cc.Content is string content && content.Length > 0:
            {
                var next = convert(content);
                if (next != content)
                    cc.Content = next;
                break;
            }
            case FrameworkElement element:
            {
                // 提示气泡与无障碍名称都是纯字符串附加属性，不会进入 TextBlock/Content 分支
                if (ToolTipService.GetToolTip(element) is string tip && tip.Length > 0)
                {
                    var next = convert(tip);
                    if (next != tip)
                        ToolTipService.SetToolTip(element, next);
                }
                var name = AutomationProperties.GetName(element);
                if (!string.IsNullOrEmpty(name))
                {
                    var next = convert(name);
                    if (next != name)
                        AutomationProperties.SetName(element, next);
                }
                break;
            }
        }

        var count = VisualTreeHelper.GetChildrenCount(node);
        for (var i = 0; i < count; i++)
            Walk(VisualTreeHelper.GetChild(node, i), convert);
    }
}
