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
using System.Net.Http;
using Android.Content;
using Android.Views;
using Android.Widget;
using SL.Core.Instances;
using SL.Core.Logging;
using SL.Core.Net;
using SL.Core.Settings;
using SL.Shared.Localization;

namespace SL.Android.Ui;

/// <summary>
/// 模组仓库：Modrinth 检索（模组/光影/资源包三类）+ 一键下载安装到当前实例。
/// 与桌面版 RepoPage 同一 SL.Core 检索实现；整合包导入仍走功能中心的能力。
/// </summary>
internal sealed class ModsPage
{
    private static readonly string[] Categories =
    [
        "mods",      // ModrinthCategory.Mods
        "shaders",   // ModrinthCategory.Shaders
        "packs",     // ModrinthCategory.ResourcePacks
    ];

    private readonly Activity _activity;
    private static readonly SettingsService _settings = new();
    private readonly LinearLayout _content;
    private readonly EditText _query;
    private readonly TextView _status;
    private readonly LinearLayout _rows;
    private readonly TextView _instanceLine;
    private Spinner _category = null!;
    private string _categoryKey = "mods";
    private bool _busy;

    public ModsPage(Activity activity)
    {
        _activity = activity;
        var scroll = Skin.Scroller(activity, out _content);
        View = scroll;

        _content.AddView(Skin.Title(activity, Loc.T("模组仓库")));
        _content.AddView(Skin.Caption(activity,
            Loc.T("从 Modrinth 检索并安装到当前实例；整合包请用功能中心的导入能力。")));
        _content.AddView(Skin.Gap(activity, 10));

        _instanceLine = Skin.Caption(activity, "", Skin.Accent);
        _content.AddView(_instanceLine);
        _content.AddView(Skin.Gap(activity, 8));

        // 分类选择
        var catRow = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
        catRow.AddView(Skin.Body(activity, Loc.T("分类")));
        var catLp = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f);
        catLp.LeftMargin = Skin.Dp(activity, 12);
        _category = new Spinner(activity);
        _category.Adapter = new SimpleStringAdapter(activity,
        [
            Loc.T("模组"),
            Loc.T("光影"),
            Loc.T("资源包"),
        ]);
        _category.ItemSelected += (_, e) =>
        {
            if (e.Position >= 0 && e.Position < Categories.Length)
                _categoryKey = Categories[e.Position];
            RefreshInstanceLine();
        };
        catRow.AddView(_category, catLp);
        _content.AddView(catRow);

