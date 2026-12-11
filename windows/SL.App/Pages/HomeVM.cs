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
using System.Collections.ObjectModel;
using System.Text.RegularExpressions;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using SL.Core.Account;
using SL.Core.Instances;
using SL.Core.Launch;
using SL.Core.Logging;
using SL.App.Dialogs;
using SL.App.Localization;
using SL.App.Infrastructure;
using SL.App.Notify;
using SL.Core.Text;

namespace SL.App.Pages;

/// <summary>A row in the instance list.</summary>
public sealed class InstanceRow : System.ComponentModel.INotifyPropertyChanged
{
    private bool _selected;

    public InstanceRow(InstanceInfo info)
    {
        Id = info.InstanceId;
        Loader = LoaderOf(info.InstanceId);
        MinecraftVersion = VersionOf(info.InstanceId);
        Badge = BadgeOf(info.InstanceId);
        LastPlayedText = LastPlayedOf(info.InstanceId);
        Detail = string.IsNullOrEmpty(MinecraftVersion)
            ? string.Format(Loc.T("{0} · {1} · {2} MB"), Loader, LastPlayedText, info.SizeMb)
            : string.Format(Loc.T("{0} · {1} · {2} · {3} MB"), Loader, MinecraftVersion, LastPlayedText, info.SizeMb);
    }

    /// <summary>加载器名称（Fabric / Forge / NeoForge / Quilt / OptiFine / 原版）。</summary>
    public string Loader { get; }

    /// <summary>从实例 id 里解析出的 Minecraft 版本号；解析不出时为空。</summary>
    public string MinecraftVersion { get; }

    /// <summary>最近一次运行时间（取自 logs/latest.log）；从未启动过则显示「未运行」。</summary>
    public string LastPlayedText { get; }

    private static string LastPlayedOf(string instanceId)
    {
        try
        {
            var log = Path.Combine(InstanceRegistry.InstanceDirOf(instanceId), "logs", "latest.log");
            if (File.Exists(log))
                return string.Format(Loc.T("最近 {0}"), DateText.Short(File.GetLastWriteTimeUtc(log)));
        }
        catch (Exception ex)
        {
            AppLog.Warn("Home", "读取实例日志时间失败:" + ex.Message);
        }

        return Loc.T("未运行");
    }

    private static readonly Regex VersionPattern = new(@"\d+\.\d+(?:\.\d+)?", RegexOptions.Compiled);

    private static string VersionOf(string id)
    {
        var matches = VersionPattern.Matches(id);
        return matches.Count == 0 ? "" : matches[^1].Value;
    }

    private static string LoaderOf(string id)
    {
        var text = id.ToLowerInvariant();
        if (text.Contains("neoforge"))
            return "NeoForge";
        if (text.Contains("fabric"))
            return "Fabric";
        if (text.Contains("quilt"))
            return "Quilt";
        if (text.Contains("forge"))
            return "Forge";
        if (text.Contains("optifine"))
            return "OptiFine";
        return Loc.T("原版");
    }

    public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;

    /// <summary>是否就是当前选中的实例（「全部实例」卡片上打勾）。</summary>
    public bool IsSelected
    {
        get => _selected;
        set
        {
            if (_selected == value)
                return;
            _selected = value;
            Raise(nameof(IsSelected));
            Raise(nameof(SelectedMarkVisibility));
        }
    }

    public Microsoft.UI.Xaml.Visibility SelectedMarkVisibility
        => _selected ? Microsoft.UI.Xaml.Visibility.Visible : Microsoft.UI.Xaml.Visibility.Collapsed;

    private void Raise(string name)
        => PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(name));

    public string Id { get; }
    public string Detail { get; }

    /// <summary>版本方块上的短标签（仿 PCL 的版本图标）：fabric/forge/neoforge/quilt/原版。</summary>
    public string Badge { get; }

    private static string BadgeOf(string id)
    {
        var text = id.ToLowerInvariant();
        if (text.Contains("neoforge"))
            return "NF";
        if (text.Contains("fabric"))
            return "FA";
        if (text.Contains("quilt"))
            return "QU";
        if (text.Contains("forge"))
            return "FO";
        if (text.Contains("optifine"))
            return "OF";
        return "MC";
    }

    public override string ToString() => Id;
}

