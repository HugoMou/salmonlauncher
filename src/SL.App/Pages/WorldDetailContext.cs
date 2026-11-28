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
namespace SL.App.Pages;

/// <summary>
/// 「世界详情」页的入口上下文：存档列表页选中某个存档后把实例 id 与存档目录名写在这里，
/// 再导航到 <c>inst.world</c>；直接点侧栏进入时两个字段都是空，页面回退到「当前实例的世界列表」。
/// 导航参数只支持简单类型，所以这里用静态字段传递，比塞进 NavigationParameter 更稳。
/// </summary>
public static class WorldDetailContext
{
    /// <summary>目标存档所属实例 id；空表示用当前实例。</summary>
    public static string? InstanceId { get; set; }

    /// <summary>目标存档的目录名（saves 下的目录名，不是显示名）。</summary>
    public static string? WorldName { get; set; }

    /// <summary>记录要查看的世界。</summary>
    public static void Select(string instanceId, string worldName)
    {
        InstanceId = instanceId;
        WorldName = worldName;
    }

    /// <summary>清空选择，回到「世界列表」模式。</summary>
    public static void Clear()
    {
        InstanceId = null;
        WorldName = null;
    }
}
