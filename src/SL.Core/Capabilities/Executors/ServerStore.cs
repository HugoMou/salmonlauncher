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
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using SL.Core.Boot;
using SL.Data.Storage;

namespace SL.Core.Capabilities.Executors;

/// <summary>
/// 启动器侧保存的一条服务器记录。字段与 servers.dat 的 name / ip 对齐，
/// 另外保留收藏、加入时间与最近连接，供界面排序使用。
/// </summary>
public sealed class ServerEntry
{
    /// <summary>显示名，同时也是后续 srv.remove / srv.rename / srv.favorite 的定位键（不区分大小写）。</summary>
    public string Name { get; set; } = "";

    /// <summary>地址：host 或 host:port（与用户在游戏里输入的形式一致）。</summary>
    public string Address { get; set; } = "";

    /// <summary>是否收藏。</summary>
    public bool Favorite { get; set; }

    /// <summary>加入清单的时间。</summary>
    public DateTimeOffset AddedAt { get; set; }

    /// <summary>最近一次连接时间；default 表示从未连接。JSON 里的 null 也按 default 处理。</summary>
    [JsonConverter(typeof(LenientDateTimeOffsetConverter))]
    public DateTimeOffset LastConnectedAt { get; set; }

    /// <summary>累计连接次数。</summary>
    public int ConnectCount { get; set; }

    /// <summary>最近连接时间的可读文本（派生字段，不写进 JSON）。</summary>
    [JsonIgnore]
    public string LastConnectedText => LastConnectedAt == default
        ? "从未连接"
        : LastConnectedAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
}

/// <summary>servers.json 的根结构：带版本号，便于以后平滑升级。</summary>
public sealed class ServerBook
{
    /// <summary>文件结构版本。</summary>
    public int Version { get; set; } = 1;

    /// <summary>服务器列表。</summary>
    public List<ServerEntry>? Servers { get; set; } = new();
}

/// <summary>
/// 服务器清单的唯一落盘入口。写在启动器数据目录的 config\servers.json，
/// 复用 SL.Data 的原子 JSON（先写临时文件再整体替换），避免崩溃时留下半个文件。
/// 所有读改写在进程内串行，避免两个页面同时添加时互相覆盖。
/// </summary>
public static class ServerStore
{
    private const string FileName = "servers.json";

    private static readonly object Gate = new();

    /// <summary>清单文件路径。</summary>
    public static string FilePath => Path.Combine(Runtime.Root, "config", FileName);

    /// <summary>读取清单；文件缺失或损坏时返回空列表（不抛异常，界面照常显示空态）。</summary>
    public static IReadOnlyList<ServerEntry> Load()
    {
        var book = AtomicJsonFile.Load<ServerBook>(FilePath);
        var servers = book.Servers;
        return servers is null ? new List<ServerEntry>() : servers.Where(IsUsable).ToList();
    }

