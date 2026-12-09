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
using System.Net.Sockets;
using SL.Core.Boot;

namespace SL.Core.Capabilities.Executors;

/// <summary>
/// 服务器域执行器（srv.*）：清单增删改、收藏、延迟测试、servers.dat 导入导出。
/// 清单落在启动器数据目录（config\servers.json），不直接改游戏实例里的 servers.dat，
/// 只有显式 srv.export / srv.import 才碰原版 NBT 文件。
/// </summary>
public sealed partial class ServerCapabilities : IExecutor
{
    /// <summary>ping 的统一超时上限（秒），与网络域保持一致。</summary>
    private const int PingTimeoutSeconds = 8;

    /// <inheritdoc />
    public string Group => "servers";

    /// <inheritdoc />
    public IEnumerable<CapabilityDescriptor> Describe()
    {
        yield return new CapabilityDescriptor(
            "srv.list",
            Group,
            "列出服务器",
            "列出已保存的服务器；可按加入时间、名称、最近连接或收藏排序。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Choice("sort", new[] { "added", "name", "recent", "favorite" }, "added", "排序方式"),
            });

        yield return new CapabilityDescriptor(
            "srv.add",
            Group,
            "添加服务器",
            "把服务器加入清单，地址支持 host 或 host:port。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("name", true, "显示名（同一清单内唯一）"),
                CapabilityParam.Text("address", true, "地址：host 或 host:port"),
                CapabilityParam.Bool("favorite", false, "添加后立即收藏"),
            });

        yield return new CapabilityDescriptor(
            "srv.remove",
            Group,
            "删除服务器",
            "从清单中删除指定服务器（不影响游戏内的 servers.dat）。",
            CapabilityRisk.Destructive,
            new[]
            {
                CapabilityParam.Text("name", true, "要删除的服务器名"),
            });

        yield return new CapabilityDescriptor(
            "srv.rename",
            Group,
            "重命名服务器",
            "修改服务器在清单里的显示名。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("name", true, "原名称"),
                CapabilityParam.Text("newName", true, "新名称"),
            });

        yield return new CapabilityDescriptor(
            "srv.favorite",
            Group,
            "收藏服务器",
            "设置或取消收藏，on=true 收藏、on=false 取消。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("name", true, "服务器名"),
                CapabilityParam.Bool("on", true, "true 收藏 / false 取消收藏"),
            });

        yield return new CapabilityDescriptor(
            "srv.ping",
            Group,
            "测试服务器延迟",
            "发一次服务器列表 ping，返回延迟、在线人数与版本；连不上返回 NET_OFFLINE。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("address", true, "地址：host 或 host:port"),
                CapabilityParam.Bool("record", false, "成功后记为最近连接"),
            });

        yield return new CapabilityDescriptor(
            "srv.export",
            Group,
            "导出服务器清单",
            "导出为原版 servers.dat（NBT）或启动器 JSON；不填 path 时写到数据目录的 exports 里。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Choice("format", new[] { "dat", "json" }, "dat", "导出格式"),
                CapabilityParam.Text("path", false, "目标文件路径（可空）"),
            });

        yield return new CapabilityDescriptor(
            "srv.import",
            Group,
            "导入服务器清单",
            "从 servers.dat 或 JSON 导入；merge 只补新条目，replace 先清空再导入。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("path", true, "源文件路径（.dat 或 .json）"),
                CapabilityParam.Choice("mode", new[] { "merge", "replace" }, "merge", "导入方式"),
            });

        yield return new CapabilityDescriptor(
            "srv.validateAddress",
            Group,
            "校验服务器地址",
            "校验 host / host:port / [IPv6]:port 是否合法，并给出规范形式。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("address", true, "待校验地址"),
            });

        yield return new CapabilityDescriptor(
            "srv.recent",
            Group,
            "最近连接",
            "按最近连接时间倒序列出连接过的服务器。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Integer("limit", "5", "返回条目数上限", 5, 10, 20),
            });

        yield return new CapabilityDescriptor(
            "srv.connect",
            Group,
            "记为最近连接",
            "把指定服务器标记为刚连接过（供 srv.recent 与界面排序使用）。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("name", true, "服务器名"),
            });
