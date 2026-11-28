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
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace SL.Core.Capabilities.Executors;

/// <summary>一次服务器列表 ping 的结果。</summary>
public sealed record ServerPingResult(int LatencyMs, int Online, int MaxPlayers, string Version, string Motd)
{
    /// <summary>一句话摘要，供能力 Message 拼接。</summary>
    public string Summary => Online + "/" + MaxPlayers + " 人在线 · " + (Version.Length == 0 ? "版本未知" : Version);
}

/// <summary>
/// Minecraft 服务器列表 ping（SLPP，status 握手）。
/// 只用 TCP 直连，不解析 SRV 记录（与原版客户端一致：SRV 仅对默认端口生效，这里按显式地址连接）。
/// 失败一律抛异常，由能力层映射成 NET_OFFLINE / NET_TIMEOUT，不在底层吞错。
/// </summary>
public static class ServerPing
{
    /// <summary>status 请求包：长度 1，包 id 0。</summary>
    private static readonly byte[] StatusRequest = { 0x01, 0x00 };

    /// <summary>状态响应体上限（1 MB），防止对端返回超长包把内存吃满。</summary>
    private const int MaxResponseBytes = 1 << 20;

    /// <summary>查询服务器状态；超时由 timeout 控制，异常向上抛。</summary>
    public static async Task<ServerPingResult> QueryAsync(
        ServerEndpoint endpoint, TimeSpan timeout, CancellationToken cancellation)
    {
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        timeoutCts.CancelAfter(timeout);
        var token = timeoutCts.Token;

        var watch = Stopwatch.StartNew();

        using var client = new TcpClient { NoDelay = true };
        await client.ConnectAsync(endpoint.Host, endpoint.Port, token).ConfigureAwait(false);

        using var stream = client.GetStream();
        await stream.WriteAsync(BuildHandshake(endpoint), token).ConfigureAwait(false);
        await stream.WriteAsync(StatusRequest, token).ConfigureAwait(false);

        var length = await ReadVarIntAsync(stream, token).ConfigureAwait(false);
        if (length <= 0 || length > MaxResponseBytes)
            throw new InvalidDataException("状态响应长度异常：" + length);

        var body = new byte[length];
        await ReadExactAsync(stream, body, token).ConfigureAwait(false);
        watch.Stop();

        using var bodyStream = new MemoryStream(body, writable: false);
        var packetId = ReadVarInt(bodyStream);
        if (packetId != 0)
            throw new InvalidDataException("意外的状态包 id：" + packetId);

        var jsonLength = ReadVarInt(bodyStream);
        if (jsonLength < 0 || jsonLength > body.Length)
            throw new InvalidDataException("状态 JSON 长度异常：" + jsonLength);

        var jsonBytes = new byte[jsonLength];
        if (bodyStream.Read(jsonBytes, 0, jsonLength) != jsonLength)
            throw new InvalidDataException("状态 JSON 读取不完整");

        return Parse(Encoding.UTF8.GetString(jsonBytes), (int)watch.ElapsedMilliseconds);
    }

    // ============================== 报文构造 ==============================

    private static byte[] BuildHandshake(ServerEndpoint endpoint)
    {
        using var payload = new MemoryStream();
        WriteVarInt(payload, 0); // 包 id：handshake
        WriteVarInt(payload, -1); // 协议版本 -1：只做状态查询
        WriteMcString(payload, endpoint.Host);
        payload.WriteByte((byte)(endpoint.Port >> 8));
        payload.WriteByte((byte)(endpoint.Port & 0xFF));
        WriteVarInt(payload, 1); // 下一状态：status

        var packet = payload.ToArray();
        using var framed = new MemoryStream();
        WriteVarInt(framed, packet.Length);
        framed.Write(packet, 0, packet.Length);
        return framed.ToArray();
    }

    private static void WriteVarInt(Stream stream, int value)
    {
        var remaining = value;
        while (true)
        {
            if ((remaining & ~0x7F) == 0)
            {
                stream.WriteByte((byte)remaining);
                return;
            }

            stream.WriteByte((byte)((remaining & 0x7F) | 0x80));
            remaining = (int)((uint)remaining >> 7);
        }
    }

    private static void WriteMcString(Stream stream, string value)
    {
        var bytes = Encoding.UTF8.GetBytes(value);
        WriteVarInt(stream, bytes.Length);
        stream.Write(bytes, 0, bytes.Length);
    }

