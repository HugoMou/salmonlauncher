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
using SL.Data.Storage;

namespace SL.Core.Capabilities.Executors;

/// <summary>
/// 任务状态常量。状态以字符串进快照：以后加状态也不会让旧快照反序列化失败，
/// 界面上还能把读取到的未知状态原样显示出来。
/// </summary>
public static class TaskQueueStates
{
    /// <summary>等待调度。</summary>
    public const string Pending = "pending";

    /// <summary>正在运行。</summary>
    public const string Running = "running";

    /// <summary>已完成。</summary>
    public const string Done = "done";

    /// <summary>已失败。</summary>
    public const string Failed = "failed";

    /// <summary>已暂停（用户或配额导致）。</summary>
    public const string Paused = "paused";

    /// <summary>已取消。</summary>
    public const string Cancelled = "cancelled";

    /// <summary>被前置任务阻塞。</summary>
    public const string Blocked = "blocked";

    /// <summary>状态名 → 中文标签（未知状态原样返回，界面不会显示空白）。</summary>
    public static string Label(string state) => state switch
    {
        Pending => "等待",
        Running => "运行中",
        Done => "完成",
        Failed => "失败",
        Paused => "已暂停",
        Cancelled => "已取消",
        Blocked => "阻塞",
        _ => state,
    };

    /// <summary>是否为已知状态（导入时的严格校验用）。</summary>
    public static bool IsKnown(string state)
        => state is Pending or Running or Done or Failed or Paused or Cancelled or Blocked;
}

/// <summary>
/// 队列里的一条后台任务。字段刻意保持扁平：下载、安装、修复、启动预热共用同一种结构，
/// 调度器只看 state / priority / attempts，不看具体业务。
/// </summary>
public sealed class TaskQueueItem
{
    /// <summary>任务 id（入队时生成，界面与命令行都用它定位）。</summary>
    public string Id { get; set; } = "";

    /// <summary>标题（同一队列内用于查重）。</summary>
    public string Title { get; set; } = "";

    /// <summary>任务类型：download / install / repair / launch。</summary>
    public string Kind { get; set; } = "download";

    /// <summary>当前状态，取值见 <see cref="TaskQueueStates"/>。</summary>
    public string State { get; set; } = TaskQueueStates.Pending;

    /// <summary>优先级，10（最低）~100（最高）。</summary>
    public int Priority { get; set; } = 50;

    /// <summary>已尝试次数。</summary>
    public int Attempts { get; set; }

    /// <summary>允许的最大尝试次数。</summary>
    public int MaxAttempts { get; set; } = 3;

    /// <summary>所属分组（同一次安装流程投递的任务共用一个分组）。</summary>
    public string Group { get; set; } = "default";

    /// <summary>是否占住调度槽（暂停时保留位置）。</summary>
    public bool Sticky { get; set; }

    /// <summary>备注：暂停原因、退避计划、导入来源等。</summary>
    public string Note { get; set; } = "";

    /// <summary>最早可运行时间（重试退避用）；default 表示立即可运行。</summary>
    public DateTimeOffset NotBefore { get; set; }

    /// <summary>入队时间。</summary>
    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>最近一次状态变更时间。</summary>
    public DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>任务历史上的一条事件：入队、暂停、重试、完成、清理都留痕。</summary>
public sealed class TaskQueueEvent
{
    /// <summary>关联任务 id（任务被清掉后仍然保留，历史可追溯）。</summary>
    public string TaskId { get; set; } = "";

    /// <summary>事件名：enqueue / pause / resume / cancel / retry / clear / prune / import。</summary>
    public string Event { get; set; } = "";

    /// <summary>事件详情（原因、参数摘要）。</summary>
    public string Detail { get; set; } = "";

    /// <summary>发生时间。</summary>
    public DateTimeOffset At { get; set; }
}

/// <summary>队列调度参数：并发与限速。由 task.concurrency / task.rateLimit 维护。</summary>
public sealed class TaskQueueSettings
{
    /// <summary>全局并发上限。</summary>
    public int Concurrency { get; set; } = 2;

    /// <summary>并发值的来源：auto（按 CPU 推断）/ fixed（固定）/ derive（按待运行量推断）。</summary>
    public string ConcurrencyMode { get; set; } = "auto";

