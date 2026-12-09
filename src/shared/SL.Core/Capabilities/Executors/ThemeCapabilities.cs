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
using SL.Core.Settings;

namespace SL.Core.Capabilities.Executors;

/// <summary>
/// 主题域执行器：只有黑白两种主题（浅色 / 深色 / 跟随系统，默认跟随系统）、Mica 背景与还原默认。
///
/// 设置改动的落地规则：先校验参数，dry-run 只给计划；真正写入必须走界面层挂载的
/// 设置服务（见 <see cref="SettingsBridge"/>），没有挂载就返回 UI_REQUIRED。
/// </summary>
public sealed class ThemeCapabilities : IExecutor
{
    private static readonly string[] Modes = { "light", "dark", "system" };

    /// <inheritdoc />
    public string Group => "theme";

    /// <inheritdoc />
    public IEnumerable<CapabilityDescriptor> Describe()
    {
        yield return new CapabilityDescriptor(
            "theme.setMode",
            Group,
            "切换黑白主题",
            "浅色(白) / 深色(黑) / 跟随系统三选一，默认跟随系统。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Choice("mode", Modes, "system", "主题模式"),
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
            "theme.reset",
            Group,
            "还原默认主题",
            "把主题模式与 Mica 背景恢复为默认值（跟随系统、Mica 开启）。",
            CapabilityRisk.Destructive,
            Array.Empty<CapabilityParam>());

        yield return new CapabilityDescriptor(
            "theme.setWallpaper",
            Group,
            "切换背景壁纸",
            "背景壁纸：none（无背景）或内置壁纸 id；custom + customPath 使用自定义图片。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Choice("wallpaper", WallpaperChoices(), "none", "背景壁纸"),
                CapabilityParam.Text("customPath", false, "自定义壁纸路径（wallpaper=custom 时使用）"),
            });
    }

    private static string[] WallpaperChoices() => new[]
    {
        "none", "salmon-dusk", "deep-space", "aurora", "forest", "ocean", "sunset", "custom",
    };

    /// <inheritdoc />
    public Task<CapabilityResult> ExecuteAsync(CapabilityContext context)
    {
        return Task.FromResult(context.CapabilityId.ToLowerInvariant() switch
        {
            "theme.setmode" => SetMode(context),
            "theme.setmica" => SetMica(context),
            "theme.reset" => Reset(context),
            "theme.setwallpaper" => SetWallpaper(context),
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
        return SettingsBridge.Apply("切换黑白主题为 " + mode, cfg => cfg.Theme = pref, context.DryRun);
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
                cfg.WallpaperId = "none";
                cfg.CustomWallpaperPath = "";
            },
            context.DryRun);
    }

    private static CapabilityResult SetWallpaper(CapabilityContext context)
    {
        var wallpaper = context.Get("wallpaper", "none").Trim().ToLowerInvariant();
        var customPath = (context.Get("customPath", "") ?? "").Trim();
        if (wallpaper == "custom")
        {
            if (customPath.Length == 0)
                return CapabilityResult.Fail("CAP_MISSING_ARG", "wallpaper=custom 时需要 customPath 参数");
            wallpaper = "custom";
        }
        else if (!WallpaperChoices().Contains(wallpaper))
        {
            return SettingsGuard.BadArg("wallpaper", wallpaper, WallpaperChoices());
        }

        return SettingsBridge.Apply(
            "切换背景壁纸为 " + wallpaper,
            cfg =>
            {
                cfg.WallpaperId = wallpaper;
                cfg.CustomWallpaperPath = wallpaper == "custom" ? customPath : "";
            },
            context.DryRun);
    }

    // ---------------------------------------------------------------- 小工具

    private static ThemePref ToPref(string mode) => mode switch
    {
        "light" => ThemePref.Light,
        "system" => ThemePref.FollowSystem,
        _ => ThemePref.Dark,
    };
}
