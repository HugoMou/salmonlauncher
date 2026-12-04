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
using System.Text.Json;
using SL.Core.Instances;

namespace SL.Core.Capabilities.Executors;

/// <summary>一次导出的结果；<paramref name="ZipPath"/> 为 null 表示失败。</summary>
internal sealed record PackExportOutcome(string? ZipPath, string Message, int Mods, int Overrides);

/// <summary>
/// 把实例导出成整合包：写一份 mrpack 结构的 <c>modrinth.index.json</c>，
/// 再把 mods / config / saves 等放进 <c>overrides/</c>。
/// 这样导出物既能直接被其它启动器识别，也能被本启动器的 <see cref="ModpackImporter"/> 原样读回
/// （overrides 会作为包内文件落到实例里，不需要联网）。
/// </summary>
internal static class PackExporter
{
    /// <summary>导出目录：数据根下的 exports。</summary>
    public static string ExportDir() => Path.Combine(Boot.Runtime.Root, "exports");

    /// <summary>导出实例为整合包。</summary>
    public static async Task<PackExportOutcome> ExportAsync(
        string instanceId, bool includeMods, bool includeConfig, bool includeSaves, CancellationToken cancellation)
    {
        var instanceDir = InstanceRegistry.InstanceDirOf(instanceId);
        if (!Directory.Exists(instanceDir))
            return new PackExportOutcome(null, "实例目录不存在：" + instanceDir, 0, 0);

        var (gameVersion, loader) = PackInspector.SplitInstanceId(instanceId);
        var loaderVersion = ReadLoaderVersion(instanceDir, instanceId);

        var categories = new List<(string Dir, string Prefix)>();
        if (includeMods)
            categories.Add((Path.Combine(instanceDir, "mods"), "mods"));
        if (includeConfig)
        {
            categories.Add((Path.Combine(instanceDir, "config"), "config"));
            categories.Add((Path.Combine(instanceDir, "defaultconfigs"), "defaultconfigs"));
        }
        if (includeSaves)
            categories.Add((Path.Combine(instanceDir, "saves"), "saves"));

        categories.Add((Path.Combine(instanceDir, "resourcepacks"), "resourcepacks"));
        categories.Add((Path.Combine(instanceDir, "shaderpacks"), "shaderpacks"));

        var exportDir = ExportDir();
        var fileName = "modpack-" + PackInspector.SanitizeId(instanceId) + "-"
                       + DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + ".zip";
        var zipPath = Path.Combine(exportDir, fileName);

        var mods = 0;
        var overrides = 0;

        try
        {
            Directory.CreateDirectory(exportDir);

            using (var zip = new ZipArchive(File.Create(zipPath), ZipArchiveMode.Create))
            {
                var index = BuildIndex(instanceId, gameVersion, loader, loaderVersion);
                var indexEntry = zip.CreateEntry("modrinth.index.json", CompressionLevel.Optimal);
                await using (var stream = indexEntry.Open())
                {
                    var bytes = Encoding.UTF8.GetBytes(index);
                    await stream.WriteAsync(bytes, cancellation).ConfigureAwait(false);
                }

                foreach (var category in categories)
                {
                    if (!Directory.Exists(category.Dir))
                        continue;

                    foreach (var file in Directory.EnumerateFiles(category.Dir, "*", SearchOption.AllDirectories))
                    {
                        cancellation.ThrowIfCancellationRequested();

                        var relative = Path.GetRelativePath(category.Dir, file).Replace('\\', '/');
                        var entryName = "overrides/" + category.Prefix + "/" + relative;
                        zip.CreateEntryFromFile(file, entryName, CompressionLevel.Optimal);
                        overrides++;

                        if (category.Prefix == "mods" && file.EndsWith(".jar", StringComparison.OrdinalIgnoreCase))
                            mods++;
                    }
                }
            }
        }
        catch (OperationCanceledException)
        {
            TryDelete(zipPath);
            throw;
        }
        catch (Exception ex)
        {
            TryDelete(zipPath);
            return new PackExportOutcome(null, "导出整合包失败：" + ex.Message, 0, 0);
        }

        var message = "已导出整合包 " + fileName + "：模组 " + mods + " 个、包内文件 " + overrides
                      + " 个，位置 " + exportDir;
        return new PackExportOutcome(zipPath, message, mods, overrides);
    }

