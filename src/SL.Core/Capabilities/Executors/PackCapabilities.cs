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
using SL.Core.Instances;

namespace SL.Core.Capabilities.Executors;

/// <summary>
/// 整合包域执行器：查看、导入、导出、校验、修复、统计与清理。
/// 只读能力直接读压缩包；会落盘的能力都先做 Inpect 预检，dry-run 时只生成计划。
/// CurseForge 这类需要官方 API Key 才能下载的整合包统一返回 PACK_UNSUPPORTED，不抛异常。
/// </summary>
public sealed class PackCapabilities : IExecutor
{
    /// <inheritdoc />
    public string Group => "packs";

    /// <inheritdoc />
    public IEnumerable<CapabilityDescriptor> Describe()
    {
        yield return new CapabilityDescriptor(
            "pack.inspect",
            Group,
            "查看整合包清单",
            "读取压缩包里的清单（名称、版本、加载器、文件数），不写磁盘。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("zip", true, "整合包 zip / mrpack 路径"),
            });

        yield return new CapabilityDescriptor(
            "pack.import",
            Group,
            "导入整合包",
            "把整合包的文件放进实例；可用 instanceId 参数指定目标实例。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("zip", true, "整合包 zip / mrpack 路径"),
                CapabilityParam.Bool("createInstance", false, "目标实例不存在时新建"),
                CapabilityParam.Choice("overwrite", new[] { "skip", "replace" }, "skip", "同名文件的处理方式"),
            });

        yield return new CapabilityDescriptor(
            "pack.importLocal",
            Group,
            "本地文件导入",
            "导入本地 zip / mrpack 整合包，或把单个 .jar 模组放进实例。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("path", true, "本地文件路径"),
                CapabilityParam.Bool("createInstance", false, "整合包指向的实例不存在时新建"),
                CapabilityParam.Choice("overwrite", new[] { "skip", "replace" }, "skip", "同名文件的处理方式"),
            });

        yield return new CapabilityDescriptor(
            "pack.export",
            Group,
            "导出整合包",
            "把当前实例导出成整合包（mrpack 清单 + overrides），可直接分享或再次导入。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("instanceId", true, "实例 id"),
                CapabilityParam.Bool("includeMods", true, "包含模组"),
                CapabilityParam.Bool("includeConfig", true, "包含配置"),
                CapabilityParam.Bool("includeSaves", true, "包含存档"),
            });

        yield return new CapabilityDescriptor(
            "pack.verify",
            Group,
            "校验包完整性",
            "检查压缩包条目是否齐全、内容是否为空、清单声明的 SHA-1 是否一致。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("zip", true, "整合包 zip / mrpack 路径"),
            });

        yield return new CapabilityDescriptor(
            "pack.listMods",
            Group,
            "列出包内模组",
            "列出整合包 mods/ 下的模组；不给 zip 时列当前实例已装的模组。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("zip", false, "整合包路径，留空则看实例"),
            });

        yield return new CapabilityDescriptor(
            "pack.dryRunImport",
            Group,
            "导入预检",
            "只读清单算出导入计划：目标实例、需下载数、包内文件数、加载器是否对得上。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("zip", true, "整合包 zip / mrpack 路径"),
                CapabilityParam.Bool("createInstance", false, "目标实例不存在时算作可新建"),
                CapabilityParam.Choice("overwrite", new[] { "skip", "replace" }, "skip", "同名文件的处理方式"),
            });

        yield return new CapabilityDescriptor(
            "pack.detectFormat",
            Group,
            "识别包格式",
            "识别整合包格式：mrpack / curseforge / plain，并说明各自的取得方式。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("zip", true, "整合包 zip / mrpack 路径"),
            });

        yield return new CapabilityDescriptor(
            "pack.openFolder",
            Group,
            "打开所在目录",
            "在文件管理器中定位整合包、实例目录或导出目录。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("path", false, "文件或目录路径，留空则打开实例 / 导出目录"),
            });

        yield return new CapabilityDescriptor(
            "pack.deleteTemp",
            Group,
            "清理导入临时文件",
            "清理导入留下的暂存目录、解压残留与下载碎片。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Bool("includePartFiles", true, "同时清理 .part 下载碎片"),
                CapabilityParam.Bool("includeStaleExports", false, "同时清理 7 天前的导出包"),
            });

        yield return new CapabilityDescriptor(
            "pack.recent",
            Group,
            "最近导入记录",
            "列出最近导入过的整合包、目标实例与结果计数。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Integer("limit", "10", "最多显示多少条", 5, 10, 20),
            });

        yield return new CapabilityDescriptor(
            "pack.summary",
            Group,
            "包内容统计",
            "统计整合包里的模组、配置与存档数量。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("zip", true, "整合包 zip / mrpack 路径"),
            });

        yield return new CapabilityDescriptor(
            "pack.checkLoader",
            Group,
            "校验加载器匹配",
            "校验加载器与游戏版本是否匹配；给 zip 时一并比对整合包声明的加载器。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Choice("loader", new[] { "fabric", "forge", "neoforge", "quilt" }, "fabric", "要校验的加载器"),
                CapabilityParam.Text("zip", false, "整合包路径，留空则用实例或 gameVersion"),
            });

        yield return new CapabilityDescriptor(
            "pack.repair",
            Group,
            "修复缺失文件",
            "找出实例里缺失或损坏的整合包文件并重新获取。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("zip", true, "整合包 zip / mrpack 路径"),
                CapabilityParam.Bool("redownloadAll", false, "连内容不符的文件也重新下载"),
            });

        yield return new CapabilityDescriptor(
            "pack.extractOverrides",
            Group,
            "释放包内文件",
            "只把整合包自带的 config / saves 等文件放进实例，需要联网的模组另行处理。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("zip", true, "整合包 zip / mrpack 路径"),
                CapabilityParam.Bool("createInstance", true, "目标实例不存在时新建"),
            });

        yield return new CapabilityDescriptor(
            "pack.scanFolder",
            Group,
            "扫描整合包目录",
            "扫描一个目录里的 zip / mrpack，逐个识别格式与大小。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("dir", true, "要扫描的目录"),
                CapabilityParam.Choice("sort", new[] { "time", "name" }, "time", "排序方式"),
            });

        yield return new CapabilityDescriptor(
            "pack.listExports",
            Group,
            "列出导出包",
            "列出 exports 目录里导出过的整合包。",
            CapabilityRisk.Safe,
            Array.Empty<CapabilityParam>());
    }

    /// <inheritdoc />
    public async Task<CapabilityResult> ExecuteAsync(CapabilityContext context)
    {
        try
        {
            switch (context.CapabilityId.ToLowerInvariant())
            {
                case "pack.inspect":
                    return Inspect(context);
                case "pack.import":
                    return await RunImportAsync(context).ConfigureAwait(false);
                case "pack.importlocal":
                    return await ImportLocalAsync(context).ConfigureAwait(false);
                case "pack.export":
                    return await RunExportAsync(context).ConfigureAwait(false);
                case "pack.verify":
                    return Verify(context);
                case "pack.listmods":
                    return ListMods(context);
                case "pack.dryrunimport":
                    return DryRunImport(context);
                case "pack.detectformat":
                    return DetectFormat(context);
                case "pack.openfolder":
                    return OpenFolder(context);
                case "pack.deletetemp":
                    return DeleteTemp(context);
                case "pack.recent":
                    return RecentImports(context);
                case "pack.summary":
                    return Summary(context);
                case "pack.checkloader":
                    return CheckLoader(context);
                case "pack.repair":
                    return await RunRepairAsync(context).ConfigureAwait(false);
                case "pack.extractoverrides":
                    return ExtractOverrides(context);
                case "pack.scanfolder":
                    return ScanFolder(context);
                case "pack.listexports":
                    return ListExports();
                default:
                    return CapabilityResult.Fail("CAP_UNSUPPORTED", "未实现：" + context.CapabilityId);
            }
        }
        catch (OperationCanceledException)
        {
            return CapabilityResult.Fail("CAP_CANCELLED", "操作已取消");
        }
        catch (Exception ex)
        {
            return CapabilityResult.Fail("PACK_ERROR", "整合包操作失败：" + ex.Message);
        }
    }

    // ------------------------------------------------------------ 只读能力

    private static CapabilityResult Inspect(CapabilityContext context)
    {
        var zip = PathOf(context, "zip");
        if (zip.Length == 0)
            return CapabilityResult.Fail("PACK_NO_ZIP", "缺少整合包路径");
        if (!File.Exists(zip))
            return CapabilityResult.Fail("PACK_NO_ZIP", "整合包不存在：" + zip);

        if (InspectOrFail(zip, out var manifest) is { } failure)
            return failure;

        var text = PackInspector.Describe(manifest);
        return context.DryRun
            ? CapabilityResult.Planned("（演练）" + text)
            : CapabilityResult.Success(text);
    }

    private static CapabilityResult Verify(CapabilityContext context)
    {
        var zip = PathOf(context, "zip");
        if (zip.Length == 0)
            return CapabilityResult.Fail("PACK_NO_ZIP", "缺少整合包路径");
        if (!File.Exists(zip))
            return CapabilityResult.Fail("PACK_NO_ZIP", "整合包不存在：" + zip);

        PackVerifyReport report;
        try
        {
            report = PackInspector.Verify(zip);
        }
        catch (Exception ex)
        {
            return CapabilityResult.Fail("PACK_BAD_ZIP", "无法校验整合包：" + ex.Message);
        }

        var summary = "校验 " + report.Checked + " 个文件：包内 " + report.Local + " 个（"
                      + PackInspector.SizeText(report.LocalBytes) + "）、待下载 " + report.Remote + " 个";

        if (report.Problems.Count > 0)
        {
            return CapabilityResult.Fail("PACK_VERIFY_FAILED",
                summary + "；问题 " + report.Problems.Count + " 项："
                + string.Join("；", report.Problems.Take(5)));
        }

        return context.DryRun
            ? CapabilityResult.Planned("（演练）" + summary + "，未发现损坏")
            : CapabilityResult.Success(summary + "，未发现损坏");
    }

    private static CapabilityResult ListMods(CapabilityContext context)
    {
        var zip = PathOf(context, "zip");
        if (zip.Length > 0)
        {
            if (!File.Exists(zip))
                return CapabilityResult.Fail("PACK_NO_ZIP", "整合包不存在：" + zip);
            if (InspectOrFail(zip, out var manifest) is { } failure)
                return failure;

            var names = manifest.Files
                .Where(f => f.Path.StartsWith("mods/", StringComparison.OrdinalIgnoreCase))
                .Select(f => Path.GetFileName(f.Path))
                .Where(n => n.Length > 0)
                .ToList();

            if (names.Count == 0)
                return CapabilityResult.Success("包内没有 mods/ 下的模组");

            var text = "包内模组 " + names.Count + " 个：\n" + string.Join("\n", names.Take(50));
            if (names.Count > 50)
                text += "\n… 其余 " + (names.Count - 50) + " 个未列出";

            return CapabilityResult.Success(text);
        }

        var instanceId = context.Get("instanceId").Trim();
        if (instanceId.Length == 0)
            instanceId = PackInspector.LatestInstanceId();
        if (instanceId.Length == 0)
            return CapabilityResult.Fail("PACK_NO_INSTANCE", "没有整合包路径，也没有可用实例");
        if (!Directory.Exists(InstanceRegistry.InstanceDirOf(instanceId)))
            return CapabilityResult.Fail("PACK_NO_INSTANCE", "实例不存在：" + instanceId);

        var installed = InstanceRegistry.ListMods(instanceId);
        if (installed.Count == 0)
            return CapabilityResult.Success("实例 " + instanceId + " 的 mods 目录是空的");

        var lines = installed
            .Take(50)
            .Select(m => m.BaseName + (m.Enabled ? "" : "（已停用）"))
            .ToList();

        var message = "实例 " + instanceId + " 有 " + installed.Count + " 个模组：\n" + string.Join("\n", lines);
        if (installed.Count > 50)
            message += "\n… 其余 " + (installed.Count - 50) + " 个未列出";

        return CapabilityResult.Success(message);
    }

    private static CapabilityResult DryRunImport(CapabilityContext context)
    {
        var zip = PathOf(context, "zip");
        if (zip.Length == 0)
            return CapabilityResult.Fail("PACK_NO_ZIP", "缺少整合包路径");
        if (!File.Exists(zip))
            return CapabilityResult.Fail("PACK_NO_ZIP", "整合包不存在：" + zip);
        if (InspectOrFail(zip, out var manifest) is { } failure)
            return failure;

        if (manifest.Format == ModpackFormat.CurseForge)
            return CurseForgeUnsupported();

        var target = TargetInstanceId(context, manifest);
        var createInstance = context.GetBool("createInstance", false);
        var instanceDir = InstanceRegistry.InstanceDirOf(target);
        if (!Directory.Exists(instanceDir) && !createInstance)
        {
            return CapabilityResult.Fail("PACK_NO_INSTANCE",
                "实例 " + target + " 不存在；勾选 createInstance 可新建。");
        }

        var counts = PackInspector.Summarize(manifest);
        var pending = manifest.Files.Count(f => f.Url is { Length: > 0 });
        var shipped = manifest.Files.Count(f => f.FromZip is { Length: > 0 });

        var message = "预检通过：「" + manifest.Name + "」→ 实例 " + target
                      + "（模组 " + counts.Mods + " · 配置 " + counts.Configs + " · 存档 " + counts.Saves
                      + "；需下载 " + pending + " · 包内文件 " + shipped + "）";

        if (manifest.Notes.Count > 0)
            message += "。提示：" + string.Join("；", manifest.Notes);

        return CapabilityResult.Planned(message);
    }

    private static CapabilityResult DetectFormat(CapabilityContext context)
    {
        var zip = PathOf(context, "zip");
        if (zip.Length == 0)
            return CapabilityResult.Fail("PACK_NO_ZIP", "缺少整合包路径");
        if (!File.Exists(zip))
            return CapabilityResult.Fail("PACK_NO_ZIP", "整合包不存在：" + zip);
        if (InspectOrFail(zip, out var manifest) is { } failure)
            return failure;

        var id = PackInspector.FormatId(manifest.Format);
        var hint = manifest.Format switch
        {
            ModpackFormat.Mrpack => "清单 modrinth.index.json，带直连下载地址，可完整安装",
            ModpackFormat.CurseForge => "清单 manifest.json，只有 projectID/fileID，下载需要 CurseForge 官方 API Key",
            _ => "没有清单文件，按 mods/ 目录与散装 jar 直装",
        };

        return CapabilityResult.Success("格式 " + id + "：" + hint);
    }

    private static CapabilityResult Summary(CapabilityContext context)
    {
        var zip = PathOf(context, "zip");
        if (zip.Length == 0)
            return CapabilityResult.Fail("PACK_NO_ZIP", "缺少整合包路径");
        if (!File.Exists(zip))
            return CapabilityResult.Fail("PACK_NO_ZIP", "整合包不存在：" + zip);
        if (InspectOrFail(zip, out var manifest) is { } failure)
            return failure;

        var counts = PackInspector.Summarize(manifest);
        var message = "「" + manifest.Name + "」共 " + counts.Total + " 个文件：模组 " + counts.Mods
                      + " · 配置 " + counts.Configs + " · 存档 " + counts.Saves
                      + " · 资源包 " + counts.ResourcePacks + " · 光影 " + counts.ShaderPacks
                      + " · 其他 " + counts.Others
                      + "；已知大小 " + PackInspector.SizeText(counts.KnownBytes);

        return CapabilityResult.Success(message);
    }

    private static CapabilityResult CheckLoader(CapabilityContext context)
    {
        var loader = context.Get("loader", "fabric");
        var zip = PathOf(context, "zip");
        var gameVersion = context.Get("gameVersion").Trim();
        var packLoader = "";
        var loaderVersion = "";

        if (zip.Length > 0)
        {
            if (!File.Exists(zip))
                return CapabilityResult.Fail("PACK_NO_ZIP", "整合包不存在：" + zip);
            if (InspectOrFail(zip, out var manifest) is { } failure)
                return failure;

            if (gameVersion.Length == 0)
                gameVersion = manifest.GameVersion;
            packLoader = manifest.Loader;
            loaderVersion = manifest.LoaderVersion;
        }
        else
        {
            var instanceId = context.Get("instanceId").Trim();
            if (instanceId.Length == 0)
                instanceId = PackInspector.LatestInstanceId();

            if (instanceId.Length > 0)
            {
                var (version, instanceLoader) = PackInspector.SplitInstanceId(instanceId);
                if (gameVersion.Length == 0)
                    gameVersion = version;
                packLoader = instanceLoader;
            }
        }

        if (gameVersion.Length == 0)
            return CapabilityResult.Fail("PACK_NO_VERSION", "缺少游戏版本：请给出 zip、instanceId 或 gameVersion");

        var verdict = PackInspector.CheckLoader(loader, packLoader, loaderVersion, gameVersion);
        return verdict.Ok
            ? CapabilityResult.Success(verdict.Message)
            : CapabilityResult.Fail("PACK_LOADER_MISMATCH", verdict.Message);
    }

    private static CapabilityResult OpenFolder(CapabilityContext context)
    {
        var path = PathOf(context, "path");
        if (path.Length == 0)
            path = PathOf(context, "zip");

        string? target = null;

        if (path.Length > 0)
        {
            if (File.Exists(path))
                target = Path.GetDirectoryName(Path.GetFullPath(path));
            else if (Directory.Exists(path))
                target = Path.GetFullPath(path);
            else
                return CapabilityResult.Fail("PACK_NOT_FOUND", "路径不存在：" + path);
        }
        else
        {
            var instanceId = context.Get("instanceId").Trim();
            if (instanceId.Length == 0)
                instanceId = PackInspector.LatestInstanceId();

            if (instanceId.Length > 0)
            {
                var dir = InstanceRegistry.InstanceDirOf(instanceId);
                if (Directory.Exists(dir))
                    target = dir;
            }

            if (target is null)
            {
                var exports = PackExporter.ExportDir();
                if (Directory.Exists(exports))
                    target = exports;
            }
        }

        if (target is null)
            return CapabilityResult.Fail("PACK_NOT_FOUND", "没有可打开的目录");

        if (context.DryRun)
            return CapabilityResult.Planned("将打开目录 " + target);

        try
        {
            System.Diagnostics.Process.Start(
                new System.Diagnostics.ProcessStartInfo("explorer.exe", "\"" + target + "\"")
                {
                    UseShellExecute = true,
                });

            return CapabilityResult.Success("已在文件管理器中打开 " + target);
        }
        catch (Exception ex)
        {
            return CapabilityResult.Fail("PACK_OPEN_FAILED", "文件管理器未能启动（" + ex.Message + "），目录：" + target);
        }
    }

    private static CapabilityResult DeleteTemp(CapabilityContext context)
    {
        var includePartFiles = context.GetBool("includePartFiles", true);
        var includeStaleExports = context.GetBool("includeStaleExports", false);

        var targets = PackInspector.TempArtifacts(includePartFiles, includeStaleExports);
        if (targets.Count == 0)
            return CapabilityResult.Success("没有需要清理的整合包临时文件");

        var bytes = PackInspector.Measure(targets);

        if (context.DryRun)
        {
            return CapabilityResult.Planned("将清理 " + targets.Count + " 项临时文件（约 "
                                            + PackInspector.SizeText(bytes) + "）");
        }

        var removed = 0;
        var failures = new List<string>();

        foreach (var path in targets)
        {
            try
            {
                if (Directory.Exists(path))
                    Directory.Delete(path, recursive: true);
                else if (File.Exists(path))
                    File.Delete(path);

                removed++;
            }
            catch (Exception ex)
            {
                failures.Add(Path.GetFileName(path) + "（" + ex.Message + "）");
            }
        }

        var message = "已清理 " + removed + " 项临时文件（约 " + PackInspector.SizeText(bytes) + "）";
        if (failures.Count > 0)
            message += "；" + failures.Count + " 项被占用未删除：" + string.Join("；", failures.Take(3));

        return CapabilityResult.Success(message);
    }

    private static CapabilityResult RecentImports(CapabilityContext context)
    {
        var limit = context.GetInt("limit", 10);
        if (limit <= 0)
            limit = 10;
        if (limit > 50)
            limit = 50;

        var entries = PackInspector.Recent();
        if (entries.Count == 0)
            return CapabilityResult.Success("还没有整合包导入记录");

        var lines = new List<string>();
        foreach (var entry in entries.Take(limit))
        {
            lines.Add(entry.At.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) + " · " + entry.Name + " → 实例 " + entry.InstanceId
                      + "（" + entry.Format + " · 解压 " + entry.Imported + " / 下载 " + entry.Downloaded
                      + " / 失败 " + entry.Failed + "）");
        }

        return CapabilityResult.Success("最近 " + lines.Count + " 条导入记录：\n" + string.Join("\n", lines));
    }

    private static CapabilityResult ScanFolder(CapabilityContext context)
    {
        var dir = PathOf(context, "dir");
        if (dir.Length == 0)
            dir = PathOf(context, "path");
        if (dir.Length == 0)
            return CapabilityResult.Fail("PACK_NO_DIR", "缺少目录路径");
        if (!Directory.Exists(dir))
            return CapabilityResult.Fail("PACK_NO_DIR", "目录不存在：" + dir);

        var files = new List<FileInfo>();
        var folder = new DirectoryInfo(dir);
        foreach (var pattern in new[] { "*.zip", "*.mrpack" })
        {
            try
            {
                files.AddRange(folder.EnumerateFiles(pattern, SearchOption.TopDirectoryOnly));
            }
            catch (DirectoryNotFoundException)
            {
                // 并发删除：忽略
            }
        }

        if (files.Count == 0)
            return CapabilityResult.Success("目录里没有 zip / mrpack 整合包：" + dir);

        var sortByTime = context.Get("sort", "time").Equals("time", StringComparison.OrdinalIgnoreCase);
        var ordered = sortByTime
            ? files.OrderByDescending(f => f.LastWriteTime).ToList()
            : files.OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase).ToList();

        var lines = new List<string>();
        foreach (var file in ordered.Take(30))
        {
            var format = "无法识别";
            try
            {
                format = PackInspector.FormatId(PackInspector.Inspect(file.FullName).Format);
            }
            catch (Exception)
            {
                // 坏包也要列出来，只是标成无法识别
            }

            lines.Add(file.Name + "（" + format + " · " + PackInspector.SizeText(file.Length) + "）");
        }

        var message = "目录内找到 " + files.Count + " 个整合包：\n" + string.Join("\n", lines);
        if (files.Count > 30)
            message += "\n… 其余 " + (files.Count - 30) + " 个未列出";

        return CapabilityResult.Success(message);
    }

    private static CapabilityResult ListExports()
    {
        var dir = PackExporter.ExportDir();
        if (!Directory.Exists(dir))
            return CapabilityResult.Success("还没有导出过整合包（导出目录：" + dir + "）");

        var files = new DirectoryInfo(dir)
            .EnumerateFiles("*.zip", SearchOption.TopDirectoryOnly)
            .OrderByDescending(f => f.LastWriteTime)
            .ToList();

        if (files.Count == 0)
            return CapabilityResult.Success("导出目录还是空的：" + dir);

        var lines = files.Take(30)
            .Select(f => f.Name + "（" + PackInspector.SizeText(f.Length) + " · "
                          + f.LastWriteTime.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) + "）")
            .ToList();

        var message = "导出目录 " + dir + " 里有 " + files.Count + " 个整合包：\n" + string.Join("\n", lines);
        if (files.Count > 30)
            message += "\n… 其余 " + (files.Count - 30) + " 个未列出";

        return CapabilityResult.Success(message);
    }

    // ------------------------------------------------------------ 会落盘的能力

    private static Task<CapabilityResult> RunImportAsync(CapabilityContext context)
    {
        var zip = PathOf(context, "zip");
        if (zip.Length == 0)
            return Task.FromResult(CapabilityResult.Fail("PACK_NO_ZIP", "缺少整合包路径"));
        if (!File.Exists(zip))
            return Task.FromResult(CapabilityResult.Fail("PACK_NO_ZIP", "整合包不存在：" + zip));

        return ImportZipAsync(context, zip);
    }

    private static Task<CapabilityResult> ImportLocalAsync(CapabilityContext context)
    {
        var path = PathOf(context, "path");
        if (path.Length == 0)
            return Task.FromResult(CapabilityResult.Fail("PACK_NO_FILE", "缺少本地文件路径"));
        if (!File.Exists(path))
            return Task.FromResult(CapabilityResult.Fail("PACK_NO_FILE", "文件不存在：" + path));

        var extension = Path.GetExtension(path).ToLowerInvariant();
        if (extension is ".zip" or ".mrpack")
            return ImportZipAsync(context, path);

        if (extension == ".jar")
            return Task.FromResult(ImportJar(context, path));

        return Task.FromResult(CapabilityResult.Fail("PACK_BAD_FILE",
            "只支持 zip / mrpack 整合包或 .jar 模组，当前是「" + extension + "」"));
    }

    private static CapabilityResult ImportJar(CapabilityContext context, string path)
    {
        var instanceId = context.Get("instanceId").Trim();
        if (instanceId.Length == 0)
            instanceId = PackInspector.LatestInstanceId();
        if (instanceId.Length == 0)
            return CapabilityResult.Fail("PACK_NO_INSTANCE", "没有可用实例，请用 instanceId 指定一个");
        if (!Directory.Exists(InstanceRegistry.InstanceDirOf(instanceId)))
            return CapabilityResult.Fail("PACK_NO_INSTANCE", "实例不存在：" + instanceId);

        if (context.DryRun)
            return CapabilityResult.Planned("将把模组 " + Path.GetFileName(path) + " 放进实例 " + instanceId);

        var name = InstanceRegistry.ImportMod(instanceId, path);
        var target = Path.Combine(InstanceRegistry.ModsDirOf(instanceId), name);
        return CapabilityResult.Success("已把模组 " + name + " 放进实例 " + instanceId, new[] { target });
    }

    private static async Task<CapabilityResult> ImportZipAsync(CapabilityContext context, string zip)
    {
        if (InspectOrFail(zip, out var manifest) is { } failure)
            return failure;

        if (manifest.Format == ModpackFormat.CurseForge)
            return CurseForgeUnsupported();

        var createInstance = context.GetBool("createInstance", false);
        var target = TargetInstanceId(context, manifest);
        var instanceDir = InstanceRegistry.InstanceDirOf(target);

        if (!Directory.Exists(instanceDir) && !createInstance)
        {
            return CapabilityResult.Fail("PACK_NO_INSTANCE",
                "实例 " + target + " 不存在；勾选 createInstance 可新建，或用 instanceId 指定已有实例。");
        }

        var overwrite = context.Get("overwrite", "skip");

        if (context.DryRun)
        {
            var pending = manifest.Files.Count(f => f.Url is { Length: > 0 });
            var shipped = manifest.Files.Count(f => f.FromZip is { Length: > 0 });
            return CapabilityResult.Planned("将把「" + manifest.Name + "」导入实例 " + target
                                           + "：需下载 " + pending + " 个、包内文件 " + shipped
                                           + " 个，同名文件策略 " + overwrite);
        }

        var replaced = 0;
        if (overwrite.Equals("replace", StringComparison.OrdinalIgnoreCase))
        {
            foreach (var file in manifest.Files)
            {
                var destination = Path.Combine(instanceDir, file.Path.Replace('/', Path.DirectorySeparatorChar));
                if (!File.Exists(destination))
                    continue;

                try
                {
                    File.Delete(destination);
                    replaced++;
                }
                catch (IOException)
                {
                    // 文件被占用：留给后面的导入步骤覆盖
                }
            }
        }

        Directory.CreateDirectory(instanceDir);

        var result = await ModpackImporter
            .ImportAsync(zip, target, null, context.Cancellation)
            .ConfigureAwait(false);

        PackInspector.AppendRecent(new PackRecentEntry(
            zip,
            target,
            PackInspector.FormatId(manifest.Format),
            manifest.Name,
            manifest.GameVersion,
            DateTimeOffset.Now,
            result.Imported,
            result.Downloaded,
            result.Failed));

        var message = "已导入「" + manifest.Name + "」到实例 " + target
                      + "：解压 " + result.Imported + " 个、下载 " + result.Downloaded
                      + " 个、跳过 " + result.Skipped + " 个、失败 " + result.Failed + " 个";

        if (replaced > 0)
            message += "；按 replace 策略先删除 " + replaced + " 个同名文件";

        if (manifest.NeedsLoader)
        {
            message += "；整合包需要 " + manifest.Loader
                       + (manifest.LoaderVersion.Length > 0 ? " " + manifest.LoaderVersion : "")
                       + "，请确认实例已装好对应加载器";
        }

        if (result.Failed > 0)
            message += "。失败示例：" + string.Join("；", result.Failures.Take(3));

        return CapabilityResult.Success(message, new[] { instanceDir });
    }

    private static async Task<CapabilityResult> RunExportAsync(CapabilityContext context)
    {
        var instanceId = context.Get("instanceId").Trim();
        if (instanceId.Length == 0)
            return CapabilityResult.Fail("PACK_NO_INSTANCE", "缺少实例 id");

        var instanceDir = InstanceRegistry.InstanceDirOf(instanceId);
        if (!Directory.Exists(instanceDir))
            return CapabilityResult.Fail("PACK_NO_INSTANCE", "实例目录不存在：" + instanceDir);

        var includeMods = context.GetBool("includeMods", true);
        var includeConfig = context.GetBool("includeConfig", true);
        var includeSaves = context.GetBool("includeSaves", true);

        if (context.DryRun)
        {
            return CapabilityResult.Planned("将把实例 " + instanceId + " 导出为整合包（模组"
                                           + (includeMods ? "包含" : "不含") + "、配置"
                                           + (includeConfig ? "包含" : "不含") + "、存档"
                                           + (includeSaves ? "包含" : "不含") + "）");
        }

        var outcome = await PackExporter
            .ExportAsync(instanceId, includeMods, includeConfig, includeSaves, context.Cancellation)
            .ConfigureAwait(false);

        return outcome.ZipPath is null
            ? CapabilityResult.Fail("PACK_EXPORT_FAILED", outcome.Message)
            : CapabilityResult.Success(outcome.Message, new[] { outcome.ZipPath });
    }

    private static async Task<CapabilityResult> RunRepairAsync(CapabilityContext context)
    {
        var zip = PathOf(context, "zip");
        if (zip.Length == 0)
            return CapabilityResult.Fail("PACK_NO_ZIP", "缺少整合包路径");
        if (!File.Exists(zip))
            return CapabilityResult.Fail("PACK_NO_ZIP", "整合包不存在：" + zip);
        if (InspectOrFail(zip, out var manifest) is { } failure)
            return failure;

        if (manifest.Format == ModpackFormat.CurseForge)
            return CurseForgeUnsupported();

        var target = TargetInstanceId(context, manifest);
        var instanceDir = InstanceRegistry.InstanceDirOf(target);
        if (!Directory.Exists(instanceDir))
            return CapabilityResult.Fail("PACK_NO_INSTANCE", "实例 " + target + " 不存在");

        IReadOnlyList<PackDamagedFile> damaged;
        try
        {
            damaged = PackInspector.FindDamaged(zip, manifest, instanceDir);
        }
        catch (Exception ex)
        {
            return CapabilityResult.Fail("PACK_BAD_ZIP", "无法检查实例文件：" + ex.Message);
        }

        var redownloadAll = context.GetBool("redownloadAll", false);
        var plan = redownloadAll
            ? manifest.Files
                .Select(f => new PackDamagedFile(f.Path, "全部重新获取"))
                .ToList()
            : damaged.ToList();

        if (plan.Count == 0)
            return CapabilityResult.Success("实例 " + target + " 中该整合包的文件完整，无需修复");

        if (context.DryRun)
        {
            var preview = string.Join("；", plan.Take(5).Select(d => d.RelativePath + "（" + d.Reason + "）"));
            return CapabilityResult.Planned("将修复 " + plan.Count + " 个文件：" + preview
                                           + (plan.Count > 5 ? "…" : ""));
        }

        var removed = 0;
        foreach (var item in plan)
        {
            var destination = Path.Combine(instanceDir, item.RelativePath.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(destination))
                continue;

            try
            {
                File.Delete(destination);
                removed++;
            }
            catch (IOException)
            {
                // 占用中的文件删不掉，导入时会按 skip 跳过，最终计入失败
            }
        }

        var result = await ModpackImporter
            .ImportAsync(zip, target, null, context.Cancellation)
            .ConfigureAwait(false);

        PackInspector.AppendRecent(new PackRecentEntry(
            zip,
            target,
            PackInspector.FormatId(manifest.Format),
            manifest.Name + "（修复）",
            manifest.GameVersion,
            DateTimeOffset.Now,
            result.Imported,
            result.Downloaded,
            result.Failed));

        var message = "修复实例 " + target + "：删除 " + removed + " 个问题文件，重新解压 "
                      + result.Imported + " 个、下载 " + result.Downloaded + " 个、失败 "
                      + result.Failed + " 个";

        if (result.Failed > 0)
            message += "；失败示例：" + string.Join("；", result.Failures.Take(3));

        return CapabilityResult.Success(message, new[] { instanceDir });
    }

    private static CapabilityResult ExtractOverrides(CapabilityContext context)
    {
        var zip = PathOf(context, "zip");
        if (zip.Length == 0)
            return CapabilityResult.Fail("PACK_NO_ZIP", "缺少整合包路径");
        if (!File.Exists(zip))
            return CapabilityResult.Fail("PACK_NO_ZIP", "整合包不存在：" + zip);
        if (InspectOrFail(zip, out var manifest) is { } failure)
            return failure;

        var shipped = manifest.Files.Where(f => f.FromZip is { Length: > 0 }).ToList();
        if (shipped.Count == 0)
            return CapabilityResult.Success("包内没有自带文件（全是需要联网下载的模组）");

        var target = TargetInstanceId(context, manifest);
        var instanceDir = InstanceRegistry.InstanceDirOf(target);
        var createInstance = context.GetBool("createInstance", true);

        if (!Directory.Exists(instanceDir) && !createInstance)
            return CapabilityResult.Fail("PACK_NO_INSTANCE", "实例 " + target + " 不存在");

        if (context.DryRun)
        {
            return CapabilityResult.Planned("将把 " + shipped.Count + " 个包内文件放进实例 " + target
                                           + "（配置 " + PackInspector.Summarize(manifest).Configs + " 个）");
        }

        var extracted = 0;
        var failures = new List<string>();

        try
        {
            Directory.CreateDirectory(instanceDir);

            using var archive = ZipFile.OpenRead(zip);
            var entries = new Dictionary<string, ZipArchiveEntry>(StringComparer.OrdinalIgnoreCase);
            foreach (var entry in archive.Entries)
                entries[entry.FullName.Replace('\\', '/')] = entry;

            foreach (var file in shipped)
            {
                context.Cancellation.ThrowIfCancellationRequested();

                var entryName = file.FromZip!.Replace('\\', '/');
                if (!entries.TryGetValue(entryName, out var entry))
                {
                    failures.Add(file.Path + "（压缩包内缺少该条目）");
                    continue;
                }

                try
                {
                    var destination = Path.Combine(instanceDir, file.Path.Replace('/', Path.DirectorySeparatorChar));
                    var folder = Path.GetDirectoryName(destination);
                    if (!string.IsNullOrEmpty(folder))
                        Directory.CreateDirectory(folder);

                    entry.ExtractToFile(destination, overwrite: true);
                    extracted++;
                }
                catch (Exception ex)
                {
                    failures.Add(file.Path + "（" + ex.Message + "）");
                }
            }
        }
        catch (Exception ex)
        {
            return CapabilityResult.Fail("PACK_BAD_ZIP", "解压包内文件失败：" + ex.Message);
        }

        var message = "已把 " + extracted + " 个包内文件放进实例 " + target;
        if (manifest.Format == ModpackFormat.CurseForge)
            message += "；模组本体需要 CurseForge API Key，请到「资源 → 模组仓库」按名称安装";
        if (failures.Count > 0)
            message += "；" + failures.Count + " 个失败：" + string.Join("；", failures.Take(3));

        var changed = extracted > 0 ? new[] { instanceDir } : null;
        return CapabilityResult.Success(message, changed);
    }

    // ------------------------------------------------------------ 公共工具

    private static string PathOf(CapabilityContext context, string name)
        => context.Get(name).Trim().Trim('"');

    /// <summary>目标实例：优先 instanceId 参数，其次按清单推导。</summary>
    private static string TargetInstanceId(CapabilityContext context, ModpackManifest manifest)
    {
        var explicitId = context.Get("instanceId").Trim();
        return explicitId.Length > 0 ? explicitId : PackInspector.SuggestInstanceId(manifest);
    }

    /// <summary>读取清单；失败时返回可直接抛给调用方的结果。</summary>
    private static CapabilityResult? InspectOrFail(string zip, out ModpackManifest manifest)
    {
        manifest = null!;
        try
        {
            manifest = PackInspector.Inspect(zip);
            return null;
        }
        catch (Exception ex)
        {
            return CapabilityResult.Fail("PACK_BAD_ZIP",
                "无法读取整合包 " + Path.GetFileName(zip) + "：" + ex.Message);
        }
    }

    /// <summary>CurseForge 包无法离线取得模组本体时的统一失败结果。</summary>
    private static CapabilityResult CurseForgeUnsupported()
    {
        return CapabilityResult.Fail("PACK_UNSUPPORTED",
            "CurseForge 整合包只带 projectID/fileID，下载模组需要官方 API Key，本启动器暂不内置；"
            + "可先执行 pack.extractOverrides 把 config、saves 等包内文件放进实例。");
    }
}
