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
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net.Sockets;
using SL.Core.Launch;

namespace SL.Core.Capabilities.Executors;

/// <summary>
/// Java 域执行器的共用小工具：过滤排序、挑选运行时、文本/JSON 格式化、
/// 网络连通性探测与 java.exe 版本读取。全部方法自捕获异常，不向调用方抛出。
/// </summary>
internal static class JavaRuntimeProbe
{
    /// <summary>判断路径是否位于某个根目录之下（用于区分「下载的运行时」与「系统运行时」）。</summary>
    public static bool IsUnder(string path, string root)
    {
        if (string.IsNullOrWhiteSpace(path) || string.IsNullOrWhiteSpace(root))
            return false;

        var full = Normalize(path);
        var baseDir = Normalize(root);
        if (full.Length == 0 || baseDir.Length == 0)
            return false;

        return full.StartsWith(baseDir + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
               || string.Equals(full, baseDir, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>按范围、主版本、JDK 过滤并排序。</summary>
    public static IReadOnlyList<JavaRuntimeInfo> Filter(
        IReadOnlyList<JavaRuntimeInfo> source,
        string scope,
        bool includeJdk,
        string minMajor,
        string order)
    {
        IEnumerable<JavaRuntimeInfo> query = source;

        switch (scope)
        {
            case "downloaded":
                query = query.Where(info => IsUnder(info.Path, JavaRuntime.RuntimeRoot));
                break;
            case "system":
                query = query.Where(info => !IsUnder(info.Path, JavaRuntime.RuntimeRoot));
                break;
            default:
                break;
        }

        if (!includeJdk)
            query = query.Where(info => !info.IsJdk);

        var minimum = ParseMajor(minMajor, 0);
        if (minimum > 0)
            query = query.Where(info => info.MajorVersion >= minimum);

        query = order switch
        {
            "path-asc" => query.OrderBy(info => info.Path, StringComparer.OrdinalIgnoreCase),
            "major-asc" => query.OrderBy(info => info.MajorVersion)
                .ThenBy(info => info.Path, StringComparer.OrdinalIgnoreCase),
            _ => query.OrderByDescending(info => info.MajorVersion)
                .ThenBy(info => info.Path, StringComparer.OrdinalIgnoreCase),
        };

        return query.ToList();
    }

    /// <summary>安全解析主版本参数（"any" 等非数字返回 fallback）。</summary>
    public static int ParseMajor(string raw, int fallback)
        => int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) && parsed > 0
            ? parsed
            : fallback;

    /// <summary>
    /// 按主版本精确挑选：downloaded 只认数据目录内，system 只认数据目录外，
    /// auto 优先数据目录内（避免重复下载）。
    /// </summary>
    public static JavaRuntimeInfo? PickExact(int major, string source)
    {
        var matched = JavaRuntime.Detect()
            .Where(info => info.MajorVersion == major)
            .ToList();
        if (matched.Count == 0)
            return null;

        switch (source)
        {
            case "downloaded":
                return matched.FirstOrDefault(info => IsUnder(info.Path, JavaRuntime.RuntimeRoot));
            case "system":
                return matched.FirstOrDefault(info => !IsUnder(info.Path, JavaRuntime.RuntimeRoot));
            default:
                return matched.FirstOrDefault(info => IsUnder(info.Path, JavaRuntime.RuntimeRoot)) ?? matched[0];
        }
    }

    /// <summary>挑选满足最低主版本的运行时：主版本由低到高够用即可，同版本优先下载目录。</summary>
    public static JavaRuntimeInfo? PickSuitable(int minMajor)
    {
        return JavaRuntime.Detect()
            .Where(info => info.MajorVersion >= minMajor)
            .OrderBy(info => info.MajorVersion)
            .ThenByDescending(info => IsUnder(info.Path, JavaRuntime.RuntimeRoot))
            .ThenBy(info => info.Path, StringComparer.OrdinalIgnoreCase)
            .FirstOrDefault();
    }

    /// <summary>把需要的主版本映射到可下载的主版本（8 / 17 / 21）。</summary>
    public static int NearestDownloadMajor(int required)
        => required <= 8 ? 8 : required <= 17 ? 17 : 21;

    /// <summary>单行摘要。</summary>
    public static string Describe(JavaRuntimeInfo info, bool full)
        => full
            ? "Java " + info.MajorVersion + " · " + info.Version + (info.IsJdk ? " · JDK" : " · JRE") + " · " + info.Path
            : "Java " + info.MajorVersion + "（" + info.Version + "）";

    /// <summary>JSON 字符串转义（本域不引入序列化框架）。</summary>
    public static string Json(string value)
        => value
            .Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("\"", "\\\"", StringComparison.Ordinal)
            .Replace("\r", " ", StringComparison.Ordinal)
            .Replace("\n", " ", StringComparison.Ordinal);

    /// <summary>
    /// 只做一次 TCP 443 探测判断网络是否可用；超时 4 秒，失败视为离线。
    /// </summary>
    public static async Task<bool> IsOnlineAsync(CancellationToken cancellation)
    {
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
            cts.CancelAfter(TimeSpan.FromSeconds(4));
            using var client = new TcpClient();
            await client.ConnectAsync("api.adoptium.net", 443, cts.Token).ConfigureAwait(false);
            return client.Connected;
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>运行 java -version，返回第一行版本文本；启动失败或超时返回 null。</summary>
    public static async Task<string?> ReadVersionAsync(string exePath, CancellationToken cancellation)
    {
        if (!File.Exists(exePath))
            return null;

        try
        {
            var startInfo = new ProcessStartInfo(exePath, "-version")
            {
                RedirectStandardError = true,
                RedirectStandardOutput = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };

            using var process = new Process { StartInfo = startInfo };
            if (!process.Start())
                return null;

            var stderrTask = process.StandardError.ReadToEndAsync(cancellation);
            var stdoutTask = process.StandardOutput.ReadToEndAsync(cancellation);

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
            timeout.CancelAfter(TimeSpan.FromSeconds(8));

            try
            {
                await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!cancellation.IsCancellationRequested)
            {
                try { process.Kill(entireProcessTree: true); } catch { /* 进程可能已自行退出 */ }
                return null;
            }

            var text = (await stderrTask.ConfigureAwait(false)).Trim();
            if (text.Length == 0)
                text = (await stdoutTask.ConfigureAwait(false)).Trim();

            if (text.Length == 0)
                return null;

            var first = text.Split('\n')[0].Trim();
            return first.Length == 0 ? null : first;
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>文件头是否为 Windows PE（MZ 魔数），用于排除被截断或被替换的假 exe。</summary>
    public static bool LooksLikePe(string path)
    {
        try
        {
            using var stream = File.OpenRead(path);
            var head = new byte[2];
            if (stream.Read(head, 0, 2) < 2)
                return false;
            return head[0] == (byte)'M' && head[1] == (byte)'Z';
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static string Normalize(string path)
    {
        try
        {
            return Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar);
        }
        catch (Exception)
        {
            return path.TrimEnd(Path.DirectorySeparatorChar);
        }
    }
}
