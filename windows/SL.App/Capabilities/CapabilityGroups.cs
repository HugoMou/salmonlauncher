// SalmonLauncher (SL) — a Minecraft Java edition launcher
// Copyright (C) 2026 Hugo Mou
//
// This program is free software: you can redistribute it and/or modify it under
// the terms of the GNU General Public License as published by the Free Software
// Foundation, either version 3 of the License, or (at your option) any later version.
//
// This program is distributed in the hope that it will be useful, but WITHOUT ANY
// WARRANTY; without even the implied warranty of MERCHANTABILITY or FITNESS FOR
// A PARTICULAR PURPOSE. See the GNU General Public License for more details.
//
// You should have received a copy of the GNU General Public License along with
// this program. If not, see <https://www.gnu.org/licenses/>.
//
// SPDX-License-Identifier: GPL-3.0-or-later
using SL.App.Localization;

namespace SL.App.Capabilities;

/// <summary>
/// 能力分组的中文展示名、排序与图标。注册表里 group 是英文 id（accounts、mods 等），
/// 功能中心的分组入口和分组页标题都从这里取用户可读名称，避免散落在各个页面里。
/// </summary>
public static class CapabilityGroups
{
    /// <summary>分组展示信息：中文名、排序权重、Segoe MDL2 图标。</summary>
    public sealed record Info(string Group, string Name, int Order, string Glyph);

    private static readonly Info[] Table =
    [
        new("instances", "实例", 10, "\uE7FC"),
        new("launch", "启动", 20, "\uE768"),
        new("downloads", "下载", 30, "\uE896"),
        new("repository", "仓库", 40, "\uE8F1"),
        new("packs", "整合包", 50, "\uE960"),
        new("mods", "模组", 60, "\uE7B8"),
        new("resourcepacks", "资源包", 70, "\uE8F1"),
        new("shaders", "光影", 80, "\uE706"),
        new("worlds", "世界", 90, "\uE74E"),
        new("servers", "服务器", 100, "\uE968"),
        new("skins", "皮肤", 105, "\uE77B"),
        new("network", "网络", 110, "\uE774"),
        new("accounts", "账户", 120, "\uE77B"),
        new("java", "Java", 130, "\uE943"),
        new("logs", "日志", 140, "\uE8A5"),
        new("diagnostics", "诊断", 150, "\uE7BA"),
        new("stats", "统计", 160, "\uE9D9"),
        new("backups", "备份", 170, "\uE7B8"),
        new("files", "文件", 180, "\uE8B7"),
        new("rules", "规则", 190, "\uE9D5"),
        new("keys", "快捷键", 200, "\uE765"),
        new("tasks", "任务", 210, "\uE823"),
        new("settings", "设置", 220, "\uE713"),
        new("theme", "主题", 230, "\uE790"),
        new("tools", "工具", 240, "\uE90F"),
        new("commands", "命令", 250, "\uE756"),
    ];

    private static readonly Dictionary<string, Info> ByGroup = BuildIndex();

    private static Dictionary<string, Info> BuildIndex()
    {
        var map = new Dictionary<string, Info>(StringComparer.OrdinalIgnoreCase);
        foreach (var info in Table)
            map[info.Group] = info;
        return map;
    }

    /// <summary>按排序权重排好的全部已知分组。</summary>
    public static IReadOnlyList<Info> KnownGroups { get; } = Table.OrderBy(i => i.Order).ToArray();

    /// <summary>分组中文名；未知分组回退为英文 id。</summary>
    public static string NameOf(string group)
        => Loc.T(ByGroup.TryGetValue(group, out var info) ? info.Name : group);

    /// <summary>分组图标（Segoe MDL2 Assets 码点）。</summary>
    public static string GlyphOf(string group)
        => ByGroup.TryGetValue(group, out var info) ? info.Glyph : "\uE8B9";

    /// <summary>分组排序权重；未知分组排在最后。</summary>
    public static int OrderOf(string group)
        => ByGroup.TryGetValue(group, out var info) ? info.Order : 9000;
}
