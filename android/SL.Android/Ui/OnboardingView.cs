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
using Android.Graphics.Drawables;
using Android.Views;
using Android.Widget;
using SL.Core.Account;
using SL.Core.Logging;
using SL.Core.Migration;
using SL.Core.Settings;
using SL.Shared.Localization;

namespace SL.Android.Ui;

/// <summary>
/// 安卓版首次启动引导：与桌面版 OnboardingView 相同的五步流程
/// （语言 → 条款 → 迁移 → 账户 → 主题）加完成页。文案全部复用四语言词表；
/// 步骤顶部的圆点打勾、进度条文案与桌面一致。
/// 账户步在安卓上不设门槛（预览版暂无登录界面，提示稍后在功能中心添加）。
/// </summary>
internal sealed class OnboardingView : FrameLayout
{
    private const int StepCount = 5;
    private const int ThemeStep = 4;
    private const string TermsVersion = "3.0";

    private readonly MainActivity _activity;
    private readonly Action _completed;
    private readonly SettingsService _settings = new();
    private readonly string _detected;

    private readonly TextView[] _dots = new TextView[StepCount];
    private readonly TextView[] _labels = new TextView[StepCount];
    private readonly TextView[] _bullets = new TextView[9];
    private readonly View[] _panels = new View[StepCount + 1];
    private TextView _progress;
    private CheckBox _termsCheck;
    private TextView _migrateHint;
    private LinearLayout _migrateList;
    private TextView _accountHint;
    private TextView _themeStatus;
    private Button _back;
    private Button _skip;
    private Button _next;
    private Button _start;
    private LinearLayout _langList;

    private int _step;
    private int _reached;

    public OnboardingView(MainActivity activity, string detected, Action completed) : base(activity)
    {
        _activity = activity;
        _detected = detected;
        _completed = completed;

        SetBackgroundColor(Skin.Bg);

        var outer = new LinearLayout(activity) { Orientation = Orientation.Vertical };
        var pad = Skin.Dp(activity, 22);
        outer.SetPadding(pad, Skin.Dp(activity, 14), pad, Skin.Dp(activity, 16));
        AddView(outer, new FrameLayout.LayoutParams(-1, -1));

        outer.AddView(Skin.Title(activity, Loc.T("欢迎使用 SalmonLauncher"), 20));
        outer.AddView(Skin.Caption(activity, Loc.T("几分钟完成设置，之后随时可在「账户」「外观主题」等页面里修改。")));

        // ---- 圆点进度行：数字 → 强调色描边 → 完成打勾 ----
        var dotsRow = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
        dotsRow.SetPadding(0, Skin.Dp(activity, 14), 0, Skin.Dp(activity, 10));
        var stepLabels = new[] { Loc.T("语言"), Loc.T("条款"), Loc.T("迁移"), Loc.T("账户"), Loc.T("主题") };
        for (var i = 0; i < StepCount; i++)
        {
            var index = i;
            var pair = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
            pair.SetGravity(GravityFlags.CenterVertical);
            var dot = new TextView(activity)
            {
                Text = (i + 1).ToString(),
                TextSize = 12,
                Gravity = GravityFlags.Center,
            };
            dot.SetTextColor(Skin.Dim);
            var dotSize = Skin.Dp(activity, 26);
            var lp = new LinearLayout.LayoutParams(dotSize, dotSize);
            lp.RightMargin = Skin.Dp(activity, 7);
            dot.LayoutParameters = lp;
            _dots[i] = dot;

            var label = Skin.Caption(activity, stepLabels[i]);
            _labels[i] = label;
            label.Click += (_, _) => { if (index <= _reached) ShowStep(index); };

            pair.AddView(dot);
            pair.AddView(label);
            var pairLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent);
            pairLp.RightMargin = Skin.Dp(activity, 18);
            pair.LayoutParameters = pairLp;
            dotsRow.AddView(pair);
        }

        var progressWrap = new FrameLayout(activity);
        _progress = Skin.Caption(activity, $"{Loc.T("已完成")} 0/{StepCount}");
        _progress.Gravity = GravityFlags.Right;
        progressWrap.AddView(_progress, new FrameLayout.LayoutParams(-1, -2));
        var row = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
        row.Orientation = Orientation.Horizontal;
        row.AddView(dotsRow, new LinearLayout.LayoutParams(0, -2, 1f));
        row.AddView(progressWrap, new LinearLayout.LayoutParams(-2, -2));
        outer.AddView(row);

