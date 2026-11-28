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
using System.IO;
using System.Security.Cryptography;

namespace SL.Core.Capabilities.Executors;

/// <summary>一组重复文件（同内容或同大小）。</summary>
public sealed class ToolDuplicateGroup
{
    public ToolDuplicateGroup(string key, string mode, long sizeBytes, IReadOnlyList<string> files)
    {
        Key = key;
        Mode = mode;
        SizeBytes = sizeBytes;
        Files = files;
    }

    /// <summary>组标识：SHA-256 十六进制摘要或“size:字节数”。</summary>
    public string Key { get; }

    /// <summary>判重方式：sha / size。</summary>
    public string Mode { get; }

    /// <summary>单个文件的字节数。</summary>
    public long SizeBytes { get; }

    /// <summary>该组里的文件（最多保留若干个，避免报告过长）。</summary>
    public IReadOnlyList<string> Files { get; }

    /// <summary>保留一份后可回收的字节数。</summary>
    public long WastedBytes => SizeBytes * Math.Max(0, Files.Count - 1);
}

/// <summary>
/// 工具域的文件扫描底座：目录遍历、容量统计、重复文件判重、磁盘剩余。
/// 全部只读；遍历遇到无权限的子目录时跳过而不是中断。
/// </summary>
public static class ToolFileScan
{
    /// <summary>一次扫描最多看这么多个文件，防止误指到超大目录时卡住界面。</summary>
    public const int MaxFiles = 20000;

    /// <summary>单文件超过这个大小就不再计算哈希，只按大小归档。</summary>
    public const long MaxHashBytes = 256L * 1024 * 1024;

    /// <summary>把用户输入解析成绝对路径；留空时用启动器数据目录。</summary>
    public static string ResolveRoot(string raw)
    {
        var text = string.IsNullOrWhiteSpace(raw) ? Boot.Runtime.Root : raw.Trim();
        return Path.GetFullPath(text);
    }

    /// <summary>字节数转成人看的大小。</summary>
    public static string Human(long bytes)
    {
        string[] units = ["B", "KB", "MB", "GB", "TB"];
        var value = (double)Math.Max(0, bytes);
        var unit = 0;
        while (value >= 1024 && unit < units.Length - 1)
        {
            value /= 1024;
            unit++;
        }

        return unit == 0
            ? bytes.ToString("N0", CultureInfo.InvariantCulture) + " B"
            : value.ToString("0.0", CultureInfo.InvariantCulture) + " " + units[unit];
    }

    /// <summary>广度优先遍历目录下的全部文件；子目录不可读时跳过。</summary>
    public static List<string> Walk(string root, int maxFiles, CancellationToken cancellation)
    {
        var files = new List<string>();
        if (!Directory.Exists(root))
            return files;

        var queue = new Queue<string>();
        queue.Enqueue(root);

        while (queue.Count > 0)
        {
            cancellation.ThrowIfCancellationRequested();
            var dir = queue.Dequeue();

            List<string> subDirs;
            List<string> entries;
            try
            {
                subDirs = Directory.EnumerateDirectories(dir).ToList();
                entries = Directory.EnumerateFiles(dir).ToList();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                continue;
            }

            foreach (var sub in subDirs)
                queue.Enqueue(sub);

            foreach (var entry in entries)
            {
                if (files.Count >= maxFiles)
                    return files;
                files.Add(entry);
            }
        }

        return files;
    }

    /// <summary>统计一个目录的总字节数与文件数。</summary>
    /// <param name="truncated">true 表示撞到文件数上限，结果不完整</param>
    public static (long Bytes, int Files) Measure(string dir, int maxFiles, CancellationToken cancellation, out bool truncated)
    {
        var list = Walk(dir, maxFiles, cancellation);
        var total = 0L;
        foreach (var file in list)
        {
            try
            {
                total += new FileInfo(file).Length;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // 文件在统计过程中消失或被占用：跳过，不影响整体结果
            }
        }

        truncated = list.Count >= maxFiles;
        return (total, list.Count);
    }

