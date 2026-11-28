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
using System.Diagnostics;
using System.Globalization;
using SL.Core.Boot;
using SL.Core.Logging;
using SL.Core.Settings;

namespace SL.Core.Capabilities.Executors;

/// <summary>
/// 设置域执行器：语言、镜像、启动更新检查、通知、默认内存、数据目录、整体重置。
///
/// 落地规则与外观域一致：先校验参数，dry-run 只给计划；改设置必须经界面层挂载的
/// <see cref="SettingsBridge"/>，没挂载就返回 UI_REQUIRED；不碰设置的动作
/// （打开数据目录）在 SL.Core 内直接完成。
/// </summary>
public sealed class SettingsCapabilities : IExecutor
{
    private static readonly string[] Languages = { "zh-Hans", "zh-Hant", "en", "ja" };
    private static readonly string[] MemoryOptions = { "2048", "4096", "8192" };

    /// <inheritdoc />
    public string Group => "settings";

    /// <inheritdoc />
    public IEnumerable<CapabilityDescriptor> Describe()
    {
        yield return new CapabilityDescriptor(
            "set.language",
            Group,
            "切换界面语言",
            "强制指定界面语言（默认跟随系统）。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Choice("lang", Languages, "zh-Hans", "界面语言"),
            });

        yield return new CapabilityDescriptor(
            "set.mirror",
            Group,
            "开关 Modrinth 镜像",
            "资源搜索与文件下载是否走国内镜像。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Bool("on", true, "启用国内镜像"),
            });

        yield return new CapabilityDescriptor(
            "set.autoUpdateCheck",
            Group,
            "开关启动更新检查",
            "启动时是否检查启动器新版本。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Bool("on", true, "启动时检查更新"),
            });

        yield return new CapabilityDescriptor(
            "set.notifications",
            Group,
            "开关桌面通知",
            "任务完成或失败时是否弹出桌面通知；由界面层通知服务持有。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Bool("on", true, "启用桌面通知"),
            });

        yield return new CapabilityDescriptor(
            "set.memoryDefault",
            Group,
            "设置默认内存",
            "新建实例时的默认内存分配（MB）。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Choice("mb", MemoryOptions, "4096", "默认内存（MB）"),
            });

        yield return new CapabilityDescriptor(
            "set.openDataDir",
            Group,
            "打开数据目录",
            "在文件资源管理器中打开启动器的本地数据目录。",
            CapabilityRisk.Safe,
            Array.Empty<CapabilityParam>());

        yield return new CapabilityDescriptor(
            "set.resetAll",
            Group,
            "重置全部设置",
            "把外观与通用设置恢复为默认值；账号、条款同意与引导状态不受影响。",
            CapabilityRisk.Destructive,
            Array.Empty<CapabilityParam>());
    }

    /// <inheritdoc />
    public Task<CapabilityResult> ExecuteAsync(CapabilityContext context)
    {
        return Task.FromResult(context.CapabilityId.ToLowerInvariant() switch
        {
            "set.language" => SetLanguage(context),
            "set.mirror" => SetMirror(context),
            "set.autoupdatecheck" => SetAutoUpdateCheck(context),
            "set.notifications" => SetNotifications(context),
            "set.memorydefault" => SetMemoryDefault(context),
            "set.opendatadir" => OpenDataDir(context),
            "set.resetall" => ResetAll(context),
            _ => CapabilityResult.Fail("CAP_UNSUPPORTED", "未实现：" + context.CapabilityId),
        });
    }

    // ---------------------------------------------------------------- 设置类（可经界面层挂载的服务落盘）

    private static CapabilityResult SetLanguage(CapabilityContext context)
    {
        var raw = context.Get("lang", "zh-Hans").Trim();
        if (!SettingsGuard.InOptions(raw, Languages))
            return SettingsGuard.BadArg("lang", raw, Languages);

        var lang = SettingsGuard.Canonical(raw, Languages);
        return SettingsBridge.Apply("把界面语言切换为 " + lang, cfg => cfg.Language = lang, context.DryRun);
    }

    private static CapabilityResult SetMirror(CapabilityContext context)
    {
        var on = context.GetBool("on", true);
        return SettingsBridge.Apply(
            on ? "启用 Modrinth 国内镜像" : "关闭 Modrinth 国内镜像",
            cfg => cfg.ModrinthMirror = on,
            context.DryRun);
    }

    private static CapabilityResult SetAutoUpdateCheck(CapabilityContext context)
    {
        var on = context.GetBool("on", true);
        return SettingsBridge.Apply(
            on ? "开启启动时检查更新" : "关闭启动时检查更新",
            cfg => cfg.CheckLauncherUpdateOnStart = on,
            context.DryRun);
    }

    private static CapabilityResult SetMemoryDefault(CapabilityContext context)
    {
        var raw = context.Get("mb", "4096").Trim();
        if (!SettingsGuard.InOptions(raw, MemoryOptions))
            return SettingsGuard.BadArg("mb", raw, MemoryOptions);

        var mb = int.Parse(raw, CultureInfo.InvariantCulture);
        return SettingsBridge.Apply("把默认内存设为 " + mb + " MB", cfg => cfg.MemoryMb = mb, context.DryRun);
    }

    private static CapabilityResult ResetAll(CapabilityContext context)
    {
        return SettingsBridge.Apply(
            "把全部设置恢复为默认",
            cfg =>
            {
                // 只重置偏好项：账号、条款同意、引导完成与最近版本提示不在重置范围
                cfg.Theme = SettingsDefaults.Theme;
                cfg.Palette = SettingsDefaults.Palette;
                cfg.Accent = SettingsDefaults.Accent;
                cfg.MemoryMb = SettingsDefaults.MemoryMb;
                cfg.Language = SettingsDefaults.Language;
                cfg.TransferConcurrency = SettingsDefaults.TransferConcurrency;
                cfg.ModrinthMirror = SettingsDefaults.ModrinthMirror;
                cfg.CheckLauncherUpdateOnStart = SettingsDefaults.CheckLauncherUpdateOnStart;
                cfg.UseMicaBackdrop = SettingsDefaults.UseMicaBackdrop;
                cfg.EnableCardAnimation = SettingsDefaults.CardAnimation;
            },
            context.DryRun);
    }

    // ---------------------------------------------------------------- 仅界面层可落地（AppConfig 无对应字段）

    private static CapabilityResult SetNotifications(CapabilityContext context)
    {
        var on = context.GetBool("on", true);

        // AppConfig 没有通知字段：通知开关由界面层 NotifyService 持有
        var planned = SettingsGuard.PlanOrNull(context.DryRun, on ? "开启桌面通知" : "关闭桌面通知");
        return planned ?? SettingsGuard.UiRequired();
    }

    // ---------------------------------------------------------------- 不碰设置：直接在 Core 完成

    private static CapabilityResult OpenDataDir(CapabilityContext context)
    {
        var root = Runtime.Root;

        if (context.DryRun)
            return CapabilityResult.Planned("将打开数据目录 " + root);

        try
        {
            // 目录可能还没建（首次启动前），先补齐再交给外壳打开
            Runtime.EnsureBaseDirectories();
            using var process = Process.Start(new ProcessStartInfo(root) { UseShellExecute = true });
            AppLog.Info("Settings", "已打开数据目录 " + root);
            return CapabilityResult.Success("已打开数据目录 " + root, new[] { root });
        }
        catch (Exception ex)
        {
            AppLog.Error("Settings", ex);
            return CapabilityResult.Fail("SET_OPEN_FAILED", "打开数据目录失败：" + ex.Message);
        }
    }
}
