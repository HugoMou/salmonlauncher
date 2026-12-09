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
using System.Text.Json.Serialization;
using SL.Core.Boot;
using SL.Data.Storage;

namespace SL.Core.Capabilities.Executors;

/// <summary>下载队列条目的状态：待传输 → 传输中 → 完成；暂停 / 失败 / 取消是三条旁支。</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum DownloadItemState
{
    /// <summary>已入队，等传输。</summary>
    Pending = 0,

    /// <summary>传输中（由启动流水线推进）。</summary>
    Running,

    /// <summary>已完成。</summary>
    Done,

    /// <summary>失败，可重试。</summary>
    Failed,

    /// <summary>用户暂停。</summary>
    Paused,

    /// <summary>用户取消。</summary>
    Cancelled,
}

/// <summary>下载队列里的一条任务：内存里有实例，落盘时写进 queue.json。</summary>
public sealed class DownloadItem
{
    /// <summary>条目 id（dl.* 的定位键）。</summary>
    public string Id { get; set; } = "";

    /// <summary>显示名。</summary>
    public string Name { get; set; } = "";

    /// <summary>来源类型：url / file / manual。</summary>
    public string Source { get; set; } = "url";

    /// <summary>源地址（url 来源时是 http(s)，file 来源时是本地路径）。</summary>
    public string Url { get; set; } = "";

    /// <summary>目标绝对路径。</summary>
    public string TargetPath { get; set; } = "";

    /// <summary>落盘分类：mods / shaderpacks / resourcepacks / modpacks。</summary>
    public string Kind { get; set; } = "mods";

    /// <summary>状态。</summary>
    public DownloadItemState State { get; set; } = DownloadItemState.Pending;

    /// <summary>优先级：越大越先传输。</summary>
    public int Priority { get; set; } = DownloadPolicy.NormalPriority;

    /// <summary>总字节数；-1 表示未知。</summary>
    public long BytesTotal { get; set; } = -1;

    /// <summary>已接收字节数。</summary>
    public long BytesReceived { get; set; }

    /// <summary>已尝试次数。</summary>
    public int Attempts { get; set; }

    /// <summary>期望的 SHA-1（可空）。</summary>
    public string Sha1 { get; set; } = "";

    /// <summary>最近一次失败原因。</summary>
    public string Error { get; set; } = "";

    /// <summary>入队时间。</summary>
    public DateTimeOffset AddedAt { get; set; } = DateTimeOffset.Now;

    /// <summary>最近一次状态变更时间。</summary>
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.Now;

    /// <summary>状态的中文名（派生字段，不写进 JSON）。</summary>
    [JsonIgnore]
    public string StateText => DownloadQueueStore.StateText(State);

    /// <summary>大小的可读文本（派生字段，不写进 JSON）。</summary>
    [JsonIgnore]
    public string SizeText => RepoAxes.Size(BytesTotal);

    /// <summary>复制一份，避免调用方改到队列内部实例。</summary>
    public DownloadItem Clone() => (DownloadItem)MemberwiseClone();
}

/// <summary>queue.json 的根结构：带版本号，便于以后平滑升级。</summary>
public sealed class DownloadQueueFile
{
    /// <summary>文件结构版本。</summary>
    public int Version { get; set; } = 1;

    /// <summary>队列条目。</summary>
    public List<DownloadItem> Items { get; set; } = new();
}

/// <summary>
/// 队列级策略：限速、并发、校验方式与镜像策略。
/// AppConfig 不在本域可改范围内，因此这些值只存在于内存里，进程退出即失效。
/// </summary>
public static class DownloadPolicy
{
    /// <summary>普通优先级数值。</summary>
    public const int NormalPriority = 10;

    /// <summary>会话级设置的结果后缀。</summary>
    public const string ScopeNote = "（本次会话内生效）";

    private static readonly object Gate = new();

    private static int _speedLimitMib;
    private static int _concurrency = 4;
    private static string _verify = "sha1";
    private static string _mirror = "auto";

    /// <summary>全局限速（MiB/s），0 表示不限。</summary>
    public static int SpeedLimitMib
    {
        get { lock (Gate) return _speedLimitMib; }
    }

    /// <summary>并发数。</summary>
    public static int Concurrency
    {
        get { lock (Gate) return _concurrency; }
    }

    /// <summary>校验方式：sha1 / none。</summary>
    public static string Verify
    {
        get { lock (Gate) return _verify; }
    }

    /// <summary>镜像策略：auto / official / bmclapi。</summary>
    public static string Mirror
    {
        get { lock (Gate) return _mirror; }
    }

    /// <summary>写入限速（夹在 0-100 MiB/s）。</summary>
    public static void SetSpeedLimit(int mib)
    {
        lock (Gate)
        {
            _speedLimitMib = Math.Clamp(mib, 0, 100);
        }
    }

