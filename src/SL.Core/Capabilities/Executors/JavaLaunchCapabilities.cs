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
using System.Text.Json;
using SL.Core.Launch;

namespace SL.Core.Capabilities.Executors;

/// <summary>
/// 启动域执行器：启动预检与真正启动。
/// 预检完全离线（只读元数据/核心 jar/库/资源索引/本地 Java），
/// launch.start 在演练模式下只跑预检并返回 Planned，绝不创建任何进程。
/// </summary>
public sealed class JavaLaunchCapabilities : IExecutor
{
    private static readonly string[] MemoryOptions = { "1024", "2048", "4096", "8192" };

    /// <inheritdoc />
    public string Group => "launch";

    /// <inheritdoc />
    public IEnumerable<CapabilityDescriptor> Describe()
    {
        yield return new CapabilityDescriptor(
            "launch.dryRun",
            Group,
            "启动预检",
            "检查元数据、核心 jar、库、资源索引与 Java 是否齐备，不启动进程。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("instanceId", true, "实例 id"),
                CapabilityParam.Choice("memoryMb", MemoryOptions, "4096", "计划分配的内存（MB）"),
                CapabilityParam.Bool("fullscreen", false, "计划是否全屏"),
                CapabilityParam.Bool("checkAssets", true, "校验资源索引"),
                CapabilityParam.Bool("checkLibraries", true, "校验库文件"),
                CapabilityParam.Choice("detail", new[] { "brief", "full" }, "full", "输出详细程度"),
            });

