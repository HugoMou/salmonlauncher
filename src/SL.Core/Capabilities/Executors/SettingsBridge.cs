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
using SL.Core.Logging;
using SL.Core.Settings;

namespace SL.Core.Capabilities.Executors;

/// <summary>
/// 设置访问桥。
///
/// 现状（已核对 <see cref="SettingsService"/>）：设置实例没有静态入口，真正的
/// <see cref="ISettingsService"/> 由 SL.App 的组合根 AppServices 持有并订阅 Changed。
/// 因此在 SL.Core 内部 new 一个 SettingsService 是错的：那会得到第二份内存实例，
/// 用旧快照覆盖用户刚改过的配置，而且界面层收不到变更通知。
///
/// 所以这里只留一个可选挂载点：界面层启动时把真正的设置服务交给 <see cref="Host"/>，
/// 能力执行器就能像界面一样通过 Update 落盘并触发 Changed；没有挂载时，
/// 所有需要改设置的能力一律返回 UI_REQUIRED，由界面层自己执行。
/// </summary>
public static class SettingsBridge
{
    private static ISettingsService? _host;

    /// <summary>界面层挂载的设置服务；未挂载时为 null。</summary>
    public static ISettingsService? Host
    {
        get => _host;
        set => _host = value;
    }

    /// <summary>是否已挂载设置服务。</summary>
    public static bool IsAttached => _host is not null;

    /// <summary>
    /// 统一的设置写入：dry-run 只返回计划；未挂载设置服务返回 UI_REQUIRED；
    /// 已挂载时通过 Update 落盘并触发界面层刷新。
    /// </summary>
    internal static CapabilityResult Apply(string action, Action<AppConfig> mutate, bool dryRun)
    {
        if (dryRun)
            return CapabilityResult.Planned("将" + action);

        var host = _host;
        if (host is null)
        {
            AppLog.Info("Settings", "未挂载设置服务，交给界面层执行：" + action);
            return CapabilityResult.Fail(SettingsGuard.UiRequiredCode, SettingsGuard.UiRequiredMessage);
        }

        try
        {
            host.Update(mutate);
            AppLog.Info("Settings", "已" + action);
            return CapabilityResult.Success("已" + action);
        }
        catch (Exception ex)
        {
            AppLog.Error("Settings", ex);
            return CapabilityResult.Fail("SET_APPLY_FAILED", "设置写入失败：" + ex.Message);
        }
    }
}

/// <summary>执行器共用的参数校验与统一失败结果。</summary>
internal static class SettingsGuard
{
    /// <summary>设置只能在界面层落地时的结果码。</summary>
    internal const string UiRequiredCode = "UI_REQUIRED";

    /// <summary>设置只能在界面层落地时的提示。</summary>
    internal const string UiRequiredMessage = "该功能需在界面层执行";

    /// <summary>取值是否落在候选项内（忽略大小写）。</summary>
    internal static bool InOptions(string value, IReadOnlyList<string> options)
    {
        foreach (var option in options)
        {
            if (string.Equals(option, value, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }

    /// <summary>把用户输入折回候选项的规范写法（例如 zh-hans → zh-Hans）。</summary>
    internal static string Canonical(string value, IReadOnlyList<string> options)
    {
        foreach (var option in options)
        {
            if (string.Equals(option, value, StringComparison.OrdinalIgnoreCase))
                return option;
        }

        return value;
    }

    /// <summary>参数取值非法。</summary>
    internal static CapabilityResult BadArg(string name, string value, IReadOnlyList<string> options)
        => CapabilityResult.Fail("CAP_BAD_ARG",
            "参数 " + name + " 的取值 " + value + " 不可用，可选：" + string.Join(" / ", options));

    /// <summary>该功能只能由界面层执行。</summary>
    internal static CapabilityResult UiRequired()
        => CapabilityResult.Fail(UiRequiredCode, UiRequiredMessage);

    /// <summary>dry-run 下返回计划结果，正式执行返回 null（交给调用方继续）。</summary>
    internal static CapabilityResult? PlanOrNull(bool dryRun, string action)
        => dryRun ? CapabilityResult.Planned("将" + action) : null;
}

/// <summary>AppConfig 的业务层默认值，供 theme.reset / set.resetAll 复原。</summary>
internal static class SettingsDefaults
{
    /// <summary>默认明暗模式（跟随系统）。</summary>
    internal const ThemePref Theme = ThemePref.FollowSystem;

    /// <summary>默认配色方案。</summary>
    internal const string Palette = "salmon";

    /// <summary>默认强调色。</summary>
    internal const string Accent = "coral";

    /// <summary>默认界面语言（跟随系统）。</summary>
    internal const string Language = "auto";

    /// <summary>默认游戏内存（MB）。</summary>
    internal const int MemoryMb = 4096;

    /// <summary>默认下载并发。</summary>
    internal const int TransferConcurrency = 6;

    /// <summary>默认使用 Modrinth 国内镜像。</summary>
    internal const bool ModrinthMirror = true;

    /// <summary>默认在启动时检查更新。</summary>
    internal const bool CheckLauncherUpdateOnStart = true;

    /// <summary>默认启用 Mica 背景。</summary>
    internal const bool UseMicaBackdrop = true;

    /// <summary>默认启用卡片/页面过渡动效。</summary>
    internal const bool CardAnimation = true;
}
