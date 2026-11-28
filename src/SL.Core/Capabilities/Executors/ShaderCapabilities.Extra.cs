// 光影域补充实现：克隆、删除、重命名、导入导出、校验、冲突检查、预设、检索、
// 体积报告、补丁、配置读写、文件列表、解包与元数据更新。
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using SL.Core.Boot;
using SL.Core.Capabilities;
using SL.Core.Instances;

namespace SL.Core.Capabilities.Executors;

public sealed partial class ShaderCapabilities
{
    /// <summary>实例的 shaderpacks 目录。</summary>
    private static string PackDirOf(CapabilityContext context, out string instanceId)
    {
        instanceId = context.Get("instanceId").Trim();
        if (instanceId.Length == 0)
            instanceId = InstanceRegistry.Latest()?.InstanceId ?? "";

        return instanceId.Length == 0
            ? ""
            : Path.Combine(InstanceRegistry.InstanceDirOf(instanceId), "shaderpacks");
    }

    /// <summary>把名字解析成包目录里真实存在的条目。</summary>
    private static string? ResolvePack(string dir, string requested)
    {
        if (dir.Length == 0 || requested.Length == 0)
            return null;

        var name = requested.Trim().Trim('"');
        var direct = Path.Combine(dir, name);
        if (File.Exists(direct) || Directory.Exists(direct))
            return direct;

        if (!Directory.Exists(dir))
            return null;

        foreach (var candidate in Directory.EnumerateFileSystemEntries(dir))
        {
            var fileName = Path.GetFileName(candidate);
            if (fileName.Equals(name, StringComparison.OrdinalIgnoreCase)
                || fileName.StartsWith(name + ".", StringComparison.OrdinalIgnoreCase))
                return candidate;

            var withoutDisabled = fileName.Replace(".disabled", "", StringComparison.OrdinalIgnoreCase);
            if (Path.GetFileNameWithoutExtension(withoutDisabled)
                .Equals(Path.GetFileNameWithoutExtension(name), StringComparison.OrdinalIgnoreCase))
                return candidate;
        }

        return null;
    }

    // ------------------------------------------------------------ 克隆 / 删除 / 改名

    private static CapabilityResult ClonePack(CapabilityContext context)
    {
        var dir = PackDirOf(context, out _);
        if (dir.Length == 0)
            return CapabilityResult.Fail("SHADER_NO_INSTANCE", "缺少实例 id");

        var source = ResolvePack(dir, context.Get("source"));
        if (source is null)
            return CapabilityResult.Fail("SHADER_NOT_FOUND", "找不到源光影包：" + context.Get("source"));

        var targetName = context.Get("target").Trim();
        if (targetName.Length == 0)
            return CapabilityResult.Fail("SHADER_NO_TARGET", "缺少 target：新包名");

        if (FileSupport.HasTraversal(targetName))
            return CapabilityResult.Fail("SHADER_BAD_PATH", "目标名包含 .. 片段，已拒绝");

        var extension = Directory.Exists(source) ? "" : Path.GetExtension(source);
        var target = Path.Combine(dir, Path.GetFileNameWithoutExtension(targetName) + extension);

        var overwrite = context.Get("overwrite", "skip").ToLowerInvariant();
        if (File.Exists(target) || Directory.Exists(target))
        {
            if (overwrite != "replace")
                return CapabilityResult.Fail("SHADER_TARGET_EXISTS", "目标已存在（overwrite=replace 才覆盖）：" + target);
        }

        if (context.DryRun)
            return CapabilityResult.Planned("将把 " + Path.GetFileName(source) + " 克隆为 " + Path.GetFileName(target));

        try
        {
            if (Directory.Exists(source))
            {
                CopyTree(source, target);
            }
            else
            {
                File.Copy(source, target, overwrite: true);
            }

            return CapabilityResult.Success("已克隆为 " + Path.GetFileName(target), new[] { target });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return CapabilityResult.Fail("SHADER_CLONE_FAILED", "克隆失败：" + ex.Message);
        }
    }

