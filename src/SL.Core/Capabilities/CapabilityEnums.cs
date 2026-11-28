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
namespace SL.Core.Capabilities;

/// <summary>功能的危险级别：界面与命令行按同一规则拦截。</summary>
public enum CapabilityRisk
{
    /// <summary>无副作用，可直接执行。</summary>
    Safe,

    /// <summary>会改动用户数据，执行前提示一次。</summary>
    Confirm,

    /// <summary>不可逆或影响面大，必须二次确认。</summary>
    Destructive,
}

/// <summary>参数类型，决定生成器如何穷举变体。</summary>
public enum CapabilityParamKind
{
    /// <summary>布尔开关：穷举 true / false。</summary>
    Bool,

    /// <summary>有限取值：按 Options 穷举。</summary>
    Choice,

    /// <summary>整数：默认不穷举（除非提供 Options）。</summary>
    Integer,

    /// <summary>自由文本：不穷举。</summary>
    Text,
}