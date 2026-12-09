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

/// <summary>一个可穷举的参数定义。</summary>
public sealed record CapabilityParam(
    string Name,
    CapabilityParamKind Kind,
    bool Required,
    IReadOnlyList<string> Options,
    string DefaultValue,
    string Description)
{
    /// <summary>布尔开关参数。</summary>
    public static CapabilityParam Bool(string name, bool defaultValue, string description)
        => new(name, CapabilityParamKind.Bool, false,
            new[] { "true", "false" }, defaultValue ? "true" : "false", description);

    /// <summary>有限取值参数。</summary>
    public static CapabilityParam Choice(string name, IReadOnlyList<string> options, string defaultValue, string description)
        => new(name, CapabilityParamKind.Choice, false, options, defaultValue, description);

    /// <summary>整数参数（未提供取样，不参与穷举）。</summary>
    public static CapabilityParam Integer(string name, string defaultValue, string description)
        => Integer(name, defaultValue, description, Array.Empty<int>());

    /// <summary>
    /// 整数参数，并给出界面与功能清单常用的取样值。
    /// samples 是“常用取值”（例如 limit = 10/20/50），用于功能清单穷举与界面预设，
    /// 不代表取值范围只有这些；去重后写入 Options，并保证默认值也在其中。
    /// 传空 samples 时 Options 为空，保持“不参与穷举”的旧行为。
    /// </summary>
    public static CapabilityParam Integer(string name, string defaultValue, string description, params int[] samples)
    {
        var values = new List<string>();
        if (samples is { Length: > 0 })
        {
            foreach (var sample in samples)
            {
                var text = sample.ToString(CultureInfo.InvariantCulture);
                if (!values.Contains(text, StringComparer.Ordinal))
                    values.Add(text);
            }

            if (!values.Contains(defaultValue, StringComparer.Ordinal))
                values.Add(defaultValue);
        }

        return new(name, CapabilityParamKind.Integer, false, values, defaultValue, description);
    }

    /// <summary>自由文本参数（不参与穷举）。</summary>
    public static CapabilityParam Text(string name, bool required, string description)
        => new(name, CapabilityParamKind.Text, required, Array.Empty<string>(), "", description);

    /// <summary>该参数可穷举的取值；返回空表示不参与组合。</summary>
    public IReadOnlyList<string> EnumerableValues()
    {
        return Kind switch
        {
            CapabilityParamKind.Bool => new[] { "true", "false" },
            CapabilityParamKind.Choice => Options,
            CapabilityParamKind.Integer => Options,
            _ => Array.Empty<string>(),
        };
    }
}

/// <summary>一个能力的描述：id、分组、名称、风险级别与参数表。</summary>
public sealed record CapabilityDescriptor(
    string Id,
    string Group,
    string Name,
    string Description,
    CapabilityRisk Risk,
    IReadOnlyList<CapabilityParam> Params)
{
    /// <summary>参数组合数（只乘可穷举参数），最少为 1。</summary>
    public int VariantCount()
    {
        var total = 1;
        foreach (var param in Params)
        {
            var values = param.EnumerableValues().Count;
            if (values > 0)
                total *= values;
        }

        return total <= 0 ? 1 : total;
    }
}