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
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using SL.App.Infrastructure;
using SL.App.Localization;
using SL.App.Notify;
using SL.Core.Account;
using SL.Core.Logging;
using Windows.ApplicationModel.DataTransfer;

namespace SL.App.Dialogs;

/// <summary>
/// 第三方 OAuth 设备码登录：显示一次性设备码，用户到提供方页面输入后，本窗口自动轮询并完成登录。
/// 只保存社区身份，不影响 Minecraft 正版账户与启动流程。
/// </summary>
public sealed partial class ThirdPartyLoginDialog : ContentDialog
{
    private readonly string _provider;
    private readonly CancellationTokenSource _cts = new();
    private readonly DispatcherQueue _ui;
    private string _link = "";
    private bool _closed;

    public ThirdPartyLoginDialog(string provider)
    {
        InitializeComponent();
        _provider = provider;
        _ui = DispatcherQueue.GetForCurrentThread();

        var name = ThirdPartyAuth.DisplayName(provider);
        Title = name + Loc.T("登录");
        IntroText.Text = Loc.T("第 1 步:点击「打开授权页」,浏览器会转到第三方页面;");
        HintText.Text = Loc.T("第 2 步:登录并粘贴下面的设备码(全程无需复制地址栏内容)。");

        Opened += async (_, _) => await RunAsync();
        Closed += (_, _) =>
        {
            _closed = true;
            _cts.Cancel();
        };
    }

    private async Task RunAsync()
    {
        try
        {
            SetStatus(Loc.T("正在申请设备码…"), working: true);
            var (userCode, deviceCode, link, interval) = await ThirdPartyAuth.StartAsync(_provider, _cts.Token);
            if (_closed)
                return;

            _link = link;
            CodeText.Text = string.Join(' ', userCode.Select(c => c.ToString()));
            CodeText.Tag = userCode;
            CopyButton.IsEnabled = true;
            OpenButton.IsEnabled = true;
            SetStatus(Loc.T("等待浏览器授权中;完成后本窗口会自动继续…"), working: true);

            var profile = await ThirdPartyAuth.LoginAsync(_provider, deviceCode, interval, 900,
                step => _ui.TryEnqueue(() => SetStatus(step, working: true)), _cts.Token);

            var entry = AccountStore.UpsertOAuth(profile);
            AppLog.Info("Account", $"第三方登录成功:{profile.Provider}:{profile.UserName}");
            AppServices.Notify.Publish(NotifyKind.Success,
                string.Format(Loc.T("已添加第三方身份 {0}"), entry.Name));
            Hide();
        }
        catch (OperationCanceledException)
        {
            // 用户关闭了窗口：静默退出
        }
        catch (Exception ex)
        {
            if (_closed)
                return;
            AppLog.Error("Account", ex);
            SetStatus(ex.Message, working: false, error: true);
        }
    }

    private void SetStatus(string text, bool working, bool error = false)
    {
        BusyRing.Visibility = working ? Visibility.Visible : Visibility.Collapsed;
        BusyRing.IsActive = working;
        ErrorIcon.Visibility = error ? Visibility.Visible : Visibility.Collapsed;
        StepText.Text = text;
    }

    private void OnCopy(object sender, RoutedEventArgs e)
    {
        if (CodeText.Tag is not string code || code.Length == 0)
            return;
        var pkg = new DataPackage { RequestedOperation = DataPackageOperation.Copy };
        pkg.SetText(code);
        Clipboard.SetContent(pkg);
        Clipboard.Flush();
        AppServices.Notify.Publish(NotifyKind.Success, Loc.T("设备码已复制,请粘贴到浏览器登录页"));
    }

    private async void OnOpen(object sender, RoutedEventArgs e)
    {
        if (_link.Length == 0)
            return;
        try
        {
            await Windows.System.Launcher.LaunchUriAsync(new Uri(_link));
        }
        catch (Exception ex)
        {
            AppLog.Warn("Login", "打开授权链接失败:" + ex.Message);
        }
    }
}
