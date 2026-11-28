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
using System.IO.Compression;
using SL.Core.Boot;

namespace SL.Core.Capabilities.Executors;

/// <summary>日志维护域：轮转归档、清理、定位目录。</summary>
public sealed class LogMaintenanceCapabilities : IExecutor
{
    /// <inheritdoc />
    public string Group => "logs";

    /// <inheritdoc />
    public IEnumerable<CapabilityDescriptor> Describe()
    {
        yield return new CapabilityDescriptor(
            "log.rotate",
            Group,
            "轮转日志",
            "把旧日志改名成 .bak 归档，可按需压缩并只保留最近若干份。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("file", false, "只轮转这一份日志，留空处理 logs 目录下全部 .log"),
                CapabilityParam.Choice("naming", new[] { "stamp", "index", "plain" }, "stamp", "归档命名方式"),
                CapabilityParam.Choice("keep", new[] { "3", "5", "10", "all" }, "5", "归档最多保留几份"),
                CapabilityParam.Bool("compress", true, "归档后压缩成 .gz"),
                CapabilityParam.Bool("dropEmpty", true, "空日志直接删除，不占归档名额"),
                CapabilityParam.Choice("mode", new[] { "safe", "force" }, "safe", "safe 跳过正在写入的日志"),
            });

        yield return new CapabilityDescriptor(
            "log.clear",
            Group,
            "清理日志",
            "按范围清理日志文件，可先备份再删除，或把内容覆写后再删。",
            CapabilityRisk.Destructive,
            new[]
            {
                CapabilityParam.Choice("scope", new[] { "empty", "older7", "older30", "all" }, "empty", "清理范围"),
                CapabilityParam.Bool("backup", true, "删除前把文件复制到 logs/archive"),
                CapabilityParam.Choice("mode", new[] { "safe", "force" }, "safe", "safe 跳过被占用的日志"),
                CapabilityParam.Bool("keepLatest", true, "保留最新的一份日志"),
                CapabilityParam.Bool("shred", false, "删除前用零覆写文件内容"),
            });

