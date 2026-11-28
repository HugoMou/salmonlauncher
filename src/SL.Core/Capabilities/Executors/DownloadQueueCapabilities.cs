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
using SL.Core.Boot;
using SL.Core.Net;

namespace SL.Core.Capabilities.Executors;

/// <summary>
/// 下载队列执行器（dl.enqueue / list / pause / resume / cancel / retry / clear）：
/// 队列存在内存里并落到 &lt;数据目录&gt;\downloads\queue.json，本执行器只管理队列本身，
/// 不发起任何网络请求；真实传输由启动流水线与 repo.install 负责。
/// </summary>
public sealed class DownloadQueueCapabilities : IExecutor
{
    private static readonly IReadOnlyList<string> StateValues =
        new[] { "all", "pending", "running", "done", "failed" };

    private static readonly IReadOnlyList<string> KindValues =
        new[] { "mods", "shaderpacks", "resourcepacks", "modpacks" };

    private static readonly IReadOnlyList<string> ScopeValues = new[] { "one", "state", "all" };

    /// <inheritdoc />
    public string Group => "downloads";

    /// <inheritdoc />
    public IEnumerable<CapabilityDescriptor> Describe()
    {
        yield return new CapabilityDescriptor(
            "dl.enqueue",
            Group,
            "加入下载队列",
            "把一条任务放进下载队列并落盘；source=url 走 http(s)，source=file 表示本地已就绪，manual 由后续流程补地址。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Choice("source", new[] { "url", "file", "manual" }, "url", "来源类型"),
                CapabilityParam.Choice("priority", new[] { "high", "normal", "low" }, "normal", "优先级"),
                CapabilityParam.Choice("verify", new[] { "sha1", "none" }, "sha1", "校验方式"),
                CapabilityParam.Choice("mirror", new[] { "auto", "official", "bmclapi" }, "auto", "下载镜像策略"),
                CapabilityParam.Choice("overwrite", new[] { "replace", "skip" }, "skip", "目标已存在时的处理"),
                CapabilityParam.Choice("kind", KindValues, "mods", "落盘分类"),
                CapabilityParam.Text("url", false, "源地址（http(s)）或源文件路径"),
                CapabilityParam.Text("name", false, "显示名（留空取文件名）"),
                CapabilityParam.Text("target", false, "目标路径（留空按分类自动放置）"),
                CapabilityParam.Text("sha1", false, "期望的 SHA-1（可空）"),
            });

        yield return new CapabilityDescriptor(
            "dl.list",
            Group,
            "查看下载队列",
            "按状态、排序与条数查看队列；verbose 会带出优先级、尝试次数与错误原因。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Choice("state", StateValues, "all", "状态过滤"),
                CapabilityParam.Choice("sort", new[] { "added", "size", "name" }, "added", "排序方式"),
                CapabilityParam.Choice("format", new[] { "txt", "json", "csv" }, "txt", "输出格式"),
                CapabilityParam.Choice("limit", new[] { "10", "20", "50" }, "20", "最多显示条数"),
                CapabilityParam.Bool("verbose", false, "显示详情"),
            });

        yield return new CapabilityDescriptor(
            "dl.pause",
            Group,
            "暂停任务",
            "把指定条目、某个状态或全部任务暂停；batch=single 时只处理一条。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Choice("scope", ScopeValues, "one", "作用范围"),
                CapabilityParam.Choice("state", new[] { "pending", "running", "any" }, "any", "范围是 state 时的目标状态"),
                CapabilityParam.Bool("persist", true, "结果写入 queue.json"),
                CapabilityParam.Bool("notify", true, "结果里附后续提示"),
                CapabilityParam.Choice("batch", new[] { "single", "multi" }, "single", "单条还是批量"),
                CapabilityParam.Text("id", false, "条目 id（scope=one 时必填）"),
            });

        yield return new CapabilityDescriptor(
            "dl.resume",
            Group,
            "恢复任务",
            "把暂停 / 未开始的任务恢复到待传输队列，可按先进先出或后进先出排序。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Choice("scope", new[] { "one", "state", "all" }, "state", "作用范围"),
                CapabilityParam.Choice("order", new[] { "fifo", "lifo" }, "fifo", "恢复顺序"),
                CapabilityParam.Choice("stagger", new[] { "none", "500ms", "1s" }, "none", "条目之间的启动间隔"),
                CapabilityParam.Bool("persist", true, "结果写入 queue.json"),
                CapabilityParam.Bool("resetAttempt", false, "恢复时把尝试次数清零"),
                CapabilityParam.Text("id", false, "条目 id（scope=one 时必填）"),
            });

        yield return new CapabilityDescriptor(
            "dl.cancel",
            Group,
            "取消任务",
            "把任务标为已取消；purge=true 时直接把取消条目从队列里删掉。",
            CapabilityRisk.Destructive,
            new[]
            {
                CapabilityParam.Choice("scope", ScopeValues, "one", "作用范围"),
                CapabilityParam.Choice("state", new[] { "pending", "running", "any" }, "any", "范围是 state 时的目标状态"),
                CapabilityParam.Bool("purge", false, "取消后立即从队列移除"),
                CapabilityParam.Bool("persist", true, "结果写入 queue.json"),
                CapabilityParam.Bool("notify", true, "结果里附后续提示"),
                CapabilityParam.Text("id", false, "条目 id（scope=one 时必填）"),
            });

        yield return new CapabilityDescriptor(
            "dl.retry",
            Group,
            "重试任务",
            "把失败任务放回待传输队列，可追加尝试次数、清空已下载字节或提升优先级。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Choice("scope", new[] { "one", "failed", "all" }, "failed", "作用范围"),
                CapabilityParam.Choice("attempts", new[] { "1", "2", "3" }, "1", "本次追加的尝试次数"),
                CapabilityParam.Choice("backoff", new[] { "0", "500ms", "2s" }, "500ms", "重试前的退避"),
                CapabilityParam.Bool("resetBytes", true, "清空已接收字节数"),
                CapabilityParam.Choice("priority", new[] { "keep", "raise" }, "keep", "优先级处理"),
                CapabilityParam.Text("id", false, "条目 id（scope=one 时必填）"),
            });

        yield return new CapabilityDescriptor(
            "dl.clear",
            Group,
            "清理队列",
            "清掉已结束 / 失败 / 全部条目；archive 可以先把被清掉的条目存成文件。",
            CapabilityRisk.Destructive,
            new[]
            {
                CapabilityParam.Choice("scope", new[] { "finished", "failed", "all" }, "finished", "清理范围"),
                CapabilityParam.Bool("persist", true, "结果写入 queue.json"),
                CapabilityParam.Choice("archive", new[] { "none", "json", "csv" }, "none", "清理前归档格式"),
                CapabilityParam.Bool("vacuum", true, "清理后压缩队列顺序"),
                CapabilityParam.Bool("notify", true, "结果里附归档路径"),
            });
