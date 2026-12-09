// 资源包域补充实现：克隆、校验、补丁、配置读写、文件列表、解包、元数据、检索、排序。
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using SL.Core.Boot;
using SL.Core.Capabilities;

namespace SL.Core.Capabilities.Executors;

public sealed partial class ResourcePackCapabilities
{
    private static CapabilityResult ClonePack(CapabilityContext context)
    {
        var instanceId = ResourcePackSupport.ResolveInstanceId(context);
        if (instanceId.Length == 0)
            return ResourcePackSupport.NoInstance(PackDomain.ResourcePack);

        var dir = ResourcePackSupport.DirOf(PackDomain.ResourcePack, instanceId);
        var source = ResourcePackSupport.Resolve(PackDomain.ResourcePack, instanceId, context.Get("source"));
        if (source is null)
            return ResourcePackSupport.NoPack(PackDomain.ResourcePack, context.Get("source"));

        var targetName = context.Get("target").Trim();
        if (targetName.Length == 0)
            return CapabilityResult.Fail("RESPACK_NO_TARGET", "缺少 target：新包名");
        if (FileSupport.HasTraversal(targetName))
            return CapabilityResult.Fail("RESPACK_BAD_PATH", "目标名包含 .. 片段，已拒绝");

        var sourcePath = Path.Combine(dir, source);
        var isDirectory = Directory.Exists(sourcePath);
        var extension = isDirectory ? "" : ".zip";
        var target = Path.Combine(dir, Path.GetFileNameWithoutExtension(targetName) + extension);

        var overwrite = context.Get("overwrite", "skip").ToLowerInvariant();
        if (File.Exists(target) || Directory.Exists(target))
        {
            if (overwrite != "replace")
                return CapabilityResult.Fail("RESPACK_TARGET_EXISTS", "目标已存在：" + target);
        }

        if (context.DryRun)
            return CapabilityResult.Planned("将把 " + source + " 克隆为 " + Path.GetFileName(target));

        try
        {
            ResourcePackSupport.CopyEntry(sourcePath, target, isDirectory);
            return CapabilityResult.Success("已克隆为 " + Path.GetFileName(target), new[] { target });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return CapabilityResult.Fail("RESPACK_CLONE_FAILED", "克隆失败：" + ex.Message);
        }
    }

