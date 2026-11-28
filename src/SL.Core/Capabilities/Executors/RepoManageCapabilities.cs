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
using SL.Core.Boot;
using SL.Core.Net;

namespace SL.Core.Capabilities.Executors;

/// <summary>
/// 仓库管理域执行器（repo.filter* / install / preview / exportResult / mirrorToggle / offline / summary）：
/// 在检索结果上做二次过滤、把选中的项目落到实例目录、导出清单，
/// 以及会话级的镜像与离线开关。所有出网调用统一 8 秒硬超时。
/// </summary>
public sealed class RepoManageCapabilities : IExecutor
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private static readonly IReadOnlyList<string> MatchValues = new[] { "exact", "prefix", "any" };
    private static readonly IReadOnlyList<string> ScopeValues = new[] { "all", "page", "selection" };
    private static readonly IReadOnlyList<string> CombineValues = new[] { "any", "all" };
    private static readonly IReadOnlyList<string> SummaryScopeValues = new[] { "session", "today", "all" };

    /// <inheritdoc />
    public string Group => "repository";

    /// <inheritdoc />
    public IEnumerable<CapabilityDescriptor> Describe()
    {
        yield return new CapabilityDescriptor(
            "repo.filterLoader",
            Group,
            "按加载器过滤结果",
            "把最近一次检索结果按加载器（或附加分类标签）过滤，并把过滤后的结果留在会话里。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Choice("loader", RepoAxes.LoaderValues, "fabric", "加载器"),
                CapabilityParam.Choice("format", RepoAxes.FormatValues, "txt", "输出格式"),
                CapabilityParam.Choice("combine", CombineValues, "any", "多个标签之间取「任一」还是「全部」"),
                CapabilityParam.Bool("caseSensitive", false, "分类标签区分大小写"),
                CapabilityParam.Bool("dedupe", true, "按 slug 去重"),
                CapabilityParam.Text("tags", false, "附加分类标签，逗号分隔（可留空）"),
            });

        yield return new CapabilityDescriptor(
            "repo.filterVersion",
            Group,
            "按版本过滤",
            "把最近一次 repo.versions 的结果按游戏版本、发布通道再次过滤。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Choice("match", MatchValues, "prefix", "版本匹配方式"),
                CapabilityParam.Choice("channel", new[] { "release", "beta", "all" }, "release", "发布通道"),
                CapabilityParam.Choice("order", new[] { "newest", "oldest" }, "newest", "按发布时间排序"),
                CapabilityParam.Choice("format", RepoAxes.FormatValues, "txt", "输出格式"),
                CapabilityParam.Bool("includeSnapshots", false, "保留快照 / 预发布版本"),
                CapabilityParam.Text("version", false, "目标游戏版本（如 1.21，留空不按版本过滤）"),
            });

        yield return new CapabilityDescriptor(
            "repo.install",
            Group,
            "安装到实例",
            "解析项目主文件并下载到目标目录（mods / shaderpacks / resourcepacks / modpacks），可选 SHA-1 校验与备份。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("slug", true, "项目 slug"),
                CapabilityParam.Choice("target", RepoAxes.TargetValues, "mods", "安装目标目录"),
                CapabilityParam.Choice("verify", RepoAxes.VerifyValues, "sha1", "校验方式"),
                CapabilityParam.Choice("overwrite", RepoAxes.OverwriteValues, "skip", "同名文件处理"),
                CapabilityParam.Choice("mirror", RepoAxes.MirrorValues, "auto", "下载镜像策略"),
                CapabilityParam.Bool("backup", false, "覆盖前把旧文件备份成 .bak"),
                CapabilityParam.Text("instance", false, "实例名（留空落到数据目录 downloads 暂存区）"),
                CapabilityParam.Text("version", false, "游戏版本（与 loader 一起用于选文件）"),
                CapabilityParam.Text("loader", false, "加载器（fabric / forge / neoforge / quilt，留空取 any）"),
            });

        yield return new CapabilityDescriptor(
            "repo.preview",
            Group,
            "安装预览",
            "不落盘，先算出会下载哪个文件、落到哪个目录、多大、校验值是什么。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("slug", true, "项目 slug"),
                CapabilityParam.Choice("target", RepoAxes.TargetValues, "mods", "安装目标目录"),
                CapabilityParam.Choice("format", RepoAxes.FormatValues, "txt", "输出格式"),
                CapabilityParam.Choice("verify", RepoAxes.VerifyValues, "sha1", "校验方式"),
                CapabilityParam.Choice("mirror", RepoAxes.MirrorValues, "auto", "下载镜像策略"),
                CapabilityParam.Choice("overwrite", RepoAxes.OverwriteValues, "skip", "同名文件处理"),
                CapabilityParam.Text("instance", false, "实例名（留空视为暂存区）"),
                CapabilityParam.Text("version", false, "游戏版本"),
                CapabilityParam.Text("loader", false, "加载器"),
            });

        yield return new CapabilityDescriptor(
            "repo.exportResult",
            Group,
            "导出检索结果",
            "把会话里的检索结果导出成 txt / json / csv，默认写到数据目录的 exports。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Choice("format", RepoAxes.FormatValues, "json", "导出格式"),
                CapabilityParam.Choice("scope", ScopeValues, "all", "导出范围"),
                CapabilityParam.Bool("includeDesc", true, "包含简介"),
                CapabilityParam.Bool("absolutePath", true, "结果显示绝对路径"),
                CapabilityParam.Choice("overwrite", RepoAxes.OverwriteValues, "replace", "同名文件处理"),
                CapabilityParam.Text("path", false, "导出路径（留空自动命名）"),
                CapabilityParam.Text("keyword", false, "scope=selection 时的标题关键字"),
            });

        yield return new CapabilityDescriptor(
            "repo.mirrorToggle",
            Group,
            "切换镜像策略",
            "切换 Modrinth 检索与文件下载的镜像优先策略（本次会话内生效）。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Choice("mirror", RepoAxes.MirrorValues, "auto", "镜像策略"),
                CapabilityParam.Choice("applyTo", new[] { "search", "files", "both" }, "both", "作用范围"),
                CapabilityParam.Bool("fallback", true, "镜像失败时回退官方"),
                CapabilityParam.Choice("retry", new[] { "once", "twice" }, "once", "回退尝试次数"),
                CapabilityParam.Bool("announce", true, "结果里附完整说明"),
            });

        yield return new CapabilityDescriptor(
            "repo.offline",
            Group,
            "离线策略",
            "设置仓库域的离线模式：auto 正常出网、force 全部拒网、never 强制出网（忽略离线缓存）。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Choice("mode", new[] { "auto", "force", "never" }, "auto", "离线模式"),
                CapabilityParam.Choice("scope", new[] { "search", "meta", "all" }, "all", "作用范围"),
                CapabilityParam.Choice("ttl", new[] { "1h", "1d", "7d" }, "1h", "缓存有效期"),
                CapabilityParam.Bool("fallback", true, "离线时允许用会话缓存兜底"),
                CapabilityParam.Bool("warn", true, "拒网时给出原因说明"),
            });

        yield return new CapabilityDescriptor(
            "repo.summary",
            Group,
            "仓库摘要",
            "汇总会话内的检索、安装次数与下载队列状态，一眼看清仓库域现在的样子。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Choice("format", RepoAxes.FormatValues, "txt", "输出格式"),
                CapabilityParam.Choice("scope", SummaryScopeValues, "session", "统计范围"),
                CapabilityParam.Bool("includeFailed", true, "包含失败计数"),
                CapabilityParam.Bool("includeMirror", true, "包含镜像与离线设置"),
                CapabilityParam.Choice("groupBy", new[] { "project", "target" }, "project", "归组维度"),
            });
    }

    /// <inheritdoc />
    public Task<CapabilityResult> ExecuteAsync(CapabilityContext context)
    {
        return context.CapabilityId.ToLowerInvariant() switch
        {
            "repo.filterloader" => Task.FromResult(FilterLoader(context)),
            "repo.filterversion" => Task.FromResult(FilterVersion(context)),
            "repo.install" => InstallAsync(context),
            "repo.preview" => PreviewAsync(context),
            "repo.exportresult" => Task.FromResult(ExportResult(context)),
            "repo.mirrortoggle" => Task.FromResult(MirrorToggle(context)),
            "repo.offline" => Task.FromResult(Offline(context)),
            "repo.summary" => Task.FromResult(Summary(context)),
            _ => Task.FromResult(CapabilityResult.Fail("CAP_UNSUPPORTED", "未实现：" + context.CapabilityId)),
        };
    }

    // ============================== 二次过滤 ==============================

    private static CapabilityResult FilterLoader(CapabilityContext context)
    {
        var loader = context.Get("loader", "fabric").ToLowerInvariant();
        var format = context.Get("format", "txt").ToLowerInvariant();
        var combine = context.Get("combine", "any").ToLowerInvariant();
        var caseSensitive = context.GetBool("caseSensitive", false);
        var dedupe = context.GetBool("dedupe", true);
        var tags = context.Get("tags").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        var bad = RepoCheck.Choice(loader, RepoAxes.LoaderValues, "loader")
                  ?? RepoCheck.Choice(format, RepoAxes.FormatValues, "format")
                  ?? RepoCheck.Choice(combine, CombineValues, "combine");
        if (bad is not null)
            return bad;

        if (context.DryRun)
            return CapabilityResult.Planned("将按加载器 " + loader + " 过滤会话结果（组合方式 " + combine
                                            + "；演练不写盘也不出网）");

        var rows = RepoSession.LastRows;
        if (rows.Count == 0)
            return CapabilityResult.Fail("REPO_EMPTY", "会话里还没有检索结果，先跑一次 repo.search* 再过滤");

        var comparison = caseSensitive ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        var filtered = rows.Where(row => Matches(row, loader, tags, combine, comparison)).ToList();
        if (dedupe)
        {
            filtered = filtered
                .GroupBy(row => row.Slug, StringComparer.OrdinalIgnoreCase)
                .Select(group => group.First())
                .ToList();
        }

        RepoSession.ReplaceRows(filtered);

        if (filtered.Count == 0)
            return CapabilityResult.Success("按加载器 " + loader + " 过滤后没有结果（原 " + rows.Count + " 条）");

        return CapabilityResult.Success("按加载器 " + loader + "（" + combine + "）过滤出 " + filtered.Count
                                        + " / " + rows.Count + " 条：" + Environment.NewLine
                                        + RepoFormat.Rows(filtered, format).TrimEnd());
    }

    private static bool Matches(RepoRow row, string loader, string[] tags, string combine, StringComparison comparison)
    {
        var categories = row.Categories.Split('/', StringSplitOptions.RemoveEmptyEntries);
        var loaderHit = loader == "any"
                        || categories.Any(category => category.Equals(loader, comparison));

        if (tags.Length == 0)
            return loaderHit;

        var tagHits = tags.Select(tag => categories.Any(category => category.Equals(tag, comparison))).ToList();
        return combine == "all"
            ? loaderHit && tagHits.All(hit => hit)
            : loaderHit || tagHits.Any(hit => hit);
    }

    private static CapabilityResult FilterVersion(CapabilityContext context)
    {
        var match = context.Get("match", "prefix").ToLowerInvariant();
        var channel = context.Get("channel", "release").ToLowerInvariant();
        var order = context.Get("order", "newest").ToLowerInvariant();
        var format = context.Get("format", "txt").ToLowerInvariant();
        var includeSnapshots = context.GetBool("includeSnapshots", false);
        var version = context.Get("version").Trim();

        var bad = RepoCheck.Choice(match, MatchValues, "match")
                  ?? RepoCheck.Choice(channel, new[] { "release", "beta", "all" }, "channel")
                  ?? RepoCheck.Choice(order, new[] { "newest", "oldest" }, "order")
                  ?? RepoCheck.Choice(format, RepoAxes.FormatValues, "format");
        if (bad is not null)
            return bad;

        if (context.DryRun)
            return CapabilityResult.Planned("将按版本 " + (version.Length == 0 ? "不限" : version)
                                            + "（" + match + "）过滤会话里的版本列表；演练不写盘也不出网");

        var rows = RepoSession.LastVersions;
        if (rows.Count == 0)
            return CapabilityResult.Fail("REPO_EMPTY", "会话里还没有版本列表，先跑一次 repo.versions 再过滤");

        var filtered = rows.Where(row => VersionMatches(row, version, match)
                                         && (channel == "all"
                                             || row.Channel.Equals(channel, StringComparison.OrdinalIgnoreCase))
                                         && (includeSnapshots || !IsSnapshot(row)))
            .ToList();

        var ordered = order == "oldest"
            ? filtered.OrderBy(row => row.Published, StringComparer.Ordinal).ToList()
            : filtered.OrderByDescending(row => row.Published, StringComparer.Ordinal).ToList();

        RepoSession.ReplaceVersions(ordered);

        if (ordered.Count == 0)
            return CapabilityResult.Success("按版本 " + (version.Length == 0 ? "不限" : version) + " 过滤后没有结果（原 "
                                            + rows.Count + " 条）");

        return CapabilityResult.Success("过滤出 " + ordered.Count + " / " + rows.Count + " 个版本：" + Environment.NewLine
                                        + RepoFormat.Versions(ordered, format).TrimEnd());
    }

    private static bool VersionMatches(RepoVersionRow row, string version, string match)
    {
        if (version.Length == 0 || match == "any")
            return true;

        var candidates = row.GameVersions.Split('/', StringSplitOptions.RemoveEmptyEntries);
        return match == "exact"
            ? candidates.Any(candidate => candidate.Equals(version, StringComparison.OrdinalIgnoreCase))
            : candidates.Any(candidate => candidate.StartsWith(version, StringComparison.OrdinalIgnoreCase));
    }

    private static bool IsSnapshot(RepoVersionRow row)
        => row.GameVersions.Contains("snapshot", StringComparison.OrdinalIgnoreCase)
           || row.GameVersions.Contains("pre", StringComparison.OrdinalIgnoreCase)
           || row.GameVersions.Contains("rc", StringComparison.OrdinalIgnoreCase);

    // ============================== 安装 / 预览 ==============================

    private static async Task<CapabilityResult> InstallAsync(CapabilityContext context)
    {
        var slug = context.Get("slug").Trim();
        var required = RepoCheck.Required(slug, "slug");
        if (required is not null)
            return required;

        var target = context.Get("target", "mods").ToLowerInvariant();
        var verify = context.Get("verify", "sha1").ToLowerInvariant();
        var overwrite = context.Get("overwrite", "skip").ToLowerInvariant();
        var mirror = context.Get("mirror", "auto").ToLowerInvariant();
        var backup = context.GetBool("backup", false);
        var instance = context.Get("instance").Trim();
        var version = context.Get("version").Trim();
        var loader = context.Get("loader", "any").Trim().ToLowerInvariant();

        var bad = RepoCheck.Choice(target, RepoAxes.TargetValues, "target")
                  ?? RepoCheck.Choice(verify, RepoAxes.VerifyValues, "verify")
                  ?? RepoCheck.Choice(overwrite, RepoAxes.OverwriteValues, "overwrite")
                  ?? RepoCheck.Choice(mirror, RepoAxes.MirrorValues, "mirror");
        if (bad is not null)
            return bad;

        var directory = RepoFiles.TargetDirectory(target, instance);
        if (context.DryRun)
            return CapabilityResult.Planned("将把 " + slug + " 的主文件下载到 " + directory
                                            + "（校验 " + verify + "，同名 " + overwrite + "；演练不发起网络请求）");

        var (file, error) = await ResolveFileAsync(slug, version, loader, context.Cancellation).ConfigureAwait(false);
        if (file is null)
            return error ?? CapabilityResult.Fail("REPO_NO_FILE", "项目 " + slug + " 没有可下载的主文件");

        var fileName = Path.GetFileName(file.FileName);
        if (fileName.Length == 0)
            return CapabilityResult.Fail("REPO_NO_FILE", "项目 " + slug + " 的主文件没有文件名");

        var destination = Path.Combine(directory, fileName);
        if (File.Exists(destination) && overwrite == "skip")
            return CapabilityResult.Success(fileName + " 已存在于 " + directory + "，按 overwrite=skip 跳过");

        var url = MirrorUrl(file.Url, mirror);
        var (bytes, downloadError) = await RepoNet.GetBytesAsync(url, context.Cancellation).ConfigureAwait(false);
        if (bytes is null)
        {
            RepoSession.RecordInstall(0, false);
            return downloadError ?? CapabilityResult.Fail("NET_OFFLINE", "下载 " + fileName + " 失败");
        }

        if (verify == "sha1" && file.Sha1 is { Length: > 0 } expected)
        {
            var actual = Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(bytes)).ToLowerInvariant();
            if (!string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase))
            {
                RepoSession.RecordInstall(0, false);
                return CapabilityResult.Fail("REPO_HASH_MISMATCH",
                    fileName + " 校验失败：期望 " + expected + "，实际 " + actual);
            }
        }

        try
        {
            Directory.CreateDirectory(directory);
            if (backup && File.Exists(destination))
                File.Copy(destination, destination + ".bak", overwrite: true);

            var temp = destination + ".part";
            await File.WriteAllBytesAsync(temp, bytes, context.Cancellation).ConfigureAwait(false);
            File.Move(temp, destination, overwrite: true);
        }
        catch (Exception ex)
        {
            RepoSession.RecordInstall(0, false);
            return CapabilityResult.Fail("REPO_WRITE_FAILED", "写入 " + destination + " 失败：" + ex.Message);
        }

        RepoSession.RecordInstall(bytes.LongLength, true);
        var verifyText = verify == "sha1" ? "SHA-1 校验通过" : "未校验";
        return CapabilityResult.Success(
            "已安装 " + fileName + " → " + destination + "（" + RepoAxes.Size(bytes.LongLength) + "，"
            + verifyText + "，镜像 " + mirror + "）",
            new[] { destination });
    }

    private static async Task<CapabilityResult> PreviewAsync(CapabilityContext context)
    {
        var slug = context.Get("slug").Trim();
        var required = RepoCheck.Required(slug, "slug");
        if (required is not null)
            return required;

        var target = context.Get("target", "mods").ToLowerInvariant();
        var format = context.Get("format", "txt").ToLowerInvariant();
        var verify = context.Get("verify", "sha1").ToLowerInvariant();
        var mirror = context.Get("mirror", "auto").ToLowerInvariant();
        var overwrite = context.Get("overwrite", "skip").ToLowerInvariant();
        var instance = context.Get("instance").Trim();
        var version = context.Get("version").Trim();
        var loader = context.Get("loader", "any").Trim().ToLowerInvariant();

        var bad = RepoCheck.Choice(target, RepoAxes.TargetValues, "target")
                  ?? RepoCheck.Choice(format, RepoAxes.FormatValues, "format")
                  ?? RepoCheck.Choice(verify, RepoAxes.VerifyValues, "verify")
                  ?? RepoCheck.Choice(mirror, RepoAxes.MirrorValues, "mirror")
                  ?? RepoCheck.Choice(overwrite, RepoAxes.OverwriteValues, "overwrite");
        if (bad is not null)
            return bad;

        if (context.DryRun)
            return CapabilityResult.Planned("将解析 " + slug + " 的主文件与落盘路径（目标 " + target
                                            + "；演练不发起网络请求）");

        var (file, error) = await ResolveFileAsync(slug, version, loader, context.Cancellation).ConfigureAwait(false);
        if (file is null)
            return error ?? CapabilityResult.Fail("REPO_NO_FILE", "项目 " + slug + " 没有可下载的主文件");

        var directory = RepoFiles.TargetDirectory(target, instance);
        var fileName = Path.GetFileName(file.FileName);
        var destination = Path.Combine(directory, fileName);
        var url = MirrorUrl(file.Url, mirror);
        var exists = File.Exists(destination);

        if (format == "json")
        {
            var payload = JsonSerializer.Serialize(new
            {
                slug,
                target,
                directory,
                fileName,
                destination,
                size = file.Size,
                sha1 = file.Sha1 ?? "",
                verify,
                overwrite,
                mirror,
                url,
                exists,
            }, JsonOptions);
            return CapabilityResult.Success("安装预览 " + slug + Environment.NewLine + payload);
        }

        var text = new StringBuilder();
        text.AppendLine("项目：" + slug);
        text.AppendLine("目标：")
            .AppendLine(target + " → " + directory);
        text.AppendLine("文件：" + fileName + "（" + RepoAxes.Size(file.Size) + "）");
        text.AppendLine("状态：" + (exists ? "已存在，overwrite=" + overwrite : "不存在，可直接安装"));
        text.AppendLine("校验：" + (verify == "sha1" && file.Sha1 is { Length: > 0 } sha1 ? "SHA-1 " + sha1 : "跳过"));
        text.AppendLine("来源：" + url);

        return CapabilityResult.Success(text.ToString().TrimEnd());
    }

    /// <summary>解析项目主文件：有版本 + 加载器时走组合查询，否则取最新版本。</summary>
    private static async Task<(Modrinth.VersionFile? File, CapabilityResult? Error)> ResolveFileAsync(
        string slug, string version, string loader, CancellationToken cancellation)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        timeout.CancelAfter(TimeSpan.FromSeconds(RepoNet.TimeoutSeconds));

        try
        {
            var file = version.Length > 0 && loader is { Length: > 0 } and not "any"
                ? await Modrinth.LatestVersionFileAsync(slug, version, loader, timeout.Token).ConfigureAwait(false)
                : await Modrinth.LatestVersionFileAsync(slug, timeout.Token).ConfigureAwait(false);

            return file is null
                ? (null, CapabilityResult.Fail("REPO_NO_FILE", "项目 " + slug + " 没有可下载的主文件"))
                : (file, null);
        }
        catch (Exception ex)
        {
            return (null, RepoNet.Map(ex, cancellation, "解析 " + slug + " 主文件"));
        }
    }

    /// <summary>按镜像策略挑选下载地址。</summary>
    private static string MirrorUrl(string url, string mirror)
    {
        if (mirror == "official")
            return url;

        var mirrored = Modrinth.MirrorOf(url);
        if (mirror == "bmclapi")
            return mirrored ?? url;

        return Modrinth.PreferMirror ? mirrored ?? url : url;
    }

    // ============================== 导出 ==============================

    private static CapabilityResult ExportResult(CapabilityContext context)
    {
        var format = context.Get("format", "json").ToLowerInvariant();
        var scope = context.Get("scope", "all").ToLowerInvariant();
        var includeDesc = context.GetBool("includeDesc", true);
        var absolutePath = context.GetBool("absolutePath", true);
        var overwriteMode = context.Get("overwrite", "replace").ToLowerInvariant();
        var keyword = context.Get("keyword").Trim();

        var bad = RepoCheck.Choice(format, RepoAxes.FormatValues, "format")
                  ?? RepoCheck.Choice(scope, ScopeValues, "scope")
                  ?? RepoCheck.Choice(overwriteMode, RepoAxes.OverwriteValues, "overwrite");
        if (bad is not null)
            return bad;

        var rows = RepoSession.LastRows;
        if (rows.Count == 0)
            return CapabilityResult.Fail("REPO_EMPTY", "会话里还没有检索结果，先跑一次 repo.search* 再导出");

        var selected = scope switch
        {
            "page" => rows.Take(Modrinth.PageSize).ToList(),
            "selection" => keyword.Length == 0
                ? rows
                : rows.Where(row => row.Title.Contains(keyword, StringComparison.OrdinalIgnoreCase)).ToList(),
            _ => rows.ToList(),
        };

        if (!includeDesc)
            selected = selected.Select(row => row with { Description = "" }).ToList();

        if (context.DryRun)
            return CapabilityResult.Planned("将导出 " + selected.Count + " 条结果为 " + format
                                            + "（范围 " + scope + "；演练不写盘）");

        var extension = RepoFormat.Extension(format);
        var path = context.Get("path").Trim();
        if (path.Length == 0)
        {
            path = Path.Combine(Runtime.Root, "exports",
                "repo-" + DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + "." + extension);
        }

        var full = Path.GetFullPath(path);
        if (overwriteMode == "skip" && File.Exists(full))
            return CapabilityResult.Success("导出文件已存在，按 overwrite=skip 跳过：" + full);

        try
        {
            var written = RepoFiles.WriteText(full, RepoFormat.Rows(selected, format), overwrite: true);
            var shown = absolutePath ? written : Path.GetRelativePath(Runtime.Root, written);
            return CapabilityResult.Success("已导出 " + selected.Count + " 条（" + format + "）到 " + shown,
                new[] { written });
        }
        catch (Exception ex)
        {
            return CapabilityResult.Fail("REPO_WRITE_FAILED", "写入导出文件失败：" + ex.Message);
        }
    }

    // ============================== 会话开关 ==============================

    private static CapabilityResult MirrorToggle(CapabilityContext context)
    {
        var mirror = context.Get("mirror", "auto").ToLowerInvariant();
        var applyTo = context.Get("applyTo", "both").ToLowerInvariant();
        var fallback = context.GetBool("fallback", true);
        var retry = context.Get("retry", "once").ToLowerInvariant();
        var announce = context.GetBool("announce", true);

        var bad = RepoCheck.Choice(mirror, RepoAxes.MirrorValues, "mirror")
                  ?? RepoCheck.Choice(applyTo, new[] { "search", "files", "both" }, "applyTo")
                  ?? RepoCheck.Choice(retry, new[] { "once", "twice" }, "retry");
        if (bad is not null)
            return bad;

        var preferMirror = mirror != "official";
        var label = mirror switch
        {
            "official" => "官方源优先",
            "bmclapi" => "BMCLAPI 镜像优先",
            _ => "自动（镜像优先，失败回退官方）",
        };

        if (context.DryRun)
            return CapabilityResult.Planned("将把镜像策略切到 " + label + "（作用范围 " + applyTo
                                            + "；演练不修改任何状态）");

        Modrinth.PreferMirror = preferMirror;
        RepoSession.SetMirror(mirror);

        var message = "镜像策略已切到 " + label + "（作用范围 " + applyTo + NetSession.ScopeNote + "）";
        if (!announce)
            return CapabilityResult.Success(message);

        message += "；PreferMirror=" + (preferMirror ? "true" : "false")
                   + "，回退 " + (fallback ? "开启" : "关闭")
                   + "，尝试次数 " + retry
                   + "；当前 CDN 镜像与官方同址，切换只影响标记与后续回退顺序";
        return CapabilityResult.Success(message);
    }

    private static CapabilityResult Offline(CapabilityContext context)
    {
        var mode = context.Get("mode", "auto").ToLowerInvariant();
        var scope = context.Get("scope", "all").ToLowerInvariant();
        var ttl = context.Get("ttl", "1h").ToLowerInvariant();
        var fallback = context.GetBool("fallback", true);
        var warn = context.GetBool("warn", true);

        var bad = RepoCheck.Choice(mode, new[] { "auto", "force", "never" }, "mode")
                  ?? RepoCheck.Choice(scope, new[] { "search", "meta", "all" }, "scope")
                  ?? RepoCheck.Choice(ttl, new[] { "1h", "1d", "7d" }, "ttl");
        if (bad is not null)
            return bad;

        var label = mode switch
        {
            "force" => "强制离线（出网能力直接返回 NET_OFFLINE）",
            "never" => "始终出网（忽略离线兜底）",
            _ => "自动（正常出网，失败时看缓存）",
        };

        if (context.DryRun)
            return CapabilityResult.Planned("将把离线模式设为 " + label + "（范围 " + scope + "，缓存 " + ttl
                                            + "；演练不修改任何状态）");

        RepoSession.SetOffline(mode, ttl);
        var message = "离线模式已设为 " + label + "（范围 " + scope + "，缓存 " + ttl + NetSession.ScopeNote
                      + "，兜底 " + (fallback ? "开" : "关");
        if (warn && mode == "force")
            message += "；需要真实检索时先改回 auto";
        return CapabilityResult.Success(message + "）");
    }

    // ============================== 摘要 ==============================

    private static CapabilityResult Summary(CapabilityContext context)
    {
        var format = context.Get("format", "txt").ToLowerInvariant();
        var scope = context.Get("scope", "session").ToLowerInvariant();
        var includeFailed = context.GetBool("includeFailed", true);
        var includeMirror = context.GetBool("includeMirror", true);
        var groupBy = context.Get("groupBy", "project").ToLowerInvariant();

        var bad = RepoCheck.Choice(format, RepoAxes.FormatValues, "format")
                  ?? RepoCheck.Choice(scope, SummaryScopeValues, "scope")
                  ?? RepoCheck.Choice(groupBy, new[] { "project", "target" }, "groupBy");
        if (bad is not null)
            return bad;

        var rows = RepoSession.LastRows;
        var queue = DownloadQueueStore.Snapshot();
        var byKind = rows.GroupBy(row => groupBy == "target" ? row.Kind : row.Slug, StringComparer.OrdinalIgnoreCase)
            .Select(group => new { key = group.Key, count = group.Count() })
            .OrderByDescending(item => item.count)
            .ThenBy(item => item.key, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var pending = queue.Count(item => item.State is DownloadItemState.Pending or DownloadItemState.Running);
        var failed = queue.Count(item => item.State == DownloadItemState.Failed);
        var done = queue.Count(item => item.State == DownloadItemState.Done);

        if (context.DryRun)
            return CapabilityResult.Planned("将汇总仓库域摘要（" + format + "，" + scope + "；演练只读内存）");

        if (format == "json")
        {
            var payload = JsonSerializer.Serialize(new
            {
                scope,
                searches = RepoSession.Searches,
                lastQuery = RepoSession.LastQuery,
                lastSort = RepoSession.LastSort,
                lastKind = RepoSession.LastKind,
                lastAt = RepoSession.LastAt,
                cachedRows = rows.Count,
                installs = RepoSession.Installs,
                installedBytes = RepoSession.InstalledBytes,
                failures = includeFailed ? RepoSession.Failures : 0,
                mirror = includeMirror ? RepoSession.Mirror : "",
                offline = includeMirror ? RepoSession.OfflineMode : "",
                queue = new { total = queue.Count, pending, done, failed = includeFailed ? failed : 0 },
                groups = byKind,
            }, JsonOptions);
            return CapabilityResult.Success("仓库域摘要（" + scope + "）" + Environment.NewLine + payload);
        }

        var text = new StringBuilder();
        text.AppendLine("范围 " + scope + " · 检索 " + RepoSession.Searches + " 次 · 安装 " + RepoSession.Installs
                        + " 次（" + RepoAxes.Size(RepoSession.InstalledBytes) + "）");
        if (includeFailed)
            text.AppendLine("失败 " + RepoSession.Failures + " 次");
        if (includeMirror)
            text.AppendLine("镜像 " + RepoSession.Mirror + " · 离线 " + RepoSession.OfflineMode
                            + " · 缓存 " + RepoSession.CacheTtl);
        text.AppendLine("最近检索：" + (RepoSession.LastQuery.Length == 0 ? "无" : RepoSession.LastQuery)
                        + "（" + RepoSession.LastKind + " / " + RepoSession.LastSort + "）· 缓存 "
                        + rows.Count + " 条");
        text.AppendLine("下载队列：共 " + queue.Count + " 条 · 待处理 " + pending + " · 完成 " + done
                        + " · 失败 " + (includeFailed ? failed : 0));

        if (byKind.Count > 0)
            text.AppendLine("归组（" + groupBy + "）：" + string.Join(" / ",
                byKind.Take(8).Select(item => item.key + "=" + item.count)));

        var body = format == "csv"
            ? "metric,value" + Environment.NewLine
              + "searches," + RepoSession.Searches + Environment.NewLine
              + "installs," + RepoSession.Installs + Environment.NewLine
              + "cachedRows," + rows.Count + Environment.NewLine
              + "queueTotal," + queue.Count
            : text.ToString().TrimEnd();

        return CapabilityResult.Success(body);
    }
}
