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
using SL.App.Pages;

namespace SL.App.Navigation;

/// <summary>Page specification: key, title, description, and page type.</summary>
public sealed record PageSpec(string Key, string Title, string Description, Type PageType);

/// <summary>
/// All page specifications. Keys are route identifiers; titles/descriptions are user-facing.
/// </summary>
public static class PageCatalog
{
    public static IReadOnlyDictionary<string, PageSpec> All { get; } = new Dictionary<string, PageSpec>
    {
        ["launch.home"] = new("launch.home", "启动面板", "账户选择、版本选择、启动按钮与全局状态区(Java 就绪/任务进行数)。", typeof(SL.App.Pages.HomePage)),
        ["launch.tasks"] = new("launch.tasks", "任务中心", "下载队列、单任务暂停/续传/取消/重试与批量操作(TaskCenterVM 已接入组合根)。", typeof(SL.App.Pages.TaskCenterPage)),
        ["dl.game"] = new("dl.game", "游戏版本", "Mojang 版本清单按类型筛选与搜索,选定后进入加载器选择。", typeof(SL.App.Pages.VersionListPage)),
        ["dl.loaders"] = new("dl.loaders", "加载器选择", "原版可直接安装;Fabric、Quilt、Forge 与 NeoForge 走官方安装流程一键生成实例。", typeof(SL.App.Pages.LoaderListPage)),
        ["dl.install"] = new("dl.install", "安装概览", "所选版本、加载器与组件清单确认,提交安装流水线。", typeof(SL.App.Pages.InstallPage)),
        ["dl.pack"] = new("dl.pack", "模组仓库", "Modrinth 检索与下载,安装到当前实例 mods 目录。", typeof(SL.App.Pages.RepoPage)),
        ["dl.shaders"] = new("dl.shaders", "光影仓库", "Modrinth shader 分类检索,安装到 shaderpacks 目录。", typeof(SL.App.Pages.RepoPage)),
        ["dl.packs"] = new("dl.packs", "资源包仓库", "Modrinth resourcepack 分类检索,安装到 resourcepacks 目录。", typeof(SL.App.Pages.RepoPage)),
        ["dl.modpacks"] = new("dl.modpacks", "整合包仓库", "Modrinth modpack 检索与下载,支持一键导入到实例。", typeof(SL.App.Pages.RepoPage)),
        ["st.launch"] = new("st.launch", "外观与设置", "账户(设备码正版登录/离线切换)、深浅色(含跟随系统)、4 套配色、5 种强调色与下载并发设置。", typeof(SL.App.Pages.SettingsPage)),
        ["st.global"] = new("st.global", "全局偏好", "内存分配、窗口尺寸、JVM 参数、下载源与数据目录位置。", typeof(SL.App.Pages.GlobalSettingsPage)),
        ["st.theme"] = new("st.theme", "主题工坊", "从 Minecraft 方块纹理取色,生成并应用整套界面配色。", typeof(SL.App.Pages.ThemeWorkshopPage)),
        ["st.terms"] = new("st.terms", "用户协议", "使用条款、隐私说明与免责声明。", typeof(SL.App.Pages.TermsPage)),
        ["st.about"] = new("st.about", "关于", "版本信息、运行环境、能力概览与致谢。", typeof(SL.App.Pages.AboutPage)),
        ["tools.online"] = new("tools.online", "联机", "启动随附的 Campfire 与好友联机,并可在线检查与更新它的版本。", typeof(SL.App.Pages.MultiplayerPage)),
        ["tools.servers"] = new("tools.servers", "服务器", "收藏常用服务器,批量 Ping 出在线人数、延迟与 MOTD。", typeof(SL.App.Pages.ServersPage)),
        ["inst.shots"] = new("inst.shots", "截图", "浏览实例下的游戏截图,缩略图预览、打开原图与清理。", typeof(SL.App.Pages.ScreenshotsPage)),
        ["tools.skins"] = new("tools.skins", "皮肤站", "按用户分栏查看已保存皮肤,并提供可旋转的 3D 方块模型预览。", typeof(SL.App.Pages.SkinStationPage)),
        ["tools.diag"] = new("tools.diag", "崩溃诊断", "崩溃报告解析、特征匹配与修复建议。", typeof(SL.App.Pages.CrashDiagPage)),
        ["tools.log"] = new("tools.log", "应用日志", "尾部读取、关键词过滤与日志目录直达。", typeof(SL.App.Pages.AppLogPage)),
        ["tools.java"] = new("tools.java", "Java 运行环境", "扫描本机 Java、指定默认运行时与一键下载缺失版本。", typeof(SL.App.Pages.JavaPage)),
        ["tools.stats"] = new("tools.stats", "运行统计", "每个实例的磁盘占用分解、游玩时长、会话次数与日志健康度。", typeof(SL.App.Pages.StatsPage)),
        ["tools.backups"] = new("tools.backups", "备份中心", "把实例打包成归档，出问题随时回滚；支持整包、存档、模组、配置四种范围。", typeof(SL.App.Pages.BackupsPage)),
        ["inst.overview"] = new("inst.overview", "实例概览", "实例信息、模组与存档计数、快捷启动与维护入口。", typeof(SL.App.Pages.InstanceOverviewPage)),
        ["inst.mods"] = new("inst.mods", "模组管理", "启停(改 .disabled 后缀)、删除与从本地导入。", typeof(SL.App.Pages.InstanceModsPage)),
        ["inst.packs"] = new("inst.packs", "资源包", "实例内 resourcepacks 列表与删除。", typeof(SL.App.Pages.InstanceFilesPage)),
        ["inst.shaders"] = new("inst.shaders", "光影", "实例内 shaderpacks 列表与删除。", typeof(SL.App.Pages.InstanceFilesPage)),
        ["inst.saves"] = new("inst.saves", "存档", "世界列表、打开世界目录与整包备份。", typeof(SL.App.Pages.InstanceFilesPage)),
        ["inst.cfg"] = new("inst.cfg", "实例设置", "内存分配、窗口尺寸、JVM 参数与实例目录维护。", typeof(SL.App.Pages.InstanceConfigPage)),
        ["inst.logs"] = new("inst.logs", "实例日志", "latest.log 尾部读取与关键词检索。", typeof(SL.App.Pages.InstanceLogsPage)),
        ["tools.features"] = new("tools.features", "功能中心", "全部已注册能力的搜索与执行入口，显示执行器、能力与功能点数量。", typeof(SL.App.Pages.FeatureCenterPage)),
    };

