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

namespace SL.Core.Capabilities.Executors;

/// <summary>
/// 报告落盘助手：诊断报告、日志导出、功能点清单、自检结果全部写到 数据目录\reports。
/// 文件名只由本类拼装并做字符白名单过滤，外部参数不会把写入引到 reports 之外。
/// </summary>
public static class DiagReportWriter
{
    /// <summary>报告目录：数据目录下的 reports。</summary>
    public static string ReportsDir => Path.Combine(Boot.Runtime.Root, "reports");

    /// <summary>把任意字符串压成安全的文件名片段：只留字母数字与 - _ .，其它替换成 -。</summary>
    public static string Sanitize(string raw, string fallback)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return fallback;

        var builder = new StringBuilder(raw.Length);
        foreach (var ch in raw.Trim())
        {
            if (char.IsLetterOrDigit(ch) || ch is '-' or '_' or '.')
                builder.Append(ch);
            else
                builder.Append('-');
        }

        var text = builder.ToString().Trim('.', '-');
        if (text.Length == 0)
            return fallback;

        return text.Length > 60 ? text[..60] : text;
    }

    /// <summary>本地时间戳，用于生成不重名的报告文件名。</summary>
    public static string Stamp()
        => DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);

    /// <summary>拼一个报告路径（不创建目录）。</summary>
    public static string PathFor(string prefix, string extension)
        => Path.Combine(ReportsDir, Sanitize(prefix, "report") + "-" + Stamp() + "." + extension.TrimStart('.'));

    /// <summary>写一份报告并返回完整路径（自动建 reports 目录，UTF-8 无 BOM）。</summary>
    public static string Write(string prefix, string extension, string content)
    {
        var path = PathFor(prefix, extension);
        WriteTo(path, content);
        return path;
    }

    /// <summary>写到指定路径（自动建父目录）。</summary>
    public static void WriteTo(string path, string content)
    {
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);
        File.WriteAllText(path, content, new UTF8Encoding(false));
    }

    /// <summary>在 reports 下建一个子目录并返回路径。</summary>
    public static string SubDirectory(string name)
    {
        var dir = Path.Combine(ReportsDir, Sanitize(name, "export"));
        Directory.CreateDirectory(dir);
        return dir;
    }
}
