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
using System.Buffers.Binary;
using System.Formats.Tar;
using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using SL.Core.Instances;
using SL.Data.Storage;

namespace SL.Core.Capabilities.Executors;

// 存档（世界）域的公共支撑层：路径解析、目录遍历与过滤、NBT 解析、归档打包解包、
// 尺寸/哈希统计、结果表格渲染。全部按真实文件系统语义实现，不依赖任何不存在的 API。

/// <summary>存档域的路径约定：全部落在实例目录内。</summary>
internal static class WorldPaths
{
    /// <summary>启动器写在存档目录里的元数据文件名（标签、备注、锁记录）。</summary>
    public const string MetaFileName = "sl-world.json";

    /// <summary>启动器写的锁标记文件名。</summary>
    public const string LockFileName = "sl-world.lock";

    /// <summary>实例根目录。</summary>
    public static string InstancesRoot => Boot.Runtime.InstancesDir;

    /// <summary>某个实例的目录。</summary>
    public static string InstanceDirOf(string instanceId) => InstanceRegistry.InstanceDirOf(instanceId);

    /// <summary>某个实例的存档根目录（saves）。</summary>
    public static string SavesDirOf(string instanceId)
        => Path.Combine(InstanceDirOf(instanceId), "saves");

    /// <summary>某个存档的目录。</summary>
    public static string WorldDirOf(string instanceId, string worldName)
        => Path.Combine(SavesDirOf(instanceId), worldName);

    /// <summary>存档快照目录（backups/worlds）。</summary>
    public static string SnapshotDirOf(string instanceId)
        => Path.Combine(InstanceDirOf(instanceId), "backups", "worlds");

    /// <summary>存档导出目录（backups/exports）。</summary>
    public static string ExportDirOf(string instanceId)
        => Path.Combine(InstanceDirOf(instanceId), "backups", "exports");

    /// <summary>存档回收站目录（trash/worlds）。</summary>
    public static string TrashDirOf(string instanceId)
        => Path.Combine(InstanceDirOf(instanceId), "trash", "worlds");

    /// <summary>标签索引文件路径（meta/world-tags.json）。</summary>
    public static string TagIndexPathOf(string instanceId)
        => Path.Combine(InstanceDirOf(instanceId), "meta", "world-tags.json");

    /// <summary>时间戳：用于备份/快照文件名的 yyyyMMdd-HHmmss。</summary>
    public static string Stamp()
        => DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);

    /// <summary>存档名是否可以直接当目录名使用（挡住路径穿越与非法字符）。</summary>
    public static bool IsSafeWorldName(string name)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length > 120)
            return false;
        if (!string.Equals(name, name.Trim(), StringComparison.Ordinal))
            return false;
        if (name is "." or "..")
            return false;
        if (name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            return false;
        if (name.Contains('/') || name.Contains('\\') || name.Contains(':'))
            return false;
        return true;
    }

    /// <summary>把用户输入清洗成可用的存档名。</summary>
    public static string SanitizeWorldName(string name)
    {
        var builder = new StringBuilder(name.Length);
        foreach (var ch in name.Trim())
        {
            if (Array.IndexOf(Path.GetInvalidFileNameChars(), ch) >= 0 || ch is '/' or '\\' or ':')
                builder.Append('-');
            else
                builder.Append(ch);
        }

        var cleaned = builder.ToString().Trim().Trim('.');
        if (cleaned.Length == 0)
            return "world";
        return cleaned.Length > 120 ? cleaned[..120] : cleaned;
    }

    /// <summary>解析实例 id：显式参数优先，否则取最近安装的实例。</summary>
    public static bool TryResolveInstance(string requested, out string instanceId, out string error)
    {
        instanceId = requested;
        error = "";

        if (instanceId.Length == 0)
        {
            var latest = InstanceRegistry.Latest();
            if (latest is null)
            {
                error = "本机还没有已安装实例，请先在「资源 → 游戏版本」安装一个版本";
                return false;
            }

            instanceId = latest.InstanceId;
        }

        if (!Directory.Exists(InstanceDirOf(instanceId)))
        {
            error = "实例不存在：" + instanceId;
            return false;
        }

        return true;
    }

    /// <summary>解析存档目录：名字必须合法且目录真实存在。</summary>
    public static bool TryResolveWorld(string instanceId, string worldName, out string worldDir, out string error)
    {
        worldDir = "";
        error = "";

        if (!IsSafeWorldName(worldName))
        {
            error = "存档名非法：" + worldName;
            return false;
        }

        worldDir = WorldDirOf(instanceId, worldName);
        if (!Directory.Exists(worldDir))
        {
            error = "实例 " + instanceId + " 下没有存档 " + worldName;
            return false;
        }

        return true;
    }
}

/// <summary>范围过滤：把存档里的大目录拆开，按用途挑选是否入库。</summary>
internal sealed record WorldInclude(
    bool LevelDat,
    bool PlayerData,
    bool Region,
    bool Icon,
    bool DataPacks,
    bool SessionLock)
{
    /// <summary>全量。</summary>
    public static WorldInclude All => new(true, true, true, true, true, true);
}

/// <summary>目标已存在时的处理方式。</summary>
internal enum WorldConflict
{
    /// <summary>跳过不覆盖。</summary>
    Skip,

    /// <summary>直接覆盖。</summary>
    Replace,

    /// <summary>换个名字再写。</summary>
    Rename,
}

/// <summary>存档目录里的文件操作：统计、复制、过滤、哈希。</summary>
internal static class WorldFiles
{
    /// <summary>递归统计目录占用字节数，读不到的文件跳过。</summary>
    public static long DirSize(string dir)
    {
        if (!Directory.Exists(dir))
            return 0;

        var total = 0L;
        try
        {
            foreach (var file in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
            {
                try
                {
                    total += new FileInfo(file).Length;
                }
                catch (IOException)
                {
                    // 文件刚好被删除或占用：不计入。
                }
                catch (UnauthorizedAccessException)
                {
                    // 无权限的文件跳过。
                }
            }
        }
        catch (IOException)
        {
            // 目录在遍历中消失：返回已统计部分。
        }
        catch (UnauthorizedAccessException)
        {
        }

        return total;
    }

    /// <summary>把字节数格式化成 1.23 GB 这类字符串。</summary>
    public static string Human(long bytes)
    {
        if (bytes < 1024)
            return bytes.ToString(CultureInfo.InvariantCulture) + " B";

        string[] units = { "KB", "MB", "GB", "TB" };
        var value = bytes / 1024d;
        var unit = 0;
        while (value >= 1024d && unit < units.Length - 1)
        {
            value /= 1024d;
            unit++;
        }

        return value.ToString("0.##", CultureInfo.InvariantCulture) + " " + units[unit];
    }

    /// <summary>确保文件所在的父目录存在。</summary>
    public static void EnsureParent(string path)
    {
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);
    }

    /// <summary>单个文件的 SHA-256（小写十六进制）。</summary>
    public static string Sha256OfFile(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
    }

    /// <summary>删除目录树并返回释放的字节数。</summary>
    public static long DeleteTree(string dir)
    {
        if (!Directory.Exists(dir))
            return 0;

        var size = DirSize(dir);
        Directory.Delete(dir, recursive: true);
        return size;
    }

