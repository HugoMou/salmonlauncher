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
using System.Text;

namespace SL.Core.Capabilities.Executors;

/// <summary>
/// servers.dat 的最小 NBT 读写（未压缩的命名二进制标签，Java 版服务器列表文件）。
/// 只处理根 Compound 下的 servers 列表，其余标签一律按类型跳过，
/// 因此对原版写入的图标、hideAddress 等字段保持只读兼容。
/// 说明：这里的字符串按 UTF-8 处理（Java 的 DataOutput 用 modified UTF-8，
/// 对常用 BMP 字符与本实现字节一致），不引入第三方 NBT 库。
/// </summary>
public static class ServerDat
{
    // NBT 标签类型常量
    private const byte TagEnd = 0;
    private const byte TagByte = 1;
    private const byte TagShort = 2;
    private const byte TagInt = 3;
    private const byte TagLong = 4;
    private const byte TagFloat = 5;
    private const byte TagDouble = 6;
    private const byte TagByteArray = 7;
    private const byte TagString = 8;
    private const byte TagList = 9;
    private const byte TagCompound = 10;
    private const byte TagIntArray = 11;
    private const byte TagLongArray = 12;

    /// <summary>单个 Compound 的嵌套深度上限，防止损坏文件导致无限递归。</summary>
    private const int MaxDepth = 32;

    // ============================== 读 ==============================

    /// <summary>读取 servers.dat 文件。</summary>
    public static IReadOnlyList<ServerEntry> ReadFile(string path)
    {
        using var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        return Read(stream);
    }

    /// <summary>从流里读取服务器列表；结构不合法时抛 InvalidDataException / EndOfStreamException。</summary>
    public static IReadOnlyList<ServerEntry> Read(Stream stream)
    {
        var rootType = ReadTagType(stream);
        if (rootType != TagCompound)
            throw new InvalidDataException("servers.dat 根标签不是 Compound（文件可能不是服务器列表）");

        ReadNbtString(stream); // 根标签名，原版为空串

        var result = new List<ServerEntry>();
        var depth = 0;
        while (true)
        {
            var type = ReadTagType(stream);
            if (type == TagEnd)
                break;

            var name = ReadNbtString(stream);
            if (type == TagList && string.Equals(name, "servers", StringComparison.Ordinal))
            {
                var elementType = ReadTagType(stream);
                var count = ReadInt32Be(stream);
                if (count < 0 || count > 1 << 16)
                    throw new InvalidDataException("servers.dat 的服务器数量异常：" + count);

                for (var i = 0; i < count; i++)
                {
                    if (elementType != TagCompound)
                    {
                        SkipPayload(stream, elementType, depth + 1);
                        continue;
                    }

                    var entry = ReadServerCompound(stream, depth + 1);
                    if (entry is not null)
                        result.Add(entry);
                }

                continue;
            }

            SkipPayload(stream, type, depth + 1);
        }

        return result;
    }

    private static ServerEntry? ReadServerCompound(Stream stream, int depth)
    {
        if (depth > MaxDepth)
            throw new InvalidDataException("servers.dat 嵌套过深");

        var name = "";
        var address = "";
        var favorite = false;

        while (true)
        {
            var type = ReadTagType(stream);
            if (type == TagEnd)
                break;

            var key = ReadNbtString(stream);
            if (type == TagString && string.Equals(key, "name", StringComparison.Ordinal))
            {
                name = ReadNbtString(stream);
                continue;
            }

            if (type == TagString && string.Equals(key, "ip", StringComparison.Ordinal))
            {
                address = ReadNbtString(stream);
                continue;
            }

            // 本启动器导出的收藏标记；原版不认识会忽略，重存时丢弃，不影响游戏
            if (type == TagByte && string.Equals(key, "slFavorite", StringComparison.Ordinal))
            {
                favorite = ReadRawByte(stream) != 0;
                continue;
            }

            SkipPayload(stream, type, depth + 1);
        }

        if (address.Length == 0)
            return null;

        return new ServerEntry
        {
            Name = name.Length == 0 ? address : name,
            Address = address,
            Favorite = favorite,
            AddedAt = DateTimeOffset.Now,
        };
    }

    // ============================== 写 ==============================

    /// <summary>写 servers.dat（先写临时文件再整体替换，避免留下半个文件）。</summary>
    public static void WriteFile(string path, IReadOnlyList<ServerEntry> servers)
    {
        var full = Path.GetFullPath(path);
        var dir = Path.GetDirectoryName(full);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        var tmp = full + ".tmp";
        using (var stream = File.Create(tmp))
            Write(stream, servers);

        File.Move(tmp, full, overwrite: true);
    }

    /// <summary>把服务器列表写成原版可读的 NBT 结构。</summary>
    public static void Write(Stream stream, IReadOnlyList<ServerEntry> servers)
    {
        // 根 Compound（空名字）
        WriteTagType(stream, TagCompound);
        WriteNbtString(stream, "");

        // servers: List<Compound>
        WriteTagType(stream, TagList);
        WriteNbtString(stream, "servers");
        WriteTagType(stream, TagCompound);
        WriteInt32Be(stream, servers.Count);

        foreach (var entry in servers)
        {
            WriteTagType(stream, TagString);
            WriteNbtString(stream, "name");
            WriteNbtString(stream, entry.Name);

            WriteTagType(stream, TagString);
            WriteNbtString(stream, "ip");
            WriteNbtString(stream, entry.Address);

            // 原版字段：是否隐藏地址、是否接受服务器材质
            WriteTagType(stream, TagByte);
            WriteNbtString(stream, "hideAddress");
            WriteRawByte(stream, 0);

            WriteTagType(stream, TagByte);
            WriteNbtString(stream, "acceptTextures");
            WriteRawByte(stream, 1);

            // 收藏标记（本启动器自定义键）
            WriteTagType(stream, TagByte);
            WriteNbtString(stream, "slFavorite");
            WriteRawByte(stream, entry.Favorite ? (byte)1 : (byte)0);

            WriteTagType(stream, TagEnd);
        }

        WriteTagType(stream, TagEnd);
    }

