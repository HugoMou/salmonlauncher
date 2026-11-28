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
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using SL.Core.Net;

namespace SL.Core.Capabilities.Executors;

/// <summary>
/// 仓库检索域执行器（repo.search* / detail / versions / categories / sort）：
/// 负责 Modrinth 的检索、项目详情、版本列表、分类表与本地结果排序。
/// 所有出网调用统一 8 秒硬超时，失败返回 NET_OFFLINE / NET_TIMEOUT；
/// 演练（DryRun）只做参数校验，不发起任何网络请求。
/// </summary>
public sealed partial class RepoSearchCapabilities : IExecutor
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private static readonly IReadOnlyList<string> CacheValues = new[] { "auto", "refresh", "offline" };
    private static readonly IReadOnlyList<string> ChannelValues = new[] { "release", "beta", "alpha", "all" };
    private static readonly IReadOnlyList<string> OrderValues = new[] { "newest", "oldest" };
    private static readonly IReadOnlyList<string> GroupValues = new[] { "all", "project", "loader" };

    /// <inheritdoc />
    public string Group => "repository";

    /// <inheritdoc />
    public IEnumerable<CapabilityDescriptor> Describe()
    {
        yield return new CapabilityDescriptor(
            "repo.searchMods",
            Group,
            "检索模组",
            "按关键字、加载器、排序与分页检索 Modrinth 模组；结果留在会话里，可接着排序、过滤与导出。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("query", false, "关键字（留空按热门列出）"),
                CapabilityParam.Choice("sort", RepoAxes.SortValues, "relevance", "排序：相关度 / 下载量 / 最近更新 / 最新发布"),
                CapabilityParam.Choice("loader", RepoAxes.LoaderValues, "any", "加载器过滤"),
                CapabilityParam.Choice("limit", RepoAxes.LimitValues, "20", "每页条数"),
                CapabilityParam.Choice("offset", RepoAxes.OffsetValues, "0", "分页偏移"),
                CapabilityParam.Bool("compact", false, "精简输出（只列标题）"),
                CapabilityParam.Text("version", false, "游戏版本过滤（如 1.21.4，留空不限）"),
            });

        yield return new CapabilityDescriptor(
            "repo.searchShaders",
            Group,
            "检索光影",
            "在 shader 分类里检索光影包，可按 Iris / OptiFine / Canvas 目标过滤。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("query", false, "关键字（留空按热门列出）"),
                CapabilityParam.Choice("sort", RepoAxes.SortValues, "relevance", "排序方式"),
                CapabilityParam.Choice("target", new[] { "iris", "optifine", "canvas" }, "iris", "目标渲染器"),
                CapabilityParam.Choice("limit", RepoAxes.LimitValues, "20", "每页条数"),
                CapabilityParam.Choice("offset", RepoAxes.OffsetValues, "0", "分页偏移"),
                CapabilityParam.Bool("compact", false, "精简输出（只列标题）"),
            });

        yield return new CapabilityDescriptor(
            "repo.searchPacks",
            Group,
            "检索资源包",
            "在 resourcepack 分类里检索资源包，可按分辨率过滤。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("query", false, "关键字（留空按热门列出）"),
                CapabilityParam.Choice("sort", RepoAxes.SortValues, "relevance", "排序方式"),
                CapabilityParam.Choice("resolution", new[] { "16x", "32x", "64x" }, "16x", "分辨率分类"),
                CapabilityParam.Choice("limit", RepoAxes.LimitValues, "20", "每页条数"),
                CapabilityParam.Choice("offset", RepoAxes.OffsetValues, "0", "分页偏移"),
                CapabilityParam.Bool("compact", false, "精简输出（只列标题）"),
            });

        yield return new CapabilityDescriptor(
            "repo.searchModpacks",
            Group,
            "检索整合包",
            "在 modpack 分类里检索整合包，可按加载器过滤并去掉重复标题。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("query", false, "关键字（留空按热门列出）"),
                CapabilityParam.Choice("sort", RepoAxes.SortValues, "relevance", "排序方式"),
                CapabilityParam.Choice("loader", new[] { "fabric", "forge", "neoforge", "quilt" }, "fabric", "加载器过滤"),
                CapabilityParam.Choice("limit", RepoAxes.LimitValues, "20", "每页条数"),
                CapabilityParam.Choice("offset", RepoAxes.OffsetValues, "0", "分页偏移"),
                CapabilityParam.Bool("dedupe", false, "按 slug 去重"),
            });

        yield return new CapabilityDescriptor(
            "repo.detail",
            Group,
            "项目详情",
            "读取一个 Modrinth 项目的完整信息：简介、作者、下载量、许可、支持的版本与加载器。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("slug", true, "项目 slug（如 sodium）"),
                CapabilityParam.Bool("includeVersions", false, "附带支持的版本列表"),
                CapabilityParam.Bool("includeGallery", false, "附带画廊图片地址"),
                CapabilityParam.Bool("includeBody", false, "附带 README 正文"),
                CapabilityParam.Choice("format", RepoAxes.FormatValues, "txt", "输出格式"),
                CapabilityParam.Choice("cache", CacheValues, "auto", "缓存策略：offline 时只读会话内已检索到的行"),
            });

        yield return new CapabilityDescriptor(
            "repo.versions",
            Group,
            "版本列表",
            "列出一个项目的全部版本，可按加载器、发布通道过滤，并按新旧排序。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("slug", true, "项目 slug"),
                CapabilityParam.Choice("loader", RepoAxes.LoaderValues, "any", "加载器过滤"),
                CapabilityParam.Choice("channel", ChannelValues, "release", "发布通道"),
                CapabilityParam.Choice("limit", RepoAxes.LimitValues, "20", "最多返回条数"),
                CapabilityParam.Choice("order", OrderValues, "newest", "按发布时间排序"),
                CapabilityParam.Bool("withFiles", true, "附带主文件名、大小与 SHA-1"),
                CapabilityParam.Text("version", false, "游戏版本过滤（如 1.21.4，留空不限）"),
            });

        yield return new CapabilityDescriptor(
            "repo.categories",
            Group,
            "分类表",
            "读取 Modrinth 的分类标签表（项目类型、加载器、玩法标签），供检索界面做下拉。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Choice("kind", new[] { "mods", "shaders", "packs", "modpacks" }, "mods", "项目类型"),
                CapabilityParam.Choice("format", RepoAxes.FormatValues, "txt", "输出格式"),
                CapabilityParam.Choice("group", GroupValues, "all", "归组方式"),
                CapabilityParam.Choice("sort", new[] { "name", "project" }, "name", "排序字段"),
                CapabilityParam.Bool("icon", false, "附带图标地址"),
            });

        yield return new CapabilityDescriptor(
            "repo.sort",
            Group,
            "重排结果",
            "把最近一次检索结果按指定字段重新排序；updated / newest 无时间戳时按下载量回退，并在结果里说明。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Choice("sort", RepoAxes.SortValues, "downloads", "排序字段"),
                CapabilityParam.Choice("order", new[] { "desc", "asc" }, "desc", "排序方向"),
                CapabilityParam.Choice("format", RepoAxes.FormatValues, "txt", "输出格式"),
                CapabilityParam.Choice("limit", RepoAxes.LimitValues, "20", "最多输出条数"),
                CapabilityParam.Bool("stable", true, "同值按标题稳定排序"),
            });