/// <summary>One switchable account on the home page (offline or Microsoft).</summary>
public sealed class AccountRow
{
    public AccountRow(SL.Core.Account.AccountEntry entry)
    {
        Id = entry.Id;
        Name = entry.Name;
        Kind = entry.Kind;
        TypeText = entry.Kind == "msa" ? Loc.T("正版账户") : Loc.T("离线账户");
        Glyph = entry.Kind == "msa" ? "\uE8EA" : "\uE77B";
    }

    public string Id { get; }
    public string Name { get; }
    public string Kind { get; }
    public string TypeText { get; }
    public string Glyph { get; }

    public string Label => Name + " · " + TypeText;

    public override string ToString() => Label;
}

/// <summary>A game-window size preset shown on the launch panel.</summary>
public sealed record WindowPreset(string Label, int Width, int Height)
{
    public override string ToString() => Label;
}

/// <summary>Home view model: instance selection, account identity, one-click launch, and shortcuts.</summary>
public sealed class HomeVM : VmBase
{
    private readonly DispatcherQueue _ui = DispatcherQueue.GetForCurrentThread();

    public HomeVM()
    {
        LaunchCommand = new RelayCommand(async () => await LaunchAsync(),
            () => !Busy && SelectedInstance is not null);
        OpenDownloadCommand = new RelayCommand(() => AppServices.Nav.Navigate("dl.game"));
        OpenMultiplayerCommand = new RelayCommand(() => AppServices.Nav.Navigate("tools.online"));
        OpenDiagCommand = new RelayCommand(() => AppServices.Nav.Navigate("tools.diag"));
        OpenLogsCommand = new RelayCommand(() => AppServices.Nav.Navigate("tools.log"));
        OpenAccountCommand = new RelayCommand(() => AppServices.Nav.Navigate("st.account"));
        CancelLaunchCommand = new RelayCommand(CancelLaunch, () => _launchCts is not null);
        // After creating / signing in to an account in the welcome page, the home card must update immediately (the user has not left home yet, so re-entry refresh will not run)
        AppServices.Settings.Changed += _ =>
        {
            RefreshAccount();
            RefreshLaunchSettings();
        };
        Refresh();
    }

    public ObservableCollection<InstanceRow> Instances { get; } = [];

    public RelayCommand LaunchCommand { get; }
    public RelayCommand OpenDownloadCommand { get; }
    public RelayCommand OpenMultiplayerCommand { get; }
    public RelayCommand OpenDiagCommand { get; }
    public RelayCommand OpenLogsCommand { get; }
    public RelayCommand OpenAccountCommand { get; }
    public RelayCommand CancelLaunchCommand { get; }

    // ------------------------------------------------------------ Startup progress

    /// <summary>Recent launch-pipeline steps, newest last (bounded so the panel never grows unbounded).</summary>
    public ObservableCollection<string> LaunchSteps { get; } = [];

    private CancellationTokenSource? _launchCts;

    /// <summary>Cancel is only meaningful while the pipeline is still preparing (before the game process starts).</summary>
    public Visibility CancelVisibility => _launchCts is not null ? Visibility.Visible : Visibility.Collapsed;

    private void CancelLaunch()
    {
        if (_launchCts is null)
            return;
        StatusText = Loc.T("正在取消启动…");
        try { _launchCts.Cancel(); }
        catch (ObjectDisposedException) { }
    }

    // ------------------------------------------------------------ Launch settings

    public ObservableCollection<WindowPreset> WindowPresets { get; } =
    [
        new(Loc.T("默认窗口"), 0, 0),
        new("854 × 480", 854, 480),
        new("1280 × 720", 1280, 720),
        new("1600 × 900", 1600, 900),
        new("1920 × 1080", 1920, 1080),
    ];

