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
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using SL.Core.Boot;
using SL.Core.Net;

namespace SL.Core.Capabilities.Executors;

/// <summary>
/// 仓库域的参数轴取值：30 个能力共用同一套取值表，
/// 界面下拉、命令行补全与功能点生成器读到的永远是同一份定义。
/// </summary>
internal static class RepoAxes
{
    /// <summary>排序轴：relevance / downloads / updated / newest。</summary>
    public static readonly IReadOnlyList<string> SortValues = new[] { "relevance", "downloads", "updated", "newest" };

    /// <summary>加载器轴：四种主流加载器加“不限”。</summary>
    public static readonly IReadOnlyList<string> LoaderValues = new[] { "fabric", "forge", "neoforge", "quilt", "any" };

    /// <summary>每页条数轴。</summary>
    public static readonly IReadOnlyList<string> LimitValues = new[] { "10", "20", "50" };

    /// <summary>偏移轴。</summary>
    public static readonly IReadOnlyList<string> OffsetValues = new[] { "0", "20", "40" };

    /// <summary>镜像策略轴。</summary>
    public static readonly IReadOnlyList<string> MirrorValues = new[] { "auto", "official", "bmclapi" };

    /// <summary>导出格式轴。</summary>
    public static readonly IReadOnlyList<string> FormatValues = new[] { "txt", "json", "csv" };

    /// <summary>安装目标轴（同时决定落盘子目录）。</summary>
    public static readonly IReadOnlyList<string> TargetValues = new[] { "mods", "shaderpacks", "resourcepacks", "modpacks" };

    /// <summary>校验策略轴。</summary>
    public static readonly IReadOnlyList<string> VerifyValues = new[] { "sha1", "none" };

    /// <summary>覆盖策略轴。</summary>
    public static readonly IReadOnlyList<string> OverwriteValues = new[] { "replace", "skip" };

    /// <summary>索引名：Modrinth 的 index 参数（比 <see cref="ModrinthSort"/> 多三种）。</summary>
    public static string IndexOf(string sort) => sort switch
    {
        "downloads" => "downloads",
        "updated" => "updated",
        "newest" => "newest",
        _ => "relevance",
    };

    /// <summary>项目自带的两种排序枚举；其余索引只能用扩展请求。</summary>
    public static ModrinthSort ToSortEnum(string sort)
        => string.Equals(sort, "downloads", StringComparison.OrdinalIgnoreCase)
            ? ModrinthSort.Downloads
            : ModrinthSort.Relevance;

    /// <summary>每页条数：夹在 1-50，空值回落到 <see cref="Modrinth.PageSize"/>。</summary>
    public static int Limit(string raw)
        => int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value)
            ? Math.Clamp(value, 1, 50)
            : Modrinth.PageSize;

    /// <summary>偏移：负数按 0 处理。</summary>
    public static int Offset(string raw)
        => int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value)
            ? Math.Max(0, value)
            : 0;

    /// <summary>取值是否在轴内（不区分大小写）。</summary>
    public static bool Has(IReadOnlyList<string> options, string value)
        => options.Contains(value, StringComparer.OrdinalIgnoreCase);

    /// <summary>把数字格式化成“1.2M / 34.5k / 987”这种可读文本。</summary>
    public static string Downloads(long downloads) => downloads switch
    {
        >= 1_000_000 => (downloads / 1_000_000.0).ToString("F1", CultureInfo.InvariantCulture) + "M",
        >= 1_000 => (downloads / 1_000.0).ToString("F1", CultureInfo.InvariantCulture) + "k",
        _ => downloads.ToString(CultureInfo.InvariantCulture),
    };

    /// <summary>字节数的可读文本。</summary>
    public static string Size(long bytes) => bytes switch
    {
        < 0 => "未知",
        >= 1 << 20 => (bytes / (1024.0 * 1024.0)).ToString("F1", CultureInfo.InvariantCulture) + " MB",
        _ => (bytes / 1024.0).ToString("F0", CultureInfo.InvariantCulture) + " KB",
    };
}

/// <summary>参数取值校验：返回 null 表示通过，否则返回可直接回给调用方的失败结果。</summary>
internal static class RepoCheck
{
    /// <summary>有限取值参数校验。</summary>
    public static CapabilityResult? Choice(string value, IReadOnlyList<string> options, string name)
        => RepoAxes.Has(options, value)
            ? null
            : CapabilityResult.Fail("REPO_BAD_ARG", "参数 " + name + " 取值非法：" + value);

