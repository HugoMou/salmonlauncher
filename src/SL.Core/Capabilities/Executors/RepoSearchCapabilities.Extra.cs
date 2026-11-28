// 仓库域落地实现：源清单增删改查、同步探测、检索（普通/高级/按仓库）、
// 版本与依赖查询、下载安装。
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using SL.Core.Boot;
using SL.Core.Capabilities;
using SL.Core.Net;
using SL.Core.Instances;

namespace SL.Core.Capabilities.Executors;

public sealed partial class RepoSearchCapabilities
{
    /// <summary>自定义仓库清单落盘文件。</summary>
    private static string SourceFile => Path.Combine(Runtime.Root, "repo", "sources.json");

    // ------------------------------------------------------------ 源清单

    private static CapabilityResult AddSource(CapabilityContext context)
    {
        var name = context.Get("name").Trim();
        if (name.Length == 0)
            return CapabilityResult.Fail("REPO_NO_NAME", "缺少 name：仓库名称");

        var type = context.Get("type", "modrinth").ToLowerInvariant();
        if (type is not ("modrinth" or "curseforge" or "custom"))
            return SettingsGuard.BadArg("type", type, new[] { "modrinth", "curseforge", "custom" });

        var url = context.Get("url").Trim();
        if (type == "custom")
        {
            if (url.Length == 0)
                return CapabilityResult.Fail("REPO_NO_URL", "自定义仓库必须给 url");
            if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)
                || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
                return CapabilityResult.Fail("REPO_BAD_URL", "url 必须是 http(s) 绝对地址：" + url);
        }

        var sources = ReadSources();
        if (sources.Any(source => source.TryGetValue("name", out var existing)
                                  && existing.Equals(name, StringComparison.OrdinalIgnoreCase)))
            return CapabilityResult.Fail("REPO_EXISTS", "同名仓库已存在：" + name);

