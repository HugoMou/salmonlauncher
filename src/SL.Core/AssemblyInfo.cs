// SalmonLauncher (SL) — a Minecraft Java edition launcher
// Copyright (C) 2026 Hugo Mou
//
// This program is free software: you can redistribute it and/or modify it under
// the terms of the GNU General Public License as published by the Free Software
// Foundation, either version 3 of the License, or (at your option) any later version.
//
// This program is distributed in the hope that it will be useful, but WITHOUT ANY
// WARRANTY; without even the implied warranty of MERCHANTABILITY or FITNESS FOR
// A PARTICULAR PURPOSE. See the GNU General Public License for more details.
//
// You should have received a copy of the GNU General Public License along with
// this program. If not, see <https://www.gnu.org/licenses/>.
//
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Runtime.CompilerServices;

// 界面层需要直接读取世界存档的底层信息（level.dat、region 文件、会话锁等）来渲染
// 「世界详情」页。这些类型留在 Core 内部实现细节里、不扩散到公共 API，但允许 UI 程序集访问，
// 免得为了一个只读页面把整个 WorldSupport 的辅助类型全部改成 public。
// SL.App 的程序集简单名是 "SL"（见 src/SL.App/SL.App.csproj 的 <AssemblyName>），
// 这里两个名字都给，避免后续改名时静默失效。
[assembly: InternalsVisibleTo("SL")]
[assembly: InternalsVisibleTo("SL.App")]