    private static int ReadVarInt(Stream stream)
    {
        var value = 0;
        var shift = 0;
        while (true)
        {
            var current = stream.ReadByte();
            if (current < 0)
                throw new EndOfStreamException("连接被服务器关闭");

            value |= (current & 0x7F) << shift;
            if ((current & 0x80) == 0)
                return value;

            shift += 7;
            if (shift > 35)
                throw new InvalidDataException("VarInt 过长");
        }
    }

    private static async Task<int> ReadVarIntAsync(Stream stream, CancellationToken token)
    {
        var value = 0;
        var shift = 0;
        var buffer = new byte[1];

        while (true)
        {
            var read = await stream.ReadAsync(buffer.AsMemory(0, 1), token).ConfigureAwait(false);
            if (read == 0)
                throw new EndOfStreamException("连接被服务器关闭");

            value |= (buffer[0] & 0x7F) << shift;
            if ((buffer[0] & 0x80) == 0)
                return value;

            shift += 7;
            if (shift > 35)
                throw new InvalidDataException("VarInt 过长");
        }
    }

    private static async Task ReadExactAsync(Stream stream, byte[] buffer, CancellationToken token)
    {
        var offset = 0;
        while (offset < buffer.Length)
        {
            var read = await stream.ReadAsync(buffer.AsMemory(offset, buffer.Length - offset), token)
                .ConfigureAwait(false);
            if (read == 0)
                throw new EndOfStreamException("连接被服务器关闭");
            offset += read;
        }
    }

    // ============================== 响应解析 ==============================

    private static ServerPingResult Parse(string json, int latencyMs)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        var version = "";
        if (root.TryGetProperty("version", out var versionNode) && versionNode.ValueKind == JsonValueKind.Object
                                                               && versionNode.TryGetProperty("name", out var versionName))
            version = versionName.GetString() ?? "";

        var online = 0;
        var max = 0;
        if (root.TryGetProperty("players", out var players) && players.ValueKind == JsonValueKind.Object)
        {
            if (players.TryGetProperty("online", out var onlineNode) && onlineNode.TryGetInt32(out var parsedOnline))
                online = parsedOnline;
            if (players.TryGetProperty("max", out var maxNode) && maxNode.TryGetInt32(out var parsedMax))
                max = parsedMax;
        }

        var motd = root.TryGetProperty("description", out var description)
            ? Flatten(StripFormatting(DescribeText(description, 0))).Trim()
            : "";

        return new ServerPingResult(latencyMs, online, max, version, motd);
    }

    /// <summary>MOTD 里的换行在单行 Message 里会串行，压成「 / 」分隔的一行。</summary>
    private static string Flatten(string text)
    {
        if (text.IndexOf('\n') < 0 && text.IndexOf('\r') < 0)
            return text;

        var lines = text.Replace("\r", "")
            .Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return string.Join(" / ", lines);
    }

    /// <summary>description 既可能是字符串，也可能是 {text, extra[]} 结构，递归拼出纯文本。</summary>
    private static string DescribeText(JsonElement element, int depth)
    {
        if (depth > 3)
            return "";

        switch (element.ValueKind)
        {
            case JsonValueKind.String:
                return element.GetString() ?? "";
            case JsonValueKind.Object:
            {
                var builder = new StringBuilder();
                if (element.TryGetProperty("text", out var text))
                    builder.Append(DescribeText(text, depth + 1));
                if (element.TryGetProperty("extra", out var extra) && extra.ValueKind == JsonValueKind.Array)
                {
                    foreach (var child in extra.EnumerateArray())
                        builder.Append(DescribeText(child, depth + 1));
                }

                return builder.ToString();
            }
            case JsonValueKind.Array:
            {
                var builder = new StringBuilder();
                foreach (var child in element.EnumerateArray())
                    builder.Append(DescribeText(child, depth + 1));
                return builder.ToString();
            }
            default:
                return "";
        }
    }

    /// <summary>去掉 §x 颜色/格式码，界面只显示纯文本。</summary>
    private static string StripFormatting(string text)
    {
        if (text.IndexOf('§') < 0)
            return text;

        var builder = new StringBuilder(text.Length);
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] == '§')
            {
                i++; // 跳过格式码本身
                continue;
            }

            builder.Append(text[i]);
        }

        return builder.ToString();
    }
}
