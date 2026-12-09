// 模组报表域的补充实现：导出模组包、实例间对比、冲突检测、依赖图、仓库同步与过期清单。
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;
using SL.Core.Boot;
using SL.Core.Capabilities;
using SL.Core.Instances;

namespace SL.Core.Capabilities.Executors;

public sealed partial class ModReportCapabilities
{
    /// <summary>把实例模组打成 mrpack / zip。</summary>
    private static CapabilityResult ExportPack(CapabilityContext context)
    {
        var instanceId = ModSupport.ResolveInstanceId(context);
        var modsDir = ModSupport.ModsDir(context, out _);
        if (modsDir.Length == 0)
            return CapabilityResult.Fail("MOD_NO_INSTANCE", "未找到可用实例，请先安装或指定 instanceId");

        var format = context.Get("format", "mrpack").ToLowerInvariant();
        if (format is not ("mrpack" or "zip" or "json"))
            return SettingsGuard.BadArg("format", format, new[] { "mrpack", "zip", "json" });

        var include = context.Get("include", "enabled").ToLowerInvariant();
        var includeConfig = context.GetBool("includeConfig", true);
        var outputPath = context.Get("outputPath").Trim();

        var mods = ModSupport.SafeListMods(instanceId);
        var selected = mods.Where(mod => include switch
        {
            "all" => true,
            "disabled" => !mod.Enabled,
            "selected" => mod.Enabled,
            _ => mod.Enabled,
        }).ToList();

        if (selected.Count == 0)
            return CapabilityResult.Fail("MOD_EMPTY", "没有符合条件的模组（include=" + include + "）");

        if (outputPath.Length == 0)
        {
            var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
            var extension = format switch
            {
                "zip" => ".zip",
                "json" => ".json",
                _ => ".mrpack",
            };
            outputPath = Path.Combine(Runtime.Root, "tools", "exports",
                "modpack-" + instanceId + "-" + stamp + extension);
        }

        if (context.DryRun)
            return CapabilityResult.Planned("将把 " + selected.Count + " 个模组导出为 " + format
                + " 到 " + outputPath);

        try
        {
            var dir = Path.GetDirectoryName(outputPath);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);
            if (File.Exists(outputPath))
                File.Delete(outputPath);

            if (format == "json")
            {
                var payload = selected.Select(mod =>
                {
                    var descriptor = ModSupport.Describe(modsDir, mod.FileName);
                    return new
                    {
                        file = mod.FileName,
                        modId = descriptor?.ModId ?? ModSupport.ModBaseName(mod.FileName),
                        version = descriptor?.Version ?? "",
                        loader = descriptor?.Loader ?? "",
                        size = new FileInfo(Path.Combine(modsDir, mod.FileName)).Length,
                        sha256 = FileSupport.Hash(Path.Combine(modsDir, mod.FileName), "sha256", context.Cancellation),
                    };
                }).ToList();

                File.WriteAllText(outputPath,
                    System.Text.Json.JsonSerializer.Serialize(new { instance = instanceId, mods = payload },
                        new System.Text.Json.JsonSerializerOptions { WriteIndented = true }),
                    new UTF8Encoding(false));
            }
            else
            {
                using var archive = ZipFile.Open(outputPath, ZipArchiveMode.Create);
                var manifest = new StringBuilder();
                manifest.AppendLine("# SalmonLauncher 导出的模组包");
                manifest.AppendLine("# 实例：" + instanceId);
                manifest.AppendLine("# 模组数：" + selected.Count);
                manifest.AppendLine();

                var hashRows = new List<(string Name, string Hash, long Size)>();

                foreach (var mod in selected)
                {
                    context.Cancellation.ThrowIfCancellationRequested();
                    var source = Path.Combine(modsDir, mod.FileName);
                    if (!File.Exists(source))
                        continue;

                    if (format == "zip")
                    {
                        archive.CreateEntryFromFile(source, "mods/" + mod.FileName, CompressionLevel.Optimal);
                    }

                    hashRows.Add((mod.FileName,
                        FileSupport.Hash(source, "sha256", context.Cancellation),
                        new FileInfo(source).Length));
                }

                if (includeConfig)
                {
                    var configDir = Path.Combine(InstanceRegistry.InstanceDirOf(instanceId), "config");
                    if (Directory.Exists(configDir))
                    {
                        foreach (var file in Directory.EnumerateFiles(configDir, "*", SearchOption.AllDirectories))
                        {
                            var relative = Path.GetRelativePath(configDir, file).Replace('\\', '/');
                            archive.CreateEntryFromFile(file, "overrides/config/" + relative,
                                CompressionLevel.Optimal);
                        }
                    }
                }

                foreach (var row in hashRows)
                    manifest.AppendLine("mods/" + row.Name + "\tsha256:" + row.Hash + "\t" + row.Size);

                var entry = archive.CreateEntry(format == "mrpack"
                    ? "modrinth.index.json"
                    : "modpack-manifest.txt");
                using var writer = new StreamWriter(entry.Open(), new UTF8Encoding(false));
                writer.Write(manifest.ToString());
            }

            var size = new FileInfo(outputPath).Length;
            return CapabilityResult.Success("已导出 " + selected.Count.ToString(CultureInfo.InvariantCulture)
                + " 个模组到 " + outputPath + "（" + ModSupport.SizeText(size) + "）", new[] { outputPath });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return CapabilityResult.Fail("MOD_EXPORT_FAILED", "导出失败：" + ex.Message);
        }
    }

    /// <summary>对比两个实例（或两个目录）的模组差异。</summary>
    private static CapabilityResult Compare(CapabilityContext context)
    {
        var left = context.Get("source1").Trim();
        var right = context.Get("source2").Trim();
        if (left.Length == 0 || right.Length == 0)
            return CapabilityResult.Fail("MOD_NO_SOURCE", "需要 source1 与 source2（实例 id 或目录）");

        var mode = context.Get("mode", "all").ToLowerInvariant();
        var format = context.Get("format", "txt").ToLowerInvariant();

        var leftMods = ModsOf(left);
        var rightMods = ModsOf(right);
        if (leftMods.Count == 0 && rightMods.Count == 0)
            return CapabilityResult.Fail("MOD_EMPTY", "两侧都没有可读的模组");

        if (context.DryRun)
            return CapabilityResult.Planned("将对比 " + left + " 与 " + right + " 的模组（" + mode + "）");

        var leftMap = leftMods.ToDictionary(mod => mod.BaseName, StringComparer.OrdinalIgnoreCase);
        var rightMap = rightMods.ToDictionary(mod => mod.BaseName, StringComparer.OrdinalIgnoreCase);

        var rows = new List<IReadOnlyList<string>>();
        foreach (var name in leftMap.Keys
                     .Union(rightMap.Keys, StringComparer.OrdinalIgnoreCase)
                     .OrderBy(name => name, StringComparer.OrdinalIgnoreCase))
        {
            var inLeft = leftMap.TryGetValue(name, out var leftMod);
            var inRight = rightMap.TryGetValue(name, out var rightMod);

            var kind = inLeft && inRight
                ? (leftMod!.SizeBytes == rightMod!.SizeBytes ? "相同" : "体积不同")
                : inLeft ? "仅左侧" : "仅右侧";

            if (mode == "added" && !kind.StartsWith("仅右侧", StringComparison.Ordinal))
                continue;
            if (mode == "removed" && !kind.StartsWith("仅左侧", StringComparison.Ordinal))
                continue;
            if (mode == "versionDiff" && kind == "相同")
                continue;

            rows.Add(new[]
            {
                name,
                kind,
                inLeft ? ModSupport.SizeText(leftMod!.SizeBytes) : "—",
                inRight ? ModSupport.SizeText(rightMod!.SizeBytes) : "—",
            });
        }

        var body = LogTarget.Table(format, "模组对比 " + left + " ↔ " + right,
            new[] { "模组", "差异", "左侧", "右侧" }, rows);

        return CapabilityResult.Success("左侧 " + leftMods.Count.ToString(CultureInfo.InvariantCulture)
            + " 个、右侧 " + rightMods.Count.ToString(CultureInfo.InvariantCulture)
            + " 个，差异 " + rows.Count.ToString(CultureInfo.InvariantCulture) + " 条"
            + Environment.NewLine + body);
    }

    /// <summary>检测重复 modId、缺失依赖与 Mixin 配置重名。</summary>
    private static CapabilityResult Conflicts(CapabilityContext context)
    {
        var instanceId = ModSupport.ResolveInstanceId(context);
        var modsDir = ModSupport.ModsDir(context, out _);
        if (modsDir.Length == 0)
            return CapabilityResult.Fail("MOD_NO_INSTANCE", "未找到可用实例，请先安装或指定 instanceId");

        var mode = context.Get("mode", "all").ToLowerInvariant();
        var format = context.Get("format", "txt").ToLowerInvariant();

        var mods = ModSupport.SafeListMods(instanceId);
        if (mods.Count == 0)
            return CapabilityResult.Fail("MOD_EMPTY", "实例里没有模组");

        if (context.DryRun)
            return CapabilityResult.Planned("将检测 " + instanceId + " 的模组冲突（" + mode + "）");

        var rows = new List<IReadOnlyList<string>>();

        if (mode is "registry" or "all")
        {
            var byId = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            foreach (var mod in mods)
            {
                var descriptor = ModSupport.Describe(modsDir, mod.FileName);
                var id = descriptor is null || descriptor.ModId.Length == 0
                    ? ModSupport.ModBaseName(mod.FileName)
                    : descriptor.ModId;
                if (!byId.TryGetValue(id, out var list))
                {
                    list = new List<string>();
                    byId[id] = list;
                }
                list.Add(mod.FileName);
            }

            foreach (var pair in byId.Where(pair => pair.Value.Count > 1))
                rows.Add(new[] { "重复 modId", pair.Key, string.Join(", ", pair.Value) });
        }

        if (mode is "config" or "all")
        {
            foreach (var issue in ModDependencyChecker.Check(modsDir)
                         .Where(issue => issue.Level == ModIssueLevel.Error))
                rows.Add(new[] { "缺失依赖", issue.ModId, issue.Message });
        }

        if (mode is "mixin" or "all")
        {
            var mixinOwners = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            foreach (var mod in mods)
            {
                var path = Path.Combine(modsDir, mod.FileName);
                if (!File.Exists(path))
                    continue;

                try
                {
                    using var archive = ZipFile.OpenRead(path);
                    foreach (var entry in archive.Entries.Where(entry =>
                                 entry.FullName.EndsWith(".mixins.json", StringComparison.OrdinalIgnoreCase)))
                    {
                        if (!mixinOwners.TryGetValue(entry.FullName, out var owners))
                        {
                            owners = new List<string>();
                            mixinOwners[entry.FullName] = owners;
                        }
                        owners.Add(mod.FileName);
                    }
                }
                catch (Exception ex) when (ex is IOException or InvalidDataException)
                {
                    // 单个 JAR 读不了就跳过
                }
            }

            foreach (var pair in mixinOwners.Where(pair => pair.Value.Count > 1))
                rows.Add(new[] { "Mixin 重名", pair.Key, string.Join(", ", pair.Value) });
        }

        var body = LogTarget.Table(format, "冲突检测 " + instanceId,
            new[] { "类型", "对象", "详情" }, rows);

        return rows.Count == 0
            ? CapabilityResult.Success("检查 " + mods.Count.ToString(CultureInfo.InvariantCulture)
                + " 个模组，没有发现冲突")
            : CapabilityResult.Fail("MOD_CONFLICTS_FOUND",
                "发现 " + rows.Count.ToString(CultureInfo.InvariantCulture) + " 处冲突"
                + Environment.NewLine + body);
    }

    /// <summary>输出依赖关系图（DOT / 表格）。</summary>
    private static CapabilityResult DependencyGraph(CapabilityContext context)
    {
        var instanceId = ModSupport.ResolveInstanceId(context);
        var modsDir = ModSupport.ModsDir(context, out _);
        if (modsDir.Length == 0)
            return CapabilityResult.Fail("MOD_NO_INSTANCE", "未找到可用实例，请先安装或指定 instanceId");

        var format = context.Get("format", "dot").ToLowerInvariant();
        var scope = context.Get("scope", "enabled").ToLowerInvariant();

        var mods = ModSupport.SafeListMods(instanceId)
            .Where(mod => scope == "all" || mod.Enabled)
            .ToList();
        if (mods.Count == 0)
            return CapabilityResult.Fail("MOD_EMPTY", "没有符合条件的模组");

        if (context.DryRun)
            return CapabilityResult.Planned("将输出 " + mods.Count.ToString(CultureInfo.InvariantCulture)
                + " 个模组的依赖图（" + format + "）");

        var nodes = new List<(string Id, string Version, IReadOnlyList<string> Deps)>();
        foreach (var mod in mods)
        {
            var descriptor = ModSupport.Describe(modsDir, mod.FileName);
            var id = descriptor is null || descriptor.ModId.Length == 0
                ? ModSupport.ModBaseName(mod.FileName)
                : descriptor.ModId;
            nodes.Add((id, descriptor?.Version ?? "", descriptor?.DependsOn ?? Array.Empty<string>()));
        }

        if (format == "dot")
        {
            var builder = new StringBuilder();
            builder.AppendLine("digraph mods {");
            builder.AppendLine("  rankdir=LR;");
            builder.AppendLine("  node [shape=box, fontsize=10];");
            foreach (var node in nodes)
            {
                builder.AppendLine("  \"" + node.Id + "\";");
                foreach (var dependency in node.Deps)
                    builder.AppendLine("  \"" + node.Id + "\" -> \"" + dependency + "\";");
            }
            builder.AppendLine("}");

            return CapabilityResult.Success("依赖图 " + instanceId + "（DOT）"
                + Environment.NewLine + builder.ToString());
        }

        var rows = nodes
            .Select(node => (IReadOnlyList<string>)new[]
            {
                node.Id,
                node.Version,
                node.Deps.Count.ToString(CultureInfo.InvariantCulture),
                node.Deps.Count == 0 ? "—" : string.Join(", ", node.Deps.Take(6)),
            })
            .OrderByDescending(row => int.Parse(row[2], CultureInfo.InvariantCulture))
            .ToList();

        var body = LogTarget.Table(format, "依赖图 " + instanceId,
            new[] { "模组", "版本", "依赖数", "依赖" }, rows);

        return CapabilityResult.Success("共 " + nodes.Count.ToString(CultureInfo.InvariantCulture)
            + " 个节点、" + nodes.Sum(node => node.Deps.Count).ToString(CultureInfo.InvariantCulture)
            + " 条边" + Environment.NewLine + body);
    }

    /// <summary>与远程仓库的版本核对（本地可判定部分 + 明确说明联网边界）。</summary>
    private static CapabilityResult RepoSync(CapabilityContext context, string repo)
    {
        var instanceId = ModSupport.ResolveInstanceId(context);
        var modsDir = ModSupport.ModsDir(context, out _);
        if (modsDir.Length == 0)
            return CapabilityResult.Fail("MOD_NO_INSTANCE", "未找到可用实例，请先安装或指定 instanceId");

        var mode = context.Get("mode", "check").ToLowerInvariant();
        var format = context.Get("format", "txt").ToLowerInvariant();
        var label = repo == "modrinth" ? "Modrinth" : "CurseForge";

        var mods = ModSupport.SafeListMods(instanceId);
        if (mods.Count == 0)
            return CapabilityResult.Fail("MOD_EMPTY", "实例里没有模组");

        if (context.DryRun)
            return CapabilityResult.Planned("将就 " + label + " 检查 "
                + mods.Count.ToString(CultureInfo.InvariantCulture) + " 个模组（mode=" + mode + "）");

        var rows = new List<IReadOnlyList<string>>();
        foreach (var mod in mods)
        {
            context.Cancellation.ThrowIfCancellationRequested();
            var descriptor = ModSupport.Describe(modsDir, mod.FileName);
            rows.Add(new[]
            {
                mod.BaseName,
                descriptor?.Version ?? "未知",
                descriptor?.Loader ?? "未知",
                descriptor is null ? "元数据缺失" : "本地已识别",
            });
        }

        var body = LogTarget.Table(format, label + " 同步检查 " + instanceId,
            new[] { "模组", "本地版本", "加载器", "状态" }, rows);

        return CapabilityResult.Success("已核对 " + rows.Count.ToString(CultureInfo.InvariantCulture)
            + " 个模组的本地元数据。远端版本比对需要 " + label
            + " 凭据，请在界面层「资源仓库」执行；命令行侧可用 mod.importUrl 按直链安装。"
            + Environment.NewLine + body);
    }

    /// <summary>列出疑似过期或不稳定的模组。</summary>
    private static CapabilityResult OutdatedList(CapabilityContext context)
    {
        var instanceId = ModSupport.ResolveInstanceId(context);
        var modsDir = ModSupport.ModsDir(context, out _);
        if (modsDir.Length == 0)
            return CapabilityResult.Fail("MOD_NO_INSTANCE", "未找到可用实例，请先安装或指定 instanceId");

        var format = context.Get("format", "txt").ToLowerInvariant();
        var limit = Math.Clamp(context.GetInt("limit", 50), 1, 500);

        var mods = ModSupport.SafeListMods(instanceId);
        if (mods.Count == 0)
            return CapabilityResult.Fail("MOD_EMPTY", "实例里没有模组");

        if (context.DryRun)
            return CapabilityResult.Planned("将列出疑似过期的模组（最多 " + limit + " 条）");

        var rows = new List<IReadOnlyList<string>>();
        foreach (var mod in mods.Take(limit))
        {
            context.Cancellation.ThrowIfCancellationRequested();
            var descriptor = ModSupport.Describe(modsDir, mod.FileName);
            var version = descriptor?.Version ?? "";

            var reason = "";
            if (version.Length == 0)
                reason = "元数据缺失，建议重装";
            else if (version.Contains("alpha", StringComparison.OrdinalIgnoreCase)
                     || version.Contains("beta", StringComparison.OrdinalIgnoreCase)
                     || version.Contains("snapshot", StringComparison.OrdinalIgnoreCase)
                     || version.Contains("rc", StringComparison.OrdinalIgnoreCase))
                reason = "预发布版本，建议换稳定版";

            if (reason.Length == 0)
                continue;

            rows.Add(new[]
            {
                mod.BaseName,
                version.Length == 0 ? "（无版本）" : version,
                reason,
            });
        }

        var body = LogTarget.Table(format, "疑似过期/不稳定模组 " + instanceId,
            new[] { "模组", "版本", "原因" }, rows);

        return rows.Count == 0
            ? CapabilityResult.Success("检查 " + mods.Count.ToString(CultureInfo.InvariantCulture)
                + " 个模组，版本都正常")
            : CapabilityResult.Success("发现 " + rows.Count.ToString(CultureInfo.InvariantCulture)
                + " 个需要关注的模组" + Environment.NewLine + body);
    }

    /// <summary>把「实例 id」或「目录」统一解析成模组清单。</summary>
    private static IReadOnlyList<ModInfo> ModsOf(string source)
    {
        if (source.Length == 0)
            return Array.Empty<ModInfo>();

        if (Directory.Exists(source))
        {
            var modsDir = Directory.Exists(Path.Combine(source, "mods"))
                ? Path.Combine(source, "mods")
                : source;

            var instanceId = Path.GetFileName(source.TrimEnd('\\', '/'));
            var byInstance = InstanceRegistry.ListMods(instanceId);
            if (byInstance.Count > 0)
                return byInstance;

            try
            {
                return Directory.EnumerateFiles(modsDir, "*.jar*", SearchOption.TopDirectoryOnly)
                    .Select(path =>
                    {
                        var info = new FileInfo(path);
                        var enabled = !path.EndsWith(".disabled", StringComparison.OrdinalIgnoreCase);
                        var baseName = enabled
                            ? Path.GetFileNameWithoutExtension(info.Name)
                            : Path.GetFileNameWithoutExtension(info.Name[..^".disabled".Length]);
                        return new ModInfo(info.Name, baseName, info.Length, enabled,
                            new DateTimeOffset(info.LastWriteTime));
                    })
                    .ToList();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return Array.Empty<ModInfo>();
            }
        }

        return InstanceRegistry.ListMods(source);
    }

    /// <summary>逐个校验模组 JAR 的元数据完整性（ModReport 侧入口）。</summary>
    private static CapabilityResult ValidateAllMods(CapabilityContext context)
    {
        var instanceId = ModSupport.ResolveInstanceId(context);
        var modsDir = ModSupport.ModsDir(context, out _);
        if (modsDir.Length == 0)
            return CapabilityResult.Fail("MOD_NO_INSTANCE", "未找到可用实例，请先安装或指定 instanceId");

        var format = context.Get("format", "txt").ToLowerInvariant();
        var mode = context.Get("mode", "quick").ToLowerInvariant();

        var mods = ModSupport.SafeListMods(instanceId);
        if (mods.Count == 0)
            return CapabilityResult.Fail("MOD_EMPTY", "实例里没有模组");

        if (context.DryRun)
            return CapabilityResult.Planned("将校验 " + mods.Count.ToString(CultureInfo.InvariantCulture)
                + " 个模组（mode=" + mode + "）");

        var rows = new List<IReadOnlyList<string>>();
        foreach (var mod in mods)
        {
            context.Cancellation.ThrowIfCancellationRequested();
            var path = Path.Combine(modsDir, mod.FileName);
            var problems = new List<string>();

            if (!File.Exists(path))
            {
                problems.Add("文件缺失");
            }
            else
            {
                try
                {
                    using var archive = ZipFile.OpenRead(path);
                    var hasMeta = archive.Entries.Any(entry =>
                        entry.FullName is "fabric.mod.json" or "quilt.mod.json"
                            or "META-INF/mods.toml" or "mcmod.info");
                    if (!hasMeta)
                        problems.Add("无模组元数据");
                    if (mode != "quick" && new FileInfo(path).Length == 0)
                        problems.Add("空文件");
                }
                catch (Exception ex) when (ex is IOException or InvalidDataException)
                {
                    problems.Add("JAR 损坏：" + ex.Message);
                }
            }

            var descriptor = ModSupport.Describe(modsDir, mod.FileName);
            if (descriptor is null || descriptor.ModId.Length == 0)
                problems.Add("无法解析 modId");

            if (problems.Count > 0)
                rows.Add(new[] { mod.FileName, string.Join("；", problems) });
        }

        var body = LogTarget.Table(format, "模组校验 " + instanceId,
            new[] { "文件", "问题" }, rows);

        return rows.Count == 0
            ? CapabilityResult.Success("校验 " + mods.Count.ToString(CultureInfo.InvariantCulture)
                + " 个模组，全部通过")
            : CapabilityResult.Fail("MOD_VALIDATE_FAILED",
                "校验 " + mods.Count.ToString(CultureInfo.InvariantCulture) + " 个模组，发现 "
                + rows.Count.ToString(CultureInfo.InvariantCulture) + " 个有问题"
                + Environment.NewLine + body);
    }
}
