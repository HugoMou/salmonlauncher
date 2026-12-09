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
using SL.Core.Logging;

namespace SL.Core.Capabilities.Executors;

/// <summary>模组启停域执行器：单个启停、批量启停。</summary>
public sealed class ModToggleCapabilities : IExecutor
{
    /// <inheritdoc />
    public string Group => "mods";

    /// <inheritdoc />
    public IEnumerable<CapabilityDescriptor> Describe()
    {
        yield return new CapabilityDescriptor(
            "mod.toggle",
            Group,
            "启用 / 停用模组",
            "翻转单个模组的 .disabled 后缀，停用时可按需处理依赖它的模组。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("file", true, "模组文件名（可省略 .disabled 后缀）"),
                CapabilityParam.Text("instanceId", false, "实例 id，留空使用最近使用的实例"),
                CapabilityParam.Bool("cascadeDependents", true, "停用时一并停用依赖它的模组"),
                CapabilityParam.Bool("autoEnableDependencies", false, "启用时一并启用它依赖的已停用模组"),
                CapabilityParam.Bool("skipIfDependentsEnabled", false, "仍被其它模组依赖时跳过本次停用"),
            });

        yield return new CapabilityDescriptor(
            "mod.bulkToggle",
            Group,
            "批量启用 / 停用模组",
            "按作用域批量翻转模组状态，停用时可保留加载器前置模组。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id，留空使用最近使用的实例"),
                CapabilityParam.Choice("action", new[] { "enable", "disable" }, "enable", "批量动作"),
                CapabilityParam.Choice("scope", new[] { "all", "enabled", "disabled" }, "all", "候选范围"),
                CapabilityParam.Bool("keepLoaderApis", true, "停用时保留 Fabric API / Cloth Config 等前置模组"),
            });
    }

    /// <inheritdoc />
    public Task<CapabilityResult> ExecuteAsync(CapabilityContext context)
    {
        return context.CapabilityId.ToLowerInvariant() switch
        {
            "mod.toggle" => Task.FromResult(Toggle(context)),
            "mod.bulktoggle" => Task.FromResult(BulkToggle(context)),
            _ => Task.FromResult(CapabilityResult.Fail("CAP_UNSUPPORTED", "未实现：" + context.CapabilityId)),
        };
    }

    // ------------------------------------------------------------ 单个启停

    private static CapabilityResult Toggle(CapabilityContext context)
    {
        var modsDir = ModSupport.ModsDir(context, out var instanceId);
        if (modsDir.Length == 0)
            return CapabilityResult.Fail("MOD_NO_INSTANCE", "未找到可用实例，请先安装或指定 instanceId");

        var requested = context.Get("file");
        if (requested.Length == 0)
            return CapabilityResult.Fail("MOD_NO_FILE", "缺少模组文件名");

        var fileName = ModSupport.ResolveFile(modsDir, requested);
        if (fileName is null)
            return CapabilityResult.Fail("MOD_NOT_FOUND", "模组不存在：" + requested);

        var currentlyEnabled = !fileName.EndsWith(".disabled", StringComparison.OrdinalIgnoreCase);
        var willEnable = !currentlyEnabled;

        var cascade = context.GetBool("cascadeDependents", true);
        var skipWhenDependent = context.GetBool("skipIfDependentsEnabled", false);
        var enableDependencies = context.GetBool("autoEnableDependencies", false);

        var dependents = willEnable
            ? Array.Empty<string>()
            : ModSupport.DependentsOf(modsDir, fileName);

        if (!willEnable && dependents.Count > 0 && skipWhenDependent && !cascade)
        {
            return CapabilityResult.Success(
                "已跳过 " + fileName + "：它仍被 " + ModSupport.Brief(dependents, 3) + " 依赖");
        }

        var dependencies = willEnable && enableDependencies
            ? ModSupport.DisabledDependenciesOf(modsDir, instanceId, fileName)
            : new List<string>();

        if (context.DryRun)
        {
            var plan = "将" + (willEnable ? "启用 " : "停用 ") + fileName;
            if (dependencies.Count > 0)
                plan += "，并启用依赖 " + ModSupport.Brief(dependencies, 3);
            if (!willEnable && cascade && dependents.Count > 0)
                plan += "，并停用依赖方 " + ModSupport.Brief(dependents, 3);
            return CapabilityResult.Planned(plan);
        }

        try
        {
            var changed = new List<string>();
            var state = InstanceRegistry.ToggleMod(instanceId, fileName);

            var after = ModSupport.ResolveFile(modsDir, requested);
            if (after is not null)
                changed.Add(Path.Combine(modsDir, after));

            var message = state ? "已启用 " + (after ?? fileName) : "已停用 " + (after ?? fileName);

            var turnedOn = new List<string>();
            foreach (var dependency in dependencies)
            {
                if (context.Cancellation.IsCancellationRequested)
                    return CapabilityResult.Fail("CAP_CANCELLED", "操作已取消");

                var file = ModSupport.ResolveFile(modsDir, dependency);
                if (file is null || !file.EndsWith(".disabled", StringComparison.OrdinalIgnoreCase))
                    continue;

                if (InstanceRegistry.ToggleMod(instanceId, file))
                {
                    turnedOn.Add(dependency);
                    changed.Add(Path.Combine(modsDir, dependency));
                }
            }

            var cascaded = new List<string>();
            if (!state && cascade)
            {
                foreach (var dependent in dependents)
                {
                    if (context.Cancellation.IsCancellationRequested)
                        return CapabilityResult.Fail("CAP_CANCELLED", "操作已取消");

                    var file = ModSupport.ResolveFile(modsDir, dependent);
                    if (file is null || file.EndsWith(".disabled", StringComparison.OrdinalIgnoreCase))
                        continue;

                    if (!InstanceRegistry.ToggleMod(instanceId, file))
                    {
                        cascaded.Add(dependent);
                        changed.Add(Path.Combine(modsDir, file + ".disabled"));
                    }
                }
            }

            if (turnedOn.Count > 0)
                message += "，并启用依赖 " + ModSupport.Brief(turnedOn, 3);
            if (cascaded.Count > 0)
                message += "，并级联停用 " + cascaded.Count.ToString(CultureInfo.InvariantCulture)
                           + " 个依赖方：" + ModSupport.Brief(cascaded, 4);

            return CapabilityResult.Success(message, changed);
        }
        catch (Exception ex)
        {
            return CapabilityResult.Fail("MOD_TOGGLE_FAILED", "启停失败：" + ex.Message);
        }
    }

    // ------------------------------------------------------------ 批量启停

    private static CapabilityResult BulkToggle(CapabilityContext context)
    {
        var modsDir = ModSupport.ModsDir(context, out var instanceId);
        if (modsDir.Length == 0)
            return CapabilityResult.Fail("MOD_NO_INSTANCE", "未找到可用实例，请先安装或指定 instanceId");

        var action = context.Get("action", "enable").ToLowerInvariant();
        if (action is not ("enable" or "disable"))
            return CapabilityResult.Fail("MOD_BAD_ACTION", "action 只能是 enable 或 disable");

        var scope = context.Get("scope", "all").ToLowerInvariant();
        if (scope is not ("all" or "enabled" or "disabled"))
            return CapabilityResult.Fail("MOD_BAD_SCOPE", "scope 只能是 all / enabled / disabled");

        var wantEnabled = action == "enable";
        var keepApis = context.GetBool("keepLoaderApis", true);

        var mods = ModSupport.SafeListMods(instanceId);
        var candidates = new List<ModInfo>();
        foreach (var info in mods)
        {
            if (scope == "enabled" && !info.Enabled)
                continue;
            if (scope == "disabled" && info.Enabled)
                continue;
            if (info.Enabled == wantEnabled)
                continue;
            if (!wantEnabled && keepApis && ModSupport.IsLoaderApi(info.BaseName))
                continue;
            candidates.Add(info);
        }

        var verb = wantEnabled ? "启用" : "停用";
        if (candidates.Count == 0)
            return CapabilityResult.Success("没有需要" + verb + "的模组（范围 " + scope + "）");

        var names = candidates.Select(c => c.BaseName).ToList();

        if (context.DryRun)
        {
            return CapabilityResult.Planned("将" + verb + " "
                + candidates.Count.ToString(CultureInfo.InvariantCulture) + " 个模组："
                + ModSupport.Brief(names, 5));
        }

        var changed = new List<string>();
        var done = new List<string>();
        var failed = new List<string>();

        foreach (var candidate in candidates)
        {
            if (context.Cancellation.IsCancellationRequested)
                return CapabilityResult.Fail("CAP_CANCELLED", "操作已取消");

            try
            {
                var state = InstanceRegistry.ToggleMod(instanceId, candidate.FileName);
                if (state != wantEnabled)
                {
                    failed.Add(candidate.FileName);
                    continue;
                }

                done.Add(candidate.BaseName);
                var after = ModSupport.ResolveFile(modsDir, candidate.BaseName);
                if (after is not null)
                    changed.Add(Path.Combine(modsDir, after));
            }
            catch (Exception ex)
            {
                AppLog.Warn("ModCaps", "批量启停失败 " + candidate.FileName + "：" + ex.Message);
                failed.Add(candidate.FileName);
            }
        }

        var message = "已" + verb + " " + done.Count.ToString(CultureInfo.InvariantCulture) + " 个模组";
        if (failed.Count > 0)
            message += "，" + failed.Count.ToString(CultureInfo.InvariantCulture) + " 个失败："
                       + ModSupport.Brief(failed, 3);

        return CapabilityResult.Success(message, changed);
    }
}

