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
using SL.Core.Logging;

namespace SL.Core.Capabilities;

/// <summary>
/// 能力注册表：所有功能点的唯一索引，界面命令面板、命令行与自检都从这里取。
/// </summary>
public sealed class CapabilityRegistry
{
    private readonly Dictionary<string, CapabilityDescriptor> _descriptors =
        new(StringComparer.OrdinalIgnoreCase);

    private readonly Dictionary<string, IExecutor> _executors =
        new(StringComparer.OrdinalIgnoreCase);

    /// <summary>进程级共享实例。</summary>
    public static CapabilityRegistry Shared { get; } = new();

    /// <summary>已注册的全部能力（按 id 排序）。</summary>
    public IReadOnlyList<CapabilityDescriptor> All
        => _descriptors.Values.OrderBy(d => d.Id, StringComparer.Ordinal).ToList();

    /// <summary>已注册的执行器数量（按执行器类型去重）。</summary>
    public int ExecutorCount => _executors.Values.Select(e => e.GetType()).Distinct().Count();

    /// <summary>注册一个执行器及其声明的全部能力。</summary>
    public void Register(IExecutor executor)
    {
        ArgumentNullException.ThrowIfNull(executor);

        foreach (var descriptor in executor.Describe())
        {
            if (string.IsNullOrWhiteSpace(descriptor.Id))
                continue;

            if (_descriptors.ContainsKey(descriptor.Id))
            {
                AppLog.Warn("Capabilities", "重复注册的能力 id 被忽略：" + descriptor.Id);
                continue;
            }

            _descriptors[descriptor.Id] = descriptor;
            _executors[descriptor.Id] = executor;
        }
    }

    /// <summary>按 id 查询能力描述。</summary>
    public CapabilityDescriptor? Find(string id)
        => _descriptors.TryGetValue(id, out var descriptor) ? descriptor : null;

    /// <summary>按 id 查询执行器。</summary>
    public IExecutor? FindExecutor(string id)
        => _executors.TryGetValue(id, out var executor) ? executor : null;

    /// <summary>按分组归并，供界面按域展示。</summary>
    public IReadOnlyList<IGrouping<string, CapabilityDescriptor>> ByGroup()
        => _descriptors.Values
            .GroupBy(d => d.Group, StringComparer.OrdinalIgnoreCase)
            .OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase)
            .ToList();

    /// <summary>参数组合展开后的功能点总数。</summary>
    public int VariantTotal()
        => _descriptors.Values.Sum(d => d.VariantCount());

    /// <summary>清空（仅测试使用）。</summary>
    internal void Reset()
    {
        _descriptors.Clear();
        _executors.Clear();
    }
}