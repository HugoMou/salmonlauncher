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
using SL.Core.Instances;

namespace SL.Core.Capabilities.Executors;

/// <summary>
/// 实例启动档位执行器：内存档位、窗口预设、JVM 参数模板、环境变量覆盖。
/// 档位统一写进实例档案 meta/sl-instance-profile.json，窗口预设另外落到 options.txt，
/// JVM 参数另外落到 meta/sl-jvm-args.txt，方便用户直接查看生成结果。
/// </summary>
public sealed class InstanceProfileCapabilities : IExecutor
{
    /// <inheritdoc />
    public string Group => "instances";

    /// <inheritdoc />
    public IEnumerable<CapabilityDescriptor> Describe()
    {
        yield return new CapabilityDescriptor(
            "inst.memoryProfile",
            Group,
            "设置内存档位",
            "把内存上限档位记进实例档案，可用 preview 模式只看不写。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("instanceId", true, "实例 id"),
                CapabilityParam.Choice("mb", new[] { "1024", "2048", "4096", "6144", "8192", "16384" }, "2048", "内存上限（MB）"),
                CapabilityParam.Choice("mode", new[] { "apply", "preview" }, "apply", "写入档案或只预览"),
            });

        yield return new CapabilityDescriptor(
            "inst.windowProfile",
            Group,
            "设置窗口预设",
            "记录分辨率预设，并同步写入 options.txt 的 overrideWidth/overrideHeight/fullscreen。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("instanceId", true, "实例 id"),
                CapabilityParam.Choice("preset", new[] { "854x480", "1280x720", "1600x900", "1920x1080", "fullscreen" }, "1280x720", "窗口分辨率预设"),
                CapabilityParam.Bool("centerWindow", true, "启动时窗口居中"),
                CapabilityParam.Bool("writeOptions", true, "同时写入 options.txt"),
            });

        yield return new CapabilityDescriptor(
            "inst.jvmTemplate",
            Group,
            "设置 JVM 参数模板",
            "按模板 + 垃圾回收器 + GC 日志生成 JVM 参数，写进 meta/sl-jvm-args.txt。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("instanceId", true, "实例 id"),
                CapabilityParam.Choice("template", new[] { "default", "g1-optimized", "lowmem", "debug" }, "default", "参数模板"),
                CapabilityParam.Choice("gc", new[] { "auto", "g1", "zgc", "shenandoah" }, "auto", "垃圾回收器"),
                CapabilityParam.Bool("printGcLog", true, "输出 GC 日志到 logs/gc.log"),
            });

        yield return new CapabilityDescriptor(
            "inst.envSet",
            Group,
            "设置环境变量覆盖",
            "为实例登记一个启动期环境变量覆盖，同名默认覆盖。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("instanceId", true, "实例 id"),
                CapabilityParam.Text("name", true, "环境变量名"),
                CapabilityParam.Text("value", true, "环境变量值"),
                CapabilityParam.Bool("overwrite", true, "同名变量已存在时覆盖"),
                CapabilityParam.Choice("scope", new[] { "instance", "launch", "merged" }, "instance", "作用范围"),
            });
    }

    /// <inheritdoc />
    public Task<CapabilityResult> ExecuteAsync(CapabilityContext context)
    {
        var id = context.CapabilityId.ToLowerInvariant();
        try
        {
            return id switch
            {
                "inst.memoryprofile" => Task.FromResult(MemoryProfile(context)),
                "inst.windowprofile" => Task.FromResult(WindowProfile(context)),
                "inst.jvmtemplate" => Task.FromResult(JvmTemplate(context)),
                "inst.envset" => Task.FromResult(EnvSet(context)),
                _ => Task.FromResult(CapabilityResult.Fail("CAP_UNSUPPORTED", "未实现：" + context.CapabilityId)),
            };
        }
        catch (Exception ex)
        {
            return Task.FromResult(CapabilityResult.Fail("CAP_EXCEPTION", ex.Message));
        }
    }

    // ------------------------------------------------------------ 内存档位

    private static CapabilityResult MemoryProfile(CapabilityContext context)
    {
        var instanceId = context.Get("instanceId");
        if (instanceId.Length == 0)
            return CapabilityResult.Fail("INST_NO_SOURCE", "缺少实例 id");
        if (!InstanceProfileStore.Exists(instanceId))
            return CapabilityResult.Fail("INST_NOT_FOUND", "实例不存在：" + instanceId);

        var mb = context.GetInt("mb", 2048);
        if (mb < 512 || mb > 65536)
            return CapabilityResult.Fail("INST_MEMORY_RANGE", "内存档位需在 512~65536 MB 之间");

        var preview = string.Equals(context.Get("mode", "apply"), "preview", StringComparison.OrdinalIgnoreCase);
        var availableMb = AvailableMemoryMb();
        var note = availableMb > 0 && mb > availableMb
            ? "（已超过本机可用 " + availableMb + " MB，可能被系统回收）"
            : "";

        if (context.DryRun)
            return CapabilityResult.Planned("将把实例 " + instanceId + " 的内存档位设为 " + mb + " MB");

        if (preview)
            return CapabilityResult.Success("档位预览：-Xms" + Math.Min(mb, 1024) + "M -Xmx" + mb + "M" + note + "（未写入）");

        var profile = InstanceProfileStore.Load(instanceId);
        profile.MemoryMb = mb;
        InstanceProfileStore.Save(instanceId, profile);

        return CapabilityResult.Success(
            "已把实例 " + instanceId + " 的内存档位记为 " + mb + " MB" + note,
            new[] { InstanceProfileStore.PathOf(instanceId) });
    }

    private static int AvailableMemoryMb()
    {
        try
        {
            var bytes = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes;
            return bytes <= 0 ? 0 : (int)Math.Min(int.MaxValue, bytes / (1024 * 1024));
        }
        catch (Exception)
        {
            return 0;
        }
    }

    // ------------------------------------------------------------ 窗口预设

    private static CapabilityResult WindowProfile(CapabilityContext context)
    {
        var instanceId = context.Get("instanceId");
        if (instanceId.Length == 0)
            return CapabilityResult.Fail("INST_NO_SOURCE", "缺少实例 id");
        if (!InstanceProfileStore.Exists(instanceId))
            return CapabilityResult.Fail("INST_NOT_FOUND", "实例不存在：" + instanceId);

        var preset = context.Get("preset", "1280x720");
        var fullscreen = string.Equals(preset, "fullscreen", StringComparison.OrdinalIgnoreCase);
        var width = 1920;
        var height = 1080;

        if (!fullscreen && !TryParseResolution(preset, out width, out height))
            return CapabilityResult.Fail("INST_BAD_PRESET", "无法识别的窗口预设：" + preset);
        if (width < 320 || height < 240 || width > 8192 || height > 8192)
            return CapabilityResult.Fail("INST_BAD_PRESET", "窗口尺寸超出合理范围：" + preset);

        var center = context.GetBool("centerWindow", true);
        var writeOptions = context.GetBool("writeOptions", true);

        if (context.DryRun)
            return CapabilityResult.Planned("将把实例 " + instanceId + " 的窗口预设设为 " + preset + (writeOptions ? "，并写入 options.txt" : ""));

        try
        {
            var changed = new List<string>();
            var instanceDir = InstanceProfileStore.InstanceDirOf(instanceId);

            var profile = InstanceProfileStore.Load(instanceId);
            profile.WindowPreset = preset;
            profile.WindowCenter = center;
            InstanceProfileStore.Save(instanceId, profile);
            changed.Add(InstanceProfileStore.PathOf(instanceId));

            if (writeOptions)
            {
                var optionsPath = Path.Combine(instanceDir, "options.txt");
                UpdateOptions(optionsPath, fullscreen, fullscreen ? 0 : width, fullscreen ? 0 : height);
                changed.Add(optionsPath);
            }

            var sizeText = fullscreen ? "全屏" : width + "x" + height;
            return CapabilityResult.Success(
                "窗口预设 " + sizeText + (center ? "，启动时居中" : "") + (writeOptions ? "，options.txt 已同步" : "，未改 options.txt"),
                changed);
        }
        catch (Exception ex)
        {
            return CapabilityResult.Fail("INST_WINDOW_FAILED", ex.Message);
        }
    }

    private static bool TryParseResolution(string preset, out int width, out int height)
    {
        width = 0;
        height = 0;
        var parts = preset.Split('x');
        if (parts.Length != 2)
            return false;

        return int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out width)
               && int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out height);
    }

    private static void UpdateOptions(string path, bool fullscreen, int width, int height)
    {
        var lines = File.Exists(path)
            ? new List<string>(File.ReadAllLines(path))
            : new List<string>();

        SetOption(lines, "fullscreen", fullscreen ? "true" : "false");
        SetOption(lines, "overrideWidth", width.ToString(CultureInfo.InvariantCulture));
        SetOption(lines, "overrideHeight", height.ToString(CultureInfo.InvariantCulture));

        File.WriteAllText(path, string.Join("\n", lines) + "\n");
    }

    private static void SetOption(List<string> lines, string key, string value)
    {
        var prefix = key + ":";
        for (var i = 0; i < lines.Count; i++)
        {
            if (lines[i].StartsWith(prefix, StringComparison.Ordinal))
            {
                lines[i] = prefix + value;
                return;
            }
        }

        lines.Add(prefix + value);
    }

    // ------------------------------------------------------------ JVM 参数模板

    private static CapabilityResult JvmTemplate(CapabilityContext context)
    {
        var instanceId = context.Get("instanceId");
        if (instanceId.Length == 0)
            return CapabilityResult.Fail("INST_NO_SOURCE", "缺少实例 id");
        if (!InstanceProfileStore.Exists(instanceId))
            return CapabilityResult.Fail("INST_NOT_FOUND", "实例不存在：" + instanceId);

        var template = context.Get("template", "default");
        var gc = context.Get("gc", "auto");
        var printGc = context.GetBool("printGcLog", true);

        var profile = InstanceProfileStore.Load(instanceId);
        var memory = profile.MemoryMb > 0 ? profile.MemoryMb : 2048;
        var arguments = BuildJvmArguments(template, gc, printGc, memory);
        var line = string.Join(" ", arguments);

        if (context.DryRun)
            return CapabilityResult.Planned("将把实例 " + instanceId + " 的 JVM 模板设为 " + template + "（" + gc + "）：" + line);

        try
        {
            var metaDir = Path.Combine(InstanceProfileStore.InstanceDirOf(instanceId), "meta");
            Directory.CreateDirectory(metaDir);
            var argsFile = Path.Combine(metaDir, "sl-jvm-args.txt");
            File.WriteAllText(argsFile, line + Environment.NewLine);

            profile.JvmTemplate = template;
            profile.JvmGc = gc;
            profile.JvmPrintGc = printGc;
            profile.JvmArguments = new List<string>(arguments);
            InstanceProfileStore.Save(instanceId, profile);

            return CapabilityResult.Success("已生成 JVM 参数：" + line, new[] { argsFile });
        }
        catch (Exception ex)
        {
            return CapabilityResult.Fail("INST_JVM_FAILED", ex.Message);
        }
    }

    private static List<string> BuildJvmArguments(string template, string gc, bool printGc, int memoryMb)
    {
        var heap = memoryMb > 0 ? memoryMb : 2048;
        var arguments = new List<string>
        {
            "-Xms" + Math.Min(heap, 1024).ToString(CultureInfo.InvariantCulture) + "M",
            "-Xmx" + heap.ToString(CultureInfo.InvariantCulture) + "M",
        };

        switch (template.ToLowerInvariant())
        {
            case "g1-optimized":
                arguments.AddRange(new[]
                {
                    "-XX:+UseG1GC",
                    "-XX:G1NewSizePercent=20",
                    "-XX:G1ReservePercent=20",
                    "-XX:MaxGCPauseMillis=50",
                    "-XX:G1HeapRegionSize=32M",
                });
                break;

            case "lowmem":
                arguments.AddRange(new[]
                {
                    "-XX:+UseSerialGC",
                    "-XX:TieredStopAtLevel=1",
                    "-XX:ActiveProcessorCount=2",
                    "-XX:MaxGCPauseMillis=60",
                });
                break;

            case "debug":
                arguments.AddRange(new[]
                {
                    "-XX:+UnlockDiagnosticVMOptions",
                    "-XX:+LogCompilation",
                    "-Dsl.debug=true",
                });
                break;

            default:
                arguments.Add("-XX:MaxGCPauseMillis=50");
                break;
        }

        switch (gc.ToLowerInvariant())
        {
            case "g1":
                arguments.Add("-XX:+UseG1GC");
                break;
            case "zgc":
                arguments.Add("-XX:+UseZGC");
                break;
            case "shenandoah":
                arguments.Add("-XX:+UseShenandoahGC");
                break;
            default:
                // auto：沿用模板自带的回收器设置。
                break;
        }

        if (printGc)
            arguments.Add("-Xlog:gc*:file=logs/gc.log:time,uptime:filecount=5,filesize=1M");

        return arguments;
    }

    // ------------------------------------------------------------ 环境变量覆盖

    private static CapabilityResult EnvSet(CapabilityContext context)
    {
        var instanceId = context.Get("instanceId");
        var name = context.Get("name").Trim();
        var value = context.Get("value");

        if (instanceId.Length == 0)
            return CapabilityResult.Fail("INST_NO_SOURCE", "缺少实例 id");
        if (name.Length == 0)
            return CapabilityResult.Fail("INST_NO_ENV_NAME", "环境变量名不能为空");
        if (!IsValidEnvironmentName(name))
            return CapabilityResult.Fail("INST_ENV_NAME_INVALID", "环境变量名只能由字母、数字与下划线组成，且不能以数字开头");
        if (!InstanceProfileStore.Exists(instanceId))
            return CapabilityResult.Fail("INST_NOT_FOUND", "实例不存在：" + instanceId);

        var overwrite = context.GetBool("overwrite", true);
        var scope = context.Get("scope", "instance");

        if (context.DryRun)
            return CapabilityResult.Planned("将为实例 " + instanceId + " 设置环境变量 " + name + "（" + scope + "）");

        try
        {
            var profile = InstanceProfileStore.Load(instanceId);
            var existingKey = FindEnvironmentKey(profile.Environment, name);

            if (existingKey is not null && !overwrite)
                return CapabilityResult.Fail("INST_ENV_EXISTS", "环境变量已存在：" + existingKey);

            if (existingKey is not null)
                profile.Environment.Remove(existingKey);

            profile.Environment[name] = value;
            profile.EnvScope = scope;
            InstanceProfileStore.Save(instanceId, profile);

            return CapabilityResult.Success(
                "已登记环境变量 " + name + "（" + scope + "），当前共 " + profile.Environment.Count + " 条覆盖",
                new[] { InstanceProfileStore.PathOf(instanceId) });
        }
        catch (Exception ex)
        {
            return CapabilityResult.Fail("INST_ENV_FAILED", ex.Message);
        }
    }

    private static string? FindEnvironmentKey(Dictionary<string, string> environment, string name)
    {
        foreach (var key in environment.Keys)
        {
            if (string.Equals(key, name, StringComparison.OrdinalIgnoreCase))
                return key;
        }

        return null;
    }

    private static bool IsValidEnvironmentName(string name)
    {
        var first = name[0];
        if (!char.IsLetter(first) && first != '_')
            return false;

        foreach (var ch in name)
        {
            if (!char.IsLetterOrDigit(ch) && ch != '_')
                return false;
        }

        return true;
    }
}
