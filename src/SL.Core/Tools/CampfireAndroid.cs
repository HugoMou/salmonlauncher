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

/// <summary>一个 Campfire Android 发布（APK 原物，附带上游公布的 SHA-256）。</summary>
public sealed record CampfireAndroidRelease(
    string Tag,
    string Version,
    Uri DownloadUrl,
    Uri PageUrl,
    string Sha256,
    long Size);

/// <summary>
/// Campfire 安卓版支持。安卓版与 Windows 版是两条独立发布线（tag 以 android- 开头），
/// APK 是上游发布的原物：本启动器只下载、不重打包、不修改，安装前按 GitHub 公布的
/// SHA-256 校验。上游为 GPL-3.0，源码随 tag 提供（见 docs/ANDROID-PORT.md）。
/// </summary>
public static class CampfireAndroid
{
    public const string Repository = "Xocio/Campfire";
    public const string AssetName = "Campfire.apk";

    /// <summary>APK 存放目录：数据根目录下的 campfire 子目录。</summary>
    public static string DataDirectory => Path.Combine(Boot.Runtime.Root, "campfire");

    /// <summary>已下载 APK 的完整路径。</summary>
    public static string ApkPath => Path.Combine(DataDirectory, AssetName);

    private static readonly HttpClient Http = CreateClient();

    private static HttpClient CreateClient()
    {
        var client = new HttpClient(new SocketsHttpHandler
        {
            AutomaticDecompression = DecompressionMethods.All,
            ConnectTimeout = TimeSpan.FromSeconds(20),
        })
        {
            Timeout = TimeSpan.FromMinutes(10),
        };
        client.DefaultRequestHeaders.UserAgent.ParseAdd($"SalmonLauncher/{Boot.Runtime.AppVersion}");
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        return client;
    }

    /// <summary>读取已下载 APK 的 SHA-256（文件不存在时返回 null）。</summary>
    public static string? ReadInstalledSha256()
    {
        try
        {
            if (!File.Exists(ApkPath))
                return null;
            return ComputeSha256(ApkPath);
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// 查询 Campfire 最新的 Android 版。GitHub 的 releases/latest 只指 Windows 稳定线，
    /// 安卓版要遍历发布列表取 android- 前缀里的最新版。
    /// </summary>
    public static async Task<CampfireAndroidRelease> GetLatestAsync(CancellationToken ct = default)
    {
        using var response = await Http.GetAsync(
            $"https://api.github.com/repos/{Repository}/releases?per_page=30",
            HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);

        if (response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests)
            throw new InvalidOperationException("GitHub 接口暂时不可用（可能触发了调用频率限制），请稍后再试。");
        response.EnsureSuccessStatusCode();

        await using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: ct).ConfigureAwait(false);
        var releases = document.RootElement;

        CampfireAndroidRelease? best = null;
        foreach (var release in releases.EnumerateArray())
        {
            var tag = release.TryGetProperty("tag_name", out var tagElement) ? tagElement.GetString() ?? "" : "";
            if (!tag.StartsWith("android-", StringComparison.OrdinalIgnoreCase))
                continue;

            var page = release.TryGetProperty("html_url", out var pageElement) ? pageElement.GetString() ?? "" : "";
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

                var version = tag["android-".Length..];
                if (best is null || CompareVersions(version, best.Version) > 0)
                    best = new CampfireAndroidRelease(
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
            throw new InvalidOperationException("发布列表里没有找到 Campfire 安卓版（Campfire.apk）。");

        return best;
    }

    /// <summary>
    /// 下载 APK 到临时文件并校验 SHA-256（校验失败即删除）。
    /// 返回校验通过的临时路径，由调用方移动到 ApkPath。
    /// 与 Windows 版 CampfireUpdater 一致：先走镜像（GitHub 单连接在部分网络下被限速到 ~1MB/min），
    /// 镜像失败再回落到 GitHub 直连；无论来源，最终都按上游公布的 SHA-256 校验。
    /// </summary>
    public static async Task<string> DownloadAsync(
        CampfireAndroidRelease release,
        IProgress<DownloadProgressInfo>? progress = null,
        CancellationToken ct = default)
    {
        Directory.CreateDirectory(DataDirectory);
        var temp = Path.Combine(DataDirectory, AssetName + ".download");

        // 镜像优先：与 Windows 侧同一套策略
        var browser = release.DownloadUrl.ToString();
        var sources = new List<(string Url, string Name)>
        {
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
                    last = new InvalidOperationException($"{name} 提供的文件 SHA-256 与上游公布值不一致");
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
            "Campfire APK 下载失败（已尝试镜像与 GitHub 直连）：" + (last?.Message ?? "未知原因"));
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

    /// <summary>把已校验的临时文件就位。</summary>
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
        return ByteArrayToHex(hash);
    }

    private static string ByteArrayToHex(byte[] bytes)
        => Convert.ToHexString(bytes).ToLowerInvariant();

    /// <summary>语义版本比较（仅比较数字段，非数字段按字典序）。</summary>
    private static int CompareVersions(string a, string b)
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

/// <summary>下载进度（已下载字节数 / 总字节数，未知为 -1）。</summary>
public sealed record DownloadProgressInfo(long Bytes, long Total);
