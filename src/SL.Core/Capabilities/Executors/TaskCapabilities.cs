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
using System.Text.Json;
using SL.Core.Logging;

namespace SL.Core.Capabilities.Executors;

/// <summary>
/// 任务队列域执行器：入队、排队、暂停、重试、清理、并发与限速、统计、历史、导入导出。
/// 队列本体在内存里，快照写在 &lt;数据目录&gt;\tasks\queue.json；演练模式（DryRun）只算不写。
/// </summary>
public sealed class TaskCapabilities : IExecutor
{
    /// <inheritdoc />
    public string Group => "tasks";

    /// <inheritdoc />
    public IEnumerable<CapabilityDescriptor> Describe()
    {
        yield return new CapabilityDescriptor(
            "task.enqueue",
            Group,
            "任务入队",
            "把一批后台任务（下载 / 安装 / 修复 / 启动预热）投递到本地任务队列，可选只排本次会话或写入落盘快照。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Choice("kind", new[] { "download", "install", "repair", "launch" }, "download", "任务类型"),
                CapabilityParam.Choice("priority", new[] { "low", "normal", "high" }, "normal", "优先级档位"),
                CapabilityParam.Bool("persist", true, "写入落盘快照（false = 只排本次会话内存）"),
                CapabilityParam.Choice("dedupe", new[] { "skip", "replace" }, "skip", "遇到同名待运行任务时：跳过或替换"),
                CapabilityParam.Bool("force", false, "忽略同名查重，强制入队"),
                CapabilityParam.Text("title", false, "任务标题（留空按类型生成）"),
                CapabilityParam.Integer("count", "1", "入队条数（1~50）"),
            });

        yield return new CapabilityDescriptor(
            "task.list",
            Group,
            "任务清单",
            "按状态列出队列里的任务，可选排序方式、输出格式与数据作用域（会话队列 / 落盘快照 / 两者合并）。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Choice("state", new[] { "pending", "running", "done", "failed", "all" }, "pending", "只看哪个状态"),
                CapabilityParam.Choice("order", new[] { "fifo", "lifo", "priority" }, "fifo", "排序方式"),
                CapabilityParam.Choice("format", new[] { "txt", "json", "md" }, "txt", "输出格式"),
                CapabilityParam.Choice("scope", new[] { "session", "persist", "both" }, "persist", "数据作用域"),
                CapabilityParam.Bool("compact", false, "紧凑输出（只列 5 条、单行摘要）"),
            });

        yield return new CapabilityDescriptor(
            "task.pause",
            Group,
            "暂停任务",
            "把等待中 / 运行中的任务挂起，记录暂停原因，可选是否保留调度槽。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Choice("scope", new[] { "one", "group", "all" }, "all", "作用范围：单个 / 分组 / 全部"),
                CapabilityParam.Choice("reason", new[] { "user", "quota", "error" }, "user", "暂停原因"),
                CapabilityParam.Bool("keepSlot", false, "保留调度槽（恢复时优先占位）"),
                CapabilityParam.Bool("notify", true, "写入应用日志（通知）"),
                CapabilityParam.Choice("state", new[] { "pending", "running", "mixed" }, "mixed", "暂停哪些状态"),
                CapabilityParam.Text("id", false, "任务 id（scope=one 时必填）"),
                CapabilityParam.Text("group", false, "分组名（scope=group 时使用，默认 default）"),
            });

        yield return new CapabilityDescriptor(
            "task.resume",
            Group,
            "恢复任务",
            "把已暂停 / 阻塞的任务放回等待队列，可按指定顺序恢复，可选重置尝试次数或提升优先级。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Choice("scope", new[] { "one", "group", "all" }, "all", "作用范围：单个 / 分组 / 全部"),
                CapabilityParam.Choice("order", new[] { "fifo", "lifo", "priority" }, "priority", "恢复顺序"),
                CapabilityParam.Bool("recheck", false, "恢复时重置尝试次数"),
                CapabilityParam.Bool("boost", false, "恢复时把优先级提升一档"),
                CapabilityParam.Choice("state", new[] { "paused", "blocked", "all" }, "paused", "恢复哪些状态"),
                CapabilityParam.Text("id", false, "任务 id（scope=one 时必填）"),
                CapabilityParam.Text("group", false, "分组名（scope=group 时使用）"),
            });

        yield return new CapabilityDescriptor(
            "task.cancel",
            Group,
            "取消任务",
            "取消队列里的任务，并决定条目是保留为已取消、直接移除，还是先归档再移除。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Choice("scope", new[] { "one", "group", "all" }, "group", "作用范围：单个 / 分组 / 全部"),
                CapabilityParam.Choice("purge", new[] { "keep", "drop", "archive" }, "keep", "取消后如何处理条目"),
                CapabilityParam.Bool("cascade", false, "连同分组的其它任务一起取消"),
                CapabilityParam.Bool("notify", true, "写入应用日志（通知）"),
                CapabilityParam.Bool("force", false, "连已完成的任务也标记为取消"),
                CapabilityParam.Text("id", false, "任务 id（scope=one 时必填）"),
                CapabilityParam.Text("group", false, "分组名（scope=group 时使用）"),
            });

        yield return new CapabilityDescriptor(
            "task.retry",
            Group,
            "重试任务",
            "把失败或已取消的任务放回队列，设置最大尝试次数与退避策略。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Choice("scope", new[] { "one", "failed", "all" }, "failed", "重试范围"),
                CapabilityParam.Choice("backoff", new[] { "none", "linear", "exponential" }, "linear", "退避策略"),
                CapabilityParam.Choice("attempts", new[] { "1", "3", "5" }, "3", "最大尝试次数"),
                CapabilityParam.Bool("resetHistory", false, "重置已有尝试计数"),
                CapabilityParam.Bool("cascade", false, "连同分组的失败任务一起重试"),
                CapabilityParam.Text("id", false, "任务 id（scope=one 时必填）"),
                CapabilityParam.Text("group", false, "分组名（cascade 时限定分组）"),
            });

        yield return new CapabilityDescriptor(
            "task.clear",
            Group,
            "清空任务",
            "按状态移除队列条目，可先归档留底，也可保留最近一小时刚完成的记录。",
            CapabilityRisk.Destructive,
            new[]
            {
                CapabilityParam.Choice("state", new[] { "done", "failed", "cancelled", "all" }, "done", "清理哪个状态"),
                CapabilityParam.Choice("scope", new[] { "session", "persist", "both" }, "persist", "清理哪个作用域"),
                CapabilityParam.Bool("archive", true, "清理前写入归档文件"),
                CapabilityParam.Bool("keepRecent", true, "保留最近一小时完成的条目"),
                CapabilityParam.Bool("notify", true, "写入应用日志（通知）"),
            });

        yield return new CapabilityDescriptor(
            "task.priority",
            Group,
            "调整优先级",
            "设置、提升或归一化任务优先级；归一化会把当前顺序均分到 10~100，便于长期排队不失衡。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Choice("mode", new[] { "set", "bump", "normalize" }, "bump", "调整方式"),
                CapabilityParam.Choice("priority", new[] { "low", "normal", "high", "urgent" }, "high", "目标优先级档位"),
                CapabilityParam.Choice("scope", new[] { "one", "group", "all" }, "group", "作用范围"),
                CapabilityParam.Bool("sticky", false, "同时把任务标记为占槽任务"),
                CapabilityParam.Bool("notify", true, "写入应用日志（通知）"),
                CapabilityParam.Text("id", false, "任务 id（scope=one 时必填）"),
                CapabilityParam.Text("group", false, "分组名（scope=group 时使用）"),
            });

        yield return new CapabilityDescriptor(
            "task.concurrency",
            Group,
            "并发上限",
            "设置调度器同时运行的任务数：按 CPU 推断、固定值或按待运行量推断，可作用于全局或单个分组。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Choice("mode", new[] { "auto", "fixed", "derive" }, "auto", "并发值来源"),
                CapabilityParam.Choice("scope", new[] { "global", "group", "all" }, "global", "作用范围"),
                CapabilityParam.Bool("burst", false, "允许突发（临时翻倍）"),
                CapabilityParam.Choice("clamp", new[] { "1", "2", "4" }, "2", "固定模式下的并发数"),
                CapabilityParam.Bool("persist", true, "写入落盘快照"),
                CapabilityParam.Text("group", false, "分组名（scope 含分组时使用）"),
            });

        yield return new CapabilityDescriptor(
            "task.rateLimit",
            Group,
            "任务限速",
            "限制单位时间内派发的任务数，超限可阻塞、推迟或丢弃，可作用于全局或单个分组。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Choice("unit", new[] { "perSecond", "perMinute", "perHour" }, "perMinute", "限速单位"),
                CapabilityParam.Choice("mode", new[] { "block", "delay", "drop" }, "delay", "超限策略"),
                CapabilityParam.Choice("scope", new[] { "global", "group", "all" }, "global", "作用范围"),
                CapabilityParam.Bool("burst", false, "允许突发（桶容量翻倍）"),
                CapabilityParam.Bool("persist", true, "写入落盘快照"),
                CapabilityParam.Integer("rate", "60", "每个单位允许的次数"),
                CapabilityParam.Text("group", false, "分组名（scope 含分组时使用）"),
            });

        yield return new CapabilityDescriptor(
            "task.stats",
            Group,
            "队列统计",
            "按状态 / 类型 / 优先级汇总队列，给出平均尝试次数与失败率，可限定时间窗口。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Choice("window", new[] { "lastHour", "lastDay", "lastWeek", "all" }, "all", "统计时间窗口"),
                CapabilityParam.Choice("by", new[] { "state", "kind", "priority" }, "state", "汇总维度"),
                CapabilityParam.Choice("format", new[] { "txt", "json", "md" }, "txt", "输出格式"),
                CapabilityParam.Choice("scope", new[] { "session", "persist", "both" }, "persist", "数据作用域"),
                CapabilityParam.Bool("compact", false, "紧凑输出"),
            });

        yield return new CapabilityDescriptor(
            "task.history",
            Group,
            "任务历史",
            "读取任务事件流水（入队、暂停、重试、完成、清理），可按时间窗口与状态筛选，输出 txt / json / csv。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Choice("window", new[] { "lastDay", "lastWeek", "lastMonth", "all" }, "lastWeek", "时间窗口"),
                CapabilityParam.Choice("state", new[] { "done", "failed", "cancelled", "all" }, "all", "按任务状态筛选"),
                CapabilityParam.Choice("format", new[] { "txt", "json", "csv" }, "txt", "输出格式"),
                CapabilityParam.Choice("limit", new[] { "20", "50", "200" }, "20", "最多显示条数"),
                CapabilityParam.Bool("verbose", false, "显示事件详情"),
            });

        yield return new CapabilityDescriptor(
            "task.export",
            Group,
            "导出任务",
            "把队列（可选带上历史）导出成 json / csv / md 文件，写在 tasks/exports 下。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Choice("format", new[] { "json", "csv", "md" }, "json", "导出格式"),
                CapabilityParam.Choice("scope", new[] { "session", "persist", "both" }, "persist", "导出哪个作用域"),
                CapabilityParam.Choice("filter", new[] { "all", "done", "failed" }, "all", "只导出哪些任务"),
                CapabilityParam.Bool("pretty", true, "JSON 缩进输出"),
                CapabilityParam.Bool("includeHistory", true, "附带历史事件"),
            });

        yield return new CapabilityDescriptor(
            "task.import",
            Group,
            "导入任务",
            "从 tasks/imports 下的 JSON 文件导入任务，可合并、替换或追加，并对冲突与非法字段分别处理。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Choice("mode", new[] { "merge", "replace", "append" }, "merge", "导入方式"),
                CapabilityParam.Choice("onConflict", new[] { "skip", "replace", "rename" }, "skip", "冲突处理"),
                CapabilityParam.Choice("validate", new[] { "strict", "loose" }, "strict", "校验强度"),
                CapabilityParam.Choice("dedupe", new[] { "byId", "byTitle" }, "byId", "冲突判定依据"),
                CapabilityParam.Bool("notify", true, "写入应用日志（通知）"),
                CapabilityParam.Text("path", false, "导入文件路径（留空=取 tasks/imports 下最新的 json）"),
            });

        yield return new CapabilityDescriptor(
            "task.prune",
            Group,
            "清理历史",
            "按时间裁剪完成/失败/取消的任务与历史事件，可先归档留底。",
            CapabilityRisk.Destructive,
            new[]
            {
                CapabilityParam.Choice("prune", new[] { "olderThan7", "olderThan30", "all" }, "olderThan7", "裁剪哪些时间的记录"),
                CapabilityParam.Choice("scope", new[] { "history", "queue", "both" }, "both", "裁剪历史还是队列条目"),
                CapabilityParam.Choice("archive", new[] { "keep", "drop" }, "keep", "被裁掉的内容是否归档"),
                CapabilityParam.Bool("compact", false, "紧凑输出"),
                CapabilityParam.Bool("notify", true, "写入应用日志（通知）"),
            });
