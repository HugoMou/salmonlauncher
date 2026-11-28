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
using System.Reflection;

namespace SL.Core.Capabilities.Executors;

/// <summary>自检发现的一条问题。</summary>
/// <param name="Level">ERROR 会让自检失败，WARN 只提示</param>
/// <param name="Code">稳定的问题码</param>
/// <param name="Detail">给人看的说明</param>
public sealed record ToolRegistryFinding(string Level, string Code, string Detail);

/// <summary>注册表自检结果。</summary>
public sealed class ToolRegistryReport
{
    public ToolRegistryReport(IReadOnlyList<ToolRegistryFinding> findings, int descriptors, int variants)
    {
        Findings = findings;
        Descriptors = descriptors;
        Variants = variants;
    }

    /// <summary>全部问题（ERROR 在前）。</summary>
    public IReadOnlyList<ToolRegistryFinding> Findings { get; }

    /// <summary>执行器自己声明的能力条数（含未注册成功的）。</summary>
    public int Descriptors { get; }

    /// <summary>按参数组合展开后的功能点数。</summary>
    public int Variants { get; }

    /// <summary>阻断级问题数。</summary>
    public int Errors => Findings.Count(finding => finding.Level == "ERROR");

    /// <summary>提示级问题数。</summary>
    public int Warnings => Findings.Count(finding => finding.Level == "WARN");

    /// <summary>是否通过（没有阻断级问题）。</summary>
    public bool Ok => Errors == 0;
}

/// <summary>
/// 注册表完整性自检：重新实例化程序集里的全部执行器，核对它们声明的能力与注册表是否一致。
/// 只读反射，不改注册表、不执行任何能力。
/// </summary>
public static class ToolRegistryCheck
{
    /// <summary>执行器分组与能力 id 前缀的约定。</summary>
    private static readonly Dictionary<string, string> GroupPrefixes = new(StringComparer.OrdinalIgnoreCase)
    {
        ["instances"] = "inst.",
        ["diagnostics"] = "diag.",
        ["tools"] = "tool.",
    };

    /// <summary>跑一遍自检。</summary>
    public static ToolRegistryReport Run(CapabilityRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(registry);

        var findings = new List<ToolRegistryFinding>();
        var declared = new List<CapabilityDescriptor>();
        var seenIds = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        var assembly = typeof(CapabilityBootstrap).Assembly;
        Type[] types;
        try
        {
            types = assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException ex)
        {
            types = ex.Types.Where(type => type is not null).Select(type => type!).ToArray();
            findings.Add(new ToolRegistryFinding("WARN", "ASSEMBLY_PARTIAL",
                "程序集类型未全部载入：" + ex.Message));
        }

        foreach (var type in types)
        {
            if (type.IsAbstract || type.IsInterface || !type.IsClass)
                continue;
            if (!typeof(IExecutor).IsAssignableFrom(type))
                continue;

            if (type.GetConstructor(Type.EmptyTypes) is null)
            {
                findings.Add(new ToolRegistryFinding("ERROR", "EXEC_NO_CTOR",
                    "执行器缺少无参构造，注册时会被跳过：" + type.FullName));
                continue;
            }

            IExecutor? executor;
            try
            {
                executor = Activator.CreateInstance(type) as IExecutor;
            }
            catch (Exception ex)
            {
                findings.Add(new ToolRegistryFinding("ERROR", "EXEC_CTOR_FAILED",
                    type.Name + " 构造失败：" + ex.Message));
                continue;
            }

            if (executor is null)
            {
                findings.Add(new ToolRegistryFinding("ERROR", "EXEC_INSTANCE",
                    type.FullName + " 无法转换成 IExecutor"));
                continue;
            }

            var group = executor.Group ?? "";
            if (group.Length == 0)
                findings.Add(new ToolRegistryFinding("ERROR", "EXEC_NO_GROUP",
                    type.Name + " 没有声明分组"));

            var described = 0;
            foreach (var descriptor in executor.Describe())
            {
                described++;
                declared.Add(descriptor);
                CheckDescriptor(registry, descriptor, group, type.Name, seenIds, findings);
            }

            if (described == 0)
                findings.Add(new ToolRegistryFinding("WARN", "EXEC_EMPTY",
                    type.Name + " 没有声明任何能力"));
        }

        if (registry.All.Count == 0)
            findings.Add(new ToolRegistryFinding("ERROR", "REG_EMPTY", "注册表为空，界面与命令行都将没有可执行项"));

        var distinct = declared
            .Select(descriptor => descriptor.Id)
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Count();

        if (registry.All.Count != distinct)
        {
            findings.Add(new ToolRegistryFinding("ERROR", "REG_COUNT",
                $"注册表 {registry.All.Count} 个能力，执行器声明 {distinct} 个不同 id（差额通常是被重复 id 挤掉的）"));
        }

        var ordered = findings
            .OrderByDescending(finding => finding.Level == "ERROR")
            .ThenBy(finding => finding.Code, StringComparer.Ordinal)
            .ToList();

        return new ToolRegistryReport(ordered, declared.Count, declared.Sum(descriptor => descriptor.VariantCount()));
    }

