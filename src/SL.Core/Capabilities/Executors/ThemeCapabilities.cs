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
using System.IO;
using System.Text.Encodings.Web;
using System.Text.Json;
using SL.Core.Boot;
using SL.Core.Logging;
using SL.Core.Settings;
using SL.Data.Settings;

namespace SL.Core.Capabilities.Executors;

/// <summary>
/// 外观域执行器：配色、强调色、明暗模式、壁纸、密度、圆角、字体、Mica、动效、主题导入导出。
///
/// 设置改动的落地规则：先校验参数，dry-run 只给计划；真正写入必须走界面层挂载的
/// 设置服务（见 <see cref="SettingsBridge"/>），没有挂载就返回 UI_REQUIRED，
/// 并且只在 SL.Core 内部做无副作用的活（导出只读设置文件、导入只校验文件）。
/// </summary>
public sealed class ThemeCapabilities : IExecutor
{
    private static readonly string[] Palettes = { "ocean", "forest", "sunset", "mono", "candy", "slate" };
    private static readonly string[] Accents = { "blue", "teal", "green", "orange", "pink", "purple" };
    private static readonly string[] Modes = { "light", "dark", "system" };
    private static readonly string[] Densities = { "compact", "standard", "comfortable" };
    private static readonly string[] Corners = { "0", "4", "8", "12", "16" };
    private static readonly string[] Fonts = { "default", "system", "sans" };
    private static readonly string[] Formats = { "json" };

    /// <inheritdoc />
    public string Group => "theme";

    /// <inheritdoc />
    public IEnumerable<CapabilityDescriptor> Describe()
    {
        yield return new CapabilityDescriptor(
            "theme.setPalette",
            Group,
            "切换配色方案",
            "把界面配色切换为指定方案。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Choice("palette", Palettes, "ocean", "配色方案"),
            });

