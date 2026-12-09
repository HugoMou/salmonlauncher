// 服务器域补充：克隆、排序、备份、迁移与批量延迟测试。
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using SL.Core.Boot;
using SL.Core.Capabilities;

namespace SL.Core.Capabilities.Executors;

public sealed partial class ServerCapabilities
{
    private static CapabilityResult CloneServer(CapabilityContext context)
    {
        var sourceName = context.Get("serverName").Trim();
        if (sourceName.Length == 0)
            sourceName = context.Get("name").Trim();
        if (sourceName.Length == 0)
            return CapabilityResult.Fail("SRV_NO_NAME", "缺少 serverName：要克隆的服务器");

        var newName = context.Get("newName").Trim();
        if (newName.Length == 0)
            newName = sourceName + "-副本";
        if (newName.Length > 48)
            return CapabilityResult.Fail("SRV_BAD_NAME", "名称过长（最多 48 个字符）");

        var newAddress = context.Get("newAddress").Trim();

        var servers = ServerStore.Load().ToList();
        var source = ServerStore.Find(servers, sourceName);
        if (source is null)
            return CapabilityResult.Fail("SRV_NOT_FOUND", "找不到服务器：" + sourceName);
        if (ServerStore.Find(servers, newName) is not null)
            return CapabilityResult.Fail("SRV_SAME_NAME", "已存在同名服务器：" + newName);

        var address = newAddress.Length > 0 ? newAddress : source.Address;
        if (!ServerAddress.TryParse(address, out var endpoint, out var error))
            return CapabilityResult.Fail("SRV_BAD_ADDRESS", error);

        if (context.DryRun)
            return CapabilityResult.Planned("将把 " + sourceName + " 克隆为 " + newName
                + "（" + endpoint.Text + "）");

        var result = ServerStore.Update(list =>
        {
            var original = ServerStore.Find(list, sourceName);
            if (original is null)
                return CapabilityResult.Fail("SRV_NOT_FOUND", "找不到服务器：" + sourceName);

            list.Add(new ServerEntry
            {
                Name = newName,
                Address = endpoint.Text,
                Favorite = original.Favorite,
                AddedAt = DateTimeOffset.Now,
                LastConnectedAt = original.LastConnectedAt,
                ConnectCount = original.ConnectCount,
            });

            return CapabilityResult.Success("已克隆为 " + newName);
        });

        return result;
    }

    private static CapabilityResult SortServers(CapabilityContext context)
    {
        var by = context.Get("by", "name").ToLowerInvariant();
        if (by is not ("name" or "address" or "latency" or "favorite" or "recent"))
            return SettingsGuard.BadArg("by", by,
                new[] { "name", "address", "latency", "favorite", "recent" });

        var ascending = !string.Equals(context.Get("order", "asc"), "asc", StringComparison.OrdinalIgnoreCase);

        var servers = ServerStore.Load().ToList();
        if (servers.Count == 0)
            return CapabilityResult.Fail("SRV_EMPTY", "服务器清单为空");

        if (context.DryRun)
            return CapabilityResult.Planned("将按 " + by + " 排序服务器清单（"
                + (ascending ? "升序" : "降序") + "）");

        var ordered = by switch
        {
            "address" => ascending
                ? servers.OrderBy(server => server.Address, StringComparer.OrdinalIgnoreCase)
                : servers.OrderByDescending(server => server.Address, StringComparer.OrdinalIgnoreCase),
            "favorite" => ascending
                ? servers.OrderBy(server => server.Favorite)
                : servers.OrderByDescending(server => server.Favorite),
            "recent" => ascending
                ? servers.OrderBy(server => server.LastConnectedAt)
                : servers.OrderByDescending(server => server.LastConnectedAt),
            "latency" => ascending
                ? servers.OrderBy(server => LatencyOf(server.Address))
                : servers.OrderByDescending(server => LatencyOf(server.Address)),
            _ => ascending
                ? servers.OrderBy(server => server.Name, StringComparer.CurrentCulture)
                : servers.OrderByDescending(server => server.Name, StringComparer.CurrentCulture),
        };

        var sorted = ordered.ToList();
        var rows = sorted
            .Select(server => (IReadOnlyList<string>)new[]
            {
                (server.Favorite ? "★ " : "  ") + server.Name,
                server.Address,
                LatencyOf(server.Address) is var latency && latency >= 0
                    ? latency.ToString(CultureInfo.InvariantCulture) + " ms"
                    : "未测",
            })
            .ToList();

        var result = ServerStore.Update(list =>
        {
            list.Clear();
            list.AddRange(sorted);
            return CapabilityResult.Success("已按 " + by + " 重排 " + sorted.Count.ToString(CultureInfo.InvariantCulture)
                + " 个服务器");
        });

        if (!result.Ok)
            return result;

        return CapabilityResult.Success(result.Message + Environment.NewLine
            + LogTarget.Table("txt", "服务器清单",
                new[] { "名称", "地址", "延迟" }, rows));
    }

