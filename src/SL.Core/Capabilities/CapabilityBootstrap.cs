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
using SL.Core.Logging;

namespace SL.Core.Capabilities;

/// <summary>
/// 启动时把所有 <see cref="IExecutor"/> 实现自动注册进注册表。
/// 用反射发现，新增执行器只需新建文件，不必改任何共享代码，避免并行开发冲突。
/// </summary>
public static class CapabilityBootstrap
{
    private static bool _loaded;

    /// <summary>确保已注册（幂等）。</summary>
    public static CapabilityRegistry EnsureLoaded()
    {
        if (_loaded)
            return CapabilityRegistry.Shared;

        _loaded = true;

        try
        {
            RegisterFromAssembly(typeof(CapabilityBootstrap).Assembly);
        }
        catch (Exception ex)
        {
            AppLog.Error("Capabilities", ex);
        }

        AppLog.Info("Capabilities",
            $"已注册 {CapabilityRegistry.Shared.ExecutorCount} 个执行器 / " +
            $"{CapabilityRegistry.Shared.All.Count} 个能力 / " +
            $"{CapabilityRegistry.Shared.VariantTotal()} 个功能点");

        return CapabilityRegistry.Shared;
    }

    /// <summary>注册指定程序集内的全部执行器。</summary>
    public static void RegisterFromAssembly(Assembly assembly)
    {
        foreach (var type in assembly.GetTypes())
        {
            if (type.IsAbstract || type.IsInterface || !type.IsClass)
                continue;
            if (!typeof(IExecutor).IsAssignableFrom(type))
                continue;
            if (type.GetConstructor(Type.EmptyTypes) is null)
            {
                AppLog.Warn("Capabilities", "执行器缺少无参构造，已跳过：" + type.FullName);
                continue;
            }

            if (Activator.CreateInstance(type) is IExecutor executor)
                CapabilityRegistry.Shared.Register(executor);
        }
    }
}