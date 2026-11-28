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

namespace SL.Core.Capabilities.Executors;

/// <summary>
/// 网络域执行器（net.*）：代理、UA、下载源三个会话级开关，加上代理与主机的连通性探测。
/// 所有出网调用都受 <see cref="NetSession.TimeoutSeconds"/> 约束，
/// 失败统一映射为 NET_OFFLINE / NET_TIMEOUT，绝不把异常抛给调用方。
/// </summary>
public sealed class NetCapabilities : IExecutor
{
    /// <inheritdoc />
    public string Group => "network";

    /// <inheritdoc />
    public IEnumerable<CapabilityDescriptor> Describe()
    {
        yield return new CapabilityDescriptor(
            "net.setProxy",
            Group,
            "设置代理",
            "设置 HTTP / SOCKS5 代理或改回直连；host 不带协议前缀，端口留空时按模式取默认值。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Choice("mode", new[] { "none", "http", "socks5" }, "none", "代理模式"),
                CapabilityParam.Text("host", false, "代理主机（mode=none 时忽略）"),
                CapabilityParam.Text("port", false, "代理端口（留空用默认：http 8080 / socks5 1080）"),
            });

        yield return new CapabilityDescriptor(
            "net.testProxy",
            Group,
            "测试代理连通",
            "按当前代理设置访问 Mojang 元数据，返回状态码与耗时。",
            CapabilityRisk.Safe,
            Array.Empty<CapabilityParam>());

