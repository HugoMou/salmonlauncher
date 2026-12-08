// SalmonLauncher (SL) — a Minecraft Java edition launcher
// Copyright (C) 2026 Hugo Mou
//
// This program is free software: you can redistribute it and/or modify it under
// the terms of the GNU General Public License as published by the Free Software
// Foundation, either version 3 of the License, or (at your option) any later version.
//
// This program is distributed in the hope that it will be useful, but WITHOUT
// ANY WARRANTY; without even the implied warranty of MERCHANTABILITY or FITNESS
// FOR A PARTICULAR PURPOSE. See the GNU General Public License for more details.
//
// You should have received a copy of the GNU General Public License along with
// this program. If not, see <https://www.gnu.org/licenses/>.
//
// SPDX-License-Identifier: GPL-3.0-or-later
namespace SL.Shared.Localization;

/// <summary>Selectable language.</summary>
public sealed record LanguageOption(string Code, string Name);

/// <summary>
/// Lightweight localization layer shared by the Windows (WinUI) and Android (MAUI) shells:
/// - Follows the system language by default (auto), but can be pinned to a specific language in settings;
/// - Maps using the Simplified Chinese source text as the key, so no resource key is needed per control;
/// - The platform shell supplies the system language list and applies translations to its own tree.
/// </summary>
public static partial class Loc
{
    public const string AutoCode = "auto";
    public const string SourceLang = "zh-Hans";

    public static IReadOnlyList<LanguageOption> Languages { get; } =
    [
        new(AutoCode, "跟随系统"),
        new("zh-Hans", "简体中文"),
        new("zh-Hant", "繁體中文"),
        new("en", "English"),
        new("ja", "日本語"),
    ];

    /// <summary>Language setting (auto or a concrete language).</summary>
    public static string Setting { get; private set; } = AutoCode;

    /// <summary>The language actually in effect.</summary>
    public static string Current { get; private set; } = SourceLang;

    private static Action? _changed;

    /// <summary>Language change notification (the platform shell applies it to its own tree).</summary>
    public static event Action? Changed
    {
        add => _changed += value;
        remove => _changed -= value;
    }

    /// <summary>Raise the change notification (called by the platform shell after updating its tree).</summary>
    public static void NotifyChanged() => _changed?.Invoke();

    public static string DisplayName(string code)
        => Languages.FirstOrDefault(l => l.Code == code)?.Name ?? code;

    /// <summary>
    /// Initialize (called once at startup). systemLanguages is the platform's ordered
    /// preferred-language list (Windows: GlobalizationPreferences; Android: locale list);
    /// null or empty means "cannot detect", which falls back to English.
    /// </summary>
    public static void Initialize(string? setting, IEnumerable<string?>? systemLanguages = null)
    {
        Setting = NormalizeSetting(setting);
        Current = Resolve(Setting, systemLanguages);
    }

    private static string NormalizeSetting(string? setting)
        => string.IsNullOrWhiteSpace(setting) ? AutoCode
            : Languages.Any(l => l.Code == setting) ? setting!
            : AutoCode;

    /// <summary>Resolve the setting into the effective language.</summary>
    public static string Resolve(string? setting, IEnumerable<string?>? systemLanguages = null)
    {
        var code = NormalizeSetting(setting);
        return code == AutoCode ? DetectSystem(systemLanguages) : code;
    }

    /// <summary>System preferred languages -> supported language; falls back to English when unsupported.</summary>
    private static string DetectSystem(IEnumerable<string?>? languages)
    {
        try
        {
            foreach (var lang in languages ?? Array.Empty<string?>())
            {
                var mapped = MapTag(lang);
                if (mapped is not null)
                    return mapped;
            }

            return "en";
        }
        catch
        {
            return SourceLang;
        }
    }

    private static string? MapTag(string? tag, bool allowGeneric = false)
    {
        if (string.IsNullOrWhiteSpace(tag))
            return null;
        var t = tag.Replace('_', '-').ToLowerInvariant();

        if (t.StartsWith("zh"))
        {
            if (t.Contains("hant") || t.Contains("tw") || t.Contains("hk") || t.Contains("mo"))
                return "zh-Hant";
            if (t.Contains("hans") || t.Contains("cn") || t.Contains("sg") || t.Contains("my"))
                return "zh-Hans";
            return allowGeneric ? "zh-Hans" : null;
        }
        if (t.StartsWith("ja"))
            return "ja";
        if (t.StartsWith("en"))
            return "en";
        return null;
    }

    private static Dictionary<string, string>? MapOf(string lang) => lang switch
    {
        "en" => En,
        "ja" => Ja,
        _ => null,
    };

    /// <summary>Exposed for platform shells that walk their own tree (reverse lookup of translated text).</summary>
    public static Dictionary<string, string>? MapOfPublic(string lang) => MapOf(lang);

    /// <summary>Translate a Simplified Chinese source string (returns it unchanged if absent from the dictionary).</summary>
    public static string T(string source)
    {
        if (Current == SourceLang || string.IsNullOrEmpty(source))
            return source;
        if (Current == "zh-Hant")
            return ToHant(source);
        var map = MapOf(Current);
        return map is not null && map.TryGetValue(source, out var text) ? text : source;
    }

    // ---------------------------------------------------------------- Counting units

    /// <summary>
    /// Formats a count with its unit, using the singular form when the count is exactly 1
    /// (English says "1 variant", not "1 variants"; Chinese/Japanese keep the same word).
    /// </summary>
    public static string Count(int count, string unit)
    {
        if (count == 1)
        {
            var singular = T("1 " + unit);
            if (!string.Equals(singular, "1 " + unit, StringComparison.Ordinal))
                return singular;
        }

        return count + " " + T(unit);
    }

    /// <summary>Whether the current language's text is translated (for self-checks).</summary>
    public static int TranslatedCount => Current switch
    {
        "en" => En.Count,
        "ja" => Ja.Count,
        _ => 0,
    };
}
