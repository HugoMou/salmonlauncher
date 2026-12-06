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
using SL.App.Capabilities;
using SL.App.Localization;
using SL.App.Pages;
using SL.Core.Capabilities;
using SL.Core.Logging;

namespace SL.App.Navigation;

/// <summary>Page specification: key, title, description, and page type.</summary>
public sealed record PageSpec(string Key, string Title, string Description, Type PageType);

/// <summary>
/// All page specifications. Keys are route identifiers; titles/descriptions are user-facing.
/// 除了固定的导航页，能力系统的每个分组与每个能力都在这里注册成独立路由：
/// <c>fn.group.&lt;group&gt;</c> 指向分组页，<c>fn.&lt;abilityId&gt;</c> 指向该能力的独立界面。
/// </summary>
public static class PageCatalog
{
    /// <summary>能力详情页路由前缀。</summary>
    public const string AbilityRoutePrefix = "fn.";

    /// <summary>能力分组页路由前缀。</summary>
    public const string GroupRoutePrefix = "fn.group.";

    public static IReadOnlyDictionary<string, PageSpec> All { get; } = Build();

    private static Dictionary<string, PageSpec> Build()
    {
        var map = new Dictionary<string, PageSpec>(StringComparer.OrdinalIgnoreCase)
        {
            // —— 启动 ——
            ["launch.home"] = new("launch.home", "启动面板", "账户选择、版本选择、启动按钮与全局状态区(Java 就绪/任务进行数)。", typeof(HomePage)),
            ["launch.tasks"] = new("launch.tasks", "任务中心", "下载队列、单任务暂停/续传/取消/重试与批量操作。", typeof(TaskCenterPage)),

            // —— 下载 ——
            ["dl.game"] = new("dl.game", "游戏版本", "Mojang 版本清单按类型筛选与搜索,选定后进入加载器选择。", typeof(VersionListPage)),
            ["dl.loaders"] = new("dl.loaders", "加载器选择", "原版可直接安装;Fabric、Quilt、Forge 与 NeoForge 走官方安装流程一键生成实例。", typeof(LoaderListPage)),
            ["dl.install"] = new("dl.install", "安装概览", "所选版本、加载器与组件清单确认,提交安装流水线。", typeof(InstallPage)),
            ["dl.pack"] = new("dl.pack", "模组仓库", "Modrinth 检索与下载,安装到当前实例 mods 目录。", typeof(RepoPage)),
            ["dl.shaders"] = new("dl.shaders", "光影仓库", "Modrinth shader 分类检索,安装到 shaderpacks 目录。", typeof(RepoPage)),
            ["dl.packs"] = new("dl.packs", "资源包仓库", "Modrinth resourcepack 分类检索,安装到 resourcepacks 目录。", typeof(RepoPage)),
            ["dl.modpacks"] = new("dl.modpacks", "整合包仓库", "Modrinth modpack 检索与下载,支持一键导入到实例。", typeof(RepoPage)),

            // —— 设置：一个功能一个页面 ——
            ["st.account"] = new("st.account", "账户", "微软正版设备码登录、离线账户切换与账户管理。", typeof(AccountPage)),
            ["st.appearance"] = new("st.appearance", "外观主题", "只保留黑白两种主题：跟随系统、浅色(白)、深色(黑)，以及 Mica 与动画开关。", typeof(AppearancePage)),
            ["st.downloads"] = new("st.downloads", "下载设置", "下载并发数、限速与下载源选择。", typeof(DownloadSettingsPage)),
            ["st.update"] = new("st.update", "软件更新", "当前版本、检查更新、更新日志与更新通道。", typeof(UpdatePage)),
            ["st.language"] = new("st.language", "语言", "界面语言切换。", typeof(LanguagePage)),
            ["st.policy"] = new("st.policy", "政策与协议", "使用条款、隐私说明与免责声明入口。", typeof(PolicyPage)),
            ["st.data"] = new("st.data", "数据管理", "数据目录位置、打开目录与清除数据。", typeof(DataPage)),
            ["st.global"] = new("st.global", "全局偏好", "内存分配、窗口尺寸、JVM 参数、下载源与数据目录位置。", typeof(GlobalSettingsPage)),
            ["st.terms"] = new("st.terms", "用户协议", "使用条款、隐私说明与免责声明。", typeof(TermsPage)),
            ["st.about"] = new("st.about", "关于", "版本信息、运行环境、能力概览与致谢。", typeof(AboutPage)),

            // —— 联机 / 工具 ——
            ["tools.online"] = new("tools.online", "联机", "启动随附的 Campfire 与好友联机,并可在线检查与更新它的版本。", typeof(MultiplayerPage)),
            ["tools.servers"] = new("tools.servers", "服务器", "收藏常用服务器,批量 Ping 出在线人数、延迟与 MOTD。", typeof(ServersPage)),
            ["tools.skins"] = new("tools.skins", "皮肤站", "按用户分栏查看已保存皮肤,并提供可旋转的 3D 方块模型预览。", typeof(SkinStationPage)),
            ["tools.diag"] = new("tools.diag", "崩溃诊断", "崩溃报告解析、特征匹配与修复建议。", typeof(CrashDiagPage)),
            ["tools.log"] = new("tools.log", "应用日志", "尾部读取、关键词过滤与日志目录直达。", typeof(AppLogPage)),
            ["tools.java"] = new("tools.java", "Java 运行环境", "扫描本机 Java、指定默认运行时与一键下载缺失版本。", typeof(JavaPage)),
            ["tools.stats"] = new("tools.stats", "运行统计", "每个实例的磁盘占用分解、游玩时长、会话次数与日志健康度。", typeof(StatsPage)),
            ["tools.backups"] = new("tools.backups", "备份中心", "把实例打包成归档，出问题随时回滚；支持整包、存档、模组、配置四种范围。", typeof(BackupsPage)),
            ["tools.keys"] = new("tools.keys", "快捷键", "查看全部键位绑定，检测冲突、换预设、导出键位表。", typeof(KeysPage)),
            ["tools.rules"] = new("tools.rules", "崩溃规则库", "维护崩溃诊断用的正则规则，可增删改、导入导出与试跑。", typeof(RulesPage)),
            ["tools.features"] = new("tools.features", "功能中心", "全部能力的目录入口：按分组进入，每个功能都有独立界面与参数编辑器。", typeof(FeatureCenterPage)),
            ["tools.history"] = new("tools.history", "执行历史", "最近执行过的能力记录：结果、返回码、耗时与失败原因。", typeof(CapabilityHistoryPage)),
            ["tools.favorites"] = new("tools.favorites", "收藏", "收藏过的能力常驻入口：可搜索、打开与取消收藏。", typeof(FavoritesPage)),
            ["tools.recent"] = new("tools.recent", "最近执行", "最近用过的能力入口：复用参数、再执行一次或收藏成常用入口。", typeof(RecentPage)),
        ["tools.batch"] = new("tools.batch", "批量执行", "把收藏或最近用过的能力按顺序逐个执行：默认参数、可先试运行、失败可停下。", typeof(CapabilityBatchPage)),
            ["tools.navsettings"] = new("tools.navsettings", "导航栏自定义", "拖拽调整导航项顺序、固定常用页面、隐藏不需要的项。", typeof(NavSettingsPage)),

            // —— 实例 ——
            ["inst.shots"] = new("inst.shots", "截图", "浏览实例下的游戏截图,缩略图预览、打开原图与清理。", typeof(ScreenshotsPage)),
            ["inst.overview"] = new("inst.overview", "实例概览", "实例信息、模组与存档计数、快捷启动与维护入口。", typeof(InstanceOverviewPage)),
            ["inst.mods"] = new("inst.mods", "模组管理", "启停(改 .disabled 后缀)、删除与从本地导入。", typeof(InstanceModsPage)),
            ["inst.packs"] = new("inst.packs", "资源包", "实例内 resourcepacks 列表与删除。", typeof(InstanceFilesPage)),
            ["inst.shaders"] = new("inst.shaders", "光影", "实例内 shaderpacks 列表与删除。", typeof(InstanceFilesPage)),
            ["inst.saves"] = new("inst.saves", "存档", "世界列表、打开世界目录、进入世界详情与整包备份。", typeof(InstanceFilesPage)),
            ["inst.world"] = new("inst.world", "世界详情", "单个世界的元数据、区域文件、玩家数据、目录与维护操作。", typeof(WorldDetailPage)),
            ["inst.cfg"] = new("inst.cfg", "实例设置", "内存分配、窗口尺寸、JVM 参数与实例目录维护。", typeof(InstanceConfigPage)),
            ["inst.logs"] = new("inst.logs", "实例日志", "latest.log 尾部读取与关键词检索。", typeof(InstanceLogsPage)),
        };

        AddCapabilityRoutes(map);
        return map;
    }