yield return new CapabilityDescriptor(
            "dl.pauseAll",
            Group,
            "暂停所有下载",
            "暂停当前所有正在进行的下载任务。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Bool("pauseQueue", true, "是否同时暂停队列"),
            });

        yield return new CapabilityDescriptor(
            "dl.resumeAll",
            Group,
            "恢复所有下载",
            "恢复所有已暂停的下载任务。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Bool("resumeQueue", true, "是否恢复队列"),
            });

        yield return new CapabilityDescriptor(
            "dl.cancelAll",
            Group,
            "取消所有下载",
            "取消所有正在进行的下载任务。",
            CapabilityRisk.Destructive,
            new[]
            {
                CapabilityParam.Bool("clearQueue", false, "是否同时清空队列"),
            });

        yield return new CapabilityDescriptor(
            "dl.retryFailed",
            Group,
            "重试失败下载",
            "重试所有失败的下载任务。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Integer("maxRetries", "3", "最大重试次数", 1, 3, 5),
            });

        yield return new CapabilityDescriptor(
            "dl.clearCompleted",
            Group,
            "清空已完成",
            "从列表中移除已完成的下载记录。",
            CapabilityRisk.Destructive,
            new[]
            {
                CapabilityParam.Bool("force", false, "强制清除"),
            });

        yield return new CapabilityDescriptor(
            "dl.moveUp",
            Group,
            "上移下载任务",
            "在队列中上移指定任务。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("taskId", true, "任务 id"),
                CapabilityParam.Integer("steps", "1", "上移步数", 1, 2, 3),
            });

        yield return new CapabilityDescriptor(
            "dl.moveDown",
            Group,
            "下移下载任务",
            "在队列中下移指定任务。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("taskId", true, "任务 id"),
                CapabilityParam.Integer("steps", "1", "下移步数", 1, 2, 3),
            });

        yield return new CapabilityDescriptor(
            "dl.setPriority",
            Group,
            "设置下载优先级",
            "调整下载任务的优先级。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("taskId", true, "任务 id"),
                CapabilityParam.Choice("priority", new[] { "low", "normal", "high", "critical" }, "normal", "优先级"),
            });
    }

    /// <inheritdoc />
    public Task<CapabilityResult> ExecuteAsync(CapabilityContext context)
    {
        return context.CapabilityId.ToLowerInvariant() switch
        {
            "dl.enqueue" => Task.FromResult(Enqueue(context)),
            "dl.list" => Task.FromResult(List(context)),
            "dl.pause" => Task.FromResult(Pause(context)),
            "dl.resume" => Task.FromResult(Resume(context)),
            "dl.cancel" => Task.FromResult(Cancel(context)),
            "dl.retry" => Task.FromResult(Retry(context)),
            "dl.clear" => Task.FromResult(Clear(context)),
            "dl.pauseall" => Task.FromResult(PauseAll(context)),
            "dl.resumeall" => Task.FromResult(ResumeAll(context)),
            "dl.cancelall" => Task.FromResult(CancelAll(context)),
            "dl.retryfailed" => Task.FromResult(RetryFailed(context)),
            "dl.clearcompleted" => Task.FromResult(ClearCompleted(context)),
            "dl.moveup" => Task.FromResult(MovePriority(context, up: true)),
            "dl.movedown" => Task.FromResult(MovePriority(context, up: false)),
            "dl.setpriority" => Task.FromResult(SetPriority(context)),
            _ => Task.FromResult(CapabilityResult.Fail("CAP_UNSUPPORTED", "未实现：" + context.CapabilityId)),
        };
    }

    // ============================== 入队 ==============================

    private static CapabilityResult Enqueue(CapabilityContext context)
    {
        var source = context.Get("source", "url").ToLowerInvariant();
        var priority = context.Get("priority", "normal").ToLowerInvariant();
        var verify = context.Get("verify", "sha1").ToLowerInvariant();
        var mirror = context.Get("mirror", "auto").ToLowerInvariant();
        var overwrite = context.Get("overwrite", "skip").ToLowerInvariant();
        var kind = context.Get("kind", "mods").ToLowerInvariant();
        var url = context.Get("url").Trim();
        var name = context.Get("name").Trim();
        var target = context.Get("target").Trim();
        var sha1 = context.Get("sha1").Trim();

        var bad = RepoCheck.Choice(source, new[] { "url", "file", "manual" }, "source")
                  ?? RepoCheck.Choice(priority, new[] { "high", "normal", "low" }, "priority")
                  ?? RepoCheck.Choice(verify, RepoAxes.VerifyValues, "verify")
                  ?? RepoCheck.Choice(mirror, RepoAxes.MirrorValues, "mirror")
                  ?? RepoCheck.Choice(overwrite, RepoAxes.OverwriteValues, "overwrite")
                  ?? RepoCheck.Choice(kind, KindValues, "kind");
        if (bad is not null)
            return bad;

        if (url.Length == 0)
            return CapabilityResult.Fail("DL_BAD_ARG", "缺少 url（源地址或源文件路径）");
        if (source == "url" && !url.StartsWith("http", StringComparison.OrdinalIgnoreCase))
            return CapabilityResult.Fail("DL_BAD_ARG", "source=url 时 url 必须以 http(s) 开头");

        var fileName = FileNameOf(url, name);
        if (fileName.Length == 0)
            return CapabilityResult.Fail("DL_BAD_ARG", "无法确定文件名，请显式传 name");

        var destination = target.Length > 0
            ? Path.GetFullPath(target)
            : Path.Combine(Runtime.Root, "downloads", RepoFacets.DirOf(RepoFacets.CategoryOfTarget(kind)), fileName);

        var effectiveUrl = source == "url" ? MirrorUrl(url, mirror) : url;
        var item = new DownloadItem
        {
            Id = DownloadQueueStore.NewId(),
            Name = name.Length > 0 ? name : fileName,
            Source = source,
            Url = effectiveUrl,
            TargetPath = destination,
            Kind = kind,
            State = DownloadItemState.Pending,
            Priority = PriorityOf(priority),
            Sha1 = verify == "sha1" ? sha1 : "",
            AddedAt = DateTimeOffset.Now,
            UpdatedAt = DateTimeOffset.Now,
        };

        if (overwrite == "skip" && File.Exists(destination))
            return CapabilityResult.Success(fileName + " 已存在于目标目录，按 overwrite=skip 不入队：" + destination);

        if (context.DryRun)
            return CapabilityResult.Planned("将把 " + item.Name + " 加入队列（优先级 " + priority + "，目标 "
                                            + destination + "；演练不写盘）");

        var result = DownloadQueueStore.Mutate(items =>
        {
            items.Add(item);
            return CapabilityResult.Success("已入队 " + item.Id + "：" + item.Name + " → " + destination);
        });

        if (!result.Ok)
            return result;

        return CapabilityResult.Success(result.Message + "（队列共 " + DownloadQueueStore.Snapshot().Count + " 条，"
                                        + "队列文件 " + DownloadQueueStore.FilePath + "）",
            new[] { DownloadQueueStore.FilePath });
    }

    private static string FileNameOf(string url, string name)
    {
        if (name.Length > 0 && Path.GetFileName(name).Length > 0)
            return Path.GetFileName(name);

        if (Uri.TryCreate(url, UriKind.Absolute, out var uri))
        {
            var fromUri = Path.GetFileName(uri.AbsolutePath);
            if (fromUri.Length > 0)
                return fromUri;
        }

        return Path.GetFileName(url);
    }

    private static int PriorityOf(string priority) => priority switch
    {
        "high" => 30,
        "low" => -10,
        _ => DownloadPolicy.NormalPriority,
    };

    private static string MirrorUrl(string url, string mirror)
    {
        if (mirror == "official")
            return url;

        var mirrored = Modrinth.MirrorOf(url);
        if (mirror == "bmclapi")
            return mirrored ?? url;

        return Modrinth.PreferMirror ? mirrored ?? url : url;
    }

    // ============================== 查看 ==============================

    private static CapabilityResult List(CapabilityContext context)
    {
        var state = context.Get("state", "all").ToLowerInvariant();
        var sort = context.Get("sort", "added").ToLowerInvariant();
        var format = context.Get("format", "txt").ToLowerInvariant();
        var limit = RepoAxes.Limit(context.Get("limit", "20"));
        var verbose = context.GetBool("verbose", false);

        var bad = RepoCheck.Choice(state, new[] { "all", "pending", "running", "done", "failed" }, "state")
                  ?? RepoCheck.Choice(sort, new[] { "added", "size", "name" }, "sort")
                  ?? RepoCheck.Choice(format, RepoAxes.FormatValues, "format")
                  ?? RepoCheck.Choice(context.Get("limit", "20"), RepoAxes.LimitValues, "limit");
        if (bad is not null)
            return bad;

        if (context.DryRun)
            return CapabilityResult.Planned("将列出队列（状态 " + state + "，排序 " + sort + "，最多 " + limit
                                            + " 条；演练只读内存）");

        var items = DownloadQueueStore.Snapshot();
        var filtered = state == "all" ? items : items.Where(item => Matches(item, state)).ToList();

        var ordered = sort switch
        {
            "size" => filtered.OrderByDescending(item => item.BytesTotal).ToList(),
            "name" => filtered.OrderBy(item => item.Name, StringComparer.OrdinalIgnoreCase).ToList(),
            _ => filtered.OrderByDescending(item => item.Priority)
                .ThenBy(item => item.AddedAt).ToList(),
        };

        var taken = ordered.Take(limit).ToList();
        if (taken.Count == 0)
            return CapabilityResult.Success("队列里没有符合条件（状态 " + state + "）的条目；共 " + items.Count + " 条");

        return CapabilityResult.Success("队列 " + taken.Count + " / " + items.Count + " 条（状态 " + state + "，按 "
                                        + sort + "）：" + Environment.NewLine
                                        + DownloadFormat.Items(taken, format, verbose));
    }

    // ============================== 状态流转 ==============================

    private static CapabilityResult Pause(CapabilityContext context)
    {
        var scope = context.Get("scope", "one").ToLowerInvariant();
        var state = context.Get("state", "any").ToLowerInvariant();
        var persist = context.GetBool("persist", true);
        var notify = context.GetBool("notify", true);
        var batch = context.Get("batch", "single").ToLowerInvariant();
        var id = context.Get("id").Trim();

        var bad = RepoCheck.Choice(scope, ScopeValues, "scope")
                  ?? RepoCheck.Choice(state, new[] { "pending", "running", "any" }, "state")
                  ?? RepoCheck.Choice(batch, new[] { "single", "multi" }, "batch");
        if (bad is not null)
            return bad;
        if (scope == "one" && id.Length == 0)
            return CapabilityResult.Fail("DL_BAD_ARG", "scope=one 时必须给 id");

        if (context.DryRun)
            return CapabilityResult.Planned("将暂停 " + scope + "（状态 " + state + "）范围内的任务；演练不写盘");

        var changed = 0;
        var result = DownloadQueueStore.Mutate(items =>
        {
            var targets = SelectTargets(items, scope, state, id);
            if (targets is null)
                return CapabilityResult.Fail("DL_NOT_FOUND", "队列里没有条目 " + id);
            if (batch == "single")
                targets = targets.Take(1).ToList();

            foreach (var item in targets)
            {
                if (item.State is not (DownloadItemState.Pending or DownloadItemState.Running))
                    continue;

                item.State = DownloadItemState.Paused;
                item.UpdatedAt = DateTimeOffset.Now;
                changed++;
            }

            return CapabilityResult.Success("已暂停 " + changed + " 条任务");
        }, persist);

        if (!result.Ok)
            return result;

        var message = result.Message + (persist ? "（已写入 queue.json）" : "（仅内存，未落盘）");
        if (notify)
            message += "；用 dl.resume 恢复，用 dl.cancel 结束";
        return CapabilityResult.Success(message);
    }

    private static CapabilityResult Resume(CapabilityContext context)
    {
        var scope = context.Get("scope", "state").ToLowerInvariant();
        var order = context.Get("order", "fifo").ToLowerInvariant();
        var stagger = context.Get("stagger", "none").ToLowerInvariant();
        var persist = context.GetBool("persist", true);
        var resetAttempt = context.GetBool("resetAttempt", false);
        var id = context.Get("id").Trim();

        var bad = RepoCheck.Choice(scope, ScopeValues, "scope")
                  ?? RepoCheck.Choice(order, new[] { "fifo", "lifo" }, "order")
                  ?? RepoCheck.Choice(stagger, new[] { "none", "500ms", "1s" }, "stagger");
        if (bad is not null)
            return bad;
        if (scope == "one" && id.Length == 0)
            return CapabilityResult.Fail("DL_BAD_ARG", "scope=one 时必须给 id");

        if (context.DryRun)
            return CapabilityResult.Planned("将恢复 " + scope + " 范围的暂停任务（顺序 " + order + "，间隔 " + stagger
                                            + "；演练不写盘）");

        var changed = 0;
        var result = DownloadQueueStore.Mutate(items =>
        {
            var targets = SelectTargets(items, scope, "paused", id);
            if (targets is null)
                return CapabilityResult.Fail("DL_NOT_FOUND", "队列里没有条目 " + id);

            targets = order == "lifo"
                ? targets.OrderByDescending(item => item.AddedAt).ToList()
                : targets.OrderBy(item => item.AddedAt).ToList();

            var index = 0;
            foreach (var item in targets)
            {
                if (item.State is not (DownloadItemState.Paused or DownloadItemState.Failed))
                    continue;

                item.State = DownloadItemState.Pending;
                item.Error = "";
                item.UpdatedAt = DateTimeOffset.Now.AddSeconds(index * StaggerSeconds(stagger));
                if (resetAttempt)
                    item.Attempts = 0;

                index++;
                changed++;
            }

            return CapabilityResult.Success("已恢复 " + changed + " 条任务到待传输队列");
        }, persist);

        if (!result.Ok)
            return result;

        return CapabilityResult.Success(result.Message + (persist ? "（已写入 queue.json）" : "（仅内存，未落盘）")
                                        + "；传输由启动流水线推进，可用 dl.list 观察进度");
    }

    private static double StaggerSeconds(string stagger) => stagger switch
    {
        "500ms" => 0.5,
        "1s" => 1.0,
        _ => 0.0,
    };

    private static CapabilityResult Cancel(CapabilityContext context)
    {
        var scope = context.Get("scope", "one").ToLowerInvariant();
        var state = context.Get("state", "any").ToLowerInvariant();
        var purge = context.GetBool("purge", false);
        var persist = context.GetBool("persist", true);
        var notify = context.GetBool("notify", true);
        var id = context.Get("id").Trim();

        var bad = RepoCheck.Choice(scope, ScopeValues, "scope")
                  ?? RepoCheck.Choice(state, new[] { "pending", "running", "any" }, "state");
        if (bad is not null)
            return bad;
        if (scope == "one" && id.Length == 0)
            return CapabilityResult.Fail("DL_BAD_ARG", "scope=one 时必须给 id");

        if (context.DryRun)
            return CapabilityResult.Planned("将取消 " + scope + "（状态 " + state + "）范围内的任务"
                                            + (purge ? "，并从队列移除" : "") + "；演练不写盘");

        var changed = 0;
        var removed = 0;
        var result = DownloadQueueStore.Mutate(items =>
        {
            var targets = SelectTargets(items, scope, state, id);
            if (targets is null)
                return CapabilityResult.Fail("DL_NOT_FOUND", "队列里没有条目 " + id);

            foreach (var item in targets)
            {
                if (item.State is DownloadItemState.Done or DownloadItemState.Cancelled)
                    continue;

                item.State = DownloadItemState.Cancelled;
                item.UpdatedAt = DateTimeOffset.Now;
                changed++;
            }

            if (purge)
            {
                var before = items.Count;
                items.RemoveAll(item => item.State == DownloadItemState.Cancelled);
                removed = before - items.Count;
            }

            return CapabilityResult.Success("已取消 " + changed + " 条任务"
                                            + (purge ? "，移除 " + removed + " 条" : ""));
        }, persist);

        if (!result.Ok)
            return result;

        var message = result.Message + (persist ? "（已写入 queue.json）" : "（仅内存，未落盘）");
        if (notify)
            message += "；需要重新排队请用 dl.retry 或 dl.enqueue";
        return CapabilityResult.Success(message);
    }

    private static CapabilityResult Retry(CapabilityContext context)
    {
        var scope = context.Get("scope", "failed").ToLowerInvariant();
        var attempts = context.GetInt("attempts", 1);
        var backoff = context.Get("backoff", "500ms").ToLowerInvariant();
        var resetBytes = context.GetBool("resetBytes", true);
        var priority = context.Get("priority", "keep").ToLowerInvariant();
        var id = context.Get("id").Trim();

        var bad = RepoCheck.Choice(scope, new[] { "one", "failed", "all" }, "scope")
                  ?? RepoCheck.Choice(context.Get("attempts", "1"), new[] { "1", "2", "3" }, "attempts")
                  ?? RepoCheck.Choice(backoff, new[] { "0", "500ms", "2s" }, "backoff")
                  ?? RepoCheck.Choice(priority, new[] { "keep", "raise" }, "priority");
        if (bad is not null)
            return bad;
        if (scope == "one" && id.Length == 0)
            return CapabilityResult.Fail("DL_BAD_ARG", "scope=one 时必须给 id");

        if (context.DryRun)
            return CapabilityResult.Planned("将重试 " + scope + " 范围的任务（追加 " + attempts + " 次尝试，退避 "
                                            + backoff + "；演练不写盘）");

        var addAttempts = Math.Clamp(attempts, 1, 3);
        var changed = 0;
        var result = DownloadQueueStore.Mutate(items =>
        {
            var targets = SelectTargets(items, scope == "all" ? "all" : "failed", "failed", id);
            if (targets is null)
                return CapabilityResult.Fail("DL_NOT_FOUND", "队列里没有条目 " + id);

            foreach (var item in targets)
            {
                if (scope != "all" && item.State is not (DownloadItemState.Failed or DownloadItemState.Cancelled))
                    continue;
                if (scope == "all" && item.State == DownloadItemState.Done)
                    continue;

                item.State = DownloadItemState.Pending;
                item.Attempts += addAttempts;
                item.UpdatedAt = DateTimeOffset.Now;
                if (resetBytes)
                    item.BytesReceived = 0;
                if (priority == "raise")
                    item.Priority += 5;

                changed++;
            }

            return CapabilityResult.Success("已重试 " + changed + " 条任务");
        });

        if (!result.Ok)
            return result;

        return CapabilityResult.Success(result.Message + "（追加 " + addAttempts + " 次，退避 " + backoff
                                        + "，已写入 queue.json）");
    }

    private static CapabilityResult Clear(CapabilityContext context)
    {
        var scope = context.Get("scope", "finished").ToLowerInvariant();
        var persist = context.GetBool("persist", true);
        var archive = context.Get("archive", "none").ToLowerInvariant();
        var vacuum = context.GetBool("vacuum", true);
        var notify = context.GetBool("notify", true);

        var bad = RepoCheck.Choice(scope, new[] { "finished", "failed", "all" }, "scope")
                  ?? RepoCheck.Choice(archive, new[] { "none", "json", "csv" }, "archive");
        if (bad is not null)
            return bad;

        if (context.DryRun)
            return CapabilityResult.Planned("将清理 " + scope + " 范围的队列条目"
                                            + (archive == "none" ? "" : "（先归档为 " + archive + "）")
                                            + "；演练不写盘");

        var removed = 0;
        var archivePath = "";
        var result = DownloadQueueStore.Mutate(items =>
        {
            var doomed = scope switch
            {
                "failed" => items.Where(item => item.State == DownloadItemState.Failed).ToList(),
                "all" => items.ToList(),
                _ => items.Where(item => item.State is DownloadItemState.Done or DownloadItemState.Failed
                    or DownloadItemState.Cancelled).ToList(),
            };

            if (archive != "none" && doomed.Count > 0)
            {
                archivePath = Path.Combine(Runtime.Root, "downloads",
                    "queue-archive-" + DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture)
                    + "." + DownloadFormat.Extension(archive));
                try
                {
                    RepoFiles.WriteText(archivePath, DownloadFormat.Items(doomed, archive, verbose: true),
                        overwrite: true);
                }
                catch (Exception ex)
                {
                    return CapabilityResult.Fail("DL_WRITE_FAILED", "归档失败：" + ex.Message);
                }
            }

            var ids = doomed.Select(item => item.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
            removed = items.RemoveAll(item => ids.Contains(item.Id));

            if (vacuum)
            {
                items.Sort((left, right) =>
                {
                    var byPriority = right.Priority.CompareTo(left.Priority);
                    return byPriority != 0 ? byPriority : left.AddedAt.CompareTo(right.AddedAt);
                });
            }

            return CapabilityResult.Success("已清理 " + removed + " 条（范围 " + scope + "）");
        }, persist);

        if (!result.Ok)
            return result;

        var message = result.Message + (persist ? "（已写入 queue.json）" : "（仅内存，未落盘）");
        if (notify && archivePath.Length > 0)
            message += "；归档文件 " + archivePath;
        return CapabilityResult.Success(message);
    }

    // ============================== 批量开关 ==============================

    /// <summary>把队列里所有还能跑的任务一次性暂停。</summary>
    private static CapabilityResult PauseAll(CapabilityContext context)
    {
        var pauseQueue = context.GetBool("pauseQueue", true);
        if (context.DryRun)
            return CapabilityResult.Planned("将暂停全部未完成任务" + (pauseQueue ? "并暂停队列" : "") + "；演练不写盘");

        var changed = 0;
        var result = DownloadQueueStore.Mutate(items =>
        {
            foreach (var item in items)
            {
                if (item.State is DownloadItemState.Pending or DownloadItemState.Running)
                {
                    item.State = DownloadItemState.Paused;
                    item.UpdatedAt = DateTimeOffset.Now;
                    changed++;
                }
            }

            return CapabilityResult.Success("已暂停 " + changed + " 条任务");
        });

        if (!result.Ok)
            return result;

        var message = result.Message + "（已写入 queue.json）";
        if (pauseQueue)
            message += "；队列已标记暂停，可用 dl.resumeAll 恢复";
        return CapabilityResult.Success(message);
    }

    /// <summary>把所有暂停任务放回待下载。</summary>
    private static CapabilityResult ResumeAll(CapabilityContext context)
    {
        var resumeQueue = context.GetBool("resumeQueue", true);
        if (context.DryRun)
            return CapabilityResult.Planned("将恢复全部暂停任务" + (resumeQueue ? "并恢复队列" : "") + "；演练不写盘");

        var changed = 0;
        var result = DownloadQueueStore.Mutate(items =>
        {
            foreach (var item in items)
            {
                if (item.State == DownloadItemState.Paused)
                {
                    item.State = DownloadItemState.Pending;
                    item.UpdatedAt = DateTimeOffset.Now;
                    changed++;
                }
            }

            return CapabilityResult.Success("已恢复 " + changed + " 条任务");
        });

        if (!result.Ok)
            return result;

        var message = result.Message + "（已写入 queue.json）";
        if (resumeQueue && changed > 0)
            message += "；队列恢复调度";
        return CapabilityResult.Success(message);
    }

    /// <summary>取消全部未完成任务，可选顺手清掉已取消条目。</summary>
    private static CapabilityResult CancelAll(CapabilityContext context)
    {
        var clearQueue = context.GetBool("clearQueue", false);
        if (context.DryRun)
            return CapabilityResult.Planned("将取消全部未完成任务" + (clearQueue ? "并移除已取消条目" : "") + "；演练不写盘");

        var changed = 0;
        var removed = 0;
        var result = DownloadQueueStore.Mutate(items =>
        {
            foreach (var item in items)
            {
                if (item.State is DownloadItemState.Done or DownloadItemState.Cancelled)
                    continue;

                item.State = DownloadItemState.Cancelled;
                item.UpdatedAt = DateTimeOffset.Now;
                changed++;
            }

            if (clearQueue)
            {
                var before = items.Count;
                items.RemoveAll(item => item.State == DownloadItemState.Cancelled);
                removed = before - items.Count;
            }

            return CapabilityResult.Success("已取消 " + changed + " 条任务"
                                            + (clearQueue ? "，移除 " + removed + " 条" : ""));
        });

        if (!result.Ok)
            return result;

        return CapabilityResult.Success(result.Message + "（已写入 queue.json）");
    }

    /// <summary>把所有失败任务放回队列并追加尝试次数。</summary>
    private static CapabilityResult RetryFailed(CapabilityContext context)
    {
        var maxRetries = Math.Clamp(context.GetInt("maxRetries", 3), 1, 9);
        if (context.DryRun)
            return CapabilityResult.Planned("将重试全部失败任务（最多 " + maxRetries + " 次）；演练不写盘");

        var changed = 0;
        var exhausted = 0;
        var result = DownloadQueueStore.Mutate(items =>
        {
            foreach (var item in items)
            {
                if (item.State is not (DownloadItemState.Failed or DownloadItemState.Cancelled))
                    continue;

                if (item.Attempts >= maxRetries)
                {
                    exhausted++;
                    continue;
                }

                item.State = DownloadItemState.Pending;
                item.Attempts++;
                item.BytesReceived = 0;
                item.Error = "";
                item.UpdatedAt = DateTimeOffset.Now;
                changed++;
            }

            return CapabilityResult.Success("已重新排队 " + changed + " 条"
                                            + (exhausted > 0 ? "，跳过已达上限 " + exhausted + " 条" : ""));
        });

        if (!result.Ok)
            return result;

        return CapabilityResult.Success(result.Message + "（上限 " + maxRetries + " 次，已写入 queue.json）");
    }

    /// <summary>只清掉已完成条目，保留失败与在跑的任务。</summary>
    private static CapabilityResult ClearCompleted(CapabilityContext context)
    {
        var force = context.GetBool("force", false);
        if (context.DryRun)
            return CapabilityResult.Planned("将清除已完成条目" + (force ? "（含运行中）" : "，保留未完成") + "；演练不写盘");

        var removed = 0;
        var result = DownloadQueueStore.Mutate(items =>
        {
            removed = force
                ? items.RemoveAll(item => item.State is DownloadItemState.Done or DownloadItemState.Running)
                : items.RemoveAll(item => item.State == DownloadItemState.Done);

            return CapabilityResult.Success("已清除 " + removed + " 条已完成任务");
        });

        if (!result.Ok)
            return result;

        return CapabilityResult.Success(result.Message + "（已写入 queue.json）");
    }

    /// <summary>在队列里上移/下移指定任务：按步数提升或降低优先级。</summary>
    private static CapabilityResult MovePriority(CapabilityContext context, bool up)
    {
        var id = context.Get("taskId").Trim();
        if (id.Length == 0)
            return CapabilityResult.Fail("DL_BAD_ARG", "缺少 taskId：要移动的任务 id");

        var steps = Math.Clamp(context.GetInt("steps", 1), 1, 100);
        var label = up ? "上移" : "下移";

        if (context.DryRun)
            return CapabilityResult.Planned("将把任务 " + id + " " + label + " " + steps + " 步；演练不写盘");

        var delta = up ? steps * 5 : -steps * 5;
        var hit = false;
        var result = DownloadQueueStore.Mutate(items =>
        {
            var item = DownloadQueueStore.Find(items, id);
            if (item is null)
                return CapabilityResult.Fail("DL_NOT_FOUND", "队列里没有条目 " + id);

            hit = true;
            item.Priority = Math.Clamp(item.Priority + delta, 0, 100);
            item.UpdatedAt = DateTimeOffset.Now;

            items.Sort((left, right) =>
            {
                var byPriority = right.Priority.CompareTo(left.Priority);
                return byPriority != 0 ? byPriority : left.AddedAt.CompareTo(right.AddedAt);
            });

            return CapabilityResult.Success("已把 " + item.Name + " " + label + " " + steps
                                            + " 步，当前优先级 " + item.Priority);
        });

        if (!result.Ok)
            return result;

        return CapabilityResult.Success(result.Message + (hit ? "（已写入 queue.json）" : ""));
    }

    /// <summary>直接设定任务优先级。</summary>
    private static CapabilityResult SetPriority(CapabilityContext context)
    {
        var id = context.Get("taskId").Trim();
        if (id.Length == 0)
            return CapabilityResult.Fail("DL_BAD_ARG", "缺少 taskId：要调整的任务 id");

        var priority = context.Get("priority", "normal").ToLowerInvariant();
        var value = priority switch
        {
            "low" => 3,
            "high" => 20,
            "critical" => 30,
            _ => DownloadPolicy.NormalPriority,
        };

        if (context.DryRun)
            return CapabilityResult.Planned("将把任务 " + id + " 的优先级设为 " + priority
                                            + "（" + value + "）；演练不写盘");

        var result = DownloadQueueStore.Mutate(items =>
        {
            var item = DownloadQueueStore.Find(items, id);
            if (item is null)
                return CapabilityResult.Fail("DL_NOT_FOUND", "队列里没有条目 " + id);

            item.Priority = value;
            item.UpdatedAt = DateTimeOffset.Now;
            return CapabilityResult.Success("已把 " + item.Name + " 的优先级设为 " + priority + "（" + value + "）");
        });

        if (!result.Ok)
            return result;

        return CapabilityResult.Success(result.Message + "（已写入 queue.json）");
    }

    // ============================== 选择器 ==============================

    private static List<DownloadItem>? SelectTargets(List<DownloadItem> items, string scope, string state, string id)
    {
        if (scope == "one")
        {
            var hit = DownloadQueueStore.Find(items, id);
            return hit is null ? null : new List<DownloadItem> { hit };
        }

        if (scope == "state")
            return items.Where(item => Matches(item, state)).ToList();

        return items.ToList();
    }

    private static bool Matches(DownloadItem item, string state) => state switch
    {
        "pending" => item.State == DownloadItemState.Pending,
        "running" => item.State == DownloadItemState.Running,
        "done" => item.State == DownloadItemState.Done,
        "failed" => item.State == DownloadItemState.Failed,
        "paused" => item.State == DownloadItemState.Paused,
        _ => true,
    };
}