        // 搜索行
        var searchRow = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
        _query = new EditText(activity) { Hint = Loc.T("搜索 Modrinth…") };
        _query.SetSingleLine(true);
        _query.SetTextColor(Skin.Text);
        _query.SetHintTextColor(Skin.Dim);
        var queryLp = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f);
        queryLp.RightMargin = Skin.Dp(activity, 8);
        searchRow.AddView(_query, queryLp);
        var search = Skin.Primary(activity, Loc.T("搜索"));
        search.Click += async (_, _) => await SearchAsync();
        searchRow.AddView(search);
        _query.EditorAction += (_, _) => search.CallOnClick();
        _content.AddView(searchRow);

        _status = Skin.Caption(activity, Loc.T("加载热门内容…"));
        _status.SetPadding(0, Skin.Dp(activity, 8), 0, 0);
        _content.AddView(_status);

        _rows = new LinearLayout(activity) { Orientation = Orientation.Vertical };
        _content.AddView(_rows);

        RefreshInstanceLine();
        // 首屏直接拉热门内容
        _ = SearchAsync();
    }

    public View View { get; }

    private static string? ActiveInstanceId()
    {
        var active = _settings.Current.ActiveInstanceId;
        var list = InstanceRegistry.List();
        if (!string.IsNullOrEmpty(active) && list.Any(i => i.InstanceId == active))
            return active;
        return InstanceRegistry.Latest()?.InstanceId;
    }

    private void RefreshInstanceLine()
    {
        var id = ActiveInstanceId();
        _instanceLine!.Text = id is null
            ? Loc.T("尚无实例:先在「版本安装」安装一个版本,或用功能中心导入整合包。")
            : $"{Loc.T("安装到当前实例")}: {id}";
    }

    private async Task SearchAsync()
    {
        if (_busy)
            return;
        _busy = true;
        var query = _query!.Text?.Trim() ?? "";
        _status!.Text = Loc.T("检索中…");
        try
        {
            var gameVersion = ResolveGameVersion();
            IReadOnlyList<Modrinth.ProjectHit> hits;
            if (_categoryKey == "mods")
            {
                var facets = gameVersion is null
                    ? "[[\"project_type:mod\"]]"
                    : $"[[\"project_type:mod\"],[\"versions:{gameVersion}\"]]";
                hits = await Modrinth.SearchByFacetsAsync(query, facets, ModrinthSort.Relevance, 0, CancellationToken.None)
                    .ConfigureAwait(false);
            }
            else if (_categoryKey == "packs")
            {
                var facets = gameVersion is null
                    ? "[[\"project_type:resourcepack\"]]"
                    : $"[[\"project_type:resourcepack\"],[\"versions:{gameVersion}\"]]";
                hits = await Modrinth.SearchByFacetsAsync(query, facets, ModrinthSort.Relevance, 0, CancellationToken.None)
                    .ConfigureAwait(false);
            }
            else
            {
                var facets = gameVersion is null
                    ? "[[\"project_type:shader\"]]"
                    : $"[[\"project_type:shader\"],[\"versions:{gameVersion}\"]]";
                hits = await Modrinth.SearchByFacetsAsync(query, facets, ModrinthSort.Relevance, 0, CancellationToken.None)
                    .ConfigureAwait(false);
            }

            _activity.RunOnUiThread(() =>
            {
                _rows!.RemoveAllViews();
                if (hits.Count == 0)
                {
                    _status!.Text = Loc.T("没有匹配结果 · 换个关键词或确认实例版本");
                    return;
                }
                _status!.Text = string.Format(Loc.T("共 {0} 个结果"), hits.Count)
                    + (gameVersion is null ? "" : $" · {gameVersion}");
                foreach (var hit in hits.Take(30))
                    _rows!.AddView(BuildRow(hit));
            });
        }
        catch (Exception ex)
        {
            AppLog.Error("ModsPage", ex);
            _activity.RunOnUiThread(() => _status!.Text = Loc.T("检索失败:") + ex.Message);
        }
        finally
        {
            _busy = false;
        }
    }

    /// <summary>Instance id → game version. Loader instances are named {version}-{loader} (same rule as desktop RepoVM).</summary>
    private static string? ResolveGameVersion()
    {
        var id = ActiveInstanceId();
        if (id is null)
            return null;
        foreach (var loader in new[] { "neoforge", "forge", "quilt", "fabric" })
        {
            var suffix = "-" + loader;
            if (id.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
                return id[..^suffix.Length];
        }
        return id;
    }

    private View BuildRow(Modrinth.ProjectHit hit)
    {
        var card = Skin.Card(_activity);
        card.AddView(Skin.Body(_activity, hit.Title, Skin.Text));
        if (!string.IsNullOrWhiteSpace(hit.Description))
        {
            var desc = Skin.Caption(_activity, hit.Description, Skin.Dim);
            desc.SetMaxLines(2);
            card.AddView(desc);
        }

        var install = Skin.Secondary(_activity, Loc.T("安装到当前实例"));
        install.Click += async (_, _) => await InstallAsync(hit, install);
        var lp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent);
        lp.TopMargin = Skin.Dp(_activity, 8);
        card.AddView(install, lp);
        return card;
    }

    private async Task InstallAsync(Modrinth.ProjectHit hit, Button button)
    {
        var instanceId = ActiveInstanceId();
        if (instanceId is null)
        {
            _status!.Text = Loc.T("尚无实例:先在「版本安装」安装一个版本,或用功能中心导入整合包。");
            return;
        }
        if (_busy)
            return;
        _busy = true;
        button!.Enabled = false;
        try
        {
            _status!.Text = string.Format(Loc.T("正在解析 {0} 的最新文件…"), hit.Title);
            var file = await Modrinth.LatestVersionFileAsync(hit.Slug, CancellationToken.None).ConfigureAwait(false);
            if (file is null)
            {
                _status!.Text = string.Format(Loc.T("{0} 没有可用的文件"), hit.Title);
                return;
            }

            var subDir = _categoryKey switch
            {
                "shaders" => "shaderpacks",
                "packs" => "resourcepacks",
                _ => "mods",
            };
            var targetDir = subDir == "mods"
                ? InstanceRegistry.ModsDirOf(instanceId)
                : Path.Combine(InstanceRegistry.InstanceDirOf(instanceId), subDir);
            Directory.CreateDirectory(targetDir);
            var targetPath = Path.Combine(targetDir, file.FileName);

            _status!.Text = string.Format(Loc.T("正在下载 {0}…"), file.FileName);
            using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(15) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("SalmonLauncher/" + SL.Core.Boot.Runtime.AppVersion);
            await using (var stream = await http.GetStreamAsync(file.Url).ConfigureAwait(false))
            await using (var target = File.Create(targetPath))
            {
                await stream.CopyToAsync(target, CancellationToken.None).ConfigureAwait(false);
            }

            var sizeMb = file.Size / 1024.0 / 1024.0;
            _status!.Text = $"{Loc.T("已安装")}: {file.FileName} ({sizeMb:0.0} MB) → {instanceId}";
        }
        catch (Exception ex)
        {
            AppLog.Error("ModsPage.Install", ex);
            _status!.Text = Loc.T("安装失败:") + ex.Message;
        }
        finally
        {
            _busy = false;
            _activity.RunOnUiThread(() => button!.Enabled = true);
        }
    }
}
