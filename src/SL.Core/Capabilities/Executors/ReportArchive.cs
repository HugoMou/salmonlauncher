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
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace SL.Core.Capabilities.Executors;

/// <summary>磁盘上的一份报告。</summary>
/// <param name="Path">完整路径</param>
/// <param name="Name">文件名</param>
/// <param name="Format">扩展名（txt / json / md / html）</param>
/// <param name="SizeBytes">字节数</param>
/// <param name="ModifiedAt">最后修改时间</param>
/// <param name="Title">首行标题（取不到时用文件名）</param>
public sealed record ReportFile(
    string Path,
    string Name,
    string Format,
    long SizeBytes,
    DateTimeOffset ModifiedAt,
    string Title);

/// <summary>报告里的一个章节。</summary>
/// <param name="Name">章节名（overview / system / log / rules / stats）</param>
/// <param name="Body">章节正文</param>
public sealed record ReportSection(string Name, string Body);

/// <summary>
/// 报告仓库助手：reports 目录枚举、文件名清洗、章节拼装、脱敏与系统信息采集。
/// 所有写入都只落在 数据目录\reports 之内，外部参数无法把写入引到别处。
/// </summary>
public static class ReportArchive
{
    /// <summary>章节起始标记前缀，报告正文里靠它切分章节。</summary>
    public const string SectionPrefix = "[[SL-SECTION:";

    /// <summary>章节结束标记（可选，缺省表示到下一个标记或文件末尾）。</summary>
    public const string SectionEnd = "[[SL-SECTION:END]]";

    private const int DefaultReadLimit = 2 * 1024 * 1024;

    /// <summary>脱敏级别轴。</summary>
    public static readonly string[] RedactValues = { "none", "basic", "full" };

    /// <summary>报告格式轴。</summary>
    public static readonly string[] FormatValues = { "txt", "json", "md", "html" };

    /// <summary>排序轴。</summary>
    public static readonly string[] SortValues = { "time", "name", "size" };

    /// <summary>条数上限轴。</summary>
    public static readonly string[] LimitValues = { "10", "50", "200" };

    /// <summary>小节上限轴。</summary>
    public static readonly string[] SmallLimitValues = { "20", "100" };

    private static readonly string[] KnownFormats = { "txt", "json", "md", "html" };

    private static readonly RegexOptions PatternOptions =
        RegexOptions.Compiled | RegexOptions.CultureInvariant;

    private static readonly Regex UserPathPattern = new(
        @"([A-Za-z]:[\\/]+Users[\\/]+)([^\\/\s""']+)", PatternOptions | RegexOptions.IgnoreCase);

    private static readonly Regex EmailPattern = new(
        @"[A-Za-z0-9._%+-]+@[A-Za-z0-9.-]+\.[A-Za-z]{2,}", PatternOptions);

    private static readonly Regex Ipv4Pattern = new(
        @"\b\d{1,3}(\.\d{1,3}){3}\b", PatternOptions);

    private static readonly Regex SecretPattern = new(
        @"(?i)\b(access[_-]?token|refresh[_-]?token|bearer|password|passwd|api[_-]?key|secret|authorization)\b\s*[=:]\s*\S+",
        PatternOptions);

    private static readonly Regex UuidPattern = new(
        @"\b[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}\b", PatternOptions);

    private static readonly Regex MacPattern = new(
        @"\b([0-9A-Fa-f]{2}[:-]){5}[0-9A-Fa-f]{2}\b", PatternOptions);

    private static readonly Regex LongHexPattern = new(
        @"\b[0-9a-fA-F]{24,}\b", PatternOptions);

    /// <summary>报告目录：数据目录下的 reports。</summary>
    public static string Dir => Path.Combine(Boot.Runtime.Root, "reports");

    /// <summary>备份目录：reports\.backup（脱敏与删除前的原样副本）。</summary>
    public static string BackupDir => Path.Combine(Dir, ".backup");

    /// <summary>确认目录存在。</summary>
    public static string EnsureDir()
    {
        Directory.CreateDirectory(Dir);
        return Dir;
    }

    /// <summary>枚举报告；<paramref name="nested"/> 为 true 时连子目录里的导出也一并列出。</summary>
    public static IReadOnlyList<ReportFile> List(bool nested)
    {
        Directory.CreateDirectory(Dir);
        var option = nested ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly;
        var list = new List<ReportFile>();

        foreach (var path in Directory.EnumerateFiles(Dir, "*", option))
        {
            var format = FormatOf(path);
            if (!KnownFormats.Contains(format))
                continue;
            if (path.Contains(Path.DirectorySeparatorChar + ".backup" + Path.DirectorySeparatorChar,
                    StringComparison.OrdinalIgnoreCase))
                continue;

            var info = new FileInfo(path);
            list.Add(new ReportFile(path, info.Name, format, info.Length,
                new DateTimeOffset(info.LastWriteTime), ReadTitle(path, info.Name)));
        }

        return list.OrderByDescending(r => r.ModifiedAt).ToList();
    }

