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
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace SL.Core.Capabilities.Executors;

/// <summary>
/// 下载队列的文本形态：txt / json / csv。
/// 导出与导入共用同一套字段名，保证「导出 → 改 → 导入」能闭环。
/// </summary>
internal static class DownloadFormat
{
    private const string CsvHeader =
        "id,name,state,kind,priority,bytesTotal,bytesReceived,attempts,sha1,url,targetPath,error";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>按格式渲染队列。</summary>
    public static string Items(IReadOnlyList<DownloadItem> items, string format, bool verbose)
        => format.ToLowerInvariant() switch
        {
            "json" => ItemsJson(items, verbose),
            "csv" => ItemsCsv(items, verbose),
            _ => ItemsTxt(items, verbose),
        };

    /// <summary>格式对应的文件扩展名。</summary>
    public static string Extension(string format) => format.ToLowerInvariant() switch
    {
        "json" => "json",
        "csv" => "csv",
        _ => "txt",
    };

    // ------------------------------------------------------------ 渲染

    private static string ItemsTxt(IReadOnlyList<DownloadItem> items, bool verbose)
    {
        var text = new StringBuilder();
        foreach (var item in items)
        {
            var line = item.Id + "  " + DownloadQueueStore.StateText(item.State) + "  " + item.Name
                       + "  " + item.SizeText;

            if (verbose)
            {
                line += "  优先级 " + item.Priority.ToString(CultureInfo.InvariantCulture)
                        + "  尝试 " + item.Attempts.ToString(CultureInfo.InvariantCulture)
                        + "  " + item.Kind;
                if (item.Sha1.Length > 0)
                    line += "  sha1 " + item.Sha1;
                if (item.Error.Length > 0)
                    line += "  错误 " + item.Error;
            }

            text.AppendLine(line);
        }

        return text.ToString().TrimEnd();
    }

    private static string ItemsJson(IReadOnlyList<DownloadItem> items, bool verbose)
        => JsonSerializer.Serialize(new
        {
            total = items.Count,
            items = items.Select(item => new
            {
                id = item.Id,
                name = item.Name,
                state = item.State.ToString().ToLowerInvariant(),
                kind = item.Kind,
                priority = item.Priority,
                bytesTotal = item.BytesTotal,
                bytesReceived = item.BytesReceived,
                attempts = verbose ? item.Attempts : 0,
                sha1 = verbose ? item.Sha1 : "",
                url = item.Url,
                targetPath = item.TargetPath,
                error = verbose ? item.Error : "",
            }),
        }, JsonOptions);

    private static string ItemsCsv(IReadOnlyList<DownloadItem> items, bool verbose)
    {
        var text = new StringBuilder();
        text.AppendLine(CsvHeader);
        foreach (var item in items)
        {
            text.AppendLine(string.Join(",",
                new[]
                {
                    item.Id, item.Name, item.State.ToString().ToLowerInvariant(), item.Kind,
                    item.Priority.ToString(CultureInfo.InvariantCulture),
                    item.BytesTotal.ToString(CultureInfo.InvariantCulture),
                    item.BytesReceived.ToString(CultureInfo.InvariantCulture),
                    verbose ? item.Attempts.ToString(CultureInfo.InvariantCulture) : "0",
                    verbose ? item.Sha1 : "",
                    item.Url, item.TargetPath, verbose ? item.Error : "",
                }.Select(CsvField)));
        }

        return text.ToString().TrimEnd();
    }

    private static string CsvField(string value)
        => value.IndexOfAny(new[] { ',', '"', '\n', '\r' }) >= 0
            ? "\"" + value.Replace("\"", "\"\"") + "\""
            : value;

    // ------------------------------------------------------------ 解析（导入）

    /// <summary>按格式解析导入文本；无法识别的行被跳过，结构不合法抛 <see cref="InvalidDataException"/>。</summary>
    public static List<DownloadItem> Parse(string text, string format)
    {
        var items = format.ToLowerInvariant() switch
        {
            "json" => ParseJson(text),
            "csv" => ParseCsv(text),
            _ => ParseTxt(text),
        };

        return items.Where(item => item.Url.Length > 0 || item.TargetPath.Length > 0).ToList();
    }