        // ---- 步骤面板 ----
        var panels = new FrameLayout(activity)
        {
            LayoutParameters = new LinearLayout.LayoutParams(-1, 0, 1f),
        };
        outer.AddView(panels);

        panels.AddView(BuildLangPanel(activity));
        panels.AddView(BuildTermsPanel(activity));
        var migratePanel = BuildMigratePanel(activity, out _migrateHint, out _migrateList);
        panels.AddView(migratePanel);
        panels.AddView(BuildAccountPanel(activity, out _accountHint));
        panels.AddView(BuildThemePanel(activity, out _themeStatus));
        panels.AddView(BuildDonePanel(activity));
        for (var i = 0; i <= StepCount; i++)
            _panels[i] = panels.GetChildAt(i)!;

        // ---- 底部按钮行 ----
        var buttons = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
        _back = Skin.Secondary(activity, Loc.T("上一步"));
        _back.Visibility = ViewStates.Gone;
        buttons.AddView(_back, RowLp(activity, 0));

        var spacer = new Space(activity);
        buttons.AddView(spacer, new LinearLayout.LayoutParams(0, 1, 1f));

        _skip = Skin.Secondary(activity, Loc.T("跳过引导"));
        _skip.Visibility = ViewStates.Gone;
        buttons.AddView(_skip, RowLp(activity, Skin.Dp(activity, 10)));

        _next = Skin.Primary(activity, Loc.T("下一步"));
        buttons.AddView(_next, RowLp(activity, 0));

        _start = Skin.Primary(activity, Loc.T("开始使用"));
        _start.Visibility = ViewStates.Gone;
        buttons.AddView(_start, RowLp(activity, 0));

        _back.Click += (_, _) => { if (_step > 0) ShowStep(_step - 1); };
        _next.Click += OnNext;
        _start.Click += OnFinish;
        _skip.Click += OnSkip;
        outer.AddView(buttons);