    private static CapabilityResult DeletePack(CapabilityContext context)
    {
        var dir = PackDirOf(context, out var instanceId);
        if (dir.Length == 0)
            return CapabilityResult.Fail("SHADER_NO_INSTANCE", "缺少实例 id");

        var path = ResolvePack(dir, context.Get("shaderName"));
        if (path is null)
            return CapabilityResult.Fail("SHADER_NOT_FOUND", "找不到光影包：" + context.Get("shaderName"));

        var backup = context.GetBool("backup", true);
        if (context.DryRun)
            return CapabilityResult.Planned("将删除 " + Path.GetFileName(path)
                + (backup ? "（先备份到回收站）" : "（不备份）"));

        try
        {
            if (backup)
            {
                var trash = Path.Combine(Runtime.Root, "trash", FileSupport.Stamp());
                Directory.CreateDirectory(trash);
                var dest = FileSupport.UniquePath(Path.Combine(trash, Path.GetFileName(path)));
                if (Directory.Exists(path))
                    Directory.Move(path, dest);
                else
                    File.Move(path, dest);

                return CapabilityResult.Success("已移到回收站：" + dest, new[] { dest });
            }

            if (Directory.Exists(path))
                Directory.Delete(path, recursive: true);
            else
                File.Delete(path);

            return CapabilityResult.Success("已删除：" + path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return CapabilityResult.Fail("SHADER_DELETE_FAILED", "删除失败：" + ex.Message);
        }
    }

    private static CapabilityResult RenamePack(CapabilityContext context)
    {
        var dir = PackDirOf(context, out _);
        if (dir.Length == 0)
            return CapabilityResult.Fail("SHADER_NO_INSTANCE", "缺少实例 id");

        var path = ResolvePack(dir, context.Get("oldName"));
        if (path is null)
            return CapabilityResult.Fail("SHADER_NOT_FOUND", "找不到光影包：" + context.Get("oldName"));

        var newName = context.Get("newName").Trim();
        if (newName.Length == 0)
            return CapabilityResult.Fail("SHADER_NO_TARGET", "缺少 newName：新名称");
        if (FileSupport.HasTraversal(newName))
            return CapabilityResult.Fail("SHADER_BAD_PATH", "新名称包含 .. 片段，已拒绝");

        var wasDisabled = Path.GetFileName(path).EndsWith(".disabled", StringComparison.OrdinalIgnoreCase);
        var extension = Directory.Exists(path) ? "" : Path.GetExtension(path.Replace(".disabled", "", StringComparison.OrdinalIgnoreCase));
        var dest = Path.Combine(dir, Path.GetFileNameWithoutExtension(newName) + extension
                                  + (wasDisabled ? ".disabled" : ""));

        if (File.Exists(dest) || Directory.Exists(dest))
            return CapabilityResult.Fail("SHADER_TARGET_EXISTS", "目标已存在：" + dest);

        if (context.DryRun)
            return CapabilityResult.Planned("将把 " + Path.GetFileName(path) + " 改名为 " + Path.GetFileName(dest));

        try
        {
            if (Directory.Exists(path))
                Directory.Move(path, dest);
            else
                File.Move(path, dest);

            return CapabilityResult.Success("已改名为 " + Path.GetFileName(dest), new[] { dest });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return CapabilityResult.Fail("SHADER_RENAME_FAILED", "改名失败：" + ex.Message);
        }
    }

    // ------------------------------------------------------------ 导入 / 导出

    private static CapabilityResult ImportPack(CapabilityContext context)
    {
        var dir = PackDirOf(context, out _);
        if (dir.Length == 0)
            return CapabilityResult.Fail("SHADER_NO_INSTANCE", "缺少实例 id");

        var source = context.Get("source").Trim();
        if (source.Length == 0)
            return CapabilityResult.Fail("SHADER_NO_SOURCE", "缺少 source：要导入的 zip 或目录");
        if (FileSupport.HasTraversal(source))
            return CapabilityResult.Fail("SHADER_BAD_PATH", "源路径包含 .. 片段，已拒绝");
        if (!File.Exists(source) && !Directory.Exists(source))
            return CapabilityResult.Fail("SHADER_NOT_FOUND", "源路径不存在：" + source);

        var name = Path.GetFileName(source.TrimEnd('\\', '/'));
        var target = Path.Combine(dir, name);
        var overwrite = context.Get("overwrite", "skip").ToLowerInvariant();

        if (File.Exists(target) || Directory.Exists(target))
        {
            if (overwrite != "replace")
                return CapabilityResult.Fail("SHADER_TARGET_EXISTS", "目标已存在（overwrite=replace 才覆盖）：" + target);
        }

        if (context.DryRun)
            return CapabilityResult.Planned("将把 " + source + " 导入到 " + dir);

        try
        {
            Directory.CreateDirectory(dir);
            if (Directory.Exists(source))
            {
                CopyTree(source, target);
            }
            else
            {
                File.Copy(source, target, overwrite: true);
            }

            return CapabilityResult.Success("已导入 " + name + " 到 " + dir, new[] { target });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return CapabilityResult.Fail("SHADER_IMPORT_FAILED", "导入失败：" + ex.Message);
        }
    }

    private static CapabilityResult ExportPack(CapabilityContext context)
    {
        var dir = PackDirOf(context, out var instanceId);
        if (dir.Length == 0)
            return CapabilityResult.Fail("SHADER_NO_INSTANCE", "缺少实例 id");

        var path = ResolvePack(dir, context.Get("shaderName"));
        if (path is null)
            return CapabilityResult.Fail("SHADER_NOT_FOUND", "找不到光影包：" + context.Get("shaderName"));

        var exports = Path.Combine(Runtime.Root, "shaderpacks-exports");
        var baseName = Path.GetFileName(path).Replace(".disabled", "", StringComparison.OrdinalIgnoreCase);
        var zipPath = Path.Combine(exports,
            Path.GetFileNameWithoutExtension(baseName) + "-"
            + DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + ".zip");

        if (context.DryRun)
            return CapabilityResult.Planned("将把 " + Path.GetFileName(path) + " 导出到 " + zipPath);

        try
        {
            Directory.CreateDirectory(exports);
            if (Directory.Exists(path))
            {
                ZipFile.CreateFromDirectory(path, zipPath, CompressionLevel.Optimal, false);
            }
            else
            {
                using var archive = ZipFile.Open(zipPath, ZipArchiveMode.Create);
                archive.CreateEntryFromFile(path, Path.GetFileName(path), CompressionLevel.Optimal);
            }

            return CapabilityResult.Success("已导出到 " + zipPath
                + "（" + LogTarget.SizeText(new FileInfo(zipPath).Length) + "）", new[] { zipPath });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return CapabilityResult.Fail("SHADER_EXPORT_FAILED", "导出失败：" + ex.Message);
        }
    }

    // ------------------------------------------------------------ 校验 / 冲突

    private static CapabilityResult ValidatePack(CapabilityContext context)
    {
        var dir = PackDirOf(context, out _);
        if (dir.Length == 0)
            return CapabilityResult.Fail("SHADER_NO_INSTANCE", "缺少实例 id");

        var path = ResolvePack(dir, context.Get("shaderName"));
        if (path is null)
            return CapabilityResult.Fail("SHADER_NOT_FOUND", "找不到光影包：" + context.Get("shaderName"));

        var strict = string.Equals(context.Get("strict", "strict"), "strict", StringComparison.OrdinalIgnoreCase);

        if (context.DryRun)
            return CapabilityResult.Planned("将校验 " + Path.GetFileName(path) + " 的结构");

        try
        {
            var files = ListPackFiles(path);
            var problems = new List<string>();

            var hasShaders = files.Any(name => name.Contains("/shaders/", StringComparison.OrdinalIgnoreCase)
                                               || name.StartsWith("shaders/", StringComparison.OrdinalIgnoreCase));
            if (!hasShaders)
                problems.Add("缺少 shaders/ 目录");

            var shaderFiles = files.Count(name =>
                name.EndsWith(".vsh", StringComparison.OrdinalIgnoreCase)
                || name.EndsWith(".fsh", StringComparison.OrdinalIgnoreCase)
                || name.EndsWith(".glsl", StringComparison.OrdinalIgnoreCase)
                || name.EndsWith(".vert", StringComparison.OrdinalIgnoreCase)
                || name.EndsWith(".frag", StringComparison.OrdinalIgnoreCase));
            if (shaderFiles == 0)
                problems.Add("没有任何着色器源文件");

            if (strict)
            {
                if (!files.Any(name => name.EndsWith(".properties", StringComparison.OrdinalIgnoreCase)))
                    problems.Add("缺少 .properties 配置文件（strict 模式要求）");
                if (files.Any(name => name.EndsWith(".disabled", StringComparison.OrdinalIgnoreCase)))
                    problems.Add("包内含 .disabled 残留文件");
            }

            var rows = new List<IReadOnlyList<string>>
            {
                new[] { "包", Path.GetFileName(path) },
                new[] { "条目数", files.Count.ToString(CultureInfo.InvariantCulture) },
                new[] { "着色器文件", shaderFiles.ToString(CultureInfo.InvariantCulture) },
                new[] { "shaders/ 目录", hasShaders ? "有" : "缺失" },
                new[] { "问题数", problems.Count.ToString(CultureInfo.InvariantCulture) },
            };

            var body = LogTarget.Table("txt", "光影包校验", new[] { "项目", "值" }, rows);

            return problems.Count == 0
                ? CapabilityResult.Success("校验通过" + Environment.NewLine + body)
                : CapabilityResult.Fail("SHADER_VALIDATE_FAILED",
                    "发现 " + problems.Count.ToString(CultureInfo.InvariantCulture) + " 个问题："
                    + string.Join("；", problems) + Environment.NewLine + body);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return CapabilityResult.Fail("SHADER_VALIDATE_FAILED", "校验失败：" + ex.Message);
        }
    }

    private static CapabilityResult ConflictCheck(CapabilityContext context)
    {
        var dir = PackDirOf(context, out var instanceId);
        if (dir.Length == 0)
            return CapabilityResult.Fail("SHADER_NO_INSTANCE", "缺少实例 id");
        if (!Directory.Exists(dir))
            return CapabilityResult.Fail("SHADER_NO_DIR", "实例没有 shaderpacks 目录：" + dir);

        var mode = context.Get("mode", "all").ToLowerInvariant();
        if (mode is not ("all" or "mixin" or "file"))
            return SettingsGuard.BadArg("mode", mode, new[] { "all", "mixin", "file" });

        if (context.DryRun)
            return CapabilityResult.Planned("将检查 " + instanceId + " 的光影包冲突（" + mode + "）");

        try
        {
            var packs = Directory.EnumerateFileSystemEntries(dir).ToList();
            var rows = new List<IReadOnlyList<string>>();
            var enabled = packs.Count(path => !path.EndsWith(".disabled", StringComparison.OrdinalIgnoreCase));

            if (enabled > 1)
                rows.Add(new[]
                {
                    "多包同时启用",
                    enabled.ToString(CultureInfo.InvariantCulture) + " 个",
                    "游戏只会读取优先级最高的一个，建议只留一个启用",
                });

            if (mode is "all" or "mixin")
            {
                var owners = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
                foreach (var pack in packs)
                {
                    foreach (var file in ListPackFiles(pack).Where(name =>
                                 name.EndsWith(".properties", StringComparison.OrdinalIgnoreCase)))
                    {
                        var key = Path.GetFileName(file);
                        if (!owners.TryGetValue(key, out var list))
                        {
                            list = new List<string>();
                            owners[key] = list;
                        }
                        list.Add(Path.GetFileName(pack));
                    }
                }

                foreach (var pair in owners.Where(pair => pair.Value.Count > 1))
                    rows.Add(new[] { "同名配置", pair.Key, string.Join(", ", pair.Value) });
            }

            if (mode is "all" or "file")
            {
                foreach (var pack in packs)
                {
                    if (ListPackFiles(pack).Count == 0)
                        rows.Add(new[] { "空包", Path.GetFileName(pack), "包内没有可读文件" });
                }
            }

            var body = LogTarget.Table("txt", "光影包冲突检查 " + instanceId,
                new[] { "类型", "对象", "说明" }, rows);

            return rows.Count == 0
                ? CapabilityResult.Success("检查 " + packs.Count.ToString(CultureInfo.InvariantCulture)
                    + " 个光影包，没有发现冲突")
                : CapabilityResult.Success("检查 " + packs.Count.ToString(CultureInfo.InvariantCulture)
                    + " 个光影包，发现 " + rows.Count.ToString(CultureInfo.InvariantCulture)
                    + " 处需要留意" + Environment.NewLine + body);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return CapabilityResult.Fail("SHADER_CONFLICT_FAILED", "检查失败：" + ex.Message);
        }
    }

    // ------------------------------------------------------------ 预设 / 检索 / 排序 / 体积

    private static CapabilityResult PresetList(CapabilityContext context)
    {
        var format = context.Get("format", "txt").ToLowerInvariant();
        if (format is not ("txt" or "json" or "md"))
            return SettingsGuard.BadArg("format", format, new[] { "txt", "json", "md" });

        if (context.DryRun)
            return CapabilityResult.Planned("将列出内置光影预设");

        var rows = ShaderSupport.BuiltInPresets.Values
            .Select(preset => (IReadOnlyList<string>)new[]
            {
                preset.Name,
                preset.Summary,
                string.Join(", ", preset.Settings.Select(pair => pair.Key + "=" + pair.Value)),
            })
            .ToList();

        var body = LogTarget.Table(format, "内置光影预设",
            new[] { "预设", "说明", "参数" }, rows);

        return CapabilityResult.Success("共 " + rows.Count.ToString(CultureInfo.InvariantCulture)
            + " 个内置预设" + Environment.NewLine + body);
    }

    private static CapabilityResult PresetApply(CapabilityContext context)
    {
        var dir = PackDirOf(context, out var instanceId);
        if (dir.Length == 0)
            return CapabilityResult.Fail("SHADER_NO_INSTANCE", "缺少实例 id");

        var preset = context.Get("preset", "medium").ToLowerInvariant();
        if (!ShaderSupport.BuiltInPresets.ContainsKey(preset))
            return SettingsGuard.BadArg("preset", preset, ShaderSupport.BuiltInPresets.Keys.ToList());

        var path = context.Get("shaderName").Trim();
        var packPath = path.Length > 0 ? ResolvePack(dir, path) : null;
        if (packPath is null)
        {
            // 没指定包就用第一个启用的
            packPath = Directory.Exists(dir)
                ? Directory.EnumerateFileSystemEntries(dir)
                    .FirstOrDefault(entry => !entry.EndsWith(".disabled", StringComparison.OrdinalIgnoreCase)
                                             && Directory.Exists(entry))
                : null;
        }

        if (packPath is null)
            return CapabilityResult.Fail("SHADER_NOT_FOUND", "找不到可应用预设的光影包");

        if (context.DryRun)
            return CapabilityResult.Planned("将把预设 " + preset + " 应用到 "
                + Path.GetFileName(packPath));

        try
        {
            var written = ShaderSupport.ApplyPreset(packPath, preset);
            return CapabilityResult.Success("已把预设 " + preset + " 应用到 "
                + Path.GetFileName(packPath) + Environment.NewLine + "写出：" + written,
                new[] { written });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
                                       or ArgumentException or DirectoryNotFoundException)
        {
            return CapabilityResult.Fail("SHADER_PRESET_FAILED", "应用预设失败：" + ex.Message);
        }
    }

    private static CapabilityResult SearchPacks(CapabilityContext context)
    {
        var dir = PackDirOf(context, out var instanceId);
        if (dir.Length == 0)
            return CapabilityResult.Fail("SHADER_NO_INSTANCE", "缺少实例 id");
        if (!Directory.Exists(dir))
            return CapabilityResult.Fail("SHADER_NO_DIR", "实例没有 shaderpacks 目录：" + dir);

        var keyword = context.Get("keyword").Trim();
        if (keyword.Length == 0)
            return CapabilityResult.Fail("SHADER_NO_KEYWORD", "缺少 keyword：搜索关键字");

        var field = context.Get("field", "name").ToLowerInvariant();

        if (context.DryRun)
            return CapabilityResult.Planned("将在 " + instanceId + " 的光影包里搜「" + keyword + "」");

        var rows = new List<IReadOnlyList<string>>();
        foreach (var pack in Directory.EnumerateFileSystemEntries(dir))
        {
            context.Cancellation.ThrowIfCancellationRequested();
            var name = Path.GetFileName(pack);
            var enabled = !name.EndsWith(".disabled", StringComparison.OrdinalIgnoreCase);

            var hit = field switch
            {
                "file" => ListPackFiles(pack).Any(file =>
                    file.Contains(keyword, StringComparison.OrdinalIgnoreCase)),
                "content" => ListPackFiles(pack).Any(file =>
                    file.Contains(keyword, StringComparison.OrdinalIgnoreCase)),
                _ => name.Contains(keyword, StringComparison.OrdinalIgnoreCase),
            };

            if (!hit)
                continue;

            rows.Add(new[]
            {
                name,
                enabled ? "启用" : "停用",
                LogTarget.SizeText(SizeOf(pack)),
            });
        }

        var body = LogTarget.Table("txt", "光影视检索 " + keyword,
            new[] { "包", "状态", "体积" }, rows);

        return rows.Count == 0
            ? CapabilityResult.Success("没有光影包命中「" + keyword + "」")
            : CapabilityResult.Success("命中 " + rows.Count.ToString(CultureInfo.InvariantCulture)
                + " 个" + Environment.NewLine + body);
    }

    private static CapabilityResult SortPacks(CapabilityContext context)
    {
        var dir = PackDirOf(context, out var instanceId);
        if (dir.Length == 0)
            return CapabilityResult.Fail("SHADER_NO_INSTANCE", "缺少实例 id");
        if (!Directory.Exists(dir))
            return CapabilityResult.Fail("SHADER_NO_DIR", "实例没有 shaderpacks 目录：" + dir);

        var by = context.Get("by", "name").ToLowerInvariant();
        var descending = string.Equals(context.Get("direction", "asc"), "desc", StringComparison.OrdinalIgnoreCase);

        if (context.DryRun)
            return CapabilityResult.Planned("将按 " + by + " 排序光影包列表");

        var packs = Directory.EnumerateFileSystemEntries(dir)
            .Select(path => new
            {
                Path = path,
                Name = Path.GetFileName(path),
                Enabled = !path.EndsWith(".disabled", StringComparison.OrdinalIgnoreCase),
                Size = SizeOf(path),
                Modified = File.Exists(path) ? File.GetLastWriteTime(path) : Directory.GetLastWriteTime(path),
            })
            .ToList();

        var ordered = by switch
        {
            "size" => descending
                ? packs.OrderByDescending(item => item.Size)
                : packs.OrderBy(item => item.Size),
            "updated" => descending
                ? packs.OrderByDescending(item => item.Modified)
                : packs.OrderBy(item => item.Modified),
            _ => descending
                ? packs.OrderByDescending(item => item.Name, StringComparer.OrdinalIgnoreCase)
                : packs.OrderBy(item => item.Name, StringComparer.OrdinalIgnoreCase),
        };

        var rows = ordered
            .Select(item => (IReadOnlyList<string>)new[]
            {
                item.Name,
                item.Enabled ? "启用" : "停用",
                LogTarget.SizeText(item.Size),
                item.Modified.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture),
            })
            .ToList();

        var body = LogTarget.Table("txt", "光影包排序（" + by + " "
            + (descending ? "降序" : "升序") + "）",
            new[] { "包", "状态", "体积", "修改时间" }, rows);

        return CapabilityResult.Success("共 " + packs.Count.ToString(CultureInfo.InvariantCulture)
            + " 个光影包" + Environment.NewLine + body);
    }