    /// <summary>Memory in MB; NumberBox binds to double, so the conversion lives here.</summary>
    public double MemoryMb
    {
        get => AppServices.Settings.Current.MemoryMb;
        set
        {
            var clamped = Math.Clamp((int)Math.Round(value / 256) * 256, 512, 32768);
            if (clamped == AppServices.Settings.Current.MemoryMb)
                return;
            AppServices.Settings.Update(c => c.MemoryMb = clamped);
            On(nameof(MemoryMb));
        }
    }

    private WindowPreset? _selectedWindowPreset;

    public WindowPreset? SelectedWindowPreset
    {
        get => _selectedWindowPreset;
        set
        {
            if (!Set(ref _selectedWindowPreset, value) || value is null)
                return;
            AppServices.Settings.Update(c =>
            {
                c.GameWidth = value.Width;
                c.GameHeight = value.Height;
            });
        }
    }

    public string JvmArgsText => AppServices.Settings.Current.JvmExtraArgs;

    /// <summary>Persist the JVM arguments when the text box loses focus instead of on every keystroke.</summary>
    public void SetJvmArgs(string text)
    {
        var args = (text ?? "").Trim();
        if (args == AppServices.Settings.Current.JvmExtraArgs)
            return;
        AppServices.Settings.Update(c => c.JvmExtraArgs = args);
        On(nameof(JvmArgsText));
    }

    private void RefreshLaunchSettings()
    {
        On(nameof(MemoryMb));
        On(nameof(JvmArgsText));
        SyncWindowPresetFromSettings();
    }

    private void SyncWindowPresetFromSettings()
    {
        var cfg = AppServices.Settings.Current;
        var match = WindowPresets.FirstOrDefault(p => p.Width == cfg.GameWidth && p.Height == cfg.GameHeight)
                    ?? WindowPresets[0];
        if (!ReferenceEquals(_selectedWindowPreset, match))
            Set(ref _selectedWindowPreset, match, nameof(SelectedWindowPreset));
        else
            On(nameof(SelectedWindowPreset));
    }

    // ------------------------------------------------------------ Accounts

    public ObservableCollection<AccountRow> Accounts { get; } = [];

    private AccountRow? _selectedAccount;

    public AccountRow? SelectedAccount
    {
        get => _selectedAccount;
        set
        {
            if (!Set(ref _selectedAccount, value) || value is null || _suppressAccountSync)
                return;

            SL.Core.Account.AccountStore.SetActive(value.Id);
            AppServices.Settings.Update(c =>
            {
                c.ActiveAccountId = value.Id;
                c.AccountName = value.Name;
                c.AccountType = value.Kind == "msa" ? "msa" : "offline";
            });
            ApplyAccount(value);
        }
    }

    private bool _suppressAccountSync;

    private void ApplyAccount(AccountRow row)
    {
        AccountGlyph = row.Glyph;
        AccountName = row.Name;
        AccountDetail = row.TypeText + " · " + Loc.T("点击前往账户管理");
    }

    private InstanceRow? _selectedInstance;
    public InstanceRow? SelectedInstance
    {
        get => _selectedInstance;
        set
        {
            if (!Set(ref _selectedInstance, value))
                return;

            // Picking an instance here must be the same choice the instance pages see.
            if (value is not null && !_suppressSelectionSync)
            {
                _lastSelectedId = value.Id;
                SL.App.Instances.InstanceContext.Select(value.Id);
            }

            // The launch button is only usable once an instance is selected.
            LaunchCommand.NotifyCanExecuteChanged();
            On(nameof(LaunchHint));
        }
    }

    /// <summary>Set while rebuilding the list, so restoring the selection does not write it back.</summary>
    private bool _suppressSelectionSync;

    private string? _lastSelectedId;

    private bool _busy;
    public bool Busy
    {
        get => _busy;
        private set
        {
            if (Set(ref _busy, value))
            {
                LaunchCommand.NotifyCanExecuteChanged();
                On(nameof(ProgressVisibility));
                On(nameof(LaunchHint));
            }
        }
    }

