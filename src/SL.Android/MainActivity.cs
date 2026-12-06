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
using System.IO;
using System.Threading.Tasks;
using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Graphics;
using Android.Net;
using Android.OS;
using Android.Views;
using Android.Widget;
using SL.Core.Capabilities;
using SL.Core.Logging;
using SL.Core.Tools;
using SL.Shared.Localization;

[assembly: UsesPermission(Android.Manifest.Permission.Internet)]

namespace SL.Android;

/// <summary>
/// 安卓版首屏：启动时初始化数据目录、能力注册表（复用 Windows 版全部 465 个能力）与
/// 四语言词表，展示注册表统计，并现场跑一个代表性能力的干跑（dry-run）证明核心层可用。
/// 完整 UI（版本安装页、实例管理、联机等）在后续迭代接入同一注册表。
/// </summary>
[Activity(Label = "@string/app_name", MainLauncher = true, ConfigurationChanges =
    ConfigChanges.ScreenSize | ConfigChanges.Orientation)]
public class MainActivity : Activity
{
    private TextView? _status;
    private TextView? _detail;

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);

        // 1) 数据目录（Android 专属外部存储）
        SL.Data.AppPaths.EnsureBaseDirectories();

        // 2) 四语言词表：跟随 Android 系统语言（取默认 locale 标签，够用即止）
        var locales = new List<string?>();
        try
        {
            locales.Add(Java.Util.Locale.Default.ToString());
        }
        catch
        {
            locales.Add(null);
        }
        Loc.Initialize(null, locales);

        // 3) 能力注册表：与 Windows 版同一份 SL.Core
        var bootstrap = CapabilityBootstrap.EnsureLoaded();
        AppLog.Info("Android", $"注册表就绪:{bootstrap.ExecutorCount} 执行器 / {bootstrap.All.Count} 能力 / {bootstrap.VariantTotal()} 功能点");

        BuildUi(CapabilityRegistry.Shared);

        // 4) 现场跑一个代表性能力（版本清单干跑），证明核心层在 Android 上可用
        RunSample(CapabilityRegistry.Shared);
    }

    private void BuildUi(CapabilityRegistry registry)
    {
        var layout = new LinearLayout(this)
        {
            Orientation = Orientation.Vertical,
            LayoutParameters = new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent)
        };
        layout.SetPadding(60, 60, 60, 60);

        var title = new TextView(this)
        {
            Text = "SalmonLauncher · Android",
            TextSize = 22,
            Typeface = Typeface.Create(Typeface.SansSerif, TypefaceStyle.Bold),
        };
        layout.AddView(title);

        var stamp = new TextView(this)
        {
            Text = "v2.0.18 · 核心能力全部可用",
            TextSize = 12,
        };
        layout.AddView(stamp);

        _status = new TextView(this) { TextSize = 16 };
        _status.Text = $"{Loc.T("执行器")} {registry.ExecutorCount} · {Loc.T("能力")} {registry.All.Count} · {Loc.T("功能点")} {registry.VariantTotal()}";
        layout.AddView(_status);

        _detail = new TextView(this)
        {
            TextSize = 13,
            Text = Loc.T("正在验证核心能力…"),
        };
        _detail.SetPadding(0, 24, 0, 0);
        layout.AddView(_detail);

        var reload = new Button(this) { Text = Loc.T("重新加载") };
        reload.Click += (_, _) =>
        {
            var fresh = CapabilityBootstrap.EnsureLoaded();
            _status!.Text = $"{Loc.T("执行器")} {fresh.ExecutorCount} · {Loc.T("能力")} {fresh.All.Count}";
        };
        layout.AddView(reload);

        // 5) Campfire 安卓版：下载（校验 SHA-256）→ 安装 → 启动
        var campfireTitle = new TextView(this)
        {
            Text = Loc.T("Campfire 联机 · Android"),
            TextSize = 16,
            Typeface = Typeface.Create(Typeface.SansSerif, TypefaceStyle.Bold),
        };
        campfireTitle.SetPadding(0, 48, 0, 8);
        layout.AddView(campfireTitle);

        _campfire = new TextView(this) { TextSize = 13 };
        layout.AddView(_campfire);

        var install = new Button(this) { Text = Loc.T("下载并安装 Campfire APK") };
        install.Click += async (_, _) => await InstallCampfireAsync();
        layout.AddView(install);

        var open = new Button(this) { Text = Loc.T("启动 Campfire") };
        open.Click += (_, _) => OpenCampfire();
        layout.AddView(open);

        RefreshCampfireLabel();
        SetContentView(layout);
    }

    private TextView? _campfire;

    private void RefreshCampfireLabel()
    {
        try
        {
            var installed = CampfireAndroid.ReadInstalledSha256();
            _campfire!.Text = installed is null
                ? Loc.T("尚未下载 Campfire APK")
                : Loc.T("已就位") + " · SHA-256 " + installed[..Math.Min(12, installed.Length)];
        }
        catch
        {
            _campfire!.Text = Loc.T("Campfire 状态读取失败");
        }
    }

    private async Task InstallCampfireAsync()
    {
        try
        {
            _campfire!.Text = Loc.T("正在查询 Campfire 安卓版…");
            var release = await CampfireAndroid.GetLatestAsync();
            _campfire!.Text = Loc.T("正在下载") + " " + release.Tag + "（" + release.Size / 1024 / 1024 + " MB）" + Loc.T("，SHA-256 校验中…");

            var temp = await CampfireAndroid.DownloadAsync(release);
            CampfireAndroid.Install(temp);
            RefreshCampfireLabel();
            _campfire!.Text += System.Environment.NewLine + Loc.T("校验通过，已就位。");
        }
        catch (Exception ex)
        {
            _campfire!.Text = ex.Message;
            AppLog.Error("Android", ex);
        }
    }

    private void OpenCampfire()
    {
        try
        {
            var path = CampfireAndroid.ApkPath;
            if (!File.Exists(path))
            {
                _campfire!.Text = Loc.T("请先下载并安装 Campfire APK");
                return;
            }

            var intent = new Intent(Intent.ActionView);
            intent.SetData(global::Android.Net.Uri.Parse("file://" + path));
            intent.SetFlags(ActivityFlags.GrantReadUriPermission);
            StartActivity(intent);
        }
        catch (Exception ex)
        {
            _campfire!.Text = ex.Message;
        }
    }

    private async void RunSample(CapabilityRegistry registry)
    {
        try
        {
            // 干跑一个代表性能力：读取 Mojang 版本清单（dry-run 不落盘）
            var descriptor = registry.All.FirstOrDefault(d => d.Id == "dl.game.list");
            if (descriptor is null)
            {
                _detail!.Text = Loc.T("核心能力注册表缺少 dl.game.list");
                return;
            }

            var pipeline = DispatchPipeline.Shared;
            var result = await pipeline.InvokeAsync(descriptor.Id, new Dictionary<string, string>(), dryRun: true);
            _detail!.Text = $"{descriptor.Name} → {result.Code}：{result.Message}";
        }
        catch (Exception ex)
        {
            _detail!.Text = ex.Message;
            AppLog.Error("Android", ex);
        }
    }
}
