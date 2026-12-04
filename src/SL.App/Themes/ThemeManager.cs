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
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace SL.App.Themes;

/// <summary>
/// WinUI 3 theme switching. Only two themes exist now: light and dark, plus "follow system".
/// - All custom Brush tokens are written into Application.Resources.ThemeDictionaries ("Light"/"Default"),
///   referenced by pages via ThemeResource, so the framework re-evaluates them automatically when RequestedTheme changes and pages need no rebuild;
/// - The SystemAccentColor family is also overridden so native controls (buttons/sliders/toggles/nav selection) share one accent;
/// - Light/dark follows the system: registry read + SystemEvents listener.
/// </summary>
public static class ThemeManager
{
    private static bool _hooked;
    private static Windows.UI.ViewManagement.UISettings? _uiSettings;
    private static Windows.UI.ViewManagement.AccessibilitySettings? _accessibility;

    /// <summary>User preference (including the follow-system semantics)</summary>
    public static Core.Settings.ThemePref Current { get; private set; } = Core.Settings.ThemePref.FollowSystem;

    /// <summary>Accent used by every control (no user-facing palette choices anymore).</summary>
    private static string? _accentOverride;

    private static Color AccentDark => Parse(_accentOverride ?? "#FA8072");

    private static Color AccentLight =>
        _accentOverride is null ? Parse("#E2604B") : Darken(Parse(_accentOverride), 0.12);

    /// <summary>Raised after the theme actually takes effect (the root element's RequestedTheme must be refreshed accordingly).</summary>
    public static event Action? ThemeChanged;

    public static Core.Settings.ThemePref Resolved =>
        Current == Core.Settings.ThemePref.FollowSystem
            ? (IsOsDark() ? Core.Settings.ThemePref.Dark : Core.Settings.ThemePref.Light)
            : Current;

    public static bool IsDark => Resolved == Core.Settings.ThemePref.Dark;

    // ---------------------------------------------------------- Salmon base palette (legacy Tokens.Dark/Light.xaml)

    private static readonly Dictionary<string, string> BaseDark = new()
    {
        ["Brush.PageBg"] = "#13191D", ["Brush.PanelBg"] = "#101519",
        ["Brush.Card"] = "#1C252B", ["Brush.CardHover"] = "#243038", ["Brush.CardPress"] = "#1A2328",
        ["Brush.Border"] = "#29323A", ["Brush.BorderStrong"] = "#3A454F",
        ["Brush.Fg"] = "#E9EEF0", ["Brush.FgDim"] = "#A9B8BF", ["Brush.FgFaint"] = "#87959D",
        ["Brush.WindowTint"] = "#D90F1418", ["Brush.NavBg"] = "#B80F1418",
        ["Brush.NavItemHover"] = "#14FFFFFF", ["Brush.NavItemChecked"] = "#1FFA8072",
    };

    private static readonly Dictionary<string, string> BaseLight = new()
    {
        ["Brush.PageBg"] = "#EDF1F2", ["Brush.PanelBg"] = "#E2E8EA",
        ["Brush.Card"] = "#FFFFFF", ["Brush.CardHover"] = "#F4F8F9", ["Brush.CardPress"] = "#E9EDEE",
        ["Brush.Border"] = "#D0D8DB", ["Brush.BorderStrong"] = "#AFC0C6",
        ["Brush.Fg"] = "#1B2A31", ["Brush.FgDim"] = "#4E6169", ["Brush.FgFaint"] = "#566A71",
        ["Brush.WindowTint"] = "#D9F3F6F8", ["Brush.NavBg"] = "#B8E9EEF1",
        ["Brush.NavItemHover"] = "#0F000000", ["Brush.NavItemChecked"] = "#1FE2604B",
    };

    // ---------------------------------------------------------- Fixed semantic colors (success/warning/danger)

    private static readonly Dictionary<string, string> StatusDark = new()
    {
        ["Brush.Success"] = "#54C97F", ["Brush.SuccessSoft"] = "#2654C97F",
        ["Brush.Warning"] = "#E3B256", ["Brush.WarningSoft"] = "#2FE3B256",
        ["Brush.Danger"] = "#EA6A55", ["Brush.DangerSoft"] = "#2BEA6A55",
        ["Brush.Overlay"] = "#99000000",
    };