    public Visibility ProgressVisibility => Busy ? Visibility.Visible : Visibility.Collapsed;

    private string _statusText = Loc.T("就绪");
    public string StatusText { get => _statusText; private set => Set(ref _statusText, value); }

    public string LaunchHint => Busy
        ? Loc.T("正在启动,请稍候…")
        : SelectedInstance is null
            ? Loc.T("先安装或选择一个实例才能启动")
            : Loc.T("点击开始游戏 · 使用所选实例与当前账户");

    private string _accountGlyph = "\uE77B";
    public string AccountGlyph { get => _accountGlyph; private set => Set(ref _accountGlyph, value); }

    private string _accountName = "";
    public string AccountName { get => _accountName; private set => Set(ref _accountName, value); }

    private string _accountDetail = "";
    public string AccountDetail { get => _accountDetail; private set => Set(ref _accountDetail, value); }

    private string _instanceSummary = "";
    public string InstanceSummary { get => _instanceSummary; private set => Set(ref _instanceSummary, value); }

    public void Refresh()
    {
        var fresh = InstanceRegistry.List().Select(i => new InstanceRow(i)).ToList();

        // Follow the shared instance context so the launch panel and instance pages never disagree.
        SL.App.Instances.InstanceContext.Refresh();
        var target = SL.App.Instances.InstanceContext.CurrentId;

        _suppressSelectionSync = true;
        Instances.Clear();
        foreach (var row in fresh)
            Instances.Add(row);

        // Force one notification after rebuilding the collection to avoid losing selection when the ComboBox binds SelectedItem first
        SelectedInstance = null;
        SelectedInstance = fresh.FirstOrDefault(r => r.Id == target)
                           ?? fresh.FirstOrDefault(r => r.Id == _lastSelectedId)
                           ?? fresh.FirstOrDefault();
        _suppressSelectionSync = false;

        _lastSelectedId = SelectedInstance?.Id;
        if (SelectedInstance is { } picked)
            SL.App.Instances.InstanceContext.Select(picked.Id);

        InstanceSummary = fresh.Count == 0
            ? Loc.T("尚无实例 · 可前往「资源 → 游戏版本」安装")
            : string.Format(Loc.T("共 {0} 个实例 · 就绪"), fresh.Count);

        // With no instance front and centre, "ready" is a lie. The summary on the right already
        // explains what to do, so keep the left-hand line short to avoid printing it three times.
        if (fresh.Count == 0 && !Busy)
            StatusText = Loc.T("未就绪");

        // Selection changes during the rebuild are suppressed, so refresh dependants once here.
        LaunchCommand.NotifyCanExecuteChanged();
        On(nameof(LaunchHint));

        RefreshAccount();
        RefreshLaunchSettings();
    }

    private void RefreshAccount()
    {
        var repo = AccountStore.Load();
        // OAuth identities (Google / GitHub) are not Minecraft accounts and must not become the launch account.
        var launchable = repo.Accounts.Where(a => a.Kind != "oauth").ToList();

        _suppressAccountSync = true;
        Accounts.Clear();
        foreach (var entry in launchable)
            Accounts.Add(new AccountRow(entry));

        var active = Accounts.FirstOrDefault(a => a.Id == repo.ActiveId) ?? Accounts.FirstOrDefault();
        SelectedAccount = active;
        _suppressAccountSync = false;

        if (active is null)
        {
            AccountGlyph = "\uE77B";
            AccountName = AppServices.Settings.Current.AccountName;
            AccountDetail = Loc.T("离线名 · 前往「账户」页管理账户");
            return;
        }

        // A stale ActiveId (or a store with only OAuth entries) still needs a launchable active account.
        if (active.Id != repo.ActiveId)
        {
            SL.Core.Account.AccountStore.SetActive(active.Id);
            AppServices.Settings.Update(c =>
            {
                c.ActiveAccountId = active.Id;
                c.AccountName = active.Name;
                c.AccountType = active.Kind == "msa" ? "msa" : "offline";
            });
        }

        ApplyAccount(active);
    }

