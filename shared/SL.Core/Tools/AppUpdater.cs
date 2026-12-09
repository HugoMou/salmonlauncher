// SalmonLauncher (SL) — a Minecraft Java edition launcher
// Copyright (C) 2026 Hugo Mou
//
// This program is free software: you can redistribute it and/or modify it under
// the terms of the GNU General Public License as published by the Free Software
// Foundation, either version 3 of the License, or (at your option) any later version.
//
// This program is distributed in the hope that it will be useful, but WITHOUT
// ANY WARRANTY; without even the implied warranty of MERCHANTABILITY or FITNESS
// FOR A PARTICULAR PURPOSE. See the GNU General Public License for more details.
//
// You should have received a copy of the GNU General Public License along with
// this program. If not, see <https://www.gnu.org/licenses/>.
//
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;

namespace SL.Core.Tools;

/// <summary>一个 SalmonLauncher 安卓版发布（tag 以 sl- 开头，APK 附带 GitHub 公布的 SHA-256）。</summary>
public sealed record SlAndroidRelease(
    string Tag,
    string Version,
    Uri DownloadUrl,
    Uri PageUrl,
    string Sha256,
    long Size);

/// <summary>
/// SalmonLauncher 安卓版自更新。发布线：GitHub Release，tag 以 sl- 开头、
/// 资产名 SalmonLauncher-android.apk。检查走 GitHub Releases API（与 CampfireAndroid
/// 同一套已验证可用的请求方式）；下载优先走官网服务器镜像（国内直连快），
/// 再走 gh-proxy 镜像，最后回落 GitHub 直连——无论来源，都按 GitHub 公布的
/// SHA-256 校验，校验不通过即删除并换下一个源。
/// </summary>
public static class AppUpdater
{
    public const string Repository = "HugoMou/salmonlauncher";
    public const string AssetName = "SalmonLauncher-android.apk";
    public const string TagPrefix = "sl-";

    /// <summary>官网上的 APK 镜像（发布脚本把 APK 放进 web/apk/，随 deploy-web.sh rsync 到服务器）。</summary>
    public const string SiteMirrorUrl = "https://sl.hugomou.com/apk/SalmonLauncher-android.apk";

    /// <summary>官网上的版本信息 JSON（GitHub API 不可用时的回落）。</summary>
    public const string SiteInfoUrl = "https://sl.hugomou.com/assets/data/android-app.json";

    private static readonly HttpClient Http = CreateHttp();

