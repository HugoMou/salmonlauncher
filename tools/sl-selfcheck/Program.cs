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
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using SL.Core.Capabilities;
using SL.Core.Capabilities.Executors;
using SL.Core.Instances;
using SL.Core.Launch;

namespace SL.SelfCheck;

/// <summary>
/// 无测试框架的确定性自检：在无法启动 vstest 宿主的环境里，仍然真实执行核心逻辑断言。
/// 退出码 0 表示全部通过。
/// </summary>
internal static class Program
{
    private static int _passed;
    private static readonly List<string> Failures = [];

    private static void Check(string name, bool condition, string? detail = null)
    {
        if (condition)
        {
            _passed++;
            Console.WriteLine($"  PASS  {name}");
            return;
        }

        Failures.Add(name + (detail is null ? "" : " :: " + detail));
        Console.WriteLine($"  FAIL  {name}{(detail is null ? "" : " :: " + detail)}");
    }

    private static void CheckEqual<T>(string name, T expected, T actual)
        => Check(name, EqualityComparer<T>.Default.Equals(expected, actual), $"expected={expected} actual={actual}");

    private static int Main()
    {
        // 沙箱只允许写程序目录：把数据目录也固定到 bin 下，避免 AppData 被拒
        Environment.SetEnvironmentVariable("SL_DATA_DIR",
            Path.Combine(AppContext.BaseDirectory, "selfcheck-data"));
        // 每次从干净的数据目录开始，避免上一次运行的残留实例影响断言
        var dataRoot = Path.Combine(AppContext.BaseDirectory, "selfcheck-data");
        try
        {
            if (Directory.Exists(dataRoot))
                Directory.Delete(dataRoot, recursive: true);
        }
        catch
        {
            // 清理失败不影响后续断言
        }

        Console.OutputEncoding = Encoding.UTF8;
        Console.WriteLine("SalmonLauncher 自检");
        Console.WriteLine("====================");

        JavaRuntimeChecks();
        ModDependencyChecks();
        ZipRoundTripChecks();
        ServerStoreChecks();
        CapabilityRegistryChecks();
        CapabilityExecutionChecks();
        LocalizationChecks();

        Console.WriteLine("====================");
        Console.WriteLine($"通过 {_passed} 项，失败 {Failures.Count} 项");
        foreach (var failure in Failures)
            Console.WriteLine("  ! " + failure);

        return Failures.Count == 0 ? 0 : 1;
    }

    private static void JavaRuntimeChecks()
    {
        Console.WriteLine("Java 主版本推断");
        CheckEqual("1.7.10 -> 8", 8, JavaRuntime.RequiredMajorFor("1.7.10"));
        CheckEqual("1.8.9 -> 8", 8, JavaRuntime.RequiredMajorFor("1.8.9"));
        CheckEqual("1.12.2 -> 8", 8, JavaRuntime.RequiredMajorFor("1.12.2"));
        CheckEqual("1.16.5 -> 8", 8, JavaRuntime.RequiredMajorFor("1.16.5"));
        CheckEqual("1.17 -> 17", 17, JavaRuntime.RequiredMajorFor("1.17"));
        CheckEqual("1.18.2 -> 17", 17, JavaRuntime.RequiredMajorFor("1.18.2"));
        CheckEqual("1.20.1 -> 17", 17, JavaRuntime.RequiredMajorFor("1.20.1"));
        CheckEqual("1.20.4 -> 17", 17, JavaRuntime.RequiredMajorFor("1.20.4"));
        CheckEqual("1.20.5 -> 21", 21, JavaRuntime.RequiredMajorFor("1.20.5"));
        CheckEqual("1.21.4 -> 21", 21, JavaRuntime.RequiredMajorFor("1.21.4"));
        CheckEqual("1.21.4-fabric -> 21", 21, JavaRuntime.RequiredMajorFor("1.21.4-fabric"));
        CheckEqual("1.20.1-forge -> 17", 17, JavaRuntime.RequiredMajorFor("1.20.1-forge"));
        CheckEqual("snapshot name -> 21", 21, JavaRuntime.RequiredMajorFor("24w14a"));
        CheckEqual("empty -> 21", 21, JavaRuntime.RequiredMajorFor(""));

        var display = new JavaRuntimeInfo(@"C:\java\bin\java.exe", "17.0.9", 17, true).Display;
        Check("Display 含主版本与版本号", display.Contains("17") && display.Contains("17.0.9"), display);

        var detected = JavaRuntime.Detect(forceRefresh: true);
        Console.WriteLine($"  INFO  本机检测到 {detected.Count} 个 Java 运行时");
    }