    /// <summary>Copy an instance (mods, saves, config) without blocking the UI thread.</summary>
    public async Task DuplicateAsync(InstanceRow row)
    {
        if (Busy)
            return;

        Busy = true;
        StatusText = string.Format(Loc.T("正在复制实例 {0}…"), row.Id);
        try
        {
            var newId = await Task.Run(() => InstanceRegistry.DuplicateInstance(row.Id)).ConfigureAwait(true);
            Refresh();
            SelectedInstance = Instances.FirstOrDefault(r => r.Id == newId);
            AppServices.Notify.Publish(NotifyKind.Success, string.Format(Loc.T("已复制为 {0}"), newId));
            StatusText = string.Format(Loc.T("已复制实例为 {0}"), newId);
            AppLog.Info("Home", $"实例已复制:{row.Id} -> {newId}");
        }
        catch (Exception ex)
        {
            AppLog.Error("Home", ex);
            await AppServices.Dialogs.AlertAsync(Loc.T("复制实例失败"), ex.Message, MsgMark.Warning).ConfigureAwait(true);
            StatusText = Loc.T("复制实例失败");
        }
        finally
        {
            Busy = false;
        }
    }

    /// <summary>Delete an instance directory after confirmation; never deletes the shared versions/libraries.</summary>
    public async Task DeleteAsync(InstanceRow row)
    {
        if (Busy)
            return;

        var ok = await AppServices.Dialogs.ConfirmAsync(
            Loc.T("删除实例"),
            string.Format(Loc.T("确定删除实例 {0} 吗？模组、存档与配置都会一并删除，此操作不可撤销。"), row.Id),
            MsgMark.Warning,
            Loc.T("删除"),
            Loc.T("取消")).ConfigureAwait(true);
        if (!ok)
            return;

        Busy = true;
        StatusText = string.Format(Loc.T("正在删除实例 {0}…"), row.Id);
        try
        {
            await Task.Run(() => InstanceRegistry.DeleteInstance(row.Id)).ConfigureAwait(true);
            Refresh();
            AppServices.Notify.Publish(NotifyKind.Success, string.Format(Loc.T("已删除实例 {0}"), row.Id));
            StatusText = string.Format(Loc.T("已删除实例 {0}"), row.Id);
            AppLog.Info("Home", $"实例已删除:{row.Id}");
        }
        catch (Exception ex)
        {
            AppLog.Error("Home", ex);
            await AppServices.Dialogs.AlertAsync(Loc.T("删除实例失败"), ex.Message, MsgMark.Warning).ConfigureAwait(true);
            StatusText = Loc.T("删除实例失败");
        }
        finally
        {
            Busy = false;
        }
    }