    /// <summary>最近一份报告。</summary>
    public static ReportFile? Latest()
    {
        var all = List(false);
        return all.Count > 0 ? all[0] : null;
    }

    /// <summary>取扩展名（小写，不含点）。</summary>
    public static string FormatOf(string path)
        => Path.GetExtension(path).TrimStart('.').ToLowerInvariant();

    /// <summary>把任意字符串压成安全文件名：只留字母数字与 - _ .。</summary>
    public static string Sanitize(string raw, string fallback)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return fallback;

        var builder = new StringBuilder(raw.Length);
        foreach (var ch in raw.Trim())
            builder.Append(char.IsLetterOrDigit(ch) || ch is '-' or '_' or '.' ? ch : '-');

        var text = builder.ToString().Trim('.', '-');
        if (text.Length == 0)
            return fallback;
        return text.Length > 60 ? text[..60] : text;
    }

    /// <summary>本地时间戳。</summary>
    public static string Stamp()
        => DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);

    /// <summary>拼一个不重名的报告路径（不创建文件）。</summary>
    public static string NewPath(string prefix, string format)
    {
        Directory.CreateDirectory(Dir);
        var stem = Sanitize(prefix, "report") + "-" + Stamp();
        var candidate = Path.Combine(Dir, stem + "." + NormalizeFormat(format));
        for (var i = 2; File.Exists(candidate) && i < 100; i++)
            candidate = Path.Combine(Dir, stem + "-" + i.ToString(CultureInfo.InvariantCulture) + "." + NormalizeFormat(format));
        return candidate;
    }

    /// <summary>把格式串折成受支持的四种之一。</summary>
    public static string NormalizeFormat(string format)
    {
        var value = (format ?? "").Trim().TrimStart('.').ToLowerInvariant();
        return KnownFormats.Contains(value) ? value : "txt";
    }

    /// <summary>
    /// 把用户给的报告名解析成 reports 目录内的真实路径；找不到或越界都返回 null。
    /// 支持：完整文件名、去掉扩展名的名字、名字前缀。
    /// </summary>
    public static string? Resolve(string nameOrPath)
    {
        var wanted = (nameOrPath ?? "").Trim();
        if (wanted.Length == 0)
            return null;

        Directory.CreateDirectory(Dir);

        if (Path.IsPathRooted(wanted) && File.Exists(wanted))
            return InsideDir(wanted) ? Path.GetFullPath(wanted) : null;

        var direct = Path.Combine(Dir, wanted);
        if (File.Exists(direct) && InsideDir(direct))
            return Path.GetFullPath(direct);

        var trimmed = wanted.TrimEnd('.');
        foreach (var format in KnownFormats)
        {
            var withFormat = Path.Combine(Dir, trimmed + "." + format);
            if (File.Exists(withFormat) && InsideDir(withFormat))
                return Path.GetFullPath(withFormat);
        }

        var prefixHit = Directory.EnumerateFiles(Dir, "*", SearchOption.TopDirectoryOnly)
            .Where(p => KnownFormats.Contains(FormatOf(p)))
            .OrderByDescending(File.GetLastWriteTime)
            .FirstOrDefault(p => Path.GetFileName(p).StartsWith(trimmed, StringComparison.OrdinalIgnoreCase));

        return prefixHit is null || !InsideDir(prefixHit) ? null : Path.GetFullPath(prefixHit);
    }

    /// <summary>判断路径是否落在 reports 目录内。</summary>
    public static bool InsideDir(string path)
    {
        var full = Path.GetFullPath(path);
        var root = Path.GetFullPath(Dir).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        return full.StartsWith(root, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>读文本（共享读，最多读 <paramref name="maxChars"/> 个字符）。</summary>
    public static string ReadText(string path, int maxChars, out bool truncated)
    {
        truncated = false;
        var limit = maxChars <= 0 ? DefaultReadLimit : maxChars;

        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);

        var buffer = new char[limit + 1];
        var total = 0;
        while (total < buffer.Length)
        {
            var read = reader.Read(buffer, total, buffer.Length - total);
            if (read <= 0)
                break;
            total += read;
        }

        if (total > limit)
        {
            truncated = true;
            total = limit;
        }

        return new string(buffer, 0, total);
    }

    /// <summary>写文本（自动建父目录，UTF-8 无 BOM）。</summary>
    public static void WriteText(string path, string content)
    {
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);
        File.WriteAllText(path, content, new UTF8Encoding(false));
    }

    /// <summary>备份一份文件到 reports\.backup，返回备份路径。</summary>
    public static string Backup(string path)
    {
        Directory.CreateDirectory(BackupDir);
        var target = Path.Combine(BackupDir,
            Sanitize(Path.GetFileNameWithoutExtension(path), "report") + "-" + Stamp() + Path.GetExtension(path) + ".bak");
        File.Copy(path, target, overwrite: true);
        return target;
    }

    /// <summary>按级别脱敏：none 原样，basic 遮住用户名/邮箱/IP/口令，full 再遮 UUID、MAC 与长十六进制串。</summary>
    public static string Redact(string text, string level)
    {
        if (string.IsNullOrEmpty(text))
            return "";

        var value = (level ?? "").Trim().ToLowerInvariant();
        if (value is "none" or "")
            return text;

        var result = text;
        result = UserPathPattern.Replace(result, "$1***");
        result = EmailPattern.Replace(result, "***@***");
        result = Ipv4Pattern.Replace(result, "***.***.***.***");
        result = SecretPattern.Replace(result, "$1=***");

        if (value == "full")
        {
            result = UuidPattern.Replace(result, "********-****-****-****-************");
            result = MacPattern.Replace(result, "**:**:**:**:**:**");
            result = LongHexPattern.Replace(result, "***");
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (home.Length > 3)
                result = result.Replace(home, "<用户目录>", StringComparison.OrdinalIgnoreCase);
        }

        return result;
    }

    /// <summary>HTML 转义。</summary>
    public static string HtmlEscape(string text)
    {
        if (string.IsNullOrEmpty(text))
            return "";

        return text
            .Replace("&", "&amp;", StringComparison.Ordinal)
            .Replace("<", "&lt;", StringComparison.Ordinal)
            .Replace(">", "&gt;", StringComparison.Ordinal)
            .Replace("\"", "&quot;", StringComparison.Ordinal);
    }

    /// <summary>字节数的可读写法。</summary>
    public static string SizeText(long bytes)
    {
        if (bytes < 1024)
            return bytes.ToString(CultureInfo.InvariantCulture) + " B";
        if (bytes < 1024 * 1024)
            return (bytes / 1024.0).ToString("0.0", CultureInfo.InvariantCulture) + " KB";
        return (bytes / (1024.0 * 1024.0)).ToString("0.0", CultureInfo.InvariantCulture) + " MB";
    }

    /// <summary>
    /// 采集系统信息。detail 为 minimal / basic / full，includeEnv 决定是否带上少量环境变量。
    /// 结果按 redact 级别脱敏后再返回。
    /// </summary>
    public static string SystemInfo(string detail, bool includeEnv, string redact)
    {
        var level = (detail ?? "basic").Trim().ToLowerInvariant();
        var lines = new List<string>
        {
            "启动器：" + Boot.Runtime.AppName + " " + Boot.Runtime.AppVersion,
            "采集时间：" + DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss zzz", CultureInfo.InvariantCulture),
            "系统：" + RuntimeInformation.OSDescription + "（" + RuntimeInformation.OSArchitecture + "）",
            "运行时：.NET " + Environment.Version.ToString(),
        };

        if (level is "basic" or "full")
        {
            lines.Add("机器名：" + Environment.MachineName);
            lines.Add("处理器：" + Environment.ProcessorCount.ToString(CultureInfo.InvariantCulture) + " 逻辑核心");
            lines.Add("数据目录：" + Boot.Runtime.Root);
            lines.Add("进程架构：" + RuntimeInformation.ProcessArchitecture);
        }

        if (level == "full")
        {
            var memory = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes;
            if (memory > 0)
                lines.Add("可用内存：" + SizeText(memory));
            lines.Add("时区：" + TimeZoneInfo.Local.Id);
            lines.Add("区域：" + CultureInfo.CurrentCulture.Name);
            try
            {
                using var process = Process.GetCurrentProcess();
                lines.Add("进程工作集：" + SizeText(process.WorkingSet64));
            }
            catch (Exception)
            {
                // 采集工作集失败不影响报告，跳过即可。
            }
        }

        if (includeEnv)
        {
            foreach (var name in new[] { "JAVA_HOME", "OS", "PROCESSOR_ARCHITECTURE", "TEMP" })
            {
                var value = Environment.GetEnvironmentVariable(name);
                if (!string.IsNullOrWhiteSpace(value))
                    lines.Add(name + "：" + RuleLibrary.Clip(value, 160));
            }
        }

        return Redact(string.Join(Environment.NewLine, lines), redact);
    }

    /// <summary>章节起始标记行。</summary>
    public static string SectionMarker(string name) => SectionPrefix + name + "]]";

    /// <summary>把章节列表渲染成目标格式的正文。</summary>
    public static string Render(string format, string title, IReadOnlyList<ReportSection> sections)
    {
        var kind = NormalizeFormat(format);

        switch (kind)
        {
            case "json":
            {
                var payload = new
                {
                    title,
                    generatedAt = DateTimeOffset.Now.ToString("O", CultureInfo.InvariantCulture),
                    launcherVersion = Boot.Runtime.AppVersion,
                    sections = sections.Select(s => new { name = s.Name, body = s.Body }).ToArray(),
                };
                return JsonSerializer.Serialize(payload, new JsonSerializerOptions { WriteIndented = true });
            }

            case "md":
            {
                var builder = new StringBuilder();
                builder.Append("# ").Append(title).Append(Environment.NewLine).Append(Environment.NewLine);
                foreach (var section in sections)
                {
                    builder.Append("## ").Append(section.Name).Append(Environment.NewLine).Append(Environment.NewLine);
                    builder.Append(section.Body).Append(Environment.NewLine).Append(Environment.NewLine);
                }

                return builder.ToString();
            }

            case "html":
            {
                var builder = new StringBuilder();
                builder.Append("<!DOCTYPE html><html lang=\"zh-CN\"><head><meta charset=\"utf-8\">")
                    .Append("<title>").Append(HtmlEscape(title)).Append("</title></head><body>")
                    .Append("<h1>").Append(HtmlEscape(title)).Append("</h1>");
                foreach (var section in sections)
                {
                    builder.Append("<h2>").Append(HtmlEscape(section.Name)).Append("</h2>")
                        .Append("<pre>").Append(HtmlEscape(section.Body)).Append("</pre>");
                }

                return builder.Append("</body></html>").ToString();
            }

            default:
            {
                var builder = new StringBuilder();
                builder.Append(title).Append(Environment.NewLine);
                builder.Append(new string('=', Math.Min(60, Math.Max(8, title.Length)))).Append(Environment.NewLine);
                foreach (var section in sections)
                {
                    builder.Append(Environment.NewLine).Append(SectionMarker(section.Name)).Append(Environment.NewLine);
                    builder.Append(section.Body).Append(Environment.NewLine);
                }

                return builder.ToString();
            }
        }
    }

    /// <summary>从报告正文里切出章节；无法切分时返回空列表。</summary>
    public static IReadOnlyList<ReportSection> ParseSections(string text)
    {
        var result = new List<ReportSection>();
        if (string.IsNullOrEmpty(text))
            return result;

        var lines = text.Replace("\r\n", "\n").Split('\n');
        string? current = null;
        var body = new StringBuilder();

        foreach (var line in lines)
        {
            var trimmed = line.Trim();
            if (trimmed.StartsWith(SectionPrefix, StringComparison.Ordinal)
                && trimmed.EndsWith("]]", StringComparison.Ordinal))
            {
                if (current is not null)
                    result.Add(new ReportSection(current, body.ToString().Trim()));
                var name = trimmed[SectionPrefix.Length..^2].Trim();
                current = name.Length == 0 || name.Equals("END", StringComparison.OrdinalIgnoreCase) ? null : name;
                body.Clear();
                continue;
            }

            if (current is not null)
                body.AppendLine(line);
        }

        if (current is not null)
            result.Add(new ReportSection(current, body.ToString().Trim()));

        return result;
    }

    /// <summary>章节名的中文显示。</summary>
    public static string SectionLabel(string name) => name.ToLowerInvariant() switch
    {
        "overview" => "概览",
        "system" => "系统信息",
        "log" => "日志摘要",
        "rules" => "规则命中",
        "stats" => "统计",
        _ => name,
    };

    private static string ReadTitle(string path, string fallback)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
            for (var i = 0; i < 8; i++)
            {
                var line = reader.ReadLine();
                if (line is null)
                    break;
                var trimmed = line.Trim().TrimStart('#', '=', '-', ' ').Trim();
                if (trimmed.Length == 0)
                    continue;
                if (trimmed.StartsWith(SectionPrefix, StringComparison.Ordinal))
                    continue;
                return trimmed.Length > 80 ? trimmed[..80] : trimmed;
            }
        }
        catch (Exception)
        {
            // 读标题失败就退回文件名：报告列表不能因此整体失败。
        }

        return fallback;
    }
}