        yield return new CapabilityDescriptor(
            "log.openFolder",
            Group,
            "定位日志目录",
            "列出日志/实例/崩溃目录里的文件，可作为打开目录前的预览。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Choice("target", new[] { "logs", "instances", "crash", "root" }, "logs", "目标目录"),
                CapabilityParam.Choice("sortBy", new[] { "name", "mtime", "size" }, "mtime", "排序依据"),
                CapabilityParam.Bool("newest", true, "按时间或体积降序排列"),
                CapabilityParam.Bool("includeSize", true, "显示文件体积"),
                CapabilityParam.Bool("reveal", false, "同时用系统文件管理器打开该目录"),
                CapabilityParam.Choice("format", LogSupport.Formats, "txt", "输出格式"),
            });
    }

    /// <inheritdoc />
    public Task<CapabilityResult> ExecuteAsync(CapabilityContext context)
    {
        return context.CapabilityId.ToLowerInvariant() switch
        {
            "log.rotate" => Task.FromResult(Rotate(context)),
            "log.clear" => Task.FromResult(Clear(context)),
            "log.openfolder" => Task.FromResult(OpenFolder(context)),
            _ => Task.FromResult(CapabilityResult.Fail("CAP_UNSUPPORTED", "未实现：" + context.CapabilityId)),
        };
    }

    // ------------------------------------------------------------ 轮转

    private static CapabilityResult Rotate(CapabilityContext context)
    {
        var naming = LogSupport.Pick(context.Get("naming", "stamp"),
            new[] { "stamp", "index", "plain" }, "stamp");
        var keep = LogSupport.Pick(context.Get("keep", "5"), new[] { "3", "5", "10", "all" }, "5");
        var compress = context.GetBool("compress", true);
        var dropEmpty = context.GetBool("dropEmpty", true);
        var mode = LogSupport.Pick(context.Get("mode", "safe"), new[] { "safe", "force" }, "safe");
        var requested = context.Get("file");

        if (requested.Length > 0 && LogSupport.HasTraversal(requested))
            return CapabilityResult.Fail("LOG_BAD_FILE", "日志路径包含 .. 片段，已拒绝：" + requested);

        List<string> targets;
        if (requested.Length > 0)
        {
            if (!LogSupport.TryResolveLog(requested, out var path, out var error))
                return CapabilityResult.Fail("LOG_NOT_FOUND", error);
            targets = new List<string> { path };
        }
        else
        {
            targets = new List<string>();
            try
            {
                if (Directory.Exists(Runtime.LogDir))
                {
                    foreach (var file in Directory.EnumerateFiles(Runtime.LogDir, "*.log", SearchOption.TopDirectoryOnly))
                        targets.Add(file);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return CapabilityResult.Fail("LOG_SCAN_FAILED", "枚举日志目录失败：" + ex.Message);
            }
        }

        if (targets.Count == 0)
            return CapabilityResult.Success("没有需要轮转的日志");

        if (context.DryRun)
        {
            return CapabilityResult.Planned("将轮转 " + targets.Count.ToString(CultureInfo.InvariantCulture)
                + " 份日志（命名 " + naming + "，压缩 " + (compress ? "是" : "否")
                + "，保留 " + keep + " 份）");
        }

        try
        {
            var changed = new List<string>();
            var rotated = new List<string>();
            var removed = new List<string>();
            var skipped = 0;
            long freed = 0;

            foreach (var file in targets)
            {
                if (context.Cancellation.IsCancellationRequested)
                    return CapabilityResult.Fail("CAP_CANCELLED", "操作已取消");

                var info = new FileInfo(file);
                if (!info.Exists)
                    continue;

                if (info.Length == 0)
                {
                    if (dropEmpty)
                    {
                        info.Delete();
                        removed.Add(info.Name);
                        changed.Add(info.FullName);
                    }

                    continue;
                }

                // safe 模式只碰没人占用的日志：被写入方占着说明它还是当前日志
                if (mode == "safe" && IsLocked(info.FullName))
                {
                    skipped++;
                    continue;
                }

                var archive = Path.Combine(info.DirectoryName ?? Runtime.LogDir, ArchiveName(info.Name, naming));
                archive = FreeName(archive);

                File.Move(info.FullName, archive);
                changed.Add(archive);

                var finalPath = archive;
                if (compress)
                {
                    finalPath = archive + ".gz";
                    using (var input = new FileStream(archive, FileMode.Open, FileAccess.Read, FileShare.Read))
                    using (var output = new FileStream(finalPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    using (var gzip = new GZipStream(output, CompressionLevel.SmallestSize))
                    {
                        input.CopyTo(gzip);
                    }

                    File.Delete(archive);
                    changed.Add(finalPath);
                }

                rotated.Add(Path.GetFileName(finalPath));
            }

            var pruned = PruneArchive(keep, changed, out freed);

            var message = "已轮转 " + rotated.Count.ToString(CultureInfo.InvariantCulture) + " 份日志"
                + (compress ? "（已压缩）" : "")
                + (removed.Count > 0 ? "，删除空日志 " + removed.Count.ToString(CultureInfo.InvariantCulture) + " 份" : "")
                + (pruned > 0
                    ? "，清理超期归档 " + pruned.ToString(CultureInfo.InvariantCulture)
                      + " 份（释放 " + ToolFileScan.Human(freed) + "）"
                    : "");

            if (skipped > 0)
                message += "，因被占用跳过 " + skipped.ToString(CultureInfo.InvariantCulture) + " 份";

            return CapabilityResult.Success(message, changed);
        }
        catch (Exception ex)
        {
            return CapabilityResult.Fail("LOG_ROTATE_FAILED", "轮转日志失败：" + ex.Message);
        }
    }

    // ------------------------------------------------------------ 清理

    private static CapabilityResult Clear(CapabilityContext context)
    {
        var scope = LogSupport.Pick(context.Get("scope", "empty"),
            new[] { "empty", "older7", "older30", "all" }, "empty");
        var backup = context.GetBool("backup", true);
        var mode = LogSupport.Pick(context.Get("mode", "safe"), new[] { "safe", "force" }, "safe");
        var keepLatest = context.GetBool("keepLatest", true);
        var shred = context.GetBool("shred", false);

        var files = new List<FileInfo>();
        try
        {
            if (!Directory.Exists(Runtime.LogDir))
                return CapabilityResult.Success("日志目录不存在，无需清理");

            foreach (var file in Directory.EnumerateFiles(Runtime.LogDir, "*", SearchOption.TopDirectoryOnly))
                files.Add(new FileInfo(file));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return CapabilityResult.Fail("LOG_SCAN_FAILED", "枚举日志目录失败：" + ex.Message);
        }

        if (files.Count == 0)
            return CapabilityResult.Success("日志目录为空，无需清理");

        var ordered = files.OrderByDescending(item => item.LastWriteTimeUtc).ToList();
        if (keepLatest && ordered.Count > 0)
            ordered.RemoveAt(0);

        var threshold = scope switch
        {
            "older7" => DateTime.UtcNow.AddDays(-7),
            "older30" => DateTime.UtcNow.AddDays(-30),
            _ => DateTime.MinValue,
        };

        var selected = new List<FileInfo>();
        foreach (var info in ordered)
        {
            var hit = scope switch
            {
                "empty" => info.Length == 0,
                "all" => true,
                _ => info.LastWriteTimeUtc < threshold,
            };

            if (hit)
                selected.Add(info);
        }

        if (selected.Count == 0)
        {
            return CapabilityResult.Success("没有符合条件的日志：范围 " + scope
                + (keepLatest ? "，已保留最新一份" : ""));
        }

        var totalBytes = selected.Sum(item => item.Length);

        if (context.DryRun)
        {
            return CapabilityResult.Planned("将清理 " + selected.Count.ToString(CultureInfo.InvariantCulture)
                + " 份日志（范围 " + scope + "，合计 " + ToolFileScan.Human(totalBytes) + "）"
                + (backup ? "，先备份到 logs/archive" : "，不备份")
                + (shred ? "，删除前零覆写" : ""));
        }

        try
        {
            var changed = new List<string>();
            var deleted = new List<string>();
            var skipped = 0;
            var backupDir = Path.Combine(Runtime.LogDir, "archive", "clear-" + LogSupport.Stamp());

            foreach (var info in selected)
            {
                if (context.Cancellation.IsCancellationRequested)
                    return CapabilityResult.Fail("CAP_CANCELLED", "操作已取消");

                if (!info.Exists)
                    continue;

                if (mode == "safe" && IsLocked(info.FullName))
                {
                    skipped++;
                    continue;
                }

                if (backup)
                {
                    Directory.CreateDirectory(backupDir);
                    var copy = FreeName(Path.Combine(backupDir, info.Name));
                    info.CopyTo(copy, false);
                    changed.Add(copy);
                }

                if (shred)
                    Overwrite(info.FullName);

                info.Delete();
                changed.Add(info.FullName);
                deleted.Add(info.Name);
            }

            var message = "已清理 " + deleted.Count.ToString(CultureInfo.InvariantCulture) + " 份日志（范围 "
                + scope + "，释放 " + ToolFileScan.Human(totalBytes) + "）"
                + (backup && deleted.Count > 0 ? "，备份在 " + backupDir : "")
                + (skipped > 0 ? "，因被占用跳过 " + skipped.ToString(CultureInfo.InvariantCulture) + " 份" : "");

            return CapabilityResult.Success(message, changed);
        }
        catch (Exception ex)
        {
            return CapabilityResult.Fail("LOG_CLEAR_FAILED", "清理日志失败：" + ex.Message);
        }
    }

    // ------------------------------------------------------------ 目录定位

    private static CapabilityResult OpenFolder(CapabilityContext context)
    {
        var target = LogSupport.Pick(context.Get("target", "logs"),
            new[] { "logs", "instances", "crash", "root" }, "logs");
        var sortBy = LogSupport.Pick(context.Get("sortBy", "mtime"),
            new[] { "name", "mtime", "size" }, "mtime");
        var newest = context.GetBool("newest", true);
        var includeSize = context.GetBool("includeSize", true);
        var reveal = context.GetBool("reveal", false);
        var format = LogSupport.Pick(context.Get("format", "txt"), LogSupport.Formats, "txt");

        var dir = ResolveTargetDir(target, out var error);
        if (dir.Length == 0)
            return CapabilityResult.Fail("LOG_NO_DIR", error);

        var entries = new List<FileInfo>();
        try
        {
            foreach (var entry in new DirectoryInfo(dir).GetFileSystemInfos("*", SearchOption.TopDirectoryOnly))
            {
                if (entry is FileInfo file)
                {
                    entries.Add(file);
                }
                else if (entry is DirectoryInfo sub)
                {
                    entries.Add(new FileInfo(sub.FullName));
                }

                if (entries.Count >= 200)
                    break;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return CapabilityResult.Fail("LOG_LIST_FAILED", "读取目录失败：" + ex.Message);
        }

        if (context.DryRun)
        {
            return CapabilityResult.Planned("将列出目录 " + dir + " 的 " + entries.Count.ToString(CultureInfo.InvariantCulture)
                + " 个条目" + (reveal ? "，并用文件管理器打开" : ""));
        }

        try
        {
            var sorted = entries.AsEnumerable();
            sorted = sortBy switch
            {
                "name" => newest
                    ? sorted.OrderByDescending(item => item.Name, StringComparer.OrdinalIgnoreCase)
                    : sorted.OrderBy(item => item.Name, StringComparer.OrdinalIgnoreCase),
                "size" => newest
                    ? sorted.OrderByDescending(item => item.Length)
                    : sorted.OrderBy(item => item.Length),
                _ => newest
                    ? sorted.OrderByDescending(item => item.LastWriteTimeUtc)
                    : sorted.OrderBy(item => item.LastWriteTimeUtc),
            };

            var headers = new List<string> { "名称", "类型", "修改时间" };
            if (includeSize)
                headers.Add("体积");

            var rows = new List<IReadOnlyList<string>>();
            foreach (var info in sorted)
            {
                var isDir = Directory.Exists(info.FullName);
                var row = new List<string>
                {
                    info.Name,
                    isDir ? "目录" : "文件",
                    info.LastWriteTime.ToString("MM-dd HH:mm", CultureInfo.InvariantCulture),
                };
                if (includeSize)
                    row.Add(isDir ? "-" : ToolFileScan.Human(info.Length));
                rows.Add(row);
            }

            var opened = false;
            if (reveal)
            {
                try
                {
                    Process.Start(new ProcessStartInfo(dir) { UseShellExecute = true });
                    opened = true;
                }
                catch (Exception ex) when (ex is IOException or InvalidOperationException or System.ComponentModel.Win32Exception)
                {
                    opened = false;
                }
            }

            var title = "目录 " + dir + "（" + entries.Count.ToString(CultureInfo.InvariantCulture) + " 个条目）";
            var body = LogSupport.Render(format, title, headers, rows, 60);

            var note = dir + (opened ? "（已用系统文件管理器打开）" : "");
            return CapabilityResult.Success(note + Environment.NewLine + body);
        }
        catch (Exception ex)
        {
            return CapabilityResult.Fail("LOG_OPEN_FAILED", "定位日志目录失败：" + ex.Message);
        }
    }

    // ------------------------------------------------------------ 公用

    private static string ResolveTargetDir(string target, out string error)
    {
        error = "";
        switch (target)
        {
            case "instances":
                return Runtime.InstancesDir;
            case "root":
                return Runtime.Root;
            case "crash":
                var crash = NewestCrashDir();
                if (crash.Length == 0)
                {
                    error = "没有找到任何实例的 crash-reports 目录";
                    return "";
                }

                return crash;
            default:
                return Runtime.LogDir;
        }
    }

    /// <summary>最新实例的 crash-reports 目录。</summary>
    private static string NewestCrashDir()
    {
        try
        {
            if (!Directory.Exists(Runtime.InstancesDir))
                return "";

            var dirs = new List<DirectoryInfo>();
            foreach (var instance in new DirectoryInfo(Runtime.InstancesDir).GetDirectories())
            {
                var candidate = Path.Combine(instance.FullName, "crash-reports");
                if (Directory.Exists(candidate))
                    dirs.Add(new DirectoryInfo(candidate));
            }

            return dirs
                .OrderByDescending(item => item.LastWriteTimeUtc)
                .Select(item => item.FullName)
                .FirstOrDefault() ?? "";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return "";
        }
    }

    /// <summary>归档文件名：原文件名 + 后缀 + .bak（不会被 app-*.log 索引当成当前日志）。</summary>
    private static string ArchiveName(string fileName, string naming)
    {
        var suffix = naming switch
        {
            "index" => ".1",
            "plain" => ".old",
            _ => "." + LogSupport.Stamp(),
        };

        return fileName + suffix + ".bak";
    }

    /// <summary>找一个不冲突的文件名：已占用就依次追加 -2、-3。</summary>
    private static string FreeName(string path)
    {
        if (!File.Exists(path) && !Directory.Exists(path))
            return path;

        var dir = Path.GetDirectoryName(path) ?? ".";
        var name = Path.GetFileName(path);
        for (var index = 2; index < 1000; index++)
        {
            var candidate = Path.Combine(dir, name + "-" + index.ToString(CultureInfo.InvariantCulture));
            if (!File.Exists(candidate))
                return candidate;
        }

        return Path.Combine(dir, name + "-" + LogSupport.Stamp());
    }

    /// <summary>保留最近 keep 份归档，多出来的删掉。</summary>
    private static int PruneArchive(string keep, List<string> changed, out long freed)
    {
        freed = 0;
        if (keep == "all")
            return 0;

        var limit = int.TryParse(keep, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : 5;

        try
        {
            if (!Directory.Exists(Runtime.LogDir))
                return 0;

            var archives = new DirectoryInfo(Runtime.LogDir)
                .GetFiles("*.bak*", SearchOption.TopDirectoryOnly)
                .OrderByDescending(item => item.LastWriteTimeUtc)
                .ToList();

            var pruned = 0;
            for (var index = limit; index < archives.Count; index++)
            {
                freed += archives[index].Length;
                archives[index].Delete();
                changed.Add(archives[index].FullName);
                pruned++;
            }

            return pruned;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return 0;
        }
    }

    /// <summary>判断文件是否被别的进程占用。</summary>
    private static bool IsLocked(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            return false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return true;
        }
    }

    /// <summary>用零覆写文件前 8MB，降低被直接还原的可能；更大的文件只覆写头部。</summary>
    private static void Overwrite(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.None);
            var length = Math.Min(stream.Length, LogSupport.MaxInMemoryBytes);
            var buffer = new byte[64 * 1024];
            var left = length;
            while (left > 0)
            {
                var chunk = (int)Math.Min(buffer.Length, left);
                stream.Write(buffer, 0, chunk);
                left -= chunk;
            }

            stream.Flush(true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // 覆写失败不影响删除本身
        }
    }
}