    private async Task LaunchAsync()
    {
        if (Busy)
            return;
        Busy = true;
        var cts = new CancellationTokenSource();
        _launchCts = cts;
        LaunchSteps.Clear();
        On(nameof(CancelVisibility));
        CancelLaunchCommand.NotifyCanExecuteChanged();
        try
        {
            var repo = AccountStore.Load();
            var active = repo.Accounts.FirstOrDefault(a => a.Id == repo.ActiveId);
            var accountName = active?.Name ?? AppServices.Settings.Current.AccountName;
            LaunchPipeline.LaunchIdentity? identity = null;

            if (active?.Kind == "msa")
            {
                if (active.Session is not { } session)
                {
                    var relogin = await AppServices.Dialogs.ConfirmAsync(
                        Loc.T("账户需要重新登录"),
                        string.Format(Loc.T("账户 {0} 的登录已失效。现在前往账户设置重新登录吗？"), active.Name),
                        MsgMark.Warning,
                        Loc.T("去登录"),
                        Loc.T("取消")).ConfigureAwait(true);
                    if (relogin)
                        AppServices.Nav.Navigate("st.account");
                    return;
                }
                StatusText = Loc.T("正在准备正版会话…");
                session = await MsAuth.EnsureFreshAsync(session,
                    step => _ui.TryEnqueue(() => StatusText = step)).ConfigureAwait(true);
                AccountStore.UpsertMsa(session);
                identity = new LaunchPipeline.LaunchIdentity(session.Name, session.Uuid, session.MinecraftAccessToken, "msa");
                accountName = session.Name;
            }

            var instanceId = SelectedInstance?.Id ?? LaunchPipeline.LatestInstanceId();
            if (string.IsNullOrEmpty(instanceId))
            {
                // No instance yet: offer to go where it can be installed instead of a dead-end notice.
                var goInstall = await AppServices.Dialogs.ConfirmAsync(
                    Loc.T("尚未安装任何版本"),
                    Loc.T("启动游戏需要先安装一个版本。现在前往「资源 → 游戏版本」安装吗？"),
                    MsgMark.Question,
                    Loc.T("去安装"),
                    Loc.T("取消")).ConfigureAwait(true);
                if (goInstall)
                    AppServices.Nav.Navigate("dl.game");
                return;
            }

            var cfg = AppServices.Settings.Current;
            StatusText = string.Format(Loc.T("正在准备实例 {0}…"), instanceId);
            LaunchPipeline.Step += OnPipelineStep;
            LaunchResult result;
            try
            {
                result = await LaunchPipeline.StartAsync(instanceId, accountName, cfg.MemoryMb,
                    cts.Token, identity, cfg.JvmExtraArgs, cfg.GameWidth, cfg.GameHeight)
                    .ConfigureAwait(true);
            }
            finally
            {
                LaunchPipeline.Step -= OnPipelineStep;
            }

            // Preparation is over (success or failure); cancelling would no longer abort anything.
            _launchCts = null;
            On(nameof(CancelVisibility));
            CancelLaunchCommand.NotifyCanExecuteChanged();

            if (result.Success)
            {
                AppLog.Info("Launch", $"游戏已启动:{instanceId}(PID {result.ProcessId},{accountName})");
                AppServices.Notify.Publish(NotifyKind.Success, Loc.T("游戏已启动!"));
                StatusText = string.Format(Loc.T("游戏运行中(PID {0}) · 关闭游戏后可继续操作"), result.ProcessId);
            }
            else
            {
                AppLog.Info("Launch", "启动失败:" + result.Error);
                AppServices.Notify.Publish(NotifyKind.Error, Loc.T("启动失败:") + (result.Error ?? Loc.T("未知原因")));
                StatusText = Loc.T("启动失败:") + (result.Error ?? Loc.T("未知原因"));

                // A failed launch is the moment diagnostics matter most: offer the jump instead of
                // making the user find the page themselves.
                var diagnose = await AppServices.Dialogs.ConfirmAsync(
                    Loc.T("启动失败"),
                    (result.Error ?? Loc.T("未知原因"))
                    + "\n\n" + Loc.T("要打开崩溃诊断分析日志吗？"),
                    MsgMark.Question,
                    Loc.T("打开诊断"),
                    Loc.T("关闭")).ConfigureAwait(true);

                if (diagnose)
                    AppServices.Nav.Navigate("tools.diag");
            }
        }
        catch (OperationCanceledException)
        {
            AppLog.Info("Launch", "启动已取消");
            AppServices.Notify.Publish(NotifyKind.Info, Loc.T("已取消启动"));
            StatusText = Loc.T("已取消启动");
        }
        catch (Exception ex)
        {
            AppLog.Error("Launch", ex);
            AppServices.Notify.Publish(NotifyKind.Error, Loc.T("启动失败:") + ex.Message);
            StatusText = Loc.T("启动失败:") + ex.Message;
        }
        finally
        {
            if (ReferenceEquals(_launchCts, cts))
            {
                _launchCts = null;
                On(nameof(CancelVisibility));
                CancelLaunchCommand.NotifyCanExecuteChanged();
            }
            Busy = false;
        }
    }

    private void OnPipelineStep(string step)
        => _ui.TryEnqueue(() =>
        {
            StatusText = step;
            LaunchSteps.Add(step);
            while (LaunchSteps.Count > 6)
                LaunchSteps.RemoveAt(0);
        });
}
