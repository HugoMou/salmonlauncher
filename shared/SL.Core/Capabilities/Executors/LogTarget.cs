// 供 LogCapabilities 使用的实例日志定位与解析辅助。
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using SL.Core.Capabilities;
using SL.Core.Instances;

namespace SL.Core.Capabilities.Executors;

/// <summary>
/// 日志域公共底座：把「实例 id / 显式文件路径」统一解析成真实日志文件，
/// 并提供行读取、时间戳解析、崩溃报告定位等能力。
/// 任何读取都受 <see cref="LogSupport.MaxInMemoryBytes"/> 约束。
/// </summary>
internal static class LogTarget
{
    /// <summary>一个已解析的日志目标。</summary>
    /// <param name="Path">日志文件绝对路径</param>
    /// <param name="InstanceId">归属实例 id；显式文件可能为空</param>
    /// <param name="Label">给人看的名字</param>
    internal sealed record Resolved(string Path, string InstanceId, string Label);

    /// <summary>把参数解析成日志文件；优先用 file，其次用 instanceId 的 latest.log。</summary>
    internal static CapabilityResult? TryResolve(
        CapabilityContext context, out Resolved target, out string error)
    {
        target = new Resolved("", "", "");
        error = "";

        var raw = context.Get("file").Trim();
        if (raw.Length > 0)
        {
            if (!LogSupport.TryResolveLog(raw, out var direct, out var directError))
            {
                error = directError;
                return CapabilityResult.Fail("LOG_NOT_FOUND", directError);
            }

            target = new Resolved(direct, "", Path.GetFileName(direct));
            return null;
        }

        var instanceId = context.Get("instanceId").Trim();
        if (instanceId.Length == 0)
            instanceId = InstanceRegistry.Latest()?.InstanceId ?? "";

        if (instanceId.Length == 0)
        {
            error = "既没有给 file，也找不到可用实例";
            return CapabilityResult.Fail("LOG_NO_INSTANCE", error);
        }

        var logDir = Path.Combine(InstanceRegistry.InstanceDirOf(instanceId), "logs");
        var latest = Path.Combine(logDir, "latest.log");
        if (!File.Exists(latest))
        {
            var any = Directory.Exists(logDir)
                ? Directory.EnumerateFiles(logDir, "*.log")
                    .OrderByDescending(File.GetLastWriteTimeUtc)
                    .FirstOrDefault()
                : null;
            if (any is null)
            {
                error = "实例 " + instanceId + " 没有日志文件：" + logDir;
                return CapabilityResult.Fail("LOG_NOT_FOUND", error);
            }

            latest = any;
        }

        target = new Resolved(latest, instanceId, Path.GetFileName(latest));
        return null;
    }

    /// <summary>解析实例 id（缺省取最近实例）。</summary>
    internal static string InstanceOf(CapabilityContext context)
    {
        var instanceId = context.Get("instanceId").Trim();
        return instanceId.Length > 0 ? instanceId : InstanceRegistry.Latest()?.InstanceId ?? "";
    }

    /// <summary>实例的 logs 目录。</summary>
    internal static string LogDirOf(string instanceId)
        => Path.Combine(InstanceRegistry.InstanceDirOf(instanceId), "logs");

    /// <summary>实例的 crash-reports 目录。</summary>
    internal static string CrashDirOf(string instanceId)
        => Path.Combine(InstanceRegistry.InstanceDirOf(instanceId), "crash-reports");

    /// <summary>收集实例全部日志文件（含轮转归档）。</summary>
    internal static IReadOnlyList<string> AllLogsOf(string instanceId)
    {
        var dir = LogDirOf(instanceId);
        if (!Directory.Exists(dir))
            return Array.Empty<string>();

        try
        {
            return Directory.EnumerateFiles(dir, "*.log*", SearchOption.TopDirectoryOnly)
                .OrderByDescending(File.GetLastWriteTimeUtc)
                .ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Array.Empty<string>();
        }
    }

    /// <summary>读整份日志；超限则只读尾部。</summary>
    internal static IReadOnlyList<string> ReadLines(string path, int maxLines, out bool truncated)
        => LogSupport.ReadTailBounded(path, maxLines <= 0 ? LogSupport.MaxLines : maxLines, out truncated);

    /// <summary>日志行里的时间戳；没有则返回 null。</summary>
    internal static DateTimeOffset? TimeOf(string line)
    {
        var slice = line.Length > 23 ? line[..23] : line;
        if (DateTime.TryParseExact(slice, "yyyy-MM-dd HH:mm:ss",
                CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var exact))
            return new DateTimeOffset(exact);

        var match = Regex.Match(line, @"\d{4}-\d{2}-\d{2}[ T]\d{2}:\d{2}:\d{2}");
        if (match.Success && DateTime.TryParse(match.Value, CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeLocal, out var loose))
            return new DateTimeOffset(loose);

        return null;
    }

    /// <summary>体积文本。</summary>
    internal static string SizeText(long bytes)
    {
        if (bytes < 1024)
            return bytes.ToString(CultureInfo.InvariantCulture) + " B";
        if (bytes < 1024L * 1024L)
            return (bytes / 1024.0).ToString("0.0", CultureInfo.InvariantCulture) + " KB";
        if (bytes < 1024L * 1024L * 1024L)
            return (bytes / (1024.0 * 1024.0)).ToString("0.00", CultureInfo.InvariantCulture) + " MB";
        return (bytes / (1024.0 * 1024.0 * 1024.0)).ToString("0.00", CultureInfo.InvariantCulture) + " GB";
    }