    /// <summary>按名称查找（不区分大小写）。</summary>
    public static ServerEntry? Find(List<ServerEntry> servers, string name)
        => servers.FirstOrDefault(s => string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase));

    /// <summary>按地址查找（不区分大小写），用于把 ping 结果并回条目。</summary>
    public static ServerEntry? FindByAddress(List<ServerEntry> servers, string address)
        => servers.FirstOrDefault(s => string.Equals(s.Address, address, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// 在锁内完成「读 → 改 → 写」：只有变更函数返回成功才落盘，
    /// 失败（例如找不到条目）不会产生任何磁盘写入。
    /// </summary>
    public static CapabilityResult Update(Func<List<ServerEntry>, CapabilityResult> change)
    {
        lock (Gate)
        {
            var servers = Load().ToList();
            var result = change(servers);
            if (!result.Ok)
                return result;

            try
            {
                AtomicJsonFile.Save(FilePath, new ServerBook { Version = 1, Servers = servers });
            }
            catch (Exception ex)
            {
                return CapabilityResult.Fail("SRV_WRITE_FAILED", "写入服务器清单失败：" + ex.Message);
            }

            return result;
        }
    }

    /// <summary>把地址匹配的条目记一次连接；地址可省略默认端口。返回是否命中。</summary>
    public static bool Touch(string address)
    {
        var hit = false;
        var result = Update(servers =>
        {
            var entry = FindByAddress(servers, address)
                        ?? FindByAddress(servers, address + ":" + ServerAddress.DefaultPort);
            if (entry is null)
                return CapabilityResult.Fail("SRV_NOT_FOUND", "清单里没有地址为 " + address + " 的服务器");

            entry.LastConnectedAt = DateTimeOffset.Now;
            entry.ConnectCount += 1;
            hit = true;
            return CapabilityResult.Success("已记录最近连接");
        });

        return hit && result.Ok;
    }

    /// <summary>导出 JSON 的序列化选项：可读缩进、中文不转义、空值省略。</summary>
    private static readonly JsonSerializerOptions ExportOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    /// <summary>导出为 JSON（结构与导入对称：{ version, servers[] }），先写临时文件再整体替换。</summary>
    public static void WriteJson(string path, IReadOnlyList<ServerEntry> servers)
    {
        var full = Path.GetFullPath(path);
        var dir = Path.GetDirectoryName(full);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        // 从未连接的条目把 lastConnectedAt 写成 null（而不是 0001-01-01），人工阅读更清楚
        var payload = new
        {
            version = 1,
            servers = servers.Select(s => new
            {
                name = s.Name,
                address = s.Address,
                favorite = s.Favorite,
                addedAt = s.AddedAt,
                lastConnectedAt = s.LastConnectedAt == default ? (DateTimeOffset?)null : s.LastConnectedAt,
                connectCount = s.ConnectCount,
            }).ToList(),
        };

        var tmp = full + ".tmp";
        using (var stream = File.Create(tmp))
            JsonSerializer.Serialize(stream, payload, ExportOptions);

        File.Move(tmp, full, overwrite: true);
    }

    /// <summary>
    /// 读取 JSON 清单：既接受 { servers: [...] } 也接受裸数组，字段名不区分大小写
    /// （其它工具导出的 PascalCase 也能读）。结构不合法时抛异常，
    /// 由调用方转成 SRV_BAD_FILE —— 导入必须明确失败，不能静默导入 0 条。
    /// </summary>
    public static IReadOnlyList<ServerEntry> ReadJson(string path)
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        var root = doc.RootElement;

        JsonElement array;
        if (root.ValueKind == JsonValueKind.Array)
            array = root;
        else if (TryFind(root, "servers", out var list) && list.ValueKind == JsonValueKind.Array)
            array = list;
        else
            throw new InvalidDataException("JSON 中没有 servers 数组");

        var result = new List<ServerEntry>();
        foreach (var item in array.EnumerateArray())
        {
            var entry = ReadEntry(item);
            if (entry is not null)
                result.Add(entry);
        }

        return result;
    }

    private static bool IsUsable(ServerEntry entry)
        => entry is not null && entry.Address.Length > 0 && entry.Name.Length > 0;

    private static ServerEntry? ReadEntry(JsonElement item)
    {
        if (item.ValueKind != JsonValueKind.Object)
            return null;

        var address = ReadString(item, "address");
        if (address.Length == 0)
            address = ReadString(item, "ip"); // 兼容只带 ip 字段的旧清单
        if (address.Length == 0)
            return null;

        var name = ReadString(item, "name");
        return new ServerEntry
        {
            Name = name.Length == 0 ? address : name,
            Address = address,
            Favorite = ReadBool(item, "favorite"),
            AddedAt = ReadTime(item, "addedAt") ?? DateTimeOffset.Now,
            LastConnectedAt = ReadTime(item, "lastConnectedAt") ?? default,
            ConnectCount = ReadInt(item, "connectCount"),
        };
    }

    /// <summary>先按原名查，再按不区分大小写查。</summary>
    private static bool TryFind(JsonElement item, string name, out JsonElement value)
    {
        if (item.ValueKind == JsonValueKind.Object)
        {
            if (item.TryGetProperty(name, out value))
                return true;

            foreach (var property in item.EnumerateObject())
            {
                if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
                {
                    value = property.Value;
                    return true;
                }
            }
        }

        value = default;
        return false;
    }

    private static string ReadString(JsonElement item, string name)
        => TryFind(item, name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? ""
            : "";

    private static bool ReadBool(JsonElement item, string name)
        => TryFind(item, name, out var value) && value.ValueKind == JsonValueKind.True;

    private static int ReadInt(JsonElement item, string name)
        => TryFind(item, name, out var value) && value.TryGetInt32(out var parsed) ? parsed : 0;

    private static DateTimeOffset? ReadTime(JsonElement item, string name)
        => TryFind(item, name, out var value) && value.ValueKind == JsonValueKind.String
                                                     && value.TryGetDateTimeOffset(out var parsed)
            ? parsed
            : null;
}

/// <summary>
/// 宽容的 DateTimeOffset 转换器：把 JSON null 读成 default、写 default 成 null。
/// 导出文件里「从未连接」的条目写的是 null，若按严格规则反序列化会整份清单失败，
/// 表现为界面突然「一台服务器都没有」——这里吃掉这个差异。
/// </summary>
internal sealed class LenientDateTimeOffsetConverter : JsonConverter<DateTimeOffset>
{
    /// <inheritdoc />
    public override DateTimeOffset Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Null)
            return default;

        if (reader.TokenType == JsonTokenType.String && reader.TryGetDateTimeOffset(out var value))
            return value;

        if (reader.TokenType is JsonTokenType.StartObject or JsonTokenType.StartArray)
            reader.Skip();

        return default;
    }

    /// <inheritdoc />
    public override void Write(Utf8JsonWriter writer, DateTimeOffset value, JsonSerializerOptions options)
    {
        if (value == default)
            writer.WriteNullValue();
        else
            writer.WriteStringValue(value);
    }
}
