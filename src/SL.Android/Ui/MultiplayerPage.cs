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
using Android.Views;
using Android.Widget;
using AndroidX.Core.Content;
using SL.Core.Tools;
using SL.Shared.Localization;

namespace SL.Android.Ui;

/// <summary>
/// 联机页：Campfire 安卓版。查询上游 android-* 发布线 → 下载 APK（镜像优先，
/// 按上游公布的 SHA-256 校验）→ 交给系统安装器 → 安装后可从这里启动。
/// 只分发官方原物，不重打包、不修改（GPL-3.0 义务与桌面版一致）。
/// </summary>
internal sealed class MultiplayerPage
{
    private readonly Activity _activity;
    private readonly LinearLayout _content;
    private readonly TextView _status;
    private readonly TextView _detail;
    private readonly Button _download;
    private readonly Button _launch;
    private bool _busy;

    public MultiplayerPage(Activity activity)
    {
        _activity = activity;
        var scroll = Skin.Scroller(activity, out _content);
        View = scroll;

        _content.AddView(Skin.Title(activity, Loc.T("联机")));
        _content.AddView(Skin.Caption(activity,
            Loc.T("联机由 Campfire 独立完成：进入世界即对局域网开放并生成邀请码，好友凭码加入。")));
        _content.AddView(Skin.Gap(activity, 14));

        var card = Skin.Card(activity);
        card.AddView(Skin.Body(activity, Loc.T("Campfire 安卓版")));

        _status = Skin.Caption(activity, "");
        _status.SetPadding(0, Skin.Dp(activity, 6), 0, Skin.Dp(activity, 6));
        card.AddView(_status);

        _detail = Skin.Caption(activity, "", Skin.Dim);
        card.AddView(_detail);

        _download = Skin.Primary(activity, Loc.T("下载并安装 Campfire"));
        _download.Click += async (_, _) => await DownloadAsync();
        card.AddView(_download);

        _launch = Skin.Secondary(activity, Loc.T("启动 Campfire"));
        _launch.Click += (_, _) => Launch();
        card.AddView(_launch);
        _content.AddView(card);

        var note = Skin.Card(activity);
        note.AddView(Skin.Body(activity, Loc.T("关于分发")));
        note.AddView(Skin.Caption(activity,
            Loc.T("Campfire 以 GPL-3.0 发布，版权归原作者；这里分发的是官方发布页上的原始 APK，未重打包，安装前按上游公布的 SHA-256 校验。")));
        _content.AddView(note);

        RefreshState();
    }

    public View View { get; }

    private void RefreshState()
    {
        try
        {
            var installed = CampfireAndroid.ReadInstalledSha256();
            if (installed is null)
            {
                _status!.Text = Loc.T("尚未下载 Campfire APK");
                _launch!.Enabled = false;
            }
            else
            {
                var size = new FileInfo(CampfireAndroid.ApkPath).Length / 1024 / 1024;
                _status!.Text = string.Format(Loc.T("已就位：{0} MB，SHA-256 {1}…"), size, installed[..12]);
                _launch!.Enabled = true;
            }
        }
        catch (Exception ex)
        {
            _status!.Text = Format(Loc.T("Campfire 状态读取失败：{0}"), ex.Message);
        }
    }

    private async Task DownloadAsync()
    {
        if (_busy)
            return;
        _busy = true;
        _download!.Enabled = false;
        try
        {
            _status!.Text = Loc.T("正在查询 Campfire 安卓版…");
            var release = await CampfireAndroid.GetLatestAsync();
            _detail!.Text = $"{release.Tag} · {release.Size / 1024 / 1024} MB";

            var progress = new Progress<DownloadProgressInfo>(p =>
            {
                var size = p.Total > 0 ? p.Total : release.Size;
                var percent = size > 0 ? (int)(p.Bytes * 100 / size) : 0;
                _status!.Text = Format(Loc.T("正在下载 {0}% · {1} MB / {2} MB"),
                    percent, p.Bytes / 1024 / 1024, size / 1024 / 1024);
            });

            var temp = await CampfireAndroid.DownloadAsync(release, progress);
            CampfireAndroid.Install(temp);
            _status!.Text = Loc.T("校验通过，已就位。");
            RefreshState();
            PromptInstall();
        }
        catch (Exception ex)
        {
            _status!.Text = Format(Loc.T("下载失败：{0}"), ex.Message);
        }
        finally
        {
            _download!.Enabled = true;
            _busy = false;
        }
    }

    /// <summary>交给系统安装器（需要「安装未知应用」权限，由用户在系统界面确认）。</summary>
    private void PromptInstall()
    {
        try
        {
            var file = new Java.IO.File(CampfireAndroid.ApkPath);
            var uri = FileProvider.GetUriForFile(_activity, _activity.PackageName + ".fileprovider", file);
            var intent = new Intent(Intent.ActionView);
            intent.SetDataAndType(uri, "application/vnd.android.package-archive");
            intent.SetFlags(ActivityFlags.GrantReadUriPermission | ActivityFlags.NewTask);
            _activity.StartActivity(intent);
        }
        catch (Exception ex)
        {
            _status!.Text = Format(Loc.T("调用系统安装器失败：{0}"), ex.Message);
        }
    }

    private void Launch()
    {
        try
        {
            var intent = _activity.PackageManager?.GetLaunchIntentForPackage("com.xocio.campfire");
            if (intent is null)
            {
                // 包名未知时回落到让系统打开 APK 所在位置
                _status!.Text = Loc.T("未检测到已安装的 Campfire，请先完成安装");
                return;
            }
            _activity.StartActivity(intent);
        }
        catch (Exception ex)
        {
            _status!.Text = ex.Message;
        }
    }

    private static string Format(string template, params object[] args)
    {
        try
        {
            return string.Format(template, args);
        }
        catch (FormatException)
        {
            return template;
        }
    }
}