    private static CapabilityResult SizeReport(CapabilityContext context)
    {
        var dir = PackDirOf(context, out var instanceId);
        if (dir.Length == 0)
            return CapabilityResult.Fail("SHADER_NO_INSTANCE", "缺少实例 id");
        if (!Directory.Exists(dir))
            return CapabilityResult.Fail("SHADER_NO_DIR", "实例没有 shaderpacks 目录：" + dir);

        var requested = context.Get("shaderName").Trim();

        if (context.DryRun)
            return CapabilityResult.Planned("将统计 " + instanceId + " 的光影包体积");

        if (requested.Length > 0)
        {
            var path = ResolvePack(dir, requested);
            if (path is null)
                return CapabilityResult.Fail("SHADER_NOT_FOUND", "找不到光影包：" + requested);

            var files = ListPackFiles(path);
            var rows = files
                .Select(name => (IReadOnlyList<string>)new[] { name, "—" })
                .Take(50)
                .ToList();

            return CapabilityResult.Success("光影包 " + Path.GetFileName(path) + " 共 "
                + files.Count.ToString(CultureInfo.InvariantCulture) + " 个文件，合计 "
                + LogTarget.SizeText(SizeOf(path)) + Environment.NewLine
                + LogTarget.Table("txt", "包内文件", new[] { "路径", "备注" }, rows));
        }

        var summary = Directory.EnumerateFileSystemEntries(dir)
            .Select(path => (IReadOnlyList<string>)new[]
            {
                Path.GetFileName(path),
                LogTarget.SizeText(SizeOf(path)),
                ListPackFiles(path).Count.ToString(CultureInfo.InvariantCulture),
            })
            .OrderByDescending(row => row[1].Length)
            .ToList();

        var total = Directory.EnumerateFileSystemEntries(dir).Sum(SizeOf);

        return CapabilityResult.Success("共 " + summary.Count.ToString(CultureInfo.InvariantCulture)
            + " 个光影包，合计 " + LogTarget.SizeText(total) + Environment.NewLine
            + LogTarget.Table("txt", "光影包体积 " + instanceId,
                new[] { "包", "体积", "文件数" }, summary));
    }