        yield return new CapabilityDescriptor(
            "launch.start",
            Group,
            "启动游戏",
            "预检通过后真正拉起 Minecraft 进程；演练模式只做预检。",
            CapabilityRisk.Destructive,
            new[]
            {
                CapabilityParam.Text("instanceId", true, "实例 id"),
                CapabilityParam.Choice("memoryMb", MemoryOptions, "4096", "分配内存（MB）"),
                CapabilityParam.Bool("fullscreen", false, "启动时切全屏（写入 options.txt）"),
                CapabilityParam.Text("account", false, "离线账号名（默认 Player）"),
                CapabilityParam.Choice("gc", new[] { "default", "g1", "zgc" }, "default", "垃圾回收器参数"),
                CapabilityParam.Choice("windowSize", new[] { "auto", "1280x720", "1920x1080" }, "auto", "窗口尺寸"),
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
                "launch.dryrun" => await DryRunAsync(context).ConfigureAwait(false),
                "launch.start" => await StartAsync(context).ConfigureAwait(false),
                _ => CapabilityResult.Fail("CAP_UNSUPPORTED", "未实现：" + context.CapabilityId),
            };
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            Logging.AppLog.Error("LaunchCapabilities", ex);
            return CapabilityResult.Fail("LAUNCH_EXCEPTION", "启动域操作失败：" + ex.Message);
        }
    }

    // ------------------------------------------------------------ launch.dryRun

    private static async Task<CapabilityResult> DryRunAsync(CapabilityContext context)
    {
        var instanceId = context.Get("instanceId");
        if (instanceId.Length == 0)
            return CapabilityResult.Fail("LAUNCH_NO_INSTANCE", "缺少 instanceId 参数");

        var memoryMb = ClampMemory(context.GetInt("memoryMb", 4096));
        var fullscreen = context.GetBool("fullscreen", false);

        var report = await PrecheckAsync(context, instanceId, memoryMb, fullscreen).ConfigureAwait(false);
        if (!report.Ok)
            return CapabilityResult.Fail(report.Code, report.Message);

        return CapabilityResult.Success(report.Message + Environment.NewLine + "（预检模式：未创建任何进程、未改动任何文件）");
    }

    // ------------------------------------------------------------ launch.start

    private static async Task<CapabilityResult> StartAsync(CapabilityContext context)
    {
        var instanceId = context.Get("instanceId");
        if (instanceId.Length == 0)
            return CapabilityResult.Fail("LAUNCH_NO_INSTANCE", "缺少 instanceId 参数");

        var memoryMb = ClampMemory(context.GetInt("memoryMb", 4096));
        var fullscreen = context.GetBool("fullscreen", false);

        var report = await PrecheckAsync(context, instanceId, memoryMb, fullscreen).ConfigureAwait(false);

        // 演练：只跑预检，绝不启动进程
        if (context.DryRun)
            return CapabilityResult.Planned(
                (report.Ok ? "（演练）启动计划：" : "（演练）预检未通过（" + report.Code + "）：") +
                Environment.NewLine + report.Message + Environment.NewLine +
                "（演练模式：未创建进程、未改动任何文件）");

        if (!report.Ok)
            return CapabilityResult.Fail(report.Code, report.Message);

        var instanceDir = Path.Combine(Boot.Runtime.InstancesDir, instanceId);
        var changed = new List<string>();

        if (fullscreen)
        {
            var options = EnsureFullscreen(instanceDir);
            if (options is null)
                Logging.AppLog.Warn("LaunchCapabilities", "写入全屏选项失败，游戏将以窗口模式启动");
            else
                changed.Add(options);
        }

        var account = context.Get("account", "Player");
        if (account.Length == 0)
            account = "Player";

        var jvmExtra = context.Get("gc", "default") switch
        {
            "g1" => "-XX:+UseG1GC -XX:MaxGCPauseMillis=50",
            "zgc" => "-XX:+UseZGC",
            _ => "",
        };

        var (width, height) = ParseWindow(context.Get("windowSize", "auto"));

        var steps = new List<string>();
        void OnStep(string step)
        {
            lock (steps)
            {
                steps.Add(step);
                if (steps.Count > 40)
                    steps.RemoveAt(0);
            }
        }

        LaunchResult result;
        LaunchPipeline.Step += OnStep;
        try
        {
            result = await LaunchPipeline.StartAsync(
                    instanceId,
                    account,
                    memoryMb,
                    context.Cancellation,
                    identity: null,
                    jvmExtraArgs: jvmExtra,
                    gameWidth: width,
                    gameHeight: height)
                .ConfigureAwait(false);
        }
        finally
        {
            LaunchPipeline.Step -= OnStep;
        }

        if (!result.Success)
        {
            var error = result.Error ?? "未知原因";
            var lastStep = "";
            lock (steps)
            {
                if (steps.Count > 0)
                    lastStep = steps[^1];
            }

            var needsNetwork = error.Contains("下载", StringComparison.Ordinal)
                               || error.Contains("补齐", StringComparison.Ordinal)
                               || error.Contains("网络", StringComparison.Ordinal);

            if (needsNetwork)
            {
                var online = await JavaRuntimeProbe.IsOnlineAsync(context.Cancellation).ConfigureAwait(false);
                if (!online)
                    return CapabilityResult.Fail("NET_OFFLINE", "网络不可用，无法补齐启动所需文件：" + error);
            }

            var detail = lastStep.Length == 0 ? error : error + Environment.NewLine + "最后一步：" + lastStep;
            return CapabilityResult.Fail("LAUNCH_FAILED", detail);
        }

        changed.Add(Path.Combine(instanceDir, "logs", "launcher-console.log"));

        var message = "已启动 Minecraft " + instanceId + "（PID " + result.ProcessId + "，内存 " + memoryMb + " MB" +
                      "，Java " + report.JavaMajor + "）" + Environment.NewLine + "控制台输出：" + changed[^1];

        return CapabilityResult.Success(message, changed);
    }

    // ------------------------------------------------------------ 预检

    private static async Task<Precheck> PrecheckAsync(
        CapabilityContext context,
        string instanceId,
        int memoryMb,
        bool fullscreen)
    {
        var cancellation = context.Cancellation;
        var detail = context.Get("detail", "full");
        var checkLibraries = context.GetBool("checkLibraries", true);
        var checkAssets = context.GetBool("checkAssets", true);

        if (instanceId.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0
            || instanceId.Contains("..", StringComparison.Ordinal))
            return Precheck.Problem("LAUNCH_BAD_INSTANCE", "实例 id 含有非法字符：" + instanceId);

        var instanceDir = Path.Combine(Boot.Runtime.InstancesDir, instanceId);
        if (!Directory.Exists(instanceDir))
            return Precheck.Problem("LAUNCH_NO_INSTANCE", "实例目录不存在：" + instanceDir);

        if (memoryMb < 512 || memoryMb > 65536)
            return Precheck.Problem("LAUNCH_BAD_MEMORY", "内存参数超出范围（512~65536 MB）：" + memoryMb);

        var metaFile = Path.Combine(instanceDir, "meta", instanceId + ".json");
        if (!File.Exists(metaFile))
            return Precheck.Problem("LAUNCH_NO_METADATA", "缺少版本元数据：" + metaFile);

        Core.Net.MojangMeta.VersionDetail version;
        try
        {
            var json = await File.ReadAllTextAsync(metaFile, cancellation).ConfigureAwait(false);
            version = Core.Net.MojangMeta.ParseVersionJson(json);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return Precheck.Problem("LAUNCH_BAD_METADATA", "版本元数据解析失败：" + ex.Message);
        }

        if (version.Client is null || version.MainClass.Length == 0)
            return Precheck.Problem("LAUNCH_BAD_METADATA", "版本 JSON 不完整（缺少 client 或 mainClass）");

        var jar = Path.Combine(instanceDir, "versions", instanceId + ".jar");
        if (!File.Exists(jar))
            return Precheck.Problem("LAUNCH_NO_JAR", "缺少游戏核心 jar：" + jar);

        var jarSize = new FileInfo(jar).Length;
        if (jarSize < 64 * 1024)
            return Precheck.Problem(
                "LAUNCH_JAR_INCOMPLETE",
                "游戏核心 jar 明显不完整（" + jarSize + " 字节），启动时会尝试自动重新下载");

        var libraryTotal = 0;
        var missingCount = 0;
        var missingSamples = new List<string>();
        if (checkLibraries)
        {
            foreach (var library in version.Libraries)
            {
                if (string.IsNullOrEmpty(library.RelativePath))
                    continue;

                libraryTotal++;
                var path = Path.Combine(Boot.Runtime.LibrariesDir, library.RelativePath.Replace('/', Path.DirectorySeparatorChar));
                if (File.Exists(path))
                {
                    var actual = new FileInfo(path).Length;
                    if (actual > 0 && (library.Size <= 0 || actual == library.Size))
                        continue;
                }

                missingCount++;
                if (missingSamples.Count < 3)
                    missingSamples.Add(library.RelativePath);
            }

            if (missingCount > 0)
                return Precheck.Problem(
                    "LAUNCH_LIBS_MISSING",
                    "缺失 " + missingCount + "/" + libraryTotal + " 个库文件（如 " +
                    string.Join("、", missingSamples) + "），启动时会尝试自动补齐");
        }

        var assetNote = "";
        if (checkAssets && version.AssetIndex is not null)
        {
            var indexFile = Path.Combine(Boot.Runtime.AssetsDir, "indexes", version.AssetId + ".json");
            if (!File.Exists(indexFile))
            {
                assetNote = "资源索引缺失（" + version.AssetId + "），启动不会自动补索引，音效与语言文件可能缺失";
            }
            else
            {
                var missingAssets = CountMissingAssets(indexFile, 256);
                if (missingAssets > 0)
                    assetNote = "抽样 256 个资源对象中缺失 " + missingAssets + " 个，启动时会自动补齐";
            }
        }

        var required = version.JavaMajor > 0 ? version.JavaMajor : JavaRuntime.RequiredMajorFor(instanceId);
        JavaRuntimeInfo? chosen = null;
        var bindingNote = "";

        if (JavaSessionState.TryGetBinding(instanceId, out var boundMajor))
        {
            var bound = JavaRuntimeProbe.PickExact(boundMajor, "auto");
            if (bound is null)
            {
                bindingNote = "实例绑定的 Java " + boundMajor + " 已不可用，改用自动挑选";
            }
            else if (bound.MajorVersion < required)
            {
                bindingNote = "实例绑定的 Java " + bound.MajorVersion + " 低于要求的 " + required + "，改用自动挑选";
            }
            else
            {
                chosen = bound;
                bindingNote = "使用实例绑定的 Java " + bound.MajorVersion;
            }
        }

        chosen ??= JavaRuntimeProbe.PickSuitable(required);
        if (chosen is null)
            return Precheck.Problem(
                "LAUNCH_JAVA_MISSING",
                "没有满足 Java " + required + "+ 的运行时；可执行 java.download（major=" +
                JavaRuntimeProbe.NearestDownloadMajor(required) + "），离线环境需手动安装");

        var lines = new List<string>
        {
            "预检通过：实例 " + instanceId,
            "· 版本 " + version.Id + "（" + version.Type + "）",
            "· Java 要求 " + required + "，使用 Java " + chosen.MajorVersion + "：" + chosen.Path,
            "· 内存 " + memoryMb + " MB · 全屏 " + (fullscreen ? "是" : "否"),
        };

        if (checkLibraries)
            lines.Add("· 库 " + libraryTotal + " 项齐全");
        else
            lines.Add("· 库校验已跳过（checkLibraries=false）");

        if (assetNote.Length > 0)
            lines.Add("· 资源：" + assetNote);

        if (bindingNote.Length > 0)
            lines.Add("· 绑定：" + bindingNote);

        if (detail == "full")
        {
            lines.Add("· 核心 jar " + jarSize + " 字节 · 主类 " + version.MainClass);
            lines.Add("· 实例目录 " + instanceDir);
        }

        if (missingCount > 0)
            lines.Add("· 注意：仍有 " + missingCount + " 个库缺失");

        return new Precheck(true, "OK", string.Join(Environment.NewLine, lines), chosen.Path, chosen.MajorVersion, required);
    }

    /// <summary>抽样检查资源对象是否存在（最多 limit 个），返回缺失数量。</summary>
    private static int CountMissingAssets(string indexFile, int limit)
    {
        try
        {
            using var document = JsonDocument.Parse(File.ReadAllText(indexFile));
            if (!document.RootElement.TryGetProperty("objects", out var objects)
                || objects.ValueKind != JsonValueKind.Object)
                return 0;

            var checkedCount = 0;
            var missing = 0;
            foreach (var entry in objects.EnumerateObject())
            {
                if (checkedCount >= limit)
                    break;
                checkedCount++;

                if (entry.Value.ValueKind != JsonValueKind.Object)
                    continue;
                if (!entry.Value.TryGetProperty("hash", out var hashElement))
                    continue;

                var hash = hashElement.GetString();
                if (hash is null || hash.Length < 2)
                    continue;

                var path = Path.Combine(Boot.Runtime.AssetsDir, "objects", hash[..2], hash);
                if (!File.Exists(path))
                    missing++;
            }

            return missing;
        }
        catch (Exception ex)
        {
            Logging.AppLog.Warn("LaunchCapabilities", "资源索引解析失败：" + ex.Message);
            return 0;
        }
    }

    /// <summary>把 options.txt 的 fullscreen 置为 true；失败返回 null。</summary>
    private static string? EnsureFullscreen(string instanceDir)
    {
        try
        {
            Directory.CreateDirectory(instanceDir);
            var options = Path.Combine(instanceDir, "options.txt");

            var lines = new List<string>();
            if (File.Exists(options))
                lines.AddRange(File.ReadAllLines(options));

            var replaced = false;
            for (var i = 0; i < lines.Count; i++)
            {
                if (!lines[i].StartsWith("fullscreen:", StringComparison.OrdinalIgnoreCase))
                    continue;
                lines[i] = "fullscreen:true";
                replaced = true;
                break;
            }

            if (!replaced)
                lines.Add("fullscreen:true");

            File.WriteAllLines(options, lines);
            return options;
        }
        catch (Exception ex)
        {
            Logging.AppLog.Warn("LaunchCapabilities", "写入 options.txt 失败：" + ex.Message);
            return null;
        }
    }

    /// <summary>解析 windowSize 参数，auto 或非法值返回 0（交给游戏自己决定）。</summary>
    private static (int Width, int Height) ParseWindow(string raw)
    {
        if (raw.Length == 0 || raw == "auto")
            return (0, 0);

        var parts = raw.Split('x');
        if (parts.Length != 2)
            return (0, 0);

        var okWidth = int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var width);
        var okHeight = int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var height);
        if (!okWidth || !okHeight || width < 640 || height < 480)
            return (0, 0);

        return (width, height);
    }

    private static int ClampMemory(int memoryMb)
        => memoryMb < 512 ? 512 : memoryMb > 65536 ? 65536 : memoryMb;

    /// <summary>预检结论。</summary>
    private sealed record Precheck(
        bool Ok,
        string Code,
        string Message,
        string JavaPath,
        int JavaMajor,
        int RequiredMajor)
    {
        /// <summary>构造一个失败结论。</summary>
        public static Precheck Problem(string code, string message)
            => new(false, code, message, "", 0, 0);
    }
}
