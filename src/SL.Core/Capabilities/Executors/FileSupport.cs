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
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using SL.Core.Boot;

namespace SL.Core.Capabilities.Executors;

/// <summary>目录遍历出来的一条记录。</summary>
internal sealed record FileScanEntry(string Path, bool IsDir, long Size, DateTime ModifiedAt)
{
    /// <summary>文件名（不含目录）。</summary>
    public string Name => System.IO.Path.GetFileName(Path.TrimEnd(System.IO.Path.DirectorySeparatorChar));
}

/// <summary>
/// 文件域公共底座：路径防穿越、限量遍历、流式哈希（含 XXH64）、重名处理、
/// 非法文件名清洗。任何读取都限制在 8MB 内，大文件一律流式处理。
/// </summary>
internal static class FileSupport
{
    /// <summary>单次读取最多进内存的字节数（8MB）。</summary>
    public const long MaxInMemoryBytes = 8L * 1024 * 1024;

    /// <summary>一次遍历最多看这么多个文件，避免误指超大目录时卡住。</summary>
    public const int MaxFiles = 20000;

    /// <summary>输出格式轴。</summary>
    public static readonly string[] Formats = { "txt", "json", "csv", "md" };

    /// <summary>递归深度轴。</summary>
    public static readonly string[] Depths = { "1", "3", "all" };

    /// <summary>重名处理轴。</summary>
    public static readonly string[] OverwriteModes = { "skip", "replace", "rename" };

    /// <summary>覆盖/权限模式轴：safe 只做安全的部分，force 才允许覆盖与删除。</summary>
    public static readonly string[] Modes = { "safe", "force" };

    /// <summary>哈希算法轴。</summary>
    public static readonly string[] Algorithms = { "sha256", "md5", "xxh64" };