    // ------------------------------------------------------------ 补丁 / 配置 / 文件 / 元数据

    private static CapabilityResult PatchPack(CapabilityContext context)
    {
        var dir = PackDirOf(context, out _);
        if (dir.Length == 0)
            return CapabilityResult.Fail("SHADER_NO_INSTANCE", "缺少实例 id");

        var packPath = ResolvePack(dir, context.Get("packPath"));
        if (packPath is null)
            return CapabilityResult.Fail("SHADER_NOT_FOUND", "找不到光影包：" + context.Get("packPath"));

        var patchPath = context.Get("patchPath").Trim();
        if (patchPath.Length == 0)
            return CapabilityResult.Fail("SHADER_NO_PATCH", "缺少 patchPath：补丁 zip");
        if (!File.Exists(patchPath))
            return CapabilityResult.Fail("SHADER_NOT_FOUND", "补丁文件不存在：" + patchPath);
        if (!Directory.Exists(packPath))
            return CapabilityResult.Fail("SHADER_NOT_DIR", "补丁只支持解压后的目录形式光影包");

        if (context.DryRun)
            return CapabilityResult.Planned("将把 " + Path.GetFileName(patchPath) + " 打到 "
                + Path.GetFileName(packPath));

        try
        {
            var written = new List<string>();
            using var archive = ZipFile.OpenRead(patchPath);
            foreach (var entry in archive.Entries)
            {
                context.Cancellation.ThrowIfCancellationRequested();
                if (entry.FullName.EndsWith('/') || entry.FullName.EndsWith('\\'))
                    continue;
                if (FileSupport.HasTraversal(entry.FullName))
                    return CapabilityResult.Fail("SHADER_BAD_PATCH", "补丁含越界条目：" + entry.FullName);

                var dest = Path.Combine(packPath, entry.FullName.Replace('/', Path.DirectorySeparatorChar));
                if (!FileSupport.IsInside(packPath, dest))
                    return CapabilityResult.Fail("SHADER_BAD_PATCH", "补丁含越界条目：" + entry.FullName);

                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                entry.ExtractToFile(dest, overwrite: true);
                written.Add(dest);
            }

            return CapabilityResult.Success("已应用补丁，" + written.Count.ToString(CultureInfo.InvariantCulture)
                + " 个文件被覆盖", written);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return CapabilityResult.Fail("SHADER_PATCH_FAILED", "打补丁失败：" + ex.Message);
        }
    }

