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
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using SL.Core.Boot;
using SL.Core.Logging;

namespace SL.Core.Capabilities.Executors;

/// <summary>
/// 文件操作域：复制、移动、重命名、删除、哈希、对比、压缩、解压、分割、合并、
/// 时间戳、目录同步、目录监控、重复文件、空目录、损坏链接、文件名清洗、清单校验、打开。
/// 所有破坏性动作都先做路径与范围校验，演练模式一律不落盘。
/// </summary>
public sealed class FileOpsCapabilities : IExecutor
{
    /// <inheritdoc />
    public string Group => "files";

    /// <summary>回收站根目录。</summary>
    private static string TrashRoot => Path.Combine(Runtime.Root, "trash");

    /// <inheritdoc />
    public IEnumerable<CapabilityDescriptor> Describe()
    {
        yield return new CapabilityDescriptor(
            "file.copy",
            Group,
            "复制文件/目录",
            "把文件或目录复制到目标位置，可选跳过、覆盖或自动改名。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("source", true, "源路径"),
                CapabilityParam.Text("target", true, "目标路径"),
                CapabilityParam.Choice("overwrite", FileSupport.OverwriteModes, "skip", "同名文件"),
                CapabilityParam.Choice("format", FileSupport.Formats, "txt", "输出格式"),
            });

