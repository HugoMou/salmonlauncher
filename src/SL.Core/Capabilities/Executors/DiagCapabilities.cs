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
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using SL.Core.Instances;
using SL.Core.Java;
using SL.Core.Logging;
using SL.Core.Tools;

namespace SL.Core.Capabilities.Executors;

/// <summary>
/// 诊断域执行器：崩溃规则、日志扫描、系统/Java/磁盘信息、报告生成、日志导出、规则重置。
/// 只读为主；唯一会写盘的是报告与日志导出，全部落在 数据目录\reports。
/// </summary>
public sealed class DiagCapabilities : IExecutor
{
    /// <inheritdoc />
    public string Group => "diagnostics";

    /// <inheritdoc />
    public IEnumerable<CapabilityDescriptor> Describe()
    {
        yield return new CapabilityDescriptor(
            "diag.crashRules",
            Group,
            "查看崩溃规则",
            "列出内置崩溃规则（正则 + 说明），共 " + DiagCrashRuleCatalog.Count + " 条。",
            CapabilityRisk.Safe,
            Array.Empty<CapabilityParam>());

        yield return new CapabilityDescriptor(
            "diag.scanLog",
            Group,
            "扫描日志规则",
            "扫描实例或启动器日志，按内置规则找出可诊断的问题。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id（留空=最近一份启动器日志）"),
                CapabilityParam.Choice("level", new[] { "all", "error", "warn" }, "all", "只扫描的日志级别"),
            });

        yield return new CapabilityDescriptor(
            "diag.systemInfo",
            Group,
            "系统信息",
            "OS / CPU / 内存 / 磁盘的一次性快照。",
            CapabilityRisk.Safe,
            Array.Empty<CapabilityParam>());

        yield return new CapabilityDescriptor(
            "diag.javaInfo",
            Group,
            "Java 信息",
            "扫描本机可用 Java（版本 / 发行方 / 架构），不启动进程。",
            CapabilityRisk.Safe,
            Array.Empty<CapabilityParam>());

        yield return new CapabilityDescriptor(
            "diag.diskInfo",
            Group,
            "磁盘剩余",
            "列出各磁盘的总量、剩余与可用比例，并给出空间不足提醒。",
            CapabilityRisk.Safe,
            Array.Empty<CapabilityParam>());

        yield return new CapabilityDescriptor(
            "diag.buildReport",
            Group,
            "生成诊断报告",
            "把环境、实例、Java、磁盘与日志状态汇总成报告文件。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Choice("format", new[] { "txt", "json" }, "txt", "报告格式"),
            });

        yield return new CapabilityDescriptor(
            "diag.exportLog",
            Group,
            "导出日志",
            "把启动器日志复制到 reports 目录，便于打包反馈。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Choice("scope", new[] { "latest", "all" }, "latest", "导出范围"),
            });

        yield return new CapabilityDescriptor(
            "diag.clearRules",
            Group,
            "重置崩溃规则",
            "删除自定义规则覆盖与诊断缓存，恢复为内置规则表。",
            CapabilityRisk.Destructive,
            Array.Empty<CapabilityParam>());
    }

    /// <inheritdoc />
    public async Task<CapabilityResult> ExecuteAsync(CapabilityContext context)
    {
        try
        {
            return await DispatchAsync(context).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return CapabilityResult.Fail("DIAG_CANCELLED", "诊断操作已取消");
        }
        catch (Exception ex)
        {
            AppLog.Warn("Diag", $"{context.CapabilityId} 执行失败：{ex.Message}");
            return CapabilityResult.Fail("DIAG_EXCEPTION", "诊断执行失败：" + ex.Message);
        }
    }

    private Task<CapabilityResult> DispatchAsync(CapabilityContext context)
    {
        return context.CapabilityId.ToLowerInvariant() switch
        {
            "diag.crashrules" => Task.FromResult(ListRules()),
            "diag.scanlog" => Task.FromResult(ScanLog(context)),
            "diag.systeminfo" => Task.FromResult(SystemInfo()),
            "diag.javainfo" => JavaInfoAsync(context),
            "diag.diskinfo" => Task.FromResult(DiskInfo()),
            "diag.buildreport" => BuildReportAsync(context),
            "diag.exportlog" => Task.FromResult(ExportLog(context)),
            "diag.clearrules" => Task.FromResult(ClearRules(context)),
            _ => Task.FromResult(CapabilityResult.Fail("CAP_UNSUPPORTED", "未实现：" + context.CapabilityId)),
        };
    }

    // ------------------------------------------------------------ 规则

    private static CapabilityResult ListRules()
    {
        var builder = new StringBuilder();
        foreach (var rule in DiagCrashRuleCatalog.Catalog)
            builder.AppendLine(DiagCrashRuleCatalog.Summarize(rule));

        var head = string.Join("、", DiagCrashRuleCatalog.Catalog.Take(6).Select(rule => rule.Title));
        return CapabilityResult.Success(
            $"内置崩溃规则 {DiagCrashRuleCatalog.Count} 条（{head} 等），每条含正则签名与修复建议");
    }

    private static CapabilityResult ClearRules(CapabilityContext context)
    {
        var diagnosticsDir = Path.Combine(Boot.Runtime.Root, "diagnostics");
        var customRules = Path.Combine(diagnosticsDir, "crash-rules.custom.json");

        var hasCustom = File.Exists(customRules);
        var caches = new List<string>();
        if (Directory.Exists(diagnosticsDir))
        {
            foreach (var file in Directory.EnumerateFiles(diagnosticsDir, "*.json", SearchOption.AllDirectories))
            {
                if (!file.Equals(customRules, StringComparison.OrdinalIgnoreCase))
                    caches.Add(file);
            }
        }

        if (context.DryRun)
        {
            return CapabilityResult.Planned(
                $"将重置崩溃规则：删除自定义规则 {(hasCustom ? 1 : 0)} 个、诊断缓存 {caches.Count} 个，" +
                $"保留内置 {DiagCrashRuleCatalog.Count} 条规则");
        }

        var removed = new List<string>();
        var busy = 0;

        if (hasCustom)
        {
            try
            {
                File.Delete(customRules);
                removed.Add(customRules);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                busy++;
            }
        }

        foreach (var file in caches)
        {
            try
            {
                File.Delete(file);
                removed.Add(file);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                busy++;
            }
        }

        if (Directory.Exists(diagnosticsDir)
            && !Directory.EnumerateFileSystemEntries(diagnosticsDir).Any())
        {
            try
            {
                Directory.Delete(diagnosticsDir);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                busy++;
            }
        }

        var tail = busy > 0 ? $"，{busy} 个文件被占用已跳过" : "";
        return CapabilityResult.Success(
            $"崩溃规则已重置：删除 {removed.Count} 个文件{tail}，内置 {DiagCrashRuleCatalog.Count} 条规则生效",
            removed);
    }

    // ------------------------------------------------------------ 日志

    private static CapabilityResult ScanLog(CapabilityContext context)
    {
        var instanceId = context.Get("instanceId");
        var level = context.Get("level", "all").ToLowerInvariant();

        string file;
        string scope;

        if (instanceId.Length > 0)
        {
            if (!Directory.Exists(InstanceRegistry.InstanceDirOf(instanceId)))
                return CapabilityResult.Fail("DIAG_NO_INSTANCE", "实例不存在：" + instanceId);

            var latest = LogReader.LatestInstanceLog(instanceId);
            if (latest is null)
                return CapabilityResult.Fail("DIAG_NO_LOG", $"实例 {instanceId} 还没有运行日志；先启动一次游戏");
            file = latest;
            scope = "实例 " + instanceId;
        }
        else
        {
            var logs = LogReader.LauncherLogs();
            if (logs.Count == 0)
                return CapabilityResult.Fail("DIAG_NO_LOG", "还没有启动器日志可以扫描");
            file = logs[0];
            scope = "启动器日志";
        }

        var tail = LogReader.ReadTail(file, 8000);
        if (tail is null)
            return CapabilityResult.Fail("DIAG_LOG_UNREADABLE", "日志暂时无法读取：" + Path.GetFileName(file));

        var selected = tail.Lines.Where(line => MatchesLevel(line, level)).ToList();
        var text = string.Join("\n", selected);
        var hits = DiagCrashRuleCatalog.Match(text);

        if (hits.Count == 0)
        {
            return CapabilityResult.Success(
                $"{scope}（{Path.GetFileName(file)}）：共 {tail.Lines.Count} 行，" +
                $"按 {LevelName(level)} 筛选后 {selected.Count} 行，未命中内置崩溃规则");
        }

        var top = hits.Take(4).Select(hit => hit.Title + "×" + hit.Count);
        return CapabilityResult.Success(
            $"{scope}（{Path.GetFileName(file)}）：共 {tail.Lines.Count} 行，筛选后 {selected.Count} 行，" +
            $"命中 {hits.Count} 条规则：{string.Join("；", top)}。建议：{hits[0].Suggestion}");
    }

    private static bool MatchesLevel(string line, string level)
    {
        return level switch
        {
            "error" => IsErrorLine(line),
            "warn" => IsWarnLine(line),
            _ => true,
        };
    }

    private static bool IsErrorLine(string line)
        => line.Contains("[ERROR]", StringComparison.Ordinal)
           || line.Contains("/ERROR]", StringComparison.Ordinal)
           || line.Contains("[FATAL]", StringComparison.Ordinal)
           || line.Contains("/FATAL]", StringComparison.Ordinal);

    private static bool IsWarnLine(string line)
        => line.Contains("[WARN]", StringComparison.Ordinal)
           || line.Contains("/WARN]", StringComparison.Ordinal);

    private static string LevelName(string level)
        => level switch
        {
            "error" => "仅错误",
            "warn" => "仅警告",
            _ => "全部级别",
        };

    // ------------------------------------------------------------ 环境信息

    private static CapabilityResult SystemInfo()
    {
        var os = RuntimeInformation.OSDescription;
        var architecture = RuntimeInformation.OSArchitecture.ToString();
        var cpu = Environment.GetEnvironmentVariable("PROCESSOR_IDENTIFIER");
        if (string.IsNullOrWhiteSpace(cpu))
            cpu = "未知型号";

        var totalAvailable = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes;
        var parts = new List<string>
        {
            "系统：" + os + "（" + architecture + "）",
            "CPU：" + cpu.Trim() + " × " + Environment.ProcessorCount,
            "可用内存：" + ToolFileScan.Human(totalAvailable),
            "当前占用：" + ToolFileScan.Human(Environment.WorkingSet),
            ".NET：" + Environment.Version + " / 启动器：" + Boot.Runtime.AppVersion,
            "数据目录：" + Boot.Runtime.Root,
        };

        var drive = ToolFileScan.DriveOf(Boot.Runtime.Root);
        if (drive is { } info)
        {
            parts.Add("系统盘 " + info.Name + " 剩余 " + ToolFileScan.Human(info.FreeBytes)
                      + " / 共 " + ToolFileScan.Human(info.TotalBytes));
        }

        return CapabilityResult.Success(string.Join(" | ", parts));
    }

    private static async Task<CapabilityResult> JavaInfoAsync(CapabilityContext context)
    {
        var installs = await JavaScan.ScanAsync(context.Cancellation).ConfigureAwait(false);
        var javaHome = Environment.GetEnvironmentVariable("JAVA_HOME");

        if (installs.Count == 0)
        {
            var home = string.IsNullOrWhiteSpace(javaHome) ? "未设置" : javaHome.Trim();
            return CapabilityResult.Success("未扫描到本地 Java（启动时会按需自动下载 Temurin）；JAVA_HOME=" + home);
        }

        var best = installs[0];
        var detail = string.Join("；", installs
            .Take(5)
            .Select(install => install.VersionText + " / " + install.Vendor + " / " + install.Architecture));

        return CapabilityResult.Success(
            $"Java {installs.Count} 个，最高 {best.VersionText}（{best.Vendor} / {best.Architecture}）：" + detail);
    }

    private static CapabilityResult DiskInfo()
    {
        var drives = ToolFileScan.Drives();
        if (drives.Count == 0)
            return CapabilityResult.Fail("DIAG_NO_DRIVE", "没有可读的磁盘信息");

        var parts = new List<string>();
        long minFree = long.MaxValue;
        string minName = "";

        foreach (var drive in drives)
        {
            var percent = drive.TotalBytes > 0
                ? drive.FreeBytes * 100.0 / drive.TotalBytes
                : 0;
            parts.Add($"{drive.Name} 剩余 {ToolFileScan.Human(drive.FreeBytes)} / 共 {ToolFileScan.Human(drive.TotalBytes)}"
                      + "（" + percent.ToString("0", CultureInfo.InvariantCulture) + "% 可用）");

            if (drive.FreeBytes < minFree)
            {
                minFree = drive.FreeBytes;
                minName = drive.Name;
            }
        }

        var warning = minFree < 2L * 1024 * 1024 * 1024
            ? $"；{minName} 剩余不足 2 GB，建议先清理临时文件与重复文件"
            : "";

        return CapabilityResult.Success($"磁盘 {drives.Count} 个：" + string.Join("；", parts) + warning);
    }

    // ------------------------------------------------------------ 报告

    private static async Task<CapabilityResult> BuildReportAsync(CapabilityContext context)
    {
        var format = context.Get("format", "txt").ToLowerInvariant();
        if (format is not ("txt" or "json"))
            return CapabilityResult.Fail("DIAG_BAD_FORMAT", "报告格式只支持 txt / json，收到：" + format);

        var path = Path.Combine(DiagReportWriter.ReportsDir, "build-report-" + DiagReportWriter.Stamp() + "." + format);

        if (context.DryRun)
            return CapabilityResult.Planned("将生成 " + format + " 诊断报告到 " + path);

        var instanceDirs = InstanceDirectories();
        var logs = LogReader.LauncherLogs();
        var java = await JavaScan.ScanAsync(context.Cancellation).ConfigureAwait(false);
        var drives = ToolFileScan.Drives();
        var now = DateTimeOffset.Now;

        var rows = new List<DiagReportInstance>();
        var issueTotal = 0;
        foreach (var dir in instanceDirs.Take(20))
        {
            context.Cancellation.ThrowIfCancellationRequested();
            var id = Path.GetFileName(dir);
            var issues = InstanceRegistry.CheckHealth(id)
                .Count(finding => finding.Level != HealthLevel.Info);
            issueTotal += issues;
            rows.Add(new DiagReportInstance(id, File.Exists(Path.Combine(dir, "versions", id + ".jar")), issues));
        }

        string content;
        if (format == "json")
        {
            var payload = new
            {
                generatedAt = now.ToString("O", CultureInfo.InvariantCulture),
                launcher = Boot.Runtime.AppVersion,
                runtime = Environment.Version.ToString(),
                os = RuntimeInformation.OSDescription,
                architecture = RuntimeInformation.OSArchitecture.ToString(),
                dataRoot = Boot.Runtime.Root,
                instances = rows.Select(row => new
                {
                    id = row.Id,
                    hasCore = row.HasCore,
                    issues = row.Issues,
                }).ToList(),
                java = new
                {
                    count = java.Count,
                    best = java.Count > 0 ? java[0].VersionText : "",
                    vendor = java.Count > 0 ? java[0].Vendor : "",
                },
                drives = drives.Select(drive => new
                {
                    name = drive.Name,
                    totalBytes = drive.TotalBytes,
                    freeBytes = drive.FreeBytes,
                }).ToList(),
                crashRules = DiagCrashRuleCatalog.Count,
                logs = logs.Select(Path.GetFileName).ToList(),
            };

            content = JsonSerializer.Serialize(payload, new JsonSerializerOptions { WriteIndented = true });
        }
        else
        {
            var builder = new StringBuilder();
            builder.AppendLine("SalmonLauncher 诊断报告");
            builder.AppendLine("生成时间：" + now.ToString("yyyy-MM-dd HH:mm:ss zzz", CultureInfo.InvariantCulture));
            builder.AppendLine("启动器版本：" + Boot.Runtime.AppVersion + " / .NET " + Environment.Version);
            builder.AppendLine("运行环境：" + RuntimeInformation.OSDescription + "（" + RuntimeInformation.OSArchitecture + "）");
            builder.AppendLine("数据目录：" + Boot.Runtime.Root);
            builder.AppendLine();
            builder.AppendLine("[实例] 共 " + instanceDirs.Count + " 个，非提示级问题 " + issueTotal + " 个");
            foreach (var row in rows)
            {
                builder.AppendLine("- " + row.Id + "  " + (row.HasCore ? "核心文件在" : "缺少核心 jar")
                                   + "  问题 " + row.Issues + " 个");
            }

            if (rows.Count == 0)
                builder.AppendLine("- 还没有安装任何实例");
            if (instanceDirs.Count > rows.Count)
                builder.AppendLine("- 其余 " + (instanceDirs.Count - rows.Count) + " 个实例未列入（只列前 20 个）");
            builder.AppendLine();
            builder.AppendLine("[Java] " + (java.Count == 0
                ? "未扫描到本地 Java"
                : java.Count + " 个，最高 " + java[0].VersionText + "（" + java[0].Vendor + " / " + java[0].Architecture + "）"));
            builder.AppendLine("[日志] " + logs.Count + " 个"
                               + (logs.Count > 0 ? "，最新 " + Path.GetFileName(logs[0]) : ""));
            builder.AppendLine("[磁盘] " + (drives.Count == 0
                ? "无"
                : string.Join("；", drives.Select(drive =>
                    drive.Name + " 剩余 " + ToolFileScan.Human(drive.FreeBytes) + " / 共 " + ToolFileScan.Human(drive.TotalBytes)))));
            builder.AppendLine("[规则] 内置崩溃规则 " + DiagCrashRuleCatalog.Count + " 条");
            content = builder.ToString();
        }

        DiagReportWriter.WriteTo(path, content);

        var name = Path.GetFileName(path);
        return CapabilityResult.Success($"已生成 {format} 诊断报告 reports/{name}（实例 {instanceDirs.Count} 个）", new[] { path });
    }

    private static CapabilityResult ExportLog(CapabilityContext context)
    {
        var scope = context.Get("scope", "latest").ToLowerInvariant();
        var logs = LogReader.LauncherLogs();
        if (logs.Count == 0)
            return CapabilityResult.Fail("DIAG_NO_LOG", "还没有可导出的启动器日志");

        var picked = scope == "all" ? logs.ToList() : new List<string> { logs[0] };
        var directoryName = "logs-" + DiagReportWriter.Stamp();
        var targetDir = Path.Combine(DiagReportWriter.ReportsDir, directoryName);

        if (context.DryRun)
            return CapabilityResult.Planned($"将导出 {picked.Count} 个日志到 {targetDir}");

        Directory.CreateDirectory(targetDir);

        var copied = new List<string>();
        var bytes = 0L;
        foreach (var file in picked)
        {
            context.Cancellation.ThrowIfCancellationRequested();
            var destination = Path.Combine(targetDir, Path.GetFileName(file));
            File.Copy(file, destination, overwrite: true);
            try
            {
                bytes += new FileInfo(destination).Length;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // 大小统计失败不影响导出结果
            }

            copied.Add(destination);
        }

        return CapabilityResult.Success(
            $"已导出 {copied.Count} 个日志（{ToolFileScan.Human(bytes)}）到 reports/{directoryName}",
            copied);
    }

    /// <summary>实例目录列表（按名字排序）；目录即实例，不要求核心 jar 存在。</summary>
    private static List<string> InstanceDirectories()
    {
        var root = Boot.Runtime.InstancesDir;
        var list = new List<string>();
        if (!Directory.Exists(root))
            return list;

        try
        {
            list.AddRange(Directory.EnumerateDirectories(root));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return list;
        }

        return list.OrderBy(item => item, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>报告里的一行实例信息。</summary>
    private sealed record DiagReportInstance(string Id, bool HasCore, int Issues);
}
