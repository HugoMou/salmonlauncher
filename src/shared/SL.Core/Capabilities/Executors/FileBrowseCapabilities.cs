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

namespace SL.Core.Capabilities.Executors;

/// <summary>文件浏览域：目录列表、按名检索、按内容检索、体积报告。</summary>
public sealed class FileBrowseCapabilities : IExecutor
{
    /// <inheritdoc />
    public string Group => "files";

    /// <inheritdoc />
    public IEnumerable<CapabilityDescriptor> Describe()
    {
        yield return new CapabilityDescriptor(
            "file.list",
            Group,
            "列出目录",
            "按深度列出目录内容，可按名称/体积/时间/摘要排序。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("root", false, "目录路径，留空用启动器数据目录"),
                CapabilityParam.Choice("depth", FileSupport.Depths, "1", "递归层数"),
                CapabilityParam.Choice("sortBy", new[] { "name", "size", "mtime", "hash" }, "name", "排序依据"),
                CapabilityParam.Bool("includeHidden", true, "包含隐藏文件与点开头的文件"),
                CapabilityParam.Bool("dirsFirst", true, "目录排在文件前面"),
                CapabilityParam.Choice("format", FileSupport.Formats, "txt", "输出格式"),
            });

        yield return new CapabilityDescriptor(
            "file.searchName",
            Group,
            "按文件名检索",
            "在目录树里按通配、包含或正则匹配文件名。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("root", false, "目录路径，留空用启动器数据目录"),
                CapabilityParam.Text("pattern", true, "文件名匹配表达式"),
                CapabilityParam.Choice("match", new[] { "glob", "contains", "regex" }, "glob", "匹配方式"),
                CapabilityParam.Choice("depth", FileSupport.Depths, "all", "递归层数"),
                CapabilityParam.Bool("includeDirs", true, "目录也参与匹配"),
                CapabilityParam.Choice("sortBy", new[] { "name", "size", "mtime" }, "name", "排序依据"),
                CapabilityParam.Choice("format", FileSupport.Formats, "txt", "输出格式"),
            });

        yield return new CapabilityDescriptor(
            "file.searchContent",
            Group,
            "按内容检索",
            "在文本文件里逐行搜关键字，跳过二进制与大文件。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("root", false, "目录路径，留空用启动器数据目录"),
                CapabilityParam.Text("keyword", true, "要搜索的内容或正则"),
                CapabilityParam.Bool("regex", false, "把关键字当正则处理"),
                CapabilityParam.Bool("matchCase", false, "区分大小写"),
                CapabilityParam.Choice("maxHits", new[] { "50", "200", "1000" }, "200", "最多命中条数"),
                CapabilityParam.Choice("depth", FileSupport.Depths, "3", "递归层数"),
                CapabilityParam.Bool("skipBinary", true, "跳过二进制文件"),
                CapabilityParam.Choice("format", FileSupport.Formats, "txt", "输出格式"),
            });

        yield return new CapabilityDescriptor(
            "file.sizeReport",
            Group,
            "体积报告",
            "统计各子目录占用与最大的文件，可切换显示单位。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("root", false, "目录路径，留空用启动器数据目录"),
                CapabilityParam.Choice("depth", FileSupport.Depths, "1", "统计层数"),
                CapabilityParam.Choice("unit", new[] { "auto", "kb", "mb" }, "auto", "体积单位"),
                CapabilityParam.Choice("topN", new[] { "5", "10", "20" }, "10", "显示前多少项"),
                CapabilityParam.Bool("includeFiles", true, "附带最大的文件列表"),
                CapabilityParam.Choice("format", FileSupport.Formats, "md", "输出格式"),
            });
    }

    /// <inheritdoc />
    public Task<CapabilityResult> ExecuteAsync(CapabilityContext context)
    {
        return context.CapabilityId.ToLowerInvariant() switch
        {
            "file.list" => Task.FromResult(ListDirectory(context)),
            "file.searchname" => Task.FromResult(SearchName(context)),
            "file.searchcontent" => Task.FromResult(SearchContent(context)),
            "file.sizereport" => Task.FromResult(SizeReport(context)),
            _ => Task.FromResult(CapabilityResult.Fail("CAP_UNSUPPORTED", "未实现：" + context.CapabilityId)),
        };
    }

    // ------------------------------------------------------------ 列目录

    private static CapabilityResult ListDirectory(CapabilityContext context)
    {
        var format = FileSupport.Pick(context.Get("format", "txt"), FileSupport.Formats, "txt");
        var depth = FileSupport.ParseDepth(context.Get("depth", "1"));
        var sortBy = FileSupport.Pick(context.Get("sortBy", "name"),
            new[] { "name", "size", "mtime", "hash" }, "name");
        var includeHidden = context.GetBool("includeHidden", true);
        var dirsFirst = context.GetBool("dirsFirst", true);

        var raw = context.Get("root");
        if (FileSupport.HasTraversal(raw))
            return CapabilityResult.Fail("FILE_BAD_PATH", "目录路径包含 .. 片段，已拒绝：" + raw);

        string root;
        try
        {
            root = FileSupport.Resolve(raw);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return CapabilityResult.Fail("FILE_BAD_PATH", "目录路径无效：" + ex.Message);
        }

        if (!Directory.Exists(root))
            return CapabilityResult.Fail("FILE_NO_DIR", "目录不存在：" + root);

        if (context.DryRun)
            return CapabilityResult.Planned("将按 " + sortBy + " 排序列出 " + root + "（深度 " + depth + "）");

        try
        {
            var entries = FileSupport.Walk(root, depth, 5000, context.Cancellation);
            if (!includeHidden)
                entries = entries.Where(entry => !IsHidden(entry)).ToList();

            var hashes = sortBy == "hash" ? HashPrefix(entries, context.Cancellation) : null;

            var ordered = SortEntries(entries, sortBy, dirsFirst, hashes);

            var rows = new List<IReadOnlyList<string>>();
            foreach (var entry in ordered.Take(200))
            {
                var relative = Path.GetRelativePath(root, entry.Path);
                rows.Add(new[]
                {
                    entry.IsDir ? relative + Path.DirectorySeparatorChar : relative,
                    entry.IsDir ? "目录" : "文件",
                    entry.IsDir ? "-" : ToolFileScan.Human(entry.Size),
                    entry.ModifiedAt.ToString("MM-dd HH:mm", CultureInfo.InvariantCulture),
                });
            }

            var title = "目录 " + root + "（" + entries.Count.ToString(CultureInfo.InvariantCulture) + " 个条目）";
            var body = LogSupport.Render(format, title, new[] { "名称", "类型", "体积", "修改时间" }, rows, 200);

            return CapabilityResult.Success("深度 " + depth + "，共 "
                + entries.Count.ToString(CultureInfo.InvariantCulture) + " 个条目"
                + (entries.Count >= 5000 ? "（已到 5000 条上限）" : "") + Environment.NewLine + body);
        }
        catch (OperationCanceledException)
        {
            return CapabilityResult.Fail("CAP_CANCELLED", "操作已取消");
        }
        catch (Exception ex)
        {
            return CapabilityResult.Fail("FILE_LIST_FAILED", "列出目录失败：" + ex.Message);
        }
    }

    // ------------------------------------------------------------ 文件名检索

    private static CapabilityResult SearchName(CapabilityContext context)
    {
        var format = FileSupport.Pick(context.Get("format", "txt"), FileSupport.Formats, "txt");
        var depth = FileSupport.ParseDepth(context.Get("depth", "all"));
        var match = FileSupport.Pick(context.Get("match", "glob"),
            new[] { "glob", "contains", "regex" }, "glob");
        var sortBy = FileSupport.Pick(context.Get("sortBy", "name"),
            new[] { "name", "size", "mtime" }, "name");
        var includeDirs = context.GetBool("includeDirs", true);
        var pattern = context.Get("pattern");

        if (pattern.Length == 0)
            return CapabilityResult.Fail("FILE_NO_PATTERN", "缺少 pattern：要匹配的文件名表达式");

        if (match == "regex" && !LogSupport.IsValidRegex(pattern))
            return CapabilityResult.Fail("FILE_BAD_REGEX", "正则表达式无效：" + pattern);

        var raw = context.Get("root");
        if (FileSupport.HasTraversal(raw))
            return CapabilityResult.Fail("FILE_BAD_PATH", "目录路径包含 .. 片段，已拒绝：" + raw);

        string root;
        try
        {
            root = FileSupport.Resolve(raw);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return CapabilityResult.Fail("FILE_BAD_PATH", "目录路径无效：" + ex.Message);
        }

        if (!Directory.Exists(root))
            return CapabilityResult.Fail("FILE_NO_DIR", "目录不存在：" + root);

        if (context.DryRun)
            return CapabilityResult.Planned("将在 " + root + " 里按 " + match + " 方式匹配「"
                + pattern + "」，深度 " + depth);

        try
        {
            var entries = FileSupport.Walk(root, depth, FileSupport.MaxFiles, context.Cancellation);
            var hits = new List<FileScanEntry>();

            foreach (var entry in entries)
            {
                if (context.Cancellation.IsCancellationRequested)
                    return CapabilityResult.Fail("CAP_CANCELLED", "操作已取消");

                if (entry.IsDir && !includeDirs)
                    continue;

                var name = entry.Name;
                switch (match)
                {
                    case "contains":
                        if (name.Contains(pattern, StringComparison.OrdinalIgnoreCase))
                            hits.Add(entry);
                        break;
                    case "regex":
                        if (System.Text.RegularExpressions.Regex.IsMatch(name, pattern,
                                System.Text.RegularExpressions.RegexOptions.IgnoreCase
                                | System.Text.RegularExpressions.RegexOptions.CultureInvariant,
                                TimeSpan.FromSeconds(1)))
                        {
                            hits.Add(entry);
                        }

                        break;
                    default:
                        if (FileSupport.Wildcard(name, pattern, false))
                            hits.Add(entry);
                        break;
                }
            }

            var ordered = sortBy switch
            {
                "size" => hits.OrderByDescending(entry => entry.Size),
                "mtime" => hits.OrderByDescending(entry => entry.ModifiedAt),
                _ => hits.OrderBy(entry => entry.Name, StringComparer.OrdinalIgnoreCase),
            };

            var rows = new List<IReadOnlyList<string>>();
            foreach (var entry in ordered.Take(200))
            {
                rows.Add(new[]
                {
                    Path.GetRelativePath(root, entry.Path),
                    entry.IsDir ? "目录" : "文件",
                    entry.IsDir ? "-" : ToolFileScan.Human(entry.Size),
                    entry.ModifiedAt.ToString("MM-dd HH:mm", CultureInfo.InvariantCulture),
                });
            }

            var title = "文件名匹配「" + pattern + "」（" + hits.Count.ToString(CultureInfo.InvariantCulture) + " 个）";
            var body = LogSupport.Render(format, title, new[] { "路径", "类型", "体积", "修改时间" }, rows, 200);

            return CapabilityResult.Success("扫描 " + entries.Count.ToString(CultureInfo.InvariantCulture)
                + " 个条目，命中 " + hits.Count.ToString(CultureInfo.InvariantCulture) + " 个"
                + Environment.NewLine + body);
        }
        catch (OperationCanceledException)
        {
            return CapabilityResult.Fail("CAP_CANCELLED", "操作已取消");
        }
        catch (Exception ex)
        {
            return CapabilityResult.Fail("FILE_SEARCHNAME_FAILED", "按名检索失败：" + ex.Message);
        }
    }

    // ------------------------------------------------------------ 内容检索

    private static CapabilityResult SearchContent(CapabilityContext context)
    {
        var format = FileSupport.Pick(context.Get("format", "txt"), FileSupport.Formats, "txt");
        var depth = FileSupport.ParseDepth(context.Get("depth", "3"));
        var keyword = context.Get("keyword");
        var regex = context.GetBool("regex", false);
        var matchCase = context.GetBool("matchCase", false);
        var skipBinary = context.GetBool("skipBinary", true);
        var maxHits = ParsePositive(context.Get("maxHits", "200"), 200);

        if (keyword.Length == 0)
            return CapabilityResult.Fail("FILE_NO_KEYWORD", "缺少 keyword：要搜索的内容");

        if (regex && !LogSupport.IsValidRegex(keyword))
            return CapabilityResult.Fail("FILE_BAD_REGEX", "正则表达式无效：" + keyword);

        var raw = context.Get("root");
        if (FileSupport.HasTraversal(raw))
            return CapabilityResult.Fail("FILE_BAD_PATH", "目录路径包含 .. 片段，已拒绝：" + raw);

        string root;
        try
        {
            root = FileSupport.Resolve(raw);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return CapabilityResult.Fail("FILE_BAD_PATH", "目录路径无效：" + ex.Message);
        }

        if (!Directory.Exists(root))
            return CapabilityResult.Fail("FILE_NO_DIR", "目录不存在：" + root);

        if (context.DryRun)
            return CapabilityResult.Planned("将在 " + root + " 里搜索「" + keyword + "」（"
                + (regex ? "正则" : "普通") + "匹配，最多 " + maxHits.ToString(CultureInfo.InvariantCulture)
                + " 条命中，深度 " + depth + "）");

        try
        {
            var entries = FileSupport.Walk(root, depth, FileSupport.MaxFiles, context.Cancellation);
            var comparison = matchCase ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
            var rows = new List<IReadOnlyList<string>>();
            var scanned = 0;
            var skippedBinary = 0;
            var hits = 0;

            foreach (var entry in entries)
            {
                if (entry.IsDir)
                    continue;

                if (context.Cancellation.IsCancellationRequested)
                    return CapabilityResult.Fail("CAP_CANCELLED", "操作已取消");

                if (skipBinary && FileSupport.LooksBinary(entry.Path))
                {
                    skippedBinary++;
                    continue;
                }

                scanned++;
                var lineNumber = 0;

                try
                {
                    foreach (var line in FileSupport.StreamLines(entry.Path, FileSupport.MaxInMemoryBytes, context.Cancellation))
                    {
                        lineNumber++;
                        var hit = regex
                            ? System.Text.RegularExpressions.Regex.IsMatch(line, keyword,
                                matchCase
                                    ? System.Text.RegularExpressions.RegexOptions.CultureInvariant
                                    : System.Text.RegularExpressions.RegexOptions.IgnoreCase
                                      | System.Text.RegularExpressions.RegexOptions.CultureInvariant,
                                TimeSpan.FromSeconds(1))
                            : line.Contains(keyword, comparison);

                        if (!hit)
                            continue;

                        hits++;
                        if (rows.Count < maxHits)
                        {
                            rows.Add(new[]
                            {
                                Path.GetRelativePath(root, entry.Path),
                                lineNumber.ToString(CultureInfo.InvariantCulture),
                                LogSupport.Clip(line.Trim(), 300),
                            });
                        }
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // 单个文件读不了就跳过，不影响整次检索
                }
            }

            var title = "内容检索「" + keyword + "」（命中 " + hits.ToString(CultureInfo.InvariantCulture) + " 处）";
            var body = LogSupport.Render(format, title, new[] { "文件", "行号", "内容" }, rows, maxHits);

            return CapabilityResult.Success("扫描 " + scanned.ToString(CultureInfo.InvariantCulture) + " 个文本文件"
                + (skippedBinary > 0 ? "，跳过二进制 " + skippedBinary.ToString(CultureInfo.InvariantCulture) + " 个" : "")
                + "，命中 " + hits.ToString(CultureInfo.InvariantCulture) + " 处，显示 "
                + rows.Count.ToString(CultureInfo.InvariantCulture) + " 处"
                + Environment.NewLine + body);
        }
        catch (OperationCanceledException)
        {
            return CapabilityResult.Fail("CAP_CANCELLED", "操作已取消");
        }
        catch (Exception ex)
        {
            return CapabilityResult.Fail("FILE_SEARCHCONTENT_FAILED", "内容检索失败：" + ex.Message);
        }
    }

    // ------------------------------------------------------------ 体积报告

    private static CapabilityResult SizeReport(CapabilityContext context)
    {
        var format = FileSupport.Pick(context.Get("format", "md"), FileSupport.Formats, "md");
        var depth = FileSupport.ParseDepth(context.Get("depth", "1"));
        var unit = FileSupport.Pick(context.Get("unit", "auto"), new[] { "auto", "kb", "mb" }, "auto");
        var topN = ParsePositive(context.Get("topN", "10"), 10);
        var includeFiles = context.GetBool("includeFiles", true);

        var raw = context.Get("root");
        if (FileSupport.HasTraversal(raw))
            return CapabilityResult.Fail("FILE_BAD_PATH", "目录路径包含 .. 片段，已拒绝：" + raw);

        string root;
        try
        {
            root = FileSupport.Resolve(raw);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return CapabilityResult.Fail("FILE_BAD_PATH", "目录路径无效：" + ex.Message);
        }

        if (!Directory.Exists(root))
            return CapabilityResult.Fail("FILE_NO_DIR", "目录不存在：" + root);

        if (context.DryRun)
            return CapabilityResult.Planned("将统计 " + root + " 各子目录占用（深度 " + depth
                + "，前 " + topN.ToString(CultureInfo.InvariantCulture) + " 项）");

        try
        {
            var entries = FileSupport.Walk(root, depth, FileSupport.MaxFiles, context.Cancellation);
            var buckets = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
            var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var biggest = new List<FileScanEntry>();

            foreach (var entry in entries)
            {
                if (context.Cancellation.IsCancellationRequested)
                    return CapabilityResult.Fail("CAP_CANCELLED", "操作已取消");

                if (entry.IsDir)
                    continue;

                var relative = Path.GetRelativePath(root, entry.Path);
                var slash = relative.IndexOfAny(new[] { '/', '\\' });
                var bucket = slash < 0 ? "（根目录文件）" : relative[..slash];

                buckets[bucket] = buckets.TryGetValue(bucket, out var bytes) ? bytes + entry.Size : entry.Size;
                counts[bucket] = counts.TryGetValue(bucket, out var count) ? count + 1 : 1;
                biggest.Add(entry);
            }

            var total = buckets.Values.Sum();
            var headers = new List<string> { "分组", "体积", "文件数" };
            var rows = new List<IReadOnlyList<string>>();
            foreach (var pair in buckets.OrderByDescending(item => item.Value).Take(topN))
            {
                counts.TryGetValue(pair.Key, out var count);
                rows.Add(new[]
                {
                    pair.Key,
                    SizeText(pair.Value, unit),
                    count.ToString(CultureInfo.InvariantCulture),
                });
            }

            var body = new System.Text.StringBuilder();
            body.AppendLine(LogSupport.Render(format, "体积报告 " + root,
                headers, rows, topN));

            if (includeFiles)
            {
                var fileRows = biggest
                    .OrderByDescending(entry => entry.Size)
                    .Take(topN)
                    .Select(entry => (IReadOnlyList<string>)new[]
                    {
                        Path.GetRelativePath(root, entry.Path),
                        SizeText(entry.Size, unit),
                    })
                    .ToList();

                body.AppendLine();
                body.AppendLine(LogSupport.Render(format, "最大的文件",
                    new[] { "文件", "体积" }, fileRows, topN));
            }

            return CapabilityResult.Success("共 " + entries.Count.ToString(CultureInfo.InvariantCulture)
                + " 个条目，合计 " + SizeText(total, unit) + "，分组 "
                + buckets.Count.ToString(CultureInfo.InvariantCulture) + " 个，深度 " + depth
                + Environment.NewLine + body.ToString().TrimEnd());
        }
        catch (OperationCanceledException)
        {
            return CapabilityResult.Fail("CAP_CANCELLED", "操作已取消");
        }
        catch (Exception ex)
        {
            return CapabilityResult.Fail("FILE_SIZEREPORT_FAILED", "统计体积失败：" + ex.Message);
        }
    }

    // ------------------------------------------------------------ 公用

    private static bool IsHidden(FileScanEntry entry)
    {
        if (entry.Name.StartsWith('.'))
            return true;

        try
        {
            return (File.GetAttributes(entry.Path) & FileAttributes.Hidden) != 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>排序时需要摘要：只对前 200 个文件算 sha256，避免整目录哈希。</summary>
    private static Dictionary<string, string> HashPrefix(IReadOnlyList<FileScanEntry> entries,
        CancellationToken cancellation)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var taken = 0;
        foreach (var entry in entries)
        {
            if (entry.IsDir || taken >= 200)
                continue;

            try
            {
                map[entry.Path] = FileSupport.Hash(entry.Path, "sha256", cancellation);
                taken++;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // 读不了的条目排序时当空摘要处理
            }
        }

        return map;
    }

    private static List<FileScanEntry> SortEntries(IReadOnlyList<FileScanEntry> entries, string sortBy,
        bool dirsFirst, IReadOnlyDictionary<string, string>? hashes)
    {
        IOrderedEnumerable<FileScanEntry> ordered = sortBy switch
        {
            "size" => entries.OrderByDescending(entry => entry.Size),
            "mtime" => entries.OrderByDescending(entry => entry.ModifiedAt),
            "hash" => entries.OrderBy(entry => hashes is not null && hashes.TryGetValue(entry.Path, out var hash)
                ? hash
                : "~", StringComparer.OrdinalIgnoreCase),
            _ => entries.OrderBy(entry => entry.Name, StringComparer.OrdinalIgnoreCase),
        };

        if (dirsFirst)
            ordered = ordered.ThenByDescending(entry => entry.IsDir);

        return ordered.ToList();
    }

    private static string SizeText(long bytes, string unit)
    {
        return unit switch
        {
            "kb" => (bytes / 1024.0).ToString("0.0", CultureInfo.InvariantCulture) + " KB",
            "mb" => (bytes / (1024.0 * 1024.0)).ToString("0.00", CultureInfo.InvariantCulture) + " MB",
            _ => ToolFileScan.Human(bytes),
        };
    }

    private static int ParsePositive(string raw, int fallback)
        => int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) && value > 0
            ? value
            : fallback;
}