    /// <summary>某个存档里所有文件的相对路径（统一用 / 分隔）。</summary>
    public static IReadOnlyList<string> RelativeFiles(string root)
    {
        if (!Directory.Exists(root))
            return Array.Empty<string>();

        return Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)
            .Select(p => Path.GetRelativePath(root, p).Replace('\\', '/'))
            .OrderBy(p => p, StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>按范围过滤后的真实文件路径。</summary>
    public static IEnumerable<string> FilesIncluding(string root, WorldInclude include)
    {
        if (!Directory.Exists(root))
            yield break;

        foreach (var file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(root, file).Replace('\\', '/');
            if (Includes(relative, include))
                yield return file;
        }
    }

    /// <summary>判断某个相对路径是否属于本次范围（未知文件默认带上，避免丢 data 之类）。</summary>
    public static bool Includes(string relativePath, WorldInclude include)
    {
        var relative = relativePath.Replace('\\', '/');

        if (relative.Equals("level.dat", StringComparison.OrdinalIgnoreCase)
            || relative.Equals("level.dat_old", StringComparison.OrdinalIgnoreCase))
            return include.LevelDat;

        if (relative.Equals("icon.png", StringComparison.OrdinalIgnoreCase))
            return include.Icon;

        if (relative.Equals("session.lock", StringComparison.OrdinalIgnoreCase))
            return include.SessionLock;

        if (relative.Equals(WorldPaths.MetaFileName, StringComparison.OrdinalIgnoreCase))
            return true;

        if (relative.StartsWith("playerdata/", StringComparison.OrdinalIgnoreCase)
            || relative.StartsWith("stats/", StringComparison.OrdinalIgnoreCase)
            || relative.StartsWith("advancements/", StringComparison.OrdinalIgnoreCase))
            return include.PlayerData;

        if (relative.StartsWith("region/", StringComparison.OrdinalIgnoreCase)
            || relative.StartsWith("DIM-1/", StringComparison.OrdinalIgnoreCase)
            || relative.StartsWith("DIM1/", StringComparison.OrdinalIgnoreCase)
            || relative.StartsWith("entities/", StringComparison.OrdinalIgnoreCase)
            || relative.StartsWith("poi/", StringComparison.OrdinalIgnoreCase))
            return include.Region;

        if (relative.StartsWith("datapacks/", StringComparison.OrdinalIgnoreCase))
            return include.DataPacks;

        return true;
    }

    /// <summary>按范围复制目录树；返回实际复制的文件数。</summary>
    public static int CopyTree(string sourceDir, string targetDir, WorldInclude include, WorldConflict conflict, out int skipped)
    {
        var copied = 0;
        skipped = 0;
        Directory.CreateDirectory(targetDir);

        foreach (var file in FilesIncluding(sourceDir, include))
        {
            var relative = Path.GetRelativePath(sourceDir, file);
            var target = Path.Combine(targetDir, relative);
            EnsureParent(target);

            if (File.Exists(target))
            {
                switch (conflict)
                {
                    case WorldConflict.Skip:
                        skipped++;
                        continue;
                    case WorldConflict.Rename:
                        target = UniquePath(target);
                        break;
                }
            }

            File.Copy(file, target, overwrite: true);
            copied++;
        }

        return copied;
    }

    /// <summary>给已存在的路径追加序号，直到不冲突。</summary>
    public static string UniquePath(string path)
    {
        var dir = Path.GetDirectoryName(path) ?? "";
        var stem = Path.GetFileNameWithoutExtension(path);
        var ext = Path.GetExtension(path);

        for (var i = 2; i < 10000; i++)
        {
            var candidate = Path.Combine(dir, stem + " (" + i.ToString(CultureInfo.InvariantCulture) + ")" + ext);
            if (!File.Exists(candidate) && !Directory.Exists(candidate))
                return candidate;
        }

        return path + "-" + Guid.NewGuid().ToString("N")[..8];
    }

    /// <summary>把带冲突策略的写入目标换算成最终路径；返回 null 表示跳过。</summary>
    public static string? ResolveConflict(string target, WorldConflict conflict)
    {
        if (!File.Exists(target) && !Directory.Exists(target))
            return target;

        return conflict switch
        {
            WorldConflict.Skip => null,
            WorldConflict.Rename => UniquePath(target),
            _ => target,
        };
    }
}

/// <summary>存档元数据（标签 / 备注 / 锁记录），落在存档目录内的 sl-world.json。</summary>
internal sealed class WorldMeta
{
    /// <summary>标签列表。</summary>
    public List<string> Tags { get; set; } = new();

    /// <summary>备注文本。</summary>
    public string? Note { get; set; }

    /// <summary>备注最后写入时间。</summary>
    public DateTimeOffset? NoteUpdatedAt { get; set; }

    /// <summary>是否被启动器锁定。</summary>
    public bool Locked { get; set; }

    /// <summary>加锁时间。</summary>
    public DateTimeOffset? LockedAt { get; set; }

    /// <summary>最近一次写回时间。</summary>
    public DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>存档元数据的读写。</summary>
internal static class WorldMetaStore
{
    /// <summary>元数据文件路径。</summary>
    public static string PathOf(string worldDir) => Path.Combine(worldDir, WorldPaths.MetaFileName);

    /// <summary>读取元数据；缺失或损坏时返回空对象。</summary>
    public static WorldMeta Load(string worldDir)
    {
        var meta = AtomicJsonFile.Load<WorldMeta>(PathOf(worldDir));
        meta.Tags ??= new List<string>();
        return meta;
    }

    /// <summary>写回元数据（原子替换）。</summary>
    public static void Save(string worldDir, WorldMeta meta)
    {
        meta.UpdatedAt = DateTimeOffset.Now;
        AtomicJsonFile.Save(PathOf(worldDir), meta);
    }
}

/// <summary>NBT 列表标签的载荷。</summary>
internal sealed class WorldNbtList
{
    public WorldNbtList(byte elementType, List<WorldNbtTag> items)
    {
        ElementType = elementType;
        Items = items;
    }

    /// <summary>元素标签类型。</summary>
    public byte ElementType { get; }

    /// <summary>元素。</summary>
    public List<WorldNbtTag> Items { get; }
}

/// <summary>一个 NBT 标签：类型 + 名字 + 载荷。</summary>
internal sealed class WorldNbtTag
{
    public WorldNbtTag(byte type, string name)
    {
        Type = type;
        Name = name;
    }

    /// <summary>标签类型（10 表示 Compound）。</summary>
    public byte Type { get; }

    /// <summary>标签名。</summary>
    public string Name { get; set; }

    /// <summary>载荷：数值 / 字符串 / 数组 / List&lt;WorldNbtTag&gt; / WorldNbtList。</summary>
    public object? Value { get; set; }
}

/// <summary>
/// 最小可用的 Minecraft NBT 读写：够读 level.dat 的 Data 复合体、改 LevelName 并原样写回。
/// 只做无损往返，不做语义校验之外的修补。
/// </summary>
internal static class WorldNbt
{
    public const byte TagEnd = 0;
    public const byte TagByte = 1;
    public const byte TagShort = 2;
    public const byte TagInt = 3;
    public const byte TagLong = 4;
    public const byte TagFloat = 5;
    public const byte TagDouble = 6;
    public const byte TagByteArray = 7;
    public const byte TagString = 8;
    public const byte TagList = 9;
    public const byte TagCompound = 10;
    public const byte TagIntArray = 11;
    public const byte TagLongArray = 12;