    /// <summary>
    /// 找重复文件。byHash=false 时只按大小分组（快）；byHash=true 时先按大小预筛再逐个算 SHA-256（准）。
    /// </summary>
    /// <param name="truncated">true 表示撞到文件数上限，结果不完整</param>
    public static IReadOnlyList<ToolDuplicateGroup> FindDuplicates(
        string root,
        bool byHash,
        CancellationToken cancellation,
        out bool truncated)
    {
        var files = Walk(root, MaxFiles, cancellation);
        truncated = files.Count >= MaxFiles;

        var sized = new List<(string Path, long Size)>();
        foreach (var file in files)
        {
            cancellation.ThrowIfCancellationRequested();
            try
            {
                var length = new FileInfo(file).Length;
                if (length > 0)
                    sized.Add((file, length));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // 不可读的文件不参与判重
            }
        }

        var groups = new List<ToolDuplicateGroup>();

        var bySize = sized
            .GroupBy(item => item.Size)
            .Where(group => group.Count() > 1)
            .ToList();

        foreach (var sizeGroup in bySize)
        {
            cancellation.ThrowIfCancellationRequested();

            if (!byHash)
            {
                var paths = sizeGroup.Select(item => item.Path).Take(8).ToList();
                groups.Add(new ToolDuplicateGroup(
                    "size:" + sizeGroup.Key.ToString(CultureInfo.InvariantCulture),
                    "size",
                    sizeGroup.Key,
                    paths));
                continue;
            }

            var hashed = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            foreach (var item in sizeGroup)
            {
                if (item.Size > MaxHashBytes)
                    continue;

                var hash = TryHash(item.Path);
                if (hash is null)
                    continue;

                if (!hashed.TryGetValue(hash, out var bucket))
                {
                    bucket = new List<string>();
                    hashed[hash] = bucket;
                }

                bucket.Add(item.Path);
            }

            foreach (var pair in hashed.Where(pair => pair.Value.Count > 1))
            {
                groups.Add(new ToolDuplicateGroup(
                    pair.Key,
                    "sha",
                    sizeGroup.Key,
                    pair.Value.OrderBy(path => path, StringComparer.Ordinal).Take(8).ToList()));
            }
        }

        return groups
            .OrderByDescending(group => group.WastedBytes)
            .ThenBy(group => group.Key, StringComparer.Ordinal)
            .Take(50)
            .ToList();
    }

    /// <summary>统计根目录下各一级子目录的占用，返回最大的若干个。</summary>
    public static IReadOnlyList<(string Name, long Bytes)> TopDirectories(
        string root,
        int top,
        CancellationToken cancellation)
    {
        var list = new List<(string Name, long Bytes)>();
        if (!Directory.Exists(root))
            return list;

        foreach (var dir in Directory.EnumerateDirectories(root))
        {
            cancellation.ThrowIfCancellationRequested();
            var (bytes, _) = Measure(dir, MaxFiles, cancellation, out _);
            if (bytes > 0)
                list.Add((Path.GetFileName(dir), bytes));
        }

        return list
            .OrderByDescending(item => item.Bytes)
            .ThenBy(item => item.Name, StringComparer.OrdinalIgnoreCase)
            .Take(top <= 0 ? 5 : top)
            .ToList();
    }

    /// <summary>全部就绪磁盘的容量信息。</summary>
    public static IReadOnlyList<(string Name, long TotalBytes, long FreeBytes)> Drives()
    {
        var list = new List<(string Name, long TotalBytes, long FreeBytes)>();
        DriveInfo[] drives;
        try
        {
            drives = DriveInfo.GetDrives();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return list;
        }

        foreach (var drive in drives)
        {
            try
            {
                if (!drive.IsReady)
                    continue;
                list.Add((drive.Name, drive.TotalSize, drive.AvailableFreeSpace));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // 光驱等设备在查询容量时会抛异常：跳过
            }
        }

        return list.OrderBy(item => item.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>按路径取所在磁盘的容量信息；找不到时返回 null。</summary>
    public static (string Name, long TotalBytes, long FreeBytes)? DriveOf(string path)
    {
        var root = Path.GetPathRoot(Path.GetFullPath(path));
        if (string.IsNullOrEmpty(root))
            return null;

        foreach (var drive in Drives())
        {
            if (drive.Name.Equals(root, StringComparison.OrdinalIgnoreCase))
                return drive;
        }

        return null;
    }

    private static string? TryHash(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            return Convert.ToHexString(SHA256.HashData(stream));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