    private static List<DownloadItem> ParseJson(string text)
    {
        using var doc = JsonDocument.Parse(text);
        var root = doc.RootElement;

        JsonElement array;
        if (root.ValueKind == JsonValueKind.Array)
            array = root;
        else if (root.TryGetProperty("items", out var list) && list.ValueKind == JsonValueKind.Array)
            array = list;
        else
            throw new InvalidDataException("JSON 中没有 items 数组");

        var items = new List<DownloadItem>();
        foreach (var node in array.EnumerateArray())
        {
            if (node.ValueKind != JsonValueKind.Object)
                continue;

            var item = new DownloadItem
            {
                Id = ReadString(node, "id"),
                Name = ReadString(node, "name"),
                Url = ReadString(node, "url"),
                TargetPath = ReadString(node, "targetPath"),
                Kind = Default(ReadString(node, "kind"), "mods"),
                Sha1 = ReadString(node, "sha1"),
                Error = ReadString(node, "error"),
                Priority = ReadInt(node, "priority", DownloadPolicy.NormalPriority),
                BytesTotal = ReadLong(node, "bytesTotal", -1),
                BytesReceived = ReadLong(node, "bytesReceived", 0),
                Attempts = ReadInt(node, "attempts", 0),
            };

            item.State = DownloadQueueStore.ParseState(ReadString(node, "state")) ?? DownloadItemState.Pending;
            items.Add(item);
        }

        return items;
    }

    private static List<DownloadItem> ParseCsv(string text)
    {
        var lines = text.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        if (lines.Length == 0)
            throw new InvalidDataException("CSV 为空");

        var header = SplitCsvLine(lines[0]);
        var index = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < header.Count; i++)
            index[header[i].Trim().Trim('"')] = i;

        if (!index.ContainsKey("url") && !index.ContainsKey("targetPath"))
            throw new InvalidDataException("CSV 缺少 url 或 targetPath 列");

        var items = new List<DownloadItem>();
        for (var line = 1; line < lines.Length; line++)
        {
            var fields = SplitCsvLine(lines[line]);
            string Field(string name)
            {
                return index.TryGetValue(name, out var position) && position < fields.Count
                    ? fields[position]
                    : "";
            }

            var item = new DownloadItem
            {
                Id = Field("id"),
                Name = Field("name"),
                Url = Field("url"),
                TargetPath = Field("targetPath"),
                Kind = Default(Field("kind"), "mods"),
                Sha1 = Field("sha1"),
                Error = Field("error"),
                Priority = ParseInt(Field("priority"), DownloadPolicy.NormalPriority),
                BytesTotal = ParseLong(Field("bytesTotal"), -1),
                Attempts = ParseInt(Field("attempts"), 0),
            };

            item.State = DownloadQueueStore.ParseState(Field("state")) ?? DownloadItemState.Pending;
            items.Add(item);
        }

        return items;
    }

    private static List<DownloadItem> ParseTxt(string text)
    {
        var items = new List<DownloadItem>();
        foreach (var line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var trimmed = line.Trim();
            if (trimmed.Length == 0 || trimmed.StartsWith('#'))
                continue;

            var parts = trimmed.Split(',', StringSplitOptions.TrimEntries);
            items.Add(new DownloadItem
            {
                Name = parts.Length > 2 ? parts[2] : Path.GetFileName(parts[0]),
                Url = parts[0],
                TargetPath = parts.Length > 1 ? parts[1] : "",
            });
        }

        return items;
    }

    private static List<string> SplitCsvLine(string line)
    {
        var fields = new List<string>();
        var current = new StringBuilder();
        var quoted = false;

        for (var i = 0; i < line.Length; i++)
        {
            var ch = line[i];
            if (quoted)
            {
                if (ch == '"' && i + 1 < line.Length && line[i + 1] == '"')
                {
                    current.Append('"');
                    i++;
                }
                else if (ch == '"')
                {
                    quoted = false;
                }
                else
                {
                    current.Append(ch);
                }

                continue;
            }

            if (ch == '"')
            {
                quoted = true;
                continue;
            }

            if (ch == ',')
            {
                fields.Add(current.ToString());
                current.Clear();
                continue;
            }

            if (ch is '\r' or '\n')
                continue;

            current.Append(ch);
        }

        fields.Add(current.ToString());
        return fields;
    }

    private static string Default(string value, string fallback) => value.Length == 0 ? fallback : value;

    private static int ParseInt(string value, int fallback)
        => int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) ? parsed : fallback;

    private static long ParseLong(string value, long fallback)
        => long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) ? parsed : fallback;

    private static string ReadString(JsonElement node, string name)
        => node.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? ""
            : "";

    private static int ReadInt(JsonElement node, string name, int fallback)
        => node.TryGetProperty(name, out var value) && value.TryGetInt32(out var parsed) ? parsed : fallback;

    private static long ReadLong(JsonElement node, string name, long fallback)
        => node.TryGetProperty(name, out var value) && value.TryGetInt64(out var parsed) ? parsed : fallback;
}