    /// <summary>
    /// 把能力注册表展开成路由：每个分组一个分组页，每个能力一个独立详情页。
    /// 注册表加载失败时只保留固定页面（应用仍可启动，功能中心会给出错误提示）。
    /// </summary>
    private static void AddCapabilityRoutes(Dictionary<string, PageSpec> map)
    {
        CapabilityRegistry registry;
        try
        {
            registry = CapabilityBootstrap.EnsureLoaded();
        }
        catch (Exception ex)
        {
            AppLog.Error("PageCatalog", ex);
            return;
        }

        foreach (var group in registry.All
                     .GroupBy(d => d.Group, StringComparer.OrdinalIgnoreCase)
                     .OrderBy(g => CapabilityGroups.OrderOf(g.Key))
                     .ThenBy(g => g.Key, StringComparer.OrdinalIgnoreCase))
        {
            var key = GroupRoutePrefix + group.Key;
            var title = CapabilityGroups.NameOf(group.Key);
            map[key] = new PageSpec(
                key,
                title,
                $"{group.Count()} 个能力，点击进入每个功能的独立界面。",
                typeof(CapabilityGroupPage));
        }

        foreach (var descriptor in registry.All)
        {
            var key = AbilityRoutePrefix + descriptor.Id;
            map[key] = new PageSpec(key, Loc.T(descriptor.Name), Loc.T(descriptor.Description), typeof(CapabilityDetailPage));
        }
    }

