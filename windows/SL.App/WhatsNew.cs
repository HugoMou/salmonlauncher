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
using SL.App.Dialogs;
using SL.App.Infrastructure;
using SL.App.Localization;

namespace SL.App;

/// <summary>
/// Release notes shown once per version. Keep entries user-facing: what changed, not how it was coded.
/// </summary>
public static class WhatsNew
{
    /// <summary>Version these notes describe; compared with the stored "last seen" version.</summary>
    public const string Version = "2.0.19";

    public static IReadOnlyList<WhatsNewItem> Items { get; } =
    (WhatsNewItem[])[
        new("\uE8B9",
            Loc.T("功能中心"),
            Loc.T("侧边栏「工具」新增功能中心，按 F1 也可打开：按分组浏览全部能力，支持搜索、收藏、最近执行与批量执行。")),
        new("\uE768",
            Loc.T("启动进度与取消"),
            Loc.T("启动时显示准备账户、检查文件、构造命令等阶段日志；准备阶段可以随时取消，不再只能看着转圈。")),
        new("\uE713",
            Loc.T("启动前快捷设置"),
            Loc.T("启动卡片内可直接调整内存、窗口尺寸与 JVM 参数，修改后立即保存，不必再跳到设置页。")),
        new("\uE77B",
            Loc.T("多账户快捷切换"),
            Loc.T("首页账户卡支持直接切换离线与正版账户，启动时始终使用当前选中的账户。")),
        new("\uE8A7",
            Loc.T("实例卡片右键菜单"),
            Loc.T("实例卡片显示加载器、Minecraft 版本、最近游玩时间与大小；右键可打开目录、进入设置、复制或删除实例。")),
    ];

    /// <summary>
    /// 是否需要弹出更新公告。
    /// 只有「已经记录过一个旧版本」且与当前版本不同时才弹，
    /// 即：升级后弹一次，之后永远不再弹；全新安装不弹（首次使用已有引导与条款）。
    /// </summary>
    public static bool ShouldShow(string lastSeenVersion)
    {
        if (string.IsNullOrWhiteSpace(lastSeenVersion))
            return false;

        return !string.Equals(lastSeenVersion.Trim(), Version, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// 记下当前版本已处理；之后同一版本不会再弹公告。
    /// 首次安装也会写入，用于区分「首次使用」与「升级」。
    /// </summary>
    public static void MarkSeen()
        => AppServices.Settings.Update(c => c.LastSeenVersion = Version);

    /// <summary>当前版本是否尚未记录（即首次安装）。</summary>
    public static bool IsFirstInstall(string lastSeenVersion)
        => string.IsNullOrWhiteSpace(lastSeenVersion);

    /// <summary>Version whose notes the user has already seen (empty when none).</summary>
    public static string LastSeen => AppServices.Settings.Current.LastSeenVersion;
}