    /// <summary>Windows 保留设备名，出现在文件名里会让资源管理器无法打开。</summary>
    private static readonly string[] ReservedNames =
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    };

    /// <summary>把深度轴解析成层数；all 用 64 层兜底。</summary>
    public static int ParseDepth(string raw)
    {
        if (raw.Length == 0 || string.Equals(raw, "all", StringComparison.OrdinalIgnoreCase))
            return 64;
        return int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) && parsed > 0
            ? parsed
            : 1;
    }

    /// <summary>把用户给出的取值对齐到声明过的选项。</summary>
    public static string Pick(string raw, IReadOnlyList<string> options, string fallback)
    {
        if (raw.Length == 0)
            return fallback;
        foreach (var option in options)
        {
            if (string.Equals(option, raw, StringComparison.OrdinalIgnoreCase))
                return option;
        }

        return fallback;
    }

    /// <summary>路径里出现 .. 片段（或空字符）即拒绝：防目录穿越。</summary>
    public static bool HasTraversal(string raw)
    {
        if (raw.Length == 0)
            return false;
        if (raw.Contains('\0', StringComparison.Ordinal))
            return true;

        var segments = raw.Split(new[] { '/', '\\' }, StringSplitOptions.RemoveEmptyEntries);
        foreach (var segment in segments)
        {
            if (segment == "..")
                return true;
        }

        return false;
    }

    /// <summary>把用户输入解析成绝对路径；留空时用启动器数据目录。</summary>
    public static string Resolve(string raw)
    {
        var text = raw.Trim();
        var root = Path.GetFullPath(Runtime.Root);
        if (text.Length == 0)
            return root;

        return Path.IsPathRooted(text)
            ? Path.GetFullPath(text)
            : Path.GetFullPath(Path.Combine(root, text));
    }

    /// <summary>判断 path 是否落在 root 之内（大小写不敏感）。</summary>
    public static bool IsInside(string root, string path)
    {
        var normalizedRoot = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var normalizedPath = Path.GetFullPath(path);
        return normalizedPath.StartsWith(normalizedRoot, StringComparison.OrdinalIgnoreCase)
            || string.Equals(normalizedPath.TrimEnd(Path.DirectorySeparatorChar),
                normalizedRoot.TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>广度优先遍历目录；深度受限、文件数受限，读不了的子目录直接跳过。</summary>
    public static List<FileScanEntry> Walk(string root, int maxDepth, int maxFiles, CancellationToken cancellation)
    {
        var list = new List<FileScanEntry>();
        if (!Directory.Exists(root))
            return list;

        var queue = new Queue<(string Dir, int Depth)>();
        queue.Enqueue((root, 0));

        while (queue.Count > 0)
        {
            cancellation.ThrowIfCancellationRequested();
            var (dir, depth) = queue.Dequeue();

            foreach (var entry in ListLevel(dir, cancellation))
            {
                if (list.Count >= maxFiles)
                    return list;
                list.Add(entry);
            }

            if (depth + 1 >= maxDepth)
                continue;

            List<string> subDirs;
            try
            {
                subDirs = Directory.EnumerateDirectories(dir).ToList();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                continue;
            }

            foreach (var sub in subDirs)
                queue.Enqueue((sub, depth + 1));
        }

        return list;
    }

    /// <summary>只列一层：文件与子目录都算条目。</summary>
    public static List<FileScanEntry> ListLevel(string dir, CancellationToken cancellation)
    {
        var list = new List<FileScanEntry>();
        if (!Directory.Exists(dir))
            return list;

        try
        {
            foreach (var info in new DirectoryInfo(dir).GetFileSystemInfos("*", SearchOption.TopDirectoryOnly))
            {
                cancellation.ThrowIfCancellationRequested();
                list.Add(Describe(info));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // 目录不可读：返回已拿到的部分
        }

        return list;
    }

    /// <summary>把一个文件系统条目转成记录；目录体积记为 0，单独按需统计。</summary>
    public static FileScanEntry Describe(FileSystemInfo info)
    {
        var isDir = info is DirectoryInfo;
        long size = 0;
        if (!isDir && info is FileInfo file)
        {
            try
            {
                size = file.Length;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                size = 0;
            }
        }

        return new FileScanEntry(Path.GetFullPath(info.FullName), isDir, size, info.LastWriteTime);
    }

    /// <summary>按算法算摘要：sha256 / md5 流式累加，xxh64 自己实现。</summary>
    public static string Hash(string path, string algorithm, CancellationToken cancellation)
    {
        if (string.Equals(algorithm, "xxh64", StringComparison.OrdinalIgnoreCase))
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            return Xxh64(stream, cancellation).ToString("x16", CultureInfo.InvariantCulture);
        }

        var name = string.Equals(algorithm, "md5", StringComparison.OrdinalIgnoreCase)
            ? HashAlgorithmName.MD5
            : HashAlgorithmName.SHA256;

        using var hasher = IncrementalHash.CreateHash(name);
        using var source = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        var buffer = new byte[64 * 1024];
        int read;
        while ((read = source.Read(buffer, 0, buffer.Length)) > 0)
        {
            cancellation.ThrowIfCancellationRequested();
            hasher.AppendData(buffer, 0, read);
        }

        return Convert.ToHexStringLower(hasher.GetHashAndReset());
    }

    /// <summary>XXH64（seed = 0）：按 32 字节一组流式计算，剩余字节走尾部收尾。</summary>
    public static ulong Xxh64(Stream stream, CancellationToken cancellation)
    {
        const ulong prime1 = 11400714785074694791UL;
        const ulong prime2 = 14029467366897019727UL;
        const ulong prime3 = 1609587929392839161UL;
        const ulong prime4 = 9650029242287828579UL;
        const ulong prime5 = 2870177450012600261UL;

        var v1 = unchecked(prime1 + prime2);
        var v2 = prime2;
        var v3 = 0UL;
        var v4 = unchecked(0UL - prime1);

        var buffer = new byte[32 * 1024];
        var carry = new byte[32];
        var carryLength = 0;
        long total = 0;
        int read;

        while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
        {
            cancellation.ThrowIfCancellationRequested();
            total += read;
            var offset = 0;

            if (carryLength > 0)
            {
                var need = Math.Min(32 - carryLength, read);
                Array.Copy(buffer, 0, carry, carryLength, need);
                carryLength += need;
                offset = need;

                if (carryLength < 32)
                    continue;

                v1 = XxhRound(v1, BinaryPrimitives.ReadUInt64LittleEndian(carry.AsSpan(0, 8)), prime1, prime2);
                v2 = XxhRound(v2, BinaryPrimitives.ReadUInt64LittleEndian(carry.AsSpan(8, 8)), prime1, prime2);
                v3 = XxhRound(v3, BinaryPrimitives.ReadUInt64LittleEndian(carry.AsSpan(16, 8)), prime1, prime2);
                v4 = XxhRound(v4, BinaryPrimitives.ReadUInt64LittleEndian(carry.AsSpan(24, 8)), prime1, prime2);
                carryLength = 0;
            }

            while (read - offset >= 32)
            {
                v1 = XxhRound(v1, BinaryPrimitives.ReadUInt64LittleEndian(buffer.AsSpan(offset, 8)), prime1, prime2);
                v2 = XxhRound(v2, BinaryPrimitives.ReadUInt64LittleEndian(buffer.AsSpan(offset + 8, 8)), prime1, prime2);
                v3 = XxhRound(v3, BinaryPrimitives.ReadUInt64LittleEndian(buffer.AsSpan(offset + 16, 8)), prime1, prime2);
                v4 = XxhRound(v4, BinaryPrimitives.ReadUInt64LittleEndian(buffer.AsSpan(offset + 24, 8)), prime1, prime2);
                offset += 32;
            }

            var rest = read - offset;
            if (rest > 0)
            {
                Array.Copy(buffer, offset, carry, 0, rest);
                carryLength = rest;
            }
        }

        ulong hash;
        if (total >= 32)
        {
            hash = RotateLeft(v1, 1) + RotateLeft(v2, 7) + RotateLeft(v3, 12) + RotateLeft(v4, 18);
            hash = XxhMerge(hash, v1, prime1, prime2, prime4);
            hash = XxhMerge(hash, v2, prime1, prime2, prime4);
            hash = XxhMerge(hash, v3, prime1, prime2, prime4);
            hash = XxhMerge(hash, v4, prime1, prime2, prime4);
        }
        else
        {
            hash = prime5;
        }

        hash += (ulong)total;

        var index = 0;
        while (index + 8 <= carryLength)
        {
            hash ^= XxhRound(0UL, BinaryPrimitives.ReadUInt64LittleEndian(carry.AsSpan(index, 8)), prime1, prime2);
            hash = RotateLeft(hash, 27) * prime1 + prime4;
            index += 8;
        }

        if (index + 4 <= carryLength)
        {
            hash ^= BinaryPrimitives.ReadUInt32LittleEndian(carry.AsSpan(index, 4)) * prime1;
            hash = RotateLeft(hash, 23) * prime2 + prime3;
            index += 4;
        }

        while (index < carryLength)
        {
            hash ^= carry[index] * prime5;
            hash = RotateLeft(hash, 11) * prime1;
            index++;
        }

        hash ^= hash >> 33;
        hash *= prime2;
        hash ^= hash >> 29;
        hash *= prime3;
        hash ^= hash >> 32;
        return hash;
    }

    /// <summary>找一个不冲突的路径：已存在就追加 -2、-3。</summary>
    public static string UniquePath(string desired)
    {
        if (!File.Exists(desired) && !Directory.Exists(desired))
            return desired;

        var dir = Path.GetDirectoryName(desired) ?? ".";
        var stem = Path.GetFileNameWithoutExtension(desired);
        var ext = Path.GetExtension(desired);
        for (var index = 2; index < 10000; index++)
        {
            var candidate = Path.Combine(dir, stem + "-" + index.ToString(CultureInfo.InvariantCulture) + ext);
            if (!File.Exists(candidate) && !Directory.Exists(candidate))
                return candidate;
        }

        return Path.Combine(dir, stem + "-" + Stamp() + ext);
    }

    /// <summary>当前时间戳，用于自动命名。</summary>
    public static string Stamp()
        => DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);

    /// <summary>条目的简报文本。</summary>
    public static string Brief(IEnumerable<string> items, int count)
    {
        var list = new List<string>();
        foreach (var item in items)
        {
            if (list.Count >= count)
                break;
            list.Add(item);
        }

        return list.Count == 0 ? "（无）" : string.Join("、", list);
    }

    /// <summary>迭代式通配匹配（* 与 ?），用于文件名筛选。</summary>
    public static bool Wildcard(string text, string pattern, bool caseSensitive)
    {
        var t = 0;
        var p = 0;
        var star = -1;
        var mark = 0;

        while (t < text.Length)
        {
            if (p < pattern.Length && (pattern[p] == '?' || SameChar(pattern[p], text[t], caseSensitive)))
            {
                t++;
                p++;
            }
            else if (p < pattern.Length && pattern[p] == '*')
            {
                star = p;
                mark = t;
                p++;
            }
            else if (star >= 0)
            {
                p = star + 1;
                mark++;
                t = mark;
            }
            else
            {
                return false;
            }
        }

        while (p < pattern.Length && pattern[p] == '*')
            p++;

        return p == pattern.Length;
    }

    /// <summary>文件名主体是否是 Windows 保留设备名。</summary>
    public static bool IsReservedName(string stem)
    {
        var upper = stem.TrimEnd('.', ' ').ToUpperInvariant();
        foreach (var reserved in ReservedNames)
        {
            if (string.Equals(upper, reserved, StringComparison.Ordinal))
                return true;
        }

        return false;
    }

    /// <summary>按 profile 列出会被拒绝的字符。</summary>
    public static IReadOnlyList<string> InvalidChars(string profile)
    {
        return profile switch
        {
            "posix" => new[] { "/", "\0" },
            _ => new[] { "<", ">", ":", "\"", "/", "\\", "|", "?", "*", "\0" },
        };
    }

    /// <summary>文件名是否含非法字符（control 字符一律算）。</summary>
    public static bool NameHasInvalidChars(string name, string profile)
    {
        foreach (var invalid in InvalidChars(profile))
        {
            if (name.Contains(invalid, StringComparison.Ordinal))
                return true;
        }

        foreach (var ch in name)
        {
            if (char.IsControl(ch))
                return true;
        }

        return false;
    }

    /// <summary>清洗文件名：替换非法字符、去尾部点与空格、处理保留名、按需改大小写。</summary>
    public static string SanitizeName(string name, string profile, string caseMode)
    {
        var invalid = InvalidChars(profile);
        var builder = new StringBuilder(name.Length);
        foreach (var ch in name)
        {
            var hit = char.IsControl(ch);
            if (!hit)
            {
                foreach (var token in invalid)
                {
                    if (ch == token[0])
                    {
                        hit = true;
                        break;
                    }
                }
            }

            builder.Append(hit ? '_' : ch);
        }

        var cleaned = builder.ToString();
        if (!string.Equals(profile, "posix", StringComparison.OrdinalIgnoreCase))
            cleaned = cleaned.TrimEnd('.', ' ');

        if (cleaned.Length == 0)
            cleaned = "_";

        var stem = Path.GetFileNameWithoutExtension(cleaned);
        if (stem.Length == 0)
            stem = cleaned;
        if (IsReservedName(stem))
            cleaned = "_" + cleaned;

        switch (caseMode)
        {
            case "lower":
                cleaned = cleaned.ToLowerInvariant();
                break;
            case "upper":
                cleaned = cleaned.ToUpperInvariant();
                break;
        }

        if (cleaned.Length > 120)
        {
            var ext = Path.GetExtension(cleaned);
            var head = Path.GetFileNameWithoutExtension(cleaned);
            var keep = Math.Max(1, 120 - ext.Length);
            cleaned = (head.Length > keep ? head[..keep] : head) + ext;
        }

        return cleaned;
    }

    /// <summary>逐行流式读取（带字节预算），供内容检索使用。</summary>
    public static IEnumerable<string> StreamLines(string path, long byteBudget, CancellationToken cancellation)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var reader = new StreamReader(stream, Encoding.UTF8, true, 8192, true);
        long bytes = 0;

        while (reader.ReadLine() is { } line)
        {
            bytes += Encoding.UTF8.GetByteCount(line) + 1;
            if (bytes > byteBudget)
                yield break;

            cancellation.ThrowIfCancellationRequested();
            yield return line;
        }
    }

    /// <summary>判断文件是不是二进制（前 4KB 里出现 NUL 就算）。</summary>
    public static bool LooksBinary(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            var buffer = new byte[4096];
            var read = stream.Read(buffer, 0, buffer.Length);
            for (var i = 0; i < read; i++)
            {
                if (buffer[i] == 0)
                    return true;
            }

            return false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return true;
        }
    }

    /// <summary>目录体积：走限量遍历，撞上限就返回已统计值。</summary>
    public static long Measure(string path, CancellationToken cancellation)
    {
        if (File.Exists(path))
        {
            try
            {
                return new FileInfo(path).Length;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return 0;
            }
        }

        var (bytes, _) = ToolFileScan.Measure(path, MaxFiles, cancellation, out _);
        return bytes;
    }

    private static ulong XxhRound(ulong accumulator, ulong input, ulong prime1, ulong prime2)
    {
        accumulator += input * prime2;
        accumulator = RotateLeft(accumulator, 31);
        return accumulator * prime1;
    }

    private static ulong XxhMerge(ulong accumulator, ulong value, ulong prime1, ulong prime2, ulong prime4)
    {
        accumulator ^= XxhRound(0UL, value, prime1, prime2);
        return accumulator * prime1 + prime4;
    }

    private static ulong RotateLeft(ulong value, int bits)
        => (value << bits) | (value >> (64 - bits));

    private static bool SameChar(char a, char b, bool caseSensitive)
    {
        if (caseSensitive)
            return a == b;
        return char.ToLowerInvariant(a) == char.ToLowerInvariant(b);
    }
}