    /// <summary>必填文本参数校验。</summary>
    public static CapabilityResult? Required(string value, string name)
        => value.Trim().Length > 0
            ? null
            : CapabilityResult.Fail("REPO_BAD_ARG", "缺少必填参数：" + name);
}

/// <summary>Modrinth 检索用的 facets 与分类映射。</summary>
internal static class RepoFacets
{
    /// <summary>按分类拼 facets：项目类型 + 加载器/附加分类 + 游戏版本（仅模组）。</summary>
    public static string Build(ModrinthCategory kind, string loader, string gameVersion, string extra)
    {
        var tags = new List<string> { KindTag(kind) };

        if (kind is ModrinthCategory.Mods or ModrinthCategory.Modpacks
            && loader.Length > 0 && !string.Equals(loader, "any", StringComparison.OrdinalIgnoreCase))
            tags.Add("categories:" + loader);

        if (extra.Length > 0)
            tags.Add("categories:" + extra);

        if (kind == ModrinthCategory.Mods && gameVersion.Length > 0)
            tags.Add("versions:" + gameVersion);

        var parts = tags.Select(tag => "[\"" + tag + "\"]");
        return "[" + string.Join(",", parts) + "]";
    }

    /// <summary>项目类型 facet。</summary>
    public static string KindTag(ModrinthCategory kind) => kind switch
    {
        ModrinthCategory.Shaders => "project_type:shader",
        ModrinthCategory.ResourcePacks => "project_type:resourcepack",
        ModrinthCategory.Modpacks => "project_type:modpack",
        _ => "project_type:mod",
    };

    /// <summary>检索分类名 → 枚举。</summary>
    public static ModrinthCategory CategoryOf(string kind) => kind.ToLowerInvariant() switch
    {
        "shaders" => ModrinthCategory.Shaders,
        "packs" => ModrinthCategory.ResourcePacks,
        "modpacks" => ModrinthCategory.Modpacks,
        _ => ModrinthCategory.Mods,
    };

    /// <summary>安装目标名 → 枚举（<see cref="ModrinthCategory"/> 同时决定落盘子目录）。</summary>
    public static ModrinthCategory CategoryOfTarget(string target) => target.ToLowerInvariant() switch
    {
        "shaderpacks" => ModrinthCategory.Shaders,
        "resourcepacks" => ModrinthCategory.ResourcePacks,
        "modpacks" => ModrinthCategory.Modpacks,
        _ => ModrinthCategory.Mods,
    };

    /// <summary>枚举 → 落盘子目录名。</summary>
    public static string DirOf(ModrinthCategory kind) => kind switch
    {
        ModrinthCategory.Shaders => "shaderpacks",
        ModrinthCategory.ResourcePacks => "resourcepacks",
        ModrinthCategory.Modpacks => "modpack",
        _ => "mods",
    };

    /// <summary>枚举 → 中文名。</summary>
    public static string LabelOf(ModrinthCategory kind) => kind switch
    {
        ModrinthCategory.Shaders => "光影",
        ModrinthCategory.ResourcePacks => "资源包",
        ModrinthCategory.Modpacks => "整合包",
        _ => "模组",
    };
}

/// <summary>一条检索结果（仓库行）：导出、摘要、二次筛选都基于它。</summary>
internal sealed record RepoRow(
    string Slug,
    string Title,
    string Description,
    string Author,
    string Downloads,
    string Categories,
    string Kind);

/// <summary>一条版本记录（repo.versions 抓取，repo.filterVersion 二次筛选）。</summary>
internal sealed record RepoVersionRow(
    string VersionNumber,
    string Channel,
    string GameVersions,
    string Loaders,
    string FileName,
    string Sha1,
    long Size,
    string Published);

/// <summary>
/// 仓库域的会话状态：离线模式、镜像策略、最近一次检索结果与计数器。
/// AppConfig 不在本域可改范围内，因此这些值只存在于内存里，进程退出即失效。
/// </summary>
internal static class RepoSession
{
    private static readonly object Gate = new();

    private static string _offlineMode = "auto";
    private static string _cacheTtl = "1h";
    private static string _mirror = "auto";
    private static List<RepoRow> _lastRows = new();
    private static List<RepoVersionRow> _lastVersions = new();
    private static string _lastQuery = "";
    private static string _lastSort = "relevance";
    private static string _lastKind = "mods";
    private static DateTimeOffset _lastAt = DateTimeOffset.MinValue;
    private static int _searches;
    private static int _installs;
    private static int _failures;
    private static long _installedBytes;