    private static void ModDependencyChecks()
    {
        Console.WriteLine("模组依赖检查");

        var dir = ScratchDir("mods");
        Directory.CreateDirectory(dir);

        try
        {
            WriteFabricJar(dir, "sodium.jar", "sodium", "0.5.8", "minecraft");
            WriteFabricJar(dir, "iris.jar", "iris", "1.7.0", "sodium");

            var descriptor = ModDependencyChecker.Describe(Path.Combine(dir, "sodium.jar"));
            Check("Describe 解析 fabric.mod.json", descriptor is not null);
            CheckEqual("ModId", "sodium", descriptor?.ModId ?? "");
            CheckEqual("Version", "0.5.8", descriptor?.Version ?? "");
            CheckEqual("Loader", "fabric", descriptor?.Loader ?? "");

            var ok = ModDependencyChecker.Check(dir);
            Check("依赖齐全时无 Error", ok.All(i => i.Level != ModIssueLevel.Error),
                string.Join(" | ", ok.Select(i => i.Message)));

            // 移除 sodium，制造缺失依赖
            File.Delete(Path.Combine(dir, "sodium.jar"));
            var missing = ModDependencyChecker.Check(dir);
            Check("缺失依赖报 Error", missing.Any(i => i.Level == ModIssueLevel.Error && i.Message.Contains("sodium")),
                string.Join(" | ", missing.Select(i => i.Message)));

            // 重复 modId
            var dir2 = Path.Combine(dir, "dup");
            Directory.CreateDirectory(dir2);
            WriteFabricJar(dir2, "a.jar", "lithium", "0.13");
            WriteFabricJar(dir2, "b.jar", "lithium", "0.14");
            var dup = ModDependencyChecker.Check(dir2);
            Check("重复 modId 报 Warning", dup.Any(i => i.Level == ModIssueLevel.Warning && i.ModId == "lithium"),
                string.Join(" | ", dup.Select(i => i.Message)));

            // 内置依赖跳过
            var dir3 = Path.Combine(dir, "builtin");
            Directory.CreateDirectory(dir3);
            WriteFabricJar(dir3, "c.jar", "ferritecore", "6.0", "minecraft", "java", "fabricloader");
            Check("内置依赖不报错", ModDependencyChecker.Check(dir3).Count == 0);

            // 损坏 jar
            var dir4 = Path.Combine(dir, "broken");
            Directory.CreateDirectory(dir4);
            File.WriteAllText(Path.Combine(dir4, "junk.jar"), "not a zip");
            var broken = ModDependencyChecker.Check(dir4);
            Check("无法识别的 jar 报 Info", broken.Any(i => i.Level == ModIssueLevel.Info));

            CheckEqual("空目录摘要", "模组依赖检查通过",
                ModDependencyChecker.Summarize(Array.Empty<ModIssue>()));
            Check("非空摘要含数量", ModDependencyChecker.Summarize(missing).Contains(missing.Count.ToString()));
        }
        finally
        {
            TryDelete(dir);
        }
    }

