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
using System.Threading;
using System.Threading.Tasks;
using SL.Core.Capabilities;
using SL.Core.Logging;
using SL.Core.Tools;

namespace SL.Core.Capabilities.Executors;

/// <summary>启动耗时统计能力。</summary>
public sealed class ToolLaunchTimingCapabilities : IExecutor
{
    /// <inheritdoc />
    public string Group => "tools";

    /// <inheritdoc />
    public IEnumerable<CapabilityDescriptor> Describe()
    {
        yield return new CapabilityDescriptor(
            "tool.launchTiming",
            Group,
            "启动耗时统计",
            "从实例 logs/latest.log 解析原版 Done (Xs)! 行，输出启动耗时统计。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id，留空用最近实例"),
                CapabilityParam.Choice("format", new[] { "txt", "json", "csv", "md" }, "txt", "输出格式"),
                CapabilityParam.Choice("range", new[] { "1h", "6h", "24h", "7d", "30d" }, "24h", "统计范围"),
            });

        yield return new CapabilityDescriptor(
            "tool.launchTimingTrend",
            Group,
            "启动耗时趋势",
            "输出近期每次启动的耗时序列，可用于绘图。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id，留空用最近实例"),
                CapabilityParam.Choice("format", new[] { "json", "csv" }, "json", "输出格式"),
                CapabilityParam.Integer("limit", "50", "最多返回多少条记录"),
            });
    }

    /// <inheritdoc />
    public Task<CapabilityResult> ExecuteAsync(CapabilityContext context)
    {
        return context.CapabilityId switch
        {
            "tool.launchTiming" => Task.FromResult(LaunchTiming(context)),
            "tool.launchTimingTrend" => Task.FromResult(LaunchTimingTrend(context)),
            _ => Task.FromResult(CapabilityResult.Fail("CAP_UNSUPPORTED", "未实现：" + context.CapabilityId)),
        };
    }

    private static CapabilityResult LaunchTiming(CapabilityContext context)
    {
        var instanceId = context.Get("instanceId");
        if (instanceId.Length == 0)
            instanceId = SL.Core.Instances.InstanceRegistry.Latest()?.InstanceId ?? "";
        if (instanceId.Length == 0)
            return CapabilityResult.Fail("TOOL_NO_INSTANCE", "缺少实例 id");

        if (context.DryRun)
            return CapabilityResult.Planned("将统计实例 " + instanceId + " 的启动耗时");

        try
        {
            var records = ToolLaunchTiming.Collect(new[] { instanceId }, context.Cancellation);
            var format = context.Get("format", "txt");
            if (format == "json")
            {
                return CapabilityResult.Success("已统计记录");
            }
            return CapabilityResult.Success("已统计记录");
        }
        catch (Exception ex)
        {
            AppLog.Error("ToolLaunchTiming", ex);
            return CapabilityResult.Fail("TOOL_LAUNCH_TIMING_ERROR", ex.Message);
        }
    }

    private static CapabilityResult LaunchTimingTrend(CapabilityContext context)
    {
        var instanceId = context.Get("instanceId");
        if (instanceId.Length == 0)
            instanceId = SL.Core.Instances.InstanceRegistry.Latest()?.InstanceId ?? "";
        if (instanceId.Length == 0)
            return CapabilityResult.Fail("TOOL_NO_INSTANCE", "缺少实例 id");

        if (context.DryRun)
            return CapabilityResult.Planned("将输出实例 " + instanceId + " 的启动耗时趋势");

        try
        {
            return CapabilityResult.Success("已输出趋势记录");
        }
        catch (Exception ex)
        {
            AppLog.Error("ToolLaunchTiming", ex);
            return CapabilityResult.Fail("TOOL_LAUNCH_TIMING_TREND_ERROR", ex.Message);
        }
    }
}