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
using SL.Core.Launch;
using SL.Core.Net;
using SL.Shared.Localization;

namespace SL.Android.Ui;

/// <summary>
/// 版本安装页：读 Mojang 官方版本清单，列出正式版/快照，点选后调用 VanillaInstaller
/// 补齐库、资源与 natives（必要时自动取 Java 运行时）。
/// </summary>
internal sealed class InstallPage
{
    private readonly Activity _activity;
    private readonly LinearLayout _content;
    private readonly TextView _status;
    private readonly LinearLayout _list;
    private bool _busy;

    public InstallPage(Activity activity)
    {
        _activity = activity;
        var scroll = Skin.Scroller(activity, out _content);
        View = scroll;

        _content.AddView(Skin.Title(activity, Loc.T("版本安装")));
        _content.AddView(Skin.Caption(activity,
            Loc.T("版本清单来自 Mojang 官方 version_manifest_v2.json；选中版本后按清单补齐库、资源与 natives。")));
        _content.AddView(Skin.Gap(activity, 12));

        var buttons = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
        var releaseButton = Skin.Primary(activity, Loc.T("正式版"));
        var snapshotButton = Skin.Secondary(activity, Loc.T("快照"));
        releaseButton.Click += async (_, _) => await LoadAsync("release");
        snapshotButton.Click += async (_, _) => await LoadAsync("snapshot");
        buttons.AddView(releaseButton);
        buttons.AddView(snapshotButton);
        _content.AddView(buttons);

        _status = Skin.Caption(activity, Loc.T("点「正式版」加载版本清单"));
        _status.SetPadding(0, Skin.Dp(activity, 10), 0, Skin.Dp(activity, 10));
        _content.AddView(_status);

        _list = new LinearLayout(activity) { Orientation = Orientation.Vertical };
        _content.AddView(_list);
    }

    public View View { get; }

    private async Task LoadAsync(string kind)
    {
        if (_busy)
            return;
        _busy = true;
        _list.RemoveAllViews();
        _status.Text = Loc.T("正在读取版本清单…");
        try
        {
            var all = await MojangMeta.GetVersionsAsync(false, CancellationToken.None);
            var rows = all.Where(v => v.Type == kind)
                .OrderByDescending(v => v.ReleaseTime)
                .Take(40)
                .ToList();

            _status.Text = string.Format(Loc.T("共 {0} 个版本（显示最新 40 个）"), rows.Count);
            foreach (var row in rows)
                _list.AddView(BuildRow(row));
        }
        catch (Exception ex)
        {
            _status.Text = string.Format(Loc.T("读取版本清单失败：{0}"), ex.Message);
        }
        finally
        {
            _busy = false;
        }
    }

    private View BuildRow(MojangMeta.VersionEntry entry)
    {
        var card = Skin.Card(_activity);
        var head = new LinearLayout(_activity) { Orientation = Orientation.Horizontal };
        var name = Skin.Body(_activity, entry.Id);
        name.SetTypeface(Typeface.Create(Typeface.SansSerif, TypefaceStyle.Bold), TypefaceStyle.Normal);
        head.AddView(name);

        var badge = Skin.Caption(_activity, "  " + Loc.T(entry.Badge), Skin.Accent);
        head.AddView(badge);
        card.AddView(head);

        var ready = VanillaInstaller.IsReady(entry.Id);
        card.AddView(Skin.Caption(_activity,
            entry.ReleaseTime.ToLocalTime().ToString("yyyy-MM-dd") + " · " +
            (ready ? Loc.T("已安装") : Loc.T("未安装"))));

        var install = Skin.Primary(_activity, ready ? Loc.T("重新校验") : Loc.T("安装此版本"));
        install.Click += async (_, _) => await InstallAsync(entry, install);
        card.AddView(install);
        return card;
    }

    private async Task InstallAsync(MojangMeta.VersionEntry entry, Button trigger)
    {
        if (_busy)
            return;
        _busy = true;
        trigger.Enabled = false;
        var original = trigger.Text;

        try
        {
            var result = await VanillaInstaller.EnsureAsync(
                entry.Id,
                entry.Url,
                CancellationToken.None,
                step => _activity.RunOnUiThread(() => _status.Text = step));

            _status.Text = string.Format(Loc.T("已就绪：{0}（下载 {1} 个文件）"), result.InstanceId, result.FilesDownloaded);
            trigger.Text = Loc.T("已安装");
        }
        catch (Exception ex)
        {
            _status.Text = string.Format(Loc.T("安装失败：{0}"), ex.Message);
            trigger.Text = original;
        }
        finally
        {
            trigger.Enabled = true;
            _busy = false;
        }
    }
}