        ScanMigration(activity, _migrateHint, _migrateList);
        ShowStep(0);
    }

    private static LinearLayout.LayoutParams RowLp(Context ctx, int leftMargin)
    {
        var lp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent);
        lp.LeftMargin = leftMargin;
        return lp;
    }

    // ---------------------------------------------------------- 步骤 0：语言

    private View BuildLangPanel(Context ctx)
    {
        _langList = new LinearLayout(ctx) { Orientation = Orientation.Vertical };
        _langList.SetPadding(0, Skin.Dp(ctx, 14), 0, 0);
        var current = _settings.Current.Language;
        foreach (var lang in Loc.Languages)
        {
            var code = lang.Code;
            var text = lang.Name;
            if (code == Loc.AutoCode)
                text += $" ({Loc.DisplayName(_detected)})";

            var option = Skin.Body(ctx, text, Skin.Text);
            option.SetPadding(Skin.Dp(ctx, 14), Skin.Dp(ctx, 11), Skin.Dp(ctx, 14), Skin.Dp(ctx, 11));
            var lp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
            lp.BottomMargin = Skin.Dp(ctx, 8);
            option.LayoutParameters = lp;
            option.Click += (_, _) =>
            {
                if (code == _settings.Current.Language)
                    return;
                _settings.Update(c => c.Language = code);
                Loc.Initialize(code == Loc.AutoCode ? null : code);
                _activity.Recreate(); // 重建整个界面，引导重新从语言步开始（语言即第一步）
            };
            option.Tag = code;
            _langList.AddView(option);
        }

        var scroller = new ScrollView(ctx)
        {
            LayoutParameters = new LinearLayout.LayoutParams(-1, 0, 1f),
        };
        var wrap = new LinearLayout(ctx) { Orientation = Orientation.Vertical };
        wrap.AddView(Skin.Body(ctx, Loc.T("选择界面语言")));
        scroller.AddView(wrap);
        var outer2 = new LinearLayout(ctx) { Orientation = Orientation.Vertical };
        outer2.AddView(scroller, new LinearLayout.LayoutParams(-1, 0, 1f));
        var langHost = new LinearLayout(ctx) { Orientation = Orientation.Vertical };
        langHost.AddView(_langList);
        outer2.AddView(langHost, new LinearLayout.LayoutParams(-1, ViewGroup.LayoutParams.WrapContent));
        return outer2;
    }

    private void RefreshLangSelection()
    {
        for (var i = 0; i < _langList.ChildCount; i++)
        {
            if (_langList.GetChildAt(i) is not TextView option || option.Tag?.ToString() is not string code)
                continue;
            var selected = code == _settings.Current.Language;
            option.SetTextColor(selected ? Skin.Accent : Skin.Text);
            option.SetBackgroundColor(selected ? Skin.AccentSoft : Skin.Panel);
        }
    }

    // ---------------------------------------------------------- 步骤 1：条款

    private View BuildTermsPanel(Context ctx)
    {
        var wrap = new LinearLayout(ctx) { Orientation = Orientation.Vertical };
        var scroll = new ScrollView(ctx)
        {
            LayoutParameters = new LinearLayout.LayoutParams(-1, 0, 1f),
        };
        var body = new LinearLayout(ctx) { Orientation = Orientation.Vertical };
        body.SetPadding(0, Skin.Dp(ctx, 12), 0, 0);
        scroll.AddView(body);

        body.AddView(Skin.Body(ctx, Loc.T("要点速览"), Skin.Text));
        body.AddView(Skin.Gap(ctx, 6));

        string[] bullets =
        {
            "· 本软件是免费、开源的第三方工具,与 Mojang Studios、Microsoft 无隶属关系,也未获其授权或背书。",
            "· 不含统计、埋点与广告;设置、账户令牌、日志、实例与存档只保存在本机,不提供云同步。",
            "· 游戏文件从官方源与公开镜像下载;本软件不内置、不分发、不修改游戏本体。",
            "· 安装实例、导入整合包、还原备份都会写入磁盘;重要数据请先自行备份,操作前请确认目标目录。",
            "· 自动下载的 Java 运行时来自 Eclipse Adoptium(Temurin),其在你的数据目录内独立运行,适用其自身许可。",
            "· 更新只替换程序文件;更新包来自本项目 GitHub 发布页并校验 SHA-256,校验不通过不会安装。",
            "· 安装包内含以 GPL-3.0 发布的第三方联机程序 Campfire,版权归原作者,本软件按原样分发。",
            "· 软件按「现状」提供,不对存档损坏、账户异常或间接损失承担赔偿;请在重要操作前备份。",
        };
        for (var i = 0; i < bullets.Length; i++)
        {
            var line = Skin.Caption(ctx, Loc.T(bullets[i]), Skin.Muted);
            line.SetPadding(0, 0, 0, Skin.Dp(ctx, 7));
            _bullets[i] = line;
            body.AddView(line);
        }

        body.AddView(Skin.Gap(ctx, 4));
        body.AddView(Skin.Caption(ctx,
            $"{Loc.T("条款版本")} {TermsVersion} · {Loc.T("使用本软件即表示你已阅读并接受以下全部条款。")}"));

        _termsCheck = new CheckBox(ctx) { Text = Loc.T("我已阅读并同意以上条款"), TextSize = 14 };
        _termsCheck.SetTextColor(Skin.Text);
        _termsCheck.CheckedChange += (_, _) => RefreshGate();
        wrap.AddView(scroll);
        wrap.AddView(_termsCheck);
        return wrap;
    }

    // ---------------------------------------------------------- 步骤 2：迁移

    private View BuildMigratePanel(Context ctx, out TextView hint, out LinearLayout list)
    {
        var wrap = new LinearLayout(ctx) { Orientation = Orientation.Vertical };
        hint = Skin.Caption(ctx, Loc.T("未检测到旧启动器数据,可以跳过这一步。"));
        hint.SetPadding(0, Skin.Dp(ctx, 12), 0, Skin.Dp(ctx, 10));
        list = new LinearLayout(ctx) { Orientation = Orientation.Vertical };
        wrap.AddView(hint);
        wrap.AddView(list);
        return wrap;
    }

    private void ScanMigration(Context ctx, TextView hint, LinearLayout list)
    {
        try
        {
            var sources = MigrationDetector.ScanAll();
            list.RemoveAllViews();
            if (sources.Count == 0)
            {
                hint.Text = Loc.T("未检测到旧启动器数据,可以跳过这一步。");
                return;
            }
            hint.Text = string.Format(Loc.T("检测到 {0} 个旧启动器数据,选择要导入的来源:"), sources.Count);
            foreach (var source in sources)
            {
                var card = Skin.Card(ctx);
                card.AddView(Skin.Body(ctx, source.DisplayName, Skin.Text));
                var parts = new List<string>();
                if (source.AccountCount > 0) parts.Add($"{Loc.T("账户")} {source.AccountCount}");
                if (source.InstanceCount > 0) parts.Add($"{Loc.T("实例")} {source.InstanceCount}");
                if (source.GameVersionCount > 0) parts.Add($"{Loc.T("版本")} {source.GameVersionCount}");
                card.AddView(Skin.Caption(ctx,
                    parts.Count > 0 ? string.Join(" · ", parts) : Loc.T("数据目录已识别")));

                var import = Skin.Secondary(ctx, Loc.T("导入账户"));
                import.Click += (_, _) =>
                {
                    try
                    {
                        var runner = MigrationRunnerRegistry.Get(source.Kind);
                        var result = runner.Import(source);
                        import.Enabled = false;
                        import.Text = result.Success && result.AccountsImported > 0
                            ? string.Format(Loc.T("已导入 {0}"), result.AccountsImported)
                            : Loc.T("无新账户");
                        hint.Text = result.Message;
                    }
                    catch (Exception ex)
                    {
                        AppLog.Error("Onboarding.Migration", ex);
                        hint.Text = Loc.T("导入失败,可以跳过这一步。");
                    }
                };
                var lp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent);
                lp.TopMargin = Skin.Dp(ctx, 8);
                card.AddView(import, lp);
                list.AddView(card);
            }
        }
        catch (Exception ex)
        {
            AppLog.Error("Onboarding.Migration", ex);
            hint.Text = Loc.T("迁移检测出错,可以跳过这一步。");
        }
    }

    // ---------------------------------------------------------- 步骤 3：账户

    private View BuildAccountPanel(Context ctx, out TextView hint)
    {
        var wrap = new LinearLayout(ctx) { Orientation = Orientation.Vertical };
        wrap.SetPadding(0, Skin.Dp(ctx, 12), 0, 0);
        wrap.AddView(Skin.Body(ctx, Loc.T("登录账户")));
        wrap.AddView(Skin.Gap(ctx, 6));
        wrap.AddView(Skin.Caption(ctx, Loc.T("登录正版账号，或创建离线账号；两种账户都可随时切换。"), Skin.Muted));
        wrap.AddView(Skin.Gap(ctx, 10));
        wrap.AddView(Skin.Caption(ctx, Loc.T("还没有账户:登录正版或创建离线账户后才能继续。"), Skin.Muted));
        hint = Skin.Caption(ctx, Loc.T("安卓预览版暂无登录界面,账户可在功能中心搜索 acct 稍后添加。"), Skin.Accent);
        hint.SetPadding(0, Skin.Dp(ctx, 10), 0, 0);
        wrap.AddView(hint);
        return wrap;
    }

    // ---------------------------------------------------------- 步骤 4：主题

    private View BuildThemePanel(Context ctx, out TextView status)
    {
        var wrap = new LinearLayout(ctx) { Orientation = Orientation.Vertical };
        wrap.SetPadding(0, Skin.Dp(ctx, 12), 0, 0);
        wrap.AddView(Skin.Body(ctx, Loc.T("外观主题")));
        wrap.AddView(Skin.Gap(ctx, 6));
        status = Skin.Body(ctx, Loc.T("当前：深色"), Skin.Accent);
        wrap.AddView(status);
        wrap.AddView(Skin.Gap(ctx, 6));
        wrap.AddView(Skin.Caption(ctx, Loc.T("安卓预览版目前固定深色主题。"), Skin.Muted));
        return wrap;
    }

    // ---------------------------------------------------------- 完成页

    private View BuildDonePanel(Context ctx)
    {
        var wrap = new LinearLayout(ctx) { Orientation = Orientation.Vertical };
        wrap.SetGravity(GravityFlags.Center);
        wrap.AddView(Skin.Title(ctx, Loc.T("设置完成，可以开始游戏了"), 20));
        wrap.AddView(Skin.Gap(ctx, 8));
        wrap.AddView(Skin.Caption(ctx, Loc.T("语言、条款、账户与主题都已配置完成。"), Skin.Muted));
        return wrap;
    }

    // ---------------------------------------------------------- 步骤流转

    private void OnNext(object sender, EventArgs e)
    {
        if (!_next.Enabled)
            return;
        if (_step == 1)
        {
            // 与桌面一致：通过条款步时同时记录条款版本，避免之后再问一次。
            _settings.Update(c =>
            {
                c.TermsAccepted = true;
                c.TermsVersion = TermsVersion;
            });
        }

        if (_step >= ThemeStep)
        {
            OnFinish(sender, e);
            return;
        }

        _reached = Math.Max(_reached, _step + 1);
        ShowStep(_step + 1);
    }

    private void OnSkip(object sender, EventArgs e)
    {
        // 跳过引导：若已走过条款步（Next 门槛），条款视同已接受。
        _settings.Update(c =>
        {
            c.OnboardingCompleted = true;
            if (_step > 1)
            {
                c.TermsAccepted = true;
                c.TermsVersion = TermsVersion;
            }
        });
        AppLog.Info("Onboarding", "用户跳过引导");
        Finish();
    }

    private void OnFinish(object sender, EventArgs e)
    {
        _settings.Update(c => c.OnboardingCompleted = true);
        AppLog.Info("Onboarding", "五步初始化完成,进入主界面");
        Finish();
    }

    private void Finish() => _completed();

    private void ShowStep(int step)
    {
        _step = step;
        for (var i = 0; i <= StepCount; i++)
            _panels[i].Visibility = i == step ? ViewStates.Visible : ViewStates.Gone;

        _back.Visibility = step is 0 or StepCount ? ViewStates.Gone : ViewStates.Visible;
        var isLast = step >= ThemeStep;
        _next.Visibility = isLast ? ViewStates.Gone : ViewStates.Visible;
        _start.Visibility = isLast ? ViewStates.Visible : ViewStates.Gone;
        _skip.Visibility = step is 2 or 4 ? ViewStates.Visible : ViewStates.Gone;

        if (step == 0)
            RefreshLangSelection();

        RefreshProgress();
        RefreshGate();
    }

    private void RefreshProgress()
    {
        for (var i = 0; i < StepCount; i++)
        {
            var done = i < _reached;
            var current = i == _step;
            var dot = _dots[i];
            dot.Text = done ? "✓" : (i + 1).ToString();
            dot.SetTextColor(done ? Skin.Bg : current ? Skin.Accent : Skin.Dim);
            dot.SetBackgroundDrawable(CreateDotDrawable(done, current));
            _labels[i].SetTextColor(done || current ? Skin.Text : Skin.Dim);
        }

        _progress.Text = $"{Loc.T("已完成")} {_reached}/{StepCount}";
    }

    private static Drawable CreateDotDrawable(bool done, bool current)
    {
        var drawable = new GradientDrawable();
        drawable.SetShape(ShapeType.Rectangle);
        if (done)
        {
            drawable.SetColor(Skin.Accent);
        }
        else
        {
            drawable.SetColor(Color.Transparent);
            drawable.SetStroke(2, current ? Skin.Accent : Skin.Line);
        }
        return drawable;
    }

    /// <summary>与桌面一致的每步门槛：条款必须勾选；账户步在安卓上不设门槛（预览版暂无登录界面）。</summary>
    private void RefreshGate()
    {
        var ok = _step switch
        {
            1 => _termsCheck.Checked,
            _ => true,
        };
        _next.Enabled = ok;
        _next.Alpha = ok ? 1f : 0.45f;
        _accountHint.Visibility = _step == 3 ? ViewStates.Visible : ViewStates.Gone;
    }
}