        yield return new CapabilityDescriptor(
            "net.setUserAgent",
            Group,
            "设置 User-Agent",
            "切换网络请求使用的 UA 预设：默认、浏览器或带版本的启动器 UA。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Choice("ua", new[] { "default", "browser", "launcher" }, "default", "UA 预设"),
            });

        yield return new CapabilityDescriptor(
            "net.switchSource",
            Group,
            "切换下载源",
            "切换资源下载源：官方、BMCLAPI 镜像优先，或官方为主镜像兜底。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Choice("source", new[] { "official", "bmclapi", "prefer-mirror" }, "official", "下载源"),
            });

        yield return new CapabilityDescriptor(
            "net.pingHost",
            Group,
            "主机连通性",
            "探测 Mojang / Modrinth / Adoptium / GitHub 的可用性，返回状态码与耗时。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Choice("host", new[] { "mojang", "modrinth", "adoptium", "github" }, "mojang", "探测目标"),
            });
    }

    /// <inheritdoc />
    public Task<CapabilityResult> ExecuteAsync(CapabilityContext context)
    {
        return context.CapabilityId.ToLowerInvariant() switch
        {
            "net.setproxy" => Task.FromResult(SetProxy(context)),
            "net.testproxy" => TestProxyAsync(context),
            "net.setuseragent" => Task.FromResult(SetUserAgent(context)),
            "net.switchsource" => Task.FromResult(SwitchSource(context)),
            "net.pinghost" => PingHostAsync(context),
            _ => Task.FromResult(CapabilityResult.Fail("CAP_UNSUPPORTED", "未实现：" + context.CapabilityId)),
        };
    }

    // ============================== 会话级设置 ==============================

    private static CapabilityResult SetProxy(CapabilityContext context)
    {
        var mode = context.Get("mode", "none").ToLowerInvariant();
        if (mode is not ("none" or "http" or "socks5"))
            return CapabilityResult.Fail("NET_BAD_MODE", "不支持的代理模式：" + mode);

        if (mode == "none")
        {
            if (context.DryRun)
                return CapabilityResult.Planned("将关闭代理，恢复直连" + NetSession.ScopeNote);

            NetSession.SetProxy("none", "", 0);
            return CapabilityResult.Success("已关闭代理，恢复直连" + NetSession.ScopeNote);
        }

        var host = context.Get("host").Trim();
        if (host.Length == 0)
            return CapabilityResult.Fail("NET_BAD_PROXY", "缺少代理主机");
        if (host.Contains("://", StringComparison.Ordinal))
            return CapabilityResult.Fail("NET_BAD_PROXY", "代理主机不要带协议前缀，协议由 mode 决定");
        if (host.Any(char.IsWhiteSpace))
            return CapabilityResult.Fail("NET_BAD_PROXY", "代理主机不能包含空白字符");

        var port = context.GetInt("port", 0);
        if (port == 0)
            port = mode == "socks5" ? 1080 : 8080;
        if (port < 1 || port > 65535)
            return CapabilityResult.Fail("NET_BAD_PROXY", "代理端口应为 1-65535");

        var route = mode + "://" + host + ":" + port;
        if (context.DryRun)
            return CapabilityResult.Planned("将设置代理 " + route + NetSession.ScopeNote);

        NetSession.SetProxy(mode, host, port);
        return CapabilityResult.Success("已设置代理 " + route + NetSession.ScopeNote + "，可用 net.testProxy 验证");
    }

    private static CapabilityResult SetUserAgent(CapabilityContext context)
    {
        var ua = context.Get("ua", "default").ToLowerInvariant();
        if (ua is not ("default" or "browser" or "launcher"))
            return CapabilityResult.Fail("NET_BAD_UA", "不支持的 UA 预设：" + ua);

        var text = NetSession.UserAgentOf(ua);
        if (context.DryRun)
            return CapabilityResult.Planned("将把 UA 切换为 " + text + NetSession.ScopeNote);

        NetSession.SetUserAgent(ua);
        return CapabilityResult.Success("UA 已切换为 " + text + NetSession.ScopeNote);
    }

    private static CapabilityResult SwitchSource(CapabilityContext context)
    {
        var source = context.Get("source", "official").ToLowerInvariant();
        if (source is not ("official" or "bmclapi" or "prefer-mirror"))
            return CapabilityResult.Fail("NET_BAD_SOURCE", "不支持的下载源：" + source);

        var label = source switch
        {
            "bmclapi" => "BMCLAPI 镜像优先",
            "prefer-mirror" => "官方为主、镜像兜底",
            _ => "官方源（Mojang / Modrinth）",
        };

        if (context.DryRun)
            return CapabilityResult.Planned("将把下载源切换为 " + label + NetSession.ScopeNote);

        NetSession.SetDownloadSource(source);
        return CapabilityResult.Success("下载源已切换为 " + label + NetSession.ScopeNote);
    }

    // ============================== 连通性探测 ==============================

    private static async Task<CapabilityResult> TestProxyAsync(CapabilityContext context)
    {
        var route = NetSession.ProxyMode == "none" ? "直连" : "代理 " + NetSession.ProxyText;

        if (context.DryRun)
            return CapabilityResult.Planned("将测试 " + route + " 的连通性（演练不发起网络请求）");

        return await ProbeAsync(route + " → " + NetSession.LabelOf("mojang"),
            NetSession.EndpointOf("mojang"), honorProxy: true, context.Cancellation).ConfigureAwait(false);
    }

    private static async Task<CapabilityResult> PingHostAsync(CapabilityContext context)
    {
        var host = context.Get("host", "mojang").ToLowerInvariant();
        var url = NetSession.EndpointOf(host);
        if (url.Length == 0)
            return CapabilityResult.Fail("NET_BAD_HOST", "不支持的探测目标：" + host);

        var label = NetSession.LabelOf(host) + "（" + new Uri(url).Host + "）";
        if (context.DryRun)
            return CapabilityResult.Planned("将探测 " + label + "（演练不发起网络请求）");

        return await ProbeAsync(label, url, honorProxy: true, context.Cancellation).ConfigureAwait(false);
    }

    /// <summary>
    /// 统一的 HTTP 探测：8 秒硬超时 + 全异常兜底。
    /// 只要拿到响应就算连通（4xx 也说明网络通，只是目标拒绝），5xx 视为目标不可用。
    /// </summary>
    private static async Task<CapabilityResult> ProbeAsync(
        string label, string url, bool honorProxy, CancellationToken cancellation)
    {
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(NetSession.TimeoutSeconds));

        var watch = Stopwatch.StartNew();
        try
        {
            using var client = NetSession.CreateClient(honorProxy);
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            using var response = await client
                .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeoutCts.Token)
                .ConfigureAwait(false);
            watch.Stop();

            var status = (int)response.StatusCode;
            var elapsed = watch.ElapsedMilliseconds;

            if (status >= 500)
                return CapabilityResult.Fail("NET_OFFLINE",
                    label + " 返回 HTTP " + status + "（目标暂不可用，耗时 " + elapsed + "ms）");

            return CapabilityResult.Success(label + " 连通 · HTTP " + status + " · " + elapsed + "ms");
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            return CapabilityResult.Fail("CAP_CANCELLED", "操作已取消");
        }
        catch (OperationCanceledException)
        {
            return CapabilityResult.Fail("NET_TIMEOUT",
                label + " 超时（>" + NetSession.TimeoutSeconds + " 秒）");
        }
        catch (Exception ex)
        {
            return CapabilityResult.Fail("NET_OFFLINE", label + " 失败：" + ex.Message);
        }
    }
}