    /// <summary>分组并发上限，键为分组名。</summary>
    public Dictionary<string, int> GroupLimits { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>全局限速：每分钟允许派发的任务数。</summary>
    public int RatePerMinute { get; set; } = 60;

    /// <summary>限速单位：perSecond / perMinute / perHour。</summary>
    public string RateUnit { get; set; } = "perMinute";

    /// <summary>超限策略：block（阻塞等待）/ delay（推迟）/ drop（丢弃）。</summary>
    public string RateMode { get; set; } = "delay";

    /// <summary>是否允许突发（桶容量翻倍）。</summary>
    public bool Burst { get; set; }

    /// <summary>分组限速，键为分组名，值为每分钟次数。</summary>
    public Dictionary<string, int> GroupRates { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

/// <summary>tasks/queue.json 的根结构：带版本号，便于以后平滑升级。</summary>
public sealed class TaskQueueBook
{
    /// <summary>文件结构版本。</summary>
    public int Version { get; set; } = 1;

    /// <summary>队列条目。</summary>
    public List<TaskQueueItem> Items { get; set; } = new();

    /// <summary>历史事件。</summary>
    public List<TaskQueueEvent> Events { get; set; } = new();

    /// <summary>调度参数。</summary>
    public TaskQueueSettings Settings { get; set; } = new();
}

/// <summary>
/// 任务队列的唯一落盘入口：内存队列 + tasks/queue.json 快照。
/// 复用 SL.Data 的原子 JSON（先写临时文件再整体替换），进程崩溃不会留下半个快照。
/// 「会话视图」是另一份只存在内存里的队列，persist=false 的任务放这里，关掉启动器就没了。
/// </summary>
public static class TaskQueueStore
{
    /// <summary>单个快照最多保留多少条历史事件，超出后从最旧的开始丢。</summary>
    public const int MaxEvents = 2000;

    private static readonly object Gate = new();

    private static readonly JsonSerializerOptions PrettyOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private static readonly JsonSerializerOptions CompactOptions = new()
    {
        WriteIndented = false,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private static TaskQueueBook? _session;
    private static int _sequence;

    /// <summary>队列数据目录。</summary>
    public static string Dir => Path.Combine(Boot.Runtime.Root, "tasks");

    /// <summary>落盘快照路径。</summary>
    public static string SnapshotFile => Path.Combine(Dir, "queue.json");

    /// <summary>导出目录。</summary>
    public static string ExportDir => Path.Combine(Dir, "exports");

    /// <summary>导入投递目录（命令行把文件放这里就会被 task.import 捡到）。</summary>
    public static string ImportDir => Path.Combine(Dir, "imports");

    /// <summary>归档目录（清理前留底）。</summary>
    public static string ArchiveDir => Path.Combine(Dir, "archive");

    /// <summary>时间戳：导出文件名与归档文件名共用。</summary>
    public static string Stamp()
        => DateTimeOffset.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);

    /// <summary>生成一个新的任务 id（时间 + 自增 + 随机后缀，重启后也不会撞）。</summary>
    public static string NewId()
    {
        var sequence = Interlocked.Increment(ref _sequence);
        var random = Guid.NewGuid().ToString("N")[..4];
        return "t-" + DateTimeOffset.Now.ToString("yyMMdd-HHmmss", CultureInfo.InvariantCulture)
                    + "-" + sequence.ToString("D3", CultureInfo.InvariantCulture)
                    + "-" + random;
    }

    /// <summary>读取磁盘快照；文件缺失或损坏都返回空队列（界面照常显示空态，不抛异常）。</summary>
    public static TaskQueueBook Load() => Normalize(AtomicJsonFile.Load<TaskQueueBook>(SnapshotFile));

    /// <summary>手改过的快照可能把某个数组写成 null：读进来先补齐，后续代码不必到处判空。</summary>
    private static TaskQueueBook Normalize(TaskQueueBook book)
    {
        book.Items ??= new List<TaskQueueItem>();
        book.Events ??= new List<TaskQueueEvent>();
        book.Settings ??= new TaskQueueSettings();
        book.Settings.GroupLimits ??= new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        book.Settings.GroupRates ??= new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        return book;
    }

    /// <summary>会话队列：第一次访问时从磁盘快照复制一份，之后独立演进，不落盘。</summary>
    public static TaskQueueBook Session
    {
        get
        {
            lock (Gate)
            {
                _session ??= Clone(Load());
                return _session;
            }
        }
    }

    /// <summary>把快照整体写入磁盘（原子替换）。</summary>
    public static void Save(TaskQueueBook book)
    {
        ArgumentNullException.ThrowIfNull(book);
        book.Version = 1;
        TrimEvents(book);
        AtomicJsonFile.Save(SnapshotFile, book);
    }

    /// <summary>读取磁盘队列；<paramref name="seed"/> 为 true 且队列全空时补一份示例任务，界面首次打开就有内容。</summary>
    public static TaskQueueBook DiskBook(bool seed)
    {
        var book = Load();
        if (!seed)
            return book;

        if (book.Items.Count > 0 || book.Events.Count > 0)
            return book;

        Seed(book);
        try
        {
            Save(book);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // 示例任务写不进去不影响本次读取：内存里的队列照常可用
        }

        return book;
    }

    /// <summary>深拷贝一份队列（演练模式修改副本，绝不碰真实内存队列）。</summary>
    public static TaskQueueBook Clone(TaskQueueBook book)
    {
        ArgumentNullException.ThrowIfNull(book);
        return new TaskQueueBook
        {
            Version = book.Version,
            Items = book.Items.Select(Copy).ToList(),
            Events = book.Events.Select(Copy).ToList(),
            Settings = Copy(book.Settings),
        };
    }

    /// <summary>按作用域取任务视图：persist（磁盘）/ session（本次会话）/ both（合并，磁盘优先）。</summary>
    public static List<TaskQueueItem> ViewItems(string scope, bool seed)
    {
        if (scope == "session")
            return Session.Items.Select(Copy).ToList();

        if (scope == "both")
        {
            var merged = new Dictionary<string, TaskQueueItem>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in Session.Items)
                merged[item.Id] = Copy(item);
            foreach (var item in DiskBook(seed).Items)
                merged[item.Id] = Copy(item);
            return merged.Values.ToList();
        }

        return DiskBook(seed).Items.Select(Copy).ToList();
    }

    /// <summary>按作用域取历史视图。</summary>
    public static List<TaskQueueEvent> ViewEvents(string scope, bool seed)
    {
        if (scope == "session")
            return Session.Events.Select(Copy).ToList();

        if (scope == "both")
        {
            var all = new List<TaskQueueEvent>();
            all.AddRange(DiskBook(seed).Events.Select(Copy));
            all.AddRange(Session.Events.Select(Copy));
            return all.OrderByDescending(evt => evt.At).ToList();
        }

        return DiskBook(seed).Events.Select(Copy).ToList();
    }

    /// <summary>排序：fifo / lifo / priority。</summary>
    public static List<TaskQueueItem> Sort(IEnumerable<TaskQueueItem> items, string order)
    {
        ArgumentNullException.ThrowIfNull(items);
        return order switch
        {
            "lifo" => items.OrderByDescending(item => item.CreatedAt)
                           .ThenBy(item => item.Id, StringComparer.Ordinal)
                           .ToList(),
            "priority" => items.OrderByDescending(item => item.Priority)
                               .ThenBy(item => item.CreatedAt)
                               .ToList(),
            _ => items.OrderBy(item => item.CreatedAt)
                      .ThenBy(item => item.Id, StringComparer.Ordinal)
                      .ToList(),
        };
    }

    /// <summary>状态过滤：state 为空或 all 表示全部。</summary>
    public static bool MatchState(TaskQueueItem item, string state)
    {
        ArgumentNullException.ThrowIfNull(item);
        return state.Length == 0
               || state.Equals("all", StringComparison.OrdinalIgnoreCase)
               || item.State.Equals(state, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>窗口起点；all 返回 null 表示不限制。</summary>
    public static DateTimeOffset? WindowStart(string window) => window switch
    {
        "lastHour" => DateTimeOffset.Now.AddHours(-1),
        "lastDay" => DateTimeOffset.Now.AddDays(-1),
        "lastWeek" => DateTimeOffset.Now.AddDays(-7),
        "lastMonth" => DateTimeOffset.Now.AddDays(-30),
        _ => null,
    };

    /// <summary>优先级名 → 数值。</summary>
    public static int PriorityOf(string name) => name switch
    {
        "low" => 20,
        "high" => 80,
        "urgent" => 100,
        _ => 50,
    };

    /// <summary>优先级数值 → 名称（取最近的档位）。</summary>
    public static string PriorityName(int value) => value switch
    {
        <= 20 => "low",
        >= 100 => "urgent",
        >= 80 => "high",
        _ => "normal",
    };

    /// <summary>优先级再上一档，封顶 urgent。</summary>
    public static int Bump(int value) => value switch
    {
        <= 20 => 50,
        <= 50 => 80,
        <= 80 => 100,
        _ => 100,
    };

    /// <summary>一行摘要：id 状态 优先级 标题。</summary>
    public static string Row(TaskQueueItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        return item.Id + " [" + TaskQueueStates.Label(item.State) + "/" + PriorityName(item.Priority) + "] " + item.Title;
    }

    /// <summary>一行明细：带分组、尝试次数与备注。</summary>
    public static string Detail(TaskQueueItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        var text = Row(item) + "（" + item.Group + "，尝试 " + item.Attempts + "/" + item.MaxAttempts;
        if (item.Note.Length > 0)
            text += "，" + item.Note;
        if (item.NotBefore != default)
            text += "，最早 " + item.NotBefore.ToLocalTime().ToString("MM-dd HH:mm", CultureInfo.InvariantCulture);
        return text + "）";
    }

    /// <summary>记一条历史事件（超上限时丢掉最旧的）。</summary>
    public static void Record(TaskQueueBook book, string taskId, string evt, string detail)
    {
        ArgumentNullException.ThrowIfNull(book);
        book.Events.Add(new TaskQueueEvent
        {
            TaskId = taskId,
            Event = evt,
            Detail = detail,
            At = DateTimeOffset.Now,
        });
        TrimEvents(book);
    }

    /// <summary>状态计数（按出现顺序：固定 7 个已知状态在前）。</summary>
    public static List<KeyValuePair<string, int>> StateCounts(IEnumerable<TaskQueueItem> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in items)
            counts[item.State] = counts.TryGetValue(item.State, out var value) ? value + 1 : 1;

        var ordered = new List<KeyValuePair<string, int>>();
        foreach (var state in new[]
                 {
                     TaskQueueStates.Pending, TaskQueueStates.Running, TaskQueueStates.Done,
                     TaskQueueStates.Failed, TaskQueueStates.Paused, TaskQueueStates.Cancelled,
                     TaskQueueStates.Blocked,
                 })
        {
            if (counts.TryGetValue(state, out var count))
            {
                ordered.Add(new KeyValuePair<string, int>(state, count));
                counts.Remove(state);
            }
        }

        foreach (var pair in counts.OrderBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase))
            ordered.Add(new KeyValuePair<string, int>(pair.Key, pair.Value));

        return ordered;
    }

    /// <summary>把计数拼成「等待 3 / 运行中 1」这样的中文摘要。</summary>
    public static string CountsText(IEnumerable<KeyValuePair<string, int>> counts)
    {
        ArgumentNullException.ThrowIfNull(counts);
        var parts = counts.Select(pair => TaskQueueStates.Label(pair.Key) + " " + pair.Value.ToString(CultureInfo.InvariantCulture));
        return string.Join(" / ", parts);
    }

    /// <summary>序列化：报文里用的紧凑 JSON 与落盘用的缩进 JSON 共用一套选项。</summary>
    public static string Json(object value, bool indented = false)
        => JsonSerializer.Serialize(value, indented ? PrettyOptions : CompactOptions);

    /// <summary>尽力删除一个文件（归档失败不阻断主流程）。</summary>
    public static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // 忽略：占用中的归档文件下次清理还会被捡到
        }
    }