    private static readonly Dictionary<string, string> StatusLight = new()
    {
        ["Brush.Success"] = "#2F9F63", ["Brush.SuccessSoft"] = "#262F9F63",
        ["Brush.Warning"] = "#BE7A19", ["Brush.WarningSoft"] = "#26BE7A19",
        ["Brush.Danger"] = "#C2463A", ["Brush.DangerSoft"] = "#26C2463A",
        ["Brush.Overlay"] = "#66000000",
    };

    // ---------------------------------------------------------- Apply

    public static void Apply(Core.Settings.ThemePref pref)
    {
        Current = pref;
        HookSystemEvents();
        ApplyTokens();
    }

    public static void ApplyFromPref(Core.Settings.ThemePref pref) => Apply(pref);

    public static bool IsOsDark()
    {
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            if (key?.GetValue("AppsUseLightTheme") is int lightTheme)
                return lightTheme == 0;
        }
        catch
        {
            // Read failed: default to dark
        }
        return true;
    }

    private static void HookSystemEvents()
    {
        if (_hooked)
            return;
        _hooked = true;
        try
        {
            Microsoft.Win32.SystemEvents.UserPreferenceChanged += (_, args) =>
            {
                if (args.Category == Microsoft.Win32.UserPreferenceCategory.General
                    && Current == Core.Settings.ThemePref.FollowSystem)
                    ApplyTokens();
            };
        }
        catch
        {
            // Ignore follow-system refreshes when SystemEvents is unavailable
        }

        // 高对比度开关或系统配色变化时立即重刷画刷，避免要重启才生效
        try
        {
            var queue = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread();
            _accessibility = new Windows.UI.ViewManagement.AccessibilitySettings();
            _accessibility.HighContrastChanged += (_, _) =>
                queue?.TryEnqueue(ApplyTokens);
            _uiSettings = new Windows.UI.ViewManagement.UISettings();
            _uiSettings.ColorValuesChanged += (_, _) =>
                queue?.TryEnqueue(ApplyTokens);
        }
        catch
        {
            // 系统无障碍接口不可用时忽略：只是少了实时刷新，不影响启动时的配色
        }
    }

    /// <summary>Write the current palette into both theme dictionaries. Fully rewritten each time so no old colors remain.</summary>
    private static void ApplyTokens()
    {
        var app = Application.Current;
        if (app is null)
            return;

        var (light, dark) = EnsureThemeDictionaries(app);

        var darkSrc = Merge(BaseDark, StatusDark);
        var lightSrc = Merge(BaseLight, StatusLight);

        Fill(dark, darkSrc);
        Fill(light, lightSrc);

        // Native control surfaces follow the palette so buttons, inputs and lists share one visual language
        ApplyControlTokens(dark, darkSrc, AccentDark);
        ApplyControlTokens(light, lightSrc, AccentLight);

        // No wallpaper: keep the page surface mostly transparent so the Mica backdrop shows through,
        // while a light tint still keeps text readable over whatever desktop sits behind the window.
        var pageDark = Parse(darkSrc.TryGetValue("Brush.PageBg", out var pd) ? pd : "#13191D");
        var pageLight = Parse(lightSrc.TryGetValue("Brush.PageBg", out var pl) ? pl : "#EDF1F2");
        Put(dark, "Brush.PageBgMica", WithAlpha(pageDark, 0x59));
        Put(light, "Brush.PageBgMica", WithAlpha(pageLight, 0x66));

        // Softer scrim: the translucent page surface already tints the image, so the scrim only
        // removes the brightest highlights instead of flattening the picture
        Put(dark, "Brush.WallpaperScrim", Argb(0x33, 0, 0, 0));
        Put(light, "Brush.WallpaperScrim", Argb(0x1A, 0xFF, 0xFF, 0xFF));

        // Glass surfaces: cards, tiles and the nav pane keep the theme image faintly visible behind them
        var cardDark = Parse(darkSrc.TryGetValue("Brush.Card", out var cd) ? cd : "#1C252B");
        var cardLight = Parse(lightSrc.TryGetValue("Brush.Card", out var cl) ? cl : "#FFFFFF");
        var panelDark = Parse(darkSrc.TryGetValue("Brush.PanelBg", out var pnd) ? pnd : "#101519");
        var panelLight = Parse(lightSrc.TryGetValue("Brush.PanelBg", out var pnl) ? pnl : "#E2E8EA");
        Put(dark, "Brush.CardGlass", WithAlpha(cardDark, 0xD4));
        Put(light, "Brush.CardGlass", WithAlpha(cardLight, 0xDF));
        Put(dark, "Brush.PanelGlass", WithAlpha(panelDark, 0xC6));
        Put(light, "Brush.PanelGlass", WithAlpha(panelLight, 0xC4));

        // Accent family (written into both dictionaries, with values depending on the theme variant)
        Put(dark, "Brush.Accent", AccentDark);
        Put(dark, "Brush.AccentHover", Lighten(AccentDark, 0.14));
        Put(dark, "Brush.AccentPress", Darken(AccentDark, 0.10));
        Put(dark, "Brush.AccentSoft", WithAlpha(AccentDark, 0x2E));
        Put(dark, "Brush.AccentFg", Rgb(0x0B, 0x0F, 0x12));
        Put(light, "Brush.Accent", AccentLight);
        Put(light, "Brush.AccentHover", Darken(AccentLight, 0.10));
        Put(light, "Brush.AccentPress", Darken(AccentLight, 0.20));
        Put(light, "Brush.AccentSoft", WithAlpha(AccentLight, 0x30));
        Put(light, "Brush.AccentFg", Rgb(0xFF, 0xFF, 0xFF));

        // Header band gradient (page hero); Color resources consumed by LinearGradientBrush stops
        Put(dark, "AccentBandStart", WithAlpha(AccentDark, 0x7A));
        Put(dark, "AccentBandEnd", WithAlpha(AccentDark, 0x14));
        Put(light, "AccentBandStart", WithAlpha(AccentLight, 0x59));
        Put(light, "AccentBandEnd", WithAlpha(AccentLight, 0x0D));

        // Soft "shadow" layer behind hero cards (a blurred offset rectangle, no ThemeShadow dependency)
        Put(dark, "Shadow.Hero", WithAlpha(Rgb(0x00, 0x00, 0x00), 0x59));
        Put(light, "Shadow.Hero", WithAlpha(Rgb(0x00, 0x00, 0x00), 0x14));

        // Nav selection background follows the accent (unless the palette explicitly overrides it)
        if (!darkSrc.ContainsKey("Brush.NavItemChecked"))
            Put(dark, "Brush.NavItemChecked", WithAlpha(AccentDark, 0x1F));
        if (!lightSrc.ContainsKey("Brush.NavItemChecked"))
            Put(light, "Brush.NavItemChecked", WithAlpha(AccentLight, 0x1F));

        // Override the SystemAccentColor family -> native controls follow the custom accent
        WriteSystemAccent(dark, AccentDark);
        WriteSystemAccent(light, AccentLight);

        // Windows 高对比度主题下自定义配色会压过系统强制色，文字与背景可能失去对比，
        // 因此改用系统高对比度前景/背景色覆盖整套画刷（含派生色），而不是继续用自定义调色板。
        if (TryGetHighContrastColors(out var hcFg, out var hcBg, out var hcAccent))
            ApplyHighContrastOverrides(light, dark, hcFg, hcBg, hcAccent);

        ThemeChanged?.Invoke();
    }

    /// <summary>Read the system high-contrast palette; returns false when high contrast is off.</summary>
    private static bool TryGetHighContrastColors(out Color foreground, out Color background, out Color accent)
    {
        foreground = background = accent = default;
        try
        {
            var accessibility = new Windows.UI.ViewManagement.AccessibilitySettings();
            if (!accessibility.HighContrast)
                return false;
            var ui = new Windows.UI.ViewManagement.UISettings();
            foreground = ui.GetColorValue(Windows.UI.ViewManagement.UIColorType.Foreground);
            background = ui.GetColorValue(Windows.UI.ViewManagement.UIColorType.Background);
            accent = ui.GetColorValue(Windows.UI.ViewManagement.UIColorType.Accent);
            // 全透明说明读取失败，退回系统默认
            if (foreground.A == 0 || background.A == 0)
                return false;
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>Overwrite both theme dictionaries with system high-contrast colors, keeping every key present.</summary>
    private static void ApplyHighContrastOverrides(
        ResourceDictionary light, ResourceDictionary dark, Color fg, Color bg, Color accent)
    {
        var solidFg = WithAlpha(fg, 0xFF);
        var solidBg = WithAlpha(bg, 0xFF);
        var solidAccent = WithAlpha(accent, 0xFF);

        foreach (var dict in new[] { light, dark })
        {
            // 文本与描边：全部使用系统前景色，保证任意高对比度配色下都可读
            dict["Brush.Fg"] = MakeBrush(solidFg);
            dict["Brush.FgDim"] = MakeBrush(solidFg);
            dict["Brush.FgFaint"] = MakeBrush(solidFg);
            dict["Brush.Border"] = MakeBrush(solidFg);
            dict["Brush.BorderStrong"] = MakeBrush(solidFg);

            // 表面：全部使用系统背景色，避免半透明画刷叠出灰色
            foreach (var key in new[]
                     {
                         "Brush.PageBg", "Brush.PanelBg", "Brush.Card", "Brush.CardHover", "Brush.CardPress",
                         "Brush.CardGlass", "Brush.PanelGlass", "Brush.PageBgMica", "Brush.WindowTint",
                         "Brush.NavBg", "Brush.NavItemHover", "Brush.WallpaperScrim", "Brush.Overlay",
                         "Brush.SuccessSoft", "Brush.WarningSoft", "Brush.DangerSoft"
                     })
                dict[key] = MakeBrush(solidBg);

            // 状态色与强调色：高对比度下只保留前景色区分，不叠加自定义色相
            dict["Brush.Success"] = MakeBrush(solidFg);
            dict["Brush.Warning"] = MakeBrush(solidFg);
            dict["Brush.Danger"] = MakeBrush(solidFg);
            dict["Brush.NavItemChecked"] = MakeBrush(solidAccent);
            dict["Brush.Accent"] = MakeBrush(solidAccent);
            dict["Brush.AccentHover"] = MakeBrush(solidAccent);
            dict["Brush.AccentPress"] = MakeBrush(solidAccent);
            dict["Brush.AccentSoft"] = MakeBrush(solidBg);
            dict["Brush.AccentFg"] = MakeBrush(solidBg);
            dict["AccentBandStart"] = MakeBrush(WithAlpha(solidAccent, 0x00));
            dict["AccentBandEnd"] = MakeBrush(WithAlpha(solidAccent, 0x00));
            dict["Shadow.Hero"] = MakeBrush(WithAlpha(solidBg, 0x00));

            WriteSystemAccent(dict, solidAccent);
        }
    }

    private static void WriteSystemAccent(ResourceDictionary dict, Color accent)
    {
        dict["SystemAccentColor"] = accent;
        dict["SystemAccentColorLight1"] = Lighten(accent, 0.14);
        dict["SystemAccentColorLight2"] = Lighten(accent, 0.28);
        dict["SystemAccentColorLight3"] = Lighten(accent, 0.42);
        dict["SystemAccentColorDark1"] = Darken(accent, 0.10);
        dict["SystemAccentColorDark2"] = Darken(accent, 0.20);
        dict["SystemAccentColorDark3"] = Darken(accent, 0.30);
    }

    private static (ResourceDictionary Light, ResourceDictionary Dark) EnsureThemeDictionaries(Application app)
    {
        var themes = app.Resources.ThemeDictionaries;

        ResourceDictionary light;
        if (themes.ContainsKey("Light") && themes["Light"] is ResourceDictionary l)
        {
            light = l;
        }
        else
        {
            light = new ResourceDictionary();
            themes["Light"] = light;
        }

        ResourceDictionary dark;
        if (themes.ContainsKey("Default") && themes["Default"] is ResourceDictionary d)
        {
            dark = d;
        }
        else
        {
            dark = new ResourceDictionary();
            themes["Default"] = dark;
        }

        return (light, dark);
    }

    private static Dictionary<string, string> Merge(
        Dictionary<string, string> baseMap,
        Dictionary<string, string> status)
    {
        var merged = new Dictionary<string, string>(baseMap);
        foreach (var kv in status)
            merged[kv.Key] = kv.Value;
        return merged;
    }

    private static void Fill(ResourceDictionary dict, Dictionary<string, string> src)
    {
        foreach (var kv in src)
            dict[kv.Key] = MakeBrush(kv.Value);
    }

    /// <summary>
    /// Write the Fluent control tokens (button/input/list/navigation) into the theme dictionary.
    /// Native controls then inherit the same palette and corner language as the custom cards,
    /// which removes the mismatched default "grey box" look across every page.
    /// </summary>
    private static void ApplyControlTokens(ResourceDictionary dict, Dictionary<string, string> src, Color accent)
    {
        Color C(string key, string fallback = "#7A7A7A")
            => Parse(src.TryGetValue(key, out var value) ? value : fallback);

        var pageBg = C("Brush.PageBg", "#13191D");
        var panelBg = C("Brush.PanelBg", "#101519");
        var card = C("Brush.Card", "#1C252B");
        var cardHover = C("Brush.CardHover", "#243038");
        var cardPress = C("Brush.CardPress", "#1A2328");
        var border = C("Brush.Border", "#29323A");
        var borderStrong = C("Brush.BorderStrong", "#3A454F");
        var fg = C("Brush.Fg", "#E9EEF0");
        var fgDim = C("Brush.FgDim", "#9FB0B7");
        var fgFaint = C("Brush.FgFaint", "#6E7C84");
        var accentFg = C("Brush.AccentFg", "#0B0F12");

        var isDark = pageBg.R + pageBg.G + pageBg.B < 360;
        var accentHover = isDark ? Lighten(accent, 0.14) : Darken(accent, 0.10);
        var accentPress = isDark ? Darken(accent, 0.10) : Darken(accent, 0.20);
        var accentSoft = WithAlpha(accent, 0x2E);
        var accentSoftHover = WithAlpha(accent, 0x3D);
        var accentSoftPress = WithAlpha(accent, 0x4D);

        // Rounded corner language
        dict["ControlCornerRadius"] = new CornerRadius(8);
        dict["OverlayCornerRadius"] = new CornerRadius(12);

        // Buttons: quiet card surface with a hairline border (no more flat grey rectangles)
        dict["ButtonBackground"] = MakeBrush(card);
        dict["ButtonBackgroundPointerOver"] = MakeBrush(cardHover);
        dict["ButtonBackgroundPressed"] = MakeBrush(cardPress);
        dict["ButtonBackgroundDisabled"] = MakeBrush(panelBg);
        dict["ButtonBorderBrush"] = MakeBrush(border);
        dict["ButtonBorderBrushPointerOver"] = MakeBrush(borderStrong);
        dict["ButtonBorderBrushPressed"] = MakeBrush(borderStrong);
        dict["ButtonBorderBrushDisabled"] = MakeBrush(border);
        dict["ButtonForeground"] = MakeBrush(fg);
        dict["ButtonForegroundPointerOver"] = MakeBrush(fg);
        dict["ButtonForegroundPressed"] = MakeBrush(fg);
        dict["ButtonForegroundDisabled"] = MakeBrush(fgFaint);

        dict["AccentButtonBackground"] = MakeBrush(accent);
        dict["AccentButtonBackgroundPointerOver"] = MakeBrush(accentHover);
        dict["AccentButtonBackgroundPressed"] = MakeBrush(accentPress);
        dict["AccentButtonBackgroundDisabled"] = MakeBrush(WithAlpha(accent, 0x66));
        dict["AccentButtonForeground"] = MakeBrush(accentFg);
        dict["AccentButtonForegroundPointerOver"] = MakeBrush(accentFg);
        dict["AccentButtonForegroundPressed"] = MakeBrush(accentFg);
        dict["AccentButtonForegroundDisabled"] = MakeBrush(WithAlpha(accentFg, 0x99));

        // Inputs
        dict["TextControlBackground"] = MakeBrush(card);
        dict["TextControlBackgroundPointerOver"] = MakeBrush(cardHover);
        dict["TextControlBackgroundFocused"] = MakeBrush(card);
        dict["TextControlBackgroundDisabled"] = MakeBrush(panelBg);
        dict["TextControlBorderBrush"] = MakeBrush(border);
        dict["TextControlBorderBrushPointerOver"] = MakeBrush(borderStrong);
        dict["TextControlBorderBrushFocused"] = MakeBrush(accent);
        dict["TextControlBorderBrushDisabled"] = MakeBrush(border);
        dict["TextControlForeground"] = MakeBrush(fg);
        dict["TextControlForegroundPointerOver"] = MakeBrush(fg);
        dict["TextControlForegroundFocused"] = MakeBrush(fg);
        dict["TextControlForegroundDisabled"] = MakeBrush(fgFaint);
        dict["TextControlPlaceholderForeground"] = MakeBrush(fgFaint);
        dict["TextControlPlaceholderForegroundPointerOver"] = MakeBrush(fgDim);
        dict["TextControlPlaceholderForegroundFocused"] = MakeBrush(fgFaint);

        dict["ComboBoxBackground"] = MakeBrush(card);
        dict["ComboBoxBackgroundPointerOver"] = MakeBrush(cardHover);
        dict["ComboBoxBackgroundPressed"] = MakeBrush(cardPress);
        dict["ComboBoxBackgroundDisabled"] = MakeBrush(panelBg);
        dict["ComboBoxBorderBrush"] = MakeBrush(border);
        dict["ComboBoxBorderBrushPointerOver"] = MakeBrush(borderStrong);
        dict["ComboBoxBorderBrushPressed"] = MakeBrush(borderStrong);
        dict["ComboBoxBorderBrushDisabled"] = MakeBrush(border);
        dict["ComboBoxForeground"] = MakeBrush(fg);
        dict["ComboBoxForegroundPointerOver"] = MakeBrush(fg);
        dict["ComboBoxForegroundPressed"] = MakeBrush(fg);
        dict["ComboBoxForegroundDisabled"] = MakeBrush(fgFaint);
        dict["ComboBoxPlaceholderTextForeground"] = MakeBrush(fgFaint);

        // Lists
        dict["ListViewItemBackground"] = MakeBrush(Argb(0, 0, 0, 0));
        dict["ListViewItemBackgroundPointerOver"] = MakeBrush(cardHover);
        dict["ListViewItemBackgroundPressed"] = MakeBrush(cardPress);
        dict["ListViewItemBackgroundSelected"] = MakeBrush(accentSoft);
        dict["ListViewItemBackgroundSelectedPointerOver"] = MakeBrush(accentSoftHover);
        dict["ListViewItemBackgroundSelectedPressed"] = MakeBrush(accentSoftPress);
        dict["ListViewItemForeground"] = MakeBrush(fg);
        dict["ListViewItemForegroundSelected"] = MakeBrush(fg);
        dict["ListViewItemForegroundPointerOver"] = MakeBrush(fg);

        // Navigation pane: translucent so the applied theme stays visible behind the menu
        var navPane = MakeBrush(Argb(0, 0, 0, 0));
        dict["NavigationViewDefaultPaneBackground"] = navPane;
        dict["NavigationViewExpandedPaneBackground"] = navPane;
        dict["NavigationViewTopPaneBackground"] = navPane;
        dict["NavigationViewItemBackground"] = MakeBrush(Argb(0, 0, 0, 0));
        dict["NavigationViewItemBackgroundPointerOver"] = MakeBrush(WithAlpha(cardHover, 0xCC));
        dict["NavigationViewItemBackgroundPressed"] = MakeBrush(cardPress);
        dict["NavigationViewItemBackgroundSelected"] = MakeBrush(accentSoft);
        dict["NavigationViewItemBackgroundSelectedPointerOver"] = MakeBrush(accentSoftHover);
        dict["NavigationViewItemBackgroundSelectedPressed"] = MakeBrush(accentSoftPress);
        dict["NavigationViewItemForeground"] = MakeBrush(fgDim);
        dict["NavigationViewItemForegroundPointerOver"] = MakeBrush(fg);
        dict["NavigationViewItemForegroundPressed"] = MakeBrush(fg);
        dict["NavigationViewItemForegroundSelected"] = MakeBrush(accent);
        dict["NavigationViewItemForegroundSelectedPointerOver"] = MakeBrush(accent);
        dict["NavigationViewItemForegroundSelectedPressed"] = MakeBrush(accent);
        dict["NavigationViewItemBorderBrush"] = MakeBrush(Argb(0, 0, 0, 0));
        dict["NavigationViewItemCornerRadius"] = new CornerRadius(8);
        dict["NavigationSelectionIndicatorForeground"] = MakeBrush(accent);
        dict["NavigationViewSelectionIndicatorForeground"] = MakeBrush(accent);
    }

    private static void Put(ResourceDictionary dict, string key, Color color)
        => dict[key] = MakeBrush(color);

    private static SolidColorBrush MakeBrush(string hex) => new(Parse(hex));
    private static SolidColorBrush MakeBrush(Color color) => new(color);

    private static Color Parse(string hex)
    {
        var s = hex.TrimStart('#');
        byte R(byte i) => Convert.ToByte(s.Substring(i, 2), 16);
        return s.Length >= 8
            ? Argb(R(0), R(2), R(4), R(6))
            : Rgb(R(0), R(2), R(4));
    }

    /// <summary>Convert "#RRGGBB"/"#AARRGGBB" to a color (used for palette preview swatches).</summary>
    public static Color FromHex(string hex) => Parse(hex);

    private static Color Rgb(byte r, byte g, byte b) => new() { A = 255, R = r, G = g, B = b };

    private static Color Argb(byte a, byte r, byte g, byte b) => new() { A = a, R = r, G = g, B = b };

    private static Color WithAlpha(Color c, byte alpha) => Argb(alpha, c.R, c.G, c.B);

    private static Color Lighten(Color c, double amount)
        => Rgb(
            (byte)Math.Clamp(c.R + (255 - c.R) * amount, 0, 255),
            (byte)Math.Clamp(c.G + (255 - c.G) * amount, 0, 255),
            (byte)Math.Clamp(c.B + (255 - c.B) * amount, 0, 255));

    private static Color Darken(Color c, double amount)
        => Rgb(
            (byte)Math.Clamp(c.R * (1 - amount), 0, 255),
            (byte)Math.Clamp(c.G * (1 - amount), 0, 255),
            (byte)Math.Clamp(c.B * (1 - amount), 0, 255));

    /// <summary>可选的强调色（十六进制 "#RRGGBB"），供外观页配色选择。</summary>
    public static readonly string[] Accents =
    [
        "#FA8072", // 鲑鱼（默认）
        "#4FC3F7", // 天蓝
        "#81C784", // 薄荷绿
        "#FFB74D", // 琥珀
        "#BA68C8", // 紫罗兰
        "#FF8A65", // 珊瑚橙
        "#4DB6AC", // 青绿
        "#E57373", // 樱粉
    ];

    /// <summary>把强调色应用到运行时画刷并写入配置。主题切换不会重置它。</summary>
    public static void SelectAccent(SL.Core.Settings.AppConfig cfg, string hex)
    {
        if (string.IsNullOrWhiteSpace(hex))
            return;
        _accentOverride = hex;
        ApplyTokens();
        cfg.AccentColor = hex;
    }

}
