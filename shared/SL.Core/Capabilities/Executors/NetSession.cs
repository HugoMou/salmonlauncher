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
using System.Net;
using SL.Core.Boot;

namespace SL.Core.Capabilities.Executors;

/// <summary>
/// 网络域会话设置：代理、User-Agent、下载源。
/// AppConfig 不在本域的可改范围内，因此这些值只存在于内存里，进程退出即失效；
/// 所有写设置的 Message 都带 <see cref="ScopeNote"/>，让用户知道重启后会回到默认。
/// 其它模块要读当前设置时从这里取，不复制一份自己的状态。
/// </summary>
public static class NetSession
{
    /// <summary>网络调用的统一超时上限（秒）：连接、请求、响应头都受它约束。</summary>
    public const int TimeoutSeconds = 8;

    /// <summary>会话级设置的结果后缀。</summary>
    public const string ScopeNote = "（本次会话内生效）";

    private static readonly object Gate = new();

    private static string _proxyMode = "none";
    private static string _proxyHost = "";
    private static int _proxyPort;
    private static string _userAgentId = "default";
    private static string _downloadSource = "official";

    /// <summary>当前代理模式：none / http / socks5。</summary>
    public static string ProxyMode
    {
        get { lock (Gate) return _proxyMode; }
    }

    /// <summary>当前 UA 预设：default / browser / launcher。</summary>
    public static string UserAgentId
    {
        get { lock (Gate) return _userAgentId; }
    }

    /// <summary>当前下载源：official / bmclapi / prefer-mirror。</summary>
    public static string DownloadSource
    {
        get { lock (Gate) return _downloadSource; }
    }

    /// <summary>代理的可读描述，用于界面提示与日志。</summary>
    public static string ProxyText
    {
        get
        {
            lock (Gate)
            {
                return _proxyMode == "none"
                    ? "直连（未启用代理）"
                    : _proxyMode + "://" + _proxyHost + ":" + _proxyPort;
            }
        }
    }

    /// <summary>当前生效的 UA 字符串。</summary>
    public static string UserAgentText
    {
        get
        {
            lock (Gate)
            {
                return BuildUserAgent(_userAgentId);
            }
        }
    }

    /// <summary>写入代理设置；mode 为 none 时忽略 host / port。</summary>
    public static void SetProxy(string mode, string host, int port)
    {
        lock (Gate)
        {
            _proxyMode = mode;
            _proxyHost = host;
            _proxyPort = port;
        }
    }

    /// <summary>写入 UA 预设。</summary>
    public static void SetUserAgent(string id)
    {
        lock (Gate)
        {
            _userAgentId = id;
        }
    }

    /// <summary>写入下载源。</summary>
    public static void SetDownloadSource(string source)
    {
        lock (Gate)
        {
            _downloadSource = source;
        }
    }

    /// <summary>按预设 id 取 UA 字符串（不改变当前设置，供演练时预览）。</summary>
    public static string UserAgentOf(string id) => BuildUserAgent(id);

    /// <summary>
    /// 按当前会话设置创建 HttpClient；调用方用 using 释放。
    /// honorProxy=false 用于需要绕开代理的场景（如诊断直连）。
    /// </summary>
    public static HttpClient CreateClient(bool honorProxy)
    {
        var proxy = honorProxy ? BuildProxy() : null;
        var handler = new SocketsHttpHandler
        {
            ConnectTimeout = TimeSpan.FromSeconds(TimeoutSeconds),
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate,
            UseProxy = proxy is not null,
            Proxy = proxy,
        };

        var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(TimeoutSeconds) };
        client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", UserAgentText);
        return client;
    }

    /// <summary>把当前会话设置转成 IWebProxy；直连时返回 null。</summary>
    public static IWebProxy? BuildProxy()
    {
        string mode;
        string host;
        int port;

        lock (Gate)
        {
            mode = _proxyMode;
            host = _proxyHost;
            port = _proxyPort;
        }

        if (mode == "none" || host.Length == 0 || port <= 0)
            return null;

        // SocketsHttpHandler 支持 http / socks5 两种代理 URI
        var scheme = mode == "socks5" ? "socks5" : "http";
        return new WebProxy(new Uri(scheme + "://" + host + ":" + port, UriKind.Absolute));
    }

    /// <summary>网络域探测目标的地址；未知目标返回空串。</summary>
    public static string EndpointOf(string host) => host switch
    {
        "mojang" => "https://piston-meta.mojang.com/mc/game/version_manifest_v2.json",
        "modrinth" => "https://api.modrinth.com/v2/search?limit=1&query=salmon",
        "adoptium" => "https://api.adoptium.net/v3/info/available_releases",
        "github" => "https://api.github.com/",
        _ => "",
    };

    /// <summary>探测目标的中文名。</summary>
    public static string LabelOf(string host) => host switch
    {
        "mojang" => "Mojang 版本元数据",
        "modrinth" => "Modrinth API",
        "adoptium" => "Adoptium（Java 运行时）",
        "github" => "GitHub API",
        _ => host,
    };

    private static string BuildUserAgent(string id) => id switch
    {
        // 少数 CDN 对非常规 UA 更严格，浏览器 UA 作为兜底
        "browser" => "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) "
                     + "Chrome/131.0.0.0 Safari/537.36",
        "launcher" => "SalmonLauncher/" + Runtime.AppVersion + " (SalmonLauncher Launcher)",
        _ => "SalmonLauncher/" + Runtime.AppVersion + " (Windows)",
    };
}