    private static void ZipRoundTripChecks()
    {
        Console.WriteLine("实例 zip 导入导出");
        // 受限环境：把 Core 的临时目录固定到程序目录，避免被沙箱拒绝
        InstanceRegistry.ScratchRootOverride = Path.Combine(AppContext.BaseDirectory, "selfcheck-tmp");


        var dir = ScratchDir("zip");
        Directory.CreateDirectory(dir);

        try
        {
            Check("缺失实例导出返回 null",
                InstanceRegistry.ExportInstanceZip("no-such-instance-" + Guid.NewGuid().ToString("N")) is null);

            var missingZip = Path.Combine(dir, "absent.zip");
            var threw = false;
            try
            {
                InstanceRegistry.ImportInstanceZip(missingZip);
            }
            catch (FileNotFoundException)
            {
                threw = true;
            }
            Check("导入不存在的 zip 抛 FileNotFoundException", threw);

            // meta/instance.json 优先作为实例 id
            var withMeta = Path.Combine(dir, "with-meta.zip");
            using (var zip = ZipFile.Open(withMeta, ZipArchiveMode.Create))
            {
                WriteEntry(zip, "meta/instance.json", "{\"id\":\"1.21.4-fabric\"}");
                WriteEntry(zip, "mods/example.jar", "jar-bytes");
            }

            var idFromMeta = InstanceRegistry.ImportInstanceZip(withMeta);
            Check("从 meta 读取实例 id", !string.IsNullOrWhiteSpace(idFromMeta) && idFromMeta!.Contains("1.21.4-fabric"),
                idFromMeta ?? "null");

            // 无 meta 时退回文件名
            var noMeta = Path.Combine(dir, "my-backup.zip");
            using (var zip = ZipFile.Open(noMeta, ZipArchiveMode.Create))
                WriteEntry(zip, "mods/example.jar", "jar-bytes");

            CheckEqual("无 meta 回退文件名", "my-backup", InstanceRegistry.ImportInstanceZip(noMeta));

            // 指定目标实例
            var restore = Path.Combine(dir, "restore.zip");
            using (var zip = ZipFile.Open(restore, ZipArchiveMode.Create))
                WriteEntry(zip, "meta/instance.json", "{\"id\":\"source\"}");

            var target = InstanceRegistry.ImportInstanceZip(restore, "target-instance");
            Check("指定目标实例导入成功", !string.IsNullOrWhiteSpace(target), target ?? "null");
        }
        finally
        {
            TryDelete(dir);
        }
    }

    /// <summary>
    /// 服务器清单往返自检：重点覆盖「从未连接」条目写成 null 时间戳后
    /// 再读回来不能整份清单变空（曾经的真实数据丢失缺陷）。
    /// </summary>
    private static void ServerStoreChecks()
    {
        Console.WriteLine("服务器清单往返");

        var path = Path.Combine(Path.Combine(AppContext.BaseDirectory, "selfcheck-data"),
            "config", "servers.json");
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        // 手写一份带 null 时间戳的文件，模拟 WriteJson 导出的形态
        File.WriteAllText(path, """
        {
          "Version": 1,
          "Servers": [
            { "Name": "Alpha", "Address": "mc.example.com", "Favorite": true,
              "AddedAt": "2026-01-02T03:04:05+08:00", "LastConnectedAt": null, "ConnectCount": 0 },
            { "Name": "Beta", "Address": "127.0.0.1:25565", "Favorite": false,
              "AddedAt": "2026-01-03T03:04:05+08:00", "LastConnectedAt": "2026-02-03T10:11:12+08:00",
              "ConnectCount": 7 }
          ]
        }
        """, new UTF8Encoding(false));

        var loaded = ServerStore.ReadJson(path);
        CheckEqual("null 时间戳不吞清单", 2, loaded.Count);
        Check("首项从未连接", loaded.Count > 0 && loaded[0].LastConnectedAt == default);
        CheckEqual("首项名称", "Alpha", loaded.Count > 0 ? loaded[0].Name : "");
        Check("收藏位保留", loaded.Count > 0 && loaded[0].Favorite);
        CheckEqual("连接次数保留", 7, loaded.Count > 1 ? loaded[1].ConnectCount : -1);

        CheckEqual("从未连接文案", "从未连接", loaded.Count > 0 ? loaded[0].LastConnectedText : "");

        var find = ServerStore.Find([.. loaded], "Beta");
        Check("按名称查找命中", find is not null && find.Address == "127.0.0.1:25565");
        Check("按名称查找未命中返回 null", ServerStore.Find([.. loaded], "Gamma") is null);
        Check("按地址查找命中", ServerStore.FindByAddress([.. loaded], "mc.example.com") is not null);

        var defaultPort = ServerAddress.TryParse("mc.example.com", out var endpoint, out _);
        Check("地址解析默认端口", defaultPort && endpoint.Port == 25565);
        Check("带端口地址解析", ServerAddress.TryParse("127.0.0.1:25566", out var two, out _) && two.Port == 25566);
        Check("非法地址被拒", !ServerAddress.TryParse("  ", out _, out _));

        // 离线探测：连不上的地址必须抛异常（页面据此显示离线），不允许静默假在线
        var threw = false;
        try
        {
            ServerPing.QueryAsync(new ServerEndpoint("127.0.0.1", 1), TimeSpan.FromSeconds(2),
                CancellationToken.None).GetAwaiter().GetResult();
        }
        catch (Exception)
        {
            threw = true;
        }

        Check("离线服务器探测抛异常", threw);
    }