/// <summary>
/// 模组域执行器共用的路径解析、命名与格式化工具。
/// 与执行器同文件存放，保证「一个文件一个执行器」且不新增非执行器文件。
/// </summary>
internal static class ModSupport
{
    /// <summary>回收站目录名：位于实例 mods 目录内，ListMods 只枚举顶层文件因此不会读到它。</summary>
    internal const string TrashFolder = ".sl-trash";

    /// <summary>回收站文件名的前缀格式（14 位数字时间戳 + 双下划线 + 原文件名）。</summary>
    private const string TrashStampFormat = "yyyyMMddHHmmss";

    /// <summary>解析实例 id：参数优先，其次最近安装的实例。</summary>
    internal static string ResolveInstanceId(CapabilityContext context)
    {
        var explicitId = context.Get("instanceId");
        if (explicitId.Length > 0)
            return explicitId;
        return InstanceRegistry.Latest()?.InstanceId ?? "";
    }

    /// <summary>解析模组目录；没有实例时返回空串。</summary>
    internal static string ModsDir(CapabilityContext context, out string instanceId)
    {
        instanceId = ResolveInstanceId(context);
        if (instanceId.Length == 0)
            return "";
        return InstanceRegistry.ModsDirOf(instanceId);
    }

    /// <summary>回收站目录。</summary>
    internal static string TrashDirOf(string instanceId)
        => Path.Combine(InstanceRegistry.ModsDirOf(instanceId), TrashFolder);

