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
using Android.Content;
using Android.Graphics;
using Android.Views;
using Android.Widget;
using SL.Core.Capabilities;
using SL.Core.Instances;
using SL.Shared.Localization;

namespace SL.Android.Ui;

/// <summary>
/// 实例管理页：列出本机实例（体积、安装时间），展开看模组并可一键启停，
/// 同时给出健康检查结论。数据与桌面版共用同一份数据目录结构。
/// </summary>
internal sealed class InstancesPage
{
    private readonly Activity _activity;
    private readonly LinearLayout _content;
    private readonly TextView _status;
    private readonly LinearLayout _list;

    public InstancesPage(Activity activity)
    {
        _activity = activity;
        var scroll = Skin.Scroller(activity, out _content);
        View = scroll;

        _content.AddView(Skin.Title(activity, Loc.T("实例管理")));
        _content.AddView(Skin.Caption(activity,
            Loc.T("每个实例拥有独立的模组、资源包、光影、存档与日志；启停模组只改扩展名，不移动文件。")));
        _content.AddView(Skin.Gap(activity, 12));

        var reload = Skin.Primary(activity, Loc.T("刷新"));
        reload.Click += (_, _) => Refresh();
        _content.AddView(reload);

        _status = Skin.Caption(activity, "");
        _status.SetPadding(0, Skin.Dp(activity, 10), 0, Skin.Dp(activity, 10));
        _content.AddView(_status);

        _list = new LinearLayout(activity) { Orientation = Orientation.Vertical };
        _content.AddView(_list);

        Refresh();
    }

    public View View { get; }

    public void Refresh()
    {
        _list.RemoveAllViews();
        try
        {
            var instances = InstanceRegistry.List();
            if (instances.Count == 0)
            {
                _status.Text = Loc.T("还没有实例：到「版本安装」装一个版本即可创建第一个实例");
                return;
            }

            _status.Text = string.Format(Loc.T("共 {0} 个实例"), instances.Count);
            foreach (var instance in instances)
                _list.AddView(BuildCard(instance));
        }
        catch (Exception ex)
        {
            _status.Text = string.Format(Loc.T("读取实例失败：{0}"), ex.Message);
        }
    }

    private View BuildCard(InstanceInfo instance)
    {
        var card = Skin.Card(_activity);

        var head = new LinearLayout(_activity) { Orientation = Orientation.Horizontal };
        var name = Skin.Body(_activity, instance.InstanceId);
        name.SetTypeface(Typeface.Create(Typeface.SansSerif, TypefaceStyle.Bold), TypefaceStyle.Normal);
        head.AddView(name);
        card.AddView(head);

        card.AddView(Skin.Caption(_activity,
            $"{instance.SizeMb} MB · {instance.InstalledAt.ToLocalTime():yyyy-MM-dd}"));

        // 健康检查
        try
        {
            var findings = InstanceRegistry.CheckHealth(instance.InstanceId);
            if (findings.Count == 0)
            {
                card.AddView(Skin.Caption(_activity, Loc.T("健康检查：未发现问题"), Skin.Ok));
            }
            else
            {
                var text = string.Join("\n", findings.Take(4).Select(f => "· " + f.Title));
                card.AddView(Skin.Caption(_activity, Loc.T("健康检查") + "：\n" + text, Skin.Warn));
            }
        }
        catch
        {
            // 健康检查失败不影响其它信息展示
        }

        // 模组列表与启停
        var mods = InstanceRegistry.ListMods(instance.InstanceId);
        card.AddView(Skin.Caption(_activity, string.Format(Loc.T("模组 {0} 个"), mods.Count)));
        foreach (var mod in mods.Take(6))
        {
            var row = new LinearLayout(_activity)
            {
                Orientation = Orientation.Horizontal,
            };
            var label = Skin.Body(_activity, (mod.Enabled ? "● " : "○ ") + mod.BaseName,
                mod.Enabled ? Skin.Text : Skin.Dim);
            label.LayoutParameters = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f);
            row.AddView(label);

            var toggle = Skin.Secondary(_activity, mod.Enabled ? Loc.T("停用") : Loc.T("启用"));
            toggle.Click += (_, _) =>
            {
                try
                {
                    InstanceRegistry.ToggleMod(instance.InstanceId, mod.FileName);
                    Refresh();
                }
                catch (Exception ex)
                {
                    _status.Text = ex.Message;
                }
            };
            row.AddView(toggle);
            card.AddView(row);
        }

        if (mods.Count > 6)
            card.AddView(Skin.Caption(_activity, string.Format(Loc.T("…以及另外 {0} 个"), mods.Count - 6)));

        // 直接跑一个能力：统计磁盘占用（证明能力系统与页面数据同源）
        var usage = Skin.Secondary(_activity, Loc.T("统计磁盘占用"));
        usage.Click += async (_, _) =>
        {
            var args = new Dictionary<string, string> { ["instanceId"] = instance.InstanceId };
            var result = await DispatchPipeline.Shared.InvokeAsync("inst.diskUsage", args, dryRun: false);
            Toast.MakeText(_activity, result.Message, ToastLength.Short)?.Show();
        };
        card.AddView(usage);

        return card;
    }
}