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
using Microsoft.UI.Xaml;
using SL.App.Infrastructure;
using SL.App.Localization;
using SL.App.Themes;

namespace SL.App;

public partial class App : Application
{
    public static MainWindow Window { get; private set; } = null!;

    public App()
    {
        InitializeComponent();
        UnhandledException += (_, e) =>
        {
            Core.Logging.AppLog.Error("Crash", e.Exception);
            Core.Logging.AppLog.Error("Crash", $"XamlUnhandled Message={e.Message} Handled={e.Handled}");

            // An async void handler that throws must not take the whole process down: log it,
            // tell the user what happened, and keep the window alive.
            var canRecover = e.Exception is not OutOfMemoryException
                             && e.Exception is not StackOverflowException;
            if (canRecover)
            {
                e.Handled = true;
                TryReportToUser(e.Exception);
            }
        };
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            Core.Logging.AppLog.Error("Crash", e.ExceptionObject as Exception
                ?? new Exception(e.ExceptionObject.ToString()));
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            Core.Logging.AppLog.Error("Crash", e.Exception);
            e.SetObserved();
        };
    }

    /// <summary>Surface a recovered exception instead of letting the app vanish without explanation.</summary>
    private static void TryReportToUser(Exception ex)
    {
        try
        {
            var text = Localization.Loc.T("出现未处理的错误，已记录到日志：")
                       + ex.GetType().Name + ": " + ex.Message;

            // Marshal to the UI thread; the crash may have happened on a background context.
            var window = Window;
            if (window is not null)
            {
                window.DispatcherQueue.TryEnqueue(() =>
                {
                    try
                    {
                        Infrastructure.AppServices.Notify.Publish(Notify.NotifyKind.Error, text);
                    }
                    catch
                    {
                        // Never let reporting throw.
                    }
                });
            }
        }
        catch
        {
            // Reporting must never throw from inside the crash handler.
        }
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        try
        {
            Startup();
        }
        catch (Exception ex)
        {
            Core.Logging.AppLog.Error("Boot", ex);
            throw;
        }
    }

    private void Startup()
    {
        // If the previous "clear all data" left behind files that were in use and could not be deleted, delete them first, then continue with normal initialization
        Core.Boot.DataReset.RunPending();

        Core.Boot.Runtime.EnsureBaseDirectories();
        Core.Logging.AppLog.Initialize();
        Core.Logging.AppLog.Info("Boot", "1 目录与日志就绪");

        AppServices.Initialize();
        Core.Logging.AppLog.Info("Boot", "2 服务组合根就绪");

        var cfg = AppServices.Settings.Current;
        Loc.Initialize(cfg.Language);
        if (!string.IsNullOrEmpty(cfg.AccentColor) && !cfg.AccentColor.Equals("#FA8072", StringComparison.OrdinalIgnoreCase))
            ThemeManager.SelectAccent(cfg, cfg.AccentColor);
        ThemeManager.Apply(cfg.Theme);
        Core.Logging.AppLog.Info("Boot", "3 主题已应用");

        Window = new MainWindow();
        Core.Logging.AppLog.Info("Boot", "4 主窗口已构造");

        Window.Activate();
        Core.Logging.AppLog.Info("Boot", "5 窗口已激活");
    }
}