    /// <summary>离线模式：auto / force / never。</summary>
    public static string OfflineMode
    {
        get { lock (Gate) return _offlineMode; }
    }

    /// <summary>离线缓存有效期。</summary>
    public static string CacheTtl
    {
        get { lock (Gate) return _cacheTtl; }
    }

    /// <summary>镜像策略：auto / official / bmclapi。</summary>
    public static string Mirror
    {
        get { lock (Gate) return _mirror; }
    }

    /// <summary>force 时任何出网能力都直接返回 NET_OFFLINE。</summary>
    public static bool IsForceOffline
        => string.Equals(OfflineMode, "force", StringComparison.OrdinalIgnoreCase);

    /// <summary>最近一次检索结果。</summary>
    public static IReadOnlyList<RepoRow> LastRows
    {
        get { lock (Gate) return _lastRows.ToList(); }
    }

    /// <summary>最近一次版本列表。</summary>
    public static IReadOnlyList<RepoVersionRow> LastVersions
    {
        get { lock (Gate) return _lastVersions.ToList(); }
    }

    /// <summary>最近一次检索关键字。</summary>
    public static string LastQuery
    {
        get { lock (Gate) return _lastQuery; }
    }

    /// <summary>最近一次检索排序。</summary>
    public static string LastSort
    {
        get { lock (Gate) return _lastSort; }
    }

    /// <summary>最近一次检索分类。</summary>
    public static string LastKind
    {
        get { lock (Gate) return _lastKind; }
    }

    /// <summary>最近一次检索时间。</summary>
    public static DateTimeOffset LastAt
    {
        get { lock (Gate) return _lastAt; }
    }

    public static int Searches
    {
        get { lock (Gate) return _searches; }
    }

    public static int Installs
    {
        get { lock (Gate) return _installs; }
    }

    public static int Failures
    {
        get { lock (Gate) return _failures; }
    }

    public static long InstalledBytes
    {
        get { lock (Gate) return _installedBytes; }
    }

    /// <summary>写入离线策略。</summary>
    public static void SetOffline(string mode, string ttl)
    {
        lock (Gate)
        {
            _offlineMode = mode;
            _cacheTtl = ttl;
        }
    }

    /// <summary>写入镜像策略。</summary>
    public static void SetMirror(string mirror)
    {
        lock (Gate)
        {
            _mirror = mirror;
        }
    }

    /// <summary>记一次检索结果。</summary>
    public static void RecordRows(IReadOnlyList<RepoRow> rows, string query, string sort, string kind)
    {
        lock (Gate)
        {
            _lastRows = rows.ToList();
            _lastQuery = query;
            _lastSort = sort;
            _lastKind = kind;
            _lastAt = DateTimeOffset.Now;
            _searches++;
        }
    }

    /// <summary>整表替换最近检索结果（二次排序 / 过滤回写，不增加检索计数）。</summary>
    public static void ReplaceRows(IReadOnlyList<RepoRow> rows)
    {
        lock (Gate)
        {
            _lastRows = rows.ToList();
        }
    }

    /// <summary>整表替换最近版本列表（二次过滤回写）。</summary>
    public static void ReplaceVersions(IReadOnlyList<RepoVersionRow> rows)
    {
        lock (Gate)
        {
            _lastVersions = rows.ToList();
        }
    }

    /// <summary>记一次版本列表。</summary>
    public static void RecordVersions(IReadOnlyList<RepoVersionRow> rows)
    {
        lock (Gate)
        {
            _lastVersions = rows.ToList();
        }
    }

    /// <summary>记一次安装（成功与否都计数，失败另计）。</summary>
    public static void RecordInstall(long bytes, bool ok)
    {
        lock (Gate)
        {
            if (ok)
            {
                _installs++;
                _installedBytes += Math.Max(0, bytes);
            }
            else
            {
                _failures++;
            }
        }
    }
}

/// <summary>
/// 仓库域唯一的出网入口：8 秒硬超时 + 全异常兜底。
/// 任何失败都变成 NET_TIMEOUT / NET_OFFLINE / REPO_BAD_JSON，不会把异常抛给执行器。
/// </summary>
internal static class RepoNet
{
    /// <summary>硬超时上限（秒），与 net.* 域保持一致。</summary>
    public const int TimeoutSeconds = 8;

    private const string ApiBase = "https://api.modrinth.com/v2";