    /// <summary>构建 mrpack 清单：只声明依赖与元信息，文件全部走 overrides。</summary>
    private static string BuildIndex(string instanceId, string gameVersion, string loader, string loaderVersion)
    {
        var dependencies = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (gameVersion.Length > 0)
            dependencies["minecraft"] = gameVersion;
        if (loader.Length > 0 && loaderVersion.Length > 0)
            dependencies[LoaderKey(loader)] = loaderVersion;

        var payload = new Dictionary<string, object?>
        {
            ["formatVersion"] = 1,
            ["game"] = "minecraft",
            ["versionId"] = DateTime.Now.ToString("yyyy.MM.dd-HHmm", CultureInfo.InvariantCulture),
            ["name"] = instanceId,
            ["summary"] = "由 SalmonLauncher 从实例 " + instanceId + " 导出的整合包",
            ["files"] = Array.Empty<object>(),
            ["dependencies"] = dependencies,
        };

        return JsonSerializer.Serialize(payload, new JsonSerializerOptions { WriteIndented = true });
    }

    /// <summary>加载器在 mrpack 依赖表里的键名。</summary>
    private static string LoaderKey(string loader) => loader switch
    {
        "fabric" => "fabric-loader",
        "quilt" => "quilt-loader",
        "forge" => "forge",
        "neoforge" => "neoforge",
        _ => loader,
    };

    /// <summary>
    /// 从实例元数据里找加载器版本：先看显式字段，再从 libraries 的 Maven 坐标里取
    /// （例如 net.fabricmc:fabric-loader:0.16.9）。找不到返回空串。
    /// </summary>
    private static string ReadLoaderVersion(string instanceDir, string instanceId)
    {
        var candidates = new[]
        {
            Path.Combine(instanceDir, "meta", instanceId + ".json"),
            Path.Combine(instanceDir, "meta", "loader.json"),
            Path.Combine(instanceDir, "instance.json"),
        };

        foreach (var path in candidates)
        {
            if (!File.Exists(path))
                continue;

            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(path), new JsonDocumentOptions
                {
                    AllowTrailingCommas = true,
                    CommentHandling = JsonCommentHandling.Skip,
                });

                var root = doc.RootElement;
                if (root.ValueKind != JsonValueKind.Object)
                    continue;

                foreach (var key in new[] { "loaderVersion", "loader_version" })
                {
                    if (!root.TryGetProperty(key, out var node) || node.ValueKind != JsonValueKind.String)
                        continue;

                    var value = node.GetString();
                    if (!string.IsNullOrWhiteSpace(value))
                        return value!;
                }

                if (!root.TryGetProperty("libraries", out var libraries) || libraries.ValueKind != JsonValueKind.Array)
                    continue;

                foreach (var library in libraries.EnumerateArray())
                {
                    if (library.ValueKind != JsonValueKind.Object)
                        continue;

                    var coordinates = library.TryGetProperty("name", out var nameNode)
                                      && nameNode.ValueKind == JsonValueKind.String
                        ? nameNode.GetString() ?? ""
                        : "";

                    var version = LoaderVersionFromCoordinates(coordinates);
                    if (version.Length > 0)
                        return version;
                }
            }
            catch (JsonException)
            {
                // 元数据损坏：当作不知道版本处理
            }
            catch (IOException)
            {
                // 同上
            }
        }

        return "";
    }

    /// <summary>从 Maven 坐标里取加载器版本。</summary>
    private static string LoaderVersionFromCoordinates(string coordinates)
    {
        if (coordinates.Length == 0)
            return "";

        foreach (var marker in new[] { "fabric-loader", "quilt-loader", "neoforge", "forge" })
        {
            var index = coordinates.IndexOf(":" + marker + ":", StringComparison.OrdinalIgnoreCase);
            if (index < 0)
                continue;

            return coordinates[(index + marker.Length + 2)..];
        }

        return "";
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch (IOException)
        {
            // 删不掉就留着，不影响返回结果
        }
    }
}