    /// <summary>枚举模组；读取失败时返回空表并记录日志。</summary>
    internal static IReadOnlyList<ModInfo> SafeListMods(string instanceId)
    {
        try
        {
            return InstanceRegistry.ListMods(instanceId);
        }
        catch (Exception ex)
        {
            AppLog.Warn("ModCaps", "枚举模组失败：" + ex.Message);
            return Array.Empty<ModInfo>();
        }
    }

    /// <summary>读取单个模组的元数据；无法识别时返回 null。</summary>
    internal static ModDescriptor? Describe(string modsDir, string fileName)
    {
        if (fileName.Length == 0)
            return null;

        try
        {
            return ModDependencyChecker.Describe(Path.Combine(modsDir, fileName));
        }
        catch (Exception ex)
        {
            AppLog.Warn("ModCaps", "读取元数据失败 " + fileName + "：" + ex.Message);
            return null;
        }
    }

    /// <summary>
    /// 把用户给的名字解析成目录里真实存在的文件名：允许省略 .disabled、忽略大小写。
    /// 含路径分隔符的输入直接拒绝，避免越出 mods 目录。
    /// </summary>
    internal static string? ResolveFile(string modsDir, string requested)
    {
        var name = requested.Trim();
        if (name.Length == 0)
            return null;
        if (name.IndexOfAny(new[] { '/', '\\' }) >= 0)
            return null;

        var candidates = new List<string> { name };
        if (name.EndsWith(".disabled", StringComparison.OrdinalIgnoreCase))
        {
            // 已停用的写法：同时接受启用后的同名文件（启停翻转后仍然能找到）
            candidates.Add(name[..^".disabled".Length]);
        }
        else
        {
            candidates.Add(name + ".disabled");
            if (!name.EndsWith(".jar", StringComparison.OrdinalIgnoreCase))
            {
                candidates.Add(name + ".jar");
                candidates.Add(name + ".jar.disabled");
            }
        }

        foreach (var candidate in candidates)
        {
            if (File.Exists(Path.Combine(modsDir, candidate)))
                return candidate;
        }

        try
        {
            foreach (var path in Directory.EnumerateFiles(modsDir, "*", SearchOption.TopDirectoryOnly))
            {
                var fileName = Path.GetFileName(path);
                foreach (var candidate in candidates)
                {
                    if (fileName.Equals(candidate, StringComparison.OrdinalIgnoreCase))
                        return fileName;
                }
            }
        }
        catch (Exception ex)
        {
            AppLog.Warn("ModCaps", "枚举模组目录失败：" + ex.Message);
        }

        return null;
    }

    /// <summary>去掉 .disabled 与扩展名之后的显示名。</summary>
    internal static string ModBaseName(string fileName)
    {
        var name = fileName.EndsWith(".disabled", StringComparison.OrdinalIgnoreCase)
            ? fileName[..^".disabled".Length]
            : fileName;
        return Path.GetFileNameWithoutExtension(name);
    }

    /// <summary>落进回收站时使用的文件名：时间戳前缀保证同名文件多次删除不会互相覆盖。</summary>
    internal static string TrashNameFor(string fileName)
        => DateTime.Now.ToString(TrashStampFormat, CultureInfo.InvariantCulture) + "__" + fileName;