    /// <summary>写入并发数（夹在 1-16）。</summary>
    public static void SetConcurrency(int value)
    {
        lock (Gate)
        {
            _concurrency = Math.Clamp(value, 1, 16);
        }
    }

    /// <summary>写入校验方式。</summary>
    public static void SetVerify(string value)
    {
        lock (Gate)
        {
            _verify = value;
        }
    }

    /// <summary>写入镜像策略。</summary>
    public static void SetMirror(string value)
    {
        lock (Gate)
        {
            _mirror = value;
        }
    }
}

/// <summary>
/// 下载队列的唯一落盘入口：内存实现 + queue.json 持久化（先写临时文件再整体替换）。
/// 读改写全在进程内串行，避免两个页面同时入队时互相覆盖。
/// 队列只记录“要传什么、传到哪、传到哪一步”，真实传输由启动流水线与 repo.install 执行。
/// </summary>
public static class DownloadQueueStore
{
    private const string FileName = "queue.json";

    private static readonly object Gate = new();

    private static List<DownloadItem>? _items;

    /// <summary>队列文件路径：&lt;数据目录&gt;\downloads\queue.json。</summary>
    public static string FilePath => Path.Combine(Runtime.Root, "downloads", FileName);

    /// <summary>当前队列快照（复制一份，调用方可随意读取）。</summary>
    public static IReadOnlyList<DownloadItem> Snapshot()
    {
        lock (Gate)
        {
            return LoadLocked().Select(item => item.Clone()).ToList();
        }
    }

    /// <summary>在锁内完成「读 → 改 → 写」：只有变更函数返回成功才落盘。</summary>
    public static CapabilityResult Mutate(Func<List<DownloadItem>, CapabilityResult> change)
        => Mutate(change, persist: true);

    /// <summary>
    /// 在锁内完成「读 → 改 → 写」；persist=false 时只改内存，不碰 queue.json
    /// （演练式操作：先看效果，确认后再落盘）。
    /// </summary>
    public static CapabilityResult Mutate(Func<List<DownloadItem>, CapabilityResult> change, bool persist)
    {
        lock (Gate)
        {
            var items = LoadLocked().Select(item => item.Clone()).ToList();
            var result = change(items);
            if (!result.Ok)
                return result;

            Prune(items);

            if (persist)
            {
                try
                {
                    AtomicJsonFile.Save(FilePath, new DownloadQueueFile { Version = 1, Items = items });
                }
                catch (Exception ex)
                {
                    return CapabilityResult.Fail("DL_WRITE_FAILED", "写入下载队列失败：" + ex.Message);
                }
            }

            _items = items;
            return result;
        }
    }

    /// <summary>状态的中文名。</summary>
    public static string StateText(DownloadItemState state) => state switch
    {
        DownloadItemState.Pending => "待传输",
        DownloadItemState.Running => "传输中",
        DownloadItemState.Done => "已完成",
        DownloadItemState.Failed => "失败",
        DownloadItemState.Paused => "已暂停",
        _ => "已取消",
    };

    /// <summary>把界面 / 命令行传进来的状态名解析成枚举；无法识别返回 null。</summary>
    public static DownloadItemState? ParseState(string raw) => raw.ToLowerInvariant() switch
    {
        "pending" or "queued" => DownloadItemState.Pending,
        "running" or "active" => DownloadItemState.Running,
        "done" or "completed" => DownloadItemState.Done,
        "failed" => DownloadItemState.Failed,
        "paused" => DownloadItemState.Paused,
        "cancelled" or "canceled" => DownloadItemState.Cancelled,
        _ => null,
    };

    /// <summary>新条目 id：dl- 加 8 位随机串。</summary>
    public static string NewId() => "dl-" + Guid.NewGuid().ToString("N")[..8];

    /// <summary>按 id 查找（不区分大小写）。</summary>
    public static DownloadItem? Find(List<DownloadItem> items, string id)
        => items.FirstOrDefault(item => string.Equals(item.Id, id, StringComparison.OrdinalIgnoreCase));

    /// <summary>去掉重复 id 与空条目，并按优先级、入队时间排好序再落盘。</summary>
    private static void Prune(List<DownloadItem> items)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        items.RemoveAll(item =>
        {
            if (item.Id.Length == 0)
                item.Id = NewId();
            if (item.Name.Length == 0)
                item.Name = item.Url;
            return !seen.Add(item.Id);
        });

        items.Sort((left, right) =>
        {
            var byPriority = right.Priority.CompareTo(left.Priority);
            return byPriority != 0 ? byPriority : left.AddedAt.CompareTo(right.AddedAt);
        });
    }

    private static List<DownloadItem> LoadLocked()
    {
        if (_items is not null)
            return _items;

        var file = AtomicJsonFile.Load<DownloadQueueFile>(FilePath);
        _items = file.Items is null ? new List<DownloadItem>() : file.Items.Where(item => item is not null).ToList();
        return _items;
    }
}
