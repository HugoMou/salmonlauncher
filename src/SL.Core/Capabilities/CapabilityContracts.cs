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

namespace SL.Core.Capabilities;

/// <summary>统一执行结果：界面、命令行、自检共用同一结构。</summary>
public sealed record CapabilityResult(
    bool Ok,
    string Code,
    string Message,
    IReadOnlyList<string> ChangedPaths,
    string? UndoToken)
{
    /// <summary>成功。</summary>
    public static CapabilityResult Success(string message,
        IReadOnlyList<string>? changedPaths = null, string? undoToken = null)
        => new(true, "OK", message, changedPaths ?? Array.Empty<string>(), undoToken);

    /// <summary>失败：Code 供界面与脚本判断，Message 给人看。</summary>
    public static CapabilityResult Fail(string code, string message)
        => new(false, code, message, Array.Empty<string>(), null);

    /// <summary>dry-run 成功（未落盘）。</summary>
    public static CapabilityResult Planned(string message)
        => new(true, "DRY_RUN", message, Array.Empty<string>(), null);
}

/// <summary>一次能力调用的上下文：参数、作用域、是否演练。</summary>
public sealed class CapabilityContext
{
    public CapabilityContext(
        string capabilityId,
        IReadOnlyDictionary<string, string> args,
        bool dryRun,
        CancellationToken cancellation)
    {
        CapabilityId = capabilityId;
        Args = args;
        DryRun = dryRun;
        Cancellation = cancellation;
    }

    /// <summary>被调用的能力 id。</summary>
    public string CapabilityId { get; }

    /// <summary>参数表（字符串键值，便于界面与命令行统一处理）。</summary>
    public IReadOnlyDictionary<string, string> Args { get; }

    /// <summary>true 表示只做校验与计划，不写磁盘。</summary>
    public bool DryRun { get; }

    /// <summary>取消令牌。</summary>
    public CancellationToken Cancellation { get; }

    /// <summary>取字符串参数。</summary>
    public string Get(string name, string fallback = "")
        => Args.TryGetValue(name, out var value) && value.Length > 0 ? value : fallback;

    /// <summary>取布尔参数。</summary>
    public bool GetBool(string name, bool fallback = false)
    {
        var raw = Get(name, "");
        if (raw.Length == 0)
            return fallback;
        return bool.TryParse(raw, out var parsed) ? parsed : fallback;
    }

    /// <summary>取整数参数。</summary>
    public int GetInt(string name, int fallback = 0)
    {
        var raw = Get(name, "");
        if (raw.Length == 0)
            return fallback;
        return int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : fallback;
    }
}

/// <summary>能力执行器：一个执行器声明若干能力并负责执行。</summary>
public interface IExecutor
{
    /// <summary>所属分组（用于界面归类与自检统计）。</summary>
    string Group { get; }

    /// <summary>声明本执行器提供的全部能力。</summary>
    IEnumerable<CapabilityDescriptor> Describe();

    /// <summary>执行一次调用。</summary>
    Task<CapabilityResult> ExecuteAsync(CapabilityContext context);
}