    private const int MaxDepth = 64;
    private const int MaxElements = 16 * 1024 * 1024;

    /// <summary>解析未压缩的 NBT 字节；根标签必须是 Compound。</summary>
    public static WorldNbtTag? TryParse(byte[] payload, out string error)
    {
        error = "";
        try
        {
            var cursor = new NbtCursor(payload);
            var type = cursor.U8();
            if (type != TagCompound)
            {
                error = "根标签不是 Compound（实际类型 " + type.ToString(CultureInfo.InvariantCulture) + "）";
                return null;
            }

            var root = new WorldNbtTag(type, cursor.Str());
            ParseCompound(cursor, root, 1);
            return root;
        }
        catch (InvalidDataException ex)
        {
            error = "NBT 解析失败：" + ex.Message;
            return null;
        }
        catch (FormatException ex)
        {
            error = "NBT 解析失败：" + ex.Message;
            return null;
        }
    }

    /// <summary>把标签树序列化成未压缩的 NBT 字节。</summary>
    public static byte[] Serialize(WorldNbtTag root)
    {
        var writer = new NbtWriter();
        writer.U8(root.Type);
        writer.Str(root.Name);
        WritePayload(writer, root);
        return writer.ToArray();
    }

    /// <summary>按路径取标签，例如 Data/LevelName、Data/Player/Inventory。</summary>
    public static WorldNbtTag? Find(WorldNbtTag? root, string path)
    {
        if (root is null)
            return null;

        var node = root;
        foreach (var segment in path.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            if (node.Type == TagCompound && node.Value is List<WorldNbtTag> children)
            {
                var hit = children.FirstOrDefault(t => string.Equals(t.Name, segment, StringComparison.Ordinal));
                if (hit is null)
                    return null;
                node = hit;
                continue;
            }

            if (node.Type == TagList
                && node.Value is WorldNbtList list
                && int.TryParse(segment, NumberStyles.Integer, CultureInfo.InvariantCulture, out var index)
                && index >= 0
                && index < list.Items.Count)
            {
                node = list.Items[index];
                continue;
            }

            return null;
        }

        return node;
    }

    /// <summary>取字符串值。</summary>
    public static string? GetString(WorldNbtTag? root, string path)
        => Find(root, path)?.Value as string;

    /// <summary>取整数值。</summary>
    public static int? GetInt(WorldNbtTag? root, string path)
        => Find(root, path)?.Value is int value ? value : null;

    /// <summary>取长整数值。</summary>
    public static long? GetLong(WorldNbtTag? root, string path)
        => Find(root, path)?.Value is long value ? value : null;

    /// <summary>改字符串值；目标标签不存在时按需补一个。</summary>
    public static bool SetString(WorldNbtTag root, string path, string value, bool createMissing)
    {
        var slash = path.LastIndexOf('/');
        var parentPath = slash < 0 ? "" : path[..slash];
        var leaf = slash < 0 ? path : path[(slash + 1)..];
        var parent = parentPath.Length == 0 ? root : Find(root, parentPath);

        if (parent?.Value is not List<WorldNbtTag> children)
            return false;

        var tag = children.FirstOrDefault(t => string.Equals(t.Name, leaf, StringComparison.Ordinal));
        if (tag is null)
        {
            if (!createMissing)
                return false;
            tag = new WorldNbtTag(TagString, leaf) { Value = value };
            children.Add(tag);
            return true;
        }

        if (tag.Type != TagString)
            return false;

        tag.Value = value;
        return true;
    }

    private static void ParseCompound(NbtCursor cursor, WorldNbtTag tag, int depth)
    {
        if (depth > MaxDepth)
            throw new InvalidDataException("NBT 嵌套超过 " + MaxDepth.ToString(CultureInfo.InvariantCulture) + " 层");

        var children = new List<WorldNbtTag>();
        while (true)
        {
            var type = cursor.U8();
            if (type == TagEnd)
                break;

            var child = new WorldNbtTag(type, cursor.Str());
            ParsePayload(cursor, child, depth);
            children.Add(child);
        }

        tag.Value = children;
    }

    private static void ParsePayload(NbtCursor cursor, WorldNbtTag tag, int depth)
    {
        switch (tag.Type)
        {
            case TagByte:
                tag.Value = (sbyte)cursor.U8();
                break;
            case TagShort:
                tag.Value = cursor.I16();
                break;
            case TagInt:
                tag.Value = cursor.I32();
                break;
            case TagLong:
                tag.Value = cursor.I64();
                break;
            case TagFloat:
                tag.Value = cursor.F32();
                break;
            case TagDouble:
                tag.Value = cursor.F64();
                break;
            case TagByteArray:
            {
                var length = cursor.I32();
                if (length < 0 || length > MaxElements)
                    throw new InvalidDataException("字节数组长度异常：" + length.ToString(CultureInfo.InvariantCulture));
                tag.Value = cursor.Bytes(length);
                break;
            }
            case TagString:
                tag.Value = cursor.Str();
                break;
            case TagList:
            {
                var elementType = cursor.U8();
                var count = cursor.I32();
                if (count < 0 || count > MaxElements)
                    throw new InvalidDataException("列表长度异常：" + count.ToString(CultureInfo.InvariantCulture));

                var items = new List<WorldNbtTag>(Math.Min(count, 4096));
                for (var i = 0; i < count; i++)
                {
                    var item = new WorldNbtTag(elementType, "");
                    ParsePayload(cursor, item, depth + 1);
                    items.Add(item);
                }

                tag.Value = new WorldNbtList(elementType, items);
                break;
            }
            case TagCompound:
                ParseCompound(cursor, tag, depth + 1);
                break;
            case TagIntArray:
            {
                var length = cursor.I32();
                if (length < 0 || length > MaxElements)
                    throw new InvalidDataException("整数数组长度异常：" + length.ToString(CultureInfo.InvariantCulture));
                var values = new int[length];
                for (var i = 0; i < length; i++)
                    values[i] = cursor.I32();
                tag.Value = values;
                break;
            }
            case TagLongArray:
            {
                var length = cursor.I32();
                if (length < 0 || length > MaxElements)
                    throw new InvalidDataException("长整数数组长度异常：" + length.ToString(CultureInfo.InvariantCulture));
                var values = new long[length];
                for (var i = 0; i < length; i++)
                    values[i] = cursor.I64();
                tag.Value = values;
                break;
            }
            default:
                throw new InvalidDataException("未知标签类型：" + tag.Type.ToString(CultureInfo.InvariantCulture));
        }
    }

