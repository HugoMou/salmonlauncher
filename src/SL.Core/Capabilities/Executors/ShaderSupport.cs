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
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using SL.Core.Capabilities;
using SL.Core.Instances;
using SL.Core.Logging;

namespace SL.Core.Capabilities.Executors;

/// <summary>光影包内部结构：shaders 目录、着色器文件数量与识别到的加载器类型。</summary>
/// <param name="HasShadersFolder">包内是否有 shaders/ 目录</param>
/// <param name="ShaderFileCount">识别到的着色器 / 参数文件数量</param>
/// <param name="Loader">按结构推断的加载器</param>
/// <param name="Notes">读取过程中的提示</param>
internal sealed record ShaderProfile(
    bool HasShadersFolder,
    int ShaderFileCount,
    string Loader,
    IReadOnlyList<string> Notes);

/// <summary>一个光影预设：名字、说明与建议参数。</summary>
/// <param name="Name">预设 id（low / medium / high / ultra 或自定义名）</param>
/// <param name="Summary">给人看的说明</param>
/// <param name="Settings">建议参数键值</param>
internal sealed record ShaderPreset(
    string Name,
    string Summary,
    IReadOnlyDictionary<string, string> Settings);

/// <summary>
/// 光影包专用工具：结构探测、预设目录、预设读写与 shader id 归并。
/// 通用包壳操作（枚举、启停、回收站、报表）复用 <see cref="ResourcePackSupport"/>。
/// </summary>
internal static class ShaderSupport
{
    /// <summary>视为着色器内容的扩展名。</summary>
    private static readonly string[] ShaderExtensions =
    {
        ".glsl", ".vsh", ".fsh", ".vert", ".frag",
        ".json", ".json5", ".toml",
    };

    /// <summary>内置预设目录（只读）。</summary>
    public static IReadOnlyDictionary<string, ShaderPreset> BuiltInPresets { get; } =
        new Dictionary<string, ShaderPreset>(StringComparer.OrdinalIgnoreCase)
        {
            ["low"] = new("low", "低画质·高帧率", new Dictionary<string, string>
            {
                ["renderDistance"] = "8",
                ["shadowDistance"] = "0",
                ["bloom"] = "false",
            }),
            ["medium"] = new("medium", "平衡", new Dictionary<string, string>
            {
                ["renderDistance"] = "12",
                ["shadowDistance"] = "32",
                ["bloom"] = "true",
            }),
            ["high"] = new("high", "高画质", new Dictionary<string, string>
            {
                ["renderDistance"] = "16",
                ["shadowDistance"] = "48",
                ["bloom"] = "true",
                ["volumetricLighting"] = "true",
            }),
            ["ultra"] = new("ultra", "极致画质", new Dictionary<string, string>
            {
                ["renderDistance"] = "24",
                ["shadowDistance"] = "64",
                ["bloom"] = "true",
                ["volumetricLighting"] = "true",
                ["ptgi"] = "true",
            }),
        };

    /// <summary>推断光影包使用的加载器类型：iris / optifine / fabric-optifine / unknown。</summary>
    public static string DetectLoader(string packPath)
    {
        if (string.IsNullOrWhiteSpace(packPath) || !Directory.Exists(packPath))
            return "unknown";

        try
        {
            var files = Directory.EnumerateFiles(packPath, "*", SearchOption.AllDirectories)
                .Select(f => f.Replace('\\', '/')).ToList();

            if (files.Any(f => f.Contains("/shaders/") && f.EndsWith(".json", StringComparison.OrdinalIgnoreCase)))
            {
                var jsonFiles = files.Where(f => f.EndsWith(".json", StringComparison.OrdinalIgnoreCase)).ToList();
                foreach (var jf in jsonFiles)
                {
                    try
                    {
                        var text = File.ReadAllText(Path.Combine(packPath, jf));
                        using var doc = System.Text.Json.JsonDocument.Parse(text);
                        if (doc.RootElement.TryGetProperty("irismeta", out _)
                            || doc.RootElement.TryGetProperty("iris", out _))
                            return "iris";
                        if (doc.RootElement.TryGetProperty("optifine", out _))
                            return "optifine";
                    }
                    catch { }
                }
            }

            if (files.Any(f => f.EndsWith(".properties", StringComparison.OrdinalIgnoreCase)
                && f.Contains("optifine", StringComparison.OrdinalIgnoreCase)))
                return "optifine";

            return "unknown";
        }
        catch
        {
            return "unknown";
        }
    }

