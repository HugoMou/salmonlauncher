// SalmonLauncher (SL) — a Minecraft Java edition launcher
// Copyright (C) 2026 Hugo Mou
//
// This program is free software: you can redistribute it and/or modify it under
// the terms of the GNU General Public License as published by the Free Software
// Foundation, either version 3 of the License, or (at your option) any later version.
//
// This program is distributed in the hope that it will be useful, but WITHOUT
// ANY WARRANTY; without even the implied warranty of MERCHANTABILITY or FITNESS
// FOR A PARTICULAR PURPOSE. See the GNU General Public License for more details.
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
/// 安卓版「更新」页：从 GitHub Release（sl-* 标签）检查 SalmonLauncher 自身的
/// 新版本，经官网/镜像/直连多源下载并 SHA-256 校验后交给系统安装器。
/// 当前版本号取自 PackageManager（即 csproj 的 ApplicationDisplayVersion）。
/// </summary>
public sealed class UpdatePage
{
    public View View => _root!;

    private readonly Activity _activity;
    private readonly ViewGroup? _root;
    private readonly TextView _current = null!;
    private readonly TextView _latest = null!;
    private readonly TextView _status = null!;
    private readonly Button _download = null!;
    private readonly Button _install = null!;

    private SlAndroidRelease? _release;
    private string? _tempPath;
    private bool _busy;
    private bool _pendingDownload;

    public UpdatePage(Activity activity)
    {
        _activity = activity;
        var scroll = new ScrollView(activity) { FillViewport = true };
        var root = new LinearLayout(activity) { Orientation = Orientation.Vertical };
        root.SetPadding(Skin.Dp(activity, 20), Skin.Dp(activity, 24), Skin.Dp(activity, 20), Skin.Dp(activity, 20));
        scroll.AddView(root);

        root.AddView(Skin.Title(activity, Loc.T("应用更新")));
        root.AddView(Skin.Caption(activity, Loc.T("从 GitHub Release 检查 SalmonLauncher 安卓版的新版本")));
        root.AddView(Spacer(activity, 14));

        // 版本卡片
        var panel = new LinearLayout(activity) { Orientation = Orientation.Vertical };
        panel.SetBackgroundColor(Skin.Panel);
        panel.SetPadding(Skin.Dp(activity, 16), Skin.Dp(activity, 14), Skin.Dp(activity, 16), Skin.Dp(activity, 14));
        _current = Skin.Body(activity, Loc.T("当前版本") + ": …");
        panel.AddView(_current);
        panel.AddView(Spacer(activity, 6));
        _latest = Skin.Body(activity, Loc.T("最新版本") + ": " + Loc.T("未检查"));
        panel.AddView(_latest);
        panel.AddView(Spacer(activity, 6));
        _status = Skin.Caption(activity, "");
        panel.AddView(_status);
        root.AddView(Wrap(panel));
        root.AddView(Spacer(activity, 14));

        _download = MakeButton(activity, Loc.T("检查更新"));
        _download.Click += async (_, _) =>
        {
            if (_pendingDownload) await DownloadAsync();
            else await CheckAsync();
        };
        root.AddView(_download);
        root.AddView(Spacer(activity, 6));

        _install = MakeButton(activity, Loc.T("安装已下载的 APK"));
        _install.Click += (_, _) => PromptInstall();
        _install.Enabled = false;
        root.AddView(_install);
        root.AddView(Spacer(activity, 6));

        root.AddView(Skin.Caption(activity,
            Loc.T("下载源顺序：官网镜像 → gh-proxy → GitHub 直连，全部按 GitHub 公布的 SHA-256 校验。安装时请在系统弹窗里允许「安装未知应用」。")));

        _root = scroll;
        RefreshCurrentVersion();
    }

    private void RefreshCurrentVersion()
    {
        try
        {
            var info = _activity.PackageManager!.GetPackageInfo(_activity.PackageName!, 0);
            _current.Text = Loc.T("当前版本") + ": " + info.VersionName;
        }
        catch (Exception ex)
        {
            _current.Text = Loc.T("当前版本") + ": ? (" + ex.Message + ")";
        }
    }