yield return new CapabilityDescriptor(
            "srv.clone",
            Group,
            "克隆服务器条目",
            "复制一个服务器条目并可修改名称/地址。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Text("serverName", true, "原服务器名称"),
                CapabilityParam.Text("newName", true, "新名称"),
                CapabilityParam.Text("newAddress", false, "新地址，留空复制原地址"),
            });

        yield return new CapabilityDescriptor(
            "srv.backup",
            Group,
            "备份服务器列表",
            "导出当前服务器列表到 zip/json。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Choice("format", new[] { "dat", "json" }, "json", "导出格式"),
            });

        yield return new CapabilityDescriptor(
            "srv.migrate",
            Group,
            "迁移服务器列表",
            "从其他启动器导入服务器列表。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Choice("source", new[] { "pcl", "hmcl", "multimc", "json" }, "json", "来源类型"),
                CapabilityParam.Text("path", true, "来源文件/目录路径"),
                CapabilityParam.Choice("mode", new[] { "merge", "replace" }, "merge", "导入模式"),
            });

        yield return new CapabilityDescriptor(
            "srv.batchPing",
            Group,
            "批量延迟测试",
            "同时 ping 多个服务器并按延迟排序。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Text("serverNames", false, "逗号分隔的服务器名，留空测全部"),
                CapabilityParam.Choice("timeout", new[] { "1s", "3s", "5s", "10s" }, "3s", "单个超时"),
            });

        yield return new CapabilityDescriptor(
            "srv.sort",
            Group,
            "排序服务器列表",
            "按名称/地址/延迟/收藏/最近连接排序。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Choice("by", new[] { "name", "address", "latency", "favorite", "recent" }, "name", "排序依据"),
                CapabilityParam.Choice("order", new[] { "asc", "desc" }, "asc", "升序/降序"),
            });
    }

    /// <inheritdoc />
    public Task<CapabilityResult> ExecuteAsync(CapabilityContext context)
    {
        return context.CapabilityId.ToLowerInvariant() switch
        {
            "srv.list" => Task.FromResult(List(context)),
            "srv.add" => Task.FromResult(Add(context)),
            "srv.remove" => Task.FromResult(Remove(context)),
            "srv.rename" => Task.FromResult(Rename(context)),
            "srv.favorite" => Task.FromResult(Favorite(context)),
            "srv.ping" => PingAsync(context),
            "srv.export" => Task.FromResult(Export(context)),
            "srv.import" => Task.FromResult(Import(context)),
            "srv.validateaddress" => Task.FromResult(ValidateAddress(context)),
            "srv.recent" => Task.FromResult(Recent(context)),
            "srv.connect" => Task.FromResult(Connect(context)),
            "srv.clone" => Task.FromResult(CloneServer(context)),
            "srv.sort" => Task.FromResult(SortServers(context)),
            "srv.backup" => Task.FromResult(BackupServers(context)),
            "srv.migrate" => Task.FromResult(MigrateServers(context)),
            "srv.batchping" => Task.FromResult(BatchPing(context)),
            _ => Task.FromResult(CapabilityResult.Fail("CAP_UNSUPPORTED", "未实现：" + context.CapabilityId)),
        };
    }

    // ============================== 清单操作 ==============================

    private static CapabilityResult List(CapabilityContext context)
    {
        var sort = context.Get("sort", "added").ToLowerInvariant();
        var servers = ServerStore.Load().ToList();

        var ordered = sort switch
        {
            "name" => servers.OrderBy(s => s.Name, StringComparer.CurrentCulture).ToList(),
            "recent" => servers.OrderByDescending(s => s.LastConnectedAt)
                .ThenBy(s => s.Name, StringComparer.CurrentCulture).ToList(),
            "favorite" => servers.OrderByDescending(s => s.Favorite)
                .ThenByDescending(s => s.LastConnectedAt).ToList(),
            _ => servers.OrderBy(s => s.AddedAt).ToList(),
        };

        var summary = ordered.Count == 0
            ? "服务器清单为空"
            : "共 " + ordered.Count + " 个服务器：" + string.Join("；", ordered.Select(s =>
                (s.Favorite ? "★ " : "") + s.Name + " (" + s.Address + ")"));

        return context.DryRun ? CapabilityResult.Planned("演练：" + summary) : CapabilityResult.Success(summary);
    }

    private static CapabilityResult Add(CapabilityContext context)
    {
        var name = context.Get("name").Trim();
        var address = context.Get("address").Trim();

        if (name.Length == 0)
            return CapabilityResult.Fail("SRV_NO_NAME", "缺少服务器名称");
        if (name.Length > 48)
            return CapabilityResult.Fail("SRV_BAD_NAME", "名称过长（最多 48 个字符）");
        if (!ServerAddress.TryParse(address, out var endpoint, out var error))
            return CapabilityResult.Fail("SRV_BAD_ADDRESS", error);

        if (context.DryRun)
            return CapabilityResult.Planned("将添加服务器 " + name + "（" + endpoint.Text + "）");

        var favorite = context.GetBool("favorite", false);
        return ServerStore.Update(servers =>
        {
            if (ServerStore.Find(servers, name) is not null)
                return CapabilityResult.Fail("SRV_DUPLICATE", "已存在同名服务器：" + name);

            servers.Add(new ServerEntry
            {
                Name = name,
                Address = address,
                Favorite = favorite,
                AddedAt = DateTimeOffset.Now,
            });

            return CapabilityResult.Success("已添加服务器 " + name + "（" + endpoint.Text + "）",
                new[] { ServerStore.FilePath });
        });
    }

    private static CapabilityResult Remove(CapabilityContext context)
    {
        var name = context.Get("name").Trim();
        if (name.Length == 0)
            return CapabilityResult.Fail("SRV_NO_NAME", "缺少服务器名称");

        if (context.DryRun)
            return CapabilityResult.Planned("将删除服务器 " + name);

        return ServerStore.Update(servers =>
        {
            var entry = ServerStore.Find(servers, name);
            if (entry is null)
                return CapabilityResult.Fail("SRV_NOT_FOUND", "找不到服务器：" + name);

            servers.Remove(entry);
            return CapabilityResult.Success("已删除服务器 " + entry.Name + "（" + entry.Address + "）",
                new[] { ServerStore.FilePath });
        });
    }

    private static CapabilityResult Rename(CapabilityContext context)
    {
        var name = context.Get("name").Trim();
        var newName = context.Get("newName").Trim();

        if (name.Length == 0)
            return CapabilityResult.Fail("SRV_NO_NAME", "缺少原名称");
        if (newName.Length == 0)
            return CapabilityResult.Fail("SRV_NO_NAME", "缺少新名称");
        if (newName.Length > 48)
            return CapabilityResult.Fail("SRV_BAD_NAME", "名称过长（最多 48 个字符）");
        if (string.Equals(name, newName, StringComparison.OrdinalIgnoreCase))
            return CapabilityResult.Fail("SRV_SAME_NAME", "新旧名称相同，无需重命名");

        if (context.DryRun)
            return CapabilityResult.Planned("将把 " + name + " 重命名为 " + newName);

        return ServerStore.Update(servers =>
        {
            var entry = ServerStore.Find(servers, name);
            if (entry is null)
                return CapabilityResult.Fail("SRV_NOT_FOUND", "找不到服务器：" + name);
            if (ServerStore.Find(servers, newName) is not null)
                return CapabilityResult.Fail("SRV_DUPLICATE", "已存在同名服务器：" + newName);

            entry.Name = newName;
            return CapabilityResult.Success("已把 " + name + " 重命名为 " + newName,
                new[] { ServerStore.FilePath });
        });
    }

    private static CapabilityResult Favorite(CapabilityContext context)
    {
        var name = context.Get("name").Trim();
        if (name.Length == 0)
            return CapabilityResult.Fail("SRV_NO_NAME", "缺少服务器名称");

        var on = context.GetBool("on", true);
        if (context.DryRun)
            return CapabilityResult.Planned((on ? "将收藏 " : "将取消收藏 ") + name);

        return ServerStore.Update(servers =>
        {
            var entry = ServerStore.Find(servers, name);
            if (entry is null)
                return CapabilityResult.Fail("SRV_NOT_FOUND", "找不到服务器：" + name);

            entry.Favorite = on;
            return CapabilityResult.Success((on ? "已收藏 " : "已取消收藏 ") + entry.Name,
                new[] { ServerStore.FilePath });
        });
    }

    private static CapabilityResult Connect(CapabilityContext context)
    {
        var name = context.Get("name").Trim();
        if (name.Length == 0)
            return CapabilityResult.Fail("SRV_NO_NAME", "缺少服务器名称");

        if (context.DryRun)
            return CapabilityResult.Planned("将把 " + name + " 记为最近连接");

        return ServerStore.Update(servers =>
        {
            var entry = ServerStore.Find(servers, name);
            if (entry is null)
                return CapabilityResult.Fail("SRV_NOT_FOUND", "找不到服务器：" + name);

            entry.LastConnectedAt = DateTimeOffset.Now;
            entry.ConnectCount += 1;
            return CapabilityResult.Success("已记录 " + entry.Name + "（第 " + entry.ConnectCount + " 次连接）",
                new[] { ServerStore.FilePath });
        });
    }

    private static CapabilityResult Recent(CapabilityContext context)
    {
        var limit = context.GetInt("limit", 5);
        if (limit <= 0)
            limit = 5;

        var recent = ServerStore.Load()
            .Where(s => s.LastConnectedAt != default)
            .OrderByDescending(s => s.LastConnectedAt)
            .Take(limit)
            .ToList();

        var summary = recent.Count == 0
            ? "还没有连接记录"
            : "最近 " + recent.Count + " 个：" + string.Join("；", recent.Select(s =>
                s.Name + " (" + s.Address + " · " + s.LastConnectedText + ")"));

        return context.DryRun ? CapabilityResult.Planned("演练：" + summary) : CapabilityResult.Success(summary);
    }

    private static CapabilityResult ValidateAddress(CapabilityContext context)
    {
        var raw = context.Get("address").Trim();
        if (raw.Length == 0)
            return CapabilityResult.Fail("SRV_BAD_ADDRESS", "地址不能为空");

        if (!ServerAddress.TryParse(raw, out var endpoint, out var error))
            return CapabilityResult.Fail("SRV_BAD_ADDRESS", error);

        var usesDefaultPort = !raw.Contains(':');
        var message = "地址有效：" + endpoint.Text
                      + (usesDefaultPort ? "（未写端口，使用默认 25565）" : "");

        return context.DryRun ? CapabilityResult.Planned("演练：" + message) : CapabilityResult.Success(message);
    }

    // ============================== 延迟测试 ==============================

    private static async Task<CapabilityResult> PingAsync(CapabilityContext context)
    {
        var address = context.Get("address").Trim();
        if (address.Length == 0)
            return CapabilityResult.Fail("SRV_BAD_ADDRESS", "地址不能为空");

        if (!ServerAddress.TryParse(address, out var endpoint, out var error))
            return CapabilityResult.Fail("SRV_BAD_ADDRESS", error);

        if (context.DryRun)
            return CapabilityResult.Planned("将测试 " + endpoint.Text + " 的延迟（演练不发起网络请求）");

        try
        {
            var ping = await ServerPing
                .QueryAsync(endpoint, TimeSpan.FromSeconds(PingTimeoutSeconds), context.Cancellation)
                .ConfigureAwait(false);

            var message = endpoint.Text + " 延迟 " + ping.LatencyMs + "ms · " + ping.Summary;
            if (ping.Motd.Length > 0)
                message += " · " + ping.Motd;
            if (context.GetBool("record", false) && ServerStore.Touch(address))
                message += " · 已记为最近连接";

            return CapabilityResult.Success(message);
        }
        catch (OperationCanceledException) when (context.Cancellation.IsCancellationRequested)
        {
            return CapabilityResult.Fail("CAP_CANCELLED", "操作已取消");
        }
        catch (OperationCanceledException)
        {
            return CapabilityResult.Fail("NET_TIMEOUT",
                "连接 " + endpoint.Text + " 超时（>" + PingTimeoutSeconds + " 秒）");
        }
        catch (SocketException ex)
        {
            return CapabilityResult.Fail("NET_OFFLINE", "无法连接 " + endpoint.Text + "：" + ex.Message);
        }
        catch (Exception ex)
        {
            return CapabilityResult.Fail("NET_OFFLINE", "无法连接 " + endpoint.Text + "：" + ex.Message);
        }
    }

    // ============================== 导入导出 ==============================

    private static CapabilityResult Export(CapabilityContext context)
    {
        var format = context.Get("format", "dat").ToLowerInvariant();
        if (format is not ("dat" or "json"))
            return CapabilityResult.Fail("SRV_BAD_FORMAT", "不支持的导出格式：" + format);

        var servers = ServerStore.Load();
        if (servers.Count == 0)
            return CapabilityResult.Fail("SRV_EMPTY", "服务器清单为空，没有可导出的内容");

        var target = context.Get("path").Trim();
        if (target.Length == 0)
            target = Path.Combine(Runtime.Root, "exports", "servers." + format);

        if (context.DryRun)
            return CapabilityResult.Planned("将导出 " + servers.Count + " 个服务器到 " + target);

        try
        {
            if (format == "dat")
                ServerDat.WriteFile(target, servers);
            else
                ServerStore.WriteJson(target, servers);

            return CapabilityResult.Success("已导出 " + servers.Count + " 个服务器到 " + target,
                new[] { target });
        }
        catch (Exception ex)
        {
            return CapabilityResult.Fail("SRV_EXPORT_FAILED", "导出失败：" + ex.Message);
        }
    }

    private static CapabilityResult Import(CapabilityContext context)
    {
        var path = context.Get("path").Trim();
        if (path.Length == 0)
            return CapabilityResult.Fail("SRV_NO_PATH", "缺少导入文件路径");
        if (!File.Exists(path))
            return CapabilityResult.Fail("SRV_NO_FILE", "文件不存在：" + path);

        var mode = context.Get("mode", "merge").ToLowerInvariant();
        if (mode is not ("merge" or "replace"))
            return CapabilityResult.Fail("SRV_BAD_MODE", "不支持的导入方式：" + mode);

        // 先解析：演练也要确认文件格式可用，避免"计划成功、执行失败"
        IReadOnlyList<ServerEntry> incoming;
        try
        {
            incoming = path.EndsWith(".json", StringComparison.OrdinalIgnoreCase)
                ? ServerStore.ReadJson(path)
                : ServerDat.ReadFile(path);
        }
        catch (Exception ex)
        {
            return CapabilityResult.Fail("SRV_BAD_FILE", "无法解析导入文件：" + ex.Message);
        }

        if (incoming.Count == 0)
            return CapabilityResult.Fail("SRV_EMPTY", "导入文件里没有服务器条目");

        if (context.DryRun)
            return CapabilityResult.Planned("将从 " + Path.GetFileName(path) + " "
                                            + (mode == "replace" ? "替换为 " : "合并 ") + incoming.Count + " 个服务器");

        return ServerStore.Update(servers =>
        {
            if (mode == "replace")
                servers.Clear();

            var added = 0;
            var merged = 0;
            foreach (var item in incoming)
            {
                var existing = ServerStore.Find(servers, item.Name);
                if (existing is null)
                {
                    servers.Add(new ServerEntry
                    {
                        Name = item.Name,
                        Address = item.Address,
                        Favorite = item.Favorite,
                        AddedAt = item.AddedAt,
                        LastConnectedAt = item.LastConnectedAt,
                        ConnectCount = item.ConnectCount,
                    });
                    added++;
                    continue;
                }

                existing.Address = item.Address;
                existing.Favorite = existing.Favorite || item.Favorite;
                merged++;
            }

            return CapabilityResult.Success(
                "已导入 " + added + " 个新服务器" + (merged > 0 ? "，更新 " + merged + " 个同名条目" : ""),
                new[] { ServerStore.FilePath });
        });
    }
}
