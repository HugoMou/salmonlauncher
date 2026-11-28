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
using SL.Core.Launch;

namespace SL.Core.Capabilities.Executors;

/// <summary>
/// Java 环境域执行器：环境自检（JAVA_HOME / PATH / 磁盘扫描）与按游戏版本推荐运行时。
/// 两者都是只读操作，不修改系统环境变量。
/// </summary>
public sealed class JavaEnvCapabilities : IExecutor
{
    /// <inheritdoc />
    public string Group => "java";

    /// <inheritdoc />
    public IEnumerable<CapabilityDescriptor> Describe()
    {
        yield return new CapabilityDescriptor(
            "java.envCheck",
            Group,
            "Java 环境自检",
            "检查 JAVA_HOME、PATH 与磁盘上的 Java，给出可执行的修复提示。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Bool("requirePath", true, "PATH 中没有 java 时判定为失败"),
                CapabilityParam.Bool("scanDisk", true, "附带磁盘扫描"),
                CapabilityParam.Choice("detail", new[] { "brief", "full" }, "full", "输出详细程度"),
                CapabilityParam.Choice("format", new[] { "text", "json" }, "text", "输出格式"),
                CapabilityParam.Choice("depth", new[] { "basic", "deep" }, "basic", "deep 额外读取 release 文件"),
            });