    private static CapabilityResult VerifyIntegrity(CapabilityContext context)
    {
        var instanceId = ResourcePackSupport.ResolveInstanceId(context);
        if (instanceId.Length == 0)
            return ResourcePackSupport.NoInstance(PackDomain.ResourcePack);

        var dir = ResourcePackSupport.DirOf(PackDomain.ResourcePack, instanceId);
        var pack = ResourcePackSupport.Resolve(PackDomain.ResourcePack, instanceId, context.Get("packName"));
        if (pack is null)
            return ResourcePackSupport.NoPack(PackDomain.ResourcePack, context.Get("packName"));

        var algorithm = context.Get("algorithm", "sha256").ToLowerInvariant();
        if (algorithm is not ("sha256" or "md5"))
            return SettingsGuard.BadArg("algorithm", algorithm, new[] { "sha256", "md5" });

        var path = Path.Combine(dir, pack);
        if (context.DryRun)
            return CapabilityResult.Planned("将用 " + algorithm + " 校验 " + pack);

        try
        {
            var rows = new List<IReadOnlyList<string>>();
            var count = 0;
            long total = 0;

            if (Directory.Exists(path))
            {
                foreach (var file in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories))
                {
                    context.Cancellation.ThrowIfCancellationRequested();
                    var info = new FileInfo(file);
                    total += info.Length;
                    rows.Add(new[]
                    {
                        Path.GetRelativePath(path, file).Replace('\\', '/'),
                        ResourcePackSupport.SizeText(info.Length),
                        FileSupport.Hash(file, algorithm, context.Cancellation),
                    });
                    if (++count >= 500)
                        break;
                }
            }
            else
            {
                using var archive = ZipFile.OpenRead(path);
                foreach (var entry in archive.Entries.Where(entry => !entry.FullName.EndsWith('/')).Take(500))
                {
                    context.Cancellation.ThrowIfCancellationRequested();
                    total += entry.Length;
                    using var stream = entry.Open();
                    using var hasher = System.Security.Cryptography.SHA256.Create();
                    rows.Add(new[]
                    {
                        entry.FullName,
                        ResourcePackSupport.SizeText(entry.Length),
                        Convert.ToHexString(hasher.ComputeHash(stream)).ToLowerInvariant(),
                    });
                    count++;
                }
            }

            var body = LogTarget.Table("txt", "资源包完整性 " + pack,
                new[] { "文件", "体积", algorithm }, rows);

            return CapabilityResult.Success("校验 " + count.ToString(CultureInfo.InvariantCulture)
                + " 个文件，合计 " + ResourcePackSupport.SizeText(total)
                + Environment.NewLine + body);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return CapabilityResult.Fail("RESPACK_VERIFY_FAILED", "校验失败：" + ex.Message);
        }
    }

    private static CapabilityResult PatchPack(CapabilityContext context)
    {
        var instanceId = ResourcePackSupport.ResolveInstanceId(context);
        if (instanceId.Length == 0)
            return ResourcePackSupport.NoInstance(PackDomain.ResourcePack);

        var dir = ResourcePackSupport.DirOf(PackDomain.ResourcePack, instanceId);
        var pack = ResourcePackSupport.Resolve(PackDomain.ResourcePack, instanceId, context.Get("packName"));
        if (pack is null)
            return ResourcePackSupport.NoPack(PackDomain.ResourcePack, context.Get("packName"));

        var patchPath = context.Get("patchPath").Trim();
        if (patchPath.Length == 0)
            return CapabilityResult.Fail("RESPACK_NO_PATCH", "缺少 patchPath：补丁 zip");
        if (!File.Exists(patchPath))
            return CapabilityResult.Fail("RESPACK_NO_PATCH", "补丁文件不存在：" + patchPath);

        var target = Path.Combine(dir, pack);
        if (!Directory.Exists(target))
            return CapabilityResult.Fail("RESPACK_NOT_DIR", "补丁只支持解压后的目录形式资源包");

        if (context.DryRun)
            return CapabilityResult.Planned("将把 " + Path.GetFileName(patchPath) + " 打到 " + pack);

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
                    return CapabilityResult.Fail("RESPACK_BAD_PATCH", "补丁含越界条目：" + entry.FullName);

                var dest = Path.Combine(target, entry.FullName.Replace('/', Path.DirectorySeparatorChar));
                if (!FileSupport.IsInside(target, dest))
                    return CapabilityResult.Fail("RESPACK_BAD_PATCH", "补丁含越界条目：" + entry.FullName);

                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                entry.ExtractToFile(dest, overwrite: true);
                written.Add(dest);
            }

            return CapabilityResult.Success("已打补丁，" + written.Count.ToString(CultureInfo.InvariantCulture)
                + " 个文件被覆盖", written);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return CapabilityResult.Fail("RESPACK_PATCH_FAILED", "打补丁失败：" + ex.Message);
        }
    }

    private static CapabilityResult ExportConfig(CapabilityContext context)
    {
        var instanceId = ResourcePackSupport.ResolveInstanceId(context);
        if (instanceId.Length == 0)
            return ResourcePackSupport.NoInstance(PackDomain.ResourcePack);

        var dir = ResourcePackSupport.DirOf(PackDomain.ResourcePack, instanceId);
        var pack = ResourcePackSupport.Resolve(PackDomain.ResourcePack, instanceId, context.Get("packName"));
        if (pack is null)
            return ResourcePackSupport.NoPack(PackDomain.ResourcePack, context.Get("packName"));

        var format = context.Get("format", "json").ToLowerInvariant();
        if (format is not ("json" or "ini"))
            return SettingsGuard.BadArg("format", format, new[] { "json", "ini" });

        var path = Path.Combine(dir, pack);
        var isDirectory = Directory.Exists(path);

        if (context.DryRun)
            return CapabilityResult.Planned("将导出 " + pack + " 的清单与元数据");

        try
        {
            var meta = ResourcePackSupport.ReadMeta(PackDomain.ResourcePack, path, isDirectory);
            var payload = new
            {
                pack = pack,
                enabled = ResourcePackSupport.IsEnabledName(pack),
                isDirectory,
                sizeBytes = isDirectory ? ResourcePackSupport.FolderSize(path) : new FileInfo(path).Length,
                packFormat = meta.PackFormat,
                description = meta.Description,
                hasManifest = meta.HasManifest,
                files = ResourcePackSupport.ZipEntries(path, 2000),
                notes = meta.Notes,
            };

            var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
            var exportPath = Path.Combine(ResourcePackSupport.ExportDirOf(instanceId),
                Path.GetFileNameWithoutExtension(pack) + "-config-" + stamp
                + (format == "json" ? ".json" : ".ini"));

            Directory.CreateDirectory(Path.GetDirectoryName(exportPath)!);
            var text = format == "json"
                ? JsonSerializer.Serialize(payload, new JsonSerializerOptions { WriteIndented = true })
                : "pack=" + pack + Environment.NewLine
                  + "enabled=" + payload.enabled + Environment.NewLine
                  + "packFormat=" + payload.packFormat + Environment.NewLine
                  + "description=" + payload.description;
            File.WriteAllText(exportPath, text, new UTF8Encoding(false));

            return CapabilityResult.Success("已导出配置到 " + exportPath, new[] { exportPath });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return CapabilityResult.Fail("RESPACK_EXPORT_CONFIG_FAILED", "导出失败：" + ex.Message);
        }
    }

    private static CapabilityResult ImportConfig(CapabilityContext context)
    {
        var instanceId = ResourcePackSupport.ResolveInstanceId(context);
        if (instanceId.Length == 0)
            return ResourcePackSupport.NoInstance(PackDomain.ResourcePack);

        var configFile = context.Get("configFile").Trim();
        if (configFile.Length == 0)
            return CapabilityResult.Fail("RESPACK_NO_FILE", "缺少 configFile：配置文件路径");
        if (!File.Exists(configFile))
            return CapabilityResult.Fail("RESPACK_NO_FILE", "配置文件不存在：" + configFile);

        var dir = ResourcePackSupport.DirOf(PackDomain.ResourcePack, instanceId);
        var pack = ResourcePackSupport.Resolve(PackDomain.ResourcePack, instanceId, context.Get("packName"));
        if (pack is null)
            return ResourcePackSupport.NoPack(PackDomain.ResourcePack, context.Get("packName"));

        var target = Path.Combine(dir, pack);
        if (!Directory.Exists(target))
            return CapabilityResult.Fail("RESPACK_NOT_DIR", "只有目录形式资源包可以写回配置");

        var mode = context.Get("mode", "merge").ToLowerInvariant();
        if (mode is not ("merge" or "replace"))
            return SettingsGuard.BadArg("mode", mode, new[] { "merge", "replace" });

        if (context.DryRun)
            return CapabilityResult.Planned("将把 " + Path.GetFileName(configFile) + " 写入 " + pack);

        try
        {
            var manifestPath = Path.Combine(target, "pack.mcmeta");
            if (mode == "replace" || !File.Exists(manifestPath))
            {
                File.Copy(configFile, manifestPath, overwrite: true);
            }
            else
            {
                // merge：只补齐缺失的顶层键
                using var incoming = JsonDocument.Parse(File.ReadAllText(configFile));
                using var existing = JsonDocument.Parse(File.ReadAllText(manifestPath));

                var merged = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
                foreach (var property in existing.RootElement.EnumerateObject())
                    merged[property.Name] = property.Value.Clone();
                foreach (var property in incoming.RootElement.EnumerateObject())
                    if (!merged.ContainsKey(property.Name))
                        merged[property.Name] = property.Value.Clone();

                File.WriteAllText(manifestPath,
                    JsonSerializer.Serialize(merged, new JsonSerializerOptions { WriteIndented = true }),
                    new UTF8Encoding(false));
            }

            return CapabilityResult.Success("已写回配置：" + manifestPath, new[] { manifestPath });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return CapabilityResult.Fail("RESPACK_IMPORT_CONFIG_FAILED", "写回配置失败：" + ex.Message);
        }
    }

    private static CapabilityResult ListFiles(CapabilityContext context)
    {
        var instanceId = ResourcePackSupport.ResolveInstanceId(context);
        if (instanceId.Length == 0)
            return ResourcePackSupport.NoInstance(PackDomain.ResourcePack);

        var dir = ResourcePackSupport.DirOf(PackDomain.ResourcePack, instanceId);
        var pack = ResourcePackSupport.Resolve(PackDomain.ResourcePack, instanceId, context.Get("packName"));
        if (pack is null)
            return ResourcePackSupport.NoPack(PackDomain.ResourcePack, context.Get("packName"));

        var filter = context.Get("filter", "all").ToLowerInvariant();
        var sortBy = context.Get("sortBy", "name").ToLowerInvariant();
        var ascending = !string.Equals(context.Get("order", "asc"), "desc", StringComparison.OrdinalIgnoreCase);
        var path = Path.Combine(dir, pack);

        if (context.DryRun)
            return CapabilityResult.Planned("将列出 " + pack + " 里的文件（" + filter + "）");

        try
        {
            var files = ResourcePackSupport.ZipEntries(path, 5000);
            var matched = files.Where(name => filter switch
            {
                "textures" => name.EndsWith(".png", StringComparison.OrdinalIgnoreCase),
                "models" => name.Contains("/models/", StringComparison.OrdinalIgnoreCase),
                "properties" => name.EndsWith(".properties", StringComparison.OrdinalIgnoreCase)
                                || name.EndsWith(".mcmeta", StringComparison.OrdinalIgnoreCase),
                "jar" => name.EndsWith(".class", StringComparison.OrdinalIgnoreCase)
                         || name.EndsWith(".json", StringComparison.OrdinalIgnoreCase),
                _ => true,
            });

            var ordered = ascending
                ? matched.OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
                : matched.OrderByDescending(name => name, StringComparer.OrdinalIgnoreCase);

            var rows = ordered
                .Select(name => (IReadOnlyList<string>)new[] { name, Path.GetExtension(name) })
                .Take(500)
                .ToList();

            var body = LogTarget.Table("txt", "包内文件 " + pack,
                new[] { "路径", "类型" }, rows);

            return CapabilityResult.Success("共 " + files.Count.ToString(CultureInfo.InvariantCulture)
                + " 个文件，命中 " + rows.Count.ToString(CultureInfo.InvariantCulture)
                + " 个" + Environment.NewLine + body);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return CapabilityResult.Fail("RESPACK_LIST_FILES_FAILED", "列出文件失败：" + ex.Message);
        }
    }

    private static CapabilityResult ExtractPack(CapabilityContext context)
    {
        var instanceId = ResourcePackSupport.ResolveInstanceId(context);
        if (instanceId.Length == 0)
            return ResourcePackSupport.NoInstance(PackDomain.ResourcePack);

        var dir = ResourcePackSupport.DirOf(PackDomain.ResourcePack, instanceId);
        var pack = ResourcePackSupport.Resolve(PackDomain.ResourcePack, instanceId, context.Get("packName"));
        if (pack is null)
            return ResourcePackSupport.NoPack(PackDomain.ResourcePack, context.Get("packName"));

        var targetRaw = context.Get("targetPath").Trim();
        if (targetRaw.Length == 0)
            return CapabilityResult.Fail("RESPACK_NO_TARGET", "缺少 targetPath：解包目标目录");
        if (FileSupport.HasTraversal(targetRaw))
            return CapabilityResult.Fail("RESPACK_BAD_PATH", "目标路径包含 .. 片段，已拒绝");

        var source = Path.Combine(dir, pack);
        var target = FileSupport.Resolve(targetRaw);

        if (context.DryRun)
            return CapabilityResult.Planned("将把 " + pack + " 解包到 " + target);

        try
        {
            Directory.CreateDirectory(target);

            if (Directory.Exists(source))
            {
                foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
                {
                    var dest = Path.Combine(target, Path.GetRelativePath(source, file));
                    Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                    File.Copy(file, dest, overwrite: true);
                }

                return CapabilityResult.Success("已把目录内容复制到 " + target, new[] { target });
            }

            using var archive = ZipFile.OpenRead(source);
            var count = 0;
            foreach (var entry in archive.Entries)
            {
                context.Cancellation.ThrowIfCancellationRequested();
                if (entry.FullName.EndsWith('/') || entry.FullName.EndsWith('\\'))
                    continue;
                if (FileSupport.HasTraversal(entry.FullName))
                    return CapabilityResult.Fail("RESPACK_BAD_ARCHIVE", "包含越界条目：" + entry.FullName);

                var dest = Path.Combine(target, entry.FullName.Replace('/', Path.DirectorySeparatorChar));
                if (!FileSupport.IsInside(target, dest))
                    return CapabilityResult.Fail("RESPACK_BAD_ARCHIVE", "包含越界条目：" + entry.FullName);

                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                entry.ExtractToFile(dest, overwrite: true);
                count++;
            }

            return CapabilityResult.Success("已解包 " + count.ToString(CultureInfo.InvariantCulture)
                + " 个文件到 " + target, new[] { target });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return CapabilityResult.Fail("RESPACK_EXTRACT_FAILED", "解包失败：" + ex.Message);
        }
    }

    private static CapabilityResult UpdateMeta(CapabilityContext context)
    {
        var instanceId = ResourcePackSupport.ResolveInstanceId(context);
        if (instanceId.Length == 0)
            return ResourcePackSupport.NoInstance(PackDomain.ResourcePack);

        var dir = ResourcePackSupport.DirOf(PackDomain.ResourcePack, instanceId);
        var pack = ResourcePackSupport.Resolve(PackDomain.ResourcePack, instanceId, context.Get("packName"));
        if (pack is null)
            return ResourcePackSupport.NoPack(PackDomain.ResourcePack, context.Get("packName"));

        var raw = context.Get("newMeta").Trim();
        if (raw.Length == 0)
            return CapabilityResult.Fail("RESPACK_NO_META", "缺少 newMeta：新的 pack.mcmeta 内容");

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(raw);
        }
        catch (JsonException ex)
        {
            return CapabilityResult.Fail("RESPACK_BAD_JSON", "newMeta 不是合法 JSON：" + ex.Message);
        }

        using (document)
        {
            var target = Path.Combine(dir, pack);
            if (!Directory.Exists(target))
                return CapabilityResult.Fail("RESPACK_NOT_DIR", "只有目录形式资源包可以更新元数据");

            var manifestPath = Path.Combine(target, "pack.mcmeta");
            if (context.DryRun)
                return CapabilityResult.Planned("将把元数据写入 " + manifestPath);

            try
            {
                File.WriteAllText(manifestPath,
                    JsonSerializer.Serialize(document.RootElement,
                        new JsonSerializerOptions { WriteIndented = true }),
                    new UTF8Encoding(false));

                return CapabilityResult.Success("已更新元数据：" + manifestPath, new[] { manifestPath });
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return CapabilityResult.Fail("RESPACK_META_FAILED", "写元数据失败：" + ex.Message);
            }
        }
    }

    private static CapabilityResult SearchPacks(CapabilityContext context)
    {
        var instanceId = ResourcePackSupport.ResolveInstanceId(context);
        if (instanceId.Length == 0)
            return ResourcePackSupport.NoInstance(PackDomain.ResourcePack);

        var keyword = context.Get("keyword").Trim();
        if (keyword.Length == 0)
            return CapabilityResult.Fail("RESPACK_NO_KEYWORD", "缺少 keyword：搜索关键字");

        var field = context.Get("field", "all").ToLowerInvariant();

        if (context.DryRun)
            return CapabilityResult.Planned("将在资源包里搜「" + keyword + "」");

        var entries = ResourcePackSupport.Entries(PackDomain.ResourcePack, instanceId, true, 1);
        var dir = ResourcePackSupport.DirOf(PackDomain.ResourcePack, instanceId);

        var rows = new List<IReadOnlyList<string>>();
        foreach (var entry in entries)
        {
            context.Cancellation.ThrowIfCancellationRequested();
            var path = Path.Combine(dir, entry.FileName);
            var meta = ResourcePackSupport.ReadMeta(PackDomain.ResourcePack, path, entry.IsDirectory);

            var hit = field switch
            {
                "description" => meta.Description.Contains(keyword, StringComparison.OrdinalIgnoreCase),
                "author" => meta.Description.Contains(keyword, StringComparison.OrdinalIgnoreCase),
                _ => entry.BaseName.Contains(keyword, StringComparison.OrdinalIgnoreCase)
                     || meta.Description.Contains(keyword, StringComparison.OrdinalIgnoreCase),
            };

            if (!hit)
                continue;

            rows.Add(new[]
            {
                entry.BaseName,
                entry.Enabled ? "启用" : "停用",
                ResourcePackSupport.SizeText(entry.SizeBytes),
                LogSupport.Clip(meta.Description, 80),
            });
        }

        var body = LogTarget.Table("txt", "资源包检索 " + keyword,
            new[] { "包", "状态", "体积", "描述" }, rows);

        return rows.Count == 0
            ? CapabilityResult.Success("没有资源包命中「" + keyword + "」")
            : CapabilityResult.Success("命中 " + rows.Count.ToString(CultureInfo.InvariantCulture)
                + " 个" + Environment.NewLine + body);
    }

    private static CapabilityResult SortPacks(CapabilityContext context)
    {
        var instanceId = ResourcePackSupport.ResolveInstanceId(context);
        if (instanceId.Length == 0)
            return ResourcePackSupport.NoInstance(PackDomain.ResourcePack);

        var by = context.Get("by", "name").ToLowerInvariant();
        var ascending = !string.Equals(context.Get("direction", "asc"), "desc", StringComparison.OrdinalIgnoreCase);

        if (context.DryRun)
            return CapabilityResult.Planned("将按 " + by + " 排序资源包");

        var entries = ResourcePackSupport.Entries(PackDomain.ResourcePack, instanceId, true, 1);
        var dir = ResourcePackSupport.DirOf(PackDomain.ResourcePack, instanceId);

        var ordered = by switch
        {
            "size" => ascending
                ? entries.OrderBy(entry => entry.SizeBytes)
                : entries.OrderByDescending(entry => entry.SizeBytes),
            "updated" => ascending
                ? entries.OrderBy(entry => entry.ModifiedAt)
                : entries.OrderByDescending(entry => entry.ModifiedAt),
            _ => ascending
                ? entries.OrderBy(entry => entry.BaseName, StringComparer.OrdinalIgnoreCase)
                : entries.OrderByDescending(entry => entry.BaseName, StringComparer.OrdinalIgnoreCase),
        };

        var rows = ordered
            .Select(entry => (IReadOnlyList<string>)new[]
            {
                entry.BaseName,
                entry.Enabled ? "启用" : "停用",
                ResourcePackSupport.SizeText(entry.SizeBytes),
                entry.ModifiedAt.LocalDateTime.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture),
                ResourcePackSupport.ReadMeta(PackDomain.ResourcePack,
                    Path.Combine(dir, entry.FileName), entry.IsDirectory).PackFormat
                    .ToString(CultureInfo.InvariantCulture),
            })
            .ToList();

        var body = LogTarget.Table("txt", "资源包排序（" + by + " "
            + (ascending ? "升序" : "降序") + "）",
            new[] { "包", "状态", "体积", "修改时间", "格式" }, rows);

        return CapabilityResult.Success("共 " + rows.Count.ToString(CultureInfo.InvariantCulture)
            + " 个资源包" + Environment.NewLine + body);
    }
}