yield return new CapabilityDescriptor(
            "task.list",
            Group,
            "列出任务",
            "按状态/类型/优先级列出任务队列。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Choice("state", new[] { "all", "pending", "running", "done", "failed" }, "all", "按状态筛选"),
                CapabilityParam.Choice("sortBy", new[] { "id", "priority", "created", "updated" }, "id", "排序依据"),
                CapabilityParam.Choice("order", new[] { "asc", "desc" }, "asc", "升序/降序"),
                CapabilityParam.Integer("limit", "50", "最多列出多少条"),
            });

        yield return new CapabilityDescriptor(
            "task.enqueue",
            Group,
            "入队任务",
            "把一个或多个任务加入队列。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("payload", true, "任务负载 JSON"),
                CapabilityParam.Choice("priority", new[] { "low", "normal", "high", "critical" }, "normal", "优先级"),
                CapabilityParam.Choice("mode", new[] { "fifo", "lifo", "priority" }, "fifo", "入队模式"),
                CapabilityParam.Integer("maxRetries", "3", "最大重试次数"),
                CapabilityParam.Text("idempotencyKey", false, "幂等键，防止重复入队"),
            });

        yield return new CapabilityDescriptor(
            "task.pause",
            Group,
            "暂停任务",
            "暂停正在运行或排队的任务。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("taskId", true, "任务 id"),
                CapabilityParam.Bool("pauseQueue", false, "是否同时暂停队列"),
            });

        yield return new CapabilityDescriptor(
            "task.resume",
            Group,
            "恢复任务",
            "恢复已暂停的任务或队列。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("taskId", false, "任务 id，留空恢复全部"),
                CapabilityParam.Bool("resumeQueue", false, "是否同时恢复队列"),
            });

        yield return new CapabilityDescriptor(
            "task.cancel",
            Group,
            "取消任务",
            "取消正在运行或排队的任务。",
            CapabilityRisk.Destructive,
            new[]
            {
                CapabilityParam.Text("taskId", true, "任务 id"),
                CapabilityParam.Bool("force", false, "强制终止正在运行的任务"),
            });

        yield return new CapabilityDescriptor(
            "task.retry",
            Group,
            "重试失败任务",
            "把失败的任务重新放入队列。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("taskId", false, "任务 id，留空重试所有失败"),
                CapabilityParam.Integer("maxRetries", "3", "最大重试次数"),
            });

        yield return new CapabilityDescriptor(
            "task.clear",
            Group,
            "清空队列",
            "清空待执行/失败/完成的任务记录。",
            CapabilityRisk.Destructive,
            new[]
            {
                CapabilityParam.Choice("scope", new[] { "pending", "failed", "done", "all" }, "pending", "清理范围"),
                CapabilityParam.Bool("force", false, "强制清理运行中的任务"),
            });

        yield return new CapabilityDescriptor(
            "task.priority",
            Group,
            "调整优先级",
            "修改任务在队列中的优先级。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("taskId", true, "任务 id"),
                CapabilityParam.Choice("priority", new[] { "low", "normal", "high", "critical" }, "high", "新优先级"),
            });

        yield return new CapabilityDescriptor(
            "task.concurrency",
            Group,
            "设置并发度",
            "调整任务队列的并发执行数。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Integer("value", "4", "并发数 1-16"),
                CapabilityParam.Bool("persist", true, "是否持久化到配置"),
            });

        yield return new CapabilityDescriptor(
            "task.rateLimit",
            Group,
            "设置限速",
            "限制任务执行速率（每秒/分钟/小时）。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Integer("perSecond", "10", "每秒最大执行数"),
                CapabilityParam.Choice("mode", new[] { "queue", "running" }, "queue", "限速对象"),
            });

        yield return new CapabilityDescriptor(
            "task.stats",
            Group,
            "任务统计",
            "队列积压、吞吐、成功率、平均耗时、重试分布。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Choice("format", new[] { "txt", "json", "md" }, "txt", "输出格式"),
                CapabilityParam.Choice("range", new[] { "1h", "6h", "24h", "7d", "30d" }, "24h", "统计范围"),
            });

        yield return new CapabilityDescriptor(
            "task.history",
            Group,
            "任务历史",
            "查看已完成/失败任务的详细记录。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Choice("state", new[] { "all", "done", "failed" }, "all", "筛选状态"),
                CapabilityParam.Integer("limit", "50", "最多列出多少条"),
                CapabilityParam.Choice("format", new[] { "txt", "json", "md" }, "txt", "输出格式"),
            });

        yield return new CapabilityDescriptor(
            "task.export",
            Group,
            "导出任务记录",
            "把任务历史导出为文件。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Choice("format", new[] { "txt", "json", "csv", "md" }, "json", "输出格式"),
                CapabilityParam.Text("since", false, "起始时间 YYYY-MM-DD"),
            });

        yield return new CapabilityDescriptor(
            "task.import",
            Group,
            "导入任务",
            "从文件批量导入任务到队列。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("file", true, "任务文件路径"),
                CapabilityParam.Choice("mode", new[] { "append", "replace" }, "append", "导入模式"),
            });

        yield return new CapabilityDescriptor(
            "task.prune",
            Group,
            "修剪旧记录",
            "删除超过指定天数/数量的完成/失败记录。",
            CapabilityRisk.Destructive,
            new[]
            {
                CapabilityParam.Choice("olderThan", new[] { "1d", "7d", "30d", "90d" }, "30d", "保留多少天内的记录"),
                CapabilityParam.Bool("dryRun", true, "只预览不删除"),
            });