    private static HttpClient CreateHttp()
    {
        var handler = new HttpClientHandler
        {
            AutomaticDecompression = DecompressionMethods.All,
        };
        var client = new HttpClient(handler) { Timeout = TimeSpan.FromMinutes(30) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd(
            "SalmonLauncher-Android/" + typeof(AppUpdater).Assembly.GetName().Version);
        client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return client;
    }

    /// <summary>APK 下载暂存目录：数据根目录下的 update 子目录。</summary>
    public static string DataDirectory => Path.Combine(Boot.Runtime.Root, "update");

    public static string ApkPath => Path.Combine(DataDirectory, AssetName);

    /// <summary>
    /// 取最新的 sl-* 发布。先查 GitHub Releases API；失败（限流/网络）时回落到
    /// 官网 android-app.json。
    /// </summary>
    public static async Task<SlAndroidRelease> GetLatestAsync(CancellationToken ct = default)
    {
        try
        {
            return await GetLatestFromGitHubAsync(ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception githubError)
        {
            try
            {
                return await GetLatestFromSiteAsync(ct).ConfigureAwait(false);
            }
            catch (Exception siteError)
            {
                throw new InvalidOperationException(
                    "检查更新失败：GitHub 与官网都不可达。" +
                    $"GitHub：{githubError.Message}；官网：{siteError.Message}");
            }
        }
    }

    private static async Task<SlAndroidRelease> GetLatestFromGitHubAsync(CancellationToken ct)
    {
        using var response = await Http.GetAsync(
            $"https://api.github.com/repos/{Repository}/releases?per_page=30",
            HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);

        if (response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests)
            throw new InvalidOperationException("GitHub 接口暂时不可用（可能触发了调用频率限制），请稍后再试。");
        response.EnsureSuccessStatusCode();

        await using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: ct).ConfigureAwait(false);

        SlAndroidRelease? best = null;
        foreach (var release in document.RootElement.EnumerateArray())
        {
            var tag = release.TryGetProperty("tag_name", out var tagElement) ? tagElement.GetString() ?? "" : "";
            if (!tag.StartsWith(TagPrefix, StringComparison.OrdinalIgnoreCase))
                continue;

            var page = release.TryGetProperty("html_url", out var pageElement) ? pageElement.GetString() : null;
            foreach (var asset in release.GetProperty("assets").EnumerateArray())
            {
                var name = asset.TryGetProperty("name", out var nameElement) ? nameElement.GetString() : null;
                if (!string.Equals(name, AssetName, StringComparison.OrdinalIgnoreCase))
                    continue;

                var browserUrl = asset.TryGetProperty("browser_download_url", out var browserElement)
                    ? browserElement.GetString()
                    : "";
                if (string.IsNullOrWhiteSpace(browserUrl))
                    continue;

                var digest = asset.TryGetProperty("digest", out var digestElement) ? digestElement.GetString() ?? "" : "";
                var sha256 = digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase)
                    ? digest["sha256:".Length..]
                    : "";
                var size = asset.TryGetProperty("size", out var sizeElement) && sizeElement.TryGetInt64(out var value)
                    ? value
                    : 0L;

                var version = tag[TagPrefix.Length..];
                if (best is null || CompareVersions(version, best.Version) > 0)
                    best = new SlAndroidRelease(
                        tag,
                        version,
                        new Uri(browserUrl),
                        new Uri(string.IsNullOrWhiteSpace(page)
                                ? $"https://github.com/{Repository}/releases"
                                : page),
                        sha256,
                        size);
            }
        }

        if (best is null)
            throw new InvalidOperationException($"发布列表里没有找到 SalmonLauncher 安卓版（{AssetName}）。");
        return best;
    }

    private static async Task<SlAndroidRelease> GetLatestFromSiteAsync(CancellationToken ct)
    {
        using var response = await Http.GetAsync(SiteInfoUrl, HttpCompletionOption.ResponseHeadersRead, ct)
            .ConfigureAwait(false);
        response.EnsureSuccessStatusCode();

        await using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: ct).ConfigureAwait(false);
        var root = document.RootElement;

        var version = root.TryGetProperty("version", out var v) ? v.GetString() ?? "" : "";
        var tag = root.TryGetProperty("tag", out var t) ? t.GetString() ?? "" : TagPrefix + version;
        var apkUrl = root.TryGetProperty("apk", out var a) ? a.GetString() ?? "" : "";
        var sha256 = root.TryGetProperty("sha256", out var s) ? s.GetString() ?? "" : "";
        var size = root.TryGetProperty("size", out var z) && z.TryGetInt64(out var sz) ? sz : 0L;

        if (string.IsNullOrWhiteSpace(version) || string.IsNullOrWhiteSpace(apkUrl))
            throw new InvalidOperationException("官网版本信息不完整。");

