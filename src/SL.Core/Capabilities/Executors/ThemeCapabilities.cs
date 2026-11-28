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
            "theme.setmode" => SetMode(context),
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
                cfg.UseMicaBackdrop = SettingsDefaults.UseMicaBackdrop;
            },
            context.DryRun);
    }

    // ---------------------------------------------------------------- 仅界面层可落地（AppConfig 无对应字段）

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

        bool mica;

        try
        {
            using var parsed = JsonDocument.Parse(File.ReadAllText(full));
            var root = parsed.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                return CapabilityResult.Fail("THEME_BAD_FILE", "主题文件格式不对：需要一个 JSON 对象");

            modeRaw = ReadText(root, "mode", "");
            mica = ReadBool(root, "mica", SettingsDefaults.UseMicaBackdrop);

            if (modeRaw.Length == 0)
                return CapabilityResult.Fail("THEME_BAD_FILE", "主题文件里没有 mode 字段");
        }
        catch (Exception ex)
        {
            return CapabilityResult.Fail("THEME_BAD_FILE", "主题文件解析失败：" + ex.Message);
        }

        var mode = modeRaw.Length == 0 ? "system" : modeRaw.Trim().ToLowerInvariant();
        if (!SettingsGuard.InOptions(mode, Modes))
            return SettingsGuard.BadArg("mode", mode, Modes);

        var pref = ToPref(mode);

        return SettingsBridge.Apply(
            "从 " + Path.GetFileName(full) + " 导入主题",
            cfg =>
            {
                cfg.Theme = pref;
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
                current.UseMicaBackdrop,
                exportedAt);
        }

        var stored = new AppSettingsStore(Runtime.SettingsFile).Load();
        return new ThemeDocument(
            "theme-v1",
            string.IsNullOrWhiteSpace(stored.ThemeMode) ? "system" : stored.ThemeMode,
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

/// <summary>主题导出文件的结构（导入时只认 mode / mica）。</summary>
internal sealed record ThemeDocument(
    string Format,
    string Mode,
    bool Mica,
    string ExportedAt);