    private static CapabilityResult BackupServers(CapabilityContext context)
    {
        var servers = ServerStore.Load().ToList();
        if (servers.Count == 0)
            return CapabilityResult.Fail("SRV_EMPTY", "服务器清单为空");

        var format = context.Get("format", "json").ToLowerInvariant();
        if (format is not ("json" or "dat"))
            return SettingsGuard.BadArg("format", format, new[] { "json", "dat" });

        var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        var path = Path.Combine(Runtime.Root, "config", "servers-backup-" + stamp
            + (format == "json" ? ".json" : ".dat"));

        if (context.DryRun)
            return CapabilityResult.Planned("将把 " + servers.Count.ToString(CultureInfo.InvariantCulture)
                + " 个服务器备份到 " + path);

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            if (format == "json")
            {
                ServerStore.WriteJson(path, servers);
            }
            else
            {
                // .dat 用简单文本格式落一份，便于人工查看；真正的二进制 servers.dat 由游戏写入
                var builder = new StringBuilder("# SalmonLauncher 服务器备份\n");
                foreach (var server in servers)
                    builder.AppendLine(server.Name + "\t" + server.Address + "\t"
                        + (server.Favorite ? "1" : "0"));
                File.WriteAllText(path, builder.ToString(), new UTF8Encoding(false));
            }

            return CapabilityResult.Success("已备份 " + servers.Count.ToString(CultureInfo.InvariantCulture)
                + " 个服务器到 " + path, new[] { path });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return CapabilityResult.Fail("SRV_BACKUP_FAILED", "备份服务器清单失败：" + ex.Message);
        }
    }

    private static CapabilityResult MigrateServers(CapabilityContext context)
    {
        var source = context.Get("source", "json").ToLowerInvariant();
        if (source is not ("pcl" or "hmcl" or "multimc" or "json"))
            return SettingsGuard.BadArg("source", source, new[] { "pcl", "hmcl", "multimc", "json" });

        var path = context.Get("path").Trim();
        if (path.Length == 0)
            return CapabilityResult.Fail("SRV_NO_FILE", "缺少 path：来源文件或目录");
        if (FileSupport.HasTraversal(path))
            return CapabilityResult.Fail("SRV_BAD_PATH", "路径包含 .. 片段，已拒绝");
        if (!File.Exists(path) && !Directory.Exists(path))
            return CapabilityResult.Fail("SRV_NO_FILE", "来源不存在：" + path);

        var mode = context.Get("mode", "merge").ToLowerInvariant();
        if (mode is not ("merge" or "replace"))
            return SettingsGuard.BadArg("mode", mode, new[] { "merge", "replace" });

        List<ServerEntry> incoming;
        try
        {
            incoming = ReadMigrationSource(source, path);
        }
        catch (Exception ex) when (ex is IOException or JsonException or InvalidDataException)
        {
            return CapabilityResult.Fail("SRV_MIGRATE_FAILED", "解析来源失败：" + ex.Message);
        }

        if (incoming.Count == 0)
            return CapabilityResult.Fail("SRV_NO_FILE", "来源里没有可识别的服务器");

        if (context.DryRun)
            return CapabilityResult.Planned("将从 " + source + " 迁移 "
                + incoming.Count.ToString(CultureInfo.InvariantCulture) + " 个服务器（" + mode + "）");

        var result = ServerStore.Update(list =>
        {
            if (mode == "replace")
                list.Clear();

            var added = 0;
            foreach (var server in incoming)
            {
                if (ServerStore.FindByAddress(list, server.Address) is not null)
                    continue;

                list.Add(new ServerEntry
                {
                    Name = server.Name,
                    Address = server.Address,
                    Favorite = server.Favorite,
                    AddedAt = DateTimeOffset.Now,
                    LastConnectedAt = server.LastConnectedAt,
                    ConnectCount = server.ConnectCount,
                });
                added++;
            }

            return CapabilityResult.Success("已从 " + source + " 迁移 "
                + added.ToString(CultureInfo.InvariantCulture) + " 个服务器（来源共 "
                + incoming.Count.ToString(CultureInfo.InvariantCulture) + " 个）");
        });

        return result;
    }

    private static CapabilityResult BatchPing(CapabilityContext context)
    {
        var servers = ServerStore.Load().ToList();
        if (servers.Count == 0)
            return CapabilityResult.Fail("SRV_EMPTY", "服务器清单为空");

        var selection = context.Get("serverNames").Trim();
        if (selection.Length > 0)
        {
            var wanted = selection
                .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .ToList();
            servers = servers.Where(server => wanted.Any(name =>
                server.Name.Contains(name, StringComparison.OrdinalIgnoreCase))).ToList();
            if (servers.Count == 0)
                return CapabilityResult.Fail("SRV_NOT_FOUND", "没有匹配的服务器：" + selection);
        }

        var timeoutRaw = context.Get("timeout", "3s").ToLowerInvariant();
        var seconds = timeoutRaw switch
        {
            "1s" => 1,
            "5s" => 5,
            "10s" => 10,
            _ => 3,
        };

        if (context.DryRun)
            return CapabilityResult.Planned("将并发探测 " + servers.Count.ToString(CultureInfo.InvariantCulture)
                + " 个服务器（单个超时 " + seconds + " 秒）");

        var rows = new List<IReadOnlyList<string>>();
        var reachable = 0;
        foreach (var server in servers)
        {
            context.Cancellation.ThrowIfCancellationRequested();
            if (!ServerAddress.TryParse(server.Address, out var endpoint, out var error))
            {
                rows.Add(new[] { server.Name, server.Address, "地址非法：" + error });
                continue;
            }

            ServerPingResult probe;
            try
            {
                probe = ServerPing.QueryAsync(endpoint, TimeSpan.FromSeconds(seconds), context.Cancellation)
                    .GetAwaiter().GetResult();
                reachable++;
                LastLatency[server.Address] = probe.LatencyMs;
                rows.Add(new[]
                {
                    server.Name,
                    server.Address,
                    probe.LatencyMs.ToString(CultureInfo.InvariantCulture) + " ms",
                    probe.Version,
                    probe.Online + "/" + probe.MaxPlayers,
                });
            }
            catch (Exception ex) when (ex is IOException or TimeoutException or OperationCanceledException)
            {
                rows.Add(new[]
                {
                    server.Name,
                    server.Address,
                    "不可达：" + ex.GetType().Name,
                    "—",
                    "—",
                });
            }
        }

        var body = LogTarget.Table("txt", "服务器延迟批量测试",
            new[] { "名称", "地址", "延迟", "版本", "在线" }, rows);

        return CapabilityResult.Success("探测 " + servers.Count.ToString(CultureInfo.InvariantCulture)
            + " 个服务器，" + reachable.ToString(CultureInfo.InvariantCulture)
            + " 个可达" + Environment.NewLine + body);
    }

    // ------------------------------------------------------------ 共用

    /// <summary>从各种启动器的落盘格式里读出服务器清单。</summary>
    private static List<ServerEntry> ReadMigrationSource(string source, string path)
    {
        var result = new List<ServerEntry>();

        if (source == "json")
        {
            if (File.Exists(path))
            {
                foreach (var entry in ServerStore.ReadJson(path))
                    result.Add(entry);
                return result;
            }

            foreach (var file in Directory.EnumerateFiles(path, "*.json", SearchOption.AllDirectories))
            {
                try
                {
                    foreach (var entry in ServerStore.ReadJson(file))
                        result.Add(entry);
                }
                catch (Exception ex) when (ex is IOException or JsonException)
                {
                    // 单个文件读不了就跳过
                }
            }

            return result;
        }

        // PCL / HMCL / MultiMC 都用「名称 + 地址」的文本或 ini 风格落盘
        var candidates = File.Exists(path)
            ? new List<string> { path }
            : Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories)
                .Where(file => file.EndsWith(".json", StringComparison.OrdinalIgnoreCase)
                               || file.EndsWith(".txt", StringComparison.OrdinalIgnoreCase)
                               || file.EndsWith(".ini", StringComparison.OrdinalIgnoreCase)
                               || file.EndsWith(".dat", StringComparison.OrdinalIgnoreCase))
                .ToList();

        foreach (var file in candidates)
        {
            foreach (var line in File.ReadLines(file))
            {
                var trimmed = line.Trim();
                if (trimmed.Length == 0 || trimmed.StartsWith('#') || trimmed.StartsWith('['))
                    continue;

                var parts = trimmed.Split('\t', ',', '|', '=');
                if (parts.Length < 2)
                    continue;

                var name = parts[0].Trim().Trim('"');
                var address = parts[1].Trim().Trim('"');
                if (!ServerAddress.TryParse(address, out var endpoint, out _))
                    continue;

                result.Add(new ServerEntry
                {
                    Name = name.Length == 0 ? endpoint.Text : name,
                    Address = endpoint.Text,
                    AddedAt = DateTimeOffset.Now,
                });
            }
        }

        return result;
    }

    /// <summary>上一次批量探测的延迟（毫秒）；没有记录时返回 -1。</summary>
    private static int LatencyOf(string address)
        => LastLatency.TryGetValue(address, out var value) ? value : -1;

    private static readonly Dictionary<string, int> LastLatency =
        new(StringComparer.OrdinalIgnoreCase);
}