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
using SL.App.Dialogs;
using SL.App.Infrastructure;
using SL.App.Localization;
using SL.App.Notify;
using SL.Core.Capabilities;
using SL.Core.Logging;

namespace SL.App.Capabilities;

/// <summary>
/// 界面层能力入口：命令面板、功能中心、快捷键都通过这里调用能力。
/// 负责危险动作确认、结果提示与撤销登记，业务逻辑仍在 SL.Core。
/// </summary>
public static class CapabilityBridge
{
    private static bool _ready;

    /// <summary>确保注册表已加载（幂等）。</summary>
    public static CapabilityRegistry Registry
    {
        get
        {
            var registry = CapabilityBootstrap.EnsureLoaded();
            if (!_ready)
            {
                _ready = true;
                AppLog.Info("CapabilityBridge",
                    $"能力已就绪：执行器 {registry.ExecutorCount} / 能力 {registry.All.Count} / 功能点 {registry.VariantTotal()}");
            }

            return registry;
        }
    }

    /// <summary>调用管线。</summary>
    public static DispatchPipeline Pipeline => DispatchPipeline.Shared;

    /// <summary>按关键字搜索能力（id / 名称 / 描述 / 分组）。</summary>
    public static IReadOnlyList<CapabilityDescriptor> Search(string keyword, int limit = 200)
    {
        var all = Registry.All;
        if (string.IsNullOrWhiteSpace(keyword))
            return all.Take(limit).ToList();

        var text = keyword.Trim();
        return all
            .Where(d => d.Id.Contains(text, StringComparison.OrdinalIgnoreCase)
                        || d.Name.Contains(text, StringComparison.OrdinalIgnoreCase)
                        || d.Description.Contains(text, StringComparison.OrdinalIgnoreCase)
                        || d.Group.Contains(text, StringComparison.OrdinalIgnoreCase)
                        || Loc.T(d.Name).Contains(text, StringComparison.OrdinalIgnoreCase)
                        || Loc.T(d.Description).Contains(text, StringComparison.OrdinalIgnoreCase))
            .Take(limit)
            .ToList();
    }

    /// <summary>
    /// 带确认地执行一个能力：危险级别高的先弹确认，结果通过通知反馈。
    /// </summary>
    public static async Task<CapabilityResult> RunAsync(
        CapabilityDescriptor descriptor,
        IReadOnlyDictionary<string, string>? args = null,
        bool dryRun = false)
    {
        if (descriptor.Risk == CapabilityRisk.Destructive)
        {
            var ok = await AppServices.Dialogs.ConfirmAsync(
                Loc.T("确认执行"),
                Loc.T(descriptor.Name) + "\n\n" + Loc.T(descriptor.Description),
                MsgMark.Warning).ConfigureAwait(true);

            if (!ok)
                return CapabilityResult.Fail("USER_CANCELLED", Loc.T("已取消"));
        }
        else if (descriptor.Risk == CapabilityRisk.Confirm)
        {
            var ok = await AppServices.Dialogs.ConfirmAsync(
                Loc.T(descriptor.Name),
                Loc.T(descriptor.Description),
                MsgMark.Question).ConfigureAwait(true);

            if (!ok)
                return CapabilityResult.Fail("USER_CANCELLED", Loc.T("已取消"));
        }

        var startedAt = DateTimeOffset.Now;
        var stopwatch = System.Diagnostics.Stopwatch.StartNew();
        var result = await Pipeline.InvokeAsync(descriptor.Id, args, dryRun).ConfigureAwait(true);
        stopwatch.Stop();

        RecordHistory(descriptor, result, dryRun, startedAt, (int)stopwatch.ElapsedMilliseconds);

        if (result.Ok && !dryRun)
            RememberRecent(descriptor.Id);

        if (result.Ok)
            AppServices.Notify.Publish(NotifyKind.Success, result.Message);
        else
            AppServices.Notify.Publish(NotifyKind.Warning, result.Message);

        return result;
    }

    /// <summary>「最近执行」最多保留的条数。</summary>
    public const int MaxRecent = 12;

    /// <summary>把执行成功的能力记进「最近执行」（新的在前，重复的提到最前）。</summary>
    private static void RememberRecent(string abilityId)
    {
        try
        {
            var settings = AppServices.Settings;
            if (settings is null)
                return;

            settings.Update(c =>
            {
                c.RecentAbilities.RemoveAll(id => string.Equals(id, abilityId, StringComparison.OrdinalIgnoreCase));
                c.RecentAbilities.Insert(0, abilityId);

                while (c.RecentAbilities.Count > MaxRecent)
                    c.RecentAbilities.RemoveAt(c.RecentAbilities.Count - 1);
            });
        }
        catch (Exception ex)
        {
            AppLog.Warn("CapabilityBridge", "记录最近执行失败:" + ex.Message);
        }
    }

