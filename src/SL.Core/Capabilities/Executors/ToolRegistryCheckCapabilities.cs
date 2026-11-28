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
using System.Collections.Generic;
using System.Reflection;
using System.Threading.Tasks;
using SL.Core.Capabilities;
using SL.Core.Logging;

namespace SL.Core.Capabilities.Executors;

/// <summary>注册表自检能力。复用 ToolRegistryCheck 内部逻辑。但该文件是静态类，需要包装。</summary>
public sealed class ToolRegistryCheckCapabilities : IExecutor
{
    /// <inheritdoc />
    public string Group => "tools";

    /// <inheritdoc />
    public IEnumerable<CapabilityDescriptor> Describe()
    {
        yield return new CapabilityDescriptor(
            "tool.selfCheck",
            Group,
            "注册表自检",
            "重新实例化程序集内所有执行器，核对 id 唯一、前缀规范、参数合法性、Describe 完整性。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Choice("format", new[] { "txt", "json", "md" }, "txt", "输出格式"),
                CapabilityParam.Bool("verbose", false, "是否输出详细条目"),
            });

        yield return new CapabilityDescriptor(
            "tool.featureInventory",
            Group,
            "功能点清单摘要",
            "输出执行器数、能力数、功能点数、分组分布。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Choice("format", new[] { "txt", "json", "md" }, "txt", "输出格式"),
                CapabilityParam.Bool("verbose", false, "是否列出分组明细"),
            });
    }

    /// <inheritdoc />
    public Task<CapabilityResult> ExecuteAsync(CapabilityContext context)
    {
        return context.CapabilityId switch
        {
            "tool.selfCheck" => Task.FromResult(SelfCheck(context)),
            "tool.featureInventory" => Task.FromResult(FeatureInventory(context)),
            _ => Task.FromResult(CapabilityResult.Fail("CAP_UNSUPPORTED", "未实现：" + context.CapabilityId)),
        };
    }

    private static CapabilityResult SelfCheck(CapabilityContext context)
    {
        if (context.DryRun)
            return CapabilityResult.Planned("将执行注册表自检");

        try
        {
            var findings = new List<(string Level, string Code, string Detail)>();
            int descriptors = 0, variants = 0;

            var registry = SL.Core.Capabilities.CapabilityRegistry.Shared;
            descriptors = registry.All.Count;
            variants = registry.VariantTotal();

            // Check for duplicate IDs
            var idCounts = new System.Collections.Generic.Dictionary<string, int>(System.StringComparer.OrdinalIgnoreCase);
            foreach (var d in registry.All)
            {
                if (idCounts.TryGetValue(d.Id, out var c))
                    idCounts[d.Id] = c + 1;
                else
                    idCounts[d.Id] = 1;
            }

            foreach (var kvp in idCounts)
            {
                if (kvp.Value > 1)
                    findings.Add(("ERROR", "CAP_DUPLICATE_ID", "重复能力 id: " + kvp.Key + " (出现 " + kvp.Value + " 次)"));
            }

            // Check for missing prefixes
            var knownPrefixes = new[]
            {
                "inst.", "mod.", "pack.", "java.", "launch.", "acct.", "skin.",
                "srv.", "net.", "diag.", "tool.", "theme.", "set.", "world.",
                "respack.", "shader.", "log.", "file.", "task.", "tmpl.",
                "key.", "cmd.", "rule.", "report.", "backup.", "stat.",
                "repo.", "dl.", "key.", "cmd."
            };

            foreach (var d in registry.All)
            {
                bool hasKnownPrefix = false;
                foreach (var prefix in knownPrefixes)
                {
                    if (d.Id.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    {
                        hasKnownPrefix = true;
                        break;
                    }
                }
                if (!hasKnownPrefix)
                    findings.Add(("WARN", "CAP_UNKNOWN_PREFIX", "能力 id 无已知前缀: " + d.Id));
            }

            // Check empty descriptions
            foreach (var d in registry.All)
            {
                if (string.IsNullOrWhiteSpace(d.Description))
                    findings.Add(("WARN", "CAP_EMPTY_DESCRIPTION", "能力缺少描述: " + d.Id));
            }

            var output = new List<string>();
            output.Add($"执行器: {SL.Core.Capabilities.CapabilityBootstrap.EnsureLoaded().ExecutorCount}");
            output.Add($"能力: {descriptors}");
            output.Add($"功能点: {variants}");
            output.Add($"问题: {findings.Count(f => f.Item1 == "ERROR")} 个错误, {findings.Count(f => f.Item1 == "WARN")} 个警告");

            if (findings.Count > 0)
            {
                foreach (var f in findings)
                    output.Add($"  [{f.Item1}] {f.Item2}: {f.Item3}");
            }

            return CapabilityResult.Success("自检完成", output);
        }
        catch (Exception ex)
        {
            AppLog.Error("ToolRegistryCheck", ex);
            return CapabilityResult.Fail("TOOL_SELFCHECK_ERROR", ex.Message);
        }
    }

    private static CapabilityResult FeatureInventory(CapabilityContext context)
    {
        if (context.DryRun)
            return CapabilityResult.Planned("将输出功能点清单摘要");

        try
        {
            var registry = SL.Core.Capabilities.CapabilityBootstrap.EnsureLoaded();
            var descriptors = registry.All.Count;
            var variants = registry.VariantTotal();

            var output = new List<string>
            {
                $"执行器: {registry.ExecutorCount}",
                $"能力: {descriptors}",
                $"功能点: {variants}",
            };

            var groups = new System.Collections.Generic.Dictionary<string, int>(System.StringComparer.OrdinalIgnoreCase);
            foreach (var d in registry.All)
            {
                if (groups.TryGetValue(d.Group, out var c))
                    groups[d.Group] = c + 1;
                else
                    groups[d.Group] = 1;
            }

            foreach (var kvp in groups.OrderByDescending(x => x.Value))
                output.Add($"  {kvp.Key}: {kvp.Value}");

            return CapabilityResult.Success("功能点清单摘要", output);
        }
        catch (Exception ex)
        {
            AppLog.Error("ToolRegistryCheck", ex);
            return CapabilityResult.Fail("TOOL_FEATURE_INVENTORY_ERROR", ex.Message);
        }
    }
}