    private static void WritePayload(NbtWriter writer, WorldNbtTag tag)
    {
        switch (tag.Type)
        {
            case TagByte:
                writer.U8((byte)(sbyte)(tag.Value ?? (sbyte)0));
                break;
            case TagShort:
                writer.I16(tag.Value is short s ? s : (short)0);
                break;
            case TagInt:
                writer.I32(tag.Value is int i ? i : 0);
                break;
            case TagLong:
                writer.I64(tag.Value is long l ? l : 0L);
                break;
            case TagFloat:
                writer.F32(tag.Value is float f ? f : 0f);
                break;
            case TagDouble:
                writer.F64(tag.Value is double d ? d : 0d);
                break;
            case TagByteArray:
                writer.Bytes(tag.Value as byte[] ?? Array.Empty<byte>());
                break;
            case TagString:
                writer.Str(tag.Value as string ?? "");
                break;
            case TagList:
            {
                var list = tag.Value as WorldNbtList ?? new WorldNbtList(TagEnd, new List<WorldNbtTag>());
                writer.U8(list.ElementType);
                writer.I32(list.Items.Count);
                foreach (var item in list.Items)
                    WritePayload(writer, item);
                break;
            }
            case TagCompound:
            {
                var children = tag.Value as List<WorldNbtTag> ?? new List<WorldNbtTag>();
                foreach (var child in children)
                {
                    writer.U8(child.Type);
                    writer.Str(child.Name);
                    WritePayload(writer, child);
                }

                writer.U8(TagEnd);
                break;
            }
            case TagIntArray:
            {
                var values = tag.Value as int[] ?? Array.Empty<int>();
                writer.I32(values.Length);
                foreach (var value in values)
                    writer.I32(value);
                break;
            }
            case TagLongArray:
            {
                var values = tag.Value as long[] ?? Array.Empty<long>();
                writer.I32(values.Length);
                foreach (var value in values)
                    writer.I64(value);
                break;
            }
            default:
                writer.U8(TagEnd);
                break;
        }
    }

    /// <summary>大端只读游标。</summary>
    private sealed class NbtCursor
    {
        private readonly byte[] _data;
        private int _position;

        public NbtCursor(byte[] data) => _data = data;

        private void Need(int count)
        {
            if (count < 0 || _position + count > _data.Length)
                throw new InvalidDataException("数据提前结束（偏移 " + _position.ToString(CultureInfo.InvariantCulture) + "）");
        }

        public byte U8()
        {
            Need(1);
            return _data[_position++];
        }

        public short I16()
        {
            Need(2);
            var value = BinaryPrimitives.ReadInt16BigEndian(_data.AsSpan(_position, 2));
            _position += 2;
            return value;
        }

        public ushort U16()
        {
            Need(2);
            var value = BinaryPrimitives.ReadUInt16BigEndian(_data.AsSpan(_position, 2));
            _position += 2;
            return value;
        }

        public int I32()
        {
            Need(4);
            var value = BinaryPrimitives.ReadInt32BigEndian(_data.AsSpan(_position, 4));
            _position += 4;
            return value;
        }

        public long I64()
        {
            Need(8);
            var value = BinaryPrimitives.ReadInt64BigEndian(_data.AsSpan(_position, 8));
            _position += 8;
            return value;
        }

        public float F32()
        {
            Need(4);
            var value = BinaryPrimitives.ReadSingleBigEndian(_data.AsSpan(_position, 4));
            _position += 4;
            return value;
        }

        public double F64()
        {
            Need(8);
            var value = BinaryPrimitives.ReadDoubleBigEndian(_data.AsSpan(_position, 8));
            _position += 8;
            return value;
        }

        public byte[] Bytes(int count)
        {
            Need(count);
            var slice = new byte[count];
            Array.Copy(_data, _position, slice, 0, count);
            _position += count;
            return slice;
        }

        public string Str()
        {
            var length = U16();
            return Encoding.UTF8.GetString(Bytes(length));
        }
    }

    /// <summary>大端只写缓冲。</summary>
    private sealed class NbtWriter
    {
        private readonly MemoryStream _stream = new();

        public void U8(byte value) => _stream.WriteByte(value);

        public void I16(short value)
        {
            Span<byte> buffer = stackalloc byte[2];
            BinaryPrimitives.WriteInt16BigEndian(buffer, value);
            _stream.Write(buffer);
        }

        public void I32(int value)
        {
            Span<byte> buffer = stackalloc byte[4];
            BinaryPrimitives.WriteInt32BigEndian(buffer, value);
            _stream.Write(buffer);
        }

        public void I64(long value)
        {
            Span<byte> buffer = stackalloc byte[8];
            BinaryPrimitives.WriteInt64BigEndian(buffer, value);
            _stream.Write(buffer);
        }

        public void F32(float value)
        {
            Span<byte> buffer = stackalloc byte[4];
            BinaryPrimitives.WriteSingleBigEndian(buffer, value);
            _stream.Write(buffer);
        }

        public void F64(double value)
        {
            Span<byte> buffer = stackalloc byte[8];
            BinaryPrimitives.WriteDoubleBigEndian(buffer, value);
            _stream.Write(buffer);
        }

        public void Bytes(byte[] data) => _stream.Write(data, 0, data.Length);

        public void Str(string value)
        {
            var bytes = Encoding.UTF8.GetBytes(value);
            if (bytes.Length > ushort.MaxValue)
                throw new InvalidDataException("NBT 字符串过长：" + bytes.Length.ToString(CultureInfo.InvariantCulture));
            I16((short)bytes.Length);
            Bytes(bytes);
        }

        public byte[] ToArray() => _stream.ToArray();
    }
}

/// <summary>level.dat 的读取结果。</summary>
internal sealed class WorldLevelData
{
    /// <summary>是否成功解析。</summary>
    public bool Ok { get; init; }

    /// <summary>存档显示名（Data/LevelName）。</summary>
    public string LevelName { get; init; } = "";

    /// <summary>数据版本（Data/DataVersion）。</summary>
    public int DataVersion { get; init; }

    /// <summary>游戏版本名（Data/Version/Name）。</summary>
    public string VersionName { get; init; } = "";

    /// <summary>失败原因。</summary>
    public string? Error { get; init; }

    /// <summary>文件是否是 gzip 压缩的（正常 level.dat 都是）。</summary>
    public bool Compressed { get; init; }

    /// <summary>解压后的 NBT 字节数。</summary>
    public long PayloadBytes { get; init; }

    /// <summary>解析出来的标签树。</summary>
    public WorldNbtTag? Root { get; init; }

    /// <summary>构造一个失败结果。</summary>
    public static WorldLevelData Missing(string error) => new() { Ok = false, Error = error };
}

/// <summary>level.dat 的读写。</summary>
internal static class WorldLevel
{
    private const int MaxPayload = 48 * 1024 * 1024;

    /// <summary>读存档目录下的 level.dat。</summary>
    public static WorldLevelData Load(string worldDir)
        => LoadFile(Path.Combine(worldDir, "level.dat"));

