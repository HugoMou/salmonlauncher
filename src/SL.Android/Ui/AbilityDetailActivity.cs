// SalmonLauncher (SL) — a Minecraft Java edition launcher
// Copyright (C) 2026 Hugo Mou
//
// This program is free software: you can redistribute it and/or modify it under
// the terms of the GNU General Public License as published by the Free Software
// Foundation, either version 3 of the License, or (at your option) any later version.
//
// This program is distributed in the hope that it will be useful, but WITHOUT
// ANY WARRANTY; without even the implied warranty of MERCHANTABILITY or FITNESS FOR
// A PARTICULAR PURPOSE. See the GNU General Public License for more details.
//
// You should have received a copy of the GNU General Public License along with
// this program. If not, see <https://www.gnu.org/licenses/>.
//
// SPDX-License-Identifier: GPL-3.0-or-later
using Android.App;
using Android.Content.PM;
using Android.Graphics;
using Android.OS;
using Android.Text;
using Android.Views;
using Android.Widget;
using Android.Widget;
using SL.Core.Capabilities;
using SL.Shared.Localization;

namespace SL.Android.Ui;

/// <summary>
/// 能力详情页：按能力的参数描述自动生成表单（文本/布尔/枚举/整数），
/// 支持先「干跑」演练再真正「执行」。参数与执行语义与桌面版完全一致。
/// </summary>
[Activity(Label = "@string/app_name", ScreenOrientation = ScreenOrientation.SensorLandscape)]
public sealed class AbilityDetailActivity : Activity
{
    private readonly Dictionary<string, string> _values = new(StringComparer.OrdinalIgnoreCase);
    private CapabilityDescriptor? _descriptor;
    private TextView? _result;
    private Button? _runButton;
    private Button? _dryButton;
    private bool _busy;

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);

        var abilityId = Intent?.GetStringExtra("abilityId") ?? "";
        _descriptor = CapabilityRegistry.Shared.Find(abilityId);
        if (_descriptor is null)
        {
            Finish();
            return;
        }

        var scroll = Skin.Scroller(this, out var content);
        SetContentView(scroll);

        // 标题区
        content.AddView(Skin.Title(this, Loc.T(_descriptor.Name)));
        var headLine = $"{_descriptor.Id} · {_descriptor.Group}";
        content.AddView(Skin.Caption(this, headLine, Skin.Accent));
        content.AddView(Skin.Body(this, Loc.T(_descriptor.Description), Skin.Muted));
        content.AddView(Skin.Gap(this, 10));

        // 参数表单
        if (_descriptor.Params.Count == 0)
        {
            content.AddView(Skin.Caption(this, Loc.T("此能力没有参数"), Skin.Dim));
        }
        else
        {
            foreach (var param in _descriptor.Params)
                content.AddView(BuildParam(param));
        }

        content.AddView(Skin.Gap(this, 14));

        // 操作按钮
        var buttons = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        _dryButton = Skin.Secondary(this, Loc.T("干跑演练"));
        _dryButton.Click += async (_, _) => await InvokeAsync(dryRun: true);
        buttons.AddView(_dryButton);

        _runButton = Skin.Primary(this, Loc.T("执行"));
        _runButton.Click += async (_, _) => await InvokeAsync(dryRun: false);
        buttons.AddView(_runButton);
        content.AddView(buttons);

        _result = Skin.Body(this, "", Skin.Muted);
        _result.SetPadding(0, Skin.Dp(this, 14), 0, 0);
        content.AddView(_result);
    }

    private View BuildParam(CapabilityParam param)
    {
        var card = Skin.Card(this);
        var label = Loc.T(param.Description);
        var required = param.Required ? " *" : "";
        card.AddView(Skin.Caption(this, Loc.T(param.Name) + required + (label.Length > 0 ? " — " + label : "")));

        _values[param.Name] = param.DefaultValue;

        switch (param.Kind)
        {
            case CapabilityParamKind.Bool:
            {
                var toggle = new Switch(this) { Checked = param.DefaultValue == "true" };
                toggle.SetTextColor(Skin.Text);
                toggle.CheckedChange += (_, e) => _values[param.Name] = e.IsChecked ? "true" : "false";
                card.AddView(toggle);
                break;
            }
            case CapabilityParamKind.Choice when param.Options.Count > 0:
            {
                var spinner = new Spinner(this);
                var options = param.Options.Select(o => o.Length == 0 ? Loc.T("（空）") : o).ToList();
                spinner.Adapter = new SimpleStringAdapter(this, options);
                var defaultIndex = -1;
                for (var i = 0; i < param.Options.Count; i++)
                    if (string.Equals(param.Options[i], param.DefaultValue, StringComparison.Ordinal))
                        defaultIndex = i;
                spinner.SetSelection(Math.Max(0, defaultIndex));
                spinner.ItemSelected += (_, e) =>
                {
                    var position = e.Position;
                    if (position >= 0 && position < param.Options.Count)
                        _values[param.Name] = param.Options[position];
                };
                card.AddView(spinner);
                break;
            }
            case CapabilityParamKind.Integer:
            {
                var input = new EditText(this)
                {
                    InputType = InputTypes.ClassNumber | InputTypes.NumberFlagSigned,
                    Text = param.DefaultValue,
                };
                input.SetTextColor(Skin.Text);
                input.AfterTextChanged += (_, _) => _values[param.Name] = input.Text ?? "";
                card.AddView(input);
                break;
            }
            default:
            {
                var input = new EditText(this)
                {
                    Text = param.DefaultValue,
                    Hint = Loc.T("留空使用默认"),
                };
                input.SetTextColor(Skin.Text);
                input.SetHintTextColor(Skin.Dim);
                input.AfterTextChanged += (_, _) => _values[param.Name] = input.Text ?? "";
                card.AddView(input);
                break;
            }
        }

        return card;
    }

    private async Task InvokeAsync(bool dryRun)
    {
        if (_busy || _descriptor is null)
            return;

        foreach (var param in _descriptor.Params)
        {
            if (param.Required && (_values[param.Name] ?? "").Trim().Length == 0)
            {
                SetResult(string.Format(Loc.T("缺少必填参数：{0}"), Loc.T(param.Name)), Skin.Warn);
                return;
            }
        }

        _busy = true;
        _runButton!.Enabled = false;
        _dryButton!.Enabled = false;
        SetResult(Loc.T("正在执行…"), Skin.Muted);

        try
        {
            var result = await DispatchPipeline.Shared.InvokeAsync(_descriptor.Id, _values, dryRun);
            var paths = result.ChangedPaths.Count > 0
                ? "\n" + Loc.T("改动：") + string.Join("\n· ", result.ChangedPaths.Take(5))
                : "";
            SetResult(
                $"{(result.Ok ? Loc.T("成功") : Loc.T("失败"))} · {result.Code}\n{result.Message}{paths}",
                result.Ok ? Skin.Ok : Skin.Danger);
        }
        catch (Exception ex)
        {
            SetResult(Loc.T("执行异常：") + ex.Message, Skin.Danger);
        }
        finally
        {
            _busy = false;
            _runButton!.Enabled = true;
            _dryButton!.Enabled = true;
        }
    }

    private void SetResult(string text, Color color)
    {
        _result!.Text = text;
        _result!.SetTextColor(color);
    }
}