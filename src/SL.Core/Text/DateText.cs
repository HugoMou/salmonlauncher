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

namespace SL.Core.Text;

/// <summary>
/// Date/time text for user-visible surfaces.
/// <para>
/// Windows 的用户界面应当按用户的区域设置显示日期与时间：写死 "yyyy-MM-dd HH:mm"
/// 在中文环境看起来正常，但在 en-US 下会变成「12-04 17:25」这种难以理解的拼法，
/// 在 th-TH（佛历）、ar-SA（回历）等日历下年份本身都不同。
/// </para>
/// <para>
/// 反过来，文件名、JSON、CSV、日志里的时间戳是可被程序解析的数据，必须固定用
/// <see cref="CultureInfo.InvariantCulture"/>（见各 Executor 的 Stamp 方法），不要走这里。
/// </para>
/// </summary>
public static class DateText
{
    /// <summary>Short date + short time in the user's current culture (e.g. 2026/12/4 17:25).</summary>
    public static string Short(DateTimeOffset value) =>
        value.ToLocalTime().ToString("g", CultureInfo.CurrentCulture);

    /// <summary>Short date + short time in the user's current culture.</summary>
    public static string Short(DateTime value) =>
        value.ToString("g", CultureInfo.CurrentCulture);

    /// <summary>Date only in the user's current culture.</summary>
    public static string DateOnly(DateTimeOffset value) =>
        value.ToLocalTime().ToString("d", CultureInfo.CurrentCulture);

    /// <summary>Date only in the user's current culture.</summary>
    public static string DateOnly(DateTime value) =>
        value.ToString("d", CultureInfo.CurrentCulture);

    /// <summary>Long date + long time (with seconds) in the user's current culture.</summary>
    public static string Long(DateTimeOffset value) =>
        value.ToLocalTime().ToString("G", CultureInfo.CurrentCulture);

    /// <summary>Long date + long time (with seconds) in the user's current culture.</summary>
    public static string Long(DateTime value) =>
        value.ToString("G", CultureInfo.CurrentCulture);
}
