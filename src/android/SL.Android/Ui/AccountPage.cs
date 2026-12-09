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
using SL.Core.Account;
using SL.Core.Logging;
using SL.Shared.Localization;

namespace SL.Android.Ui;

/// <summary>
/// 账户页：正版（微软设备码）登录、离线账户添加、账户切换与删除。
/// 与桌面 AccountVM/DeviceCodeLoginDialog 使用同一 SL.Core 实现。
/// </summary>
internal sealed class AccountPage
{
    private readonly Activity _activity;
    private readonly LinearLayout _content;
    private readonly LinearLayout _rows;
    private readonly TextView _status;
    private readonly EditText _nameInput;
    private readonly Button _msaButton;
    private readonly Button _offlineButton;
    private bool _busy;

    public AccountPage(Activity activity)
    {
        _activity = activity;
        var scroll = Skin.Scroller(activity, out _content);
        View = scroll;

        _content.AddView(Skin.Title(activity, Loc.T("账户")));
        _content.AddView(Skin.Caption(activity,
            Loc.T("正版账户通过微软设备码登录；启动时使用当前账户的皮肤与凭证。")));
        _content.AddView(Skin.Gap(activity, 10));

        var msaCard = Skin.Card(activity);
        msaCard.AddView(Skin.Body(activity, Loc.T("正版授权登录")));
        _status = Skin.Caption(activity, "", Skin.Dim);
        _status.SetPadding(0, Skin.Dp(activity, 6), 0, Skin.Dp(activity, 6));
        msaCard.AddView(_status);
        _msaButton = Skin.Primary(activity, Loc.T("开始登录"));
        _msaButton.Click += async (_, _) => await DeviceLoginAsync();
        msaCard.AddView(_msaButton);
        _content.AddView(msaCard);

        var offlineCard = Skin.Card(activity);
        offlineCard.AddView(Skin.Body(activity, Loc.T("离线账户")));
        _nameInput = new EditText(activity)
        {
            Hint = Loc.T("输入玩家名"),
        };
        _nameInput.SetSingleLine(true);
        _nameInput.SetTextColor(Skin.Text);
        _nameInput.SetHintTextColor(Skin.Dim);
        offlineCard.AddView(_nameInput);
        _offlineButton = Skin.Secondary(activity, Loc.T("添加离线账户"));
        _offlineButton.Click += (_, _) => AddOffline();
        offlineCard.AddView(_offlineButton);
        _content.AddView(offlineCard);

        _rows = new LinearLayout(activity) { Orientation = Orientation.Vertical };
        _content.AddView(_rows);

        Refresh();
    }

    public View View { get; }

    private void Refresh()
    {
        try
        {
            var repo = AccountStore.Load();
            _activity.RunOnUiThread(() =>
            {
                _rows!.RemoveAllViews();
                if (repo.Accounts.Count == 0)
                {
                    _rows!.AddView(Skin.Caption(_activity, Loc.T("还没有账户，先添加一个。"), Skin.Dim));
                    return;
                }

                foreach (var entry in repo.Accounts)
                    _rows!.AddView(BuildRow(entry, repo.ActiveId));
            });
        }
        catch (Exception ex)
        {
            AppLog.Error("AccountPage", ex);
            _activity.RunOnUiThread(() => _status!.Text = Loc.T("读取失败:") + ex.Message);
        }
    }

    private View BuildRow(AccountEntry entry, string activeId)
    {
        var card = Skin.Card(_activity);
        var isActive = entry.Id == activeId;
        var kind = entry.Kind == "msa" ? Loc.T("正版") : Loc.T("离线");
        var title = Skin.Body(_activity,
            entry.Name + (isActive ? $" · {Loc.T("当前")}" : ""), isActive ? Skin.Accent : Skin.Text);
        card.AddView(title);
        var meta = Skin.Caption(_activity,
            $"{kind} · {Loc.T("添加于")} {entry.SavedAt.ToLocalTime():yyyy-MM-dd HH:mm}", Skin.Dim);
        card.AddView(meta);

        var buttonRow = new LinearLayout(_activity) { Orientation = Orientation.Horizontal };
        if (!isActive)
        {
            var activate = Skin.Secondary(_activity, Loc.T("设为当前"));
            var lp1 = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent);
            lp1.RightMargin = Skin.Dp(_activity, 8);
            buttonRow.AddView(activate, lp1);
            activate.Click += (_, _) =>
            {
                try
                {
                    AccountStore.SetActive(entry.Id);
                    Refresh();
                }
                catch (Exception ex)
                {
                    AppLog.Error("AccountPage.SetActive", ex);
                }
            };
        }

        var remove = Skin.Secondary(_activity, Loc.T("删除"));
        remove.Click += (_, _) =>
        {
            try
            {
                AccountStore.Remove(entry.Id);
                Refresh();
            }
            catch (Exception ex)
            {
                AppLog.Error("AccountPage.Remove", ex);
            }
        };
        buttonRow.AddView(remove);

        var lp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        lp.TopMargin = Skin.Dp(_activity, 8);
        card.AddView(buttonRow, lp);
        return card;
    }

    private void AddOffline()
    {
        var name = _nameInput!.Text?.Trim() ?? "";
        if (name.Length == 0)
        {
            _status!.Text = Loc.T("请输入玩家名");
            return;
        }
        try
        {
            AccountStore.AddOffline(name);
            _nameInput.Text = "";
            _status!.Text = string.Format(Loc.T("已添加离线账户 {0}"), name);
            Refresh();
        }
        catch (Exception ex)
        {
            AppLog.Error("AccountPage.AddOffline", ex);
            _status!.Text = Loc.T("添加失败:") + ex.Message;
        }
    }

    /// <summary>
    /// 微软设备码登录：StartAsync 拿到 user code → 打开浏览器 → LoginAsync 轮询 → UpsertMsa。
    /// </summary>
    private async Task DeviceLoginAsync()
    {
        if (_busy)
            return;
        _busy = true;
        _msaButton!.Enabled = false;
        try
        {
            var (userCode, deviceCode, link, interval) = await MsAuth.StartAsync(CancellationToken.None)
                .ConfigureAwait(true);
            _status!.Text = string.Format(
                Loc.T("在浏览器打开 {0} 并输入代码 {1}；登录完成后这里会自动继续。"),
                link, userCode);
            Refresh();

            // 提示后自动拉起浏览器（用户也可以自己复制代码）。
            try
            {
                var intent = new Intent(Intent.ActionView, global::Android.Net.Uri.Parse(link));
                intent.AddFlags(ActivityFlags.NewTask);
                _activity.StartActivity(intent);
            }
            catch (Exception ex)
            {
                AppLog.Info("AccountPage", "browser open failed: " + ex.Message);
            }

            var session = await MsAuth.LoginAsync(deviceCode, interval, 900,
                step => _activity.RunOnUiThread(() => _status!.Text = step),
                CancellationToken.None).ConfigureAwait(true);

            var entry = AccountStore.UpsertMsa(session);
            _status!.Text = string.Format(Loc.T("登录成功:{0}"), entry.Name);
            Refresh();
        }
        catch (OperationCanceledException)
        {
            _status!.Text = Loc.T("登录已取消");
        }
        catch (MsAuthException ex)
        {
            _status!.Text = Loc.T("登录失败:") + ex.Message;
        }
        catch (Exception ex)
        {
            AppLog.Error("AccountPage.DeviceLogin", ex);
            _status!.Text = Loc.T("登录失败:") + ex.Message;
        }
        finally
        {
            _busy = false;
            _activity.RunOnUiThread(() => _msaButton!.Enabled = true);
        }
    }
}