    private static void CheckDescriptor(
        CapabilityRegistry registry,
        CapabilityDescriptor descriptor,
        string group,
        string executorName,
        Dictionary<string, string> seenIds,
        List<ToolRegistryFinding> findings)
    {
        if (string.IsNullOrWhiteSpace(descriptor.Id))
        {
            findings.Add(new ToolRegistryFinding("ERROR", "ID_EMPTY", executorName + " 声明了空 id"));
            return;
        }

        if (!seenIds.TryAdd(descriptor.Id, executorName))
        {
            findings.Add(new ToolRegistryFinding("ERROR", "ID_DUP",
                $"能力 id 重复：{descriptor.Id}（{seenIds[descriptor.Id]} 与 {executorName}）"));
        }

        if (string.IsNullOrWhiteSpace(descriptor.Name) || string.IsNullOrWhiteSpace(descriptor.Description))
            findings.Add(new ToolRegistryFinding("ERROR", "META_EMPTY", descriptor.Id + " 缺少名称或说明"));

        if (!string.IsNullOrWhiteSpace(group)
            && GroupPrefixes.TryGetValue(group, out var prefix)
            && !descriptor.Id.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            findings.Add(new ToolRegistryFinding("WARN", "ID_PREFIX",
                $"{descriptor.Id} 属于分组 {group}，但 id 没有以 {prefix} 开头"));
        }

        if (descriptor.VariantCount() < 1)
            findings.Add(new ToolRegistryFinding("ERROR", "VARIANT", descriptor.Id + " 的参数组合数少于 1"));

        if (registry.Find(descriptor.Id) is null)
            findings.Add(new ToolRegistryFinding("ERROR", "REG_MISSING", "能力未注册：" + descriptor.Id));

        if (registry.FindExecutor(descriptor.Id) is null)
            findings.Add(new ToolRegistryFinding("ERROR", "REG_NO_EXECUTOR", "能力没有执行器：" + descriptor.Id));

        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var param in descriptor.Params)
        {
            if (string.IsNullOrWhiteSpace(param.Name))
            {
                findings.Add(new ToolRegistryFinding("ERROR", "PARAM_NAME", descriptor.Id + " 有空的参数名"));
                continue;
            }

            if (!names.Add(param.Name))
                findings.Add(new ToolRegistryFinding("ERROR", "PARAM_DUP", descriptor.Id + " 的参数重复：" + param.Name));

            switch (param.Kind)
            {
                case CapabilityParamKind.Choice:
                    if (param.Options.Count == 0)
                    {
                        findings.Add(new ToolRegistryFinding("ERROR", "PARAM_OPTIONS",
                            $"{descriptor.Id}.{param.Name} 是 Choice，但没有可选值"));
                        break;
                    }

                    // 只有一个可选值等价于固定参数：不阻断，但值得提示
                    if (param.Options.Count == 1)
                    {
                        findings.Add(new ToolRegistryFinding("WARN", "PARAM_SINGLE_OPTION",
                            $"{descriptor.Id}.{param.Name} 只有一个可选值 {param.Options[0]}，等价于固定参数"));
                    }

                    if (param.DefaultValue.Length > 0
                        && !param.Options.Contains(param.DefaultValue, StringComparer.OrdinalIgnoreCase))
                    {
                        findings.Add(new ToolRegistryFinding("ERROR", "PARAM_DEFAULT",
                            $"{descriptor.Id}.{param.Name} 的默认值 {param.DefaultValue} 不在可选值里"));
                    }

                    break;

                case CapabilityParamKind.Bool:
                    if (param.DefaultValue is not ("true" or "false"))
                        findings.Add(new ToolRegistryFinding("ERROR", "PARAM_BOOL",
                            $"{descriptor.Id}.{param.Name} 是 Bool，但默认值不是 true/false"));
                    break;

                default:
                    if (param.Options.Count > 0)
                        findings.Add(new ToolRegistryFinding("WARN", "PARAM_OPTIONS",
                            $"{descriptor.Id}.{param.Name} 不是 Choice，却带了可选值"));
                    break;
            }
        }
    }
}