    public static PageSpec Get(string key) => All[key];
}

/// <summary>Static left-nav groups (WinUI NavigationView consumes them directly).</summary>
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
                new("inst.world", "世界详情", "\uE74E"),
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
            new("tools.features", "功能中心", "\uE8B9"),
            new("tools.history", "执行历史", "\uE81C"),
            new("tools.favorites", "收藏", "\uE734"),
            new("tools.recent", "最近执行", "\uE81C"),
            new("tools.batch", "批量执行", "\uE895"),
            new("tools.navsettings", "导航栏自定义", "\uE70D"),
            new("tools.keys", "快捷键", "\uE765"),
            new("tools.rules", "崩溃规则库", "\uE9D5"),
            new("tools.backups", "备份中心", "\uE7B8"),
            new("nav.more.tools", "更多", "\uE712", [
                new("tools.java", "Java 环境", "\uE943"),
                new("tools.stats", "运行统计", "\uE9D9"),
                new("tools.diag", "崩溃诊断", "\uE7BA"),
                new("tools.log", "应用日志", "\uE8A5"),
                new("tools.skins", "皮肤站", "\uE77B"),
            ]),
        ]),
        new("设置", [
            new("st.account", "账户", "\uE77B"),
            new("st.appearance", "外观主题", "\uE790"),
            new("nav.more.settings", "更多", "\uE712", [
                new("st.downloads", "下载设置", "\uE896"),
                new("st.update", "软件更新", "\uE895"),
                new("st.language", "语言", "\uE8C1"),
                new("st.global", "全局偏好", "\uE90F"),
                new("st.policy", "政策与协议", "\uE8A5"),
                new("st.data", "数据管理", "\uE8B7"),
                new("st.terms", "用户协议", "\uE8A5"),
                new("st.about", "关于", "\uE946"),
            ]),
        ]),
    ];
}