        yield return new CapabilityDescriptor(
            "file.move",
            Group,
            "移动文件/目录",
            "把文件或目录移动到目标位置；跨盘时自动退化为复制后删源。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("source", true, "源路径"),
                CapabilityParam.Text("target", true, "目标路径"),
                CapabilityParam.Choice("overwrite", new[] { "skip", "replace", "rename" }, "skip", "同名文件"),
                CapabilityParam.Choice("format", FileSupport.Formats, "txt", "输出格式"),
            });

        yield return new CapabilityDescriptor(
            "file.rename",
            Group,
            "批量重命名",
            "按替换、正则、前后缀或序号批量重命名同一目录下的条目。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("path", true, "目录路径"),
                CapabilityParam.Choice("mode", new[] { "replace", "regex", "prefix", "suffix", "number" }, "replace", "重命名模式"),
                CapabilityParam.Text("pattern", false, "查找内容/正则（prefix、suffix、number 可留空）"),
                CapabilityParam.Text("replacement", false, "替换内容/前后缀/序号前缀"),
                CapabilityParam.Bool("dryRun", true, "只预览不修改"),
            });

        yield return new CapabilityDescriptor(
            "file.delete",
            Group,
            "删除文件/目录",
            "删除文件或目录；默认先移入回收站，force 才永久删除。",
            CapabilityRisk.Destructive,
            new[]
            {
                CapabilityParam.Text("path", true, "目标路径"),
                CapabilityParam.Bool("recursive", false, "目录是否递归删除"),
                CapabilityParam.Bool("trash", true, "移入回收站而非永久删除"),
            });

        yield return new CapabilityDescriptor(
            "file.hash",
            Group,
            "计算哈希",
            "按 sha256 / md5 / xxh64 计算文件摘要；目录逐文件计算。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("path", true, "文件或目录路径"),
                CapabilityParam.Choice("algorithm", FileSupport.Algorithms, "sha256", "哈希算法"),
                CapabilityParam.Bool("recursive", true, "目录是否递归"),
                CapabilityParam.Choice("format", FileSupport.Formats, "txt", "输出格式"),
            });

        yield return new CapabilityDescriptor(
            "file.compare",
            Group,
            "对比文件/目录",
            "按内容、摘要或体积对比两个文件或两个目录。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("path1", true, "第一个路径"),
                CapabilityParam.Text("path2", true, "第二个路径"),
                CapabilityParam.Choice("mode", new[] { "hash", "size", "content", "all" }, "hash", "对比方式"),
                CapabilityParam.Choice("format", FileSupport.Formats, "txt", "输出格式"),
            });

        yield return new CapabilityDescriptor(
            "file.zip",
            Group,
            "压缩",
            "把文件或目录压缩为 zip，可指定压缩级别。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("path", true, "源路径"),
                CapabilityParam.Text("output", true, "输出 zip 路径"),
                CapabilityParam.Choice("level", new[] { "0", "1", "6", "9" }, "6", "压缩级别"),
                CapabilityParam.Choice("overwrite", new[] { "skip", "replace", "rename" }, "replace", "同名文件"),
            });

        yield return new CapabilityDescriptor(
            "file.unzip",
            Group,
            "解压",
            "把 zip 解压到目标目录，可限制单文件与总解压体积，防压缩炸弹。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("archive", true, "zip 路径"),
                CapabilityParam.Text("target", true, "解压目标目录"),
                CapabilityParam.Choice("overwrite", new[] { "skip", "replace", "rename" }, "skip", "同名文件"),
                CapabilityParam.Choice("maxMB", new[] { "256", "1024", "4096" }, "1024", "总解压上限（MB）"),
            });

        yield return new CapabilityDescriptor(
            "file.split",
            Group,
            "文件分割",
            "把大文件按固定块大小切成 .partNN 分片，并写出清单。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("file", true, "源文件"),
                CapabilityParam.Text("outputDir", false, "分片输出目录，留空用源文件同目录"),
                CapabilityParam.Choice("chunkMB", new[] { "16", "64", "256", "1024" }, "64", "每片大小（MB）"),
            });

        yield return new CapabilityDescriptor(
            "file.join",
            Group,
            "文件合并",
            "把 .partNN 分片按序合并回原文件，可选校验摘要。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("inputDir", true, "分片所在目录"),
                CapabilityParam.Text("outputFile", true, "合并输出文件"),
                CapabilityParam.Bool("verify", true, "合并后校验 sha256"),
            });

        yield return new CapabilityDescriptor(
            "file.timestamp",
            Group,
            "修改时间戳",
            "批量改写条目的创建、修改或访问时间。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("path", true, "目标路径"),
                CapabilityParam.Choice("which", new[] { "modified", "created", "accessed", "all" }, "modified", "改哪个时间"),
                CapabilityParam.Text("newTime", false, "新时间 yyyy-MM-dd HH:mm:ss，留空用当前时间"),
                CapabilityParam.Bool("recursive", true, "目录是否递归"),
            });

        yield return new CapabilityDescriptor(
            "file.sync",
            Group,
            "同步目录",
            "把源目录单向同步到目标目录，可选镜像删除。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("source", true, "源目录"),
                CapabilityParam.Text("target", true, "目标目录"),
                CapabilityParam.Choice("mode", new[] { "one-way", "mirror" }, "one-way", "同步模式"),
                CapabilityParam.Bool("dryRun", true, "只预览不写入"),
            });

        yield return new CapabilityDescriptor(
            "file.watch",
            Group,
            "监控目录",
            "在限定时间内记录目录变化事件，按格式汇总输出。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("path", true, "监控目录"),
                CapabilityParam.Choice("filter", new[] { "all", "created", "changed", "deleted", "renamed" }, "all", "事件过滤"),
                CapabilityParam.Choice("seconds", new[] { "5", "15", "60" }, "15", "监控时长（秒）"),
                CapabilityParam.Choice("format", FileSupport.Formats, "txt", "输出格式"),
            });

        yield return new CapabilityDescriptor(
            "file.duplicateFinder",
            Group,
            "重复文件查找",
            "按摘要或体积找出重复文件，可选移入回收站。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("root", false, "扫描根目录，留空用数据目录"),
                CapabilityParam.Choice("by", new[] { "sha256", "size" }, "sha256", "去重依据"),
                CapabilityParam.Choice("action", new[] { "list", "trash" }, "list", "发现后动作"),
                CapabilityParam.Choice("format", FileSupport.Formats, "txt", "输出格式"),
            });

        yield return new CapabilityDescriptor(
            "file.emptyDirs",
            Group,
            "空目录清理",
            "找出空目录，可选直接删除。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("root", false, "扫描根目录，留空用数据目录"),
                CapabilityParam.Bool("delete", false, "删除空目录（默认只列出）"),
                CapabilityParam.Choice("format", FileSupport.Formats, "txt", "输出格式"),
            });

        yield return new CapabilityDescriptor(
            "file.brokenLinks",
            Group,
            "损坏链接检查",
            "找出指向不存在目标的符号链接与快捷方式。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("root", false, "扫描根目录，留空用数据目录"),
                CapabilityParam.Choice("action", new[] { "list", "delete" }, "list", "处理方式"),
                CapabilityParam.Choice("format", FileSupport.Formats, "txt", "输出格式"),
            });

        yield return new CapabilityDescriptor(
            "file.sanitize",
            Group,
            "文件名清洗",
            "把文件名里的非法字符替换成下划线并处理保留名。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("path", true, "目录路径"),
                CapabilityParam.Choice("profile", new[] { "windows", "posix" }, "windows", "目标平台规则"),
                CapabilityParam.Bool("dryRun", true, "只预览不修改"),
            });

        yield return new CapabilityDescriptor(
            "file.validate",
            Group,
            "清单校验",
            "按 sha256sum 清单核对目录内文件完整性。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("manifest", true, "清单文件路径"),
                CapabilityParam.Text("root", false, "基准目录，留空用清单同目录"),
                CapabilityParam.Choice("format", FileSupport.Formats, "txt", "输出格式"),
            });

        yield return new CapabilityDescriptor(
            "file.openWith",
            Group,
            "打开文件",
            "用系统默认程序或指定程序打开文件或目录。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("path", true, "文件或目录路径"),
                CapabilityParam.Text("program", false, "指定程序路径，留空用默认关联"),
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
            "file.delete" => Task.FromResult(Delete(context)),
            "file.hash" => Task.FromResult(Hash(context)),
            "file.compare" => Task.FromResult(Compare(context)),
            "file.zip" => Task.FromResult(Zip(context)),
            "file.unzip" => Task.FromResult(Unzip(context)),
            "file.split" => Task.FromResult(Split(context)),
            "file.join" => Task.FromResult(Join(context)),
            "file.timestamp" => Task.FromResult(Timestamp(context)),
            "file.sync" => Task.FromResult(Sync(context)),
            "file.watch" => Task.FromResult(Watch(context)),
            "file.duplicatefinder" => Task.FromResult(DuplicateFinder(context)),
            "file.emptydirs" => Task.FromResult(EmptyDirs(context)),
            "file.brokenlinks" => Task.FromResult(BrokenLinks(context)),
            "file.sanitize" => Task.FromResult(Sanitize(context)),
            "file.validate" => Task.FromResult(Validate(context)),
            "file.openwith" => Task.FromResult(OpenWith(context)),
            _ => Task.FromResult(CapabilityResult.Fail("CAP_UNSUPPORTED", "未实现：" + context.CapabilityId)),
        };
    }

    // ------------------------------------------------------------ 复制 / 移动 / 改名

    private static CapabilityResult Copy(CapabilityContext context)
    {
        var plan = ResolvePair(context, "source", "target", out var source, out var target);
        if (plan is not null)
            return plan;

        if (!File.Exists(source) && !Directory.Exists(source))
            return CapabilityResult.Fail("FILE_NO_SOURCE", "源路径不存在：" + source);

        var overwrite = FileSupport.Pick(context.Get("overwrite", "skip"), FileSupport.OverwriteModes, "skip");
        var finalTarget = ApplyOverwritePolicy(target, overwrite, out var skipped);
        if (skipped)
            return CapabilityResult.Success("目标已存在，按 overwrite=skip 未做任何改动：" + target);

        if (context.DryRun)
            return CapabilityResult.Planned("将复制 " + source + " → " + finalTarget
                + "（overwrite=" + overwrite + "）");

        try
        {
            if (Directory.Exists(source))
                CopyDirectory(source, finalTarget, overwrite);
            else
            {
                Directory.CreateDirectory(Path.GetDirectoryName(finalTarget) ?? ".");
                File.Copy(source, finalTarget, overwrite: true);
            }

            return CapabilityResult.Success("已复制到 " + finalTarget, new[] { finalTarget });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return CapabilityResult.Fail("FILE_COPY_FAILED", "复制失败：" + ex.Message);
        }
    }

    private static CapabilityResult Move(CapabilityContext context)
    {
        var plan = ResolvePair(context, "source", "target", out var source, out var target);
        if (plan is not null)
            return plan;

        if (!File.Exists(source) && !Directory.Exists(source))
            return CapabilityResult.Fail("FILE_NO_SOURCE", "源路径不存在：" + source);
        if (FileSupport.IsInside(source, target))
            return CapabilityResult.Fail("FILE_BAD_TARGET", "目标不能落在源自身之内：" + target);

        var overwrite = FileSupport.Pick(context.Get("overwrite", "skip"), FileSupport.OverwriteModes, "skip");
        var finalTarget = ApplyOverwritePolicy(target, overwrite, out var skipped);
        if (skipped)
            return CapabilityResult.Success("目标已存在，按 overwrite=skip 未做任何改动：" + target);

        if (context.DryRun)
            return CapabilityResult.Planned("将移动 " + source + " → " + finalTarget);

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(finalTarget) ?? ".");
            if (Directory.Exists(source))
                Directory.Move(source, finalTarget);
            else
                File.Move(source, finalTarget, overwrite: true);

            return CapabilityResult.Success("已移动到 " + finalTarget, new[] { finalTarget });
        }
        catch (IOException)
        {
            // 跨盘：退化成复制后删源
            try
            {
                if (Directory.Exists(source))
                {
                    CopyDirectory(source, finalTarget, "replace");
                    Directory.Delete(source, recursive: true);
                }
                else
                {
                    File.Copy(source, finalTarget, overwrite: true);
                    File.Delete(source);
                }

                return CapabilityResult.Success("已跨盘移动到 " + finalTarget, new[] { finalTarget });
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return CapabilityResult.Fail("FILE_MOVE_FAILED", "移动失败：" + ex.Message);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return CapabilityResult.Fail("FILE_MOVE_FAILED", "移动失败：" + ex.Message);
        }
    }

    private static CapabilityResult Rename(CapabilityContext context)
    {
        var plan = ResolveSingle(context, "path", out var root);
        if (plan is not null)
            return plan;
        if (!Directory.Exists(root))
            return CapabilityResult.Fail("FILE_NO_DIR", "目录不存在：" + root);

        var mode = FileSupport.Pick(context.Get("mode", "replace"),
            new[] { "replace", "regex", "prefix", "suffix", "number" }, "replace");
        var pattern = context.Get("pattern");
        var replacement = context.Get("replacement");

        if (mode is "replace" or "regex" && pattern.Length == 0)
            return CapabilityResult.Fail("FILE_NO_PATTERN", "该模式需要 pattern");
        if (mode is "replace" or "regex" && replacement.Length == 0)
            return CapabilityResult.Fail("FILE_NO_REPLACEMENT", "该模式需要 replacement");

        Regex? regex = null;
        if (mode == "regex")
        {
            if (!LogSupport.IsValidRegex(pattern))
                return CapabilityResult.Fail("FILE_BAD_REGEX", "正则表达式无效：" + pattern);
            regex = new Regex(pattern, RegexOptions.CultureInvariant, TimeSpan.FromSeconds(2));
        }

        var entries = FileSupport.ListLevel(root, context.Cancellation);
        var plans = new List<(string From, string To)>();
        var index = 0;

        foreach (var entry in entries)
        {
            var name = entry.Name;
            string next;
            switch (mode)
            {
                case "regex":
                    next = regex!.Replace(name, replacement);
                    break;
                case "prefix":
                    next = replacement + name;
                    break;
                case "suffix":
                    next = Path.GetFileNameWithoutExtension(name) + replacement + Path.GetExtension(name);
                    break;
                case "number":
                    index++;
                    next = replacement + index.ToString("D3", CultureInfo.InvariantCulture) + Path.GetExtension(name);
                    break;
                default:
                    next = name.Replace(pattern, replacement, StringComparison.OrdinalIgnoreCase);
                    break;
            }

            if (!string.Equals(name, next, StringComparison.Ordinal))
                plans.Add((entry.Path, Path.Combine(root, next)));
        }

        if (plans.Count == 0)
            return CapabilityResult.Success("没有条目需要重命名（模式 " + mode + "）");

        if (context.DryRun)
        {
            var preview = string.Join("；", plans.Take(5).Select(p => Path.GetFileName(p.From) + " → " + Path.GetFileName(p.To)));
            return CapabilityResult.Planned("将重命名 " + plans.Count + " 个条目：" + preview);
        }

        var done = 0;
        var failed = new List<string>();
        foreach (var (from, to) in plans)
        {
            context.Cancellation.ThrowIfCancellationRequested();
            try
            {
                var safe = FileSupport.UniquePath(to);
                if (Directory.Exists(from))
                    Directory.Move(from, safe);
                else
                    File.Move(from, safe, overwrite: false);
                done++;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                failed.Add(Path.GetFileName(from) + "：" + ex.Message);
            }
        }

        var message = "已重命名 " + done.ToString(CultureInfo.InvariantCulture) + " 个条目";
        if (failed.Count > 0)
            message += "，失败 " + failed.Count.ToString(CultureInfo.InvariantCulture)
                + " 个（" + FileSupport.Brief(failed, 3) + "）";
        return CapabilityResult.Success(message);
    }

    // ------------------------------------------------------------ 删除

    private static CapabilityResult Delete(CapabilityContext context)
    {
        var plan = ResolveSingle(context, "path", out var path);
        if (plan is not null)
            return plan;
        if (!File.Exists(path) && !Directory.Exists(path))
            return CapabilityResult.Fail("FILE_NOT_FOUND", "目标不存在：" + path);
        if (string.Equals(path.TrimEnd(Path.DirectorySeparatorChar),
                Path.GetFullPath(Runtime.Root).TrimEnd(Path.DirectorySeparatorChar),
                StringComparison.OrdinalIgnoreCase))
            return CapabilityResult.Fail("FILE_BAD_PATH", "不能删除启动器数据根目录");

        var isDir = Directory.Exists(path);
        var recursive = context.GetBool("recursive", false);
        var useTrash = context.GetBool("trash", true);

        if (isDir && !recursive)
            return CapabilityResult.Fail("FILE_NOT_EMPTY", "目录需要 recursive=true 才能删除：" + path);

        var mode = useTrash ? "移入回收站" : "永久删除";
        if (context.DryRun)
            return CapabilityResult.Planned("将" + mode + " " + path + (isDir ? "（含子目录）" : ""));

        try
        {
            if (useTrash)
            {
                var bucket = Path.Combine(TrashRoot, FileSupport.Stamp());
                Directory.CreateDirectory(bucket);
                var dest = Path.Combine(bucket, Path.GetFileName(path.TrimEnd(Path.DirectorySeparatorChar)));
                dest = FileSupport.UniquePath(dest);

                if (isDir)
                    Directory.Move(path, dest);
                else
                    File.Move(path, dest);

                return CapabilityResult.Success("已移入回收站：" + dest, new[] { dest });
            }

            if (isDir)
                Directory.Delete(path, recursive: true);
            else
                File.Delete(path);

            return CapabilityResult.Success("已永久删除：" + path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return CapabilityResult.Fail("FILE_DELETE_FAILED", "删除失败：" + ex.Message);
        }
    }

    // ------------------------------------------------------------ 哈希 / 对比

    private static CapabilityResult Hash(CapabilityContext context)
    {
        var plan = ResolveSingle(context, "path", out var path);
        if (plan is not null)
            return plan;
        if (!File.Exists(path) && !Directory.Exists(path))
            return CapabilityResult.Fail("FILE_NOT_FOUND", "目标不存在：" + path);

        var algorithm = FileSupport.Pick(context.Get("algorithm", "sha256"), FileSupport.Algorithms, "sha256");
        var recursive = context.GetBool("recursive", true);
        var format = FileSupport.Pick(context.Get("format", "txt"), FileSupport.Formats, "txt");

        if (context.DryRun)
            return CapabilityResult.Planned("将用 " + algorithm + " 计算 " + path + " 的摘要"
                + (Directory.Exists(path) ? "（逐文件）" : ""));

        try
        {
            if (File.Exists(path))
            {
                var digest = FileSupport.Hash(path, algorithm, context.Cancellation);
                return CapabilityResult.Success(algorithm + " " + digest);
            }

            var depth = recursive ? FileSupport.MaxFiles : 1;
            var entries = FileSupport.Walk(path, recursive ? 64 : 1, depth, context.Cancellation)
                .Where(entry => !entry.IsDir)
                .ToList();

            var rows = new List<IReadOnlyList<string>>();
            foreach (var entry in entries)
            {
                context.Cancellation.ThrowIfCancellationRequested();
                try
                {
                    rows.Add(new[]
                    {
                        Path.GetRelativePath(path, entry.Path),
                        FileSupport.Hash(entry.Path, algorithm, context.Cancellation),
                    });
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    rows.Add(new[] { Path.GetRelativePath(path, entry.Path), "（读取失败）" });
                }
            }

            var body = LogSupport.Render(format, algorithm + " 摘要 " + path,
                new[] { "文件", "摘要" }, rows, 500);

            return CapabilityResult.Success("已计算 " + rows.Count.ToString(CultureInfo.InvariantCulture)
                + " 个文件的 " + algorithm + Environment.NewLine + body);
        }
        catch (OperationCanceledException)
        {
            return CapabilityResult.Fail("CAP_CANCELLED", "操作已取消");
        }
        catch (Exception ex)
        {
            return CapabilityResult.Fail("FILE_HASH_FAILED", "计算摘要失败：" + ex.Message);
        }
    }

    private static CapabilityResult Compare(CapabilityContext context)
    {
        var plan = ResolvePair(context, "path1", "path2", out var left, out var right);
        if (plan is not null)
            return plan;

        var leftExists = File.Exists(left) || Directory.Exists(left);
        var rightExists = File.Exists(right) || Directory.Exists(right);
        if (!leftExists)
            return CapabilityResult.Fail("FILE_NOT_FOUND", "第一个路径不存在：" + left);
        if (!rightExists)
            return CapabilityResult.Fail("FILE_NOT_FOUND", "第二个路径不存在：" + right);

        var mode = FileSupport.Pick(context.Get("mode", "hash"), new[] { "hash", "size", "content", "all" }, "hash");
        var format = FileSupport.Pick(context.Get("format", "txt"), FileSupport.Formats, "txt");

        if (context.DryRun)
            return CapabilityResult.Planned("将按 " + mode + " 对比 " + left + " 与 " + right);

        try
        {
            if (File.Exists(left) && File.Exists(right))
                return CompareFiles(context, left, right, mode);

            if (Directory.Exists(left) && Directory.Exists(right))
                return CompareDirectories(context, left, right, mode, format);

            return CapabilityResult.Fail("FILE_TYPE_MISMATCH", "两侧类型不同（一侧文件、一侧目录），无法对比");
        }
        catch (OperationCanceledException)
        {
            return CapabilityResult.Fail("CAP_CANCELLED", "操作已取消");
        }
        catch (Exception ex)
        {
            return CapabilityResult.Fail("FILE_COMPARE_FAILED", "对比失败：" + ex.Message);
        }
    }

    private static CapabilityResult CompareFiles(CapabilityContext context, string left, string right, string mode)
    {
        var leftInfo = new FileInfo(left);
        var rightInfo = new FileInfo(right);

        var sameSize = leftInfo.Length == rightInfo.Length;
        var leftHash = FileSupport.Hash(left, "sha256", context.Cancellation);
        var rightHash = FileSupport.Hash(right, "sha256", context.Cancellation);
        var sameHash = string.Equals(leftHash, rightHash, StringComparison.OrdinalIgnoreCase);

        bool sameContent;
        if (!sameSize)
            sameContent = false;
        else
            sameContent = FilesEqual(left, right, context.Cancellation);

        var decided = mode switch
        {
            "size" => sameSize,
            "content" => sameContent,
            "all" => sameSize && sameHash && sameContent,
            _ => sameHash,
        };

        var text = "文件对比（" + mode + "）" + Environment.NewLine
            + "  左：" + left + "（" + ToolFileScan.Human(leftInfo.Length) + "）" + Environment.NewLine
            + "  右：" + right + "（" + ToolFileScan.Human(rightInfo.Length) + "）" + Environment.NewLine
            + "  体积一致：" + (sameSize ? "是" : "否") + Environment.NewLine
            + "  sha256 一致：" + (sameHash ? "是" : "否") + Environment.NewLine
            + "  内容一致：" + (sameContent ? "是" : "否");

        return CapabilityResult.Success((decided ? "两侧一致" : "两侧不同") + Environment.NewLine + text);
    }

    private static CapabilityResult CompareDirectories(CapabilityContext context, string left, string right,
        string mode, string format)
    {
        var leftFiles = FileSupport.Walk(left, 64, FileSupport.MaxFiles, context.Cancellation)
            .Where(entry => !entry.IsDir)
            .ToDictionary(entry => Path.GetRelativePath(left, entry.Path), StringComparer.OrdinalIgnoreCase);
        var rightFiles = FileSupport.Walk(right, 64, FileSupport.MaxFiles, context.Cancellation)
            .Where(entry => !entry.IsDir)
            .ToDictionary(entry => Path.GetRelativePath(right, entry.Path), StringComparer.OrdinalIgnoreCase);

        var rows = new List<IReadOnlyList<string>>();
        var onlyLeft = leftFiles.Keys.Except(rightFiles.Keys, StringComparer.OrdinalIgnoreCase).ToList();
        var onlyRight = rightFiles.Keys.Except(leftFiles.Keys, StringComparer.OrdinalIgnoreCase).ToList();
        var both = leftFiles.Keys.Intersect(rightFiles.Keys, StringComparer.OrdinalIgnoreCase).ToList();

        foreach (var key in onlyLeft)
            rows.Add(new[] { key, "仅左侧", "-", ToolFileScan.Human(leftFiles[key].Size) });
        foreach (var key in onlyRight)
            rows.Add(new[] { key, "仅右侧", ToolFileScan.Human(rightFiles[key].Size), "-" });

        var changed = 0;
        foreach (var key in both)
        {
            context.Cancellation.ThrowIfCancellationRequested();
            var l = leftFiles[key];
            var r = rightFiles[key];
            var sizeDiff = l.Size != r.Size;
            var hashDiff = mode is "hash" or "all"
                && !string.Equals(
                    FileSupport.Hash(l.Path, "sha256", context.Cancellation),
                    FileSupport.Hash(r.Path, "sha256", context.Cancellation),
                    StringComparison.OrdinalIgnoreCase);

            if (mode == "size" && sizeDiff || mode != "size" && (sizeDiff || hashDiff))
            {
                changed++;
                rows.Add(new[]
                {
                    key,
                    "内容不同",
                    ToolFileScan.Human(l.Size),
                    ToolFileScan.Human(r.Size),
                });
            }
        }

        var body = LogSupport.Render(format, "目录对比 " + left + " ↔ " + right,
            new[] { "相对路径", "差异", "左侧体积", "右侧体积" }, rows, 500);

        return CapabilityResult.Success("仅左侧 " + onlyLeft.Count.ToString(CultureInfo.InvariantCulture)
            + " 个，仅右侧 " + onlyRight.Count.ToString(CultureInfo.InvariantCulture)
            + " 个，内容不同 " + changed.ToString(CultureInfo.InvariantCulture) + " 个"
            + Environment.NewLine + body);
    }

    // ------------------------------------------------------------ 压缩 / 解压 / 分割 / 合并

    private static CapabilityResult Zip(CapabilityContext context)
    {
        var plan = ResolveSingle(context, "path", out var source);
        if (plan is not null)
            return plan;
        if (!File.Exists(source) && !Directory.Exists(source))
            return CapabilityResult.Fail("FILE_NO_SOURCE", "源路径不存在：" + source);

        var outputRaw = context.Get("output");
        if (outputRaw.Length == 0)
            return CapabilityResult.Fail("FILE_NO_OUTPUT", "缺少 output：zip 输出路径");

        if (FileSupport.HasTraversal(outputRaw))
            return CapabilityResult.Fail("FILE_BAD_PATH", "输出路径包含 .. 片段，已拒绝");

        var output = FileSupport.Resolve(outputRaw);
        if (!output.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            output += ".zip";

        var overwrite = FileSupport.Pick(context.Get("overwrite", "replace"),
            FileSupport.OverwriteModes, "replace");
        output = ApplyOverwritePolicy(output, overwrite, out var skipped);
        if (skipped)
            return CapabilityResult.Success("目标 zip 已存在，按 overwrite=skip 跳过：" + output);

        var levelRaw = FileSupport.Pick(context.Get("level", "6"), new[] { "0", "1", "6", "9" }, "6");
        var level = levelRaw switch
        {
            "0" => CompressionLevel.NoCompression,
            "1" => CompressionLevel.Fastest,
            "9" => CompressionLevel.SmallestSize,
            _ => CompressionLevel.Optimal,
        };

        if (context.DryRun)
            return CapabilityResult.Planned("将把 " + source + " 压缩为 " + output + "（级别 " + levelRaw + "）");

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(output) ?? ".");

            if (File.Exists(source))
            {
                using var archive = ZipFile.Open(output, ZipArchiveMode.Create);
                archive.CreateEntryFromFile(source, Path.GetFileName(source), level);
            }
            else
            {
                ZipFile.CreateFromDirectory(source, output, level, includeBaseDirectory: false);
            }

            var size = new FileInfo(output).Length;
            return CapabilityResult.Success("已压缩为 " + output + "（" + ToolFileScan.Human(size) + "）",
                new[] { output });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return CapabilityResult.Fail("FILE_ZIP_FAILED", "压缩失败：" + ex.Message);
        }
    }

    private static CapabilityResult Unzip(CapabilityContext context)
    {
        var plan = ResolveSingle(context, "archive", out var archive);
        if (plan is not null)
            return plan;
        if (!File.Exists(archive))
            return CapabilityResult.Fail("FILE_NOT_FOUND", "zip 不存在：" + archive);

        var targetRaw = context.Get("target");
        if (targetRaw.Length == 0)
            return CapabilityResult.Fail("FILE_NO_TARGET", "缺少 target：解压目标目录");
        if (FileSupport.HasTraversal(targetRaw))
            return CapabilityResult.Fail("FILE_BAD_PATH", "目标路径包含 .. 片段，已拒绝");

        var target = FileSupport.Resolve(targetRaw);
        var overwrite = FileSupport.Pick(context.Get("overwrite", "skip"),
            FileSupport.OverwriteModes, "skip");
        var maxMb = ParsePositive(context.Get("maxMB", "1024"), 1024);
        var budget = maxMb * 1024L * 1024L;

        if (context.DryRun)
            return CapabilityResult.Planned("将把 " + archive + " 解压到 " + target
                + "（overwrite=" + overwrite + "，上限 " + maxMb + "MB）");

        try
        {
            using var zip = ZipFile.OpenRead(archive);
            long written = 0;
            var count = 0;
            var skippedCount = 0;

            foreach (var entry in zip.Entries)
            {
                context.Cancellation.ThrowIfCancellationRequested();

                if (entry.FullName.EndsWith('/') || entry.FullName.EndsWith('\\'))
                    continue;
                if (FileSupport.HasTraversal(entry.FullName))
                    return CapabilityResult.Fail("FILE_BAD_ARCHIVE", "压缩包含越界条目：" + entry.FullName);

                var dest = Path.Combine(target, entry.FullName.Replace('/', Path.DirectorySeparatorChar));
                if (!FileSupport.IsInside(target, dest))
                    return CapabilityResult.Fail("FILE_BAD_ARCHIVE", "压缩包含越界条目：" + entry.FullName);

                written += entry.Length;
                if (written > budget)
                    return CapabilityResult.Fail("FILE_ZIP_TOO_BIG",
                        "解压后体积超过上限 " + maxMb + "MB，已中止（已写出 " + count + " 个文件）");

                if (File.Exists(dest) && overwrite == "skip")
                {
                    skippedCount++;
                    continue;
                }

                if (File.Exists(dest) && overwrite == "rename")
                    dest = FileSupport.UniquePath(dest);

                Directory.CreateDirectory(Path.GetDirectoryName(dest) ?? target);
                entry.ExtractToFile(dest, overwrite: true);
                count++;
            }

            var message = "已解压 " + count.ToString(CultureInfo.InvariantCulture) + " 个文件到 " + target
                + "（" + ToolFileScan.Human(written) + "）";
            if (skippedCount > 0)
                message += "，跳过同名 " + skippedCount.ToString(CultureInfo.InvariantCulture) + " 个";
            return CapabilityResult.Success(message, new[] { target });
        }
        catch (OperationCanceledException)
        {
            return CapabilityResult.Fail("CAP_CANCELLED", "操作已取消");
        }
        catch (InvalidDataException ex)
        {
            return CapabilityResult.Fail("FILE_BAD_ARCHIVE", "zip 格式无效：" + ex.Message);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return CapabilityResult.Fail("FILE_UNZIP_FAILED", "解压失败：" + ex.Message);
        }
    }

    private static CapabilityResult Split(CapabilityContext context)
    {
        var plan = ResolveSingle(context, "file", out var file);
        if (plan is not null)
            return plan;
        if (!File.Exists(file))
            return CapabilityResult.Fail("FILE_NOT_FOUND", "源文件不存在：" + file);

        var chunkMb = ParsePositive(context.Get("chunkMB", "64"), 64);
        var chunk = chunkMb * 1024L * 1024L;
        var info = new FileInfo(file);
        if (info.Length <= chunk)
            return CapabilityResult.Fail("FILE_SPLIT_USELESS",
                "文件只有 " + ToolFileScan.Human(info.Length) + "，不需要按 " + chunkMb + "MB 分片");

        var outRaw = context.Get("outputDir");
        var outputDir = outRaw.Length == 0 ? info.DirectoryName! : FileSupport.Resolve(outRaw);

        if (context.DryRun)
        {
            var parts = (long)Math.Ceiling(info.Length / (double)chunk);
            return CapabilityResult.Planned("将把 " + file + " 切成 " + parts + " 片（每片 " + chunkMb + "MB）到 " + outputDir);
        }

        try
        {
            Directory.CreateDirectory(outputDir);
            var baseName = Path.GetFileName(file);

            using var source = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            var buffer = new byte[chunk];
            var index = 0;
            var manifest = new StringBuilder();
            manifest.AppendLine("# " + baseName + " 分片清单");

            while (true)
            {
                context.Cancellation.ThrowIfCancellationRequested();
                var read = source.Read(buffer, 0, buffer.Length);
                if (read <= 0)
                    break;

                index++;
                var partName = baseName + ".part" + index.ToString("D3", CultureInfo.InvariantCulture);
                var partPath = Path.Combine(outputDir, partName);
                using (var part = new FileStream(partPath, FileMode.Create, FileAccess.Write, FileShare.None))
                    part.Write(buffer, 0, read);

                manifest.AppendLine(partName);
            }

            File.WriteAllText(Path.Combine(outputDir, baseName + ".parts"), manifest.ToString(),
                new UTF8Encoding(false));

            return CapabilityResult.Success("已切成 " + index.ToString(CultureInfo.InvariantCulture)
                + " 片到 " + outputDir, new[] { outputDir });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return CapabilityResult.Fail("FILE_SPLIT_FAILED", "分片失败：" + ex.Message);
        }
    }

    private static CapabilityResult Join(CapabilityContext context)
    {
        var plan = ResolveSingle(context, "inputDir", out var dir);
        if (plan is not null)
            return plan;
        if (!Directory.Exists(dir))
            return CapabilityResult.Fail("FILE_NO_DIR", "分片目录不存在：" + dir);

        var outRaw = context.Get("outputFile");
        if (outRaw.Length == 0)
            return CapabilityResult.Fail("FILE_NO_OUTPUT", "缺少 outputFile：合并输出路径");
        if (FileSupport.HasTraversal(outRaw))
            return CapabilityResult.Fail("FILE_BAD_PATH", "输出路径包含 .. 片段，已拒绝");

        var output = FileSupport.Resolve(outRaw);
        var parts = Directory.EnumerateFiles(dir, "*.part*", SearchOption.TopDirectoryOnly)
            .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (parts.Count == 0)
            return CapabilityResult.Fail("FILE_NO_PARTS", "目录里没有 .part* 分片：" + dir);

        var verify = context.GetBool("verify", true);
        if (context.DryRun)
            return CapabilityResult.Planned("将把 " + parts.Count + " 个分片合并为 " + output
                + (verify ? "（合并后校验 sha256）" : ""));

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(output) ?? ".");
            using (var target = new FileStream(output, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                foreach (var part in parts)
                {
                    context.Cancellation.ThrowIfCancellationRequested();
                    using var source = new FileStream(part, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                    source.CopyTo(target);
                }
            }

            var size = new FileInfo(output).Length;
            var message = "已合并 " + parts.Count.ToString(CultureInfo.InvariantCulture)
                + " 个分片为 " + output + "（" + ToolFileScan.Human(size) + "）";
            if (verify)
                message += "，sha256 " + FileSupport.Hash(output, "sha256", context.Cancellation);

            return CapabilityResult.Success(message, new[] { output });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return CapabilityResult.Fail("FILE_JOIN_FAILED", "合并失败：" + ex.Message);
        }
    }

    // ------------------------------------------------------------ 时间戳 / 同步 / 监控

    private static CapabilityResult Timestamp(CapabilityContext context)
    {
        var plan = ResolveSingle(context, "path", out var path);
        if (plan is not null)
            return plan;
        if (!File.Exists(path) && !Directory.Exists(path))
            return CapabilityResult.Fail("FILE_NOT_FOUND", "目标不存在：" + path);

        var which = FileSupport.Pick(context.Get("which", "modified"),
            new[] { "modified", "created", "accessed", "all" }, "modified");
        var raw = context.Get("newTime");
        var when = DateTime.Now;
        if (raw.Length > 0
            && !DateTime.TryParse(raw, CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeLocal, out when))
            return CapabilityResult.Fail("FILE_BAD_TIME", "时间格式无效，应形如 2026-01-31 12:00:00：" + raw);

        var recursive = context.GetBool("recursive", true);
        var targets = new List<string> { path };
        if (Directory.Exists(path) && recursive)
            targets.AddRange(FileSupport.Walk(path, 64, FileSupport.MaxFiles, context.Cancellation)
                .Select(entry => entry.Path));

        if (context.DryRun)
            return CapabilityResult.Planned("将把 " + targets.Count + " 个条目的 " + which
                + " 时间改为 " + when.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture));

        var done = 0;
        var failed = new List<string>();
        foreach (var target in targets)
        {
            context.Cancellation.ThrowIfCancellationRequested();
            try
            {
                if (which is "modified" or "all")
                    File.SetLastWriteTime(target, when);
                if (which is "created" or "all")
                    File.SetCreationTime(target, when);
                if (which is "accessed" or "all")
                    File.SetLastAccessTime(target, when);
                done++;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                failed.Add(Path.GetFileName(target) + "：" + ex.Message);
            }
        }

        var message = "已改写 " + done.ToString(CultureInfo.InvariantCulture) + " 个条目的时间";
        if (failed.Count > 0)
            message += "，失败 " + failed.Count.ToString(CultureInfo.InvariantCulture);
        return CapabilityResult.Success(message);
    }

    private static CapabilityResult Sync(CapabilityContext context)
    {
        var plan = ResolvePair(context, "source", "target", out var source, out var target);
        if (plan is not null)
            return plan;
        if (!Directory.Exists(source))
            return CapabilityResult.Fail("FILE_NO_DIR", "源目录不存在：" + source);
        if (FileSupport.IsInside(source, target))
            return CapabilityResult.Fail("FILE_BAD_TARGET", "目标不能落在源目录之内：" + target);

        var mirror = string.Equals(context.Get("mode", "one-way"), "mirror", StringComparison.OrdinalIgnoreCase);

        try
        {
            var sourceFiles = FileSupport.Walk(source, 64, FileSupport.MaxFiles, context.Cancellation)
                .Where(entry => !entry.IsDir)
                .ToDictionary(entry => Path.GetRelativePath(source, entry.Path), StringComparer.OrdinalIgnoreCase);

            var targetFiles = Directory.Exists(target)
                ? FileSupport.Walk(target, 64, FileSupport.MaxFiles, context.Cancellation)
                    .Where(entry => !entry.IsDir)
                    .ToDictionary(entry => Path.GetRelativePath(target, entry.Path), StringComparer.OrdinalIgnoreCase)
                : new Dictionary<string, FileScanEntry>(StringComparer.OrdinalIgnoreCase);

            var toCopy = new List<string>();
            foreach (var pair in sourceFiles)
            {
                if (!targetFiles.TryGetValue(pair.Key, out var existing))
                {
                    toCopy.Add(pair.Key);
                    continue;
                }

                if (existing.Size != pair.Value.Size
                    || existing.ModifiedAt != pair.Value.ModifiedAt)
                    toCopy.Add(pair.Key);
            }

            var toDelete = mirror
                ? targetFiles.Keys.Except(sourceFiles.Keys, StringComparer.OrdinalIgnoreCase).ToList()
                : new List<string>();

            if (context.DryRun)
                return CapabilityResult.Planned("将复制 " + toCopy.Count + " 个文件到 " + target
                    + (mirror ? "，删除目标多余 " + toDelete.Count + " 个" : ""));

            var copied = 0;
            foreach (var relative in toCopy)
            {
                context.Cancellation.ThrowIfCancellationRequested();
                var from = Path.Combine(source, relative);
                var to = Path.Combine(target, relative);
                Directory.CreateDirectory(Path.GetDirectoryName(to) ?? target);
                File.Copy(from, to, overwrite: true);
                copied++;
            }

            var deleted = 0;
            foreach (var relative in toDelete)
            {
                context.Cancellation.ThrowIfCancellationRequested();
                File.Delete(Path.Combine(target, relative));
                deleted++;
            }

            return CapabilityResult.Success("已复制 " + copied.ToString(CultureInfo.InvariantCulture)
                + " 个文件" + (deleted > 0 ? "，删除 " + deleted.ToString(CultureInfo.InvariantCulture) + " 个多余文件" : "")
                + " → " + target, new[] { target });
        }
        catch (OperationCanceledException)
        {
            return CapabilityResult.Fail("CAP_CANCELLED", "操作已取消");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return CapabilityResult.Fail("FILE_SYNC_FAILED", "同步失败：" + ex.Message);
        }
    }

    private static CapabilityResult Watch(CapabilityContext context)
    {
        var plan = ResolveSingle(context, "path", out var path);
        if (plan is not null)
            return plan;
        if (!Directory.Exists(path))
            return CapabilityResult.Fail("FILE_NO_DIR", "目录不存在：" + path);

        var filter = FileSupport.Pick(context.Get("filter", "all"),
            new[] { "all", "created", "changed", "deleted", "renamed" }, "all");
        var seconds = ParsePositive(context.Get("seconds", "15"), 15);
        var format = FileSupport.Pick(context.Get("format", "txt"), FileSupport.Formats, "txt");

        if (context.DryRun)
            return CapabilityResult.Planned("将监控 " + path + " 共 " + seconds + " 秒（事件 " + filter + "）");

        var events = new List<IReadOnlyList<string>>();
        var gate = new object();

        void Record(string kind, string file)
        {
            if (filter != "all" && !string.Equals(filter, kind, StringComparison.OrdinalIgnoreCase))
                return;
            lock (gate)
            {
                events.Add(new[]
                {
                    DateTime.Now.ToString("HH:mm:ss", CultureInfo.InvariantCulture),
                    kind,
                    Path.GetRelativePath(path, file),
                });
            }
        }

        using var watcher = new FileSystemWatcher(path)
        {
            IncludeSubdirectories = true,
            EnableRaisingEvents = true,
            NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName
                | NotifyFilters.LastWrite | NotifyFilters.Size,
        };

        watcher.Created += (_, e) => Record("created", e.FullPath);
        watcher.Changed += (_, e) => Record("changed", e.FullPath);
        watcher.Deleted += (_, e) => Record("deleted", e.FullPath);
        watcher.Renamed += (_, e) => Record("renamed", e.FullPath);

        var deadline = DateTime.UtcNow.AddSeconds(seconds);
        while (DateTime.UtcNow < deadline)
        {
            if (context.Cancellation.IsCancellationRequested)
                return CapabilityResult.Fail("CAP_CANCELLED", "操作已取消");
            Thread.Sleep(100);
        }

        watcher.EnableRaisingEvents = false;

        List<IReadOnlyList<string>> snapshot;
        lock (gate)
            snapshot = events.ToList();

        var body = LogSupport.Render(format, "目录变动 " + path,
            new[] { "时间", "事件", "路径" }, snapshot, 500);

        return CapabilityResult.Success("监控 " + seconds + " 秒内共 "
            + snapshot.Count.ToString(CultureInfo.InvariantCulture) + " 个事件" + Environment.NewLine + body);
    }

    // ------------------------------------------------------------ 重复 / 空目录 / 损坏链接

    private static CapabilityResult DuplicateFinder(CapabilityContext context)
    {
        var raw = context.Get("root");
        if (FileSupport.HasTraversal(raw))
            return CapabilityResult.Fail("FILE_BAD_PATH", "目录路径包含 .. 片段，已拒绝");

        var root = FileSupport.Resolve(raw);
        if (!Directory.Exists(root))
            return CapabilityResult.Fail("FILE_NO_DIR", "目录不存在：" + root);

        var by = FileSupport.Pick(context.Get("by", "sha256"), new[] { "sha256", "size" }, "sha256");
        var action = FileSupport.Pick(context.Get("action", "list"), new[] { "list", "trash" }, "list");
        var format = FileSupport.Pick(context.Get("format", "txt"), FileSupport.Formats, "txt");

        if (context.DryRun)
            return CapabilityResult.Planned("将按 " + by + " 在 " + root + " 里查找重复文件（action=" + action + "）");

        try
        {
            var files = FileSupport.Walk(root, 64, FileSupport.MaxFiles, context.Cancellation)
                .Where(entry => !entry.IsDir && entry.Size > 0)
                .ToList();

            var groups = new Dictionary<string, List<FileScanEntry>>(StringComparer.OrdinalIgnoreCase);
            foreach (var file in files)
            {
                context.Cancellation.ThrowIfCancellationRequested();
                var key = by == "size"
                    ? file.Size.ToString(CultureInfo.InvariantCulture)
                    : SafeHash(file.Path, context.Cancellation);
                if (key.Length == 0)
                    continue;
                if (!groups.TryGetValue(key, out var list))
                {
                    list = new List<FileScanEntry>();
                    groups[key] = list;
                }
                list.Add(file);
            }

            var dupes = groups.Values.Where(list => list.Count > 1).ToList();
            var rows = new List<IReadOnlyList<string>>();
            long wasted = 0;
            var trashed = 0;

            foreach (var group in dupes)
            {
                var ordered = group.OrderBy(entry => entry.ModifiedAt).ToList();
                var keep = ordered[0];
                rows.Add(new[] { Path.GetRelativePath(root, keep.Path), "保留", ToolFileScan.Human(keep.Size) });

                foreach (var extra in ordered.Skip(1))
                {
                    wasted += extra.Size;
                    if (action == "trash")
                    {
                        try
                        {
                            var bucket = Path.Combine(TrashRoot, FileSupport.Stamp());
                            Directory.CreateDirectory(bucket);
                            File.Move(extra.Path, FileSupport.UniquePath(Path.Combine(bucket, extra.Name)));
                            trashed++;
                            rows.Add(new[] { Path.GetRelativePath(root, extra.Path), "已移入回收站", ToolFileScan.Human(extra.Size) });
                        }
                        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                        {
                            rows.Add(new[] { Path.GetRelativePath(root, extra.Path), "移入失败", ex.Message });
                        }
                    }
                    else
                    {
                        rows.Add(new[] { Path.GetRelativePath(root, extra.Path), "重复", ToolFileScan.Human(extra.Size) });
                    }
                }
            }

            var body = LogSupport.Render(format, "重复文件（" + by + "）" + root,
                new[] { "文件", "处置", "体积" }, rows, 500);

            var message = "扫描 " + files.Count.ToString(CultureInfo.InvariantCulture)
                + " 个文件，重复组 " + dupes.Count.ToString(CultureInfo.InvariantCulture)
                + " 个，可回收 " + ToolFileScan.Human(wasted)
                + (trashed > 0 ? "，已移入回收站 " + trashed.ToString(CultureInfo.InvariantCulture) + " 个" : "");
            return CapabilityResult.Success(message + Environment.NewLine + body);
        }
        catch (OperationCanceledException)
        {
            return CapabilityResult.Fail("CAP_CANCELLED", "操作已取消");
        }
    }

    private static CapabilityResult EmptyDirs(CapabilityContext context)
    {
        var raw = context.Get("root");
        if (FileSupport.HasTraversal(raw))
            return CapabilityResult.Fail("FILE_BAD_PATH", "目录路径包含 .. 片段，已拒绝");

        var root = FileSupport.Resolve(raw);
        if (!Directory.Exists(root))
            return CapabilityResult.Fail("FILE_NO_DIR", "目录不存在：" + root);

        var delete = context.GetBool("delete", false);
        var format = FileSupport.Pick(context.Get("format", "txt"), FileSupport.Formats, "txt");

        if (context.DryRun)
            return CapabilityResult.Planned("将在 " + root + " 里查找空目录" + (delete ? "并删除" : ""));

        var empties = new List<string>();
        try
        {
            var all = Directory.EnumerateDirectories(root, "*", SearchOption.AllDirectories).ToList();
            foreach (var dir in all)
            {
                context.Cancellation.ThrowIfCancellationRequested();
                try
                {
                    if (!Directory.EnumerateFileSystemEntries(dir).Any())
                        empties.Add(dir);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // 读不了就跳过
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return CapabilityResult.Fail("FILE_SCAN_FAILED", "遍历失败：" + ex.Message);
        }

        var rows = new List<IReadOnlyList<string>>();
        var removed = 0;
        foreach (var dir in empties)
        {
            var state = "列出";
            if (delete)
            {
                try
                {
                    Directory.Delete(dir, recursive: false);
                    removed++;
                    state = "已删除";
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    state = "删除失败：" + ex.Message;
                }
            }

            rows.Add(new[] { Path.GetRelativePath(root, dir), state });
        }

        var body = LogSupport.Render(format, "空目录 " + root,
            new[] { "目录", "处置" }, rows, 500);

        return CapabilityResult.Success("找到 " + empties.Count.ToString(CultureInfo.InvariantCulture)
            + " 个空目录" + (removed > 0 ? "，已删除 " + removed.ToString(CultureInfo.InvariantCulture) + " 个" : "")
            + Environment.NewLine + body);
    }

    private static CapabilityResult BrokenLinks(CapabilityContext context)
    {
        var raw = context.Get("root");
        if (FileSupport.HasTraversal(raw))
            return CapabilityResult.Fail("FILE_BAD_PATH", "目录路径包含 .. 片段，已拒绝");

        var root = FileSupport.Resolve(raw);
        if (!Directory.Exists(root))
            return CapabilityResult.Fail("FILE_NO_DIR", "目录不存在：" + root);

        var action = FileSupport.Pick(context.Get("action", "list"), new[] { "list", "delete" }, "list");
        var format = FileSupport.Pick(context.Get("format", "txt"), FileSupport.Formats, "txt");

        if (context.DryRun)
            return CapabilityResult.Planned("将在 " + root + " 里检查损坏链接（action=" + action + "）");

        var broken = new List<IReadOnlyList<string>>();
        var removed = 0;
        var checkedCount = 0;

        foreach (var entry in FileSupport.Walk(root, 64, FileSupport.MaxFiles, context.Cancellation))
        {
            context.Cancellation.ThrowIfCancellationRequested();
            checkedCount++;

            string? target = null;
            try
            {
                FileSystemInfo info = entry.IsDir
                    ? new DirectoryInfo(entry.Path)
                    : new FileInfo(entry.Path);
                if (info.LinkTarget is { Length: > 0 })
                    target = info.LinkTarget;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                continue;
            }

            if (target is null)
                continue;

            var resolved = Path.IsPathRooted(target)
                ? target
                : Path.Combine(Path.GetDirectoryName(entry.Path) ?? root, target);

            if (File.Exists(resolved) || Directory.Exists(resolved))
                continue;

            var state = "损坏";
            if (action == "delete")
            {
                try
                {
                    if (entry.IsDir)
                        Directory.Delete(entry.Path, recursive: false);
                    else
                        File.Delete(entry.Path);
                    removed++;
                    state = "已删除";
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    state = "删除失败：" + ex.Message;
                }
            }

            broken.Add(new[] { Path.GetRelativePath(root, entry.Path), target, state });
        }

        var body = LogSupport.Render(format, "损坏链接 " + root,
            new[] { "链接", "指向", "处置" }, broken, 500);

        return CapabilityResult.Success("检查 " + checkedCount.ToString(CultureInfo.InvariantCulture)
            + " 个条目，损坏链接 " + broken.Count.ToString(CultureInfo.InvariantCulture)
            + (removed > 0 ? "，已删除 " + removed.ToString(CultureInfo.InvariantCulture) + " 个" : "")
            + Environment.NewLine + body);
    }

    // ------------------------------------------------------------ 清洗 / 校验 / 打开

    private static CapabilityResult Sanitize(CapabilityContext context)
    {
        var plan = ResolveSingle(context, "path", out var root);
        if (plan is not null)
            return plan;
        if (!Directory.Exists(root))
            return CapabilityResult.Fail("FILE_NO_DIR", "目录不存在：" + root);

        var profile = FileSupport.Pick(context.Get("profile", "windows"), new[] { "windows", "posix" }, "windows");
        var entries = FileSupport.ListLevel(root, context.Cancellation);
        var plans = new List<(string From, string To)>();

        foreach (var entry in entries)
        {
            var cleaned = FileSupport.SanitizeName(entry.Name, profile, "none");
            if (!string.Equals(cleaned, entry.Name, StringComparison.Ordinal))
                plans.Add((entry.Path, Path.Combine(root, cleaned)));
        }

        if (plans.Count == 0)
            return CapabilityResult.Success("目录里没有需要清洗的文件名（profile=" + profile + "）");

        if (context.DryRun)
        {
            var preview = string.Join("；", plans.Take(5)
                .Select(p => Path.GetFileName(p.From) + " → " + Path.GetFileName(p.To)));
            return CapabilityResult.Planned("将清洗 " + plans.Count + " 个文件名：" + preview);
        }

        var done = 0;
        foreach (var (from, to) in plans)
        {
            context.Cancellation.ThrowIfCancellationRequested();
            try
            {
                var safe = FileSupport.UniquePath(to);
                if (Directory.Exists(from))
                    Directory.Move(from, safe);
                else
                    File.Move(from, safe, overwrite: false);
                done++;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // 单个失败不中断
            }
        }

        return CapabilityResult.Success("已清洗 " + done.ToString(CultureInfo.InvariantCulture) + " 个文件名");
    }

    private static CapabilityResult Validate(CapabilityContext context)
    {
        var plan = ResolveSingle(context, "manifest", out var manifest);
        if (plan is not null)
            return plan;
        if (!File.Exists(manifest))
            return CapabilityResult.Fail("FILE_NOT_FOUND", "清单不存在：" + manifest);

        var rootRaw = context.Get("root");
        var root = rootRaw.Length == 0
            ? Path.GetDirectoryName(manifest) ?? Runtime.Root
            : FileSupport.Resolve(rootRaw);
        var format = FileSupport.Pick(context.Get("format", "txt"), FileSupport.Formats, "txt");

        if (context.DryRun)
            return CapabilityResult.Planned("将按 " + manifest + " 校验 " + root + " 下的文件");

        try
        {
            var rows = new List<IReadOnlyList<string>>();
            var okCount = 0;
            var badCount = 0;
            var missing = 0;

            foreach (var line in File.ReadAllLines(manifest))
            {
                context.Cancellation.ThrowIfCancellationRequested();
                var text = line.Trim();
                if (text.Length == 0 || text.StartsWith('#'))
                    continue;

                var parts = text.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length < 2)
                    continue;

                var expected = parts[0];
                var relative = parts[1].TrimStart('*');
                var path = Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar));

                if (!File.Exists(path))
                {
                    missing++;
                    rows.Add(new[] { relative, "缺失", expected, "-" });
                    continue;
                }

                var actual = FileSupport.Hash(path, "sha256", context.Cancellation);
                if (string.Equals(expected, actual, StringComparison.OrdinalIgnoreCase))
                {
                    okCount++;
                    rows.Add(new[] { relative, "一致", expected, actual });
                }
                else
                {
                    badCount++;
                    rows.Add(new[] { relative, "不一致", expected, actual });
                }
            }

            var body = LogSupport.Render(format, "清单校验 " + manifest,
                new[] { "文件", "结果", "期望", "实际" }, rows, 500);

            var message = "一致 " + okCount.ToString(CultureInfo.InvariantCulture)
                + " 个，不一致 " + badCount.ToString(CultureInfo.InvariantCulture)
                + " 个，缺失 " + missing.ToString(CultureInfo.InvariantCulture) + " 个";
            return badCount + missing == 0
                ? CapabilityResult.Success(message + Environment.NewLine + body)
                : CapabilityResult.Fail("FILE_VALIDATE_FAILED", message + Environment.NewLine + body);
        }
        catch (OperationCanceledException)
        {
            return CapabilityResult.Fail("CAP_CANCELLED", "操作已取消");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return CapabilityResult.Fail("FILE_VALIDATE_FAILED", "校验失败：" + ex.Message);
        }
    }

    private static CapabilityResult OpenWith(CapabilityContext context)
    {
        var plan = ResolveSingle(context, "path", out var path);
        if (plan is not null)
            return plan;
        if (!File.Exists(path) && !Directory.Exists(path))
            return CapabilityResult.Fail("FILE_NOT_FOUND", "目标不存在：" + path);

        var program = context.Get("program").Trim();
        var label = program.Length == 0 ? "系统默认程序" : program;

        if (context.DryRun)
            return CapabilityResult.Planned("将用 " + label + " 打开 " + path);

        try
        {
            var startInfo = program.Length == 0
                ? new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true }
                : new System.Diagnostics.ProcessStartInfo(program, "\"" + path + "\"") { UseShellExecute = true };

            using var process = System.Diagnostics.Process.Start(startInfo);
            return CapabilityResult.Success("已用 " + label + " 打开 " + path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            return CapabilityResult.Fail("FILE_OPEN_FAILED", "打开失败：" + ex.Message);
        }
    }

    // ------------------------------------------------------------ 公用

    /// <summary>解析单个路径参数：处理留空、路径穿越与异常路径。</summary>
    private static CapabilityResult? ResolveSingle(CapabilityContext context, string name, out string resolved)
    {
        resolved = "";
        var raw = context.Get(name);
        if (raw.Length == 0)
            return CapabilityResult.Fail("FILE_NO_PATH", "缺少 " + name + "：目标路径");
        if (FileSupport.HasTraversal(raw))
            return CapabilityResult.Fail("FILE_BAD_PATH", "路径包含 .. 片段，已拒绝：" + raw);

        try
        {
            resolved = FileSupport.Resolve(raw);
            return null;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return CapabilityResult.Fail("FILE_BAD_PATH", "路径无效：" + ex.Message);
        }
    }

    /// <summary>解析一对路径参数。</summary>
    private static CapabilityResult? ResolvePair(CapabilityContext context, string first, string second,
        out string left, out string right)
    {
        left = "";
        right = "";

        var firstPlan = ResolveSingle(context, first, out left);
        if (firstPlan is not null)
            return firstPlan;

        var secondPlan = ResolveSingle(context, second, out right);
        if (secondPlan is not null)
            return secondPlan;

        if (string.Equals(left, right, StringComparison.OrdinalIgnoreCase))
            return CapabilityResult.Fail("FILE_SAME_PATH", "两侧路径相同，无需操作");
        if (FileSupport.IsInside(right, left) && FileSupport.IsInside(left, right))
            return CapabilityResult.Fail("FILE_SAME_PATH", "两侧路径互相包含，已拒绝");

        return null;
    }

    /// <summary>按重名策略决定最终目标路径；skipped 为 true 表示应直接跳过。</summary>
    private static string ApplyOverwritePolicy(string target, string overwrite, out bool skipped)
    {
        skipped = false;
        if (!File.Exists(target) && !Directory.Exists(target))
            return target;

        return overwrite switch
        {
            "skip" => Skip(target, out skipped),
            "rename" => FileSupport.UniquePath(target),
            _ => target,
        };
    }

    private static string Skip(string target, out bool skipped)
    {
        skipped = true;
        return target;
    }

    private static void CopyDirectory(string source, string target, string overwrite)
    {
        Directory.CreateDirectory(target);
        foreach (var dir in Directory.EnumerateDirectories(source, "*", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(source, dir);
            Directory.CreateDirectory(Path.Combine(target, relative));
        }

        foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(source, file);
            var dest = Path.Combine(target, relative);
            if (File.Exists(dest) && overwrite == "skip")
                continue;
            if (File.Exists(dest) && overwrite == "rename")
                dest = FileSupport.UniquePath(dest);
            File.Copy(file, dest, overwrite: true);
        }
    }

    private static bool FilesEqual(string left, string right, CancellationToken cancellation)
    {
        const int size = 64 * 1024;
        var bufferA = new byte[size];
        var bufferB = new byte[size];

        using var a = new FileStream(left, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var b = new FileStream(right, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);

        while (true)
        {
            cancellation.ThrowIfCancellationRequested();
            var readA = a.Read(bufferA, 0, size);
            var readB = b.Read(bufferB, 0, size);
            if (readA != readB)
                return false;
            if (readA == 0)
                return true;
            if (!bufferA.AsSpan(0, readA).SequenceEqual(bufferB.AsSpan(0, readB)))
                return false;
        }
    }

    private static string SafeHash(string path, CancellationToken cancellation)
    {
        try
        {
            return FileSupport.Hash(path, "sha256", cancellation);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return "";
        }
    }

    private static int ParsePositive(string raw, int fallback)
        => int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) && value > 0
            ? value
            : fallback;
}