    /// <summary>拼出接口地址。</summary>
    public static string Api(string path) => ApiBase + path;

    /// <summary>GET 一个 JSON 文档；调用方负责 Dispose 返回的文档。</summary>
    public static async Task<(JsonDocument? Doc, CapabilityResult? Error)> GetJsonAsync(
        string url, CancellationToken cancellation)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        timeout.CancelAfter(TimeSpan.FromSeconds(TimeoutSeconds));

        try
        {
            using var client = NetSession.CreateClient(honorProxy: true);
            using var response = await client
                .GetAsync(url, HttpCompletionOption.ResponseHeadersRead, timeout.Token)
                .ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
                return (null, CapabilityResult.Fail("NET_OFFLINE",
                    "接口返回 HTTP " + (int)response.StatusCode + "：" + url));

            await using var stream = await response.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false);
            var doc = await JsonDocument.ParseAsync(stream, cancellationToken: timeout.Token).ConfigureAwait(false);
            return (doc, null);
        }
        catch (JsonException ex)
        {
            return (null, CapabilityResult.Fail("REPO_BAD_JSON", "响应不是合法 JSON：" + ex.Message));
        }
        catch (Exception ex)
        {
            return (null, Map(ex, cancellation, "请求 " + ShortUrl(url)));
        }
    }

    /// <summary>GET 一个二进制文件（8 秒内必须完成，否则按超时失败）。</summary>
    public static async Task<(byte[]? Bytes, CapabilityResult? Error)> GetBytesAsync(
        string url, CancellationToken cancellation)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        timeout.CancelAfter(TimeSpan.FromSeconds(TimeoutSeconds));

        try
        {
            using var client = NetSession.CreateClient(honorProxy: true);
            using var response = await client
                .GetAsync(url, HttpCompletionOption.ResponseHeadersRead, timeout.Token)
                .ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
                return (null, CapabilityResult.Fail("NET_OFFLINE",
                    "下载返回 HTTP " + (int)response.StatusCode + "：" + ShortUrl(url)));

            var bytes = await response.Content.ReadAsByteArrayAsync(timeout.Token).ConfigureAwait(false);
            return (bytes, null);
        }
        catch (Exception ex)
        {
            return (null, Map(ex, cancellation, "下载 " + ShortUrl(url)));
        }
    }

    /// <summary>把任意异常翻译成统一结果（区分“用户取消”与“超时”）。</summary>
    public static CapabilityResult Map(Exception ex, CancellationToken cancellation, string what)
    {
        if (ex is OperationCanceledException)
        {
            return cancellation.IsCancellationRequested
                ? CapabilityResult.Fail("CAP_CANCELLED", "操作已取消")
                : CapabilityResult.Fail("NET_TIMEOUT", what + " 超时（>" + TimeoutSeconds + " 秒）");
        }

        return CapabilityResult.Fail("NET_OFFLINE", what + " 失败：" + ex.Message);
    }

    /// <summary>URL 太长，日志里只留主机 + 前 48 个字符。</summary>
    private static string ShortUrl(string url)
    {
        if (Uri.TryCreate(url, UriKind.Absolute, out var uri))
            return uri.Host + uri.AbsolutePath;
        return url.Length <= 48 ? url : url[..48] + "…";
    }
}