    /// <summary>分析光影包结构，返回摘要。</summary>
    public static ShaderProfile Inspect(string packPath)
    {
        var notes = new List<string>();

        if (string.IsNullOrWhiteSpace(packPath) || !Directory.Exists(packPath))
        {
            notes.Add("路径为空或目录不存在");
            return new ShaderProfile(false, 0, "unknown", notes);
        }

        var files = Directory.EnumerateFiles(packPath, "*", SearchOption.AllDirectories).ToList();
        var hasShadersFolder = files.Any(f => f.Replace('\\', '/').Contains("/shaders/"));
        var shaderFiles = files.Where(f =>
        {
            var ext = Path.GetExtension(f).ToLowerInvariant();
            return ShaderExtensions.Contains(ext);
        }).Count();

        var loader = DetectLoader(packPath);

        if (!hasShadersFolder)
            notes.Add("未检测到 shaders/ 目录，可能是非标准光影包");
        if (shaderFiles == 0)
            notes.Add("未识别到任何着色器文件");
        else
            notes.Add($"识别到 {shaderFiles} 个着色器/参数文件");

        return new ShaderProfile(hasShadersFolder, shaderFiles, loader, notes);
    }

    /// <summary>从光影包提取可用的 shader id（目录名/文件名去扩展名）。</summary>
    public static IReadOnlyList<string> ExtractShaderIds(string packPath)
    {
        var ids = new List<string>();

        if (string.IsNullOrWhiteSpace(packPath) || !Directory.Exists(packPath))
            return ids;

        try
        {
            var dirs = Directory.EnumerateDirectories(packPath, "*", SearchOption.AllDirectories);
            foreach (var dir in dirs)
            {
                var name = Path.GetFileName(dir);
                if (!string.IsNullOrWhiteSpace(name) &&
                    name.All(c => char.IsLetterOrDigit(c) || c == '_' || c == '-'))
                    ids.Add(name);
            }
        }
        catch
        {
            // 忽略
        }

        return ids;
    }

    /// <summary>把多个光影包合并为一个，后者覆盖前者的同名文件。</summary>
    public static string MergePacks(string basePack, string overlayPack, string outputDir)
    {
        if (string.IsNullOrWhiteSpace(basePack) || !Directory.Exists(basePack))
            throw new DirectoryNotFoundException("基础光影包不存在：" + basePack);
        if (string.IsNullOrWhiteSpace(overlayPack) || !Directory.Exists(overlayPack))
            throw new DirectoryNotFoundException("覆盖光影包不存在：" + overlayPack);

        Directory.CreateDirectory(outputDir);

        // 先复制基础包
        foreach (var file in Directory.EnumerateFiles(basePack, "*", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(basePack, file);
            var dest = Path.Combine(outputDir, rel);
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            File.Copy(file, dest, true);
        }

        // 再覆盖
        foreach (var file in Directory.EnumerateFiles(overlayPack, "*", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(overlayPack, file);
            var dest = Path.Combine(outputDir, rel);
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            File.Copy(file, dest, true);
        }

        return outputDir;
    }

    /// <summary>按预设生成/更新 options.txt 与光影参数。</summary>
    public static string ApplyPreset(string packDir, string presetName, bool merge = true)
    {
        if (string.IsNullOrWhiteSpace(packDir) || !Directory.Exists(packDir))
            throw new DirectoryNotFoundException("光影包目录不存在：" + packDir);

        if (!BuiltInPresets.TryGetValue(presetName, out var preset))
            throw new ArgumentException("未知预设：" + presetName);

        var optionsPath = Path.Combine(packDir, "options.txt");
        var settings = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        if (merge && File.Exists(optionsPath))
        {
            foreach (var line in File.ReadAllLines(optionsPath))
            {
                var parts = line.Split(':', 2);
                if (parts.Length == 2)
                    settings[parts[0].Trim()] = parts[1].Trim();
            }
        }

        foreach (var kvp in preset.Settings)
            settings[kvp.Key] = kvp.Value;

        var lines = new List<string>();
        foreach (var kvp in settings)
            lines.Add(kvp.Key + ":" + kvp.Value);

        File.WriteAllLines(optionsPath, lines, new UTF8Encoding(false));

        // 同时写入 JSON 预设文件供 UI 回显
        var presetDir = Path.Combine(packDir, "shaders", "presets");
        Directory.CreateDirectory(presetDir);
        var path = Path.Combine(presetDir, presetName + ".json");
        var payload = new Dictionary<string, object>
        {
            ["name"] = presetName,
            ["summary"] = preset.Summary,
            ["merged"] = merge,
            ["appliedAt"] = DateTimeOffset.Now.ToString("O", CultureInfo.InvariantCulture),
            ["settings"] = settings,
        };

        File.WriteAllText(path,
            JsonSerializer.Serialize(payload, new JsonSerializerOptions { WriteIndented = true }),
            new UTF8Encoding(false));

        return path;
    }
}