    private static CapabilityResult ExportConfig(CapabilityContext context)
    {
        var dir = PackDirOf(context, out _);
        if (dir.Length == 0)
            return CapabilityResult.Fail("SHADER_NO_INSTANCE", "缺少实例 id");

        var packPath = ResolvePack(dir, context.Get("packPath"));
        if (packPath is null)
            return CapabilityResult.Fail("SHADER_NOT_FOUND", "找不到光影包：" + context.Get("packPath"));

        var format = context.Get("format", "json").ToLowerInvariant();
        if (format is not ("json" or "ini"))
            return SettingsGuard.BadArg("format", format, new[] { "json", "ini" });

        if (context.DryRun)
            return CapabilityResult.Planned("将导出 " + Path.GetFileName(packPath) + " 的配置");

        try
        {
            var entries = ReadConfig(packPath);
            if (entries.Count == 0)
                return CapabilityResult.Fail("SHADER_NO_CONFIG", "包里没有可导出的配置项");

            var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
            var path = Path.Combine(Runtime.Root, "shaderpacks-exports",
                Path.GetFileNameWithoutExtension(packPath) + "-config-" + stamp
                + (format == "json" ? ".json" : ".ini"));

            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var text = format == "json"
                ? JsonSerializer.Serialize(entries, new JsonSerializerOptions { WriteIndented = true })
                : string.Join(Environment.NewLine, entries.Select(pair => pair.Key + "=" + pair.Value));
            File.WriteAllText(path, text, new UTF8Encoding(false));

            return CapabilityResult.Success("已导出 " + entries.Count.ToString(CultureInfo.InvariantCulture)
                + " 项配置到 " + path, new[] { path });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return CapabilityResult.Fail("SHADER_EXPORT_CONFIG_FAILED", "导出配置失败：" + ex.Message);
        }
    }