        yield return new CapabilityDescriptor(
            "java.recommend",
            Group,
            "按版本推荐 Java",
            "根据游戏版本推断所需主版本，并给出本机最合适的运行时。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("gameVersion", true, "游戏版本 id（如 1.20.1、1.21.4-fabric）"),
                CapabilityParam.Choice("detail", new[] { "brief", "full" }, "full", "输出详细程度"),
                CapabilityParam.Bool("includeCandidates", true, "列出全部候选运行时"),
                CapabilityParam.Choice("fallback", new[] { "exact", "nearest" }, "nearest", "没有精确版本时是否降级"),
                CapabilityParam.Choice("format", new[] { "text", "json" }, "text", "输出格式"),
                CapabilityParam.Bool("includeRequired", true, "显示按版本推断出的所需主版本"),
            });
    }

    /// <inheritdoc />
    public async Task<CapabilityResult> ExecuteAsync(CapabilityContext context)
    {
        context.Cancellation.ThrowIfCancellationRequested();

        try
        {
            var id = context.CapabilityId.ToLowerInvariant();
            return id switch
            {
                "java.envcheck" => await EnvCheckAsync(context).ConfigureAwait(false),
                "java.recommend" => Recommend(context),
                _ => CapabilityResult.Fail("CAP_UNSUPPORTED", "未实现：" + context.CapabilityId),
            };
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            Logging.AppLog.Error("JavaCapabilities", ex);
            return CapabilityResult.Fail("JAVA_EXCEPTION", "Java 环境检查失败：" + ex.Message);
        }
    }

    // ------------------------------------------------------------ java.envCheck

    private static async Task<CapabilityResult> EnvCheckAsync(CapabilityContext context)
    {
        var requirePath = context.GetBool("requirePath", true);
        var scanDisk = context.GetBool("scanDisk", true);
        var detail = context.Get("detail", "full");
        var format = context.Get("format", "text");
        var deep = context.Get("depth", "basic") == "deep";

        var javaHome = (Environment.GetEnvironmentVariable("JAVA_HOME") ?? "").Trim();
        var homeExe = javaHome.Length == 0 ? "" : SafeCombine(javaHome, "bin", "java.exe");
        var homeOk = homeExe.Length > 0 && File.Exists(homeExe);

        var pathHits = new List<string>();
        var pathValue = Environment.GetEnvironmentVariable("PATH") ?? "";
        foreach (var segment in pathValue.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            var exe = SafeCombine(segment.Trim().Trim('"'), "java.exe");
            if (exe.Length > 0 && File.Exists(exe))
                pathHits.Add(exe);
        }
        var pathOk = pathHits.Count > 0;

        var detected = scanDisk ? JavaRuntime.Detect() : Array.Empty<JavaRuntimeInfo>();

        IReadOnlyList<SL.Core.Java.JavaInstall> scanned = Array.Empty<SL.Core.Java.JavaInstall>();
        if (deep)
        {
            try
            {
                scanned = await SL.Core.Java.JavaScan.ScanAsync(context.Cancellation).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                Logging.AppLog.Warn("JavaCapabilities", "深度扫描失败：" + ex.Message);
            }
        }

        if (requirePath && !pathOk)
            return CapabilityResult.Fail(
                "JAVA_ENV_PATH_MISSING",
                "PATH 中找不到 java.exe；可安装 Java 后把 bin 目录加入 PATH，或直接用 java.download 下载到数据目录");

        if (detected.Count == 0 && !homeOk && !pathOk)
            return CapabilityResult.Fail(
                "JAVA_ENV_MISSING",
                "系统中没有可用的 Java：JAVA_HOME 未设置、PATH 中没有 java，磁盘也未扫描到运行时");

        if (format == "json")
        {
            var builder = new StringBuilder();
            builder.Append("{\"javaHome\":\"").Append(JavaRuntimeProbe.Json(javaHome))
                .Append("\",\"javaHomeOk\":").Append(homeOk ? "true" : "false")
                .Append(",\"pathHits\":").Append(pathHits.Count)
                .Append(",\"detected\":").Append(detected.Count)
                .Append(",\"deep\":[");

            for (var i = 0; i < scanned.Count; i++)
            {
                if (i > 0)
                    builder.Append(',');
                var install = scanned[i];
                builder.Append("{\"home\":\"").Append(JavaRuntimeProbe.Json(install.HomePath))
                    .Append("\",\"version\":\"").Append(JavaRuntimeProbe.Json(install.VersionText))
                    .Append("\",\"vendor\":\"").Append(JavaRuntimeProbe.Json(install.Vendor))
                    .Append("\",\"arch\":\"").Append(JavaRuntimeProbe.Json(install.Architecture))
                    .Append("\"}");
            }

            builder.Append("]}");
            return CapabilityResult.Success(builder.ToString());
        }

        var lines = new List<string> { "Java 环境自检" };
        lines.Add(homeOk
            ? "· JAVA_HOME：正常（" + homeExe + "）"
            : javaHome.Length == 0
                ? "· JAVA_HOME：未设置"
                : "· JAVA_HOME：已设置但缺少 java.exe（" + javaHome + "）");

        lines.Add(pathOk
            ? "· PATH：命中 " + pathHits.Count + " 处 java.exe"
            : "· PATH：没有 java.exe");

        if (detail == "full" && pathOk)
        {
            foreach (var hit in pathHits.Take(5))
                lines.Add("    - " + hit);
            if (pathHits.Count > 5)
                lines.Add("    - 另有 " + (pathHits.Count - 5) + " 处");
        }

        if (scanDisk)
        {
            lines.Add("· 磁盘扫描：找到 " + detected.Count + " 个运行时");
            if (detail == "full")
            {
                foreach (var info in detected.Take(6))
                    lines.Add("    - " + JavaRuntimeProbe.Describe(info, true));
                if (detected.Count > 6)
                    lines.Add("    - 另有 " + (detected.Count - 6) + " 个");
            }
        }

        if (deep)
        {
            lines.Add("· release 文件解析：" + scanned.Count + " 个带 release 的安装");
            foreach (var install in scanned.Take(6))
                lines.Add("    - Java " + install.MajorVersion + " · " + install.VersionText +
                          " · " + install.Vendor + " · " + install.Architecture + " · " + install.HomePath);
            if (scanned.Count > 6)
                lines.Add("    - 另有 " + (scanned.Count - 6) + " 个");
        }

        if (!homeOk)
            lines.Add("提示：JAVA_HOME 缺失不影响本启动器（启动时会自动定位），但部分模组脚本会读取它");

        return CapabilityResult.Success(string.Join(Environment.NewLine, lines));
    }

    // ------------------------------------------------------------ java.recommend

    private static CapabilityResult Recommend(CapabilityContext context)
    {
        var gameVersion = context.Get("gameVersion");
        if (gameVersion.Length == 0)
            return CapabilityResult.Fail("JAVA_NO_VERSION", "缺少 gameVersion 参数（例如 1.20.1 或 1.21.4-fabric）");

        var required = JavaRuntime.RequiredMajorFor(gameVersion);
        var fallback = context.Get("fallback", "nearest");
        var detail = context.Get("detail", "full");
        var includeCandidates = context.GetBool("includeCandidates", true);
        var includeRequired = context.GetBool("includeRequired", true);
        var format = context.Get("format", "text");

        var all = JavaRuntime.Detect();
        var exact = all.FirstOrDefault(info => info.MajorVersion == required);
        var chosen = exact;
        if (chosen is null && fallback == "nearest")
            chosen = all.FirstOrDefault(info => info.MajorVersion > required) ?? all.FirstOrDefault();

        if (chosen is null)
            return CapabilityResult.Fail(
                "JAVA_NOT_FOUND",
                "没有可用 Java；游戏版本 " + gameVersion + " 需要 Java " + required +
                "，可执行 java.download（major=" + JavaRuntimeProbe.NearestDownloadMajor(required) + "）");

        var downgraded = exact is null;
        if (format == "json")
        {
            var builder = new StringBuilder();
            builder.Append("{\"gameVersion\":\"").Append(JavaRuntimeProbe.Json(gameVersion))
                .Append("\",\"required\":").Append(required)
                .Append(",\"chosen\":{\"major\":").Append(chosen.MajorVersion)
                .Append(",\"version\":\"").Append(JavaRuntimeProbe.Json(chosen.Version))
                .Append("\",\"path\":\"").Append(JavaRuntimeProbe.Json(chosen.Path))
                .Append("\",\"jdk\":").Append(chosen.IsJdk ? "true" : "false")
                .Append("},\"exact\":").Append(downgraded ? "false" : "true")
                .Append(",\"candidates\":[");

            for (var i = 0; i < all.Count; i++)
            {
                if (i > 0)
                    builder.Append(',');
                var info = all[i];
                builder.Append("{\"major\":").Append(info.MajorVersion)
                    .Append(",\"version\":\"").Append(JavaRuntimeProbe.Json(info.Version))
                    .Append("\",\"path\":\"").Append(JavaRuntimeProbe.Json(info.Path))
                    .Append("\"}");
            }

            builder.Append("]}");
            return CapabilityResult.Success(builder.ToString());
        }

        var lines = new List<string>
        {
            "游戏版本 " + gameVersion + " 推荐 Java " + chosen.MajorVersion +
            "（" + (downgraded ? "没有精确匹配，按就近原则降级" : "精确匹配") + "）",
        };

        if (includeRequired)
            lines.Add("· 版本要求：Java " + required + "+（由版本号推断）");

        lines.Add("· 使用：Java " + chosen.MajorVersion + " · " + chosen.Version + " · " + chosen.Path);

        if (chosen.MajorVersion > required)
            lines.Add("· 注意：高于要求的主版本可能与本游戏版本不兼容，建议安装 Java " + required);

        if (chosen.MajorVersion < required)
            lines.Add("· 注意：低于要求的 Java " + required + "，游戏很可能无法启动；建议执行 java.download（major=" +
                      JavaRuntimeProbe.NearestDownloadMajor(required) + "）");

        if (includeCandidates)
        {
            lines.Add("· 候选：");
            if (detail == "full")
            {
                foreach (var info in all.Take(8))
                    lines.Add("    - " + JavaRuntimeProbe.Describe(info, true));
                if (all.Count > 8)
                    lines.Add("    - 另有 " + (all.Count - 8) + " 个");
            }
            else
            {
                var majors = string.Join("、", all.Select(info => info.MajorVersion)
                    .Distinct()
                    .OrderBy(value => value)
                    .Select(value => "Java " + value.ToString(CultureInfo.InvariantCulture)));
                lines.Add("    " + (majors.Length == 0 ? "无" : majors));
            }
        }

        return CapabilityResult.Success(string.Join(Environment.NewLine, lines));
    }

    /// <summary>Path.Combine 的安全包装：非法路径段不抛异常。</summary>
    private static string SafeCombine(params string[] parts)
    {
        try
        {
            var valid = parts.Where(part => part.Length > 0).ToArray();
            return valid.Length == 0 ? "" : Path.Combine(valid);
        }
        catch (Exception)
        {
            return "";
        }
    }
}