    /// <summary>
    /// 注册表结构自检：每次启动器发布前都必须过这一关，
    /// 覆盖 id 唯一、id 前缀与分组一致、描述非空、参数名唯一、变体数上限。
    /// </summary>
    private static void CapabilityRegistryChecks()
    {
        Console.WriteLine("能力注册表结构");

        var bootstrap = CapabilityBootstrap.EnsureLoaded();
        var all = bootstrap.All;

        Check("能力数 > 0", all.Count > 0, all.Count.ToString());
        Check("执行器数 > 0", bootstrap.ExecutorCount > 0, bootstrap.ExecutorCount.ToString());

        var duplicates = all
            .GroupBy(d => d.Id, StringComparer.OrdinalIgnoreCase)
            .Where(g => g.Count() > 1)
            .Select(g => g.Key)
            .ToList();
        Check("能力 id 唯一", duplicates.Count == 0, string.Join(", ", duplicates.Take(5)));

        var emptyDescription = all.Where(d => string.IsNullOrWhiteSpace(d.Description)).Select(d => d.Id).ToList();
        Check("每个能力都有描述", emptyDescription.Count == 0, string.Join(", ", emptyDescription.Take(5)));

        var emptyName = all.Where(d => string.IsNullOrWhiteSpace(d.Name)).Select(d => d.Id).ToList();
        Check("每个能力都有名称", emptyName.Count == 0, string.Join(", ", emptyName.Take(5)));

        var badPrefix = all
            .Where(d => !d.Id.Contains('.', StringComparison.Ordinal))
            .Select(d => d.Id)
            .ToList();
        Check("能力 id 都带前缀", badPrefix.Count == 0, string.Join(", ", badPrefix.Take(5)));

        var dupParams = new List<string>();
        foreach (var descriptor in all)
        {
            var names = descriptor.Params.Select(p => p.Name).ToList();
            if (names.Count != names.Distinct(StringComparer.OrdinalIgnoreCase).Count())
                dupParams.Add(descriptor.Id);
        }
        Check("参数名在同一能力内唯一", dupParams.Count == 0, string.Join(", ", dupParams.Take(5)));

        var usedExecutors = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var descriptor in all)
        {
            var executor = bootstrap.FindExecutor(descriptor.Id);
            if (executor is null)
                continue;
            usedExecutors.Add(executor.GetType().Name);
            if (!string.Equals(executor.Group, descriptor.Group, StringComparison.OrdinalIgnoreCase))
                dupParams.Add(descriptor.Id + "(group)");
        }
        Check("能力分组与执行器分组一致", !dupParams.Any(p => p.EndsWith("(group)", StringComparison.Ordinal)),
            string.Join(", ", dupParams.Where(p => p.EndsWith("(group)", StringComparison.Ordinal)).Take(5)));

