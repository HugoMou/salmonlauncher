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
using System.Globalization;
using System.IO;
using System.Net;
using System.Text;
using System.Text.Json;
using SL.Core.Instances;
using SL.Core.Logging;

namespace SL.Core.Capabilities.Executors;

/// <summary>模组维护域执行器：更新检测（联网）与一键修复（本地）。</summary>
public sealed class ModMaintenanceCapabilities : IExecutor
{
    private static readonly HttpClient Client = CreateClient();

    private static HttpClient CreateClient()
    {
        var handler = new SocketsHttpHandler
        {
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate,
            ConnectTimeout = TimeSpan.FromSeconds(4),
        };

        var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(12) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("SalmonLauncher/0.3 (SalmonLauncher Mod Update Check)");
        return client;
    }

    /// <inheritdoc />
    public string Group => "mods";

    /// <inheritdoc />
    public IEnumerable<CapabilityDescriptor> Describe()
    {
        yield return new CapabilityDescriptor(
            "mod.updateCheck",
            Group,
            "检测模组更新",
            "联网比对模组仓库的版本号；网络不可达时返回 NET_OFFLINE 而不是抛异常。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id，留空使用最近使用的实例"),
                CapabilityParam.Choice("scope", new[] { "enabled", "all" }, "enabled", "检测范围"),
                CapabilityParam.Choice("detail", new[] { "summary", "full" }, "summary", "结果详细程度"),
                CapabilityParam.Bool("strictTimeout", false, "用更短的超时，快速放弃"),
            });

        yield return new CapabilityDescriptor(
            "mod.repair",
            Group,
            "修复模组问题",
            "每个模组只保留一个版本，停用依赖缺失的模组，并给出缺失依赖清单。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id，留空使用最近使用的实例"),
                CapabilityParam.Choice("strategy",
                    new[] { "keep-newest", "keep-oldest", "disable-duplicates" }, "keep-newest", "重复版本处理方式"),
                CapabilityParam.Bool("disableMissingDependents", true, "停用依赖缺失的模组，避免启动失败"),
                CapabilityParam.Bool("writeReport", true, "在实例目录留一份修复报告"),
            });
    }

    /// <inheritdoc />
    public Task<CapabilityResult> ExecuteAsync(CapabilityContext context)
    {
        return context.CapabilityId.ToLowerInvariant() switch
        {
            "mod.updatecheck" => UpdateCheckAsync(context),
            "mod.repair" => Task.FromResult(Repair(context)),
            _ => Task.FromResult(CapabilityResult.Fail("CAP_UNSUPPORTED", "未实现：" + context.CapabilityId)),
        };
    }

    // ------------------------------------------------------------ 更新检测

    private static async Task<CapabilityResult> UpdateCheckAsync(CapabilityContext context)
    {
        var modsDir = ModSupport.ModsDir(context, out var instanceId);
        if (modsDir.Length == 0)
            return CapabilityResult.Fail("MOD_NO_INSTANCE", "未找到可用实例，请先安装或指定 instanceId");

        var scope = context.Get("scope", "enabled").ToLowerInvariant();
        if (scope is not ("enabled" or "all"))
            return CapabilityResult.Fail("MOD_BAD_SCOPE", "scope 只能是 enabled 或 all");

        var detail = context.Get("detail", "summary").ToLowerInvariant();
        if (detail is not ("summary" or "full"))
            return CapabilityResult.Fail("MOD_BAD_DETAIL", "detail 只能是 summary 或 full");

        var includeDisabled = scope == "all";
        var budget = context.GetBool("strictTimeout", false) ? 40 : 60;

        var targets = new List<ModDescriptor>();
        foreach (var info in ModSupport.SafeListMods(instanceId))
        {
            if (!includeDisabled && !info.Enabled)
                continue;

            var meta = ModSupport.Describe(modsDir, info.FileName);
            if (meta is null || meta.ModId.Length == 0)
                continue;

            targets.Add(meta);
            if (targets.Count >= 12)
                break;
        }

        if (targets.Count == 0)
            return CapabilityResult.Success("没有可检测更新的模组");

        if (context.DryRun)
            return CapabilityResult.Planned("将联网检测 " + targets.Count.ToString(CultureInfo.InvariantCulture) + " 个模组");

        var updates = new List<string>();
        var checkedCount = 0;
        var failedCount = 0;

        using var linked = CancellationTokenSource.CreateLinkedTokenSource(context.Cancellation);
        linked.CancelAfter(TimeSpan.FromSeconds(budget));
        var token = linked.Token;

        try
        {
            foreach (var target in targets)
            {
                if (token.IsCancellationRequested)
                    break;

                var url = "https://api.modrinth.com/v2/project/" + Uri.EscapeDataString(target.ModId) + "/version";
                using var response = await Client.GetAsync(url, token).ConfigureAwait(false);
                if (!response.IsSuccessStatusCode)
                {
                    failedCount++;
                    continue;
                }

                await using var stream = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
                using var document = await JsonDocument.ParseAsync(stream, cancellationToken: token)
                    .ConfigureAwait(false);

                checkedCount++;
                var latest = LatestVersionOf(document.RootElement);
                if (latest.Length > 0 && !latest.Equals(target.Version, StringComparison.OrdinalIgnoreCase))
                    updates.Add(target.Name + " " + target.Version + " → " + latest);
            }
        }
        catch (OperationCanceledException)
        {
            // 超时或被调用方取消：网络不可达按离线处理，不向上抛
            if (context.Cancellation.IsCancellationRequested)
                return CapabilityResult.Fail("CAP_CANCELLED", "操作已取消");

            return CapabilityResult.Fail("NET_OFFLINE",
                "网络不可达，更新检测已中止（已查询 " + checkedCount.ToString(CultureInfo.InvariantCulture) + " 个）");
        }
        catch (Exception ex)
        {
            return CapabilityResult.Fail("NET_OFFLINE", "网络不可达，更新检测已中止：" + ex.Message);
        }

        if (updates.Count == 0)
        {
            var tail = failedCount > 0
                ? "；" + failedCount.ToString(CultureInfo.InvariantCulture) + " 个模组未在仓库中找到"
                : "";
            return CapabilityResult.Success(
                "已检测 " + checkedCount.ToString(CultureInfo.InvariantCulture) + " 个模组，未发现更新" + tail);
        }

        var listing = detail == "full"
            ? string.Join("；", updates)
            : ModSupport.Brief(updates, 5);

        return CapabilityResult.Success(
            "已检测 " + checkedCount.ToString(CultureInfo.InvariantCulture) + " 个模组，"
            + updates.Count.ToString(CultureInfo.InvariantCulture) + " 个可更新：" + listing);
    }

    /// <summary>取仓库返回的版本号（数组第一项即最新版）。</summary>
    private static string LatestVersionOf(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Array || root.GetArrayLength() == 0)
            return "";

        var first = root[0];
        if (first.ValueKind != JsonValueKind.Object)
            return "";
        if (!first.TryGetProperty("version_number", out var node) || node.ValueKind != JsonValueKind.String)
            return "";

        return node.GetString() ?? "";
    }

    // ------------------------------------------------------------ 修复

    private static CapabilityResult Repair(CapabilityContext context)
    {
        var modsDir = ModSupport.ModsDir(context, out var instanceId);
        if (modsDir.Length == 0)
            return CapabilityResult.Fail("MOD_NO_INSTANCE", "未找到可用实例，请先安装或指定 instanceId");

        var strategy = context.Get("strategy", "keep-newest").ToLowerInvariant();
        if (strategy is not ("keep-newest" or "keep-oldest" or "disable-duplicates"))
        {
            return CapabilityResult.Fail("MOD_BAD_STRATEGY",
                "strategy 只能是 keep-newest / keep-oldest / disable-duplicates");
        }

        var disableMissing = context.GetBool("disableMissingDependents", true);
        var writeReport = context.GetBool("writeReport", true);

        var metas = new List<(ModInfo Info, ModDescriptor Meta)>();
        foreach (var info in ModSupport.SafeListMods(instanceId))
        {
            var meta = ModSupport.Describe(modsDir, info.FileName);
            if (meta is null || meta.ModId.Length == 0)
                continue;
            metas.Add((info, meta));
        }

        // 重复版本：只在已启用的模组之间处理，停用的文件不影响启动
        var merged = new Dictionary<string, List<(ModInfo Info, ModDescriptor Meta)>>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in metas)
        {
            if (!entry.Info.Enabled)
                continue;

            if (!merged.TryGetValue(entry.Meta.ModId, out var bucket))
            {
                bucket = new List<(ModInfo Info, ModDescriptor Meta)>();
                merged[entry.Meta.ModId] = bucket;
            }

            bucket.Add(entry);
        }

        var duplicatePlans = new List<(string ModId, ModInfo Keep, List<ModInfo> Drop)>();
        foreach (var group in merged)
        {
            if (group.Value.Count <= 1)
                continue;

            var ordered = strategy == "keep-oldest"
                ? group.Value.OrderBy(e => e.Info.ModifiedAt).ToList()
                : group.Value.OrderByDescending(e => e.Info.ModifiedAt).ToList();

            var keep = ordered[0].Info;
            var drop = ordered.Skip(1).Select(e => e.Info).ToList();
            duplicatePlans.Add((group.Key, keep, drop));
        }

        IReadOnlyList<ModIssue> issues;
        try
        {
            issues = ModDependencyChecker.Check(modsDir);
        }
        catch (Exception ex)
        {
            return CapabilityResult.Fail("MOD_REPAIR_CHECK_FAILED", "依赖检查失败：" + ex.Message);
        }

        var missing = issues.Where(i => i.Level == ModIssueLevel.Error).ToList();
        var brokenIds = new HashSet<string>(missing.Select(i => i.ModId), StringComparer.OrdinalIgnoreCase);
        var toDisable = new List<ModInfo>();
        if (disableMissing)
        {
            foreach (var entry in metas)
            {
                if (entry.Info.Enabled && brokenIds.Contains(entry.Meta.ModId))
                    toDisable.Add(entry.Info);
            }
        }

        var duplicateExtras = duplicatePlans.Sum(p => p.Drop.Count);
        if (duplicateExtras == 0 && missing.Count == 0 && toDisable.Count == 0)
            return CapabilityResult.Success("模组状态正常，无需修复");

        if (context.DryRun)
        {
            return CapabilityResult.Planned("将处理 " + duplicatePlans.Count.ToString(CultureInfo.InvariantCulture)
                + " 组重复版本（" + strategy + "），停用 "
                + toDisable.Count.ToString(CultureInfo.InvariantCulture) + " 个依赖缺失的模组，并报告 "
                + missing.Count.ToString(CultureInfo.InvariantCulture) + " 个缺失依赖");
        }

        var changed = new List<string>();
        var log = new List<string>();
        var moved = 0;
        var disabled = 0;

        try
        {
            foreach (var plan in duplicatePlans)
            {
                foreach (var drop in plan.Drop)
                {
                    if (context.Cancellation.IsCancellationRequested)
                        return CapabilityResult.Fail("CAP_CANCELLED", "操作已取消");

                    var path = Path.Combine(modsDir, drop.FileName);
                    if (!File.Exists(path))
                        continue;

                    if (strategy == "disable-duplicates")
                    {
                        if (InstanceRegistry.ToggleMod(instanceId, drop.FileName))
                            continue;
                        changed.Add(path + ".disabled");
                        log.Add("停用重复版本 " + plan.ModId + "：" + drop.FileName);
                        disabled++;
                    }
                    else
                    {
                        var trash = ModSupport.TrashDirOf(instanceId);
                        Directory.CreateDirectory(trash);
                        var target = ModSupport.UniqueTarget(trash, ModSupport.TrashNameFor(drop.FileName));
                        File.Move(path, target);
                        changed.Add(target);
                        log.Add("移入回收站 " + plan.ModId + "：" + drop.FileName);
                        moved++;
                    }
                }

                log.Add("保留 " + plan.ModId + "：" + plan.Keep.FileName);
            }

            foreach (var info in toDisable)
            {
                if (context.Cancellation.IsCancellationRequested)
                    return CapabilityResult.Fail("CAP_CANCELLED", "操作已取消");

                var file = ModSupport.ResolveFile(modsDir, info.FileName);
                if (file is null || file.EndsWith(".disabled", StringComparison.OrdinalIgnoreCase))
                    continue;

                if (!InstanceRegistry.ToggleMod(instanceId, file))
                {
                    changed.Add(Path.Combine(modsDir, file + ".disabled"));
                    log.Add("停用依赖缺失的模组：" + file);
                    disabled++;
                }
            }
        }
        catch (Exception ex)
        {
            return CapabilityResult.Fail("MOD_REPAIR_FAILED", "修复失败：" + ex.Message);
        }

        var reportPath = "";
        if (writeReport)
        {
            try
            {
                reportPath = Path.Combine(InstanceRegistry.InstanceDirOf(instanceId), "mods-repair-report.txt");
                File.WriteAllText(reportPath, BuildReport(instanceId, strategy, log, missing), new UTF8Encoding(false));
                changed.Add(reportPath);
            }
            catch (Exception ex)
            {
                AppLog.Warn("ModCaps", "写修复报告失败：" + ex.Message);
                reportPath = "";
            }
        }

        var message = "已修复：" + duplicatePlans.Count.ToString(CultureInfo.InvariantCulture) + " 组重复（移出 "
                      + moved.ToString(CultureInfo.InvariantCulture) + " 个，停用 "
                      + disabled.ToString(CultureInfo.InvariantCulture) + " 个）";

        if (missing.Count > 0)
        {
            var hints = missing.Select(i => i.Message).Take(3).ToList();
            message += "；仍有 " + missing.Count.ToString(CultureInfo.InvariantCulture)
                       + " 个缺失依赖待补齐：" + ModSupport.Brief(hints, 3);
        }

        if (reportPath.Length > 0)
            message += "；报告 " + Path.GetFileName(reportPath);

        return CapabilityResult.Success(message, changed);
    }

    private static string BuildReport(
        string instanceId, string strategy, IReadOnlyList<string> log, IReadOnlyList<ModIssue> missing)
    {
        var builder = new StringBuilder();
        builder.AppendLine("SalmonLauncher 模组修复报告");
        builder.AppendLine("实例：" + instanceId);
        builder.AppendLine("时间：" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture));
        builder.AppendLine("重复版本策略：" + strategy);
        builder.AppendLine("处理记录：");

        if (log.Count == 0)
            builder.AppendLine("- 无");
        else
        {
            foreach (var line in log)
                builder.AppendLine("- " + line);
        }

        builder.AppendLine("缺失依赖：");
        if (missing.Count == 0)
            builder.AppendLine("- 无");
        else
        {
            foreach (var issue in missing)
                builder.AppendLine("- " + issue.Message);
        }

        return builder.ToString();
    }
}