yield return new CapabilityDescriptor(
            "task.export",
            Group,
            "导出任务记录",
            "把任务历史导出为文件。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Choice("format", new[] { "txt", "json", "csv", "md" }, "json", "输出格式"),
                CapabilityParam.Text("since", false, "起始时间 YYYY-MM-DD"),
                CapabilityParam.Choice("scope", new[] { "all", "pending", "running", "done", "failed" }, "all", "导出范围"),
            });

        yield return new CapabilityDescriptor(
            "task.import",
            Group,
            "导入任务",
            "从文件批量导入任务到队列。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("file", true, "任务文件路径"),
                CapabilityParam.Choice("mode", new[] { "append", "replace" }, "append", "导入模式"),
                CapabilityParam.Bool("validate", true, "导入前校验"),
            });

        yield return new CapabilityDescriptor(
            "task.prune",
            Group,
            "修剪旧记录",
            "删除超过指定天数/数量的完成/失败记录。",
            CapabilityRisk.Destructive,
            new[]
            {
                CapabilityParam.Choice("olderThan", new[] { "1d", "7d", "30d", "90d" }, "30d", "保留多少天内的记录"),
                CapabilityParam.Integer("maxCount", "1000", "最多保留多少条记录"),
                CapabilityParam.Bool("dryRun", true, "只预览不删除"),
            });

        yield return new CapabilityDescriptor(
            "task.schedule",
            Group,
            "设定任务开跑时间",
            "把任务推迟到指定时刻或相对延迟再执行（写入 NotBefore，队列到点自动放行）。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("taskId", true, "任务 ID"),
                CapabilityParam.Choice("when", new[] { "now", "5m", "15m", "1h", "6h", "1d" }, "15m", "相对延迟"),
                CapabilityParam.Text("at", false, "绝对时间 yyyy-MM-dd HH:mm:ss（给了就优先于 when）"),
            });

        yield return new CapabilityDescriptor(
            "task.unschedule",
            Group,
            "取消开跑时间",
            "清掉任务的 NotBefore，让它立刻回到可调度状态。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("taskId", true, "任务 ID"),
            });

        yield return new CapabilityDescriptor(
            "task.scheduleList",
            Group,
            "列出已排期任务",
            "列出所有设置了开跑时间的任务，按时间排序。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Choice("format", new[] { "txt", "json", "csv" }, "txt", "输出格式"),
            });

        yield return new CapabilityDescriptor(
            "task.tag",
            Group,
            "任务打标签",
            "给任务添加/移除/重设标签；标签存在任务的 Note 字段里。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("taskId", true, "任务 ID"),
                CapabilityParam.Text("tags", true, "标签（逗号分隔）"),
                CapabilityParam.Choice("action", new[] { "add", "remove", "set" }, "add", "动作"),
            });

        yield return new CapabilityDescriptor(
            "task.filterByTag",
            Group,
            "按标签筛选",
            "按标签筛选任务列表，支持任一命中或全部命中。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("tags", true, "标签（逗号分隔）"),
                CapabilityParam.Choice("mode", new[] { "any", "all" }, "any", "匹配模式"),
                CapabilityParam.Choice("format", new[] { "txt", "json", "csv" }, "txt", "输出格式"),
            });
    }

    /// <inheritdoc />
    public Task<CapabilityResult> ExecuteAsync(CapabilityContext context)
    {
        try
        {
            return Task.FromResult(Dispatch(context));
        }
        catch (OperationCanceledException)
        {
            return Task.FromResult(CapabilityResult.Fail("TASK_CANCELLED", "任务队列操作已取消"));
        }
        catch (Exception ex)
        {
            AppLog.Warn("Tasks", context.CapabilityId + " 执行失败：" + ex.Message);
            return Task.FromResult(CapabilityResult.Fail("TASK_EXCEPTION", "任务队列操作失败：" + ex.Message));
        }
    }

    private static CapabilityResult Dispatch(CapabilityContext context)
    {
        return context.CapabilityId.ToLowerInvariant() switch
        {
            "task.enqueue" => Enqueue(context),
            "task.list" => ListItems(context),
            "task.pause" => Pause(context),
            "task.resume" => Resume(context),
            "task.cancel" => Cancel(context),
            "task.retry" => Retry(context),
            "task.clear" => Clear(context),
            "task.priority" => Priority(context),
            "task.concurrency" => Concurrency(context),
            "task.ratelimit" => RateLimit(context),
            "task.stats" => Stats(context),
            "task.history" => History(context),
            "task.export" => Export(context),
            "task.import" => Import(context),
            "task.prune" => Prune(context),
            "task.schedule" => Schedule(context),
            "task.unschedule" => Unschedule(context),
            "task.schedulelist" => ScheduleList(context),
            "task.tag" => Tag(context),
            "task.filterbytag" => FilterByTag(context),
            _ => CapabilityResult.Fail("CAP_UNSUPPORTED", "未实现：" + context.CapabilityId),
        };
    }

    // ------------------------------------------------------------ 入队

    private static CapabilityResult Enqueue(CapabilityContext context)
    {
        var kind = context.Get("kind", "download").ToLowerInvariant();
        var priorityName = context.Get("priority", "normal").ToLowerInvariant();
        var persist = context.GetBool("persist", true);
        var dedupe = context.Get("dedupe", "skip").ToLowerInvariant();
        var force = context.GetBool("force", false);
        var title = context.Get("title", "");
        var count = Math.Clamp(context.GetInt("count", 1), 1, 50);

        // 演练模式绝不动真实会话队列：拿一份副本算完就丢
        var book = persist
            ? TaskQueueStore.DiskBook(!context.DryRun)
            : context.DryRun
                ? TaskQueueStore.Clone(TaskQueueStore.Session)
                : TaskQueueStore.Session;

        var priority = TaskQueueStore.PriorityOf(priorityName);
        var now = DateTimeOffset.Now;
        var added = new List<TaskQueueItem>();
        var skipped = 0;

        for (var index = 0; index < count; index++)
        {
            context.Cancellation.ThrowIfCancellationRequested();

            var itemTitle = title.Length == 0
                ? DefaultTitle(kind, index + 1)
                : count > 1
                    ? title + " #" + (index + 1).ToString(CultureInfo.InvariantCulture)
                    : title;

            var duplicate = force
                ? null
                : book.Items.FirstOrDefault(item =>
                    item.State is TaskQueueStates.Pending or TaskQueueStates.Paused
                    && item.Title.Equals(itemTitle, StringComparison.OrdinalIgnoreCase));

            if (duplicate is not null)
            {
                if (dedupe != "replace")
                {
                    skipped++;
                    continue;
                }

                book.Items.Remove(duplicate);
                TaskQueueStore.Record(book, duplicate.Id, "enqueue-replace", "同名任务被新任务替换");
            }

            var item = new TaskQueueItem
            {
                Id = TaskQueueStore.NewId(),
                Title = itemTitle,
                Kind = kind,
                State = TaskQueueStates.Pending,
                Priority = priority,
                MaxAttempts = 3,
                Group = GroupOf(kind),
                CreatedAt = now,
                UpdatedAt = now,
            };

            book.Items.Add(item);
            TaskQueueStore.Record(book, item.Id, "enqueue", kind + "/" + priorityName);
            added.Add(item);
        }

        if (added.Count == 0)
        {
            return CapabilityResult.Fail("TASK_DUPLICATE",
                $"队列里已有 {skipped} 个同名任务，本次没有入队（可改 dedupe=replace 或 force=true）");
        }

        var running = book.Items.Count(item => item.State == TaskQueueStates.Running);
        var waiting = book.Items.Count(item => item.State == TaskQueueStates.Pending);
        var note = running >= book.Settings.Concurrency
            ? "；并发已满（" + running + "/" + book.Settings.Concurrency + "），新任务先排队"
            : "";

        if (context.DryRun)
        {
            return CapabilityResult.Planned(
                $"将入队 {added.Count} 个 {kind} 任务（优先级 {priorityName}，"
                + (persist ? "写入快照" : "只排本次会话") + $"），队列将有 {waiting} 个等待{note}");
        }

        if (persist)
            TaskQueueStore.Save(book);

        var where = persist ? "已写入快照" : "只保存在本次会话";
        var message = $"已入队 {added.Count} 个 {kind} 任务（优先级 {priorityName}，{where}）："
                      + string.Join("、", added.Take(4).Select(item => item.Id))
                      + (added.Count > 4 ? " 等" : "")
                      + (skipped > 0 ? $"；跳过 {skipped} 条同名任务" : "")
                      + note;

        return CapabilityResult.Success(message, persist ? new[] { TaskQueueStore.SnapshotFile } : Array.Empty<string>());
    }

    // ------------------------------------------------------------ 清单

    private static CapabilityResult ListItems(CapabilityContext context)
    {
        var state = context.Get("state", "pending").ToLowerInvariant();
        var order = context.Get("order", "fifo").ToLowerInvariant();
        var format = context.Get("format", "txt").ToLowerInvariant();
        var scope = context.Get("scope", "persist").ToLowerInvariant();
        var compact = context.GetBool("compact", false);

        var all = TaskQueueStore.ViewItems(scope, !context.DryRun);
        var matched = TaskQueueStore.Sort(all.Where(item => TaskQueueStore.MatchState(item, state)), order);

        if (matched.Count == 0)
        {
            return CapabilityResult.Success(
                $"队列里没有 {TaskQueueStates.Label(state)} 状态的任务（{ScopeLabel(scope)}共 {all.Count} 条）");
        }

        var shown = matched.Take(compact ? 5 : 15).ToList();
        var head = $"{matched.Count} 个{TaskQueueStates.Label(state)}任务（{ScopeLabel(scope)}{OrderLabel(order)}）：";

        if (format == "json")
        {
            var payload = shown.Select(item => new
            {
                id = item.Id,
                title = item.Title,
                kind = item.Kind,
                state = item.State,
                priority = item.Priority,
                priorityLabel = TaskQueueStore.PriorityName(item.Priority),
                attempts = item.Attempts,
                group = item.Group,
                createdAt = item.CreatedAt,
            }).ToList();

            return CapabilityResult.Success(head + TaskQueueStore.Json(payload));
        }

        var builder = new StringBuilder(head);

        if (format == "md")
        {
            builder.AppendLine();
            builder.AppendLine("| id | 标题 | 状态 | 优先级 | 尝试 | 分组 |");
            builder.AppendLine("| --- | --- | --- | --- | --- | --- |");
            foreach (var item in shown)
            {
                builder.Append("| ").Append(item.Id).Append(" | ").Append(item.Title).Append(" | ")
                    .Append(TaskQueueStates.Label(item.State)).Append(" | ")
                    .Append(TaskQueueStore.PriorityName(item.Priority)).Append(" | ")
                    .Append(item.Attempts.ToString(CultureInfo.InvariantCulture)).Append("/")
                    .Append(item.MaxAttempts.ToString(CultureInfo.InvariantCulture)).Append(" | ")
                    .Append(item.Group).AppendLine(" |");
            }
        }
        else
        {
            foreach (var item in shown)
                builder.Append("\n· ").Append(compact ? TaskQueueStore.Row(item) : TaskQueueStore.Detail(item));
        }

        if (matched.Count > shown.Count)
        {
            builder.Append("\n… 另有 ")
                .Append((matched.Count - shown.Count).ToString(CultureInfo.InvariantCulture))
                .Append(" 条未列出");
        }

        return CapabilityResult.Success(builder.ToString());
    }

    // ------------------------------------------------------------ 暂停 / 恢复

    private static CapabilityResult Pause(CapabilityContext context)
    {
        var scope = context.Get("scope", "all").ToLowerInvariant();
        var reason = context.Get("reason", "user").ToLowerInvariant();
        var keepSlot = context.GetBool("keepSlot", false);
        var state = context.Get("state", "mixed").ToLowerInvariant();
        var id = context.Get("id", "");
        var group = context.Get("group", "default");

        var needId = ValidateIdScope(scope, id);
        if (needId is not null)
            return needId;

        var book = TaskQueueStore.DiskBook(!context.DryRun);
        var targets = book.Items
            .Where(item => InScope(item, scope, id, group) && Pausable(item, state))
            .ToList();

        if (targets.Count == 0)
        {
            return CapabilityResult.Fail("TASK_NO_MATCH",
                "没有可暂停的任务（" + ScopeLabel(scope) + "，状态：" + StateLabel(state) + "）");
        }

        if (context.DryRun)
        {
            return CapabilityResult.Planned(
                $"将暂停 {targets.Count} 个任务（原因：{ReasonLabel(reason)}，保留调度槽：{(keepSlot ? "是" : "否")}）");
        }

        var now = DateTimeOffset.Now;
        foreach (var item in targets)
        {
            item.State = TaskQueueStates.Paused;
            item.Sticky = keepSlot;
            item.Note = reason;
            item.UpdatedAt = now;
            TaskQueueStore.Record(book, item.Id, "pause", reason);
        }

        TaskQueueStore.Save(book);

        var message = $"已暂停 {targets.Count} 个任务（原因：{ReasonLabel(reason)}）："
                      + string.Join("、", targets.Take(4).Select(item => item.Id))
                      + (targets.Count > 4 ? " 等" : "");

        if (context.GetBool("notify", true))
            AppLog.Info("Tasks", message);

        return CapabilityResult.Success(message, new[] { TaskQueueStore.SnapshotFile });
    }

    private static CapabilityResult Resume(CapabilityContext context)
    {
        var scope = context.Get("scope", "all").ToLowerInvariant();
        var order = context.Get("order", "priority").ToLowerInvariant();
        var recheck = context.GetBool("recheck", false);
        var boost = context.GetBool("boost", false);
        var state = context.Get("state", "paused").ToLowerInvariant();
        var id = context.Get("id", "");
        var group = context.Get("group", "default");

        var needId = ValidateIdScope(scope, id);
        if (needId is not null)
            return needId;

        var book = TaskQueueStore.DiskBook(!context.DryRun);
        var targets = TaskQueueStore.Sort(
            book.Items.Where(item => InScope(item, scope, id, group) && Resumable(item, state)),
            order);

        if (targets.Count == 0)
        {
            return CapabilityResult.Fail("TASK_NO_MATCH",
                "没有可恢复的任务（" + ScopeLabel(scope) + "，状态：" + StateLabel(state) + "）");
        }

        if (context.DryRun)
        {
            return CapabilityResult.Planned(
                $"将按{OrderLabel(order)}恢复 {targets.Count} 个任务"
                + (recheck ? "，重置尝试次数" : "")
                + (boost ? "，优先级提升一档" : ""));
        }

        var now = DateTimeOffset.Now;
        var index = 0;
        foreach (var item in targets)
        {
            index++;
            item.State = TaskQueueStates.Pending;
            item.UpdatedAt = now;
            item.Note = "恢复 #" + index.ToString(CultureInfo.InvariantCulture) + "（" + order + "）";
            if (recheck)
                item.Attempts = 0;
            if (boost)
                item.Priority = TaskQueueStore.Bump(item.Priority);
            TaskQueueStore.Record(book, item.Id, "resume", order);
        }

        TaskQueueStore.Save(book);

        var message = $"已恢复 {targets.Count} 个任务（{OrderLabel(order)}）："
                      + string.Join("、", targets.Take(4).Select(item => item.Id))
                      + (targets.Count > 4 ? " 等" : "")
                      + (boost ? "；优先级已提升一档" : "");

        if (context.GetBool("notify", true))
            AppLog.Info("Tasks", message);

        return CapabilityResult.Success(message, new[] { TaskQueueStore.SnapshotFile });
    }

    // ------------------------------------------------------------ 取消 / 重试

    private static CapabilityResult Cancel(CapabilityContext context)
    {
        var scope = context.Get("scope", "group").ToLowerInvariant();
        var purge = context.Get("purge", "keep").ToLowerInvariant();
        var cascade = context.GetBool("cascade", false);
        var force = context.GetBool("force", false);
        var id = context.Get("id", "");
        var group = context.Get("group", "default");

        var needId = ValidateIdScope(scope, id);
        if (needId is not null)
            return needId;

        var book = TaskQueueStore.DiskBook(!context.DryRun);
        var targets = book.Items
            .Where(item => InScope(item, scope, id, group) && Cancellable(item, force))
            .ToList();

        if (cascade && targets.Count > 0)
        {
            var groups = targets.Select(item => item.Group).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var item in book.Items.Where(item => groups.Contains(item.Group) && Cancellable(item, force)))
            {
                if (!targets.Contains(item))
                    targets.Add(item);
            }
        }

        if (targets.Count == 0)
            return CapabilityResult.Fail("TASK_NO_MATCH", "没有可取消的任务（" + ScopeLabel(scope) + "）");

        var plan = $"将取消 {targets.Count} 个任务（{PurgeLabel(purge)}"
                   + (cascade ? "，含同分组任务" : "") + (force ? "，含已完成任务" : "") + "）";

        if (context.DryRun)
            return CapabilityResult.Planned(plan);

        var now = DateTimeOffset.Now;
        var archivePath = "";

        if (purge == "archive")
        {
            Directory.CreateDirectory(TaskQueueStore.ArchiveDir);
            archivePath = Path.Combine(TaskQueueStore.ArchiveDir, "cancelled-" + TaskQueueStore.Stamp() + ".json");
            File.WriteAllText(archivePath, TaskQueueStore.Json(new
            {
                archivedAt = now,
                reason = "cancel",
                items = targets,
            }, true), new UTF8Encoding(false));
        }

        foreach (var item in targets)
            TaskQueueStore.Record(book, item.Id, "cancel", purge);

        if (purge == "keep")
        {
            foreach (var item in targets)
            {
                item.State = TaskQueueStates.Cancelled;
                item.UpdatedAt = now;
            }
        }
        else
        {
            foreach (var item in targets)
                book.Items.Remove(item);
        }

        TaskQueueStore.Save(book);

        var message = $"已取消 {targets.Count} 个任务（{PurgeLabel(purge)}）："
                      + string.Join("、", targets.Take(4).Select(item => item.Id))
                      + (targets.Count > 4 ? " 等" : "");

        if (context.GetBool("notify", true))
            AppLog.Info("Tasks", message);

        var paths = archivePath.Length > 0
            ? new[] { TaskQueueStore.SnapshotFile, archivePath }
            : new[] { TaskQueueStore.SnapshotFile };

        return CapabilityResult.Success(message, paths);
    }

    private static CapabilityResult Retry(CapabilityContext context)
    {
        var scope = context.Get("scope", "failed").ToLowerInvariant();
        var backoff = context.Get("backoff", "linear").ToLowerInvariant();
        var attempts = context.GetInt("attempts", 3);
        var resetHistory = context.GetBool("resetHistory", false);
        var cascade = context.GetBool("cascade", false);
        var id = context.Get("id", "");
        var group = context.Get("group", "");

        var needId = ValidateIdScope(scope, id);
        if (needId is not null)
            return needId;

        var book = TaskQueueStore.DiskBook(!context.DryRun);
        var targets = book.Items
            .Where(item => Retryable(item, scope, id) && (group.Length == 0 || item.Group.Equals(group, StringComparison.OrdinalIgnoreCase)))
            .ToList();

        if (cascade && targets.Count > 0)
        {
            var groups = targets.Select(item => item.Group).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var item in book.Items.Where(item =>
                         groups.Contains(item.Group) && item.State == TaskQueueStates.Failed && !targets.Contains(item)))
            {
                targets.Add(item);
            }
        }

        if (targets.Count == 0)
            return CapabilityResult.Fail("TASK_NO_MATCH", "没有可重试的任务（" + ScopeLabel(scope) + "）");

        if (context.DryRun)
        {
            return CapabilityResult.Planned(
                $"将按{BackoffLabel(backoff)}重试 {targets.Count} 个任务（最大尝试 {attempts} 次"
                + (resetHistory ? "，重置计数" : "") + "）");
        }

        var now = DateTimeOffset.Now;
        foreach (var item in targets)
        {
            item.State = TaskQueueStates.Pending;
            item.MaxAttempts = Math.Max(1, attempts);
            item.Attempts = resetHistory ? 0 : Math.Min(item.Attempts + 1, item.MaxAttempts);
            item.NotBefore = BackoffAt(backoff, item.Attempts, now);
            item.Note = BackoffLabel(backoff) + "重试";
            item.UpdatedAt = now;
            TaskQueueStore.Record(book, item.Id, "retry", backoff + "/" + item.Attempts.ToString(CultureInfo.InvariantCulture));
        }

        TaskQueueStore.Save(book);

        var message = $"已安排重试 {targets.Count} 个任务（{BackoffLabel(backoff)}，最大 {attempts} 次）："
                      + string.Join("、", targets.Take(4).Select(item => item.Id))
                      + (targets.Count > 4 ? " 等" : "");

        if (context.GetBool("notify", true))
            AppLog.Info("Tasks", message);

        return CapabilityResult.Success(message, new[] { TaskQueueStore.SnapshotFile });
    }

    // ------------------------------------------------------------ 清理

    private static CapabilityResult Clear(CapabilityContext context)
    {
        var state = context.Get("state", "done").ToLowerInvariant();
        var scope = context.Get("scope", "persist").ToLowerInvariant();
        var archive = context.GetBool("archive", true);
        var keepRecent = context.GetBool("keepRecent", true);
        var dry = context.DryRun;

        var books = new List<(string Label, TaskQueueBook Book, bool IsDisk)>();
        if (scope is "session" or "both")
            books.Add(("会话", dry ? TaskQueueStore.Clone(TaskQueueStore.Session) : TaskQueueStore.Session, false));
        if (scope is "persist" or "both")
            books.Add(("快照", TaskQueueStore.DiskBook(!dry), true));

        var cutoff = DateTimeOffset.Now.AddHours(-1);
        var removals = books
            .Select(entry => (entry.Label, entry.Book, entry.IsDisk,
                Targets: entry.Book.Items
                    .Where(item => TaskQueueStore.MatchState(item, state)
                                   && !(keepRecent && item.CreatedAt >= cutoff))
                    .ToList()))
            .ToList();

        var total = removals.Sum(entry => entry.Targets.Count);
        if (total == 0)
        {
            return CapabilityResult.Success(
                $"没有需要清理的{TaskQueueStates.Label(state)}任务（{ScopeLabel(scope)}"
                + (keepRecent ? "，已保留最近一小时" : "") + "）");
        }

        if (dry)
        {
            return CapabilityResult.Planned(
                $"将清理 {total} 个{TaskQueueStates.Label(state)}任务（{ScopeLabel(scope)}"
                + (archive ? "，先归档" : "") + "）");
        }

        var paths = new List<string>();
        if (archive)
        {
            Directory.CreateDirectory(TaskQueueStore.ArchiveDir);
            var archivePath = Path.Combine(TaskQueueStore.ArchiveDir, "cleared-" + TaskQueueStore.Stamp() + ".json");
            File.WriteAllText(archivePath, TaskQueueStore.Json(new
            {
                archivedAt = DateTimeOffset.Now,
                state,
                scope,
                items = removals.SelectMany(entry => entry.Targets).ToList(),
            }, true), new UTF8Encoding(false));
            paths.Add(archivePath);
        }

        foreach (var (label, book, isDisk, targets) in removals)
        {
            foreach (var item in targets)
            {
                TaskQueueStore.Record(book, item.Id, "clear", state + "/" + label);
                book.Items.Remove(item);
            }

            if (isDisk)
            {
                TaskQueueStore.Save(book);
                paths.Add(TaskQueueStore.SnapshotFile);
            }
        }

        var message = $"已清理 {total} 个{TaskQueueStates.Label(state)}任务（{ScopeLabel(scope)}"
                      + (archive ? "，已归档" : "") + "）";

        if (context.GetBool("notify", true))
            AppLog.Info("Tasks", message);

        return CapabilityResult.Success(message, paths);
    }

    // ------------------------------------------------------------ 优先级

    private static CapabilityResult Priority(CapabilityContext context)
    {
        var mode = context.Get("mode", "bump").ToLowerInvariant();
        var priorityName = context.Get("priority", "high").ToLowerInvariant();
        var scope = context.Get("scope", "group").ToLowerInvariant();
        var sticky = context.GetBool("sticky", false);
        var id = context.Get("id", "");
        var group = context.Get("group", "default");

        var needId = ValidateIdScope(scope, id);
        if (needId is not null)
            return needId;

        var book = TaskQueueStore.DiskBook(!context.DryRun);
        var targets = book.Items
            .Where(item => InScope(item, scope, id, group)
                           && item.State is not (TaskQueueStates.Done or TaskQueueStates.Cancelled))
            .ToList();

        if (targets.Count == 0)
            return CapabilityResult.Fail("TASK_NO_MATCH", "没有可调整优先级的任务（" + ScopeLabel(scope) + "）");

        var ordered = TaskQueueStore.Sort(targets, "fifo");
        var plan = mode switch
        {
            "set" => $"把 {targets.Count} 个任务的优先级设为 {priorityName}",
            "normalize" => $"把 {targets.Count} 个任务的优先级按当前顺序归一化到 10~100",
            _ => $"把 {targets.Count} 个任务的优先级各提升一档",
        };

        if (context.DryRun)
            return CapabilityResult.Planned(plan + (sticky ? "，并标记为占槽任务" : ""));

        var index = 0;
        foreach (var item in ordered)
        {
            item.Priority = mode switch
            {
                "set" => TaskQueueStore.PriorityOf(priorityName),
                "normalize" => 10 + (int)Math.Round(index * 90d / Math.Max(1, ordered.Count - 1)),
                _ => TaskQueueStore.Bump(item.Priority),
            };

            item.Priority = Math.Clamp(item.Priority, 10, 100);
            item.Sticky = sticky;
            item.UpdatedAt = DateTimeOffset.Now;
            TaskQueueStore.Record(book, item.Id, "priority", mode + "/" + item.Priority.ToString(CultureInfo.InvariantCulture));
            index++;
        }

        TaskQueueStore.Save(book);

        var message = $"已{plan}（示例：{TaskQueueStore.Row(ordered[0])}）";
        if (context.GetBool("notify", true))
            AppLog.Info("Tasks", message);

        return CapabilityResult.Success(message, new[] { TaskQueueStore.SnapshotFile });
    }

    // ------------------------------------------------------------ 并发 / 限速

    private static CapabilityResult Concurrency(CapabilityContext context)
    {
        var mode = context.Get("mode", "auto").ToLowerInvariant();
        var scope = context.Get("scope", "global").ToLowerInvariant();
        var burst = context.GetBool("burst", false);
        var fixedValue = context.GetInt("clamp", 2);
        var persist = context.GetBool("persist", true);
        var group = context.Get("group", "default");

        var book = persist
            ? TaskQueueStore.DiskBook(!context.DryRun)
            : context.DryRun
                ? TaskQueueStore.Clone(TaskQueueStore.Session)
                : TaskQueueStore.Session;

        var waiting = book.Items.Count(item => item.State == TaskQueueStates.Pending);
        var value = mode switch
        {
            "fixed" => Math.Max(1, fixedValue),
            "derive" => Math.Max(1, (int)Math.Ceiling(waiting / 8d)),
            _ => Math.Max(1, Environment.ProcessorCount / 2),
        };

        var plan = $"把{(scope == "group" ? "分组 " + group : "全局")}并发上限设为 {value}（来源：{ModeLabel(mode)}"
                   + (burst ? "，允许突发" : "") + "）";

        if (context.DryRun)
            return CapabilityResult.Planned(plan);

        if (scope is "global" or "all")
            book.Settings.Concurrency = value;
        if (scope is "group" or "all")
            book.Settings.GroupLimits[group] = value;

        book.Settings.ConcurrencyMode = mode;
        book.Settings.Burst = burst;

        if (persist)
            TaskQueueStore.Save(book);

        var message = $"已{plan}（当前待运行 {waiting} 个任务）";
        if (context.GetBool("notify", true))
            AppLog.Info("Tasks", message);

        return CapabilityResult.Success(message, persist ? new[] { TaskQueueStore.SnapshotFile } : Array.Empty<string>());
    }

    private static CapabilityResult RateLimit(CapabilityContext context)
    {
        var unit = context.Get("unit", "perMinute").ToLowerInvariant();
        var mode = context.Get("mode", "delay").ToLowerInvariant();
        var scope = context.Get("scope", "global").ToLowerInvariant();
        var burst = context.GetBool("burst", false);
        var persist = context.GetBool("persist", true);
        var group = context.Get("group", "default");
        var rate = Math.Clamp(context.GetInt("rate", 60), 1, 100000);

        var perMinute = unit switch
        {
            "perSecond" => rate * 60,
            "perHour" => Math.Max(1, rate / 60),
            _ => rate,
        };

        var book = persist
            ? TaskQueueStore.DiskBook(!context.DryRun)
            : context.DryRun
                ? TaskQueueStore.Clone(TaskQueueStore.Session)
                : TaskQueueStore.Session;

        var plan = $"{(scope == "group" ? "分组 " + group : "全局")}限速设为{UnitLabel(unit)} {rate} 次"
                   + $"（等效每分钟 {perMinute} 次，策略：{RateModeLabel(mode)}"
                   + (burst ? "，允许突发" : "") + "）";

        if (context.DryRun)
            return CapabilityResult.Planned(plan);

        if (scope is "global" or "all")
            book.Settings.RatePerMinute = perMinute;
        if (scope is "group" or "all")
            book.Settings.GroupRates[group] = perMinute;

        book.Settings.RateUnit = unit;
        book.Settings.RateMode = mode;
        book.Settings.Burst = burst;

        if (persist)
            TaskQueueStore.Save(book);

        var message = "已" + plan;
        if (context.GetBool("notify", true))
            AppLog.Info("Tasks", message);

        return CapabilityResult.Success(message, persist ? new[] { TaskQueueStore.SnapshotFile } : Array.Empty<string>());
    }

    // ------------------------------------------------------------ 统计 / 历史

    private static CapabilityResult Stats(CapabilityContext context)
    {
        var window = context.Get("window", "all");
        var by = context.Get("by", "state").ToLowerInvariant();
        var format = context.Get("format", "txt").ToLowerInvariant();
        var scope = context.Get("scope", "persist").ToLowerInvariant();
        var compact = context.GetBool("compact", false);

        var start = TaskQueueStore.WindowStart(window);
        var items = TaskQueueStore.ViewItems(scope, !context.DryRun)
            .Where(item => start is null || item.CreatedAt >= start)
            .ToList();

        if (items.Count == 0)
            return CapabilityResult.Success($"统计窗口（{WindowLabel(window)}）内没有任务（{ScopeLabel(scope)}）");

        var buckets = by switch
        {
            "kind" => items.GroupBy(item => item.Kind, StringComparer.OrdinalIgnoreCase)
                           .OrderByDescending(group => group.Count())
                           .Select(group => new KeyValuePair<string, int>(group.Key, group.Count()))
                           .ToList(),
            "priority" => items.GroupBy(item => TaskQueueStore.PriorityName(item.Priority), StringComparer.OrdinalIgnoreCase)
                               .OrderByDescending(group => group.Count())
                               .Select(group => new KeyValuePair<string, int>(group.Key, group.Count()))
                               .ToList(),
            _ => TaskQueueStore.StateCounts(items),
        };

        var averageAttempts = items.Average(item => (double)item.Attempts);
        var failed = items.Count(item => item.State == TaskQueueStates.Failed);
        var failureRate = items.Count == 0 ? 0 : failed * 100d / items.Count;
        var oldest = items.Min(item => item.CreatedAt);

        if (format == "json")
        {
            var payload = new
            {
                window,
                scope,
                by,
                total = items.Count,
                buckets = buckets.Select(pair => new { key = pair.Key, count = pair.Value }).ToList(),
                averageAttempts = Math.Round(averageAttempts, 2),
                failureRate = Math.Round(failureRate, 1),
                oldest = oldest,
            };

            return CapabilityResult.Success($"统计 {items.Count} 个任务（{WindowLabel(window)}）："
                                            + TaskQueueStore.Json(payload));
        }

        var builder = new StringBuilder();
        builder.Append("共 ").Append(items.Count.ToString(CultureInfo.InvariantCulture)).Append(" 个任务（")
            .Append(WindowLabel(window)).Append("，按").Append(ByLabel(by)).Append("）：")
            .Append(TaskQueueStore.CountsText(buckets));

        if (!compact)
        {
            builder.Append("；平均尝试 ")
                .Append(averageAttempts.ToString("0.0", CultureInfo.InvariantCulture))
                .Append(" 次，失败率 ")
                .Append(failureRate.ToString("0.0", CultureInfo.InvariantCulture))
                .Append("%；最早 ")
                .Append(oldest.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture));
        }

        if (format == "md")
        {
            builder.AppendLine();
            builder.AppendLine("| ").Append(ByLabel(by)).AppendLine(" | 数量 |");
            builder.AppendLine("| --- | --- |");
            foreach (var pair in buckets)
                builder.Append("| ").Append(pair.Key).Append(" | ").Append(pair.Value.ToString(CultureInfo.InvariantCulture)).AppendLine(" |");
        }

        return CapabilityResult.Success(builder.ToString());
    }

    private static CapabilityResult History(CapabilityContext context)
    {
        var window = context.Get("window", "lastWeek");
        var state = context.Get("state", "all").ToLowerInvariant();
        var format = context.Get("format", "txt").ToLowerInvariant();
        var limit = Math.Clamp(context.GetInt("limit", 20), 1, 500);
        var verbose = context.GetBool("verbose", false);

        var book = TaskQueueStore.DiskBook(!context.DryRun);
        var states = book.Items
            .GroupBy(item => item.Id, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.First().State, StringComparer.OrdinalIgnoreCase);

        var start = TaskQueueStore.WindowStart(window);
        var events = book.Events
            .Where(evt => start is null || evt.At >= start)
            .Where(evt => state == "all" || MatchesEventState(evt, states, state))
            .OrderByDescending(evt => evt.At)
            .Take(limit)
            .ToList();

        if (events.Count == 0)
        {
            return CapabilityResult.Success(
                $"历史里没有符合条件的记录（{WindowLabel(window)}，状态：{TaskQueueStates.Label(state)}）");
        }

        if (format == "json")
        {
            var payload = events.Select(evt => new
            {
                at = evt.At,
                taskId = evt.TaskId,
                evt = evt.Event,
                detail = evt.Detail,
            }).ToList();

            return CapabilityResult.Success($"历史 {events.Count} 条（{WindowLabel(window)}）：" + TaskQueueStore.Json(payload));
        }

        var builder = new StringBuilder();
        builder.Append("历史 ").Append(events.Count.ToString(CultureInfo.InvariantCulture)).Append(" 条（")
            .Append(WindowLabel(window));

        if (format == "csv")
        {
            builder.AppendLine("）：");
            builder.AppendLine("时间,任务,事件,详情");
            foreach (var evt in events)
            {
                builder.Append(Csv(evt.At.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture))).Append(',')
                    .Append(Csv(evt.TaskId)).Append(',')
                    .Append(Csv(evt.Event)).Append(',')
                    .AppendLine(Csv(verbose ? evt.Detail : Shorten(evt.Detail, 24)));
            }

            return CapabilityResult.Success(builder.ToString());
        }

        builder.Append("）：");
        foreach (var evt in events)
        {
            builder.Append("\n· ").Append(evt.At.ToLocalTime().ToString("MM-dd HH:mm", CultureInfo.InvariantCulture))
                .Append(' ').Append(evt.TaskId).Append(' ').Append(evt.Event);
            if (verbose && evt.Detail.Length > 0)
                builder.Append("：").Append(evt.Detail);
        }

        return CapabilityResult.Success(builder.ToString());
    }

    // ------------------------------------------------------------ 导出 / 导入

    private static CapabilityResult Export(CapabilityContext context)
    {
        var format = context.Get("format", "json").ToLowerInvariant();
        var scope = context.Get("scope", "persist").ToLowerInvariant();
        var filter = context.Get("filter", "all").ToLowerInvariant();
        var pretty = context.GetBool("pretty", true);
        var includeHistory = context.GetBool("includeHistory", true);

        var items = TaskQueueStore.ViewItems(scope, !context.DryRun)
            .Where(item => TaskQueueStore.MatchState(item, filter))
            .ToList();

        var extension = format == "csv" ? "csv" : format == "md" ? "md" : "json";
        var path = Path.Combine(TaskQueueStore.ExportDir, "queue-" + TaskQueueStore.Stamp() + "." + extension);

        if (items.Count == 0)
        {
            return CapabilityResult.Success(
                $"没有可导出的任务（{ScopeLabel(scope)}，筛选：{FilterLabel(filter)}），未生成文件");
        }

        if (context.DryRun)
            return CapabilityResult.Planned($"将导出 {items.Count} 个任务到 {path}（格式 {format}）");

        Directory.CreateDirectory(TaskQueueStore.ExportDir);
        var text = format switch
        {
            "csv" => ExportCsv(items),
            "md" => ExportMarkdown(items, includeHistory, scope),
            _ => TaskQueueStore.Json(new
            {
                version = 1,
                exportedAt = DateTimeOffset.Now,
                scope,
                filter,
                items,
                events = includeHistory ? TaskQueueStore.ViewEvents(scope, false) : new List<TaskQueueEvent>(),
            }, pretty),
        };

        File.WriteAllText(path, text, new UTF8Encoding(false));

        return CapabilityResult.Success(
            $"已导出 {items.Count} 个任务到 {Path.GetFileName(path)}（{format}"
            + (includeHistory ? "，含历史" : "，不含历史") + "）",
            new[] { path });
    }

    private static CapabilityResult Import(CapabilityContext context)
    {
        var mode = context.Get("mode", "merge").ToLowerInvariant();
        var onConflict = context.Get("onConflict", "skip").ToLowerInvariant();
        var validate = context.Get("validate", "strict").ToLowerInvariant();
        var dedupe = context.Get("dedupe", "byId").ToLowerInvariant();
        var notify = context.GetBool("notify", true);

        var path = context.Get("path", "");
        if (path.Length == 0)
            path = TaskQueueStore.NewestFile(TaskQueueStore.ImportDir, "*.json") ?? "";

        if (path.Length == 0 || !File.Exists(path))
        {
            return CapabilityResult.Fail("TASK_NO_FILE",
                $"没有找到可导入的 JSON（把文件放进 {TaskQueueStore.ImportDir} 或用 path 指定）");
        }

        var imported = new List<TaskQueueItem>();
        var rejected = new List<string>();
        try
        {
            imported.AddRange(ReadImportFile(path, validate, rejected));
        }
        catch (Exception ex) when (ex is IOException or JsonException)
        {
            return CapabilityResult.Fail("TASK_BAD_FILE", "导入文件无法解析：" + ex.Message);
        }

        if (imported.Count == 0)
        {
            var tail = rejected.Count > 0 ? "（" + string.Join("；", rejected.Take(3)) + "）" : "";
            return CapabilityResult.Fail("TASK_EMPTY_FILE", "文件里没有可导入的任务" + tail);
        }

        if (context.DryRun)
        {
            return CapabilityResult.Planned(
                $"将从 {Path.GetFileName(path)} 导入 {imported.Count} 个任务（{mode}，冲突：{ConflictLabel(onConflict)}"
                + (rejected.Count > 0 ? $"，{rejected.Count} 条会被丢弃" : "") + "）");
        }

        var book = TaskQueueStore.DiskBook(false);
        if (mode == "replace")
            book.Items.Clear();

        var existingById = book.Items
            .GroupBy(item => item.Id, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.OrdinalIgnoreCase);
        var existingByTitle = book.Items
            .GroupBy(item => item.Title, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.OrdinalIgnoreCase);

        var added = 0;
        var replaced = 0;
        var renamed = 0;
        var skipped = 0;

        foreach (var item in imported)
        {
            context.Cancellation.ThrowIfCancellationRequested();

            var conflict = mode == "append"
                ? null
                : dedupe == "byTitle"
                    ? existingByTitle.TryGetValue(item.Title, out var byTitle) ? byTitle : null
                    : existingById.TryGetValue(item.Id, out var byId) ? byId : null;

            if (conflict is null)
            {
                if (mode == "append" || existingById.ContainsKey(item.Id))
                    item.Id = TaskQueueStore.NewId();
                book.Items.Add(item);
                existingById[item.Id] = item;
                existingByTitle[item.Title] = item;
                TaskQueueStore.Record(book, item.Id, "import", Path.GetFileName(path));
                added++;
                continue;
            }

            switch (onConflict)
            {
                case "replace":
                    var position = book.Items.IndexOf(conflict);
                    if (position >= 0)
                        book.Items[position] = item;
                    existingById.Remove(conflict.Id);
                    existingByTitle.Remove(conflict.Title);
                    existingById[item.Id] = item;
                    existingByTitle[item.Title] = item;
                    TaskQueueStore.Record(book, item.Id, "import-replace", Path.GetFileName(path));
                    replaced++;
                    break;

                case "rename":
                    item.Id = TaskQueueStore.NewId();
                    item.Title = Disambiguate(item.Title, existingByTitle);
                    book.Items.Add(item);
                    existingById[item.Id] = item;
                    existingByTitle[item.Title] = item;
                    TaskQueueStore.Record(book, item.Id, "import-rename", Path.GetFileName(path));
                    renamed++;
                    break;

                default:
                    skipped++;
                    break;
            }
        }

        TaskQueueStore.Save(book);

        var message = $"已从 {Path.GetFileName(path)} 导入：新增 {added}"
                      + (replaced > 0 ? $"，替换 {replaced}" : "")
                      + (renamed > 0 ? $"，改名 {renamed}" : "")
                      + (skipped > 0 ? $"，跳过 {skipped}" : "")
                      + (rejected.Count > 0 ? $"，丢弃非法 {rejected.Count}" : "")
                      + $"（{mode}，队列现有 {book.Items.Count} 条）";

        if (notify)
            AppLog.Info("Tasks", message);

        return CapabilityResult.Success(message, new[] { TaskQueueStore.SnapshotFile });
    }

    // ------------------------------------------------------------ 裁剪

    private static CapabilityResult Prune(CapabilityContext context)
    {
        var prune = context.Get("prune", "olderThan7").ToLowerInvariant();
        var scope = context.Get("scope", "both").ToLowerInvariant();
        var archive = context.Get("archive", "keep").ToLowerInvariant();
        var compact = context.GetBool("compact", false);

        var now = DateTimeOffset.Now;
        var cutoff = prune switch
        {
            "olderThan30" => now.AddDays(-30),
            "all" => DateTimeOffset.MinValue,
            _ => now.AddDays(-7),
        };

        var book = TaskQueueStore.DiskBook(!context.DryRun);
        var staleItems = scope is "queue" or "both"
            ? book.Items
                .Where(item => item.State is TaskQueueStates.Done or TaskQueueStates.Failed or TaskQueueStates.Cancelled)
                .Where(item => cutoff == DateTimeOffset.MinValue || item.UpdatedAt < cutoff)
                .ToList()
            : new List<TaskQueueItem>();
        var staleEvents = scope is "history" or "both"
            ? book.Events
                .Where(evt => cutoff == DateTimeOffset.MinValue || evt.At < cutoff)
                .ToList()
            : new List<TaskQueueEvent>();

        if (staleItems.Count == 0 && staleEvents.Count == 0)
            return CapabilityResult.Success($"没有需要裁剪的记录（{PruneLabel(prune)}，{ScopeLabel(scope)}）");

        if (context.DryRun)
        {
            return CapabilityResult.Planned(
                $"将裁剪 {staleItems.Count} 个任务与 {staleEvents.Count} 条历史（{PruneLabel(prune)}"
                + (archive == "keep" ? "，先归档" : "") + "）");
        }

        var paths = new List<string>();
        if (archive == "keep")
        {
            Directory.CreateDirectory(TaskQueueStore.ArchiveDir);
            var archivePath = Path.Combine(TaskQueueStore.ArchiveDir, "pruned-" + TaskQueueStore.Stamp() + ".json");
            File.WriteAllText(archivePath, TaskQueueStore.Json(new
            {
                archivedAt = now,
                prune,
                items = staleItems,
                events = staleEvents,
            }, true), new UTF8Encoding(false));
            paths.Add(archivePath);
        }

        foreach (var item in staleItems)
            book.Items.Remove(item);
        foreach (var evt in staleEvents)
            book.Events.Remove(evt);

        TaskQueueStore.Save(book);
        paths.Add(TaskQueueStore.SnapshotFile);

        var message = compact
            ? $"已裁剪 {staleItems.Count + staleEvents.Count} 条记录"
            : $"已裁剪 {staleItems.Count} 个任务与 {staleEvents.Count} 条历史（{PruneLabel(prune)}"
              + (archive == "keep" ? "，已归档" : "，未归档") + $"，队列剩 {book.Items.Count} 条）";

        if (context.GetBool("notify", true))
            AppLog.Info("Tasks", message);

        return CapabilityResult.Success(message, paths);
    }

    // ------------------------------------------------------------ 共用

    private static CapabilityResult? ValidateIdScope(string scope, string id)
        => scope == "one" && id.Length == 0
            ? CapabilityResult.Fail("TASK_NO_ID", "作用域为单个任务时必须用 id 指定任务")
            : null;

    private static bool InScope(TaskQueueItem item, string scope, string id, string group) => scope switch
    {
        "one" => item.Id.Equals(id, StringComparison.OrdinalIgnoreCase),
        "group" => item.Group.Equals(group, StringComparison.OrdinalIgnoreCase),
        _ => true,
    };

    private static bool Pausable(TaskQueueItem item, string state) => state switch
    {
        "running" => item.State == TaskQueueStates.Running,
        "pending" => item.State == TaskQueueStates.Pending,
        _ => item.State is TaskQueueStates.Pending or TaskQueueStates.Running,
    };

    private static bool Resumable(TaskQueueItem item, string state) => state switch
    {
        "blocked" => item.State == TaskQueueStates.Blocked,
        "all" => item.State is TaskQueueStates.Paused or TaskQueueStates.Blocked,
        _ => item.State == TaskQueueStates.Paused,
    };

    private static bool Cancellable(TaskQueueItem item, bool force) => force
        ? item.State != TaskQueueStates.Cancelled
        : item.State is TaskQueueStates.Pending or TaskQueueStates.Running
            or TaskQueueStates.Paused or TaskQueueStates.Blocked or TaskQueueStates.Failed;

    private static bool Retryable(TaskQueueItem item, string scope, string id) => scope switch
    {
        "one" => item.Id.Equals(id, StringComparison.OrdinalIgnoreCase),
        "all" => item.State is TaskQueueStates.Failed or TaskQueueStates.Cancelled,
        _ => item.State == TaskQueueStates.Failed,
    };

    /// <summary>事件按关联任务的当前状态筛选；任务已被清掉时退化成按事件名匹配。</summary>
    private static bool MatchesEventState(TaskQueueEvent evt, IReadOnlyDictionary<string, string> states, string state)
    {
        if (states.TryGetValue(evt.TaskId, out var current))
            return current.Equals(state, StringComparison.OrdinalIgnoreCase);
        return evt.Event.Contains(state, StringComparison.OrdinalIgnoreCase);
    }

    private static DateTimeOffset BackoffAt(string backoff, int attempt, DateTimeOffset now) => backoff switch
    {
        "none" => default,
        "exponential" => now.AddSeconds(Math.Min(3600, 30 * Math.Pow(2, Math.Max(0, attempt - 1)))),
        _ => now.AddSeconds(30 * Math.Max(1, attempt)),
    };

    private static string BackoffLabel(string backoff) => backoff switch
    {
        "none" => "立即",
        "exponential" => "指数退避",
        _ => "线性退避",
    };

    private static string DefaultTitle(string kind, int index) => kind switch
    {
        "install" => "安装模组包 #" + index.ToString(CultureInfo.InvariantCulture),
        "repair" => "修复实例文件 #" + index.ToString(CultureInfo.InvariantCulture),
        "launch" => "预热启动实例 #" + index.ToString(CultureInfo.InvariantCulture),
        _ => "下载资源 #" + index.ToString(CultureInfo.InvariantCulture),
    };

    private static string GroupOf(string kind) => kind switch
    {
        "install" => "content",
        "repair" => "repair",
        "launch" => "play",
        _ => "io",
    };

    private static string Disambiguate(string title, IReadOnlyDictionary<string, TaskQueueItem> existing)
    {
        var candidate = title + "（导入）";
        var index = 2;
        while (existing.ContainsKey(candidate))
        {
            candidate = title + "（导入 " + index.ToString(CultureInfo.InvariantCulture) + "）";
            index++;
        }

        return candidate;
    }

    private static IReadOnlyList<TaskQueueItem> ReadImportFile(string path, string validate, List<string> rejected)
    {
        using var document = JsonDocument.Parse(File.ReadAllText(path));
        var root = document.RootElement;

        JsonElement array;
        if (root.ValueKind == JsonValueKind.Array)
            array = root;
        else if (root.TryGetProperty("items", out var items) && items.ValueKind == JsonValueKind.Array)
            array = items;
        else
            throw new InvalidDataException("JSON 里没有 items 数组");

        var strict = validate == "strict";
        var result = new List<TaskQueueItem>();

        foreach (var element in array.EnumerateArray())
        {
            if (element.ValueKind != JsonValueKind.Object)
            {
                rejected.Add("非对象条目");
                continue;
            }

            var title = ReadText(element, "title");
            var taskId = ReadText(element, "id");
            var state = ReadText(element, "state").ToLowerInvariant();
            var kind = ReadText(element, "kind").ToLowerInvariant();
            var group = ReadText(element, "group");

            if (title.Length == 0 && strict)
            {
                rejected.Add("缺少 title");
                continue;
            }

            if (state.Length > 0 && !TaskQueueStates.IsKnown(state))
            {
                if (strict)
                {
                    rejected.Add("未知状态 " + state);
                    continue;
                }

                state = TaskQueueStates.Pending;
            }

            result.Add(new TaskQueueItem
            {
                Id = taskId.Length > 0 ? taskId : TaskQueueStore.NewId(),
                Title = title.Length > 0 ? title : "导入任务",
                Kind = kind.Length > 0 ? kind : "download",
                State = state.Length > 0 ? state : TaskQueueStates.Pending,
                Priority = Math.Clamp(ReadInt(element, "priority", 50), 10, 100),
                Attempts = Math.Max(0, ReadInt(element, "attempts", 0)),
                MaxAttempts = Math.Max(1, ReadInt(element, "maxAttempts", 3)),
                Group = group.Length > 0 ? group : "default",
                Note = ReadText(element, "note"),
                CreatedAt = DateTimeOffset.Now,
                UpdatedAt = DateTimeOffset.Now,
            });
        }

        return result;
    }

    private static string ReadText(JsonElement element, string name)
        => element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? ""
            : "";

    private static int ReadInt(JsonElement element, string name, int fallback)
        => element.TryGetProperty(name, out var value) && value.TryGetInt32(out var parsed) ? parsed : fallback;

    private static string ExportCsv(IReadOnlyList<TaskQueueItem> items)
    {
        var builder = new StringBuilder();
        builder.AppendLine("id,标题,类型,状态,优先级,尝试,最大尝试,分组,创建时间,更新时间,备注");
        foreach (var item in items)
        {
            builder.Append(Csv(item.Id)).Append(',')
                .Append(Csv(item.Title)).Append(',')
                .Append(Csv(item.Kind)).Append(',')
                .Append(Csv(item.State)).Append(',')
                .Append(item.Priority.ToString(CultureInfo.InvariantCulture)).Append(',')
                .Append(item.Attempts.ToString(CultureInfo.InvariantCulture)).Append(',')
                .Append(item.MaxAttempts.ToString(CultureInfo.InvariantCulture)).Append(',')
                .Append(Csv(item.Group)).Append(',')
                .Append(Csv(item.CreatedAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture))).Append(',')
                .Append(Csv(item.UpdatedAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture))).Append(',')
                .AppendLine(Csv(item.Note));
        }

        return builder.ToString();
    }

    private static string ExportMarkdown(IReadOnlyList<TaskQueueItem> items, bool includeHistory, string scope)
    {
        var builder = new StringBuilder();
        builder.AppendLine("# 任务队列导出");
        builder.AppendLine();
        builder.AppendLine("- 导出时间：" + DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture));
        builder.AppendLine("- 作用域：" + ScopeLabel(scope));
        builder.AppendLine("- 条目：" + items.Count.ToString(CultureInfo.InvariantCulture));
        builder.AppendLine();
        builder.AppendLine("| id | 标题 | 状态 | 优先级 | 尝试 | 分组 |");
        builder.AppendLine("| --- | --- | --- | --- | --- | --- |");
        foreach (var item in items)
        {
            builder.Append("| ").Append(item.Id).Append(" | ").Append(item.Title).Append(" | ")
                .Append(TaskQueueStates.Label(item.State)).Append(" | ")
                .Append(TaskQueueStore.PriorityName(item.Priority)).Append(" | ")
                .Append(item.Attempts.ToString(CultureInfo.InvariantCulture)).Append("/")
                .Append(item.MaxAttempts.ToString(CultureInfo.InvariantCulture)).Append(" | ")
                .Append(item.Group).AppendLine(" |");
        }

        if (!includeHistory)
            return builder.ToString();

        var events = TaskQueueStore.ViewEvents(scope, false).Take(50).ToList();
        builder.AppendLine();
        builder.AppendLine("## 最近事件");
        foreach (var evt in events)
        {
            builder.AppendLine("- " + evt.At.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)
                               + " `" + evt.TaskId + "` " + evt.Event + "：" + evt.Detail);
        }

        return builder.ToString();
    }

    private static string Csv(string value)
    {
        if (value.Length == 0)
            return "";

        var needsQuote = value.Contains(',') || value.Contains('"') || value.Contains('\n');
        return needsQuote ? "\"" + value.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"" : value;
    }

    private static string Shorten(string value, int max)
        => value.Length <= max ? value : value[..max] + "…";

    private static string ScopeLabel(string scope) => scope switch
    {
        "one" => "单个任务",
        "group" => "分组",
        "session" => "会话队列",
        "persist" => "落盘快照",
        "both" => "会话+快照",
        "global" => "全局",
        "queue" => "队列条目",
        "history" => "历史事件",
        "all" => "全部",
        _ => scope,
    };

    private static string StateLabel(string state) => state switch
    {
        "mixed" => "等待或运行中",
        _ => TaskQueueStates.Label(state),
    };

    private static string OrderLabel(string order) => order switch
    {
        "lifo" => "后进先出",
        "priority" => "优先级",
        "name" => "名称",
        "updated" => "更新时间",
        _ => "先进先出",
    };

    private static string ReasonLabel(string reason) => reason switch
    {
        "quota" => "配额不足",
        "error" => "运行时错误",
        _ => "用户请求",
    };

    private static string PurgeLabel(string purge) => purge switch
    {
        "drop" => "直接移除",
        "archive" => "归档后移除",
        _ => "保留为已取消",
    };

    private static string ModeLabel(string mode) => mode switch
    {
        "fixed" => "固定值",
        "derive" => "按待运行量推断",
        _ => "按 CPU 推断",
    };

    private static string UnitLabel(string unit) => unit switch
    {
        "perSecond" => "每秒",
        "perHour" => "每小时",
        _ => "每分钟",
    };

    private static string RateModeLabel(string mode) => mode switch
    {
        "block" => "阻塞等待",
        "drop" => "丢弃",
        _ => "推迟",
    };

    private static string WindowLabel(string window) => window switch
    {
        "lastHour" => "最近 1 小时",
        "lastDay" => "最近 24 小时",
        "lastWeek" => "最近 7 天",
        "lastMonth" => "最近 30 天",
        _ => "全部时间",
    };

    private static string ByLabel(string by) => by switch
    {
        "kind" => "类型",
        "priority" => "优先级",
        _ => "状态",
    };

    private static string FilterLabel(string filter) => filter switch
    {
        "done" => "只看完成",
        "failed" => "只看失败",
        _ => "全部",
    };

    private static string ConflictLabel(string mode) => mode switch
    {
        "replace" => "替换",
        "rename" => "改名保留",
        _ => "跳过",
    };

    // ------------------------------------------------------------ 排期与标签

    /// <summary>把任务的 NotBefore 设为指定时刻，队列到点才会放行。</summary>
    private static CapabilityResult Schedule(CapabilityContext context)
    {
        var taskId = context.Get("taskId").Trim();
        if (taskId.Length == 0)
            return CapabilityResult.Fail("TASK_NO_ID", "缺少 taskId：要排期的任务");

        var when = context.Get("when", "15m").ToLowerInvariant();
        var atRaw = context.Get("at").Trim();

        DateTimeOffset target;
        if (atRaw.Length > 0)
        {
            if (!DateTimeOffset.TryParse(atRaw, CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeLocal, out target))
                return CapabilityResult.Fail("TASK_BAD_TIME", "at 时间格式无效：" + atRaw);
        }
        else
        {
            target = DateTimeOffset.Now + ParseDelay(when);
        }

        if (context.DryRun)
            return CapabilityResult.Planned("将把任务 " + taskId + " 的开跑时间设为 "
                + target.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture));

        var book = TaskQueueStore.DiskBook(true);
        var item = book.Items.FirstOrDefault(candidate =>
            candidate.Id.Equals(taskId, StringComparison.OrdinalIgnoreCase));
        if (item is null)
            return CapabilityResult.Fail("TASK_NOT_FOUND", "队列里没有任务 " + taskId);

        item.NotBefore = target;
        item.UpdatedAt = DateTimeOffset.Now;
        TaskQueueStore.Record(book, item.Id, "schedule",
            target.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture));
        TaskQueueStore.Save(book);

        return CapabilityResult.Success("已把任务 " + item.Title + " 排到 "
            + target.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
            new[] { TaskQueueStore.SnapshotFile });
    }

    /// <summary>清掉任务的 NotBefore。</summary>
    private static CapabilityResult Unschedule(CapabilityContext context)
    {
        var taskId = context.Get("taskId").Trim();
        if (taskId.Length == 0)
            return CapabilityResult.Fail("TASK_NO_ID", "缺少 taskId：要取消排期的任务");

        if (context.DryRun)
            return CapabilityResult.Planned("将清除任务 " + taskId + " 的开跑时间");

        var book = TaskQueueStore.DiskBook(true);
        var item = book.Items.FirstOrDefault(candidate =>
            candidate.Id.Equals(taskId, StringComparison.OrdinalIgnoreCase));
        if (item is null)
            return CapabilityResult.Fail("TASK_NOT_FOUND", "队列里没有任务 " + taskId);

        var had = item.NotBefore != default;
        item.NotBefore = default;
        item.UpdatedAt = DateTimeOffset.Now;
        TaskQueueStore.Record(book, item.Id, "unschedule", had ? "已清除排期" : "本来就没有排期");
        TaskQueueStore.Save(book);

        return CapabilityResult.Success(had
            ? "已清除任务 " + item.Title + " 的开跑时间，现在可立即调度"
            : "任务 " + item.Title + " 本来就没有排期");
    }

    /// <summary>列出所有带 NotBefore 的任务。</summary>
    private static CapabilityResult ScheduleList(CapabilityContext context)
    {
        var format = context.Get("format", "txt").ToLowerInvariant();
        if (format is not ("txt" or "json" or "csv"))
            return SettingsGuard.BadArg("format", format, new[] { "txt", "json", "csv" });

        var all = TaskQueueStore.ViewItems("both", !context.DryRun);
        var scheduled = all
            .Where(item => item.NotBefore != default)
            .OrderBy(item => item.NotBefore)
            .ToList();

        if (context.DryRun)
            return CapabilityResult.Planned("将列出全部已排期任务（当前 " + scheduled.Count + " 个）");

        if (scheduled.Count == 0)
            return CapabilityResult.Success("当前没有任何已排期任务");

        var now = DateTimeOffset.Now;
        var rows = new List<IReadOnlyList<string>>();
        foreach (var item in scheduled)
        {
            var delta = item.NotBefore - now;
            rows.Add(new[]
            {
                item.Id,
                item.Title,
                item.NotBefore.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
                delta.TotalSeconds <= 0 ? "已到点" : HumanDelay(delta),
                item.State,
            });
        }

        var body = ReportTable.Render("已排期任务",
            new string[] { "ID", "标题", "开跑时间", "剩余", "状态" },
            rows.Select(r => new Dictionary<string, string>(StringComparer.Ordinal) {
                ["ID"] = r[0], ["标题"] = r[1], ["开跑时间"] = r[2], ["剩余"] = r[3], ["状态"] = r[4]
                }).ToList().AsReadOnly(), format);

        return CapabilityResult.Success("共 " + scheduled.Count + " 个已排期任务" + Environment.NewLine + body);
    }

    /// <summary>给任务打标签：标签存在 Note 字段里，用逗号分隔。</summary>
    private static CapabilityResult Tag(CapabilityContext context)
    {
        var taskId = context.Get("taskId").Trim();
        if (taskId.Length == 0)
            return CapabilityResult.Fail("TASK_NO_ID", "缺少 taskId：要打标签的任务");

        var raw = context.Get("tags").Trim();
        if (raw.Length == 0)
            return CapabilityResult.Fail("TASK_NO_TAGS", "缺少 tags：标签列表");

        var action = context.Get("action", "add").ToLowerInvariant();
        if (action is not ("add" or "remove" or "set"))
            return SettingsGuard.BadArg("action", action, new[] { "add", "remove", "set" });

        var incoming = raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (incoming.Count == 0)
            return CapabilityResult.Fail("TASK_NO_TAGS", "没有解析出任何标签");

        if (context.DryRun)
            return CapabilityResult.Planned("将把 " + string.Join("、", incoming) + " " + TagVerb(action)
                + " 到任务 " + taskId);

        var book = TaskQueueStore.DiskBook(true);
        var item = book.Items.FirstOrDefault(candidate =>
            candidate.Id.Equals(taskId, StringComparison.OrdinalIgnoreCase));
        if (item is null)
            return CapabilityResult.Fail("TASK_NOT_FOUND", "队列里没有任务 " + taskId);

        var existing = item.Note.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(tag => tag.StartsWith("tag:", StringComparison.OrdinalIgnoreCase))
            .Select(tag => tag[4..])
            .ToList();

        var others = item.Note.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(tag => !tag.StartsWith("tag:", StringComparison.OrdinalIgnoreCase))
            .ToList();

        List<string> merged;
        switch (action)
        {
            case "set":
                merged = incoming;
                break;
            case "remove":
                merged = existing.Where(tag => !incoming.Contains(tag, StringComparer.OrdinalIgnoreCase)).ToList();
                break;
            default:
                merged = existing.ToList();
                foreach (var tag in incoming)
                {
                    if (!merged.Contains(tag, StringComparer.OrdinalIgnoreCase))
                        merged.Add(tag);
                }
                break;
        }

        item.Note = string.Join(",", others.Concat(merged.Select(tag => "tag:" + tag)));
        item.UpdatedAt = DateTimeOffset.Now;
        TaskQueueStore.Record(book, item.Id, "tag", action + ":" + string.Join("|", merged));
        TaskQueueStore.Save(book);

        return CapabilityResult.Success("任务 " + item.Title + " 现有标签："
            + (merged.Count == 0 ? "（无）" : string.Join("、", merged)));
    }

    /// <summary>按标签筛选任务。</summary>
    private static CapabilityResult FilterByTag(CapabilityContext context)
    {
        var raw = context.Get("tags").Trim();
        if (raw.Length == 0)
            return CapabilityResult.Fail("TASK_NO_TAGS", "缺少 tags：标签列表");

        var wanted = raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        var mode = context.Get("mode", "any").ToLowerInvariant();
        if (mode is not ("any" or "all"))
            return SettingsGuard.BadArg("mode", mode, new[] { "any", "all" });

        var format = context.Get("format", "txt").ToLowerInvariant();
        if (format is not ("txt" or "json" or "csv"))
            return SettingsGuard.BadArg("format", format, new[] { "txt", "json", "csv" });

        var all = TaskQueueStore.ViewItems("both", !context.DryRun);
        var matched = all.Where(item =>
        {
            var tags = TagsOf(item);
            return mode == "all"
                ? wanted.All(tag => tags.Contains(tag, StringComparer.OrdinalIgnoreCase))
                : wanted.Any(tag => tags.Contains(tag, StringComparer.OrdinalIgnoreCase));
        }).ToList();

        if (context.DryRun)
            return CapabilityResult.Planned("将按标签 " + string.Join("、", wanted) + "（" + mode + "）筛选任务");

        if (matched.Count == 0)
            return CapabilityResult.Success("没有任务命中标签 " + string.Join("、", wanted));

        var rows = new List<IReadOnlyList<string>>();
        foreach (var item in matched)
        {
            rows.Add(new[]
            {
                item.Id,
                item.Title,
                string.Join("|", TagsOf(item)),
                item.State,
            });
}
        return CapabilityResult.Success("已完成标签筛选");

}
    private static IReadOnlyList<string> TagsOf(TaskQueueItem item)
        => item.Note.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(tag => tag.StartsWith("tag:", StringComparison.OrdinalIgnoreCase))
            .Select(tag => tag[4..])
            .ToList();

    private static string TagVerb(string action) => action switch
    {
        "remove" => "移除",
        "set" => "重设为",
        _ => "添加",
    };

    /// <summary>把相对延迟轴解析成时间跨度。</summary>
    private static TimeSpan ParseDelay(string when) => when switch
    {
        "now" => TimeSpan.Zero,
        "5m" => TimeSpan.FromMinutes(5),
        "1h" => TimeSpan.FromHours(1),
        "6h" => TimeSpan.FromHours(6),
        "1d" => TimeSpan.FromDays(1),
        _ => TimeSpan.FromMinutes(15),
    };

    /// <summary>把时间差写成人话。</summary>
    private static string HumanDelay(TimeSpan delta)
    {
        if (delta.TotalSeconds <= 0)
            return "已到点";
        if (delta.TotalMinutes < 1)
            return (int)delta.TotalSeconds + " 秒后";
        if (delta.TotalHours < 1)
            return (int)delta.TotalMinutes + " 分钟后";
        if (delta.TotalDays < 1)
            return (int)delta.TotalHours + " 小时后";
        return (int)delta.TotalDays + " 天后";
    }

    private static string PruneLabel(string prune) => prune switch
    {
        "olderThan30" => "30 天前",
        "all" => "全部记录",
        _ => "7 天前",
    };
}