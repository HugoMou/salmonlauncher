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
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using SL.Core.Account;
using SL.Core.Logging;

namespace SL.Core.Capabilities.Executors;

/// <summary>
/// 账户域执行器：列出、切换、添加离线、删除、刷新令牌、脱敏导出与可用性校验。
/// 令牌只在本机存储里流转：消息、日志与导出文件一律不出现真实令牌，只保留名字与 UUID 前缀。
/// </summary>
public sealed class AccountCapabilities : IExecutor
{
    /// <summary>网络类失败的统一返回码，界面据此提示“离线”。</summary>
    private const string NetOffline = "NET_OFFLINE";

    /// <summary>UUID 截断后的省略号。</summary>
    private const string Ellipsis = "…";

    /// <summary>导出用的 JSON 选项：缩进 + 中文不转义，便于用户直接查看。</summary>
    private static readonly JsonSerializerOptions ExportJson = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <inheritdoc />
    public string Group => "accounts";

    /// <inheritdoc />
    public IEnumerable<CapabilityDescriptor> Describe()
    {
        yield return new CapabilityDescriptor(
            "acct.list",
            Group,
            "列出账户",
            "列出本机保存的全部账户与当前使用项（不显示任何令牌）。",
            CapabilityRisk.Safe,
            Array.Empty<CapabilityParam>());

        yield return new CapabilityDescriptor(
            "acct.select",
            Group,
            "切换账户",
            "把指定账户设为当前账户。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("name", true, "账户名（或账户 id）"),
            });