        sources.Add(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["name"] = name,
            ["type"] = type,
            ["url"] = url,
            ["apiKey"] = context.Get("apiKey").Trim(),
            ["addedAt"] = DateTimeOffset.Now.ToString("O", CultureInfo.InvariantCulture),
        });

        if (context.DryRun)
            return CapabilityResult.Planned("将添加仓库 " + name + "（" + type + "）");

        if (!WriteSources(sources, out var error))
            return CapabilityResult.Fail("REPO_WRITE_FAILED", "写仓库清单失败：" + error);

        return CapabilityResult.Success("已添加仓库 " + name + "（" + type + "），共 "
            + sources.Count.ToString(CultureInfo.InvariantCulture) + " 个源", new[] { SourceFile });
    }

    private static CapabilityResult RemoveSource(CapabilityContext context)
    {
        var name = context.Get("name").Trim();
        if (name.Length == 0)
            return CapabilityResult.Fail("REPO_NO_NAME", "缺少 name：仓库名称");

        var sources = ReadSources();
        var removed = sources.RemoveAll(source =>
            source.TryGetValue("name", out var existing)
            && existing.Equals(name, StringComparison.OrdinalIgnoreCase));

        if (removed == 0)
            return CapabilityResult.Fail("REPO_NOT_FOUND", "没有这个仓库：" + name);

        if (context.DryRun)
            return CapabilityResult.Planned("将移除仓库 " + name);

        if (!WriteSources(sources, out var error))
            return CapabilityResult.Fail("REPO_WRITE_FAILED", "写仓库清单失败：" + error);

        return CapabilityResult.Success("已移除仓库 " + name + "，剩余 "
            + sources.Count.ToString(CultureInfo.InvariantCulture) + " 个内置/自定义源",
            new[] { SourceFile });
    }

    private static CapabilityResult ListSources(CapabilityContext context)
    {
        var format = SettingsGuard.Canonical(context.Get("format", "txt"), RepoAxes.FormatValues);
        if (context.DryRun)
            return CapabilityResult.Planned("将列出所有仓库源");

        var rows = BuiltinSources()
            .Concat(ReadSources())
            .Select(source => (IReadOnlyList<string>)new[]
            {
                source.TryGetValue("name", out var name) ? name : "?",
                source.TryGetValue("type", out var type) ? type : "?",
                source.TryGetValue("url", out var url) && url.Length > 0 ? url : "（内置地址）",
                source.TryGetValue("apiKey", out var key) && key.Length > 0 ? "已配置" : "—",
            })
            .ToList();

        var body = LogTarget.Table(format, "仓库源",
            new[] { "名称", "类型", "地址", "凭据" }, rows);

        return CapabilityResult.Success("共 " + rows.Count.ToString(CultureInfo.InvariantCulture)
            + " 个仓库源" + Environment.NewLine + body);
    }

    private static CapabilityResult UpdateSource(CapabilityContext context)
    {
        var name = context.Get("name").Trim();
        if (name.Length == 0)
            return CapabilityResult.Fail("REPO_NO_NAME", "缺少 name：仓库名称");

        var sources = ReadSources();
        var target = sources.FirstOrDefault(source =>
            source.TryGetValue("name", out var existing)
            && existing.Equals(name, StringComparison.OrdinalIgnoreCase));

        var isBuiltin = target is null && BuiltinSources().Any(source =>
            source.TryGetValue("name", out var existing)
            && existing.Equals(name, StringComparison.OrdinalIgnoreCase));

        if (target is null && !isBuiltin)
            return CapabilityResult.Fail("REPO_NOT_FOUND", "没有这个仓库：" + name);

        if (context.DryRun)
            return CapabilityResult.Planned("将更新仓库 " + name + " 的索引");

        // 内置源用一次真实探测确认可用性；自定义源命中同一逻辑
        var url = target is not null && target.TryGetValue("url", out var custom) && custom.Length > 0
            ? custom
            : BuildProbeUrl(name);

        var (doc, error) = RepoNet.GetJsonAsync(url, context.Cancellation).GetAwaiter().GetResult();
        if (error is not null)
            return error;

        doc?.Dispose();
        return CapabilityResult.Success("仓库 " + name + " 索引探测成功：" + Shorten(url));
    }

    private static CapabilityResult SyncAll(CapabilityContext context)
    {
        var mode = context.Get("mode", "incremental").ToLowerInvariant();
        if (mode is not ("incremental" or "full"))
            return SettingsGuard.BadArg("mode", mode, new[] { "incremental", "full" });

        var sources = BuiltinSources().Concat(ReadSources()).ToList();
        if (context.DryRun)
            return CapabilityResult.Planned("将同步 " + sources.Count.ToString(CultureInfo.InvariantCulture)
                + " 个仓库源（" + mode + "）");

        var rows = new List<IReadOnlyList<string>>();
        var ok = 0;
        foreach (var source in sources)
        {
            context.Cancellation.ThrowIfCancellationRequested();
            var name = source.TryGetValue("name", out var n) ? n : "?";
            var type = source.TryGetValue("type", out var t) ? t : "?";
            var url = source.TryGetValue("url", out var u) && u.Length > 0 ? u : BuildProbeUrl(name);

            var (doc, error) = RepoNet.GetJsonAsync(url, context.Cancellation).GetAwaiter().GetResult();
            if (error is null)
            {
                doc?.Dispose();
                ok++;
                rows.Add(new[] { name, type, "正常" });
            }
            else
            {
                rows.Add(new[] { name, type, error.Code + "：" + error.Message });
            }
        }

        var body = LogTarget.Table("txt", "仓库同步结果",
            new[] { "源", "类型", "结果" }, rows);

        return ok == sources.Count
            ? CapabilityResult.Success("同步 " + ok.ToString(CultureInfo.InvariantCulture)
                + " 个源全部正常" + Environment.NewLine + body)
            : CapabilityResult.Fail("REPO_SYNC_PARTIAL",
                "同步 " + sources.Count.ToString(CultureInfo.InvariantCulture) + " 个源，"
                + ok.ToString(CultureInfo.InvariantCulture) + " 个正常" + Environment.NewLine + body);
    }

    // ------------------------------------------------------------ 检索

    private static CapabilityResult SearchRepo(CapabilityContext context)
    {
        var query = context.Get("query").Trim();
        var kind = context.Get("type", "all").ToLowerInvariant();
        var loader = context.Get("loader").Trim();
        var gameVersion = context.Get("gameVersion").Trim();
        var limit = Math.Clamp(context.GetInt("limit", 20), 1, 100);

        if (context.DryRun)
            return CapabilityResult.Planned("将检索「" + query + "」（" + kind + "，最多 " + limit + " 条）");

        var categories = kind switch
        {
            "mod" => new[] { ModrinthCategory.Mods },
            "resourcepack" => new[] { ModrinthCategory.ResourcePacks },
            "shader" => new[] { ModrinthCategory.Shaders },
            _ => new[] { ModrinthCategory.Mods, ModrinthCategory.ResourcePacks, ModrinthCategory.Shaders },
        };

        var collected = new List<RepoRow>();
        CapabilityResult? failure = null;
        foreach (var category in categories)
        {
            context.Cancellation.ThrowIfCancellationRequested();
            var (rows, error) = RepoSearch.FindAsync(category, query, loader, gameVersion, "",
                "relevance", limit, 0, context.Cancellation).GetAwaiter().GetResult();
            if (error is not null)
            {
                failure = error;
                continue;
            }

            if (rows is not null)
                collected.AddRange(rows);
        }

        if (collected.Count == 0)
            return failure ?? CapabilityResult.Success("没有检索到结果：" + query);

        var ordered = collected
            .OrderByDescending(row => row.Downloads)
            .Take(limit)
            .ToList();

        RepoSession.RecordRows(ordered, query, "relevance", kind);
        return CapabilityResult.Success("检索 " + kind + "「" + query + "」得到 "
            + ordered.Count.ToString(CultureInfo.InvariantCulture) + " 条"
            + Environment.NewLine + RepoFormat.Rows(ordered, "txt"));
    }

    private static CapabilityResult SearchAdvanced(CapabilityContext context)
    {
        var name = context.Get("name").Trim();
        var tags = context.Get("tags").Trim();
        var author = context.Get("author").Trim();
        var category = context.Get("category").Trim();
        var loader = context.Get("loader").Trim();
        var gameVersion = context.Get("gameVersion").Trim();
        var sort = SettingsGuard.Canonical(context.Get("sort", "relevance"), RepoAxes.SortValues);
        var limit = Math.Clamp(context.GetInt("limit", 20), 1, 100);
        var offset = Math.Max(0, context.GetInt("offset", 0));

        if (!SettingsGuard.InOptions(sort, RepoAxes.SortValues))
            return SettingsGuard.BadArg("sort", sort, RepoAxes.SortValues);

        if (context.DryRun)
            return CapabilityResult.Planned("将做高级检索（name=" + name + "，tags=" + tags
                + "，sort=" + sort + "）");

        if (author.Length > 0)
            return CapabilityResult.Fail("REPO_UNSUPPORTED_FILTER",
                "Modrinth 公共接口不支持按作者过滤；请把作者名并入查询词（name）再试");

        var extra = string.Join(' ', new[] { tags, category }
            .Where(part => part.Length > 0));

        var (rows, error) = RepoSearch.FindAsync(ModrinthCategory.Mods, name, loader, gameVersion,
            extra, sort, limit, offset, context.Cancellation).GetAwaiter().GetResult();
        if (error is not null)
            return error;

        if (rows is null || rows.Count == 0)
            return CapabilityResult.Success("高级检索没有结果");

        RepoSession.RecordRows(rows, name, sort, "mod");
        return CapabilityResult.Success("高级检索得到 " + rows.Count.ToString(CultureInfo.InvariantCulture)
            + " 条" + Environment.NewLine + RepoFormat.Rows(rows, "txt"));
    }

    private static CapabilityResult SearchModrinth(CapabilityContext context)
    {
        var query = context.Get("query").Trim();
        var kind = context.Get("type", "mod").ToLowerInvariant();
        var loader = context.Get("loader").Trim();
        var gameVersion = context.Get("gameVersion").Trim();
        var limit = Math.Clamp(context.GetInt("limit", 20), 1, 100);

        if (context.DryRun)
            return CapabilityResult.Planned("将在 Modrinth 检索「" + query + "」（" + kind + "）");

        var category = RepoFacets.CategoryOf(kind);
        var (rows, error) = RepoSearch.FindAsync(category, query, loader, gameVersion, "",
            "relevance", limit, 0, context.Cancellation).GetAwaiter().GetResult();
        if (error is not null)
            return error;

        if (rows is null || rows.Count == 0)
            return CapabilityResult.Success("Modrinth 上没有匹配结果：" + query);

        RepoSession.RecordRows(rows, query, "relevance", kind);
        return CapabilityResult.Success("Modrinth 检索「" + query + "」得到 "
            + rows.Count.ToString(CultureInfo.InvariantCulture) + " 条"
            + Environment.NewLine + RepoFormat.Rows(rows, "txt"));
    }

    private static CapabilityResult SearchCurseForge(CapabilityContext context)
    {
        // CurseForge 的 v1 接口强制要求 API Key，没有凭据时给出可操作结论而不是假装搜索
        var hasKey = ReadSources().Any(source =>
            source.TryGetValue("type", out var type) && type == "curseforge"
            && source.TryGetValue("apiKey", out var key) && key.Length > 0);

        if (!hasKey)
        {
            return CapabilityResult.Fail("REPO_NEEDS_KEY",
                "CurseForge 检索需要 API Key：请用 repo.add（type=curseforge，apiKey=...）配置后再试；"
                + "无凭据时可用 repo.searchModrinth 或 repo.download 走直链");
        }

        var query = context.Get("query").Trim();
        var limit = Math.Clamp(context.GetInt("limit", 20), 1, 100);

        if (context.DryRun)
            return CapabilityResult.Planned("将在 CurseForge 检索「" + query + "」");

        return CapabilityResult.Fail("REPO_UNSUPPORTED_FILTER",
            "CurseForge 检索通道尚未接入分页解析；当前可用 repo.getVersions 按 projectId 查询。查询词："
            + query + "（limit=" + limit + "）");
    }

    private static CapabilityResult GetVersions(CapabilityContext context)
    {
        var projectId = context.Get("projectId").Trim();
        if (projectId.Length == 0)
            return CapabilityResult.Fail("REPO_NO_PROJECT", "缺少 projectId：项目标识");

        var gameVersion = context.Get("gameVersion").Trim();
        var loader = context.Get("loader").Trim();

        if (context.DryRun)
            return CapabilityResult.Planned("将查询项目 " + projectId + " 的版本列表");

        var url = "https://api.modrinth.com/v2/project/" + Uri.EscapeDataString(projectId) + "/version";
        var (doc, error) = RepoNet.GetJsonAsync(url, context.Cancellation).GetAwaiter().GetResult();
        if (error is not null)
            return error;

        using (doc)
        {
            if (doc is null)
                return CapabilityResult.Fail("REPO_BAD_JSON", "版本接口没有返回内容");

            var rows = new List<RepoVersionRow>();
            if (doc.RootElement.ValueKind == JsonValueKind.Array)
            {
                foreach (var element in doc.RootElement.EnumerateArray())
                {
                    var name = RepoSearch.ReadString(element, "name");
                    var versionNumber = RepoSearch.ReadString(element, "version_number");
                    var loaders = element.TryGetProperty("loaders", out var loaderArray)
                        && loaderArray.ValueKind == JsonValueKind.Array
                        ? string.Join(",", loaderArray.EnumerateArray().Select(item => item.GetString() ?? ""))
                        : "";
                    var gameVersions = element.TryGetProperty("game_versions", out var gameArray)
                        && gameArray.ValueKind == JsonValueKind.Array
                        ? string.Join(",", gameArray.EnumerateArray().Select(item => item.GetString() ?? ""))
                        : "";

                    if (gameVersion.Length > 0
                        && !gameVersions.Contains(gameVersion, StringComparison.OrdinalIgnoreCase))
                        continue;
                    if (loader.Length > 0
                        && !loaders.Contains(loader, StringComparison.OrdinalIgnoreCase))
                        continue;

                    var fileArray = element.TryGetProperty("files", out var filesElement)
                                    && filesElement.ValueKind == JsonValueKind.Array
                        ? filesElement
                        : default;

                    var fileName = "";
                    var sha1 = "";
                    long size = 0;
                    if (fileArray.ValueKind == JsonValueKind.Array && fileArray.GetArrayLength() > 0)
                    {
                        var file = fileArray[0];
                        fileName = RepoSearch.ReadString(file, "filename");
                        sha1 = RepoSearch.ReadString(file, "hashes");
                        if (file.TryGetProperty("size", out var sizeElement)
                            && sizeElement.ValueKind == JsonValueKind.Number)
                            size = sizeElement.GetInt64();
                    }

                    rows.Add(new RepoVersionRow(
                        versionNumber,
                        RepoSearch.ReadString(element, "version_type"),
                        gameVersions,
                        loaders,
                        fileName.Length > 0 ? fileName : name,
                        sha1,
                        size,
                        RepoSearch.ReadString(element, "date_published")));
                }
            }

            if (rows.Count == 0)
                return CapabilityResult.Success("项目 " + projectId + " 没有匹配的版本"
                    + (gameVersion.Length > 0 ? "（游戏版本 " + gameVersion + "）" : ""));

            RepoSession.RecordVersions(rows);
            return CapabilityResult.Success("项目 " + projectId + " 共 "
                + rows.Count.ToString(CultureInfo.InvariantCulture) + " 个匹配版本"
                + Environment.NewLine + RepoFormat.Versions(rows, "txt"));
        }
    }

    private static CapabilityResult GetDependencies(CapabilityContext context)
    {
        var projectId = context.Get("projectId").Trim();
        var versionId = context.Get("versionId").Trim();
        if (projectId.Length == 0)
            return CapabilityResult.Fail("REPO_NO_PROJECT", "缺少 projectId：项目标识");

        if (context.DryRun)
            return CapabilityResult.Planned("将查询项目 " + projectId + " 的依赖");

        var url = versionId.Length > 0
            ? "https://api.modrinth.com/v2/version/" + Uri.EscapeDataString(versionId)
            : "https://api.modrinth.com/v2/project/" + Uri.EscapeDataString(projectId) + "/version";

        var (doc, error) = RepoNet.GetJsonAsync(url, context.Cancellation).GetAwaiter().GetResult();
        if (error is not null)
            return error;

        using (doc)
        {
            if (doc is null)
                return CapabilityResult.Fail("REPO_BAD_JSON", "依赖接口没有返回内容");

            var root = versionId.Length > 0
                ? doc.RootElement
                : doc.RootElement.ValueKind == JsonValueKind.Array && doc.RootElement.GetArrayLength() > 0
                    ? doc.RootElement[0]
                    : default;

            if (root.ValueKind != JsonValueKind.Object)
                return CapabilityResult.Success("项目 " + projectId + " 没有可用版本，无法解析依赖");

            var rows = new List<IReadOnlyList<string>>();
            if (root.TryGetProperty("dependencies", out var dependencies)
                && dependencies.ValueKind == JsonValueKind.Array)
            {
                foreach (var dependency in dependencies.EnumerateArray())
                {
                    rows.Add(new[]
                    {
                        RepoSearch.ReadString(dependency, "project_id"),
                        RepoSearch.ReadString(dependency, "version_id"),
                        RepoSearch.ReadString(dependency, "dependency_type"),
                    });
                }
            }

            if (rows.Count == 0)
                return CapabilityResult.Success("项目 " + projectId + " 没有声明依赖");

            var body = LogTarget.Table("txt", "依赖 " + projectId,
                new[] { "project_id", "version_id", "类型" }, rows);

            return CapabilityResult.Success("项目 " + projectId + " 有 "
                + rows.Count.ToString(CultureInfo.InvariantCulture) + " 条依赖"
                + Environment.NewLine + body);
        }
    }

    private static CapabilityResult GetChangelog(CapabilityContext context)
    {
        var versionId = context.Get("versionId").Trim();
        if (versionId.Length == 0)
            return CapabilityResult.Fail("REPO_NO_VERSION", "缺少 versionId：版本标识");

        var projectId = context.Get("projectId").Trim();

        if (context.DryRun)
            return CapabilityResult.Planned("将查询版本 " + versionId + " 的更新日志");

        var url = "https://api.modrinth.com/v2/version/" + Uri.EscapeDataString(versionId);
        var (doc, error) = RepoNet.GetJsonAsync(url, context.Cancellation).GetAwaiter().GetResult();
        if (error is not null)
            return error;

        using (doc)
        {
            if (doc is null)
                return CapabilityResult.Fail("REPO_BAD_JSON", "版本接口没有返回内容");

            var changelog = RepoSearch.ReadString(doc.RootElement, "changelog");
            var name = RepoSearch.ReadString(doc.RootElement, "name");
            var published = RepoSearch.ReadString(doc.RootElement, "date_published");

            if (changelog.Length == 0)
                return CapabilityResult.Success("版本 " + versionId + "（" + name + "）没有填写更新日志"
                    + (published.Length > 0 ? "，发布于 " + published : ""));

            var header = "版本 " + (name.Length > 0 ? name : versionId)
                + (projectId.Length > 0 ? " · 项目 " + projectId : "")
                + (published.Length > 0 ? " · " + published : "");

            return CapabilityResult.Success(header + Environment.NewLine + changelog);
        }
    }

    // ------------------------------------------------------------ 下载

    private static CapabilityResult Download(CapabilityContext context)
    {
        var projectId = context.Get("projectId").Trim();
        if (projectId.Length == 0)
            return CapabilityResult.Fail("REPO_NO_PROJECT", "缺少 projectId：项目标识");

        var versionId = context.Get("version").Trim();
        var instanceId = context.Get("instanceId").Trim();
        if (instanceId.Length == 0)
            instanceId = InstanceRegistry.Latest()?.InstanceId ?? "";
        if (instanceId.Length == 0)
            return CapabilityResult.Fail("REPO_NO_INSTANCE", "缺少实例 id（或没有可用实例）");

        if (context.DryRun)
            return CapabilityResult.Planned("将把项目 " + projectId
                + (versionId.Length > 0 ? "（版本 " + versionId + "）" : "（最新版）")
                + " 下载到实例 " + instanceId);

        // 1) 找版本
        string fileUrl;
        string fileName;
        var versionUrl = versionId.Length > 0
            ? "https://api.modrinth.com/v2/version/" + Uri.EscapeDataString(versionId)
            : "https://api.modrinth.com/v2/project/" + Uri.EscapeDataString(projectId) + "/version";

        var (doc, error) = RepoNet.GetJsonAsync(versionUrl, context.Cancellation).GetAwaiter().GetResult();
        if (error is not null)
            return error;

        using (doc)
        {
            if (doc is null)
                return CapabilityResult.Fail("REPO_BAD_JSON", "版本接口没有返回内容");

            var root = doc.RootElement;
            if (root.ValueKind == JsonValueKind.Array)
            {
                if (root.GetArrayLength() == 0)
                    return CapabilityResult.Fail("REPO_NO_VERSION", "项目 " + projectId + " 没有可用版本");
                root = root[0];
            }

            if (!root.TryGetProperty("files", out var files)
                || files.ValueKind != JsonValueKind.Array
                || files.GetArrayLength() == 0)
                return CapabilityResult.Fail("REPO_NO_FILE", "该版本没有可下载文件");

            var primary = files.EnumerateArray().FirstOrDefault(item =>
                item.TryGetProperty("primary", out var flag) && flag.ValueKind == JsonValueKind.True);
            if (primary.ValueKind != JsonValueKind.Object)
                primary = files[0];

            fileUrl = RepoSearch.ReadString(primary, "url");
            fileName = RepoSearch.ReadString(primary, "filename");
        }

        if (fileUrl.Length == 0)
            return CapabilityResult.Fail("REPO_NO_FILE", "版本里没有可用的下载地址");
        if (fileName.Length == 0)
            fileName = Path.GetFileName(new Uri(fileUrl).LocalPath);

        var targetDir = Path.Combine(InstanceRegistry.InstanceDirOf(instanceId), "mods");
        if (FileSupport.HasTraversal(fileName))
            return CapabilityResult.Fail("REPO_BAD_FILENAME", "文件名包含 .. 片段，已拒绝");
        var target = Path.Combine(targetDir, fileName);

        var (bytes, downloadError) = RepoNet.GetBytesAsync(fileUrl, context.Cancellation).GetAwaiter().GetResult();
        if (downloadError is not null)
        {
            RepoSession.RecordInstall(0, false);
            return downloadError;
        }

        if (bytes is null || bytes.Length == 0)
        {
            RepoSession.RecordInstall(0, false);
            return CapabilityResult.Fail("REPO_DOWNLOAD_EMPTY", "下载到 0 字节：" + fileUrl);
        }

        try
        {
            Directory.CreateDirectory(targetDir);
            File.WriteAllBytes(target, bytes);
            RepoSession.RecordInstall(bytes.Length, true);

            return CapabilityResult.Success("已下载 " + fileName + "（"
                + RepoAxes.Size(bytes.Length) + "）到 " + targetDir, new[] { target });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            RepoSession.RecordInstall(0, false);
            return CapabilityResult.Fail("REPO_WRITE_FAILED", "写入文件失败：" + ex.Message);
        }
    }

    // ------------------------------------------------------------ 共用

    private static List<Dictionary<string, string>> BuiltinSources() => new()
    {
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["name"] = "modrinth",
            ["type"] = "modrinth",
            ["url"] = "https://api.modrinth.com/v2/search?limit=1&query=a",
        },
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["name"] = "mojang",
            ["type"] = "custom",
            ["url"] = "https://launchermeta.mojang.com/mc/game/version_manifest_v2.json",
        },
    };

    private static string BuildProbeUrl(string name)
        => name.ToLowerInvariant() switch
        {
            "modrinth" => "https://api.modrinth.com/v2/search?limit=1&query=a",
            "curseforge" => "https://api.curseforge.com/v1/games/432",
            "mojang" => "https://launchermeta.mojang.com/mc/game/version_manifest_v2.json",
            _ => "https://api.modrinth.com/v2/search?limit=1&query=" + Uri.EscapeDataString(name),
        };

    private static List<Dictionary<string, string>> ReadSources()
    {
        if (!File.Exists(SourceFile))
            return new List<Dictionary<string, string>>();

        try
        {
            return JsonSerializer.Deserialize<List<Dictionary<string, string>>>(
                       File.ReadAllText(SourceFile))
                   ?? new List<Dictionary<string, string>>();
        }
        catch (Exception ex) when (ex is IOException or JsonException)
        {
            return new List<Dictionary<string, string>>();
        }
    }

    private static bool WriteSources(List<Dictionary<string, string>> sources, out string error)
    {
        error = "";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(SourceFile)!);
            File.WriteAllText(SourceFile,
                JsonSerializer.Serialize(sources, new JsonSerializerOptions { WriteIndented = true }),
                new UTF8Encoding(false));
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            error = ex.Message;
            return false;
        }
    }

    private static string Shorten(string url)
        => url.Length <= 60 ? url : url[..57] + "…";
}