    /// <summary>取目录下最新修改的文件；目录不存在返回 null。</summary>
    public static string? NewestFile(string dir, string pattern)
    {
        try
        {
            if (!Directory.Exists(dir))
                return null;

            return Directory.EnumerateFiles(dir, pattern)
                .Select(path => new FileInfo(path))
                .OrderByDescending(info => info.LastWriteTimeUtc)
                .Select(info => info.FullName)
                .FirstOrDefault();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    // ------------------------------------------------------------ 内部

    private static void TrimEvents(TaskQueueBook book)
    {
        if (book.Events.Count > MaxEvents)
            book.Events.RemoveRange(0, book.Events.Count - MaxEvents);
    }

    private static TaskQueueItem Copy(TaskQueueItem item) => new()
    {
        Id = item.Id,
        Title = item.Title,
        Kind = item.Kind,
        State = item.State,
        Priority = item.Priority,
        Attempts = item.Attempts,
        MaxAttempts = item.MaxAttempts,
        Group = item.Group,
        Sticky = item.Sticky,
        Note = item.Note,
        NotBefore = item.NotBefore,
        CreatedAt = item.CreatedAt,
        UpdatedAt = item.UpdatedAt,
    };

    private static TaskQueueEvent Copy(TaskQueueEvent evt) => new()
    {
        TaskId = evt.TaskId,
        Event = evt.Event,
        Detail = evt.Detail,
        At = evt.At,
    };

    private static TaskQueueSettings Copy(TaskQueueSettings settings) => new()
    {
        Concurrency = settings.Concurrency,
        ConcurrencyMode = settings.ConcurrencyMode,
        GroupLimits = new Dictionary<string, int>(settings.GroupLimits, StringComparer.OrdinalIgnoreCase),
        RatePerMinute = settings.RatePerMinute,
        RateUnit = settings.RateUnit,
        RateMode = settings.RateMode,
        Burst = settings.Burst,
        GroupRates = new Dictionary<string, int>(settings.GroupRates, StringComparer.OrdinalIgnoreCase),
    };

    /// <summary>首次运行补一份示例队列：让界面一打开就能看到真实的排队/暂停/失败形态。</summary>
    private static void Seed(TaskQueueBook book)
    {
        var now = DateTimeOffset.Now;

        var download = new TaskQueueItem
        {
            Id = NewId(),
            Title = "示例：下载 1.21.4 客户端",
            Kind = "download",
            State = TaskQueueStates.Done,
            Priority = 50,
            Attempts = 1,
            MaxAttempts = 3,
            Group = "io",
            Note = "首次运行自动生成的示例任务",
            CreatedAt = now.AddHours(-5),
            UpdatedAt = now.AddHours(-5).AddMinutes(4),
        };

        var assets = new TaskQueueItem
        {
            Id = NewId(),
            Title = "示例：校验资源索引",
            Kind = "repair",
            State = TaskQueueStates.Failed,
            Priority = 50,
            Attempts = 3,
            MaxAttempts = 3,
            Group = "repair",
            Note = "网络超时（示例）",
            CreatedAt = now.AddHours(-4),
            UpdatedAt = now.AddHours(-3),
        };

        var loader = new TaskQueueItem
        {
            Id = NewId(),
            Title = "示例：安装 Fabric 加载器",
            Kind = "install",
            State = TaskQueueStates.Pending,
            Priority = 80,
            Attempts = 0,
            MaxAttempts = 3,
            Group = "content",
            Note = "等待并发槽（示例）",
            CreatedAt = now.AddMinutes(-40),
            UpdatedAt = now.AddMinutes(-40),
        };

        var preheat = new TaskQueueItem
        {
            Id = NewId(),
            Title = "示例：预热启动实例",
            Kind = "launch",
            State = TaskQueueStates.Paused,
            Priority = 20,
            Attempts = 0,
            MaxAttempts = 2,
            Group = "play",
            Note = "用户暂停（示例）",
            CreatedAt = now.AddMinutes(-20),
            UpdatedAt = now.AddMinutes(-10),
        };

        book.Items.AddRange(new[] { download, assets, loader, preheat });

        book.Events.Add(new TaskQueueEvent
        {
            TaskId = download.Id, Event = "enqueue", Detail = "download/normal", At = now.AddHours(-5),
        });
        book.Events.Add(new TaskQueueEvent
        {
            TaskId = download.Id, Event = "done", Detail = "已下载 1.21.4 客户端", At = now.AddHours(-5).AddMinutes(4),
        });
        book.Events.Add(new TaskQueueEvent
        {
            TaskId = assets.Id, Event = "enqueue", Detail = "repair/normal", At = now.AddHours(-4),
        });
        book.Events.Add(new TaskQueueEvent
        {
            TaskId = assets.Id, Event = "failed", Detail = "网络超时，已达最大尝试次数", At = now.AddHours(-3),
        });
        book.Events.Add(new TaskQueueEvent
        {
            TaskId = loader.Id, Event = "enqueue", Detail = "install/high", At = now.AddMinutes(-40),
        });
        book.Events.Add(new TaskQueueEvent
        {
            TaskId = preheat.Id, Event = "pause", Detail = "user", At = now.AddMinutes(-10),
        });
    }
}
