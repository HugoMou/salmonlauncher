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
using System.Diagnostics;
using SL.Core.Logging;

namespace SL.Core.Capabilities;

/// <summary>
/// 统一调用管线：解析 → 校验 → 执行 → 结果 + 可撤销令牌 + 本地审计。
/// 界面、命令行、自检全部走这里，保证行为一致。
/// </summary>
public sealed class DispatchPipeline
{
    private readonly CapabilityRegistry _registry;
    private readonly UndoStack _undo = new();

    public DispatchPipeline(CapabilityRegistry registry)
    {
        _registry = registry ?? throw new ArgumentNullException(nameof(registry));
    }

    /// <summary>共享管线（使用共享注册表）。</summary>
    public static DispatchPipeline Shared { get; } = new(CapabilityRegistry.Shared);

    /// <summary>撤销栈。</summary>
    public UndoStack Undo => _undo;

    /// <summary>调用一个能力。</summary>
    public async Task<CapabilityResult> InvokeAsync(
        string capabilityId,
        IReadOnlyDictionary<string, string>? args = null,
        bool dryRun = false,
        CancellationToken cancellation = default)
    {
        var descriptor = _registry.Find(capabilityId);
        if (descriptor is null)
            return CapabilityResult.Fail("CAP_UNKNOWN", "未知功能点：" + capabilityId);

        var executor = _registry.FindExecutor(capabilityId);
        if (executor is null)
            return CapabilityResult.Fail("CAP_NO_EXECUTOR", "功能点没有执行器：" + capabilityId);

        var merged = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var param in descriptor.Params)
        {
            if (param.DefaultValue.Length > 0)
                merged[param.Name] = param.DefaultValue;
        }

        if (args is not null)
        {
            foreach (var pair in args)
                merged[pair.Key] = pair.Value;
        }

        // 必填校验
        foreach (var param in descriptor.Params)
        {
            if (!param.Required)
                continue;
            if (!merged.TryGetValue(param.Name, out var value) || value.Length == 0)
                return CapabilityResult.Fail("CAP_MISSING_ARG", "缺少必填参数：" + param.Name);
        }

        var context = new CapabilityContext(capabilityId, merged, dryRun, cancellation);
        var stopwatch = Stopwatch.StartNew();

        try
        {
            var result = await executor.ExecuteAsync(context).ConfigureAwait(false);
            stopwatch.Stop();

            if (dryRun && result.Ok && result.Code == "OK")
                result = CapabilityResult.Planned(result.Message);

            AppLog.Info("Capabilities",
                $"{capabilityId} dry={dryRun} ok={result.Ok} code={result.Code} {stopwatch.ElapsedMilliseconds}ms");

            return result;
        }
        catch (OperationCanceledException)
        {
            stopwatch.Stop();
            AppLog.Warn("Capabilities", capabilityId + " 已取消");
            return CapabilityResult.Fail("CAP_CANCELLED", "操作已取消");
        }
        catch (Exception ex)
        {
            stopwatch.Stop();
            AppLog.Error("Capabilities", ex);
            return CapabilityResult.Fail("CAP_EXCEPTION", ex.Message);
        }
    }

    /// <summary>登记一步可撤销操作；返回的令牌已随结果交给调用方。</summary>
    public void RegisterUndo(string token, string description, Func<Task> action)
        => _undo.Push(token, description, action);
}