    public static PageSpec Get(string key) => All[key];
}

/// <summary>Static left-nav groups (same grouping as the old NavVM; WinUI NavigationView consumes them directly).</summary>
public static class NavGroups
{
    /// <summary>
    /// 一条导航项。带 <paramref name="Children"/> 时它是可展开的分组父项（本身不可导航），
    /// 把同类二级页面收进「更多」，免得侧栏一眼二十多条把人绕晕。
    /// </summary>
    public sealed record Item(string Key, string Label, string Glyph, IReadOnlyList<Item>? Children = null);

    public sealed record Group(string Title, IReadOnlyList<Item> Items);

    public static IReadOnlyList<Group> All { get; } =
    [
        new("启动", [
            new("launch.home", "启动面板", "\uE80F"),
            new("launch.tasks", "任务中心", "\uE823"),
        ]),
        new("实例", [
            new("inst.overview", "概览", "\uE7FC"),
            new("inst.mods", "模组管理", "\uE7B8"),
            new("inst.saves", "存档", "\uE74E"),
            new("nav.more.instance", "更多", "\uE712", [
                new("inst.shots", "截图", "\uE722"),
                new("inst.packs", "资源包", "\uE8F1"),
                new("inst.shaders", "光影", "\uE706"),
                new("inst.cfg", "实例设置", "\uE713"),
                new("inst.logs", "实例日志", "\uE8A5"),
            ]),
        ]),
        new("资源", [
            new("dl.game", "游戏版本", "\uE895"),
            new("dl.pack", "模组仓库", "\uE7B8"),
            new("dl.modpacks", "整合包", "\uE960"),
            new("nav.more.repo", "更多", "\uE712", [
                new("dl.loaders", "加载器选择", "\uE950"),
                new("dl.install", "安装概览", "\uE9D5"),
                new("dl.shaders", "光影仓库", "\uE706"),
                new("dl.packs", "资源包仓库", "\uE8F1"),
            ]),
        ]),
        new("联机", [
            new("tools.online", "联机", "\uE716"),
            new("tools.servers", "服务器", "\uE968"),
        ]),
        new("工具", [
            new("tools.backups", "备份中心", "\uE7B8"),
            new("tools.java", "Java 环境", "\uE943"),
            new("tools.stats", "运行统计", "\uE9D9"),
            new("nav.more.tools", "更多", "\uE712", [
                new("tools.diag", "崩溃诊断", "\uE7BA"),
                new("tools.log", "应用日志", "\uE8A5"),
                new("tools.features", "功能中心", "\uE8B9"),
                new("tools.skins", "皮肤站", "\uE77B"),
            ]),
        ]),
        new("设置", [
            new("st.launch", "外观与设置", "\uE713"),
            new("st.theme", "主题工坊", "\uE790"),
            new("nav.more.settings", "更多", "\uE712", [
                new("st.global", "全局偏好", "\uE90F"),
                new("st.terms", "用户协议", "\uE8A5"),
                new("st.about", "关于", "\uE946"),
            ]),
        ]),
    ];
}