/// <summary>仓库域的本地文件小工具：SHA-1 与目录拼接。</summary>
internal static class RepoFiles
{
    /// <summary>计算文件的 SHA-1（小写十六进制）；读不到返回 null。</summary>
    public static string? HashSha1(string path)
    {
        try
        {
            if (!File.Exists(path))
                return null;

            using var stream = File.OpenRead(path);
            return Convert.ToHexString(SHA1.HashData(stream)).ToLowerInvariant();
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>按安装目标算出落盘目录：实例为空时落到 downloads 暂存区。</summary>
    public static string TargetDirectory(string target, string instance)
    {
        var dir = RepoFacets.DirOf(RepoFacets.CategoryOfTarget(target));
        return instance.Length > 0
            ? Path.Combine(Runtime.InstancesDir, instance, dir)
            : Path.Combine(Runtime.Root, "downloads", dir);
    }

    /// <summary>把文本写到文件（先写临时文件再整体替换），返回绝对路径。</summary>
    public static string WriteText(string path, string content, bool overwrite)
    {
        var full = Path.GetFullPath(path);
        var dir = Path.GetDirectoryName(full);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        if (!overwrite && File.Exists(full))
            return full;

        var tmp = full + ".tmp";
        File.WriteAllText(tmp, content, new UTF8Encoding(false));
        File.Move(tmp, full, overwrite: true);
        return full;
    }
}

/// <summary>检索结果的三种文本形态：txt / json / csv。</summary>
internal static class RepoFormat
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>按格式渲染检索结果。</summary>
    public static string Rows(IReadOnlyList<RepoRow> rows, string format) => format.ToLowerInvariant() switch
    {
        "json" => JsonSerializer.Serialize(
            new
            {
                total = rows.Count,
                rows = rows.Select(r => new
                {
                    slug = r.Slug,
                    title = r.Title,
                    author = r.Author,
                    downloads = r.Downloads,
                    kind = r.Kind,
                    categories = r.Categories,
                    description = r.Description,
                }),
            }, JsonOptions),
        "csv" => RowsCsv(rows),
        _ => RowsTxt(rows),
    };

    /// <summary>按格式渲染版本列表。</summary>
    public static string Versions(IReadOnlyList<RepoVersionRow> rows, string format) => format.ToLowerInvariant() switch
    {
        "json" => JsonSerializer.Serialize(
            new
            {
                total = rows.Count,
                versions = rows.Select(v => new
                {
                    version = v.VersionNumber,
                    channel = v.Channel,
                    gameVersions = v.GameVersions,
                    loaders = v.Loaders,
                    fileName = v.FileName,
                    sha1 = v.Sha1,
                    size = v.Size,
                    published = v.Published,
                }),
            }, JsonOptions),
        "csv" => VersionsCsv(rows),
        _ => VersionsTxt(rows),
    };

    /// <summary>格式对应的文件扩展名。</summary>
    public static string Extension(string format) => format.ToLowerInvariant() switch
    {
        "json" => "json",
        "csv" => "csv",
        _ => "txt",
    };

    private static string RowsTxt(IReadOnlyList<RepoRow> rows)
    {
        var builder = new StringBuilder();
        foreach (var row in rows)
            builder.AppendLine(row.Title + "  [" + row.Slug + "]  " + row.Author
                               + "  下载 " + row.Downloads + "  " + row.Categories);

        return builder.ToString();
    }

    private static string RowsCsv(IReadOnlyList<RepoRow> rows)
    {
        var builder = new StringBuilder();
        builder.AppendLine("slug,title,author,downloads,kind,categories,description");
        foreach (var row in rows)
        {
            builder.AppendLine(string.Join(",",
                new[] { row.Slug, row.Title, row.Author, row.Downloads, row.Kind, row.Categories, row.Description }
                    .Select(CsvField)));
        }

        return builder.ToString();
    }

    private static string VersionsTxt(IReadOnlyList<RepoVersionRow> rows)
    {
        var builder = new StringBuilder();
        foreach (var row in rows)
            builder.AppendLine(row.VersionNumber + "  " + row.Channel + "  " + row.Loaders
                               + "  " + row.FileName + "  " + RepoAxes.Size(row.Size) + "  " + row.Published);

        return builder.ToString();
    }

    private static string VersionsCsv(IReadOnlyList<RepoVersionRow> rows)
    {
        var builder = new StringBuilder();
        builder.AppendLine("version,channel,gameVersions,loaders,fileName,sha1,size,published");
        foreach (var row in rows)
        {
            builder.AppendLine(string.Join(",",
                new[]
                {
                    row.VersionNumber, row.Channel, row.GameVersions, row.Loaders,
                    row.FileName, row.Sha1, row.Size.ToString(CultureInfo.InvariantCulture), row.Published,
                }.Select(CsvField)));
        }

        return builder.ToString();
    }

    private static string CsvField(string value)
        => value.IndexOfAny(new[] { ',', '"', '\n', '\r' }) >= 0
            ? "\"" + value.Replace("\"", "\"\"") + "\""
            : value;
}

/// <summary>
/// 检索内核：标准页走项目自带的 <see cref="Modrinth"/> 客户端，
/// limit &gt; 20 或排序为 updated / newest 时走扩展请求，保证四个排序轴都真正生效。
/// </summary>
internal static class RepoSearch
{
    /// <summary>按分类检索；返回结果行或可直接回给调用方的失败。</summary>
    public static async Task<(IReadOnlyList<RepoRow>? Rows, CapabilityResult? Error)> FindAsync(
        ModrinthCategory kind,
        string query,
        string loader,
        string gameVersion,
        string extraCategory,
        string sort,
        int limit,
        int offset,
        CancellationToken cancellation)
    {
        if (RepoSession.IsForceOffline)
            return (null, CapabilityResult.Fail("NET_OFFLINE",
                "离线模式为 force，已跳过网络检索（用 repo.offline 改回 auto）"));

        var facets = RepoFacets.Build(kind, loader, gameVersion, extraCategory);
        var index = RepoAxes.IndexOf(sort);

        if (limit <= Modrinth.PageSize && index is "relevance" or "downloads")
            return await StandardAsync(kind, query, facets, sort, limit, offset, cancellation).ConfigureAwait(false);

        return await ExtendedAsync(kind, query, facets, index, limit, offset, cancellation).ConfigureAwait(false);
    }