        yield return new CapabilityDescriptor(
            "theme.setAccent",
            Group,
            "切换强调色",
            "单独替换按钮与选中态使用的强调色。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Choice("accent", Accents, "blue", "强调色"),
            });

        yield return new CapabilityDescriptor(
            "theme.setMode",
            Group,
            "切换明暗模式",
            "浅色 / 深色 / 跟随系统三选一。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Choice("mode", Modes, "system", "明暗模式"),
            });

        yield return new CapabilityDescriptor(
            "theme.setWallpaper",
            Group,
            "设置壁纸",
            "用指定图片作为窗口壁纸（由界面层持有并刷新背景）。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("path", true, "壁纸图片路径"),
            });

        yield return new CapabilityDescriptor(
            "theme.clearWallpaper",
            Group,
            "清除壁纸",
            "移除当前壁纸，恢复纯色 / Mica 背景。",
            CapabilityRisk.Safe,
            Array.Empty<CapabilityParam>());

        yield return new CapabilityDescriptor(
            "theme.setDensity",
            Group,
            "设置界面密度",
            "调整卡片与列表的疏密程度。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Choice("density", Densities, "standard", "界面密度"),
            });

        yield return new CapabilityDescriptor(
            "theme.setCorner",
            Group,
            "设置圆角",
            "统一卡片与控件圆角半径（像素）。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Choice("corner", Corners, "8", "圆角半径（像素）"),
            });

        yield return new CapabilityDescriptor(
            "theme.setFont",
            Group,
            "设置界面字体",
            "切换界面字体族（默认 / 系统 / 无衬线）。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Choice("font", Fonts, "default", "字体族"),
            });

        yield return new CapabilityDescriptor(
            "theme.setMica",
            Group,
            "开关 Mica 背景",
            "Windows 11 上是否使用 Mica 云母背景。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Bool("on", true, "启用 Mica 背景"),
            });

        yield return new CapabilityDescriptor(
            "theme.setAnimation",
            Group,
            "开关界面动效",
            "卡片与页面过渡动效开关；该字段由界面层即时应用。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Bool("on", true, "启用界面动效"),
            });

        yield return new CapabilityDescriptor(
            "theme.exportTheme",
            Group,
            "导出主题",
            "把当前主题（明暗 / 配色 / 强调色 / Mica）导出为 JSON，写到 config/theme-export.json。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Choice("format", Formats, "json", "导出格式"),
            });

        yield return new CapabilityDescriptor(
            "theme.importTheme",
            Group,
            "导入主题",
            "从 JSON 主题文件恢复明暗 / 配色 / 强调色 / Mica。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("path", true, "主题文件路径"),
            });

        yield return new CapabilityDescriptor(
            "theme.reset",
            Group,
            "还原默认主题",
            "把明暗模式、配色、强调色与 Mica 恢复为默认值。",
            CapabilityRisk.Destructive,
            Array.Empty<CapabilityParam>());
    }

    /// <inheritdoc />
    public Task<CapabilityResult> ExecuteAsync(CapabilityContext context)
    {
        return Task.FromResult(context.CapabilityId.ToLowerInvariant() switch
        {
            "theme.setpalette" => SetPalette(context),
            "theme.setaccent" => SetAccent(context),
            "theme.setmode" => SetMode(context),
            "theme.setwallpaper" => SetWallpaper(context),
            "theme.clearwallpaper" => ClearWallpaper(context),
            "theme.setdensity" => SetDensity(context),
            "theme.setcorner" => SetCorner(context),
            "theme.setfont" => SetFont(context),
            "theme.setmica" => SetMica(context),
            "theme.setanimation" => SetAnimation(context),
            "theme.exporttheme" => ExportTheme(context),
            "theme.importtheme" => ImportTheme(context),
            "theme.reset" => Reset(context),
            _ => CapabilityResult.Fail("CAP_UNSUPPORTED", "未实现：" + context.CapabilityId),
        });
    }

    // ---------------------------------------------------------------- 设置类（可经界面层挂载的服务落盘）

    private static CapabilityResult SetPalette(CapabilityContext context)
    {
        var palette = context.Get("palette", "ocean").Trim().ToLowerInvariant();
        if (!SettingsGuard.InOptions(palette, Palettes))
            return SettingsGuard.BadArg("palette", palette, Palettes);

        return SettingsBridge.Apply("切换配色为 " + palette, cfg => cfg.Palette = palette, context.DryRun);
    }

    private static CapabilityResult SetAccent(CapabilityContext context)
    {
        var accent = context.Get("accent", "blue").Trim().ToLowerInvariant();
        if (!SettingsGuard.InOptions(accent, Accents))
            return SettingsGuard.BadArg("accent", accent, Accents);

        return SettingsBridge.Apply("切换强调色为 " + accent, cfg => cfg.Accent = accent, context.DryRun);
    }

    private static CapabilityResult SetMode(CapabilityContext context)
    {
        var mode = context.Get("mode", "system").Trim().ToLowerInvariant();
        if (!SettingsGuard.InOptions(mode, Modes))
            return SettingsGuard.BadArg("mode", mode, Modes);

        var pref = ToPref(mode);
        return SettingsBridge.Apply("切换明暗模式为 " + mode, cfg => cfg.Theme = pref, context.DryRun);
    }

    private static CapabilityResult SetMica(CapabilityContext context)
    {
        var on = context.GetBool("on", true);
        return SettingsBridge.Apply(
            on ? "开启 Mica 背景" : "关闭 Mica 背景",
            cfg => cfg.UseMicaBackdrop = on,
            context.DryRun);
    }

    private static CapabilityResult Reset(CapabilityContext context)
    {
        return SettingsBridge.Apply(
            "把主题恢复为默认",
            cfg =>
            {
                cfg.Theme = SettingsDefaults.Theme;
                cfg.Palette = SettingsDefaults.Palette;
                cfg.Accent = SettingsDefaults.Accent;
                cfg.UseMicaBackdrop = SettingsDefaults.UseMicaBackdrop;
            },
            context.DryRun);
    }

    // ---------------------------------------------------------------- 仅界面层可落地（AppConfig 无对应字段）

    private static CapabilityResult SetWallpaper(CapabilityContext context)
    {
        var raw = context.Get("path").Trim();
        if (raw.Length == 0)
            return CapabilityResult.Fail("THEME_NO_PATH", "缺少壁纸文件路径");

        string full;
        try
        {
            full = Path.GetFullPath(raw);
        }
        catch (Exception ex)
        {
            return CapabilityResult.Fail("THEME_BAD_PATH", "壁纸路径不可用：" + ex.Message);
        }

        if (!File.Exists(full))
            return CapabilityResult.Fail("THEME_NO_FILE", "壁纸文件不存在：" + full);

        if (context.DryRun)
            return CapabilityResult.Planned("将把壁纸设置为 " + full);

        // AppConfig 没有壁纸字段：壁纸由界面层 ThemeManager.BackgroundImage 持有并刷新窗口背景
        return SettingsGuard.UiRequired();
    }

    private static CapabilityResult ClearWallpaper(CapabilityContext context)
    {
        var planned = SettingsGuard.PlanOrNull(context.DryRun, "清除当前壁纸");
        return planned ?? SettingsGuard.UiRequired();
    }

    private static CapabilityResult SetDensity(CapabilityContext context)
    {
        var density = context.Get("density", "standard").Trim().ToLowerInvariant();
        if (!SettingsGuard.InOptions(density, Densities))
            return SettingsGuard.BadArg("density", density, Densities);

        var planned = SettingsGuard.PlanOrNull(context.DryRun, "把界面密度调整为 " + density);
        return planned ?? SettingsGuard.UiRequired();
    }

    private static CapabilityResult SetCorner(CapabilityContext context)
    {
        var corner = context.Get("corner", "8").Trim();
        if (!SettingsGuard.InOptions(corner, Corners))
            return SettingsGuard.BadArg("corner", corner, Corners);

        var planned = SettingsGuard.PlanOrNull(context.DryRun, "把圆角半径调整为 " + corner + " 像素");
        return planned ?? SettingsGuard.UiRequired();
    }

    private static CapabilityResult SetFont(CapabilityContext context)
    {
        var font = context.Get("font", "default").Trim().ToLowerInvariant();
        if (!SettingsGuard.InOptions(font, Fonts))
            return SettingsGuard.BadArg("font", font, Fonts);

        var planned = SettingsGuard.PlanOrNull(context.DryRun, "把界面字体切换为 " + font);
        return planned ?? SettingsGuard.UiRequired();
    }

    private static CapabilityResult SetAnimation(CapabilityContext context)
    {
        var on = context.GetBool("on", true);

        // AppConfig.EnableCardAnimation 没有进 SettingsService 的落盘映射与变更比较：
        // 从 Core 写入既不会持久化也不会触发 Changed，只能在界面层即时应用
        var planned = SettingsGuard.PlanOrNull(context.DryRun, on ? "开启界面动效" : "关闭界面动效");
        return planned ?? SettingsGuard.UiRequired();
    }

    // ---------------------------------------------------------------- 导入导出（导出只读，导入需界面层落地）

    private static CapabilityResult ExportTheme(CapabilityContext context)
    {
        var format = context.Get("format", "json").Trim().ToLowerInvariant();
        if (!SettingsGuard.InOptions(format, Formats))
            return SettingsGuard.BadArg("format", format, Formats);

        var target = Path.Combine(Runtime.Root, "config", "theme-export.json");

        if (context.DryRun)
            return CapabilityResult.Planned("将把当前主题导出到 " + target);

        try
        {
            var directory = Path.GetDirectoryName(target);
            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);

            var document = ReadCurrentTheme();
            var temp = target + ".tmp";

            // 先写临时文件再整体替换，避免中途失败留下半个主题文件（与设置存储同样的原子写法）；
            // 手写 Utf8JsonWriter 而不是反射序列化：导出不依赖 AOT/裁剪环境下的反射开关
            using (var stream = File.Create(temp))
            using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions
                   {
                       Indented = true,
                       Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
                   }))
            {
                writer.WriteStartObject();
                writer.WriteString("format", document.Format);
                writer.WriteString("mode", document.Mode);
                writer.WriteString("palette", document.Palette);
                writer.WriteString("accent", document.Accent);
                writer.WriteBoolean("mica", document.Mica);
                writer.WriteString("exportedAt", document.ExportedAt);
                writer.WriteEndObject();
            }

            File.Move(temp, target, overwrite: true);

            AppLog.Info("Settings", "已导出主题到 " + target);
            return CapabilityResult.Success("已导出主题到 " + target, new[] { target });
        }
        catch (Exception ex)
        {
            AppLog.Error("Settings", ex);
            return CapabilityResult.Fail("THEME_EXPORT_FAILED", "导出主题失败：" + ex.Message);
        }
    }

    private static CapabilityResult ImportTheme(CapabilityContext context)
    {
        var raw = context.Get("path").Trim();
        if (raw.Length == 0)
            return CapabilityResult.Fail("THEME_NO_PATH", "缺少主题文件路径");

        string full;
        try
        {
            full = Path.GetFullPath(raw);
        }
        catch (Exception ex)
        {
            return CapabilityResult.Fail("THEME_BAD_PATH", "主题文件路径不可用：" + ex.Message);
        }

        if (!File.Exists(full))
            return CapabilityResult.Fail("THEME_NO_FILE", "主题文件不存在：" + full);

        string modeRaw;
        string paletteRaw;
        string accentRaw;
        bool mica;

        try
        {
            using var parsed = JsonDocument.Parse(File.ReadAllText(full));
            var root = parsed.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                return CapabilityResult.Fail("THEME_BAD_FILE", "主题文件格式不对：需要一个 JSON 对象");

            modeRaw = ReadText(root, "mode", "");
            paletteRaw = ReadText(root, "palette", "");
            accentRaw = ReadText(root, "accent", "");
            mica = ReadBool(root, "mica", SettingsDefaults.UseMicaBackdrop);

            if (modeRaw.Length == 0 && paletteRaw.Length == 0 && accentRaw.Length == 0)
                return CapabilityResult.Fail("THEME_BAD_FILE", "主题文件里没有 mode / palette / accent 字段");
        }
        catch (Exception ex)
        {
            return CapabilityResult.Fail("THEME_BAD_FILE", "主题文件解析失败：" + ex.Message);
        }

        var mode = modeRaw.Length == 0 ? "system" : modeRaw.Trim().ToLowerInvariant();
        if (!SettingsGuard.InOptions(mode, Modes))
            return SettingsGuard.BadArg("mode", mode, Modes);

        // 配色与强调色按 Id 透传：界面层 ThemeManager 对未知 Id 会回落到默认方案，
        // 所以这里只要求非空，允许导入界面层自带但在能力清单里没出现的方案
        var palette = paletteRaw.Trim();
        if (palette.Length == 0)
            palette = SettingsDefaults.Palette;

        var accent = accentRaw.Trim();
        if (accent.Length == 0)
            accent = SettingsDefaults.Accent;

        var pref = ToPref(mode);

        return SettingsBridge.Apply(
            "从 " + Path.GetFileName(full) + " 导入主题",
            cfg =>
            {
                cfg.Theme = pref;
                cfg.Palette = palette;
                cfg.Accent = accent;
                cfg.UseMicaBackdrop = mica;
            },
            context.DryRun);
    }

    /// <summary>读出当前主题：优先用界面层挂载的设置服务，否则只读落盘的设置文件。</summary>
    private static ThemeDocument ReadCurrentTheme()
    {
        var exportedAt = DateTimeOffset.Now.ToString("O", CultureInfo.InvariantCulture);

        if (SettingsBridge.Host is { } host)
        {
            var current = host.Current;
            return new ThemeDocument(
                "theme-v1",
                ToMode(current.Theme),
                current.Palette,
                current.Accent,
                current.UseMicaBackdrop,
                exportedAt);
        }

        var stored = new AppSettingsStore(Runtime.SettingsFile).Load();
        return new ThemeDocument(
            "theme-v1",
            string.IsNullOrWhiteSpace(stored.ThemeMode) ? "system" : stored.ThemeMode,
            string.IsNullOrWhiteSpace(stored.ThemePalette) ? SettingsDefaults.Palette : stored.ThemePalette,
            string.IsNullOrWhiteSpace(stored.AccentColor) ? SettingsDefaults.Accent : stored.AccentColor,
            stored.UseMicaBackdrop,
            exportedAt);
    }

    // ---------------------------------------------------------------- 小工具

    private static string ReadText(JsonElement root, string name, string fallback)
    {
        foreach (var property in root.EnumerateObject())
        {
            if (!property.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
                continue;

            return property.Value.ValueKind == JsonValueKind.String
                ? property.Value.GetString() ?? fallback
                : fallback;
        }

        return fallback;
    }

    private static bool ReadBool(JsonElement root, string name, bool fallback)
    {
        foreach (var property in root.EnumerateObject())
        {
            if (!property.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
                continue;

            return property.Value.ValueKind switch
            {
                JsonValueKind.True => true,
                JsonValueKind.False => false,
                _ => fallback,
            };
        }

        return fallback;
    }

    private static ThemePref ToPref(string mode) => mode switch
    {
        "light" => ThemePref.Light,
        "system" => ThemePref.FollowSystem,
        _ => ThemePref.Dark,
    };

    private static string ToMode(ThemePref pref) => pref switch
    {
        ThemePref.Light => "light",
        ThemePref.FollowSystem => "system",
        _ => "dark",
    };
}

/// <summary>主题导出文件的结构（导入时只认 mode / palette / accent / mica）。</summary>
internal sealed record ThemeDocument(
    string Format,
    string Mode,
    string Palette,
    string Accent,
    bool Mica,
    string ExportedAt);
