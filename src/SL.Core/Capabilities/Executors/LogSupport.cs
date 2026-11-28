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
using System.Text;
using System.Text.RegularExpressions;
using SL.Core.Boot;
using SL.Core.Tools;

namespace SL.Core.Capabilities.Executors;

/// <summary>
/// 日志域公共底座：限量尾部读取、级别识别、ANSI 去色、表格渲染、路径防穿越。
/// 任何一次读取都不会把整文件塞进内存：单次上限 8MB，行数另有硬上限。
/// </summary>
internal static class LogSupport
{
    /// <summary>单次读取最多进内存的字节数（8MB）：超过就只保留尾部/头部切片。</summary>
    public const long MaxInMemoryBytes = 8L * 1024 * 1024;

    /// <summary>单次处理的最大行数（配合字节上限一起用）。</summary>
    public const int MaxLines = 200_000;

    /// <summary>输出格式轴。</summary>
    public static readonly string[] Formats = { "txt", "json", "csv", "md" };

    /// <summary>行数轴。</summary>
    public static readonly string[] LineCounts = { "100", "500", "2000", "all" };

    /// <summary>表格默认最多显示的行数，避免结果串太长。</summary>
    public const int MaxRenderRows = 40;

    /// <summary>把 lines 轴解析成行数；all 表示撞到 8MB / 20 万行上限为止。</summary>
    public static int ParseLines(string raw)
    {
        if (raw.Length == 0 || string.Equals(raw, "all", StringComparison.OrdinalIgnoreCase))
            return MaxLines;
        return int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) && parsed > 0
            ? Math.Min(parsed, MaxLines)
            : 500;
    }

    /// <summary>把用户给出的取值对齐到声明过的选项，未命中时用兜底值。</summary>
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

    /// <summary>路径里出现 .. 片段即视为穿越尝试：这类目标一律拒绝。</summary>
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

    /// <summary>当前时间戳，用于生成不重名的导出/归档文件名。</summary>
    public static string Stamp()
        => DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);

    /// <summary>最新的启动器日志；找不到时回落到实例 latest.log。</summary>
    public static string NewestLog()
    {
        foreach (var file in LogReader.LauncherLogs())
        {
            if (File.Exists(file))
                return file;
        }

        foreach (var file in AllLogs())
        {
            if (File.Exists(file))
                return file;
        }

        return "";
    }

    /// <summary>启动器日志 + 各实例 latest.log（去重、新的在前）。</summary>
    public static IReadOnlyList<string> AllLogs()
    {
        var list = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var file in LogReader.LauncherLogs())
        {
            if (seen.Add(file))
                list.Add(file);
        }

        try
        {
            if (Directory.Exists(Runtime.LogDir))
            {
                foreach (var file in Directory.EnumerateFiles(Runtime.LogDir, "*.log", SearchOption.TopDirectoryOnly))
                {
                    if (seen.Add(file))
                        list.Add(file);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // 日志目录不可读：只用启动器日志索引的结果
        }

        try
        {
            if (Directory.Exists(Runtime.InstancesDir))
            {
                foreach (var dir in Directory.EnumerateDirectories(Runtime.InstancesDir))
                {
                    var candidate = Path.Combine(dir, "logs", "latest.log");
                    if (File.Exists(candidate) && seen.Add(candidate))
                        list.Add(candidate);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // 实例目录不可读：忽略实例日志
        }

        return list
            .OrderByDescending(LastWrite)
            .ToList();
    }

    /// <summary>按 file 参数定位日志：留空取最新，相对路径先按 logs 再按 instances 解析。</summary>
    public static bool TryResolveLog(string raw, out string path, out string error)
    {
        path = "";
        error = "";

        if (raw.Length == 0)
        {
            var newest = NewestLog();
            if (newest.Length == 0)
            {
                error = "没有找到任何日志文件，请用 file 参数指定一份";
                return false;
            }

            path = newest;
            return true;
        }

        if (HasTraversal(raw))
        {
            error = "日志路径包含 .. 片段，已拒绝：" + raw;
            return false;
        }

        var candidates = new List<string>();
        if (Path.IsPathRooted(raw))
        {
            candidates.Add(raw);
        }
        else
        {
            candidates.Add(Path.Combine(Runtime.LogDir, raw));
            candidates.Add(Path.Combine(Runtime.InstancesDir, raw));
            candidates.Add(raw);
        }

        foreach (var candidate in candidates)
        {
            try
            {
                if (File.Exists(candidate))
                {
                    path = Path.GetFullPath(candidate);
                    return true;
                }
            }
            catch (Exception ex) when (ex is IOException or ArgumentException or NotSupportedException)
            {
                // 非法路径：继续试下一个候选
            }
        }

        error = "日志文件不存在：" + raw;
        return false;
    }

    /// <summary>
    /// 只读日志尾部：从文件末尾倒推一段字节（≤8MB），再切出最后 maxLines 行。
    /// truncated 表示有内容没读到（文件太大或行数被截断）。
    /// </summary>
    public static IReadOnlyList<string> ReadTailBounded(string path, int maxLines, out bool truncated)
    {
        truncated = false;
        var lines = new List<string>();

        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        var length = stream.Length;
        var window = Math.Min(length, MaxInMemoryBytes);
        var start = length - window;
        if (start > 0)
            truncated = true;

        stream.Seek(start, SeekOrigin.Begin);
        using var reader = new StreamReader(stream, Encoding.UTF8, true, 8192, true);
        while (reader.ReadLine() is { } line)
        {
            if (lines.Count >= MaxLines)
            {
                truncated = true;
                break;
            }

            lines.Add(line);
        }

        // 从中间切进文件时第一条多半是半行，丢掉更干净
        if (start > 0 && lines.Count > 0)
            lines.RemoveAt(0);

        if (lines.Count > maxLines)
        {
            truncated = true;
            lines.RemoveRange(0, lines.Count - maxLines);
        }

        return lines;
    }

    /// <summary>
    /// 从头流式读取：读到 maxLines 行或撞上 8MB 就停，不会整文件进内存。
    /// </summary>
    public static IReadOnlyList<string> ReadHeadBounded(string path, int maxLines, out bool truncated)
    {
        truncated = false;
        var lines = new List<string>();
        long bytes = 0;

        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var reader = new StreamReader(stream, Encoding.UTF8, true, 8192, true);
        while (reader.ReadLine() is { } line)
        {
            bytes += Encoding.UTF8.GetByteCount(line) + 1;
            if (bytes > MaxInMemoryBytes || lines.Count >= maxLines)
            {
                truncated = true;
                break;
            }

            lines.Add(line);
        }

        return lines;
    }

    /// <summary>逐行流式枚举（带字节预算），供内容检索这类只需要一次扫描的场景使用。</summary>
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

    /// <summary>去掉 ANSI 颜色/控制序列，保证命令行与 Markdown 里不带乱码。</summary>
    public static string StripAnsi(string text)
    {
        if (text.IndexOf('\u001b', StringComparison.Ordinal) < 0)
            return text;

        var builder = new StringBuilder(text.Length);
        var index = 0;
        while (index < text.Length)
        {
            var ch = text[index];
            if (ch != '\u001b')
            {
                builder.Append(ch);
                index++;
                continue;
            }

            index++;
            if (index >= text.Length)
                break;

            if (text[index] == '[')
            {
                index++;
                while (index < text.Length && !(text[index] >= '@' && text[index] <= '~'))
                    index++;
                if (index < text.Length)
                    index++;
            }
            else
            {
                index++;
            }
        }

        return builder.ToString();
    }

    /// <summary>行级别：fatal / error / warn / info / debug / trace，识别不出返回空串。</summary>
    public static string LevelOf(string line)
    {
        if (line.Length == 0)
            return "";

        if (Has(line, "FATAL"))
            return "fatal";
        if (Has(line, "ERROR") || Has(line, "SEVERE") || Has(line, "EXCEPTION"))
            return "error";
        if (Has(line, "WARN"))
            return "warn";
        if (Has(line, "INFO"))
            return "info";
        if (Has(line, "DEBUG"))
            return "debug";
        if (Has(line, "TRACE"))
            return "trace";
        return "";
    }

    /// <summary>级别排序权重：越大越严重，未知为 -1。</summary>
    public static int LevelRank(string level)
    {
        return level switch
        {
            "fatal" => 5,
            "error" => 4,
            "warn" => 3,
            "info" => 2,
            "debug" => 1,
            "trace" => 0,
            _ => -1,
        };
    }

    /// <summary>level 轴是否命中；all 表示全要，error 同时包含 fatal。</summary>
    public static bool LevelHit(string wanted, string actual)
    {
        if (wanted == "all")
            return true;
        if (wanted == "error")
            return actual is "error" or "fatal";
        return string.Equals(wanted, actual, StringComparison.Ordinal);
    }

    /// <summary>堆栈帧判定：Java 的 at / Caused by / ... N more，以及带制表符缩进的续行。</summary>
    public static bool LooksLikeStack(string line)
    {
        var trimmed = line.TrimStart();
        if (trimmed.Length == 0)
            return false;
        return trimmed.StartsWith("at ", StringComparison.Ordinal)
            || trimmed.StartsWith("Caused by:", StringComparison.Ordinal)
            || trimmed.StartsWith("... ", StringComparison.Ordinal)
            || trimmed.StartsWith("Suppressed:", StringComparison.Ordinal)
            || trimmed.StartsWith("\tat ", StringComparison.Ordinal)
            || line.StartsWith('\t');
    }

    /// <summary>plain / glob / regex 三种匹配方式。</summary>
    public static bool MatchText(string line, string pattern, string mode, bool caseSensitive,
        StringComparison comparison)
    {
        if (pattern.Length == 0)
            return true;

        if (mode == "regex")
        {
            try
            {
                var options = RegexOptions.CultureInvariant;
                if (!caseSensitive)
                    options |= RegexOptions.IgnoreCase;
                return Regex.IsMatch(line, pattern, options, TimeSpan.FromSeconds(1));
            }
            catch (ArgumentException)
            {
                return false;
            }
            catch (RegexMatchTimeoutException)
            {
                return false;
            }
        }

        if (mode == "glob")
            return Wildcard(line, pattern, caseSensitive);

        return line.Contains(pattern, comparison);
    }

    /// <summary>迭代式通配匹配：支持 * 与 ?，不做回溯递归。</summary>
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

    /// <summary>正则是否可用：非法表达式在调用前就报错，别等逐行匹配才发现。</summary>
    public static bool IsValidRegex(string pattern)
    {
        try
        {
            _ = new Regex(pattern, RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
            return true;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    /// <summary>行内容去噪：时间戳、数字、十六进制统一替换，便于把同类错误聚到一起。</summary>
    public static string Normalize(string line)
    {
        var builder = new StringBuilder(line.Length);
        foreach (var ch in line)
        {
            if (char.IsDigit(ch))
            {
                if (builder.Length > 0 && builder[^1] != '#')
                    builder.Append('#');
            }
            else
            {
                builder.Append(ch);
            }
        }

        return builder.ToString().Trim();
    }

    /// <summary>把行内容压到固定长度，避免单行撑爆消息。</summary>
    public static string Clip(string line, int max)
    {
        if (max <= 0 || line.Length <= max)
            return line;
        return line[..(max - 1)] + "…";
    }

    /// <summary>取一批条目的简报文本。</summary>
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

    /// <summary>把行集合渲染成 txt / json / csv / md 四种形态之一。</summary>
    public static string Render(string format, string title, IReadOnlyList<string> headers,
        IReadOnlyList<IReadOnlyList<string>> rows, int maxRows)
    {
        var limit = maxRows <= 0 ? MaxRenderRows : maxRows;
        var shown = new List<IReadOnlyList<string>>();
        for (var i = 0; i < rows.Count && i < limit; i++)
            shown.Add(rows[i]);

        var hidden = rows.Count - shown.Count;
        var builder = new StringBuilder();

        switch (format)
        {
            case "json":
                builder.Append("{\"title\":").Append(Quote(title)).Append(",\"rows\":[");
                for (var i = 0; i < shown.Count; i++)
                {
                    if (i > 0)
                        builder.Append(',');
                    builder.Append('{');
                    for (var c = 0; c < headers.Count; c++)
                    {
                        if (c > 0)
                            builder.Append(',');
                        var value = c < shown[i].Count ? shown[i][c] : "";
                        builder.Append(Quote(headers[c])).Append(':').Append(Quote(value));
                    }

                    builder.Append('}');
                }

                builder.Append(']');
                if (hidden > 0)
                    builder.Append(",\"hidden\":").Append(hidden.ToString(CultureInfo.InvariantCulture));
                builder.Append(",\"total\":").Append(rows.Count.ToString(CultureInfo.InvariantCulture));
                builder.Append('}');
                break;

            case "csv":
                builder.AppendLine(string.Join(",", headers.Select(QuoteCsv)));
                foreach (var row in shown)
                    builder.AppendLine(string.Join(",", row.Select(QuoteCsv)));
                if (hidden > 0)
                    builder.Append("（另有 ").Append(hidden.ToString(CultureInfo.InvariantCulture)).AppendLine(" 行未显示）");
                break;

            case "md":
                builder.Append("# ").AppendLine(title);
                builder.AppendLine();
                builder.Append('|').Append(string.Join("|", headers)).AppendLine("|");
                builder.Append('|').Append(string.Join("|", headers.Select(_ => " --- "))).AppendLine("|");
                foreach (var row in shown)
                    builder.Append('|').Append(string.Join("|", row.Select(Cell))).AppendLine("|");
                if (hidden > 0)
                    builder.AppendLine().Append("（另有 ").Append(hidden.ToString(CultureInfo.InvariantCulture)).AppendLine(" 行未显示）");
                break;

            default:
                builder.AppendLine(title);
                builder.Append("列：").AppendLine(string.Join(" | ", headers));
                for (var i = 0; i < shown.Count; i++)
                {
                    builder.Append(i + 1).Append(". ");
                    builder.AppendLine(string.Join(" | ", shown[i].Select(Cell)));
                }

                if (hidden > 0)
                    builder.Append("（另有 ").Append(hidden.ToString(CultureInfo.InvariantCulture)).AppendLine(" 行未显示）");
                break;
        }

        return builder.ToString().TrimEnd();
    }

    /// <summary>JSON 字符串转义。</summary>
    public static string Quote(string raw)
    {
        var builder = new StringBuilder(raw.Length + 2);
        builder.Append('"');
        foreach (var ch in raw)
        {
            switch (ch)
            {
                case '"':
                    builder.Append("\\\"");
                    break;
                case '\\':
                    builder.Append("\\\\");
                    break;
                case '\n':
                    builder.Append("\\n");
                    break;
                case '\r':
                    builder.Append("\\r");
                    break;
                case '\t':
                    builder.Append("\\t");
                    break;
                default:
                    if (ch < ' ')
                        builder.Append("\\u").Append(((int)ch).ToString("x4", CultureInfo.InvariantCulture));
                    else
                        builder.Append(ch);
                    break;
            }
        }

        builder.Append('"');
        return builder.ToString();
    }

    /// <summary>CSV 字段转义：含分隔符或引号时整体加引号。</summary>
    private static string QuoteCsv(string field)
    {
        var needs = field.IndexOfAny(new[] { ',', '"', '\n', '\r' }) >= 0;
        if (!needs)
            return field;
        return '"' + field.Replace("\"", "\"\"", StringComparison.Ordinal) + '"';
    }

    /// <summary>Markdown 单元格转义：竖线与换行会破坏表格。</summary>
    private static string Cell(string field)
        => field.Replace("|", "\\|", StringComparison.Ordinal)
                .Replace("\r", "", StringComparison.Ordinal)
                .Replace("\n", " ", StringComparison.Ordinal);

    /// <summary>文件最后写入时间；读不到时当最小值处理。</summary>
    private static DateTime LastWrite(string path)
    {
        try
        {
            return File.GetLastWriteTimeUtc(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return DateTime.MinValue;
        }
    }

    private static bool Has(string line, string token)
        => line.Contains(token, StringComparison.OrdinalIgnoreCase);

    private static bool SameChar(char a, char b, bool caseSensitive)
    {
        if (caseSensitive)
            return a == b;
        return char.ToLowerInvariant(a) == char.ToLowerInvariant(b);
    }
}