    private async Task CheckAsync()
    {
        if (_busy)
            return;
        _busy = true;
        _download.Enabled = false;
        try
        {
            _status.Text = Loc.T("正在查询 GitHub Release…");
            _release = await AppUpdater.GetLatestAsync();
            _latest.Text = Loc.T("最新版本") + ": " + _release.Version + " · " + _release.Tag +
                           (_release.Size > 0 ? " · " + _release.Size / 1024 / 1024 + " MB" : "");

            var current = CurrentVersion();
            var hasNew = AppUpdater.CompareVersions(_release.Version, current) > 0;
            if (hasNew)
            {
                _pendingDownload = true;
                _status.Text = Loc.T("发现新版本，再点一次按钮开始下载");
                _download.Text = Loc.T("下载新版本 " + _release.Version);
            }
            else
            {
                _pendingDownload = false;
                _status.Text = Loc.T("已是最新版本。");
                _download.Text = Loc.T("重新检查");
            }
        }
        catch (Exception ex)
        {
            _status.Text = Format(Loc.T("检查失败：{0}"), ex.Message);
        }
        finally
        {
            _busy = false;
            _download.Enabled = true;
        }
    }

    private async Task DownloadAsync()
    {
        if (_busy || _release is null)
            return;
        _busy = true;
        _download.Enabled = false;
        try
        {
            var release = _release;
            _status.Text = Loc.T("开始下载…");
            var progress = new Progress<DownloadProgressInfo>(p =>
            {
                var size = p.Total > 0 ? p.Total : release.Size;
                var percent = size > 0 ? (int)(p.Bytes * 100 / size) : 0;
                _status.Text = Format(Loc.T("正在下载 {0}% · {1} MB / {2} MB"),
                    percent, p.Bytes / 1024 / 1024, size / 1024 / 1024);
            });

            _tempPath = await AppUpdater.DownloadAsync(release, progress);
            AppUpdater.Install(_tempPath);
            _tempPath = null;
            _status.Text = Loc.T("SHA-256 校验通过，APK 已就位。");
            _install.Enabled = true;
            _pendingDownload = false;
            _download.Text = Loc.T("重新检查");
            PromptInstall();
        }
        catch (Exception ex)
        {
            _status.Text = Format(Loc.T("下载失败：{0}"), ex.Message);
        }
        finally
        {
            _busy = false;
            _download.Enabled = true;
        }
    }

    /// <summary>交给系统安装器（需要「安装未知应用」权限，由用户在系统界面确认）。</summary>
    private void PromptInstall()
    {
        try
        {
            if (!File.Exists(AppUpdater.ApkPath))
            {
                _status.Text = Loc.T("尚未下载 APK，请先点「检查更新」。");
                return;
            }
            var file = new Java.IO.File(AppUpdater.ApkPath);
            var uri = FileProvider.GetUriForFile(_activity, _activity.PackageName + ".fileprovider", file);
            var intent = new Intent(Intent.ActionView);
            intent.SetDataAndType(uri, "application/vnd.android.package-archive");
            intent.SetFlags(ActivityFlags.GrantReadUriPermission | ActivityFlags.NewTask);
            _activity.StartActivity(intent);
        }
        catch (Exception ex)
        {
            _status.Text = Format(Loc.T("调用系统安装器失败：{0}"), ex.Message);
        }
    }

    private string CurrentVersion()
    {
        try
        {
            var info = _activity.PackageManager!.GetPackageInfo(_activity.PackageName!, 0);
            return info.VersionName ?? "0.0.0";
        }
        catch
        {
            return "0.0.0";
        }
    }

    private static View Wrap(View content)
    {
        return content; // 直接返回面板；外层 ScrollView 已负责填充
    }

    private static View Spacer(Activity a, int dp)
    {
        return new View(a) { LayoutParameters = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, Skin.Dp(a, dp)) };
    }

    private static Button MakeButton(Activity a, string label)
    {
        var btn = new Button(a) { Text = label };
        btn.SetTextColor(Skin.Accent);
        btn.SetAllCaps(false);
        btn.LayoutParameters = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        return btn;
    }

    private static string Format(string template, params object[] args)
    {
        try
        {
            return string.Format(template, args);
        }
        catch (FormatException)
        {
            return template + " " + string.Join(" ", args);
        }
    }
}