        yield return new CapabilityDescriptor(
            "acct.addOffline",
            Group,
            "添加离线账户",
            "新增一个离线账户并设为当前账户；同名已存在时直接切换。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("name", true, "离线玩家名"),
            });

        yield return new CapabilityDescriptor(
            "acct.remove",
            Group,
            "删除账户",
            "删除账户；backup 为真时先写一份脱敏记录（不含令牌）。",
            CapabilityRisk.Destructive,
            new[]
            {
                CapabilityParam.Text("name", true, "账户名（或账户 id）"),
                CapabilityParam.Bool("backup", true, "删除前写脱敏备份"),
            });

        yield return new CapabilityDescriptor(
            "acct.refreshToken",
            Group,
            "刷新令牌",
            "为当前正版账户续签登录令牌；网络不可用返回 NET_OFFLINE。",
            CapabilityRisk.Confirm,
            Array.Empty<CapabilityParam>());

        yield return new CapabilityDescriptor(
            "acct.export",
            Group,
            "导出账户清单（脱敏）",
            "把账户清单导出到 accounts\\exports，只含名字与 UUID 前缀。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Choice("format", new[] { "json", "txt" }, "json", "导出格式"),
            });

        yield return new CapabilityDescriptor(
            "acct.validate",
            Group,
            "校验账户可用性",
            "检查每个账户的会话、UUID 与令牌有效期，给出可用数量。",
            CapabilityRisk.Safe,
            Array.Empty<CapabilityParam>());
    }

    /// <inheritdoc />
    public Task<CapabilityResult> ExecuteAsync(CapabilityContext context)
    {
        return context.CapabilityId.ToLowerInvariant() switch
        {
            "acct.list" => Task.FromResult(List(context)),
            "acct.select" => Task.FromResult(Select(context)),
            "acct.addoffline" => Task.FromResult(AddOffline(context)),
            "acct.remove" => Task.FromResult(Remove(context)),
            "acct.refreshtoken" => RefreshTokenAsync(context),
            "acct.export" => Task.FromResult(Export(context)),
            "acct.validate" => Task.FromResult(Validate(context)),
            _ => Task.FromResult(CapabilityResult.Fail("CAP_UNSUPPORTED", "未实现：" + context.CapabilityId)),
        };
    }

    // ------------------------------------------------------------ 执行体

    /// <summary>列出账户：名字 + 类型 + 脱敏 id + 当前标记。</summary>
    private static CapabilityResult List(CapabilityContext context)
    {
        try
        {
            var repo = AccountStore.Load();

            if (context.DryRun)
                return CapabilityResult.Planned($"将列出 {repo.Accounts.Count} 个账户");

            if (repo.Accounts.Count == 0)
                return CapabilityResult.Success("还没有保存任何账户；可用 acct.addOffline 添加离线账户，或在登录页登录微软账户。");

            var active = repo.Accounts.FirstOrDefault(a => a.Id == repo.ActiveId);
            var lines = new List<string>
            {
                $"共 {repo.Accounts.Count} 个账户，当前使用：{(active is null ? "未选择" : active.Name)}",
            };

            for (var i = 0; i < repo.Accounts.Count; i++)
            {
                var account = repo.Accounts[i];
                var mark = account.Id == repo.ActiveId ? " · 当前使用" : "";
                lines.Add($"{i + 1}. {account.Name}（{KindText(account.Kind)}，{MaskId(account.Id)}）{mark}");
            }

            return CapabilityResult.Success(string.Join("\n", lines));
        }
        catch (Exception ex)
        {
            return CapabilityResult.Fail("ACCT_LIST_FAILED", "读取账户失败：" + ex.Message);
        }
    }

    /// <summary>切换当前账户。</summary>
    private static CapabilityResult Select(CapabilityContext context)
    {
        try
        {
            var name = context.Get("name").Trim();
            if (name.Length == 0)
                return CapabilityResult.Fail("ACCT_NO_NAME", "缺少账户名");

            var repo = AccountStore.Load();
            var target = Find(repo, name);

            // 演练只校验参数形式，不因账户当前不存在而失败
            if (context.DryRun)
            {
                return CapabilityResult.Planned(target is null
                    ? $"将切换到账户 {name}（当前不存在，执行时会返回 ACCT_NOT_FOUND）"
                    : "将切换到账户 " + target.Name);
            }

            if (target is null)
                return CapabilityResult.Fail("ACCT_NOT_FOUND", "找不到账户：" + name);

            AccountStore.SetActive(target.Id);
            return CapabilityResult.Success("已切换到账户 " + target.Name,
                new[] { AccountStore.RepositoryPath() });
        }
        catch (Exception ex)
        {
            return CapabilityResult.Fail("ACCT_SELECT_FAILED", "切换账户失败：" + ex.Message);
        }
    }

    /// <summary>添加（或切换到已存在的）离线账户。</summary>
    private static CapabilityResult AddOffline(CapabilityContext context)
    {
        try
        {
            var name = context.Get("name").Trim();
            if (name.Length == 0)
                return CapabilityResult.Fail("ACCT_NO_NAME", "缺少离线玩家名");

            var problem = NameProblem(name);
            if (problem is not null)
                return CapabilityResult.Fail("ACCT_BAD_NAME", problem);

            var repo = AccountStore.Load();
            var existing = repo.Accounts.FirstOrDefault(a =>
                a.Id.Equals("offline:" + name, StringComparison.OrdinalIgnoreCase));

            if (context.DryRun)
            {
                return CapabilityResult.Planned(existing is null
                    ? "将添加离线账户 " + name
                    : "将切换到已存在的离线账户 " + existing.Name);
            }

            var entry = AccountStore.AddOffline(name);
            var message = existing is null
                ? "已添加离线账户 " + entry.Name
                : "已切换到已存在的离线账户 " + entry.Name;
            return CapabilityResult.Success(message, new[] { AccountStore.RepositoryPath() });
        }
        catch (Exception ex)
        {
            return CapabilityResult.Fail("ACCT_ADD_FAILED", "添加离线账户失败：" + ex.Message);
        }
    }

    /// <summary>删除账户；backup 为真时先落一份脱敏记录。</summary>
    private static CapabilityResult Remove(CapabilityContext context)
    {
        try
        {
            var name = context.Get("name").Trim();
            if (name.Length == 0)
                return CapabilityResult.Fail("ACCT_NO_NAME", "缺少账户名");

            var backup = context.GetBool("backup", true);
            var repo = AccountStore.Load();
            var target = Find(repo, name);

            // 演练只校验参数形式，不因账户当前不存在而失败
            if (context.DryRun)
            {
                var shown = target is null ? name : target.Name;
                var note = target is null ? "（当前不存在，执行时会返回 ACCT_NOT_FOUND）" : "";
                return CapabilityResult.Planned(backup
                    ? $"将删除账户 {shown}，并先写一份脱敏记录{note}"
                    : $"将删除账户 {shown}（不写备份）{note}");
            }

            if (target is null)
                return CapabilityResult.Fail("ACCT_NOT_FOUND", "找不到账户：" + name);

            var changed = new List<string>();
            if (backup)
            {
                var file = WriteRedactedBackup(repo, target);
                changed.Add(file);
            }

            AccountStore.Remove(target.Id);
            changed.Add(AccountStore.RepositoryPath());
            AppLog.Warn("Capabilities", "已删除账户 " + MaskId(target.Id));

            var tail = backup ? "，脱敏记录：" + Path.GetFileName(changed[0]) : "";
            return CapabilityResult.Success("已删除账户 " + target.Name + tail, changed);
        }
        catch (Exception ex)
        {
            return CapabilityResult.Fail("ACCT_REMOVE_FAILED", "删除账户失败：" + ex.Message);
        }
    }

    /// <summary>刷新当前正版账户的令牌：网络失败统一 NET_OFFLINE。</summary>
    private static async Task<CapabilityResult> RefreshTokenAsync(CapabilityContext context)
    {
        try
        {
            var repo = AccountStore.Load();
            var active = repo.Accounts.FirstOrDefault(a => a.Id == repo.ActiveId);

            // 演练只校验参数形式：账户状态不影响 Planned
            if (context.DryRun)
            {
                if (active is null)
                    return CapabilityResult.Planned("将刷新当前账户的登录令牌（当前没有选中账户）");
                return CapabilityResult.Planned(active.Kind == "msa" && active.Session is not null
                    ? "将刷新账户 " + active.Name + " 的登录令牌"
                    : $"将刷新账户 {active.Name} 的登录令牌（离线账户无需刷新，执行时会返回 ACCT_NOT_PREMIUM）");
            }

            if (active is null)
                return CapabilityResult.Fail("ACCT_NONE_ACTIVE", "没有选中的账户，请先用 acct.select 切换");
            if (active.Kind != "msa" || active.Session is null)
                return CapabilityResult.Fail("ACCT_NOT_PREMIUM", "当前账户是离线账户 " + active.Name + "，无需刷新令牌");

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(context.Cancellation);
            timeout.CancelAfter(TimeSpan.FromSeconds(60));

            MsSession fresh;
            try
            {
                fresh = await MsAuth.EnsureFreshAsync(active.Session, null, timeout.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!context.Cancellation.IsCancellationRequested)
            {
                return CapabilityResult.Fail(NetOffline, "刷新令牌超时：网络不可用，请检查连接后重试");
            }
            catch (OperationCanceledException)
            {
                return CapabilityResult.Fail("CAP_CANCELLED", "操作已取消");
            }
            catch (HttpRequestException ex)
            {
                return CapabilityResult.Fail(NetOffline, "刷新令牌失败：网络不可用（" + ex.Message + "）");
            }
            catch (IOException ex)
            {
                return CapabilityResult.Fail(NetOffline, "刷新令牌失败：网络中断（" + ex.Message + "）");
            }
            catch (MsAuthException ex)
            {
                return CapabilityResult.Fail("ACCT_REFRESH_DENIED", "刷新令牌失败：" + ex.Message);
            }

            AccountStore.UpsertMsa(fresh);
            var expiry = fresh.MinecraftExpiresAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
            return CapabilityResult.Success("已刷新账户 " + fresh.Name + " 的令牌，有效期至 " + expiry,
                new[] { AccountStore.RepositoryPath() });
        }
        catch (Exception ex)
        {
            return CapabilityResult.Fail("ACCT_REFRESH_FAILED", "刷新令牌失败：" + ex.Message);
        }
    }

    /// <summary>脱敏导出：只写名字、类型与 UUID 前缀，不写任何令牌。</summary>
    private static CapabilityResult Export(CapabilityContext context)
    {
        try
        {
            var format = context.Get("format", "json").Trim().ToLowerInvariant();
            if (format != "json" && format != "txt")
                return CapabilityResult.Fail("ACCT_BAD_FORMAT", "format 只能是 json 或 txt");

            var repo = AccountStore.Load();
            var rows = repo.Accounts.Select(a => new AccountRow(
                MaskId(a.Id),
                a.Name,
                KindText(a.Kind),
                a.Id == repo.ActiveId,
                a.Session is not null,
                a.Session is null ? "" : a.Session.MinecraftExpiresAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture),
                a.SavedAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture))).ToList();

            if (context.DryRun)
                return CapabilityResult.Planned($"将把 {rows.Count} 个账户脱敏导出为 {format}");

            var dir = Path.Combine(Boot.Runtime.Root, "accounts", "exports");
            Directory.CreateDirectory(dir);
            var stamp = DateTimeOffset.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
            var file = Path.Combine(dir, "accounts-" + stamp + "." + format);
            for (var i = 2; File.Exists(file); i++)
                file = Path.Combine(dir, "accounts-" + stamp + " (" + i + ")." + format);

            var content = format == "txt" ? BuildTextExport(repo, rows) : BuildJsonExport(repo, rows);
            File.WriteAllText(file, content, new UTF8Encoding(false));
            AppLog.Info("Capabilities", $"已脱敏导出 {rows.Count} 个账户清单到 {file}");

            return CapabilityResult.Success(
                $"已脱敏导出 {rows.Count} 个账户到 {Path.GetFileName(file)}（不含任何令牌）",
                new[] { file });
        }
        catch (Exception ex)
        {
            return CapabilityResult.Fail("ACCT_EXPORT_FAILED", "导出账户清单失败：" + ex.Message);
        }
    }

    /// <summary>校验全部账户：会话、UUID、令牌有效期与离线名合法性。</summary>
    private static CapabilityResult Validate(CapabilityContext context)
    {
        try
        {
            var repo = AccountStore.Load();

            if (context.DryRun)
                return CapabilityResult.Planned($"将校验 {repo.Accounts.Count} 个账户的可用性");

            if (repo.Accounts.Count == 0)
                return CapabilityResult.Success("还没有保存任何账户，无需校验");

            var usable = 0;
            var lines = new List<string>();

            foreach (var account in repo.Accounts)
            {
                var problems = new List<string>();

                if (account.Kind == "msa")
                {
                    if (account.Session is null)
                    {
                        problems.Add("缺少登录会话");
                    }
                    else
                    {
                        if (!Guid.TryParseExact(account.Session.Uuid, "N", out _))
                            problems.Add("UUID 格式异常");
                        if (account.Session.MicrosoftRefreshToken.Length == 0)
                            problems.Add("缺少刷新令牌，需要重新登录");
                        if (account.Session.MinecraftExpiresAt <= DateTimeOffset.Now)
                            problems.Add("登录令牌已过期，可执行 acct.refreshToken 续期");
                    }
                }
                else
                {
                    var nameProblem = NameProblem(account.Name);
                    if (nameProblem is not null)
                        problems.Add(nameProblem);
                }

                if (problems.Count == 0)
                {
                    usable++;
                    lines.Add($"{MaskId(account.Id)} · {account.Name}：可用");
                }
                else
                {
                    lines.Add($"{MaskId(account.Id)} · {account.Name}：" + string.Join("；", problems));
                }
            }

            var head = $"校验完成：{usable}/{repo.Accounts.Count} 个账户可用";
            return CapabilityResult.Success(head + "\n" + string.Join("\n", lines));
        }
        catch (Exception ex)
        {
            return CapabilityResult.Fail("ACCT_VALIDATE_FAILED", "校验账户失败：" + ex.Message);
        }
    }

    // ------------------------------------------------------------ 工具

    /// <summary>按 id 或名字查找账户（都不区分大小写，名字优先）。</summary>
    private static AccountEntry? Find(AccountRepository repo, string name)
    {
        var byName = repo.Accounts.FirstOrDefault(a => a.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        if (byName is not null)
            return byName;
        return repo.Accounts.FirstOrDefault(a => a.Id.Equals(name, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>离线玩家名规则：1–16 位，仅字母数字与下划线。</summary>
    private static string? NameProblem(string name)
    {
        if (name.Length is < 1 or > 16)
            return "玩家名长度需为 1–16 个字符";
        foreach (var c in name)
        {
            var ok = (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '_';
            if (!ok)
                return "玩家名只能包含字母、数字与下划线";
        }
        return null;
    }

    /// <summary>脱敏 id：正版账户只保留 UUID 前 8 位，离线账户的 id 就是玩家名。</summary>
    private static string MaskId(string id)
    {
        if (id.Length == 0)
            return "(无)";
        if (!id.StartsWith("msa:", StringComparison.OrdinalIgnoreCase))
            return id;

        var uuid = id[4..];
        if (uuid.Length == 0)
            return "msa:(无)";
        return uuid.Length <= 8 ? "msa:" + uuid + Ellipsis : "msa:" + uuid[..8] + Ellipsis;
    }

    private static string KindText(string kind)
        => kind == "msa" ? "微软正版" : "离线账户";

    /// <summary>写一份脱敏记录：只有名字、类型与令牌“是否存在”，不含任何令牌内容。</summary>
    private static string WriteRedactedBackup(AccountRepository repo, AccountEntry entry)
    {
        var dir = Path.Combine(Boot.Runtime.Root, "accounts", "backup");
        Directory.CreateDirectory(dir);

        var stamp = DateTimeOffset.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        var file = Path.Combine(dir, "removed-" + stamp + ".json");
        for (var i = 2; File.Exists(file); i++)
            file = Path.Combine(dir, "removed-" + stamp + " (" + i + ").json");

        var payload = new RemovedAccountDocument(
            RemovedAt: DateTimeOffset.Now.ToString("O"),
            TokensRedacted: true,
            Note: "本文件只记录被删除账户的公开信息；访问令牌与刷新令牌从未写入，重新登录即可恢复正版会话。",
            Account: new RemovedAccountRow(
                MaskId(entry.Id),
                entry.Name,
                KindText(entry.Kind),
                entry.Id == repo.ActiveId,
                entry.SavedAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)),
            Session: entry.Session is null
                ? null
                : new RemovedSessionRow(
                    MaskId("msa:" + entry.Session.Uuid),
                    entry.Session.MinecraftExpiresAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture),
                    entry.Session.MicrosoftAccessToken.Length > 0,
                    entry.Session.MicrosoftRefreshToken.Length > 0,
                    entry.Session.MinecraftAccessToken.Length > 0));

        File.WriteAllText(file, JsonSerializer.Serialize(payload, ExportJson), new UTF8Encoding(false));
        return file;
    }

    private static string BuildJsonExport(AccountRepository repo, IReadOnlyList<AccountRow> rows)
    {
        var active = repo.Accounts.FirstOrDefault(a => a.Id == repo.ActiveId);
        var payload = new AccountExportDocument(
            GeneratedAt: DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
            TokensRedacted: true,
            Note: "清单已脱敏：不含访问令牌与刷新令牌，正版账户只保留 UUID 前 8 位。",
            ActiveAccount: active is null ? "(未选择)" : active.Name + " / " + MaskId(active.Id),
            Accounts: rows);

        return JsonSerializer.Serialize(payload, ExportJson);
    }

    private static string BuildTextExport(AccountRepository repo, IReadOnlyList<AccountRow> rows)
    {
        var builder = new StringBuilder();
        builder.AppendLine("SalmonLauncher 账户清单（脱敏）");
        builder.AppendLine("生成时间：" + DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture));
        builder.AppendLine("说明：不含访问令牌与刷新令牌，正版账户只保留 UUID 前 8 位。");
        builder.AppendLine("账户总数：" + repo.Accounts.Count);
        builder.AppendLine(new string('-', 40));

        var index = 0;
        foreach (var row in rows)
        {
            index++;
            builder.Append(index).Append(". ").Append(row.Name)
                .Append("（").Append(row.Kind).Append("，").Append(row.Id).Append('）');
            if (row.Active)
                builder.Append(" · 当前使用");
            builder.AppendLine();
            builder.Append("   保存于 ").Append(row.SavedAt);
            if (row.HasSession && row.TokenExpiresAt.Length > 0)
                builder.Append("；令牌有效期至 ").Append(row.TokenExpiresAt);
            builder.AppendLine();
        }

        return builder.ToString();
    }

    /// <summary>导出清单里的一行账户。</summary>
    private sealed record AccountRow(
        string Id,
        string Name,
        string Kind,
        bool Active,
        bool HasSession,
        string TokenExpiresAt,
        string SavedAt);

    /// <summary>导出文件根节点。</summary>
    private sealed record AccountExportDocument(
        string GeneratedAt,
        bool TokensRedacted,
        string Note,
        string ActiveAccount,
        IReadOnlyList<AccountRow> Accounts);

    /// <summary>删除前脱敏记录根节点。</summary>
    private sealed record RemovedAccountDocument(
        string RemovedAt,
        bool TokensRedacted,
        string Note,
        RemovedAccountRow Account,
        RemovedSessionRow? Session);

    private sealed record RemovedAccountRow(
        string Id,
        string Name,
        string Kind,
        bool ActiveBeforeRemoval,
        string SavedAt);

    private sealed record RemovedSessionRow(
        string UuidPrefix,
        string TokenExpiresAt,
        bool HadMicrosoftAccessToken,
        bool HadMicrosoftRefreshToken,
        bool HadMinecraftToken);
}
