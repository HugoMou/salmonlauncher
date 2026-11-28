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
using Microsoft.UI.Xaml.Controls;
using SL.App.Infrastructure;
using SL.App.Notify;
using SL.App.Localization;

namespace SL.App.Navigation;

/// <summary>Frame-based routing: Navigate jumps by Key, and the Frame journal provides the back stack.</summary>
public sealed class NavService
{
    private Frame _frame = null!;

    public string CurrentKey { get; private set; } = ResolveStartKey();

    /// <summary>启动落点：环境变量 &gt; 上次停留页面 &gt; 启动面板。</summary>
    private static string ResolveStartKey()
    {
        if (Environment.GetEnvironmentVariable("SL_START_PAGE") is { Length: > 0 } forced)
            return forced;

        try
        {
            var saved = SL.Core.Capabilities.Executors.SettingsBridge.Host?.Current?.LastPageKey;
            if (saved is { Length: > 0 } && PageCatalog.All.ContainsKey(saved))
                return saved;
        }
        catch
        {
            // 设置还没装配好时静默回退
        }

        return "launch.home";
    }

    /// <summary>Raised when the current page changes (including going back); keeps the NavigationView selection and title in sync.</summary>
    public event Action? CurrentChanged;

    public void Attach(Frame frame)
    {
        _frame = frame;
        _frame.Navigated += OnNavigated;
        ApplySavedStartPage();
        Navigate(CurrentKey);
    }

    /// <summary>
    /// 恢复上次停留的页面。NavService 构造得比 Settings 装配早，所以不能放在字段初始化里，
    /// 必须在 Attach 时再读一次配置。
    /// </summary>
    private void ApplySavedStartPage()
    {
        if (Environment.GetEnvironmentVariable("SL_START_PAGE") is { Length: > 0 })
            return;

        try
        {
            var saved = SL.Core.Capabilities.Executors.SettingsBridge.Host?.Current?.LastPageKey;
            if (saved is { Length: > 0 } && PageCatalog.All.ContainsKey(saved))
                CurrentKey = saved;
        }
        catch
        {
            // 配置尚未就绪时保持默认落点
        }
    }

    private void OnNavigated(object sender, Microsoft.UI.Xaml.Navigation.NavigationEventArgs e)
    {
        if (e.Content is Microsoft.UI.Xaml.FrameworkElement view)
        {
            view.Loaded += (_, _) => Localization.Loc.ApplyTo(view);
            Localization.Loc.ApplyTo(view);

            // PCL 手感：页面整体淡入 + 从下方 14px 上浮到位
            Controls.Motion.PageEnter(view);
        }

        if (e.Parameter is string key && PageCatalog.All.ContainsKey(key) && CurrentKey != key)
        {
            CurrentKey = key;
            Remember(key);
            CurrentChanged?.Invoke();
        }
    }

    /// <summary>
    /// 记住上次停留的页面（PCL 也这么做）：下次打开直接回到原地，不用每次从启动面板重新点。
    /// 环境变量 SL_START_PAGE 优先，忽略记忆值。
    /// </summary>
    private static void Remember(string key)
    {
        if (Environment.GetEnvironmentVariable("SL_START_PAGE") is not null)
            return;
        if (key is "st.terms" or "st.theme")
            return;

        try
        {
            var cfg = AppServices.Settings?.Current;
            if (cfg is null || cfg.LastPageKey == key)
                return;
            AppServices.Settings!.Update(c => c.LastPageKey = key);
        }
        catch (Exception ex)
        {
            SL.Core.Logging.AppLog.Warn("Nav", "记录上次页面失败:" + ex.Message);
        }
    }

    /// <summary>Reload the current page in the current language (called after a language switch).</summary>
    public void ReloadCurrent()
    {
        if (PageCatalog.All.TryGetValue(CurrentKey, out var spec) && _frame.Content is not null)
            _frame.Navigate(spec.PageType, CurrentKey);
    }

    public void Navigate(string key)
    {
        if (string.IsNullOrWhiteSpace(key))
            return;
        if (!PageCatalog.All.TryGetValue(key, out var spec))
        {
            AppServices.Notify.Publish(NotifyKind.Error, string.Format(Loc.T("未注册页面:{0}"), key));
            return;
        }
        if (key == CurrentKey && _frame.Content is not null && _frame.CurrentSourcePageType == spec.PageType)
            return;
        _frame.Navigate(spec.PageType, key);
    }

    public bool CanBack => _frame.CanGoBack;

    public void Back()
    {
        if (_frame.CanGoBack)
            _frame.GoBack();
    }
}
