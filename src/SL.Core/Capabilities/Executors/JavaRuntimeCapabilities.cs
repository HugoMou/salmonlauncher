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
/// Java 运行时域执行器：检测、列举、下载、删除、校验。
/// 下载走 <see cref="JavaRuntime.EnsureAsync"/>（Adoptium Temurin），只落在数据目录，
/// 不改系统环境变量；网络失败统一返回 NET_OFFLINE。
/// </summary>
public sealed class JavaRuntimeCapabilities : IExecutor
{
    private static readonly string[] Majors = { "8", "17", "21" };

    /// <inheritdoc />
    public string Group => "java";

    /// <inheritdoc />
    public IEnumerable<CapabilityDescriptor> Describe()
    {
        yield return new CapabilityDescriptor(
            "java.detect",
            Group,
            "检测 Java 运行时",
            "扫描 JAVA_HOME、常见安装目录、PATH 与数据目录，列出可用的 Java。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Bool("forceRefresh", false, "跳过缓存重新扫描"),
                CapabilityParam.Choice("scope", new[] { "all", "system", "downloaded" }, "all", "扫描范围"),
                CapabilityParam.Choice("order", new[] { "major-desc", "path-asc", "major-asc" }, "major-desc", "排序方式"),
                CapabilityParam.Bool("includeJdk", true, "包含 JDK"),
                CapabilityParam.Choice("minMajor", new[] { "any", "8", "17", "21" }, "any", "最低主版本过滤"),
                CapabilityParam.Choice("detail", new[] { "brief", "full" }, "brief", "输出详细程度"),
            });