    /// <summary>读指定的 level.dat 文件。</summary>
    public static WorldLevelData LoadFile(string path)
    {
        if (!File.Exists(path))
            return WorldLevelData.Missing("缺少 level.dat");

        try
        {
            var info = new FileInfo(path);
            if (info.Length > MaxPayload)
                return WorldLevelData.Missing("level.dat 超过 48 MiB，疑似损坏");

            var raw = File.ReadAllBytes(path);
            var compressed = raw.Length > 2 && raw[0] == 0x1F && raw[1] == 0x8B;
            var payload = compressed ? Decompress(raw) : raw;
            if (payload is null)
                return WorldLevelData.Missing("gzip 解压失败");

            var root = WorldNbt.TryParse(payload, out var error);
            if (root is null)
                return WorldLevelData.Missing(error);

            var data = WorldNbt.Find(root, "Data");
            var levelName = WorldNbt.GetString(data, "LevelName") ?? "";
            var dataVersion = WorldNbt.GetInt(data, "DataVersion") ?? 0;
            var versionName = WorldNbt.GetString(data, "Version/Name") ?? "";

            return new WorldLevelData
            {
                Ok = true,
                LevelName = levelName,
                DataVersion = dataVersion,
                VersionName = versionName,
                Compressed = compressed,
                PayloadBytes = payload.Length,
                Root = root,
            };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return WorldLevelData.Missing(ex.Message);
        }
    }

    /// <summary>把标签树写成 level.dat（gzip）。</summary>
    public static bool SaveRoot(string worldDir, WorldNbtTag root, out string error)
    {
        error = "";
        var path = Path.Combine(worldDir, "level.dat");

        try
        {
            var payload = WorldNbt.Serialize(root);
            using var output = new MemoryStream();
            using (var gzip = new GZipStream(output, CompressionLevel.Optimal, leaveOpen: true))
                gzip.Write(payload, 0, payload.Length);

            var bytes = output.ToArray();
            var temp = path + ".tmp";
            File.WriteAllBytes(temp, bytes);
            File.Move(temp, path, overwrite: true);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            error = ex.Message;
            return false;
        }
    }

    private static byte[]? Decompress(byte[] raw)
    {
        try
        {
            using var input = new MemoryStream(raw);
            using var gzip = new GZipStream(input, CompressionMode.Decompress);
            using var output = new MemoryStream();
            var buffer = new byte[81920];
            int read;
            while ((read = gzip.Read(buffer, 0, buffer.Length)) > 0)
            {
                output.Write(buffer, 0, read);
                if (output.Length > MaxPayload)
                    return null;
            }

            return output.ToArray();
        }
        catch (InvalidDataException)
        {
            return null;
        }
    }
}

/// <summary>一条存档摘要。</summary>
internal sealed class WorldEntry
{
    /// <summary>所属实例。</summary>
    public required string InstanceId { get; init; }

    /// <summary>存档目录名。</summary>
    public required string Name { get; init; }

    /// <summary>存档目录绝对路径。</summary>
    public required string Dir { get; init; }

    /// <summary>存档显示名。</summary>
    public string LevelName { get; init; } = "";

    /// <summary>数据版本。</summary>
    public int DataVersion { get; init; }

    /// <summary>目录体积（字节）。</summary>
    public long SizeBytes { get; init; }

    /// <summary>最后写入时间。</summary>
    public DateTimeOffset LastPlayed { get; init; }

    /// <summary>level.dat 是否存在且可解析。</summary>
    public bool LevelDatOk { get; init; }

    /// <summary>是否有图标。</summary>
    public bool HasIcon { get; init; }

    /// <summary>是否有 session.lock。</summary>
    public bool HasSessionLock { get; init; }

    /// <summary>是否被启动器锁定。</summary>
    public bool Locked { get; init; }

    /// <summary>标签。</summary>
    public IReadOnlyList<string> Tags { get; init; } = Array.Empty<string>();

    /// <summary>备注。</summary>
    public string Note { get; init; } = "";

    /// <summary>区域文件数量。</summary>
    public int RegionFiles { get; init; }

    /// <summary>玩家数据文件数量。</summary>
    public int PlayerFiles { get; init; }