    // ============================== 基础 IO ==============================

    private static byte ReadTagType(Stream stream) => ReadRawByte(stream);

    private static void WriteTagType(Stream stream, byte type) => WriteRawByte(stream, type);

    private static byte ReadRawByte(Stream stream)
    {
        var value = stream.ReadByte();
        if (value < 0)
            throw new EndOfStreamException("servers.dat 提前结束");
        return (byte)value;
    }

    private static void WriteRawByte(Stream stream, byte value) => stream.WriteByte(value);

    private static byte[] ReadBytes(Stream stream, int count)
    {
        if (count < 0)
            throw new InvalidDataException("servers.dat 出现负长度");

        var buffer = new byte[count];
        var offset = 0;
        while (offset < count)
        {
            var read = stream.Read(buffer, offset, count - offset);
            if (read <= 0)
                throw new EndOfStreamException("servers.dat 提前结束");
            offset += read;
        }

        return buffer;
    }

    private static void SkipBytes(Stream stream, long count)
    {
        if (count <= 0)
            return;

        var buffer = new byte[(int)Math.Min(count, 4096)];
        var remaining = count;
        while (remaining > 0)
        {
            var want = (int)Math.Min(remaining, buffer.Length);
            var read = stream.Read(buffer, 0, want);
            if (read <= 0)
                throw new EndOfStreamException("servers.dat 提前结束");
            remaining -= read;
        }
    }

    private static ushort ReadUInt16Be(Stream stream)
    {
        var high = ReadRawByte(stream);
        var low = ReadRawByte(stream);
        return (ushort)((high << 8) | low);
    }

    private static void WriteUInt16Be(Stream stream, ushort value)
    {
        WriteRawByte(stream, (byte)(value >> 8));
        WriteRawByte(stream, (byte)(value & 0xFF));
    }

    private static int ReadInt32Be(Stream stream)
    {
        var a = ReadRawByte(stream);
        var b = ReadRawByte(stream);
        var c = ReadRawByte(stream);
        var d = ReadRawByte(stream);
        return (a << 24) | (b << 16) | (c << 8) | d;
    }

    private static void WriteInt32Be(Stream stream, int value)
    {
        WriteRawByte(stream, (byte)(value >> 24));
        WriteRawByte(stream, (byte)((value >> 16) & 0xFF));
        WriteRawByte(stream, (byte)((value >> 8) & 0xFF));
        WriteRawByte(stream, (byte)(value & 0xFF));
    }

    private static string ReadNbtString(Stream stream)
    {
        var length = ReadUInt16Be(stream);
        return Encoding.UTF8.GetString(ReadBytes(stream, length));
    }

    private static void WriteNbtString(Stream stream, string value)
    {
        var bytes = Encoding.UTF8.GetBytes(value);
        if (bytes.Length > ushort.MaxValue)
            throw new InvalidDataException("字符串过长，无法写入 servers.dat");

        WriteUInt16Be(stream, (ushort)bytes.Length);
        stream.Write(bytes, 0, bytes.Length);
    }

    /// <summary>按标签类型跳过 payload，不关心的字段全部走这里。</summary>
    private static void SkipPayload(Stream stream, byte type, int depth)
    {
        if (depth > MaxDepth)
            throw new InvalidDataException("servers.dat 嵌套过深");

        switch (type)
        {
            case TagByte:
                SkipBytes(stream, 1);
                break;
            case TagShort:
                SkipBytes(stream, 2);
                break;
            case TagInt:
            case TagFloat:
                SkipBytes(stream, 4);
                break;
            case TagLong:
            case TagDouble:
                SkipBytes(stream, 8);
                break;
            case TagByteArray:
                SkipBytes(stream, ReadInt32Be(stream));
                break;
            case TagString:
                SkipBytes(stream, ReadUInt16Be(stream));
                break;
            case TagList:
            {
                var elementType = ReadTagType(stream);
                var count = ReadInt32Be(stream);
                if (count < 0 || count > 1 << 20)
                    throw new InvalidDataException("servers.dat 列表长度异常：" + count);

                for (var i = 0; i < count; i++)
                    SkipPayload(stream, elementType, depth + 1);
                break;
            }
            case TagCompound:
            {
                while (true)
                {
                    var childType = ReadTagType(stream);
                    if (childType == TagEnd)
                        break;

                    SkipBytes(stream, ReadUInt16Be(stream)); // 子标签名
                    SkipPayload(stream, childType, depth + 1);
                }
                break;
            }
            case TagIntArray:
                SkipBytes(stream, (long)ReadInt32Be(stream) * 4);
                break;
            case TagLongArray:
                SkipBytes(stream, (long)ReadInt32Be(stream) * 8);
                break;
            default:
                throw new InvalidDataException("未知的 NBT 标签类型：" + type);
        }
    }
}