    /// <summary>把内容包成 zip；返回 zip 路径。</summary>
    internal static string ZipFiles(IEnumerable<(string Source, string Entry)> files, string zipPath)
    {
        var dir = Path.GetDirectoryName(zipPath);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        if (File.Exists(zipPath))
            File.Delete(zipPath);

        using var archive = ZipFile.Open(zipPath, ZipArchiveMode.Create);
        foreach (var (source, entry) in files)
        {
            if (!File.Exists(source))
                continue;
            archive.CreateEntryFromFile(source, entry, CompressionLevel.Optimal);
        }

        return zipPath;
    }

    /// <summary>把一段文本写成文件（UTF-8 无 BOM）。</summary>
    internal static string WriteText(string path, string text)
    {
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);
        File.WriteAllText(path, text, new UTF8Encoding(false));
        return path;
    }

    /// <summary>日志导出根目录。</summary>
    internal static string ExportDir
        => Path.Combine(Boot.Runtime.Root, "logs", "exports");

    /// <summary>日志归档根目录。</summary>
    internal static string ArchiveDir
        => Path.Combine(Boot.Runtime.Root, "logs", "archives");

    /// <summary>按格式渲染一张表。</summary>
    internal static string Table(string format, string title,
        IReadOnlyList<string> headers, IReadOnlyList<IReadOnlyList<string>> rows)
    {
        return format.ToLowerInvariant() switch
        {
            "json" => Json(title, headers, rows),
            "csv" => Csv(headers, rows),
            "md" => Markdown(title, headers, rows),
            _ => Text(title, headers, rows),
        };
    }

    private static string Json(string title, IReadOnlyList<string> headers,
        IReadOnlyList<IReadOnlyList<string>> rows)
    {
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer, new JsonWriterOptions { Indented = true }))
        {
            writer.WriteStartObject();
            writer.WriteString("title", title);
            writer.WriteNumber("count", rows.Count);
            writer.WriteStartArray("rows");
            foreach (var row in rows)
            {
                writer.WriteStartObject();
                for (var i = 0; i < headers.Count && i < row.Count; i++)
                    writer.WriteString(headers[i], row[i]);
                writer.WriteEndObject();
            }
            writer.WriteEndArray();
            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(buffer.ToArray());
    }

    private static string Csv(IReadOnlyList<string> headers, IReadOnlyList<IReadOnlyList<string>> rows)
    {
        var builder = new StringBuilder();
        builder.AppendLine(string.Join(",", headers.Select(Escape)));
        foreach (var row in rows)
            builder.AppendLine(string.Join(",", row.Select(Escape)));
        return builder.ToString();
    }

    private static string Escape(string value)
        => value.Contains(',') || value.Contains('"') || value.Contains('\n')
            ? "\"" + value.Replace("\"", "\"\"", StringComparison.Ordinal) + "\""
            : value;

    private static string Markdown(string title, IReadOnlyList<string> headers,
        IReadOnlyList<IReadOnlyList<string>> rows)
    {
        var builder = new StringBuilder();
        builder.AppendLine("## " + title);
        builder.AppendLine();
        builder.AppendLine("| " + string.Join(" | ", headers) + " |");
        builder.AppendLine("| " + string.Join(" | ", headers.Select(_ => "---")) + " |");
        foreach (var row in rows)
            builder.AppendLine("| " + string.Join(" | ", row.Select(Cell)) + " |");
        return builder.ToString();
    }

    private static string Cell(string value) => value.Replace("|", "\\|", StringComparison.Ordinal);

    private static string Text(string title, IReadOnlyList<string> headers,
        IReadOnlyList<IReadOnlyList<string>> rows)
    {
        var builder = new StringBuilder();
        builder.AppendLine(title);
        if (rows.Count == 0)
        {
            builder.Append("（无数据）");
            return builder.ToString();
        }

        var widths = new int[headers.Count];
        for (var i = 0; i < headers.Count; i++)
        {
            widths[i] = Display(headers[i]);
            foreach (var row in rows)
                widths[i] = Math.Max(widths[i], Display(i < row.Count ? row[i] : ""));
        }

        for (var i = 0; i < headers.Count; i++)
        {
            builder.Append(Pad(headers[i], widths[i]));
            builder.Append(i == headers.Count - 1 ? "" : "  ");
        }
        builder.AppendLine();
        for (var i = 0; i < headers.Count; i++)
        {
            builder.Append(new string('-', widths[i]));
            builder.Append(i == headers.Count - 1 ? "" : "  ");
        }

        foreach (var row in rows)
        {
            builder.AppendLine();
            for (var i = 0; i < headers.Count; i++)
            {
                builder.Append(Pad(i < row.Count ? row[i] : "", widths[i]));
                builder.Append(i == headers.Count - 1 ? "" : "  ");
            }
        }

        return builder.ToString();
    }

    private static string Pad(string value, int width)
        => value + new string(' ', Math.Max(0, width - Display(value)));

    private static int Display(string value)
    {
        var width = 0;
        foreach (var ch in value)
            width += ch > 0x2E80 ? 2 : 1;
        return width;
    }
}