    /// <summary>从回收站文件名还原原始文件名；不像回收站命名时原样返回。</summary>
    internal static string UntrashName(string trashName)
    {
        var index = trashName.IndexOf("__", StringComparison.Ordinal);
        if (index != TrashStampFormat.Length)
            return trashName;

        foreach (var c in trashName[..index])
        {
            if (!char.IsDigit(c))
                return trashName;
        }

        return trashName[(index + 2)..];
    }

    /// <summary>在目录内取一个不冲突的目标路径（追加 (2)、(3)……）。</summary>
    internal static string UniqueTarget(string dir, string fileName)
    {
        var target = Path.Combine(dir, fileName);
        if (!File.Exists(target))
            return target;

        var stem = Path.GetFileNameWithoutExtension(fileName);
        var ext = Path.GetExtension(fileName);
        for (var i = 2; i < 1000; i++)
        {
            var candidate = Path.Combine(dir,
                stem + " (" + i.ToString(CultureInfo.InvariantCulture) + ")" + ext);
            if (!File.Exists(candidate))
                return candidate;
        }

        return Path.Combine(dir, stem + "-" + Guid.NewGuid().ToString("N")[..8] + ext);
    }

    /// <summary>人类可读的大小。</summary>
    internal static string SizeText(long bytes)
    {
        if (bytes >= 1 << 20)
            return (bytes / (1024.0 * 1024.0)).ToString("F1", CultureInfo.InvariantCulture) + " MB";
        if (bytes >= 1024)
            return (bytes / 1024.0).ToString("F1", CultureInfo.InvariantCulture) + " KB";
        return bytes.ToString(CultureInfo.InvariantCulture) + " B";
    }

    /// <summary>是否加载器前置模组（批量停用时默认保留，否则一停就开不了游戏）。</summary>
    internal static bool IsLoaderApi(string fileName)
    {
        var lower = fileName.ToLowerInvariant();
        return lower.Contains("fabric-api", StringComparison.Ordinal)
            || lower.Contains("fabric_api", StringComparison.Ordinal)
            || lower.Contains("quilted-fabric-api", StringComparison.Ordinal)
            || lower.Contains("cloth-config", StringComparison.Ordinal)
            || lower.Contains("architectury", StringComparison.Ordinal)
            || lower.Contains("kotlinforforge", StringComparison.Ordinal)
            || lower.Contains("owo-lib", StringComparison.Ordinal);
    }

    /// <summary>找出依赖目标模组的其它已启用模组文件名。</summary>
    internal static IReadOnlyList<string> DependentsOf(string modsDir, string fileName)
    {
        var result = new List<string>();
        var targetId = Describe(modsDir, fileName)?.ModId;
        if (string.IsNullOrWhiteSpace(targetId))
            return result;

        try
        {
            foreach (var path in Directory.EnumerateFiles(modsDir, "*.jar", SearchOption.TopDirectoryOnly))
            {
                var name = Path.GetFileName(path);
                if (name.Equals(fileName, StringComparison.OrdinalIgnoreCase))
                    continue;

                var descriptor = ModDependencyChecker.Describe(path);
                if (descriptor is null)
                    continue;
                if (descriptor.DependsOn.Any(dep => dep.Equals(targetId, StringComparison.OrdinalIgnoreCase)))
                    result.Add(name);
            }
        }
        catch (Exception ex)
        {
            AppLog.Warn("ModCaps", "扫描依赖方失败：" + ex.Message);
        }

        return result;
    }

    /// <summary>找出目标模组依赖、但当前处于停用状态的模组文件名。</summary>
    internal static List<string> DisabledDependenciesOf(string modsDir, string instanceId, string fileName)
    {
        var result = new List<string>();
        var descriptor = Describe(modsDir, fileName);
        if (descriptor is null || descriptor.DependsOn.Count == 0)
            return result;

        var wanted = new HashSet<string>(descriptor.DependsOn, StringComparer.OrdinalIgnoreCase);
        foreach (var info in SafeListMods(instanceId))
        {
            if (info.Enabled)
                continue;

            var meta = Describe(modsDir, info.FileName);
            if (meta is null)
                continue;
            if (wanted.Contains(meta.ModId) && !result.Contains(info.FileName))
                result.Add(info.FileName);
        }

        return result;
    }

    /// <summary>把名单压成一句短提示。</summary>
    internal static string Brief(IReadOnlyList<string> items, int limit)
    {
        if (items.Count == 0)
            return "无";
        if (items.Count <= limit)
            return string.Join("、", items);
        return string.Join("、", items.Take(limit)) + " 等 "
               + items.Count.ToString(CultureInfo.InvariantCulture) + " 项";
    }

    /// <summary>CSV 字段转义。</summary>
    internal static string Csv(string value)
        => "\"" + value.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";
}