    private static CapabilityResult ImportConfig(CapabilityContext context)
    {
        var dir = PackDirOf(context, out _);
        if (dir.Length == 0)
            return CapabilityResult.Fail("SHADER_NO_INSTANCE", "缺少实例 id");

        var packPath = ResolvePack(dir, context.Get("packPath"));
        var configFile = context.Get("configFile").Trim();
        if (configFile.Length == 0)
            return CapabilityResult.Fail("SHADER_NO_FILE", "缺少 configFile：配置文件路径");
        if (!File.Exists(configFile))
            return CapabilityResult.Fail("SHADER_NOT_FOUND", "配置文件不存在：" + configFile);

        if (packPath is null)
            return CapabilityResult.Fail("SHADER_NOT_FOUND", "找不到要写入配置的光影包");
        if (!Directory.Exists(packPath))
            return CapabilityResult.Fail("SHADER_NOT_DIR", "只有目录形式的光影包可以写入配置");

        var mode = context.Get("mode", "merge").ToLowerInvariant();
        if (mode is not ("merge" or "replace"))
            return SettingsGuard.BadArg("mode", mode, new[] { "merge", "replace" });

        if (context.DryRun)
            return CapabilityResult.Planned("将把 " + Path.GetFileName(configFile)
                + " 以 " + mode + " 模式写入 " + Path.GetFileName(packPath));

        try
        {
            var incoming = ReadConfigFile(configFile);
            if (incoming.Count == 0)
                return CapabilityResult.Fail("SHADER_EMPTY_FILE", "配置文件里没有可用的键值");

            var target = Path.Combine(packPath, "shaders", "properties.txt");
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);

            var entries = mode == "replace" || !File.Exists(target)
                ? new SortedDictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                : new SortedDictionary<string, string>(ReadConfigFile(target), StringComparer.OrdinalIgnoreCase);

            foreach (var pair in incoming)
                entries[pair.Key] = pair.Value;

            File.WriteAllLines(target, entries.Select(pair => pair.Key + "=" + pair.Value),
                new UTF8Encoding(false));

            return CapabilityResult.Success("已写入 " + entries.Count.ToString(CultureInfo.InvariantCulture)
                + " 项配置到 " + target, new[] { target });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return CapabilityResult.Fail("SHADER_IMPORT_CONFIG_FAILED", "写入配置失败：" + ex.Message);
        }
    }

    private static CapabilityResult ListFiles(CapabilityContext context)
    {
        var dir = PackDirOf(context, out _);
        if (dir.Length == 0)
            return CapabilityResult.Fail("SHADER_NO_INSTANCE", "缺少实例 id");

        var packPath = ResolvePack(dir, context.Get("packPath"));
        if (packPath is null)
            return CapabilityResult.Fail("SHADER_NOT_FOUND", "找不到光影包：" + context.Get("packPath"));

        var filter = context.Get("filter", "all").ToLowerInvariant();
        var sortBy = context.Get("sortBy", "name").ToLowerInvariant();
        var ascending = !string.Equals(context.Get("order", "asc"), "desc", StringComparison.OrdinalIgnoreCase);

        if (context.DryRun)
            return CapabilityResult.Planned("将列出 " + Path.GetFileName(packPath) + " 里的文件（" + filter + "）");

        try
        {
            var files = ListPackFiles(packPath);
            var matched = filter switch
            {
                "glsl" => files.Where(name => name.EndsWith(".glsl", StringComparison.OrdinalIgnoreCase)),
                "vsh" => files.Where(name => name.EndsWith(".vsh", StringComparison.OrdinalIgnoreCase)),
                "fsh" => files.Where(name => name.EndsWith(".fsh", StringComparison.OrdinalIgnoreCase)),
                "json" => files.Where(name => name.EndsWith(".json", StringComparison.OrdinalIgnoreCase)),
                "properties" => files.Where(name => name.EndsWith(".properties", StringComparison.OrdinalIgnoreCase)
                                                    || name.EndsWith(".txt", StringComparison.OrdinalIgnoreCase)),
                _ => files,
            };

            var ordered = sortBy switch
            {
                "date" => ascending
                    ? matched.OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
                    : matched.OrderByDescending(name => name, StringComparer.OrdinalIgnoreCase),
                _ => ascending
                    ? matched.OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
                    : matched.OrderByDescending(name => name, StringComparer.OrdinalIgnoreCase),
            };

            var rows = ordered
                .Select(name => (IReadOnlyList<string>)new[] { name, Path.GetExtension(name) })
                .Take(500)
                .ToList();

            var body = LogTarget.Table("txt", "包内文件 " + Path.GetFileName(packPath),
                new[] { "路径", "类型" }, rows);

            return CapabilityResult.Success("共 " + files.Count.ToString(CultureInfo.InvariantCulture)
                + " 个文件，命中 " + rows.Count.ToString(CultureInfo.InvariantCulture)
                + " 个" + Environment.NewLine + body);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return CapabilityResult.Fail("SHADER_LIST_FILES_FAILED", "列出文件失败：" + ex.Message);
        }
    }

    private static CapabilityResult ExtractPack(CapabilityContext context)
    {
        var dir = PackDirOf(context, out _);
        if (dir.Length == 0)
            return CapabilityResult.Fail("SHADER_NO_INSTANCE", "缺少实例 id");

        var packPath = ResolvePack(dir, context.Get("packPath"));
        if (packPath is null)
            return CapabilityResult.Fail("SHADER_NOT_FOUND", "找不到光影包：" + context.Get("packPath"));

        var targetRaw = context.Get("targetPath").Trim();
        if (targetRaw.Length == 0)
            return CapabilityResult.Fail("SHADER_NO_TARGET", "缺少 targetPath：解包目标目录");
        if (FileSupport.HasTraversal(targetRaw))
            return CapabilityResult.Fail("SHADER_BAD_PATH", "目标路径包含 .. 片段，已拒绝");

        var target = FileSupport.Resolve(targetRaw);

        if (context.DryRun)
            return CapabilityResult.Planned("将把 " + Path.GetFileName(packPath) + " 解包到 " + target);

        try
        {
            Directory.CreateDirectory(target);

            if (Directory.Exists(packPath))
            {
                CopyTree(packPath, target);
                return CapabilityResult.Success("已把目录内容复制到 " + target, new[] { target });
            }

            using var archive = ZipFile.OpenRead(packPath);
            var count = 0;
            foreach (var entry in archive.Entries)
            {
                context.Cancellation.ThrowIfCancellationRequested();
                if (entry.FullName.EndsWith('/') || entry.FullName.EndsWith('\\'))
                    continue;
                if (FileSupport.HasTraversal(entry.FullName))
                    return CapabilityResult.Fail("SHADER_BAD_ARCHIVE", "包含越界条目：" + entry.FullName);

                var dest = Path.Combine(target, entry.FullName.Replace('/', Path.DirectorySeparatorChar));
                if (!FileSupport.IsInside(target, dest))
                    return CapabilityResult.Fail("SHADER_BAD_ARCHIVE", "包含越界条目：" + entry.FullName);

                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                entry.ExtractToFile(dest, overwrite: true);
                count++;
            }

            return CapabilityResult.Success("已解包 " + count.ToString(CultureInfo.InvariantCulture)
                + " 个文件到 " + target, new[] { target });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return CapabilityResult.Fail("SHADER_EXTRACT_FAILED", "解包失败：" + ex.Message);
        }
    }

    private static CapabilityResult UpdateMeta(CapabilityContext context)
    {
        var dir = PackDirOf(context, out _);
        if (dir.Length == 0)
            return CapabilityResult.Fail("SHADER_NO_INSTANCE", "缺少实例 id");

        var packPath = ResolvePack(dir, context.Get("packPath"));
        if (packPath is null)
            return CapabilityResult.Fail("SHADER_NOT_FOUND", "找不到光影包：" + context.Get("packPath"));
        if (!Directory.Exists(packPath))
            return CapabilityResult.Fail("SHADER_NOT_DIR", "只有目录形式的光影包可以更新元数据");

        var newMeta = context.Get("newMeta").Trim();
        if (newMeta.Length == 0)
            return CapabilityResult.Fail("SHADER_NO_META", "缺少 newMeta：新的 JSON 元数据");

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(newMeta);
        }
        catch (JsonException ex)
        {
            return CapabilityResult.Fail("SHADER_BAD_JSON", "newMeta 不是合法 JSON：" + ex.Message);
        }

        using (document)
        {
            var target = Path.Combine(packPath, "shaders", "shaderpack.json");
            if (context.DryRun)
                return CapabilityResult.Planned("将把元数据写入 " + target);

            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.WriteAllText(target,
                    JsonSerializer.Serialize(document.RootElement,
                        new JsonSerializerOptions { WriteIndented = true }),
                    new UTF8Encoding(false));

                return CapabilityResult.Success("已更新元数据：" + target, new[] { target });
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return CapabilityResult.Fail("SHADER_META_FAILED", "写入元数据失败：" + ex.Message);
            }
        }
    }

    private static CapabilityResult VerifyIntegrity(CapabilityContext context)
    {
        var dir = PackDirOf(context, out _);
        if (dir.Length == 0)
            return CapabilityResult.Fail("SHADER_NO_INSTANCE", "缺少实例 id");

        var packPath = ResolvePack(dir, context.Get("packPath"));
        if (packPath is null)
            return CapabilityResult.Fail("SHADER_NOT_FOUND", "找不到光影包：" + context.Get("packPath"));

        var algorithm = context.Get("algorithm", "sha256").ToLowerInvariant();
        if (algorithm is not ("sha256" or "md5"))
            return SettingsGuard.BadArg("algorithm", algorithm, new[] { "sha256", "md5" });

        if (context.DryRun)
            return CapabilityResult.Planned("将用 " + algorithm + " 校验 " + Path.GetFileName(packPath));

        try
        {
            var rows = new List<IReadOnlyList<string>>();
            var checkedCount = 0;
            long total = 0;

            if (Directory.Exists(packPath))
            {
                foreach (var file in Directory.EnumerateFiles(packPath, "*", SearchOption.AllDirectories))
                {
                    context.Cancellation.ThrowIfCancellationRequested();
                    var info = new FileInfo(file);
                    total += info.Length;
                    var hash = FileSupport.Hash(file, algorithm, context.Cancellation);
                    rows.Add(new[]
                    {
                        Path.GetRelativePath(packPath, file),
                        LogTarget.SizeText(info.Length),
                        hash,
                    });
                    checkedCount++;

                    if (checkedCount >= 500)
                        break;
                }
            }
            else
            {
                using var archive = ZipFile.OpenRead(packPath);
                foreach (var entry in archive.Entries.Take(500))
                {
                    context.Cancellation.ThrowIfCancellationRequested();
                    if (entry.FullName.EndsWith('/'))
                        continue;
                    total += entry.Length;

                    using var stream = entry.Open();
                    using var sha = System.Security.Cryptography.SHA256.Create();
                    var hash = Convert.ToHexString(sha.ComputeHash(stream)).ToLowerInvariant();
                    rows.Add(new[] { entry.FullName, LogTarget.SizeText(entry.Length), hash });
                    checkedCount++;
                }
            }

            var body = LogTarget.Table("txt", "完整性校验 " + Path.GetFileName(packPath),
                new[] { "文件", "体积", algorithm }, rows);

            return CapabilityResult.Success("校验 " + checkedCount.ToString(CultureInfo.InvariantCulture)
                + " 个文件，合计 " + LogTarget.SizeText(total) + Environment.NewLine + body);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return CapabilityResult.Fail("SHADER_VERIFY_FAILED", "校验失败：" + ex.Message);
        }
    }

    // ------------------------------------------------------------ 公用

    private static IReadOnlyList<string> ListPackFiles(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                return Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories)
                    .Select(file => Path.GetRelativePath(path, file).Replace('\\', '/'))
                    .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
                    .ToList();
            }

            using var archive = ZipFile.OpenRead(path);
            return archive.Entries
                .Where(entry => !entry.FullName.EndsWith('/') && !entry.FullName.EndsWith('\\'))
                .Select(entry => entry.FullName)
                .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return Array.Empty<string>();
        }
    }

    private static long SizeOf(string path)
    {
        try
        {
            if (File.Exists(path))
                return new FileInfo(path).Length;

            if (!Directory.Exists(path))
                return 0;

            return Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories)
                .Sum(file => new FileInfo(file).Length);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return 0;
        }
    }

    private static void CopyTree(string source, string target)
    {
        Directory.CreateDirectory(target);
        foreach (var dir in Directory.EnumerateDirectories(source, "*", SearchOption.AllDirectories))
            Directory.CreateDirectory(Path.Combine(target, Path.GetRelativePath(source, dir)));

        foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            var dest = Path.Combine(target, Path.GetRelativePath(source, file));
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            File.Copy(file, dest, overwrite: true);
        }
    }

    private static SortedDictionary<string, string> ReadConfig(string packPath)
        => new(ReadConfigFile(Path.Combine(packPath, "shaders", "properties.txt")),
            StringComparer.OrdinalIgnoreCase);

    private static Dictionary<string, string> ReadConfigFile(string path)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (!File.Exists(path))
            return result;

        try
        {
            foreach (var line in File.ReadLines(path))
            {
                var trimmed = line.Trim();
                if (trimmed.Length == 0 || trimmed.StartsWith('#'))
                    continue;

                var separator = trimmed.IndexOf('=');
                if (separator <= 0)
                    separator = trimmed.IndexOf(':');
                if (separator <= 0)
                    continue;

                result[trimmed[..separator].Trim()] = trimmed[(separator + 1)..].Trim();
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // 读不了就当空配置
        }

        return result;
    }
}