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
using Android.Text;
using Android.Views;
using Android.Widget;
using SL.Core.Boot;
using SL.Core.Capabilities;
using SL.Core.Logging;
using SL.Core.Settings;
using SL.Shared.Localization;

namespace SL.Android.Ui;

/// <summary>
/// 设置页：内存、JVM 参数、下载源、并发数、语言、数据目录。
/// 与桌面 SettingsPage 共用 SettingsService/AppConfig；保存即落盘 config/app.json。
/// </summary>
internal sealed class SettingsPage
{
    private readonly Activity _activity;
    private readonly SettingsService _settings = new();
    private readonly LinearLayout _content;
    private readonly EditText _memory;
    private readonly EditText _jvmArgs;
    private readonly EditText _concurrency;
    private readonly Spinner _downloadSource;
    private readonly Spinner _language;
    private readonly TextView _status;
    private readonly TextView _dataDir;
    private bool _saving;

    private static readonly string[] Sources = ["auto", "mojang", "bmclapi"];

    public SettingsPage(Activity activity)
    {
        _activity = activity;
        var scroll = Skin.Scroller(activity, out _content);
        View = scroll;
        var current = _settings.Current;

        _content.AddView(Skin.Title(activity, Loc.T("设置")));
        _content.AddView(Skin.Caption(activity,
            Loc.T("设置保存在应用数据目录的 config/app.json，与桌面版字段兼容。")));
        _content.AddView(Skin.Gap(activity, 10));

        var memoryCard = Skin.Card(activity);
        memoryCard.AddView(Skin.Body(activity, Loc.T("内存 (MB)")));
        _memory = new EditText(activity)
        {
            InputType = InputTypes.ClassNumber,
            Text = current.MemoryMb.ToString(),
        };
        _memory.SetSingleLine(true);
        _memory.SetTextColor(Skin.Text);
        memoryCard.AddView(_memory);
        _content.AddView(memoryCard);

        var jvmCard = Skin.Card(activity);
        jvmCard.AddView(Skin.Body(activity, Loc.T("JVM 参数")));
        _jvmArgs = new EditText(activity) { Text = current.JvmExtraArgs };
        _jvmArgs.SetMinLines(2);
        _jvmArgs.SetTextColor(Skin.Text);
        jvmCard.AddView(_jvmArgs);
        _content.AddView(jvmCard);

        var sourceCard = Skin.Card(activity);
        sourceCard.AddView(Skin.Body(activity, Loc.T("下载源")));
        _downloadSource = new Spinner(activity);
        _downloadSource.Adapter = new SimpleStringAdapter(activity,
            [Loc.T("自动"), Loc.T("Mojang 官方"), Loc.T("BMCLAPI 镜像")]);
        _downloadSource.SetSelection(Math.Max(0, Array.IndexOf(Sources, current.DownloadSource)));
        sourceCard.AddView(_downloadSource);
        _content.AddView(sourceCard);

        var concurrencyCard = Skin.Card(activity);
        concurrencyCard.AddView(Skin.Body(activity, Loc.T("并发下载数")));
        _concurrency = new EditText(activity)
        {
            InputType = InputTypes.ClassNumber,
            Text = current.TransferConcurrency.ToString(),
        };
        _concurrency.SetSingleLine(true);
        _concurrency.SetTextColor(Skin.Text);
        concurrencyCard.AddView(_concurrency);
        _content.AddView(concurrencyCard);

        var languageCard = Skin.Card(activity);
        languageCard.AddView(Skin.Body(activity, Loc.T("语言")));
        _language = new Spinner(activity);
        var languageNames = Loc.Languages
            .Select(l => Loc.DisplayName(l.Code))
            .ToList();
        _language.Adapter = new SimpleStringAdapter(activity, languageNames);
        var langIndex = Loc.Languages.ToList()
            .FindIndex(l => l.Code == current.Language);
        _language.SetSelection(Math.Max(0, langIndex));
        languageCard.AddView(_language);
        _content.AddView(languageCard);

        var save = Skin.Primary(activity, Loc.T("保存设置"));
        save.Click += async (_, _) => await SaveAsync();
        _content.AddView(save);

        _status = Skin.Caption(activity, "", Skin.Accent);
        _status.SetPadding(0, Skin.Dp(activity, 8), 0, 0);
        _content.AddView(_status);

        var dataCard = Skin.Card(activity);
        dataCard.AddView(Skin.Body(activity, Loc.T("数据目录")));
        _dataDir = Skin.Caption(activity, Runtime.Root, Skin.Dim);
        _dataDir.SetMaxLines(3);
        dataCard.AddView(_dataDir);
        _content.AddView(dataCard);

        var version = Skin.Caption(activity,
            string.Format(Loc.T("版本 {0} · 功能点 {1}"),
                Runtime.AppVersion, CapabilityRegistry.Shared.VariantTotal()),
            Skin.Dim);
        _content.AddView(version);
    }

    public View View { get; }

    private async Task SaveAsync()
    {
        if (_saving)
            return;
        _saving = true;
        try
        {
            var memory = int.TryParse(_memory!.Text, out var m) && m >= 512 && m <= 32768 ? m : 4096;
            var concurrency = int.TryParse(_concurrency!.Text, out var c) && c >= 1 && c <= 32 ? c : 6;
            var selected = _downloadSource!.SelectedItemPosition;
            var sourceIndex = selected >= 0 && selected < Sources.Length ? selected : 0;
            var langIndex = _language!.SelectedItemPosition;
            var language = langIndex >= 0 && langIndex < Loc.Languages.Count
                ? Loc.Languages[langIndex].Code
                : "auto";
            var jvm = _jvmArgs!.Text ?? "";

            await Task.Run(() =>
            {
                _settings.Update(cfg =>
                {
                    cfg.MemoryMb = memory;
                    cfg.TransferConcurrency = concurrency;
                    cfg.DownloadSource = Sources[sourceIndex];
                    cfg.Language = language;
                    cfg.JvmExtraArgs = jvm;
                });
            }).ConfigureAwait(true);

            if (language != _settings.Current.Language)
            {
                // 保存后立即应用新语言并重建界面。
                Loc.Initialize(language);
                _activity.Recreate();
                return;
            }

            _status!.Text = Loc.T("设置已保存");
        }
        catch (Exception ex)
        {
            AppLog.Error("SettingsPage", ex);
            _status!.Text = Loc.T("保存失败:") + ex.Message;
        }
        finally
        {
            _saving = false;
        }
    }
}
