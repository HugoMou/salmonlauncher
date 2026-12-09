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

namespace SL.Core.Capabilities.Executors;

/// <summary>解析后的服务器地址：主机名（或 IP）与端口。</summary>
public sealed record ServerEndpoint(string Host, int Port)
{
    /// <summary>规范文本：IPv6 自动加方括号，端口总是显式给出。</summary>
    public string Text => Host.Contains(':', StringComparison.Ordinal)
        ? "[" + Host + "]:" + Port.ToString(CultureInfo.InvariantCulture)
        : Host + ":" + Port.ToString(CultureInfo.InvariantCulture);
}

/// <summary>
/// 服务器地址校验。Minecraft 允许 "host" 与 "host:port" 两种写法，
/// 这里统一抽出来，供 srv.add / srv.validateAddress / srv.ping 复用同一套规则。
/// </summary>
public static class ServerAddress
{
    /// <summary>Minecraft Java 版默认端口。</summary>
    public const int DefaultPort = 25565;

    private const int MaxHostLength = 253;

    /// <summary>
    /// 解析地址。失败时 error 给出中文原因，成功时 endpoint 为标准形式。
    /// 支持：[IPv6]:port、裸 IPv6、域名、IPv4。
    /// </summary>
    public static bool TryParse(string? raw, out ServerEndpoint endpoint, out string error)
    {
        endpoint = new ServerEndpoint("", DefaultPort);
        error = "";

        var text = (raw ?? "").Trim();
        if (text.Length == 0)
        {
            error = "地址不能为空";
            return false;
        }

        if (text.Contains("://", StringComparison.Ordinal))
        {
            error = "地址不要带协议前缀（例如 minecraft://）";
            return false;
        }

        if (text.Contains('/') || text.Contains('\\'))
        {
            error = "地址不能包含斜杠";
            return false;
        }

        if (text.Any(char.IsWhiteSpace))
        {
            error = "地址不能包含空白字符";
            return false;
        }

        string host;
        var port = DefaultPort;

        if (text[0] == '[')
        {
            var close = text.IndexOf(']');
            if (close < 0)
            {
                error = "IPv6 地址缺少右方括号";
                return false;
            }

            host = text[1..close];
            var rest = text[(close + 1)..];
            if (rest.Length > 0)
            {
                if (rest[0] != ':')
                {
                    error = "IPv6 地址后面只能是 :端口";
                    return false;
                }

                if (!TryParsePort(rest[1..], out port, out error))
                    return false;
            }
        }
        else
        {
            var colonCount = text.Count(c => c == ':');
            var lastColon = text.LastIndexOf(':');

            if (colonCount == 1 && lastColon > 0)
            {
                host = text[..lastColon];
                if (!TryParsePort(text[(lastColon + 1)..], out port, out error))
                    return false;
            }
            else
            {
                // 没有端口，或裸 IPv6（含多个冒号）整串都当主机
                host = text;
            }
        }

        if (host.Length == 0)
        {
            error = "主机名不能为空";
            return false;
        }

        if (host.Length > MaxHostLength)
        {
            error = "主机名过长（最多 " + MaxHostLength + " 个字符）";
            return false;
        }

        if (!IsValidHost(host))
        {
            error = "主机名含有非法字符（只允许字母、数字、点、短横线、下划线与 IPv6 冒号）";
            return false;
        }

        endpoint = new ServerEndpoint(host, port);
        return true;
    }

    private static bool TryParsePort(string raw, out int port, out string error)
    {
        port = DefaultPort;
        error = "";

        if (raw.Length == 0)
        {
            error = "端口不能为空（冒号后面要写端口）";
            return false;
        }

        if (!int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
        {
            error = "端口必须是数字";
            return false;
        }

        if (parsed < 1 || parsed > 65535)
        {
            error = "端口范围应为 1-65535";
            return false;
        }

        port = parsed;
        return true;
    }

    private static bool IsValidHost(string host)
    {
        foreach (var c in host)
        {
            if (c < 128 && char.IsLetterOrDigit(c))
                continue;

            switch (c)
            {
                case '-':
                case '.':
                case '_':
                case ':':
                    continue;
                default:
                    return false;
            }
        }

        return true;
    }
}