yield return new CapabilityDescriptor(
            "repo.syncAll",
            Group,
            "同步所有仓库",
            "逐个探测已配置的仓库源，报告可用性。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Choice("mode", new[] { "incremental", "full" }, "incremental", "同步模式"),
            });

        yield return new CapabilityDescriptor(
            "repo.searchAdvanced",
            Group,
            "高级搜索",
            "多字段组合搜索：名称、标签、作者、描述、依赖。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("name", false, "名称包含"),
                CapabilityParam.Text("tags", false, "标签（逗号分隔）"),
                CapabilityParam.Text("author", false, "作者"),
                CapabilityParam.Text("category", false, "分类"),
                CapabilityParam.Text("loader", false, "加载器"),
                CapabilityParam.Text("gameVersion", false, "游戏版本"),
                CapabilityParam.Choice("sort", new[] { "relevance", "downloads", "updated", "created" }, "relevance", "排序方式"),
                CapabilityParam.Integer("limit", "20", "最多返回多少条", 10, 20, 50),
                CapabilityParam.Integer("offset", "0", "偏移量", 0, 20, 50),
            });

        yield return new CapabilityDescriptor(
            "repo.searchModrinth",
            Group,
            "搜索 Modrinth",
            "直接在 Modrinth 搜索模组/资源包/光影包。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("query", true, "搜索关键字"),
                CapabilityParam.Choice("type", new[] { "mod", "resourcepack", "shader" }, "mod", "类型"),
                CapabilityParam.Text("loader", false, "加载器"),
                CapabilityParam.Text("gameVersion", false, "游戏版本"),
                CapabilityParam.Integer("limit", "20", "最多返回多少条", 10, 20, 50),
            });

        yield return new CapabilityDescriptor(
            "repo.searchCurseForge",
            Group,
            "搜索 CurseForge",
            "直接在 CurseForge 搜索模组/资源包/光影包。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("query", true, "搜索关键字"),
                CapabilityParam.Choice("type", new[] { "mod", "resourcepack", "shader" }, "mod", "类型"),
                CapabilityParam.Text("loader", false, "加载器"),
                CapabilityParam.Text("gameVersion", false, "游戏版本"),
                CapabilityParam.Integer("limit", "20", "最多返回多少条", 10, 20, 50),
            });

        yield return new CapabilityDescriptor(
            "repo.getVersions",
            Group,
            "获取项目版本",
            "获取指定项目的所有版本列表。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("repo", true, "仓库名称"),
                CapabilityParam.Text("projectId", true, "项目 ID"),
                CapabilityParam.Text("gameVersion", false, "筛选游戏版本"),
                CapabilityParam.Text("loader", false, "筛选加载器"),
            });

        yield return new CapabilityDescriptor(
            "repo.getChangelog",
            Group,
            "获取更新日志",
            "获取指定版本的更新日志。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("repo", true, "仓库名称"),
                CapabilityParam.Text("projectId", true, "项目 ID"),
                CapabilityParam.Text("versionId", true, "版本 ID"),
            });

        yield return new CapabilityDescriptor(
            "repo.getDependencies",
            Group,
            "获取依赖",
            "获取指定项目/版本的依赖列表。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("repo", true, "仓库名称"),
                CapabilityParam.Text("projectId", true, "项目 ID"),
                CapabilityParam.Text("versionId", false, "版本 ID，留空取最新"),
            });
    }

    /// <inheritdoc />
    public Task<CapabilityResult> ExecuteAsync(CapabilityContext context)
    {
        return context.CapabilityId.ToLowerInvariant() switch
        {
            "repo.searchmods" => RunSearchAsync(context, ModrinthCategory.Mods),
            "repo.searchshaders" => RunSearchAsync(context, ModrinthCategory.Shaders),
            "repo.searchpacks" => RunSearchAsync(context, ModrinthCategory.ResourcePacks),
            "repo.searchmodpacks" => RunSearchAsync(context, ModrinthCategory.Modpacks),
            "repo.detail" => DetailAsync(context),
            "repo.versions" => VersionsAsync(context),
            "repo.categories" => CategoriesAsync(context),
            "repo.sort" => Task.FromResult(Sort(context)),
            "repo.add" => Task.FromResult(AddSource(context)),
            "repo.remove" => Task.FromResult(RemoveSource(context)),
            "repo.list" => Task.FromResult(ListSources(context)),
            "repo.update" => Task.FromResult(UpdateSource(context)),
            "repo.syncall" => Task.FromResult(SyncAll(context)),
            "repo.search" => Task.FromResult(SearchRepo(context)),
            "repo.searchadvanced" => Task.FromResult(SearchAdvanced(context)),
            "repo.searchmodrinth" => Task.FromResult(SearchModrinth(context)),
            "repo.searchcurseforge" => Task.FromResult(SearchCurseForge(context)),
            "repo.getversions" => Task.FromResult(GetVersions(context)),
            "repo.getdependencies" => Task.FromResult(GetDependencies(context)),
            "repo.getchangelog" => Task.FromResult(GetChangelog(context)),
            "repo.download" => Task.FromResult(Download(context)),
            _ => Task.FromResult(CapabilityResult.Fail("CAP_UNSUPPORTED", "未实现：" + context.CapabilityId)),
        };
    }

    // ============================== 检索 ==============================

    private static async Task<CapabilityResult> RunSearchAsync(CapabilityContext context, ModrinthCategory kind)
    {
        var (loader, version, extra, compact, dedupe) = ReadSearchAxes(context, kind);
        var sort = context.Get("sort", "relevance").ToLowerInvariant();
        var limit = RepoAxes.Limit(context.Get("limit", "20"));
        var offset = RepoAxes.Offset(context.Get("offset", "0"));

        var bad = RepoCheck.Choice(sort, RepoAxes.SortValues, "sort")
                  ?? RepoCheck.Choice(context.Get("loader", "any"), RepoAxes.LoaderValues, "loader")
                  ?? RepoCheck.Choice(context.Get("limit", "20"), RepoAxes.LimitValues, "limit")
                  ?? RepoCheck.Choice(context.Get("offset", "0"), RepoAxes.OffsetValues, "offset")
                  ?? RepoCheck.Choice(context.Get("target", "iris"), new[] { "iris", "optifine", "canvas" }, "target")
                  ?? RepoCheck.Choice(context.Get("resolution", "16x"), new[] { "16x", "32x", "64x" }, "resolution");
        if (bad is not null)
            return bad;

        var query = context.Get("query");
        var label = RepoFacets.LabelOf(kind);

        if (context.DryRun)
            return CapabilityResult.Planned(
                "将检索" + label + "「" + (query.Length == 0 ? "热门" : query) + "」· 排序 " + sort
                + " · 第 " + (offset + 1) + " 条起 " + limit + " 条（加载器 " + loader + "；演练不发起网络请求）");

        var (rows, error) = await RepoSearch.FindAsync(kind, query, loader, version, extra, sort, limit, offset,
            context.Cancellation).ConfigureAwait(false);
        if (rows is null)
            return error ?? CapabilityResult.Fail("NET_OFFLINE", "检索失败");

        var list = dedupe
            ? rows.GroupBy(r => r.Slug, StringComparer.OrdinalIgnoreCase).Select(g => g.First()).ToList()
            : rows.ToList();

        RepoSession.RecordRows(list, query, sort, kind.ToString().ToLowerInvariant());

        if (list.Count == 0)
            return CapabilityResult.Success("检索" + label + "「" + query + "」没有结果（加载器 " + loader
                                            + "，排序 " + sort + "）；可换关键字或换排序再试");

        return CapabilityResult.Success(
            "检索" + label + "「" + (query.Length == 0 ? "热门" : query) + "」· 排序 " + sort + " · "
            + list.Count + " 条：" + Preview(list, compact)
            + "；完整结果可用 repo.exportResult 导出");
    }

    private static (string Loader, string Version, string Extra, bool Compact, bool Dedupe) ReadSearchAxes(
        CapabilityContext context, ModrinthCategory kind)
    {
        var compact = context.GetBool("compact", false);
        var dedupe = context.GetBool("dedupe", false);
        var loader = context.Get("loader", "any").ToLowerInvariant();
        var version = kind == ModrinthCategory.Mods ? context.Get("version").Trim() : "";

        var extra = kind switch
        {
            ModrinthCategory.Shaders => context.Get("target", "iris").ToLowerInvariant(),
            ModrinthCategory.ResourcePacks => context.Get("resolution", "16x").ToLowerInvariant(),
            _ => "",
        };

        return (loader, version, extra, compact, dedupe);
    }

    private static string Preview(IReadOnlyList<RepoRow> rows, bool compact)
    {
        var text = new StringBuilder();
        var index = 0;
        foreach (var row in rows)
        {
            if (index++ >= 5)
                break;
            if (text.Length > 0)
                text.Append("；");

            text.Append(compact
                ? row.Title
                : row.Title + " [" + row.Slug + "] " + row.Downloads + " 下载");
        }

        if (rows.Count > index)
            text.Append("；…");

        return text.ToString();
    }

    // ============================== 详情 ==============================

    private static async Task<CapabilityResult> DetailAsync(CapabilityContext context)
    {
        var slug = context.Get("slug").Trim();
        var required = RepoCheck.Required(slug, "slug");
        if (required is not null)
            return required;

        var format = context.Get("format", "txt").ToLowerInvariant();
        var cache = context.Get("cache", "auto").ToLowerInvariant();
        var includeVersions = context.GetBool("includeVersions", false);
        var includeGallery = context.GetBool("includeGallery", false);
        var includeBody = context.GetBool("includeBody", false);

        var bad = RepoCheck.Choice(format, RepoAxes.FormatValues, "format")
                  ?? RepoCheck.Choice(cache, CacheValues, "cache");
        if (bad is not null)
            return bad;

        if (context.DryRun)
            return CapabilityResult.Planned("将读取项目详情 " + slug + "（格式 " + format + "，缓存 " + cache
                                            + "；演练不发起网络请求）");

        if (cache == "offline")
            return CachedDetail(slug, format);

        var (doc, error) = await RepoNet
            .GetJsonAsync(RepoNet.Api("/project/" + Uri.EscapeDataString(slug)), context.Cancellation)
            .ConfigureAwait(false);
        if (doc is null)
            return error ?? CapabilityResult.Fail("NET_OFFLINE", "项目详情读取失败");

        using (doc)
        {
            var root = doc.RootElement;
            var title = RepoSearch.ReadString(root, "title");
            if (title.Length == 0)
                return CapabilityResult.Fail("REPO_NOT_FOUND", "项目不存在或已下架：" + slug);

            var description = RepoSearch.ReadString(root, "description");
            var projectType = RepoSearch.ReadString(root, "project_type");
            var downloads = ReadLong(root, "downloads");
            var followers = ReadLong(root, "followers");
            var updated = RepoSearch.ReadString(root, "updated");
            var published = RepoSearch.ReadString(root, "published");
            var license = root.TryGetProperty("license", out var licenseNode)
                ? RepoSearch.ReadString(licenseNode, "id")
                : "";
            var sourceUrl = RepoSearch.ReadString(root, "source_url");
            var gameVersions = ReadStringArray(root, "game_versions");
            var loaders = ReadStringArray(root, "loaders");

            var gallery = new List<string>();
            if (includeGallery && root.TryGetProperty("gallery", out var galleryNode)
                               && galleryNode.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in galleryNode.EnumerateArray())
                {
                    var url = RepoSearch.ReadString(item, "url");
                    if (url.Length > 0)
                        gallery.Add(url);
                }
            }

            var body = includeBody ? RepoSearch.ReadString(root, "body") : "";
            var versions = includeVersions ? gameVersions : "";
            var summary = "项目 " + title + " [" + slug + "] · " + projectType + " · 下载 "
                          + RepoAxes.Downloads(downloads) + " · 关注 " + followers
                          + " · 加载器 " + (loaders.Length == 0 ? "未知" : loaders)
                          + " · 许可 " + (license.Length == 0 ? "未标注" : license);

            if (format == "json")
            {
                var payload = JsonSerializer.Serialize(new
                {
                    slug,
                    title,
                    description,
                    projectType,
                    downloads,
                    followers,
                    license,
                    sourceUrl,
                    updated,
                    published,
                    loaders = loaders.Length == 0 ? Array.Empty<string>() : loaders.Split('/'),
                    gameVersions = versions.Length == 0 ? Array.Empty<string>() : versions.Split('/'),
                    gallery,
                    body,
                }, JsonOptions);
                return CapabilityResult.Success(summary + Environment.NewLine + payload);
            }

            var text = new StringBuilder(summary);
            text.AppendLine();
            text.AppendLine("简介：" + description);
            if (versions.Length > 0)
                text.AppendLine("支持版本：" + versions);
            if (gallery.Count > 0)
                text.AppendLine("画廊：" + string.Join(" , ", gallery));
            if (body.Length > 0)
                text.AppendLine("正文：" + (body.Length > 400 ? body[..400] + "…" : body));
            if (sourceUrl.Length > 0)
                text.AppendLine("源码：" + sourceUrl);

            return CapabilityResult.Success(text.ToString().TrimEnd());
        }
    }

    private static CapabilityResult CachedDetail(string slug, string format)
    {
        var row = RepoSession.LastRows
            .FirstOrDefault(r => string.Equals(r.Slug, slug, StringComparison.OrdinalIgnoreCase));
        if (row is null)
            return CapabilityResult.Fail("REPO_CACHE_MISS",
                "会话里没有 " + slug + " 的缓存记录，先用 repo.search* 检索一次，或把 cache 改成 auto");

        if (format == "json")
        {
            var payload = JsonSerializer.Serialize(new
            {
                slug = row.Slug,
                title = row.Title,
                description = row.Description,
                author = row.Author,
                downloads = row.Downloads,
                categories = row.Categories,
                kind = row.Kind,
            }, JsonOptions);
            return CapabilityResult.Success("项目 " + row.Title + "（缓存）" + Environment.NewLine + payload);
        }

        return CapabilityResult.Success("项目 " + row.Title + " [" + row.Slug + "]（缓存）· 作者 " + row.Author
                                        + " · 下载 " + row.Downloads + " · 分类 " + row.Categories
                                        + " · 简介 " + row.Description);
    }

    // ============================== 版本列表 ==============================

    private static async Task<CapabilityResult> VersionsAsync(CapabilityContext context)
    {
        var slug = context.Get("slug").Trim();
        var required = RepoCheck.Required(slug, "slug");
        if (required is not null)
            return required;

        var loader = context.Get("loader", "any").ToLowerInvariant();
        var channel = context.Get("channel", "release").ToLowerInvariant();
        var order = context.Get("order", "newest").ToLowerInvariant();
        var limit = RepoAxes.Limit(context.Get("limit", "20"));
        var withFiles = context.GetBool("withFiles", true);

        var bad = RepoCheck.Choice(loader, RepoAxes.LoaderValues, "loader")
                  ?? RepoCheck.Choice(channel, ChannelValues, "channel")
                  ?? RepoCheck.Choice(order, OrderValues, "order")
                  ?? RepoCheck.Choice(context.Get("limit", "20"), RepoAxes.LimitValues, "limit");
        if (bad is not null)
            return bad;

        if (context.DryRun)
            return CapabilityResult.Planned("将列出 " + slug + " 的 " + channel + " 版本（加载器 " + loader
                                            + "，最多 " + limit + " 条；演练不发起网络请求）");

        var url = RepoNet.Api("/project/" + Uri.EscapeDataString(slug) + "/version");
        var query = new List<string>();
        if (loader != "any")
            query.Add("loaders=" + Uri.EscapeDataString("[\"" + loader + "\"]"));
        var gameVersion = context.Get("version").Trim();
        if (gameVersion.Length > 0)
            query.Add("game_versions=" + Uri.EscapeDataString("[\"" + gameVersion + "\"]"));
        if (query.Count > 0)
            url += "?" + string.Join("&", query);

        var (doc, error) = await RepoNet.GetJsonAsync(url, context.Cancellation).ConfigureAwait(false);
        if (doc is null)
            return error ?? CapabilityResult.Fail("NET_OFFLINE", "版本列表读取失败");

        var rows = new List<RepoVersionRow>();
        using (doc)
        {
            if (doc.RootElement.ValueKind != JsonValueKind.Array)
                return CapabilityResult.Fail("REPO_BAD_JSON", "版本接口返回的不是数组");

            foreach (var version in doc.RootElement.EnumerateArray())
            {
                var type = RepoSearch.ReadString(version, "version_type");
                if (channel != "all" && !string.Equals(type, channel, StringComparison.OrdinalIgnoreCase))
                    continue;

                var fileName = "";
                var sha1 = "";
                var size = -1L;
                if (version.TryGetProperty("files", out var files) && files.ValueKind == JsonValueKind.Array)
                    ReadPrimaryFile(files, ref fileName, ref sha1, ref size);

                rows.Add(new RepoVersionRow(
                    RepoSearch.ReadString(version, "version_number"),
                    type,
                    ReadStringArray(version, "game_versions"),
                    ReadStringArray(version, "loaders"),
                    fileName,
                    sha1,
                    size,
                    RepoSearch.ReadString(version, "date_published")));
            }
        }

        var ordered = order == "oldest"
            ? rows.OrderBy(r => r.Published, StringComparer.Ordinal).ToList()
            : rows.OrderByDescending(r => r.Published, StringComparer.Ordinal).ToList();

        var taken = ordered.Take(limit).ToList();
        RepoSession.RecordVersions(taken);

        if (taken.Count == 0)
            return CapabilityResult.Success("项目 " + slug + " 没有符合条件（加载器 " + loader
                                            + "，通道 " + channel + "）的版本");

        var text = withFiles
            ? RepoFormat.Versions(taken, "txt")
            : string.Join(Environment.NewLine, taken.Select(v => v.VersionNumber + "  " + v.Channel + "  " + v.Loaders));

        return CapabilityResult.Success("项目 " + slug + " 共 " + taken.Count + " 个版本（"
                                        + channel + " / " + loader + "，按 " + order + "）："
                                        + Environment.NewLine + text.TrimEnd());
    }

    private static void ReadPrimaryFile(JsonElement files, ref string fileName, ref string sha1, ref long size)
    {
        JsonElement? fallback = null;
        foreach (var file in files.EnumerateArray())
        {
            fallback ??= file;
            var primary = file.TryGetProperty("primary", out var flag) && flag.ValueKind == JsonValueKind.True;
            if (!primary)
                continue;

            CopyFileFields(file, ref fileName, ref sha1, ref size);
            return;
        }

        if (fallback is { } node)
            CopyFileFields(node, ref fileName, ref sha1, ref size);
    }

    private static void CopyFileFields(JsonElement file, ref string fileName, ref string sha1, ref long size)
    {
        fileName = RepoSearch.ReadString(file, "filename");
        size = file.TryGetProperty("size", out var sizeNode) && sizeNode.TryGetInt64(out var parsed) ? parsed : -1;
        sha1 = file.TryGetProperty("hashes", out var hashes) ? RepoSearch.ReadString(hashes, "sha1") : "";
    }

    // ============================== 分类表 ==============================

    private static async Task<CapabilityResult> CategoriesAsync(CapabilityContext context)
    {
        var kind = context.Get("kind", "mods").ToLowerInvariant();
        var format = context.Get("format", "txt").ToLowerInvariant();
        var group = context.Get("group", "all").ToLowerInvariant();
        var sort = context.Get("sort", "name").ToLowerInvariant();
        var icon = context.GetBool("icon", false);

        var bad = RepoCheck.Choice(kind, new[] { "mods", "shaders", "packs", "modpacks" }, "kind")
                  ?? RepoCheck.Choice(format, RepoAxes.FormatValues, "format")
                  ?? RepoCheck.Choice(group, GroupValues, "group")
                  ?? RepoCheck.Choice(sort, new[] { "name", "project" }, "sort");
        if (bad is not null)
            return bad;

        if (context.DryRun)
            return CapabilityResult.Planned("将读取 " + kind + " 的分类表（分组 " + group + "，排序 " + sort
                                            + "；演练不发起网络请求）");

        var (doc, error) = await RepoNet.GetJsonAsync(RepoNet.Api("/tag/category"), context.Cancellation)
            .ConfigureAwait(false);
        if (doc is null)
            return error ?? CapabilityResult.Fail("NET_OFFLINE", "分类表读取失败");

        var projectType = RepoFacets.KindTag(RepoFacets.CategoryOf(kind)).Replace("project_type:", "");
        var entries = new List<(string Name, string ProjectType, string Header, string Icon)>();

        using (doc)
        {
            if (doc.RootElement.ValueKind != JsonValueKind.Array)
                return CapabilityResult.Fail("REPO_BAD_JSON", "分类接口返回的不是数组");

            foreach (var item in doc.RootElement.EnumerateArray())
            {
                var type = RepoSearch.ReadString(item, "project_type");
                if (!string.Equals(type, projectType, StringComparison.OrdinalIgnoreCase))
                    continue;

                var name = RepoSearch.ReadString(item, "name");
                if (name.Length == 0)
                    continue;

                entries.Add((name, type, RepoSearch.ReadString(item, "header"),
                    RepoSearch.ReadString(item, "icon")));
            }
        }

        if (group == "loader")
            entries = entries.Where(e => IsLoaderTag(e.Name)).ToList();

        var ordered = sort == "project"
            ? entries.OrderBy(e => e.ProjectType, StringComparer.OrdinalIgnoreCase)
                .ThenBy(e => e.Name, StringComparer.OrdinalIgnoreCase).ToList()
            : entries.OrderBy(e => e.Name, StringComparer.OrdinalIgnoreCase).ToList();

        if (ordered.Count == 0)
            return CapabilityResult.Success("分类表里没有 " + kind + " 的 " + group + " 分类");

        var body = format switch
        {
            "json" => JsonSerializer.Serialize(new
            {
                kind,
                total = ordered.Count,
                categories = ordered.Select(e => new
                {
                    name = e.Name,
                    projectType = e.ProjectType,
                    header = e.Header,
                    icon = icon ? e.Icon : "",
                }),
            }, JsonOptions),
            "csv" => RenderCategoryCsv(ordered, icon),
            _ => string.Join(" / ", ordered.Select(e => e.Name)),
        };

        return CapabilityResult.Success("分类表 " + kind + " · 分组 " + group + " · " + ordered.Count + " 条："
                                        + Environment.NewLine + body);
    }

    private static string RenderCategoryCsv(List<(string Name, string ProjectType, string Header, string Icon)> rows,
        bool icon)
    {
        var text = new StringBuilder();
        text.AppendLine(icon ? "name,projectType,header,icon" : "name,projectType,header");
        foreach (var row in rows)
        {
            var line = row.Name + "," + row.ProjectType + "," + row.Header.Replace(",", " ");
            text.AppendLine(icon ? line + "," + row.Icon : line);
        }

        return text.ToString().TrimEnd();
    }

    private static bool IsLoaderTag(string name)
        => name is "fabric" or "forge" or "neoforge" or "quilt" or "bukkit" or "paper" or "purpur"
            or "spigot" or "sponge" or "bungeecord" or "velocity" or "folia" or "iris" or "optifine";

    // ============================== 本地排序 ==============================

    private static CapabilityResult Sort(CapabilityContext context)
    {
        var sort = context.Get("sort", "downloads").ToLowerInvariant();
        var order = context.Get("order", "desc").ToLowerInvariant();
        var format = context.Get("format", "txt").ToLowerInvariant();
        var limit = RepoAxes.Limit(context.Get("limit", "20"));
        var stable = context.GetBool("stable", true);

        var bad = RepoCheck.Choice(sort, RepoAxes.SortValues, "sort")
                  ?? RepoCheck.Choice(order, new[] { "desc", "asc" }, "order")
                  ?? RepoCheck.Choice(format, RepoAxes.FormatValues, "format")
                  ?? RepoCheck.Choice(context.Get("limit", "20"), RepoAxes.LimitValues, "limit");
        if (bad is not null)
            return bad;

        var rows = RepoSession.LastRows;
        if (rows.Count == 0)
            return CapabilityResult.Fail("REPO_EMPTY", "会话里还没有检索结果，先跑一次 repo.search* 再排序");

        var note = "";
        IOrderedEnumerable<RepoRow> ordered;

        switch (sort)
        {
            case "downloads":
                ordered = order == "asc"
                    ? rows.OrderBy(DownloadCount)
                    : rows.OrderByDescending(DownloadCount);
                break;
            case "updated":
            case "newest":
                note = "（检索结果不带发布时间戳，" + sort + " 按下载量回退；要看真实时间请用 repo.versions）";
                ordered = order == "asc"
                    ? rows.OrderBy(DownloadCount)
                    : rows.OrderByDescending(DownloadCount);
                break;
            default:
                ordered = order == "asc"
                    ? rows.OrderBy(r => r.Title, StringComparer.OrdinalIgnoreCase)
                    : rows.OrderByDescending(r => r.Title, StringComparer.OrdinalIgnoreCase);
                break;
        }

        var sorted = (stable ? ordered.ThenBy(r => r.Title, StringComparer.OrdinalIgnoreCase) : ordered)
            .Take(limit)
            .ToList();

        RepoSession.ReplaceRows(sorted);

        return CapabilityResult.Success("已按 " + sort + " / " + order + " 重排 " + sorted.Count + " 条" + note + "："
                                        + Environment.NewLine + RepoFormat.Rows(sorted, format).TrimEnd());
    }

    private static long DownloadCount(RepoRow row)
    {
        var text = row.Downloads;
        if (text.Length == 0)
            return 0;

        var multiplier = 1.0;
        if (text.EndsWith('M'))
        {
            multiplier = 1_000_000;
            text = text[..^1];
        }
        else if (text.EndsWith('k'))
        {
            multiplier = 1_000;
            text = text[..^1];
        }

        return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value)
            ? (long)(value * multiplier)
            : 0;
    }

    private static long ReadLong(JsonElement item, string name)
        => item.TryGetProperty(name, out var node) && node.TryGetInt64(out var value) ? value : 0;

    private static string ReadStringArray(JsonElement item, string name)
    {
        if (!item.TryGetProperty(name, out var node) || node.ValueKind != JsonValueKind.Array)
            return "";

        var parts = new List<string>();
        foreach (var value in node.EnumerateArray())
        {
            if (value.ValueKind != JsonValueKind.String)
                continue;
            var text = value.GetString();
            if (!string.IsNullOrEmpty(text))
                parts.Add(text);
        }

        return string.Join("/", parts);
    }
}