    /// <summary>把这次执行写进「执行历史」，失败也不影响能力本身的结果。</summary>
    private static void RecordHistory(
        CapabilityDescriptor descriptor,
        CapabilityResult result,
        bool dryRun,
        DateTimeOffset at,
        int durationMs)
    {
        try
        {
            CapabilityHistory.Append(new CapabilityRunRecord
            {
                AbilityId = descriptor.Id,
                Name = descriptor.Name,
                Group = descriptor.Group,
                Ok = result.Ok,
                DryRun = dryRun,
                Code = result.Code ?? "",
                Message = result.Message ?? "",
                At = at,
                DurationMs = Math.Max(0, durationMs),
            });
        }
        catch (Exception ex)
        {
            AppLog.Warn("CapabilityBridge", "记录执行历史失败:" + ex.Message);
        }
    }

    /// <summary>按记录顺序返回「最近执行」里仍然存在的能力（已被移除的 id 会被跳过）。</summary>
    public static IReadOnlyList<CapabilityDescriptor> RecentAbilities()
    {
        try
        {
            var ids = AppServices.Settings?.Current?.RecentAbilities;
            if (ids is null || ids.Count == 0)
                return [];

            var registry = Registry;
            var list = new List<CapabilityDescriptor>(ids.Count);

            foreach (var id in ids)
            {
                var descriptor = registry.Find(id);
                if (descriptor is not null && !list.Any(d => d.Id == descriptor.Id))
                    list.Add(descriptor);
            }

            return list;
        }
        catch (Exception ex)
        {
            AppLog.Warn("CapabilityBridge", "读取最近执行失败:" + ex.Message);
            return [];
        }
    }

    /// <summary>清空「最近执行」记录。</summary>
    public static void ClearRecent()
    {
        try
        {
            AppServices.Settings?.Update(c => c.RecentAbilities.Clear());
        }
        catch (Exception ex)
        {
            AppLog.Warn("CapabilityBridge", "清空最近执行失败:" + ex.Message);
        }
    }

    /// <summary>「收藏」最多保留的条数。</summary>
    public const int MaxFavorite = 50;

    /// <summary>这个能力是否已收藏。</summary>
    public static bool IsFavorite(string abilityId)
    {
        try
        {
            var ids = AppServices.Settings?.Current?.FavoriteAbilities;
            return ids is not null && ids.Any(id => string.Equals(id, abilityId, StringComparison.OrdinalIgnoreCase));
        }
        catch (Exception ex)
        {
            AppLog.Warn("CapabilityBridge", "读取收藏失败:" + ex.Message);
            return false;
        }
    }

    /// <summary>切换收藏状态，返回切换后是否已收藏。</summary>
    public static bool ToggleFavorite(string abilityId)
    {
        var nowFavorite = false;

        try
        {
            var settings = AppServices.Settings;
            if (settings is null)
                return false;

            settings.Update(c =>
            {
                var hit = c.FavoriteAbilities.FirstOrDefault(id => string.Equals(id, abilityId, StringComparison.OrdinalIgnoreCase));

                if (hit is not null)
                {
                    c.FavoriteAbilities.Remove(hit);
                    nowFavorite = false;
                    return;
                }

                c.FavoriteAbilities.Add(abilityId);
                nowFavorite = true;

                while (c.FavoriteAbilities.Count > MaxFavorite)
                    c.FavoriteAbilities.RemoveAt(c.FavoriteAbilities.Count - 1);
            });
        }
        catch (Exception ex)
        {
            AppLog.Warn("CapabilityBridge", "切换收藏失败:" + ex.Message);
        }

        return nowFavorite;
    }

    /// <summary>按收藏顺序返回仍然存在的能力（已被移除的 id 会被跳过）。</summary>
    public static IReadOnlyList<CapabilityDescriptor> FavoriteAbilities()
    {
        try
        {
            var ids = AppServices.Settings?.Current?.FavoriteAbilities;
            if (ids is null || ids.Count == 0)
                return [];

            var registry = Registry;
            var list = new List<CapabilityDescriptor>(ids.Count);

            foreach (var id in ids)
            {
                var descriptor = registry.Find(id);
                if (descriptor is not null && !list.Any(d => d.Id == descriptor.Id))
                    list.Add(descriptor);
            }

            return list;
        }
        catch (Exception ex)
        {
            AppLog.Warn("CapabilityBridge", "读取收藏失败:" + ex.Message);
            return [];
        }
    }

    /// <summary>清空收藏。</summary>
    public static void ClearFavorites()
    {
        try
        {
            AppServices.Settings?.Update(c => c.FavoriteAbilities.Clear());
        }
        catch (Exception ex)
        {
            AppLog.Warn("CapabilityBridge", "清空收藏失败:" + ex.Message);
        }
    }

    /// <summary>撤销最近一步可撤销操作。</summary>
    public static async Task UndoLastAsync()
    {
        var ok = await Pipeline.Undo.UndoLastAsync().ConfigureAwait(true);
        AppServices.Notify.Publish(
            ok ? NotifyKind.Success : NotifyKind.Info,
            ok ? Loc.T("已撤销") : Loc.T("没有可撤销的操作"));
    }

    /// <summary>汇总统计，供功能中心与关于页显示。</summary>
    public static (int Executors, int Abilities, int Features) Stats()
    {
        var registry = Registry;
        return (registry.ExecutorCount, registry.All.Count, registry.VariantTotal());
    }
}