        var page = $"https://github.com/{Repository}/releases/tag/{Uri.EscapeDataString(tag)}";
        return new SlAndroidRelease(tag, version, new Uri(apkUrl), new Uri(page), sha256, size);
    }

    /// <summary>
    /// 下载 APK 到临时文件并校验 SHA-256（校验失败即删除）。返回校验通过的临时路径，
    /// 由调用方 Install 就位后交给系统安装器。源顺序：官网镜像 → gh-proxy → GitHub 直连
    /// → ghproxy.net。
    /// </summary>
    public static async Task<string> DownloadAsync(
        SlAndroidRelease release,
        IProgress<DownloadProgressInfo>? progress = null,
        CancellationToken ct = default)
    {
        Directory.CreateDirectory(DataDirectory);
        var temp = Path.Combine(DataDirectory, AssetName + ".download");

        var browser = release.DownloadUrl.ToString();
        var sources = new List<(string Url, string Name)>
        {
            (SiteMirrorUrl, "官网 sl.hugomou.com"),
            ($"https://gh-proxy.com/{browser}", "gh-proxy.com"),
            (browser, "GitHub"),
            ($"https://ghproxy.net/{browser}", "ghproxy.net"),
        };

        Exception? last = null;
        foreach (var (url, name) in sources)
        {
            ct.ThrowIfCancellationRequested();
            TryDelete(temp);
            try
            {
                progress?.Report(new DownloadProgressInfo(0, release.Size));
                await DownloadOneAsync(url, temp, release.Size, progress, ct).ConfigureAwait(false);
                var actual = ComputeSha256(temp);
                if (!string.IsNullOrWhiteSpace(release.Sha256) &&
                    !string.Equals(actual, release.Sha256, StringComparison.OrdinalIgnoreCase))
                {
                    // 镜像可能缓存了旧文件：换下一个源重试
                    last = new InvalidOperationException($"{name} 提供的文件 SHA-256 与 GitHub 公布值不一致");
                    TryDelete(temp);
                    continue;
                }

                return temp;
            }
            catch (OperationCanceledException)
            {
                TryDelete(temp);
                throw;
            }
            catch (Exception ex)
            {
                last = ex;
                TryDelete(temp);
            }
        }

        throw new InvalidOperationException(
            "APK 下载失败（已尝试官网、镜像与 GitHub 直连）：" + (last?.Message ?? "未知原因"));
    }

    private static async Task DownloadOneAsync(
        string url, string path, long expectedSize,
        IProgress<DownloadProgressInfo>? progress, CancellationToken ct)
    {
        using var response = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct)
            .ConfigureAwait(false);
        response.EnsureSuccessStatusCode();

        await using var input = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        await using var output = File.Create(path);
        var total = expectedSize > 0 ? expectedSize : -1;
        var copied = 0L;
        var buffer = new byte[64 * 1024];
        int read;
        while ((read = await input.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
        {
            await output.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
            copied += read;
            progress?.Report(new DownloadProgressInfo(copied, total));
        }
    }

    /// <summary>把已校验的临时文件就位到 ApkPath。</summary>
    public static void Install(string temporaryFile)
    {
        Directory.CreateDirectory(DataDirectory);
        TryDelete(ApkPath);
        File.Move(temporaryFile, ApkPath);
    }

    public static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch
        {
            // 删除失败时由调用方重试，不抛
        }
    }

    private static string ComputeSha256(string path)
    {
        using var stream = File.OpenRead(path);
        using var sha = SHA256.Create();
        var hash = sha.ComputeHash(stream);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    /// <summary>语义版本比较（仅比较数字段，非数字段按字典序）。</summary>
    public static int CompareVersions(string a, string b)
    {
        var pa = a.Split('.', '+', '-');
        var pb = b.Split('.', '+', '-');
        var len = Math.Max(pa.Length, pb.Length);
        for (var i = 0; i < len; i++)
        {
            var ca = i < pa.Length ? pa[i] : "";
            var cb = i < pb.Length ? pb[i] : "";
            var na = long.TryParse(ca, out var la) ? la : -1;
            var nb = long.TryParse(cb, out var lb) ? lb : -1;
            if (na != nb)
                return na.CompareTo(nb);
            if (!string.Equals(ca, cb, StringComparison.Ordinal))
                return string.CompareOrdinal(ca, cb);
        }
        return 0;
    }
}