    // ------------------------------------------------------------ 标准页

    private static async Task<(IReadOnlyList<RepoRow>? Rows, CapabilityResult? Error)> StandardAsync(
        ModrinthCategory kind, string query, string facets, string sort, int limit, int offset,
        CancellationToken cancellation)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        timeout.CancelAfter(TimeSpan.FromSeconds(RepoNet.TimeoutSeconds));

        try
        {
            var hits = kind == ModrinthCategory.Modpacks
                       && !facets.Contains("categories:", StringComparison.Ordinal)
                ? await Modrinth.SearchModpacksAsync(query, RepoAxes.ToSortEnum(sort), offset, timeout.Token)
                    .ConfigureAwait(false)
                : await Modrinth.SearchByFacetsAsync(query, facets, RepoAxes.ToSortEnum(sort), offset, timeout.Token)
                    .ConfigureAwait(false);

            var rows = hits.Take(limit)
                .Select(hit => new RepoRow(hit.Slug, hit.Title, hit.Description, hit.Author,
                    hit.DownloadsText, string.Join("/", hit.Categories), RepoFacets.DirOf(kind)))
                .ToList();

            return (rows, null);
        }
        catch (Exception ex)
        {
            return (null, RepoNet.Map(ex, cancellation, "检索 Modrinth"));
        }
    }

    // ------------------------------------------------------------ 扩展请求

    private static async Task<(IReadOnlyList<RepoRow>? Rows, CapabilityResult? Error)> ExtendedAsync(
        ModrinthCategory kind, string query, string facets, string index, int limit, int offset,
        CancellationToken cancellation)
    {
        var url = RepoNet.Api("/search?limit=" + limit.ToString(CultureInfo.InvariantCulture)
                              + "&index=" + index
                              + "&offset=" + offset.ToString(CultureInfo.InvariantCulture)
                              + "&display=irrelevant"
                              + "&query=" + Uri.EscapeDataString(query)
                              + "&facets=" + Uri.EscapeDataString(facets));

        var (doc, error) = await RepoNet.GetJsonAsync(url, cancellation).ConfigureAwait(false);
        if (doc is null)
            return (null, error ?? CapabilityResult.Fail("NET_OFFLINE", "检索失败"));

        using (doc)
        {
            return (ParseHits(doc.RootElement, kind), null);
        }
    }

    private static List<RepoRow> ParseHits(JsonElement root, ModrinthCategory kind)
    {
        var rows = new List<RepoRow>();
        if (!root.TryGetProperty("hits", out var hits) || hits.ValueKind != JsonValueKind.Array)
            return rows;

        foreach (var hit in hits.EnumerateArray())
        {
            if (hit.ValueKind != JsonValueKind.Object)
                continue;

            var categories = new List<string>();
            if (hit.TryGetProperty("categories", out var array) && array.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in array.EnumerateArray())
                {
                    if (item.ValueKind != JsonValueKind.String)
                        continue;

                    var tag = item.GetString();
                    if (!string.IsNullOrEmpty(tag) && categories.Count < 3)
                        categories.Add(tag);
                }
            }

            var downloads = hit.TryGetProperty("downloads", out var value) && value.TryGetInt64(out var count)
                ? count
                : 0;

            rows.Add(new RepoRow(
                ReadString(hit, "slug"),
                ReadString(hit, "title"),
                ReadString(hit, "description"),
                ReadString(hit, "author"),
                RepoAxes.Downloads(downloads),
                string.Join("/", categories),
                RepoFacets.DirOf(kind)));
        }

        return rows;
    }

    /// <summary>读一个字符串字段，缺失时返回空串。</summary>
    public static string ReadString(JsonElement item, string name)
        => item.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? ""
            : "";
}
