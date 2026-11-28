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

namespace SL.Core.Capabilities.Executors;

/// <summary>文件搬运域：复制、移动、重命名。</summary>
public sealed class FileTransferCapabilities : IExecutor
{
    /// <inheritdoc />
    public string Group => "files";

    /// <inheritdoc />
    public IEnumerable<CapabilityDescriptor> Describe()
    {
        yield return new CapabilityDescriptor(
            "file.copy",
            Group,
            "复制文件",
            "复制文件或整个目录，支持重名策略、目标校验与元数据保留。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("source", true, "源文件或源目录"),
                CapabilityParam.Text("target", true, "目标目录或目标文件名"),
                CapabilityParam.Choice("depth", FileSupport.Depths, "all", "目录递归层数"),
                CapabilityParam.Choice("overwrite", FileSupport.OverwriteModes, "skip", "重名处理"),
                CapabilityParam.Choice("verify", new[] { "none", "size", "hash" }, "size", "复制后校验方式"),
                CapabilityParam.Choice("mode", FileSupport.Modes, "safe", "safe 不允许 replace 覆盖"),
                CapabilityParam.Bool("keepMeta", true, "保留原文件的修改时间"),
            });

        yield return new CapabilityDescriptor(
            "file.move",
            Group,
            "移动文件",
            "移动文件或目录，跨盘时自动降级成复制后删除。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("source", true, "源文件或源目录"),
                CapabilityParam.Text("target", true, "目标目录或目标文件名"),
                CapabilityParam.Choice("depth", FileSupport.Depths, "all", "目录递归层数"),
                CapabilityParam.Choice("overwrite", FileSupport.OverwriteModes, "skip", "重名处理"),
                CapabilityParam.Choice("verify", new[] { "none", "size", "hash" }, "size", "移动后校验方式"),
                CapabilityParam.Choice("mode", FileSupport.Modes, "safe", "safe 不允许 replace 覆盖"),
                CapabilityParam.Bool("pruneEmpty", false, "移动后清理空出来的目录"),
            });

        yield return new CapabilityDescriptor(
            "file.rename",
            Group,
            "批量重命名",
            "按替换、加前缀/后缀或序号规则重命名文件，可统一大小写。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("root", false, "目录路径，留空用启动器数据目录"),
                CapabilityParam.Text("find", false, "要替换的片段；留空表示整体换成 replace"),
                CapabilityParam.Text("replace", true, "替换成什么，或前缀/后缀/序号基名"),
                CapabilityParam.Choice("style", new[] { "replace", "prefix", "suffix", "sequence" }, "replace", "命名方式"),
                CapabilityParam.Choice("caseMode", new[] { "keep", "lower", "upper" }, "keep", "统一大小写"),
                CapabilityParam.Choice("conflict", new[] { "skip", "replace", "rename" }, "rename", "重名处理"),
                CapabilityParam.Choice("depth", FileSupport.Depths, "1", "递归层数"),
                CapabilityParam.Choice("mode", FileSupport.Modes, "safe", "safe 不允许覆盖已有文件"),
            });
    }

    /// <inheritdoc />
    public Task<CapabilityResult> ExecuteAsync(CapabilityContext context)
    {
        return context.CapabilityId.ToLowerInvariant() switch
        {
            "file.copy" => Task.FromResult(Copy(context)),
            "file.move" => Task.FromResult(Move(context)),
            "file.rename" => Task.FromResult(Rename(context)),
            _ => Task.FromResult(CapabilityResult.Fail("CAP_UNSUPPORTED", "未实现：" + context.CapabilityId)),
        };
    }

    // ------------------------------------------------------------ 复制

    private static CapabilityResult Copy(CapabilityContext context)
    {
        var depth = FileSupport.ParseDepth(context.Get("depth", "all"));
        var overwrite = FileSupport.Pick(context.Get("overwrite", "skip"), FileSupport.OverwriteModes, "skip");
        var verify = FileSupport.Pick(context.Get("verify", "size"), new[] { "none", "size", "hash" }, "size");
        var mode = FileSupport.Pick(context.Get("mode", "safe"), FileSupport.Modes, "safe");
        var keepMeta = context.GetBool("keepMeta", true);

        if (!TryResolvePair(context, out var source, out var target, out var pairError))
            return CapabilityResult.Fail("FILE_BAD_PATH", pairError);

        if (!File.Exists(source) && !Directory.Exists(source))
            return CapabilityResult.Fail("FILE_NOT_FOUND", "源不存在：" + source);

        var isDir = Directory.Exists(source);
        if (isDir && FileSupport.IsInside(source, target))
            return CapabilityResult.Fail("FILE_BAD_TARGET", "不能把目录复制到它自己内部：" + target);

        var files = isDir
            ? FileSupport.Walk(source, depth, FileSupport.MaxFiles, context.Cancellation)
                .Where(entry => !entry.IsDir)
                .ToList()
            : new List<FileScanEntry> { FileSupport.Describe(new FileInfo(source)) };

        if (context.DryRun)
        {
            return CapabilityResult.Planned("将" + (isDir ? "递归复制目录 " + source : "复制文件 " + source)
                + " 到 " + target + "，共 " + files.Count.ToString(CultureInfo.InvariantCulture)
                + " 个文件（重名 " + overwrite + "，校验 " + verify + "，深度 " + depth + "）");
        }

        try
        {
            var changed = new List<string>();
            var copied = 0;
            var skipped = 0;
            var failures = new List<string>();

            foreach (var entry in files)
            {
                if (context.Cancellation.IsCancellationRequested)
                    return CapabilityResult.Fail("CAP_CANCELLED", "操作已取消");

                var destination = isDir
                    ? Path.Combine(target, Path.GetRelativePath(source, entry.Path))
                    : (Directory.Exists(target) ? Path.Combine(target, Path.GetFileName(source)) : target);

                var resolved = ResolveDestination(destination, overwrite, mode, out var reason);
                if (resolved.Length == 0)
                {
                    if (reason.Length > 0)
                        failures.Add(Path.GetFileName(destination) + "：" + reason);
                    else
                        skipped++;
                    continue;
                }

                try
                {
                    var parent = Path.GetDirectoryName(resolved);
                    if (!string.IsNullOrEmpty(parent))
                        Directory.CreateDirectory(parent);

                    File.Copy(entry.Path, resolved, overwrite == "replace" && mode == "force");
                    copied++;
                    changed.Add(resolved);

                    if (keepMeta)
                        PreserveMeta(entry, resolved);

                    if (verify != "none" && !Verify(entry, resolved, verify, context.Cancellation))
                        failures.Add(Path.GetFileName(resolved) + "：校验不一致");
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    failures.Add(Path.GetFileName(destination) + "：" + ex.Message);
                }
            }

            var message = "复制完成 " + copied.ToString(CultureInfo.InvariantCulture) + " 个文件到 " + target
                + (skipped > 0 ? "，跳过同名 " + skipped.ToString(CultureInfo.InvariantCulture) + " 个" : "")
                + (failures.Count > 0 ? "，失败 " + failures.Count.ToString(CultureInfo.InvariantCulture)
                    + " 个（" + FileSupport.Brief(failures, 3) + "）" : "");

            return failures.Count > 0 && copied == 0
                ? CapabilityResult.Fail("FILE_COPY_FAILED", message)
                : CapabilityResult.Success(message, changed);
        }
        catch (OperationCanceledException)
        {
            return CapabilityResult.Fail("CAP_CANCELLED", "操作已取消");
        }
        catch (Exception ex)
        {
            return CapabilityResult.Fail("FILE_COPY_FAILED", "复制失败：" + ex.Message);
        }
    }

    // ------------------------------------------------------------ 移动

    private static CapabilityResult Move(CapabilityContext context)
    {
        var depth = FileSupport.ParseDepth(context.Get("depth", "all"));
        var overwrite = FileSupport.Pick(context.Get("overwrite", "skip"), FileSupport.OverwriteModes, "skip");
        var verify = FileSupport.Pick(context.Get("verify", "size"), new[] { "none", "size", "hash" }, "size");
        var mode = FileSupport.Pick(context.Get("mode", "safe"), FileSupport.Modes, "safe");
        var pruneEmpty = context.GetBool("pruneEmpty", false);

        if (!TryResolvePair(context, out var source, out var target, out var pairError))
            return CapabilityResult.Fail("FILE_BAD_PATH", pairError);

        if (!File.Exists(source) && !Directory.Exists(source))
            return CapabilityResult.Fail("FILE_NOT_FOUND", "源不存在：" + source);

        var isDir = Directory.Exists(source);
        if (isDir && FileSupport.IsInside(source, target))
            return CapabilityResult.Fail("FILE_BAD_TARGET", "不能把目录移动到它自己内部：" + target);

        var files = isDir
            ? FileSupport.Walk(source, depth, FileSupport.MaxFiles, context.Cancellation)
                .Where(entry => !entry.IsDir)
                .ToList()
            : new List<FileScanEntry> { FileSupport.Describe(new FileInfo(source)) };

        if (context.DryRun)
        {
            return CapabilityResult.Planned("将" + (isDir ? "递归移动目录 " + source : "移动文件 " + source)
                + " 到 " + target + "，共 " + files.Count.ToString(CultureInfo.InvariantCulture)
                + " 个文件（重名 " + overwrite + "，校验 " + verify + "）"
                + (pruneEmpty ? "，并清理空目录" : ""));
        }

        try
        {
            var changed = new List<string>();
            var moved = 0;
            var skipped = 0;
            var fallback = 0;
            var failures = new List<string>();

            foreach (var entry in files)
            {
                if (context.Cancellation.IsCancellationRequested)
                    return CapabilityResult.Fail("CAP_CANCELLED", "操作已取消");

                var destination = isDir
                    ? Path.Combine(target, Path.GetRelativePath(source, entry.Path))
                    : (Directory.Exists(target) ? Path.Combine(target, Path.GetFileName(source)) : target);

                var resolved = ResolveDestination(destination, overwrite, mode, out var reason);
                if (resolved.Length == 0)
                {
                    if (reason.Length > 0)
                        failures.Add(Path.GetFileName(destination) + "：" + reason);
                    else
                        skipped++;
                    continue;
                }

                try
                {
                    var parent = Path.GetDirectoryName(resolved);
                    if (!string.IsNullOrEmpty(parent))
                        Directory.CreateDirectory(parent);

                    try
                    {
                        File.Move(entry.Path, resolved, overwrite == "replace" && mode == "force");
                    }
                    catch (IOException)
                    {
                        // 跨盘移动：降级成复制 + 校验 + 删除源
                        fallback++;
                        File.Copy(entry.Path, resolved, true);
                        if (verify != "none" && !Verify(entry, resolved, verify, context.Cancellation))
                        {
                            failures.Add(Path.GetFileName(resolved) + "：跨盘复制校验不一致");
                            continue;
                        }

                        File.Delete(entry.Path);
                    }

                    moved++;
                    changed.Add(resolved);

                    if (verify != "none" && File.Exists(resolved) && !Verify(entry, resolved, verify, context.Cancellation))
                        failures.Add(Path.GetFileName(resolved) + "：校验不一致");
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    failures.Add(Path.GetFileName(destination) + "：" + ex.Message);
                }
            }

            var pruned = pruneEmpty ? PruneEmpty(source, depth, changed) : 0;

            var message = "移动完成 " + moved.ToString(CultureInfo.InvariantCulture) + " 个文件到 " + target
                + (fallback > 0 ? "（其中 " + fallback.ToString(CultureInfo.InvariantCulture) + " 个走跨盘复制）" : "")
                + (skipped > 0 ? "，跳过同名 " + skipped.ToString(CultureInfo.InvariantCulture) + " 个" : "")
                + (pruned > 0 ? "，清理空目录 " + pruned.ToString(CultureInfo.InvariantCulture) + " 个" : "")
                + (failures.Count > 0 ? "，失败 " + failures.Count.ToString(CultureInfo.InvariantCulture)
                    + " 个（" + FileSupport.Brief(failures, 3) + "）" : "");

            return failures.Count > 0 && moved == 0
                ? CapabilityResult.Fail("FILE_MOVE_FAILED", message)
                : CapabilityResult.Success(message, changed);
        }
        catch (OperationCanceledException)
        {
            return CapabilityResult.Fail("CAP_CANCELLED", "操作已取消");
        }
        catch (Exception ex)
        {
            return CapabilityResult.Fail("FILE_MOVE_FAILED", "移动失败：" + ex.Message);
        }
    }

    // ------------------------------------------------------------ 重命名

    private static CapabilityResult Rename(CapabilityContext context)
    {
        var depth = FileSupport.ParseDepth(context.Get("depth", "1"));
        var style = FileSupport.Pick(context.Get("style", "replace"),
            new[] { "replace", "prefix", "suffix", "sequence" }, "replace");
        var caseMode = FileSupport.Pick(context.Get("caseMode", "keep"),
            new[] { "keep", "lower", "upper" }, "keep");
        var conflict = FileSupport.Pick(context.Get("conflict", "rename"),
            new[] { "skip", "replace", "rename" }, "rename");
        var mode = FileSupport.Pick(context.Get("mode", "safe"), FileSupport.Modes, "safe");
        var find = context.Get("find");
        var replace = context.Get("replace");

        if (replace.Length == 0)
            return CapabilityResult.Fail("FILE_NO_REPLACE", "缺少 replace：新的名字（或前缀/后缀/序号基名）");

        var raw = context.Get("root");
        if (FileSupport.HasTraversal(raw))
            return CapabilityResult.Fail("FILE_BAD_PATH", "目录路径包含 .. 片段，已拒绝：" + raw);

        string root;
        try
        {
            root = FileSupport.Resolve(raw);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return CapabilityResult.Fail("FILE_BAD_PATH", "目录路径无效：" + ex.Message);
        }

        if (!Directory.Exists(root))
            return CapabilityResult.Fail("FILE_NO_DIR", "目录不存在：" + root);

        var entries = FileSupport.Walk(root, depth, FileSupport.MaxFiles, context.Cancellation)
            .Where(entry => !entry.IsDir)
            .ToList();

        var plan = new List<(string From, string To, bool IsDir)>();
        var sequence = 0;
        var dirsSkipped = 0;

        foreach (var entry in entries)
        {
            var name = entry.Name;
            var stem = Path.GetFileNameWithoutExtension(name);
            var ext = Path.GetExtension(name);
            sequence++;

            var newStem = style switch
            {
                "prefix" => replace + stem,
                "suffix" => stem + replace,
                "sequence" => replace + sequence.ToString("D2", CultureInfo.InvariantCulture),
                _ => find.Length == 0
                    ? replace
                    : stem.Replace(find, replace, StringComparison.OrdinalIgnoreCase),
            };

            var candidate = FileSupport.SanitizeName(newStem + ext, "win", caseMode);
            if (string.Equals(candidate, name, StringComparison.Ordinal))
                continue;

            var directory = Path.GetDirectoryName(entry.Path) ?? root;
            plan.Add((entry.Path, Path.Combine(directory, candidate), false));
        }

        // 同名目录不参与重命名：改目录会连带改掉子文件路径，交给 file.sanitize 单独处理
        foreach (var entry in FileSupport.Walk(root, depth, FileSupport.MaxFiles, context.Cancellation))
        {
            if (entry.IsDir)
                dirsSkipped++;
        }

        if (plan.Count == 0)
            return CapabilityResult.Success("没有需要重命名的文件（规则 " + style + "，深度 " + depth + "）"
                + (dirsSkipped > 0 ? "，目录 " + dirsSkipped.ToString(CultureInfo.InvariantCulture) + " 个跳过" : ""));

        if (context.DryRun)
        {
            return CapabilityResult.Planned("将重命名 " + plan.Count.ToString(CultureInfo.InvariantCulture)
                + " 个文件，规则 " + style + "，示例 " + FileSupport.Brief(
                    plan.Select(item => Path.GetFileName(item.From) + " → " + Path.GetFileName(item.To)), 3));
        }

        try
        {
            var changed = new List<string>();
            var renamed = 0;
            var skipped = 0;
            var failures = new List<string>();

            foreach (var item in plan)
            {
                if (context.Cancellation.IsCancellationRequested)
                    return CapabilityResult.Fail("CAP_CANCELLED", "操作已取消");

                var resolved = ResolveDestination(item.To, conflict, mode, out var reason);
                if (resolved.Length == 0)
                {
                    if (reason.Length > 0)
                        failures.Add(Path.GetFileName(item.From) + "：" + reason);
                    else
                        skipped++;
                    continue;
                }

                try
                {
                    if (conflict == "replace" && mode == "force" && File.Exists(resolved))
                        File.Delete(resolved);

                    File.Move(item.From, resolved);
                    renamed++;
                    changed.Add(resolved);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    failures.Add(Path.GetFileName(item.From) + "：" + ex.Message);
                }
            }

            var message = "重命名 " + renamed.ToString(CultureInfo.InvariantCulture) + " 个文件（规则 " + style + "）"
                + (skipped > 0 ? "，跳过 " + skipped.ToString(CultureInfo.InvariantCulture) + " 个" : "")
                + (dirsSkipped > 0 ? "，目录 " + dirsSkipped.ToString(CultureInfo.InvariantCulture) + " 个未处理" : "")
                + (failures.Count > 0 ? "，失败 " + failures.Count.ToString(CultureInfo.InvariantCulture)
                    + " 个（" + FileSupport.Brief(failures, 3) + "）" : "");

            return failures.Count > 0 && renamed == 0
                ? CapabilityResult.Fail("FILE_RENAME_FAILED", message)
                : CapabilityResult.Success(message, changed);
        }
        catch (OperationCanceledException)
        {
            return CapabilityResult.Fail("CAP_CANCELLED", "操作已取消");
        }
        catch (Exception ex)
        {
            return CapabilityResult.Fail("FILE_RENAME_FAILED", "重命名失败：" + ex.Message);
        }
    }

    // ------------------------------------------------------------ 公用

    private static bool TryResolvePair(CapabilityContext context, out string source, out string target,
        out string error)
    {
        source = "";
        target = "";
        error = "";

        var rawSource = context.Get("source");
        var rawTarget = context.Get("target");

        if (rawSource.Length == 0 || rawTarget.Length == 0)
        {
            error = "source 与 target 都必须给出";
            return false;
        }

        if (FileSupport.HasTraversal(rawSource) || FileSupport.HasTraversal(rawTarget))
        {
            error = "路径包含 .. 片段，已拒绝：" + (FileSupport.HasTraversal(rawSource) ? rawSource : rawTarget);
            return false;
        }

        try
        {
            source = FileSupport.Resolve(rawSource);
            target = FileSupport.Resolve(rawTarget);
            return true;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            error = "路径无效：" + ex.Message;
            return false;
        }
    }

    /// <summary>
    /// 按重名策略给出最终目标路径：空串表示不处理（reason 非空表示这是错误而不是跳过）。
    /// </summary>
    private static string ResolveDestination(string desired, string overwrite, string mode, out string reason)
    {
        reason = "";
        var exists = File.Exists(desired) || Directory.Exists(desired);
        if (!exists)
            return desired;

        switch (overwrite)
        {
            case "skip":
                return "";
            case "replace":
                if (mode != "force")
                {
                    reason = "目标已存在，replace 需要 mode=force";
                    return "";
                }

                return desired;
            default:
                return FileSupport.UniquePath(desired);
        }
    }

    private static void PreserveMeta(FileScanEntry entry, string destination)
    {
        try
        {
            File.SetLastWriteTime(destination, entry.ModifiedAt);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            // 时间戳保留失败不影响复制结果
        }
    }

    private static bool Verify(FileScanEntry source, string destination, string verify, CancellationToken cancellation)
    {
        try
        {
            var info = new FileInfo(destination);
            if (!info.Exists)
                return false;

            if (info.Length != source.Size)
                return false;

            if (verify != "hash")
                return true;

            return string.Equals(
                FileSupport.Hash(source.Path, "sha256", cancellation),
                FileSupport.Hash(destination, "sha256", cancellation),
                StringComparison.Ordinal);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>移动后自底向上删掉空目录。</summary>
    private static int PruneEmpty(string source, int depth, List<string> changed)
    {
        if (File.Exists(source))
            return 0;

        var pruned = 0;
        try
        {
            var dirs = new List<string>();
            var queue = new Queue<(string Dir, int Level)>();
            queue.Enqueue((source, 0));
            while (queue.Count > 0)
            {
                var (dir, level) = queue.Dequeue();
                dirs.Add(dir);
                if (level + 1 >= depth)
                    continue;
                foreach (var sub in Directory.EnumerateDirectories(dir))
                    queue.Enqueue((sub, level + 1));
            }

            for (var index = dirs.Count - 1; index >= 0; index--)
            {
                var dir = dirs[index];
                if (!Directory.Exists(dir))
                    continue;
                if (Directory.EnumerateFileSystemEntries(dir).Any())
                    continue;

                Directory.Delete(dir);
                changed.Add(dir);
                pruned++;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // 清理空目录失败不影响移动结果
        }

        return pruned;
    }
}