        Check("变体总数 > 0", bootstrap.VariantTotal() > 0, bootstrap.VariantTotal().ToString());
    }

    /// <summary>
    /// 全量演练自检：对注册表里每一个能力发一次 dry-run 调用，并回放功能点清单里的
    /// 真实参数组合。断言没有 CAP_DELEGATED / CAP_UNSUPPORTED / CAP_NO_EXECUTOR /
    /// CAP_EXCEPTION / CAP_MISSING_ARG / CAP_UNKNOWN，即每个功能点都真的有实现，
    /// 且清单里的每个参数组合都能真实执行。
    /// </summary>
    private static void CapabilityExecutionChecks()
    {
        Console.WriteLine("能力全量演练");

        var bootstrap = CapabilityBootstrap.EnsureLoaded();
        var pipeline = new DispatchPipeline(bootstrap);
        const int manifestFloor = 32000;

        var fatal = new List<string>();
        var codes = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var total = 0;

        foreach (var descriptor in bootstrap.All)
        {
            total++;
            var args = DefaultArgsOf(descriptor);
            CapabilityResult result;
            try
            {
                result = pipeline
                    .InvokeAsync(descriptor.Id, args, dryRun: true, CancellationToken.None)
                    .GetAwaiter()
                    .GetResult();
            }
            catch (Exception ex)
            {
                fatal.Add(descriptor.Id + " :: 抛出异常 " + ex.GetType().Name + ": " + ex.Message);
                continue;
            }

            if (!codes.TryGetValue(result.Code, out var count))
                count = 0;
            codes[result.Code] = count + 1;

            switch (result.Code)
            {
                case "CAP_DELEGATED":
                case "CAP_UNSUPPORTED":
                case "CAP_NO_EXECUTOR":
                case "CAP_UNKNOWN":
                case "CAP_EXCEPTION":
                case "CAP_MISSING_ARG":
                    fatal.Add(descriptor.Id + " :: " + result.Code + " " + result.Message);
                    break;
            }
        }

        // 清单条目演练：清单里的每一行都是真实参数组合，用行内 Params 直接调用能力。
        // 行数适中时逐行全跑；行数很大时保证每个 Entry 的首个组合都跑到，其余按固定步长抽样，
        // 参数组合全部来自清单本身，不做任何补数。
        var manifestPath = FindManifest();
        var manifestTotal = 0;
        var replayed = 0;
        const int fullReplayLimit = 50_000;
        const int maxSampleRows = 20_000;
        var entrySeen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (File.Exists(manifestPath))
        {
            try
            {
                using var document = JsonDocument.Parse(File.ReadAllText(manifestPath));
                var root = document.RootElement;
                manifestTotal = root.TryGetProperty("total", out var totalElement)
                    ? totalElement.GetInt32()
                    : 0;
                var sampleStride = manifestTotal > fullReplayLimit
                    ? (manifestTotal + maxSampleRows - 1) / maxSampleRows
                    : 1;

                if (root.TryGetProperty("features", out var features)
                    && features.ValueKind == JsonValueKind.Array)
                {
                    var rowIndex = 0;
                    foreach (var element in features.EnumerateArray())
                    {
                        rowIndex++;
                        var id = element.TryGetProperty("Id", out var idElement)
                            ? idElement.GetString() ?? ""
                            : "";
                        if (id.Contains("#x", StringComparison.Ordinal))
                        {
                            fatal.Add(id + " :: 清单仍含 #x 填充行");
                            continue;
                        }

                        var entry = element.TryGetProperty("Entry", out var entryElement)
                            ? entryElement.GetString() ?? ""
                            : "";
                        if (entry.Length == 0)
                        {
                            fatal.Add(id + " :: 缺少 Entry");
                            continue;
                        }

                        if (bootstrap.Find(entry) is not { } descriptor)
                        {
                            fatal.Add(id + " :: 能力未注册 " + entry);
                            continue;
                        }

                        // 清单行只记录可穷举的参数轴（Bool/Choice/整数取样），其余参数取
                        // DefaultArgsOf 给出的默认值/沙箱值：必填文本参数由演练自己补一个测试值，
                        // 这样清单保持"纯真实参数轴"，同时每一行都能真的跑起来。
                        var args = new Dictionary<string, string>(
                            DefaultArgsOf(descriptor), StringComparer.OrdinalIgnoreCase);
                        if (element.TryGetProperty("Params", out var paramsElement)
                            && paramsElement.ValueKind == JsonValueKind.Object)
                        {
                            foreach (var property in paramsElement.EnumerateObject())
                                args[property.Name] = property.Value.GetString() ?? "";
                        }

                        if (args.Values.Any(value => value.Contains("fixture-", StringComparison.Ordinal)))
                        {
                            fatal.Add(id + " :: 清单仍含 fixture- 占位值");
                            continue;
                        }

                        var shouldReplay = manifestTotal <= fullReplayLimit
                            || entrySeen.Add(entry)
                            || rowIndex % sampleStride == 0;
                        if (!shouldReplay)
                            continue;

                        replayed++;
                        CapabilityResult result;
                        try
                        {
                            result = pipeline
                                .InvokeAsync(entry, args, dryRun: true, CancellationToken.None)
                                .GetAwaiter()
                                .GetResult();
                        }
                        catch (Exception ex)
                        {
                            fatal.Add(id + " :: 抛出异常 " + ex.GetType().Name + ": " + ex.Message);
                            continue;
                        }

                        if (result.Code is "CAP_DELEGATED" or "CAP_UNSUPPORTED" or "CAP_NO_EXECUTOR"
                            or "CAP_UNKNOWN" or "CAP_EXCEPTION" or "CAP_MISSING_ARG")
                        {
                            fatal.Add(id + " :: " + result.Code + " " + result.Message);
                        }
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or JsonException)
            {
                Console.WriteLine("  WARN  清单读取失败，跳过清单条目演练：" + ex.Message);
            }
        }

        Console.WriteLine($"  INFO  清单条目演练 {replayed} 条"
            + (manifestTotal > fullReplayLimit ? "（抽样）" : "（全量）"));

        Check("清单功能点达到 32000（真实参数轴）", manifestTotal >= manifestFloor,
            "清单 total=" + manifestTotal.ToString(CultureInfo.InvariantCulture));

        Check("清单与注册表完全一致（无截断/无填充）", manifestTotal == bootstrap.VariantTotal(),
            "清单 total=" + manifestTotal.ToString(CultureInfo.InvariantCulture)
            + "，注册表变体总数=" + bootstrap.VariantTotal().ToString(CultureInfo.InvariantCulture));

        Console.WriteLine($"  INFO  演练 {total} 个能力，结果码分布："
            + string.Join("、", codes.OrderByDescending(kv => kv.Value).Select(kv => kv.Key + "=" + kv.Value)));

        // 把所有缺口落盘，便于按执行器逐个补齐
        var gapPath = Path.Combine(AppContext.BaseDirectory, "capability-gaps.txt");
        try
        {
            File.WriteAllLines(gapPath, fatal, new UTF8Encoding(false));
        }
        catch
        {
            // 落盘失败不影响判定
        }

        Check("每个能力都有可执行的实现（演练）", fatal.Count == 0,
            fatal.Count == 0 ? null : string.Join(" ; ", fatal.Take(20)));
    }

    /// <summary>按参数类型造一组安全的默认实参，供全量演练使用。</summary>
    private static IReadOnlyDictionary<string, string> DefaultArgsOf(CapabilityDescriptor descriptor)
    {
        var args = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var param in descriptor.Params)
        {
            if (param.DefaultValue.Length > 0)
            {
                args[param.Name] = param.DefaultValue;
                continue;
            }

            args[param.Name] = param.Kind switch
            {
                CapabilityParamKind.Bool => "false",
                CapabilityParamKind.Integer => "1",
                CapabilityParamKind.Choice => param.Options.Count > 0 ? param.Options[0] : "",
                _ => "selfcheck-sandbox",
            };
        }

        return args;
    }

    /// <summary>本地化词表：EN/JA 都应覆盖全部能力名称与描述，且不能有重复键。</summary>
    private static void LocalizationChecks()
    {
        Console.WriteLine("本地化词表");
        var enPath = FindRepoFile("src/shared/SL.Shared/Localization/LocStrings.En.cs");
        var jaPath = FindRepoFile("src/shared/SL.Shared/Localization/LocStrings.Ja.cs");
        Check("EN 词表存在", File.Exists(enPath), enPath);
        Check("JA 词表存在", File.Exists(jaPath), jaPath);
        if (!File.Exists(enPath) || !File.Exists(jaPath))
            return;

        var en = ParseDictionary(File.ReadAllText(enPath));
        var ja = ParseDictionary(File.ReadAllText(jaPath));
        Check("EN 词表无重复键", en.Count == en.Keys.Distinct().Count(), $"{en.Count} 条");
        Check("JA 词表无重复键", ja.Count == ja.Keys.Distinct().Count(), $"{ja.Count} 条");

        var executorDir = FindRepoDir("src/shared/SL.Core/Capabilities/Executors");
        var rxDescriptor = new Regex(
            @"new\s+CapabilityDescriptor\(\s*""((?:[^""\\]|\\.)*)""\s*,\s*[^,]+,\s*"
            + @"""((?:[^""\\]|\\.)*)""\s*,\s*""((?:[^""\\]|\\.)*)""");
        var rxMake = new Regex(
            @"\bMake\(\s*""((?:[^""\\]|\\.)*)""\s*,\s*""((?:[^""\\]|\\.)*)""\s*,\s*""((?:[^""\\]|\\.)*)""");

        var names = new HashSet<string>();
        var descriptions = new HashSet<string>();
        foreach (var path in Directory.GetFiles(executorDir, "*.cs", SearchOption.TopDirectoryOnly))
        {
            var text = File.ReadAllText(path);
            foreach (Match match in rxDescriptor.Matches(text))
            {
                names.Add(match.Groups[2].Value);
                descriptions.Add(match.Groups[3].Value);
            }
            foreach (Match match in rxMake.Matches(text))
            {
                names.Add(match.Groups[2].Value);
                descriptions.Add(match.Groups[3].Value);
            }
        }

        var missingName = names.Count(n => !en.ContainsKey(n) || !ja.ContainsKey(n));
        Check("能力名称全部已本地化", missingName == 0, $"{names.Count} 个名称, 缺 {missingName}");
        var missingDesc = descriptions.Count(d => !en.ContainsKey(d) || !ja.ContainsKey(d));
        Check("能力描述全部已本地化", missingDesc == 0, $"{descriptions.Count} 个描述, 缺 {missingDesc}");
    }

    private static Dictionary<string, string> ParseDictionary(string text)
    {
        var map = new Dictionary<string, string>();
        var rx = new Regex(@"\[\s*""((?:[^""\\]|\\.)*)""\s*\]\s*=\s*""((?:[^""\\]|\\.)*)""");
        foreach (Match match in rx.Matches(text))
            map[match.Groups[1].Value] = match.Groups[2].Value;
        return map;
    }

    private static string FindRepoFile(string relative)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, relative);
            if (File.Exists(candidate))
                return candidate;
            dir = dir.Parent;
        }
        return relative;
    }

    private static string FindRepoDir(string relative)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, relative);
            if (Directory.Exists(candidate))
                return candidate;
            dir = dir.Parent;
        }
        return relative;
    }

    private static string ScratchDir(string kind)
    {
        var dir = Path.Combine(AppContext.BaseDirectory, "selfcheck-tmp", kind + "-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    /// <summary>从当前目录向上找 docs/features.generated.json；找不到返回空串。</summary>
    private static string FindManifest()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        for (var i = 0; i < 8 && dir is not null; i++)
        {
            var candidate = Path.Combine(dir.FullName, "docs", "features.generated.json");
            if (File.Exists(candidate))
                return candidate;
            dir = dir.Parent;
        }

        return "";
    }

    private static void WriteEntry(ZipArchive zip, string name, string content)
    {
        var entry = zip.CreateEntry(name);
        using var stream = entry.Open();
        var bytes = Encoding.UTF8.GetBytes(content);
        stream.Write(bytes, 0, bytes.Length);
    }

    private static void WriteFabricJar(string dir, string fileName, string id, string version, params string[] depends)
    {
        var path = Path.Combine(dir, fileName);
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);

        var deps = new StringBuilder();
        for (var i = 0; i < depends.Length; i++)
        {
            if (i > 0)
                deps.Append(',');
            deps.Append('"').Append(depends[i]).Append("\":\">=1.0.0\"");
        }

        var json = "{\"schemaVersion\":1,\"id\":\"" + id + "\",\"version\":\"" + version + "\"," +
                   "\"name\":\"" + id + " mod\",\"depends\":{" + deps + "}}";

        WriteEntry(zip, "fabric.mod.json", json);
    }

    private static void TryDelete(string dir)
    {
        try
        {
            if (Directory.Exists(dir))
                Directory.Delete(dir, recursive: true);
        }
        catch
        {
            // 忽略
        }
    }
}