    /// <summary>解析问题（null 表示正常）。</summary>
    public string? Problem { get; init; }
}

/// <summary>存档枚举与摘要。</summary>
internal static class WorldStore
{
    /// <summary>列出实例下的存档目录名。</summary>
    public static IReadOnlyList<string> Names(string instanceId)
    {
        var dir = WorldPaths.SavesDirOf(instanceId);
        if (!Directory.Exists(dir))
            return Array.Empty<string>();

        return Directory.EnumerateDirectories(dir)
            .Select(d => Path.GetFileName(d))
            .Where(n => !string.IsNullOrEmpty(n))
            .Select(n => n!)
            .OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>生成一条存档摘要；stats 为 true 时额外统计区域与玩家文件数。</summary>
    public static WorldEntry Describe(string instanceId, string name, bool stats)
    {
        var dir = WorldPaths.WorldDirOf(instanceId, name);
        var level = WorldLevel.Load(dir);
        var meta = WorldMetaStore.Load(dir);
        var levelPath = Path.Combine(dir, "level.dat");
        var lastPlayed = File.Exists(levelPath)
            ? new DateTimeOffset(File.GetLastWriteTime(levelPath))
            : new DateTimeOffset(Directory.GetLastWriteTime(dir));

        var regionDir = Path.Combine(dir, "region");
        var playerDir = Path.Combine(dir, "playerdata");

        return new WorldEntry
        {
            InstanceId = instanceId,
            Name = name,
            Dir = dir,
            LevelName = level.LevelName,
            DataVersion = level.Ok ? level.DataVersion : 0,
            SizeBytes = WorldFiles.DirSize(dir),
            LastPlayed = lastPlayed,
            LevelDatOk = level.Ok,
            HasIcon = File.Exists(Path.Combine(dir, "icon.png")),
            HasSessionLock = File.Exists(Path.Combine(dir, "session.lock")),
            Locked = meta.Locked,
            Tags = meta.Tags.ToList(),
            Note = meta.Note ?? "",
            RegionFiles = stats && Directory.Exists(regionDir)
                ? Directory.EnumerateFiles(regionDir, "*.mca", SearchOption.TopDirectoryOnly).Count()
                : -1,
            PlayerFiles = stats && Directory.Exists(playerDir)
                ? Directory.EnumerateFiles(playerDir, "*.dat", SearchOption.TopDirectoryOnly).Count()
                : -1,
            Problem = level.Ok ? null : level.Error,
        };
    }

    /// <summary>列出实例下全部存档摘要。</summary>
    public static IReadOnlyList<WorldEntry> All(string instanceId, bool stats)
        => Names(instanceId).Select(name => Describe(instanceId, name, stats)).ToList();
}

/// <summary>一个区域文件（.mca）的检查结果。</summary>
internal sealed record WorldRegionInfo(string Name, long SizeBytes, int Chunks, bool Ok, string? Problem);

/// <summary>区域文件结构检查：4 KiB 偏移表 + 4 KiB 时间戳表 + 4 KiB 对齐的区块数据。</summary>
internal static class WorldRegion
{
    /// <summary>检查单个 .mca 文件。</summary>
    public static WorldRegionInfo Inspect(string path)
    {
        var name = Path.GetFileName(path);
        var info = new FileInfo(path);

        if (info.Length < 8192)
            return new WorldRegionInfo(name, info.Length, 0, false, "文件小于 8 KiB，缺少头部");

        if (info.Length % 4096 != 0)
            return new WorldRegionInfo(name, info.Length, 0, false, "长度不是 4 KiB 的整数倍，可能写了一半");

        try
        {
            using var stream = File.OpenRead(path);
            var header = new byte[4096];
            stream.ReadExactly(header);

            var chunks = 0;
            var outside = 0;
            var sectorsTotal = info.Length / 4096;

            for (var i = 0; i < 1024; i++)
            {
                var offset = (header[i * 4] << 16) | (header[i * 4 + 1] << 8) | header[i * 4 + 2];
                var sectors = header[i * 4 + 3];
                if (offset == 0 && sectors == 0)
                    continue;

                chunks++;
                if (offset + sectors > sectorsTotal)
                    outside++;
            }

            if (outside > 0)
                return new WorldRegionInfo(name, info.Length, chunks, false,
                    outside.ToString(CultureInfo.InvariantCulture) + " 个区块的偏移越过文件末尾");

            return new WorldRegionInfo(name, info.Length, chunks, true, null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new WorldRegionInfo(name, info.Length, 0, false, ex.Message);
        }
    }

    /// <summary>列出存档里所有区域文件的检查结果（region 与 DIM* 目录）。</summary>
    public static IReadOnlyList<WorldRegionInfo> InspectAll(string worldDir)
    {
        var results = new List<WorldRegionInfo>();
        foreach (var dir in EnumerateRegionDirs(worldDir))
        {
            foreach (var file in Directory.EnumerateFiles(dir, "*.mca", SearchOption.TopDirectoryOnly))
                results.Add(Inspect(file));
        }

        return results.OrderBy(r => r.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>枚举存放 .mca 的目录。</summary>
    public static IEnumerable<string> EnumerateRegionDirs(string worldDir)
    {
        var region = Path.Combine(worldDir, "region");
        if (Directory.Exists(region))
            yield return region;

        var dimNeg = Path.Combine(worldDir, "DIM-1", "region");
        if (Directory.Exists(dimNeg))
            yield return dimNeg;

        var dimPos = Path.Combine(worldDir, "DIM1", "region");
        if (Directory.Exists(dimPos))
            yield return dimPos;
    }
}

/// <summary>session.lock 的读取：8 字节大端毫秒时间戳。</summary>
internal static class WorldSessionLock
{
    /// <summary>读锁里记录的时间；文件缺失或损坏返回 null。</summary>
    public static DateTimeOffset? Read(string worldDir)
    {
        var path = Path.Combine(worldDir, "session.lock");
        if (!File.Exists(path))
            return null;

        try
        {
            var raw = File.ReadAllBytes(path);
            if (raw.Length < 8)
                return null;

            var millis = BinaryPrimitives.ReadInt64BigEndian(raw.AsSpan(0, 8));
            if (millis <= 0)
                return null;

            return DateTimeOffset.FromUnixTimeMilliseconds(millis);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentOutOfRangeException)
        {
            return null;
        }
    }
}

/// <summary>回收站：删除前把目录挪进去，随时可以拿回来。</summary>
internal static class WorldTrash
{
    /// <summary>把目录挪进实例的回收站，返回新位置。</summary>
    public static string MoveToTrash(string instanceId, string worldDir)
    {
        var trash = WorldPaths.TrashDirOf(instanceId);
        Directory.CreateDirectory(trash);

        var name = Path.GetFileName(worldDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        var target = Path.Combine(trash, name + "-" + WorldPaths.Stamp());
        for (var i = 2; Directory.Exists(target); i++)
            target = Path.Combine(trash, name + "-" + WorldPaths.Stamp() + "-" + i.ToString(CultureInfo.InvariantCulture));

        Directory.Move(worldDir, target);
        return target;
    }
}

/// <summary>目录指纹：相对路径 + 长度 + SHA-256 的增量摘要。</summary>
internal static class WorldDigest
{
    /// <summary>计算按范围过滤后的目录指纹。</summary>
    public static (int Files, long Bytes, string Hash) Compute(
        string dir,
        WorldInclude include,
        CancellationToken cancellation)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var files = 0;
        var bytes = 0L;

        foreach (var file in WorldFiles.FilesIncluding(dir, include).OrderBy(p => p, StringComparer.Ordinal))
        {
            cancellation.ThrowIfCancellationRequested();

            var relative = Path.GetRelativePath(dir, file).Replace('\\', '/');
            var length = new FileInfo(file).Length;
            var line = relative + "|" + length.ToString(CultureInfo.InvariantCulture) + "|" + WorldFiles.Sha256OfFile(file) + "\n";
            hash.AppendData(Encoding.UTF8.GetBytes(line));
            files++;
            bytes += length;
        }

        return (files, bytes, Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant());
    }
}

/// <summary>归档里的一个条目：名字（统一 / 分隔）与解压后长度。</summary>
internal sealed record WorldArchiveEntry(string Name, long Length);

/// <summary>归档打包与解包（zip / tar），带范围过滤、路径穿越校验和冲突策略。</summary>
internal static class WorldArchive
{
    /// <summary>扩展名是否是支持归档。</summary>
    public static bool IsArchive(string path)
    {
        var ext = Path.GetExtension(path).ToLowerInvariant();
        return ext is ".zip" or ".tar";
    }

    /// <summary>按范围打 zip，返回条目数。</summary>
    public static int CreateZip(
        string sourceDir,
        string targetZip,
        WorldInclude include,
        CompressionLevel level,
        CancellationToken cancellation)
    {
        WorldFiles.EnsureParent(targetZip);
        using var zip = new ZipArchive(File.Create(targetZip), ZipArchiveMode.Create);
        var count = 0;

        foreach (var file in WorldFiles.FilesIncluding(sourceDir, include))
        {
            cancellation.ThrowIfCancellationRequested();
            var relative = Path.GetRelativePath(sourceDir, file).Replace('\\', '/');
            zip.CreateEntryFromFile(file, relative, level);
            count++;
        }

        return count;
    }

    /// <summary>按范围打 tar（Pax），返回条目数。</summary>
    public static int CreateTar(
        string sourceDir,
        string targetTar,
        WorldInclude include,
        CancellationToken cancellation)
    {
        WorldFiles.EnsureParent(targetTar);
        using var stream = File.Create(targetTar);
        using var writer = new TarWriter(stream, TarEntryFormat.Pax);

        var count = 0;
        foreach (var file in WorldFiles.FilesIncluding(sourceDir, include))
        {
            cancellation.ThrowIfCancellationRequested();
            var relative = Path.GetRelativePath(sourceDir, file).Replace('\\', '/');
            writer.WriteEntry(file, relative);
            count++;
        }

        return count;
    }

    /// <summary>把目录整份复制成“无压缩备份”目录，返回文件数。</summary>
    public static int CreateFolder(string sourceDir, string targetDir, WorldInclude include, WorldConflict conflict)
        => WorldFiles.CopyTree(sourceDir, targetDir, include, conflict, out _);

    /// <summary>列出归档中的条目名（统一 / 分隔）。</summary>
    public static IReadOnlyList<string> ListEntries(string archivePath)
    {
        var names = new List<string>();

        if (archivePath.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
        {
            using var zip = ZipFile.OpenRead(archivePath);
            foreach (var entry in zip.Entries)
                names.Add(entry.FullName.Replace('\\', '/'));
            return names;
        }

        if (archivePath.EndsWith(".tar", StringComparison.OrdinalIgnoreCase))
        {
            using var reader = new TarReader(File.OpenRead(archivePath));
            while (true)
            {
                var entry = reader.GetNextEntry(copyData: false);
                if (entry is null)
                    break;
                names.Add(entry.Name.Replace('\\', '/'));
            }

            return names;
        }

        return names;
    }

    /// <summary>列出归档条目及其解压后长度。</summary>
    public static IReadOnlyList<WorldArchiveEntry> ListEntrySizes(string archivePath)
    {
        var entries = new List<WorldArchiveEntry>();

        if (archivePath.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
        {
            using var zip = ZipFile.OpenRead(archivePath);
            foreach (var entry in zip.Entries)
                entries.Add(new WorldArchiveEntry(entry.FullName.Replace('\\', '/'), entry.Length));
            return entries;
        }

        if (archivePath.EndsWith(".tar", StringComparison.OrdinalIgnoreCase))
        {
            using var reader = new TarReader(File.OpenRead(archivePath));
            while (true)
            {
                var entry = reader.GetNextEntry(copyData: false);
                if (entry is null)
                    break;
                entries.Add(new WorldArchiveEntry(entry.Name.Replace('\\', '/'), entry.Length));
            }
        }

        return entries;
    }

    /// <summary>算归档里某个条目的 SHA-256；条目不存在返回 null。</summary>
    public static string? HashEntry(string archivePath, string entryName)
    {
        var wanted = entryName.Replace('\\', '/').TrimStart('/');

        try
        {
            if (archivePath.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            {
                using var zip = ZipFile.OpenRead(archivePath);
                foreach (var entry in zip.Entries)
                {
                    if (!MatchesEntry(entry.FullName, wanted))
                        continue;
                    using var stream = entry.Open();
                    return Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
                }

                return null;
            }

            if (archivePath.EndsWith(".tar", StringComparison.OrdinalIgnoreCase))
            {
                using var reader = new TarReader(File.OpenRead(archivePath));
                while (true)
                {
                    var entry = reader.GetNextEntry(copyData: true);
                    if (entry is null)
                        break;
                    if (!MatchesEntry(entry.Name, wanted) || entry.DataStream is null)
                        continue;
                    return Convert.ToHexString(SHA256.HashData(entry.DataStream)).ToLowerInvariant();
                }
            }
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            return null;
        }

        return null;
    }

    private static bool MatchesEntry(string name, string wanted)
    {
        var normalized = name.Replace('\\', '/').TrimStart('/');
        return normalized.Equals(wanted, StringComparison.OrdinalIgnoreCase)
               || normalized.EndsWith("/" + wanted, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>从归档里直接读一个小条目（例如快照里的 level.dat）。</summary>
    public static byte[]? ReadEntry(string archivePath, string suffix, int maxBytes)
    {
        var normalizedSuffix = suffix.Replace('\\', '/').TrimStart('/');

        try
        {
            if (archivePath.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            {
                using var zip = ZipFile.OpenRead(archivePath);
                foreach (var entry in zip.Entries)
                {
                    var name = entry.FullName.Replace('\\', '/');
                    if (!name.EndsWith(normalizedSuffix, StringComparison.OrdinalIgnoreCase))
                        continue;
                    if (entry.Length > maxBytes)
                        return null;

                    using var stream = entry.Open();
                    using var memory = new MemoryStream();
                    stream.CopyTo(memory);
                    return memory.ToArray();
                }

                return null;
            }

            if (archivePath.EndsWith(".tar", StringComparison.OrdinalIgnoreCase))
            {
                using var reader = new TarReader(File.OpenRead(archivePath));
                while (true)
                {
                    var entry = reader.GetNextEntry(copyData: true);
                    if (entry is null)
                        break;

                    var name = entry.Name.Replace('\\', '/');
                    if (!name.EndsWith(normalizedSuffix, StringComparison.OrdinalIgnoreCase))
                        continue;
                    if (entry.Length > maxBytes || entry.DataStream is null)
                        return null;

                    using var memory = new MemoryStream();
                    entry.DataStream.CopyTo(memory);
                    return memory.ToArray();
                }
            }
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            return null;
        }

        return null;
    }

    /// <summary>解包到目标目录：校验条目合法性、按需剥掉共同根目录、按冲突策略落盘。</summary>
    public static int Extract(
        string archivePath,
        string targetDir,
        WorldConflict conflict,
        bool flattenRoot,
        bool validateEntries,
        List<string> written,
        out string error)
    {
        error = "";

        IReadOnlyList<string> names;
        try
        {
            names = ListEntries(archivePath);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            error = ex.Message;
            return 0;
        }

        if (names.Count == 0)
        {
            error = "归档里没有条目";
            return 0;
        }

        if (validateEntries)
        {
            foreach (var name in names)
            {
                if (IsSafeEntry(name, out var reason))
                    continue;
                error = "归档条目非法：" + name + "（" + reason + "）";
                return 0;
            }
        }

        var prefix = flattenRoot ? CommonRoot(names) : "";
        Directory.CreateDirectory(targetDir);
        var count = 0;

        try
        {
            if (archivePath.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            {
                using var zip = ZipFile.OpenRead(archivePath);
                foreach (var entry in zip.Entries)
                {
                    if (entry.Name.Length == 0)
                        continue;

                    var relative = StripPrefix(entry.FullName.Replace('\\', '/'), prefix);
                    if (relative.Length == 0)
                        continue;

                    var target = SafeJoin(targetDir, relative);
                    if (target is null)
                    {
                        error = "条目越界：" + entry.FullName;
                        return count;
                    }

                    var final = WorldFiles.ResolveConflict(target, conflict);
                    if (final is null)
                        continue;

                    WorldFiles.EnsureParent(final);
                    entry.ExtractToFile(final, overwrite: true);
                    written.Add(final);
                    count++;
                }
            }
            else if (archivePath.EndsWith(".tar", StringComparison.OrdinalIgnoreCase))
            {
                using var reader = new TarReader(File.OpenRead(archivePath));
                while (true)
                {
                    var entry = reader.GetNextEntry(copyData: true);
                    if (entry is null)
                        break;
                    if (entry.EntryType is not (TarEntryType.RegularFile or TarEntryType.V7RegularFile))
                        continue;

                    var relative = StripPrefix(entry.Name.Replace('\\', '/'), prefix);
                    if (relative.Length == 0)
                        continue;

                    var target = SafeJoin(targetDir, relative);
                    if (target is null)
                    {
                        error = "条目越界：" + entry.Name;
                        return count;
                    }

                    var final = WorldFiles.ResolveConflict(target, conflict);
                    if (final is null)
                        continue;

                    WorldFiles.EnsureParent(final);
                    entry.ExtractToFile(final, overwrite: true);
                    written.Add(final);
                    count++;
                }
            }
            else
            {
                error = "不支持的归档格式：" + Path.GetFileName(archivePath);
                return 0;
            }
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            error = ex.Message;
            return count;
        }

        return count;
    }

    /// <summary>条目名是否安全：不含盘符、不以分隔符开头、没有 .. 段。</summary>
    public static bool IsSafeEntry(string name, out string reason)
    {
        reason = "";
        var normalized = name.Replace('\\', '/').Trim();

        if (normalized.Length == 0)
        {
            reason = "空条目";
            return false;
        }

        if (normalized.Contains(':'))
        {
            reason = "包含盘符或冒号";
            return false;
        }

        if (normalized.StartsWith('/'))
        {
            reason = "绝对路径";
            return false;
        }

        foreach (var segment in normalized.Split('/'))
        {
            if (segment.Length == 0)
                continue;
            if (segment == "..")
            {
                reason = "包含上级目录";
                return false;
            }

            if (segment.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            {
                reason = "包含非法字符";
                return false;
            }
        }

        return true;
    }

    /// <summary>安全拼接：结果必须落在 root 之内。</summary>
    public static string? SafeJoin(string root, string relative)
    {
        var fullRoot = Path.GetFullPath(root);
        var fullTarget = Path.GetFullPath(Path.Combine(fullRoot, relative.Replace('/', Path.DirectorySeparatorChar)));

        if (string.Equals(fullTarget, fullRoot, StringComparison.OrdinalIgnoreCase))
            return null;

        var prefix = fullRoot.EndsWith(Path.DirectorySeparatorChar)
            ? fullRoot
            : fullRoot + Path.DirectorySeparatorChar;

        return fullTarget.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ? fullTarget : null;
    }

    private static string StripPrefix(string name, string prefix)
    {
        if (prefix.Length == 0)
            return name;

        if (name.Length <= prefix.Length)
            return "";
        if (!name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            return name;

        return name[prefix.Length..].TrimStart('/');
    }

    private static string CommonRoot(IReadOnlyList<string> names)
    {
        string? root = null;

        foreach (var name in names)
        {
            var normalized = name.Replace('\\', '/');
            var slash = normalized.IndexOf('/');
            if (slash <= 0)
                return "";

            var head = normalized[..slash];
            if (root is null)
                root = head;
            else if (!string.Equals(root, head, StringComparison.OrdinalIgnoreCase))
                return "";
        }

        return root ?? "";
    }
}

/// <summary>结果渲染：一张表按 txt / json / csv / md 四种格式输出。</summary>
internal static class WorldFormats
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>把格式名归一化到支持集合；不认识就用 fallback。</summary>
    public static string Normalize(string format, string fallback = "txt")
    {
        var value = format.Trim().ToLowerInvariant();
        return value is "txt" or "json" or "csv" or "md" ? value : fallback;
    }

    /// <summary>按格式渲染表格。</summary>
    public static string Render(
        string format,
        IReadOnlyList<string> headers,
        IReadOnlyList<IReadOnlyDictionary<string, string>> rows)
    {
        return format switch
        {
            "json" => JsonSerializer.Serialize(rows, JsonOptions),
            "csv" => Csv(headers, rows),
            "md" => Markdown(headers, rows),
            _ => Table(headers, rows),
        };
    }

    /// <summary>渲染成一行键值对，供 info 类能力使用。</summary>
    public static string Pairs(string format, IReadOnlyList<KeyValuePair<string, string>> pairs)
    {
        switch (format)
        {
            case "json":
            {
                var map = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (var pair in pairs)
                    map[pair.Key] = pair.Value;
                return JsonSerializer.Serialize(map, JsonOptions);
            }
            case "md":
            {
                var builder = new StringBuilder();
                foreach (var pair in pairs)
                    builder.AppendLine("| " + EscapeMarkdown(pair.Key) + " | " + EscapeMarkdown(pair.Value) + " |");
                return builder.ToString().TrimEnd();
            }
            default:
            {
                var width = pairs.Count == 0 ? 0 : pairs.Max(p => DisplayWidth(p.Key));
                var builder = new StringBuilder();
                foreach (var pair in pairs)
                    builder.AppendLine(Pad(pair.Key, width) + " : " + pair.Value);
                return builder.ToString().TrimEnd();
            }
        }
    }

    private static string Table(
        IReadOnlyList<string> headers,
        IReadOnlyList<IReadOnlyDictionary<string, string>> rows)
    {
        var widths = new int[headers.Count];
        for (var i = 0; i < headers.Count; i++)
            widths[i] = DisplayWidth(headers[i]);

        foreach (var row in rows)
        {
            for (var i = 0; i < headers.Count; i++)
                widths[i] = Math.Max(widths[i], DisplayWidth(Cell(row, headers[i])));
        }

        var builder = new StringBuilder();
        builder.AppendLine(JoinRow(headers.Select((h, i) => Pad(h, widths[i]))));
        builder.AppendLine(string.Join("  ", widths.Select(w => new string('-', Math.Max(1, w)))));

        foreach (var row in rows)
            builder.AppendLine(JoinRow(headers.Select((h, i) => Pad(Cell(row, h), widths[i]))));

        return builder.ToString().TrimEnd();
    }

    private static string Csv(
        IReadOnlyList<string> headers,
        IReadOnlyList<IReadOnlyDictionary<string, string>> rows)
    {
        var builder = new StringBuilder();
        builder.AppendLine(string.Join(",", headers.Select(CsvField)));

        foreach (var row in rows)
            builder.AppendLine(string.Join(",", headers.Select(h => CsvField(Cell(row, h)))));

        return builder.ToString().TrimEnd();
    }

    private static string Markdown(
        IReadOnlyList<string> headers,
        IReadOnlyList<IReadOnlyDictionary<string, string>> rows)
    {
        var builder = new StringBuilder();
        builder.AppendLine("| " + string.Join(" | ", headers.Select(EscapeMarkdown)) + " |");
        builder.AppendLine("| " + string.Join(" | ", headers.Select(_ => "---")) + " |");

        foreach (var row in rows)
            builder.AppendLine("| " + string.Join(" | ", headers.Select(h => EscapeMarkdown(Cell(row, h)))) + " |");

        return builder.ToString().TrimEnd();
    }

    private static string Cell(IReadOnlyDictionary<string, string> row, string key)
        => row.TryGetValue(key, out var value) ? value : "";

    private static string JoinRow(IEnumerable<string> cells) => string.Join("  ", cells).TrimEnd();

    private static string CsvField(string value)
    {
        if (value.IndexOfAny(new[] { ',', '"', '\n', '\r' }) < 0)
            return value;
        return "\"" + value.Replace("\"", "\"\"") + "\"";
    }

    private static string EscapeMarkdown(string value)
        => value.Replace("|", "\\|").Replace("\r", "").Replace("\n", "<br>");

    private static string Pad(string value, int width)
    {
        var current = DisplayWidth(value);
        return current >= width ? value : value + new string(' ', width - current);
    }

    private static int DisplayWidth(string text)
    {
        var width = 0;
        foreach (var ch in text)
            width += IsWide(ch) ? 2 : 1;
        return width;
    }

    private static bool IsWide(char ch)
        => ch >= 0x1100
           && (ch <= 0x115F
               || ch is (char)0x2329 or (char)0x232A
               || (ch >= 0x2E80 && ch <= 0xA4CF && ch != 0x303F)
               || (ch >= 0xAC00 && ch <= 0xD7A3)
               || (ch >= 0xF900 && ch <= 0xFAFF)
               || (ch >= 0xFE30 && ch <= 0xFE6F)
               || (ch >= 0xFF00 && ch <= 0xFF60)
               || (ch >= 0xFFE0 && ch <= 0xFFE6));
}