        yield return new CapabilityDescriptor(
            "java.list",
            Group,
            "列出 Java 详情",
            "以表格 / JSON / CSV 输出已检测到的 Java 运行时明细。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Choice("format", new[] { "table", "json", "csv" }, "table", "输出格式"),
                CapabilityParam.Choice("scope", new[] { "all", "system", "downloaded" }, "all", "列表范围"),
                CapabilityParam.Bool("includeJdk", true, "包含 JDK"),
                CapabilityParam.Choice("detail", new[] { "brief", "full" }, "full", "输出详细程度"),
                CapabilityParam.Choice("order", new[] { "major-desc", "path-asc" }, "major-desc", "排序方式"),
                CapabilityParam.Choice("minMajor", new[] { "any", "8", "17", "21" }, "any", "最低主版本过滤"),
            });

        yield return new CapabilityDescriptor(
            "java.download",
            Group,
            "下载 Java 运行时",
            "从 Adoptium 下载指定主版本的 JRE 到数据目录；系统已有同版本时直接复用。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Choice("major", Majors, "21", "目标主版本"),
                CapabilityParam.Choice("prefer", new[] { "auto", "system" }, "auto", "优先复用系统 Java 还是下载"),
                CapabilityParam.Bool("reinstall", false, "先删除数据目录内的同版本再下载"),
                CapabilityParam.Bool("verify", true, "下载后运行 java -version 校验"),
                CapabilityParam.Choice("plan", new[] { "apply", "preview" }, "apply", "仅预览还是真正下载"),
            });

        yield return new CapabilityDescriptor(
            "java.delete",
            Group,
            "删除已下载 Java",
            "删除数据目录内某个主版本的运行时，不触碰系统安装的 Java。",
            CapabilityRisk.Destructive,
            new[]
            {
                CapabilityParam.Choice("major", Majors, "21", "要删除的主版本"),
                CapabilityParam.Choice("mode", new[] { "runtime-only", "runtime-and-empty-dirs" }, "runtime-only", "是否顺带清理空的运行时根目录"),
                CapabilityParam.Bool("keepBinding", false, "保留实例绑定关系"),
                CapabilityParam.Bool("force", false, "被占用时强制重试一次"),
                CapabilityParam.Choice("plan", new[] { "apply", "preview" }, "apply", "仅预览还是真正删除"),
            });

        yield return new CapabilityDescriptor(
            "java.verify",
            Group,
            "校验 java.exe",
            "校验给定路径是否是可用的 java.exe：存在性、PE 结构、bin 目录与版本输出。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("path", true, "java.exe 路径或运行时根目录"),
                CapabilityParam.Choice("check", new[] { "file", "structure", "version" }, "structure", "校验深度"),
                CapabilityParam.Choice("target", new[] { "java", "javaw" }, "java", "校验的可执行文件"),
                CapabilityParam.Bool("requireBin", true, "要求可执行文件位于 bin 目录内"),
                CapabilityParam.Choice("detail", new[] { "brief", "full" }, "brief", "输出详细程度"),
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
                "java.detect" => DetectRuntimes(context),
                "java.list" => ListRuntimes(context),
                "java.download" => await DownloadAsync(context).ConfigureAwait(false),
                "java.delete" => DeleteRuntime(context),
                "java.verify" => await VerifyRuntimeAsync(context).ConfigureAwait(false),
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
            return CapabilityResult.Fail("JAVA_EXCEPTION", "Java 运行时操作失败：" + ex.Message);
        }
    }

    // ------------------------------------------------------------ java.detect

    private static CapabilityResult DetectRuntimes(CapabilityContext context)
    {
        var scope = context.Get("scope", "all");
        var order = context.Get("order", "major-desc");
        var includeJdk = context.GetBool("includeJdk", true);
        var minMajor = context.Get("minMajor", "any");
        var detail = context.Get("detail", "brief");

        var found = JavaRuntimeProbe.Filter(
            JavaRuntime.Detect(context.GetBool("forceRefresh", false)), scope, includeJdk, minMajor, order);

        if (found.Count == 0)
            return CapabilityResult.Fail("JAVA_NOT_FOUND", "未检测到符合条件的 Java 运行时（范围 " + scope + "）");

        var lines = new List<string>
        {
            "检测到 " + found.Count + " 个 Java 运行时（范围 " + scope + "）",
        };

        var limit = detail == "full" ? found.Count : Math.Min(found.Count, 3);
        for (var i = 0; i < limit; i++)
            lines.Add("· " + JavaRuntimeProbe.Describe(found[i], detail == "full"));

        if (limit < found.Count)
            lines.Add("· 另有 " + (limit > 0 ? found.Count - limit : found.Count) + " 个未展开（detail=full 可全部列出）");

        return CapabilityResult.Success(string.Join(Environment.NewLine, lines));
    }

    // ------------------------------------------------------------ java.list

    private static CapabilityResult ListRuntimes(CapabilityContext context)
    {
        var format = context.Get("format", "table");
        var scope = context.Get("scope", "all");
        var includeJdk = context.GetBool("includeJdk", true);
        var detail = context.Get("detail", "full");
        var order = context.Get("order", "major-desc");
        var minMajor = context.Get("minMajor", "any");

        var found = JavaRuntimeProbe.Filter(
            JavaRuntime.Detect(false), scope, includeJdk, minMajor, order);

        if (found.Count == 0)
            return CapabilityResult.Fail("JAVA_NOT_FOUND", "没有可列出的 Java 运行时（范围 " + scope + "）");

        if (format == "json")
        {
            var builder = new StringBuilder();
            builder.Append("{\"count\":").Append(found.Count).Append(",\"java\":[");
            for (var i = 0; i < found.Count; i++)
            {
                if (i > 0)
                    builder.Append(',');
                var info = found[i];
                builder.Append("{\"major\":").Append(info.MajorVersion)
                    .Append(",\"version\":\"").Append(JavaRuntimeProbe.Json(info.Version))
                    .Append("\",\"path\":\"").Append(JavaRuntimeProbe.Json(info.Path))
                    .Append("\",\"jdk\":").Append(info.IsJdk ? "true" : "false")
                    .Append('}');
            }
            builder.Append("]}");
            return CapabilityResult.Success(builder.ToString());
        }

        var lines = new List<string>
        {
            "共 " + found.Count + " 个 Java 运行时（范围 " + scope + "）",
        };

        foreach (var info in found)
        {
            lines.Add(format == "csv"
                ? info.MajorVersion + "," + info.Version + "," + (info.IsJdk ? "JDK" : "JRE") + "," + info.Path
                : "· " + JavaRuntimeProbe.Describe(info, detail == "full"));
        }

        return CapabilityResult.Success(string.Join(Environment.NewLine, lines));
    }

    // ------------------------------------------------------------ java.download

    private static async Task<CapabilityResult> DownloadAsync(CapabilityContext context)
    {
        var major = JavaRuntimeProbe.ParseMajor(context.Get("major", "21"), 21);
        var prefer = context.Get("prefer", "auto");
        var reinstall = context.GetBool("reinstall", false);
        var verify = context.GetBool("verify", true);
        var preview = context.DryRun || context.Get("plan", "apply") == "preview";
        var installDir = Path.Combine(JavaRuntime.RuntimeRoot, major.ToString(CultureInfo.InvariantCulture));

        if (prefer == "system")
        {
            var system = JavaRuntimeProbe.PickExact(major, "system");
            if (system is null)
                return CapabilityResult.Fail("JAVA_NOT_INSTALLED", "系统内没有 Java " + major + "；把 prefer 改为 auto 才能自动下载");

            return preview
                ? CapabilityResult.Planned("将复用系统 Java " + major + "：" + system.Path)
                : CapabilityResult.Success("复用系统 Java " + major + "：" + system.Path);
        }

        if (preview)
        {
            var present = JavaRuntimeProbe.PickExact(major, "auto");
            return CapabilityResult.Planned(present is null
                ? "将从 Adoptium 下载 Java " + major + " 到 " + installDir + "（网络不可用时返回 NET_OFFLINE）"
                : "已存在 Java " + major + "（" + present.Path + "），不会重复下载");
        }

        if (reinstall && Directory.Exists(installDir))
        {
            try
            {
                Directory.Delete(installDir, recursive: true);
                JavaRuntime.Invalidate();
            }
            catch (Exception ex)
            {
                return CapabilityResult.Fail("JAVA_DELETE_FAILED", "删除旧运行时失败（可能被占用）：" + ex.Message);
            }
        }

        var lastStep = "";
        void OnProgress(string step)
        {
            lastStep = step;
            Logging.AppLog.Info("JavaCapabilities", "java.download: " + step);
        }

        var exe = await JavaRuntime
            .EnsureAsync(major, JavaRuntime.RuntimeRoot, context.Cancellation, OnProgress)
            .ConfigureAwait(false);

        if (string.IsNullOrEmpty(exe))
        {
            var online = await JavaRuntimeProbe.IsOnlineAsync(context.Cancellation).ConfigureAwait(false);
            if (!online)
                return CapabilityResult.Fail("NET_OFFLINE", "网络不可用，无法下载 Java " + major + "；可先手动安装 Java " + major + " 后重试");

            return CapabilityResult.Fail(
                "JAVA_DOWNLOAD_FAILED",
                "Java " + major + " 下载或解压失败（最后一步：" + (lastStep.Length == 0 ? "未知" : lastStep) + "）");
        }

        var reusedSystem = !JavaRuntimeProbe.IsUnder(exe, JavaRuntime.RuntimeRoot);
        var message = reusedSystem
            ? "已复用系统 Java " + major + "：" + exe
            : "Java " + major + " 已就绪：" + exe;

        if (verify)
        {
            var versionText = await JavaRuntimeProbe.ReadVersionAsync(exe, context.Cancellation).ConfigureAwait(false);
            if (versionText is null)
                return CapabilityResult.Fail("JAVA_VERIFY_FAILED", "运行时已就位但 java.exe 无法运行：" + exe);
            message += Environment.NewLine + "版本输出：" + versionText;
        }

        return CapabilityResult.Success(
            message,
            reusedSystem ? Array.Empty<string>() : new[] { installDir });
    }

    // ------------------------------------------------------------ java.delete

    private static CapabilityResult DeleteRuntime(CapabilityContext context)
    {
        var major = JavaRuntimeProbe.ParseMajor(context.Get("major", "21"), 21);
        var dir = Path.Combine(JavaRuntime.RuntimeRoot, major.ToString(CultureInfo.InvariantCulture));

        if (!Directory.Exists(dir))
            return CapabilityResult.Fail("JAVA_NOT_DOWNLOADED", "数据目录内没有 Java " + major + "：" + dir);

        if (context.DryRun || context.Get("plan", "apply") == "preview")
            return CapabilityResult.Planned("将删除 Java " + major + "：" + dir);

        var force = context.GetBool("force", false);
        try
        {
            Directory.Delete(dir, recursive: true);
        }
        catch (Exception first) when (force)
        {
            Logging.AppLog.Warn("JavaCapabilities", "首次删除失败，准备重试：" + first.Message);
            GC.Collect();
            GC.WaitForPendingFinalizers();
            try
            {
                Directory.Delete(dir, recursive: true);
            }
            catch (Exception second)
            {
                return CapabilityResult.Fail("JAVA_DELETE_FAILED", "删除失败（文件仍被占用）：" + second.Message);
            }
        }
        catch (Exception ex)
        {
            return CapabilityResult.Fail("JAVA_DELETE_FAILED", "删除失败：" + ex.Message);
        }

        var cleared = context.GetBool("keepBinding", false) ? 0 : JavaSessionState.DetachMajor(major);
        var notes = new List<string>();
        if (cleared > 0)
            notes.Add("同时解除 " + cleared + " 个实例绑定（本次会话内）");

        if (context.Get("mode", "runtime-only") == "runtime-and-empty-dirs")
        {
            var root = JavaRuntime.RuntimeRoot;
            try
            {
                if (Directory.Exists(root) && !Directory.EnumerateFileSystemEntries(root).Any())
                {
                    Directory.Delete(root);
                    notes.Add("已清理空的运行时根目录");
                }
            }
            catch (Exception ex)
            {
                Logging.AppLog.Warn("JavaCapabilities", "清理空目录失败：" + ex.Message);
            }
        }

        JavaRuntime.Invalidate();

        var message = "已删除 Java " + major + "：" + dir;
        if (notes.Count > 0)
            message += "；" + string.Join("；", notes);

        return CapabilityResult.Success(message, new[] { dir });
    }

    // ------------------------------------------------------------ java.verify

    private static async Task<CapabilityResult> VerifyRuntimeAsync(CapabilityContext context)
    {
        var raw = context.Get("path");
        if (raw.Length == 0)
            return CapabilityResult.Fail("JAVA_NO_PATH", "缺少 path 参数（java.exe 路径或运行时根目录）");

        var target = context.Get("target", "java");
        var check = context.Get("check", "structure");
        var requireBin = context.GetBool("requireBin", true);
        var detail = context.Get("detail", "brief");

        var exe = ResolveExecutable(raw, target);
        if (exe is null || !File.Exists(exe))
            return CapabilityResult.Fail("JAVA_VERIFY_NO_FILE", "未找到可执行文件：" + (exe ?? raw));

        var info = new FileInfo(exe);
        var lines = new List<string> { "文件存在：" + exe + "（" + info.Length + " 字节）" };

        if (check is "structure" or "version")
        {
            if (info.Length <= 0)
                return CapabilityResult.Fail("JAVA_VERIFY_STRUCTURE", "文件是空文件：" + exe);

            if (!JavaRuntimeProbe.LooksLikePe(exe))
                return CapabilityResult.Fail("JAVA_VERIFY_STRUCTURE", "不是有效的 Windows 可执行文件（缺少 MZ 头）：" + exe);

            var binDir = Path.GetDirectoryName(exe);
            if (requireBin && binDir is not null
                && !string.Equals(Path.GetFileName(binDir), "bin", StringComparison.OrdinalIgnoreCase))
                return CapabilityResult.Fail("JAVA_VERIFY_STRUCTURE", "可执行文件不在 bin 目录内：" + exe);

            if (detail == "full" && binDir is not null)
            {
                var home = Path.GetDirectoryName(binDir) ?? "";
                if (home.Length > 0)
                {
                    lines.Add("运行时根目录：" + home);
                    var release = Path.Combine(home, "release");
                    lines.Add(File.Exists(release) ? "release 文件：存在" : "release 文件：缺失（JDK/JRE 结构可能不完整）");
                }
            }
        }

        if (check == "version")
        {
            var versionText = await JavaRuntimeProbe.ReadVersionAsync(exe, context.Cancellation).ConfigureAwait(false);
            if (versionText is null)
                return CapabilityResult.Fail("JAVA_VERIFY_VERSION", "java.exe 无法输出版本信息（可能缺少运行库或被安全软件拦截）");
            lines.Add("版本输出：" + versionText);
        }

        lines.Insert(0, "校验通过（" + check + "）");
        return CapabilityResult.Success(string.Join(Environment.NewLine, lines));
    }

    /// <summary>把「运行时根目录 / bin 目录 / exe 路径」统一解析成可执行文件路径。</summary>
    private static string? ResolveExecutable(string raw, string target)
    {
        try
        {
            var name = target == "javaw" ? "javaw.exe" : "java.exe";
            if (!Directory.Exists(raw))
                return raw;

            var direct = Path.Combine(raw, name);
            if (File.Exists(direct))
                return direct;

            var inBin = Path.Combine(raw, "bin", name);
            if (File.Exists(inBin))
                return inBin;

            return direct;
        }
        catch (Exception)
        {
            return null;
        }
    }
}
