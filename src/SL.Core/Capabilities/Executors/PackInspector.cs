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
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using SL.Core.Instances;
using SL.Core.Logging;

namespace SL.Core.Capabilities.Executors;

/// <summary>一次完整性校验的结果。</summary>
/// <param name="Checked">清单声明的文件总数</param>
/// <param name="Local">压缩包内自带、可离线校验的文件数</param>
/// <param name="Remote">需要联网下载、无法离线校验的文件数</param>
/// <param name="LocalBytes">可离线校验文件的总字节数</param>
/// <param name="Problems">发现的问题，空表示通过</param>
internal sealed record PackVerifyReport(
    int Checked,
    int Local,
    int Remote,
    long LocalBytes,
    IReadOnlyList<string> Problems)
{
    /// <summary>是否通过校验。</summary>
    public bool Ok => Problems.Count == 0;
}

/// <summary>整合包内容统计：模组、配置、存档、资源包与光影各有多少。</summary>
internal sealed record PackContentSummary(
    int Mods,
    int Configs,
    int Saves,
    int ResourcePacks,
    int ShaderPacks,
    int Others,
    long KnownBytes)
{
    /// <summary>清单内文件总数。</summary>
    public int Total => Mods + Configs + Saves + ResourcePacks + ShaderPacks + Others;
}

/// <summary>加载器与游戏版本的匹配结论。</summary>
internal sealed record PackLoaderVerdict(bool Ok, string Message);

/// <summary>一个在实例里缺失或与清单不符的文件。</summary>
internal sealed record PackDamagedFile(string RelativePath, string Reason);

/// <summary>一条最近导入记录。</summary>
internal sealed record PackRecentEntry(
    string Zip,
    string InstanceId,
    string Format,
    string Name,
    string GameVersion,
    DateTimeOffset At,
    int Imported,
    int Downloaded,
    int Failed);

/// <summary>
/// 整合包只读分析层：清单缓存、格式识别、完整性校验、内容统计、加载器规则，
/// 以及导入临时目录与最近导入记录。全部方法只读磁盘（记录写入除外），异常由调用方翻译成错误码。
/// </summary>
internal static class PackInspector
{
    private static readonly JsonSerializerOptions RecordJson = new() { WriteIndented = true };

    private static readonly Regex VersionRegex = new(@"^(\d+)\.(\d+)(?:\.(\d+))?", RegexOptions.Compiled);

    private static readonly object CacheLock = new();
    private static readonly Dictionary<string, ModpackManifest> Cache = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>最近导入记录最多保留多少条。</summary>
    private const int RecentLimit = 20;

    // ------------------------------------------------------------ 清单

    /// <summary>读取清单；同一路径、同一大小与修改时间只解析一次。</summary>
    public static ModpackManifest Inspect(string zipPath)
    {
        var full = Path.GetFullPath(zipPath);
        if (!File.Exists(full))
            throw new FileNotFoundException(full);

        var info = new FileInfo(full);
        var key = full + "|" + info.Length + "|" + info.LastWriteTimeUtc.Ticks;

        lock (CacheLock)
        {
            if (Cache.TryGetValue(key, out var hit))
                return hit;
        }

        var manifest = ModpackImporter.Inspect(full);

        lock (CacheLock)
        {
            if (Cache.Count >= 32)
                Cache.Clear();
            Cache[key] = manifest;
        }

        return manifest;
    }

    /// <summary>清单格式的稳定标识：mrpack / curseforge / plain。</summary>
    public static string FormatId(ModpackFormat format) => format switch
    {
        ModpackFormat.Mrpack => "mrpack",
        ModpackFormat.CurseForge => "curseforge",
        _ => "plain",
    };

    /// <summary>清单格式的中文名。</summary>
    public static string FormatName(ModpackFormat format) => format switch
    {
        ModpackFormat.Mrpack => "Modrinth 整合包（mrpack）",
        ModpackFormat.CurseForge => "CurseForge 导出包",
        _ => "普通压缩包",
    };

    /// <summary>一句话描述清单内容。</summary>
    public static string Describe(ModpackManifest manifest)
    {
        var parts = new List<string> { FormatName(manifest.Format) + "「" + manifest.Name + "」" };

        if (manifest.Version.Length > 0)
            parts.Add("版本 " + manifest.Version);

        parts.Add(manifest.GameVersion.Length > 0 ? "Minecraft " + manifest.GameVersion : "未声明游戏版本");
        parts.Add(manifest.Loader.Length > 0
            ? manifest.Loader + (manifest.LoaderVersion.Length > 0 ? " " + manifest.LoaderVersion : "")
            : "原版（无加载器）");
        parts.Add("文件 " + manifest.Files.Count + " 个（模组 " + manifest.ModCount + "）");

        var text = string.Join(" · ", parts);
        if (manifest.Notes.Count > 0)
            text += "\n提示：" + string.Join("；", manifest.Notes);

        return text;
    }

    /// <summary>按目录归类统计清单里的文件。</summary>
    public static PackContentSummary Summarize(ModpackManifest manifest)
    {
        var mods = 0;
        var configs = 0;
        var saves = 0;
        var resourcePacks = 0;
        var shaderPacks = 0;
        var others = 0;
        var bytes = 0L;

        foreach (var file in manifest.Files)
        {
            var relative = file.Path.Replace('\\', '/');
            var extension = Path.GetExtension(relative).ToLowerInvariant();

            if (IsUnder(relative, "mods/") && extension == ".jar")
                mods++;
            else if (IsUnder(relative, "config/") || IsUnder(relative, "defaultconfigs/"))
                configs++;
            else if (IsUnder(relative, "saves/"))
                saves++;
            else if (IsUnder(relative, "resourcepacks/"))
                resourcePacks++;
            else if (IsUnder(relative, "shaderpacks/"))
                shaderPacks++;
            else
                others++;

            if (file.Size > 0)
                bytes += file.Size;
        }

        return new PackContentSummary(mods, configs, saves, resourcePacks, shaderPacks, others, bytes);
    }

    // ------------------------------------------------------------ 校验

    /// <summary>校验压缩包完整性：条目在位、内容非空、清单声明的 SHA-1 一致。</summary>
    public static PackVerifyReport Verify(string zipPath)
    {
        var manifest = Inspect(zipPath);
        var problems = new List<string>();
        var local = 0;
        var remote = 0;
        var bytes = 0L;

        using var zip = ZipFile.OpenRead(zipPath);
        var entries = new Dictionary<string, ZipArchiveEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in zip.Entries)
            entries[Normalize(entry.FullName)] = entry;

        foreach (var file in manifest.Files)
        {
            if (file.FromZip is { Length: > 0 } entryName)
            {
                if (!entries.TryGetValue(Normalize(entryName), out var entry))
                {
                    problems.Add(file.Path + "：压缩包内缺少条目 " + entryName);
                    continue;
                }

                local++;
                bytes += entry.Length;

                if (entry.Length == 0)
                    problems.Add(file.Path + "：条目内容为空");

                if (string.IsNullOrWhiteSpace(file.Sha1))
                    continue;

                using var stream = entry.Open();
                var actual = Convert.ToHexString(SHA1.HashData(stream));
                if (!actual.Equals(file.Sha1, StringComparison.OrdinalIgnoreCase))
                    problems.Add(file.Path + "：SHA-1 与清单不符");
            }
            else if (file.Url is { Length: > 0 })
            {
                remote++;
                if (file.Size > 0)
                    bytes += file.Size;
            }
            else
            {
                problems.Add(file.Path + "：既没有下载地址，也不在压缩包内");
            }
        }

        return new PackVerifyReport(manifest.Files.Count, local, remote, bytes, problems);
    }

    /// <summary>找出实例里缺失或内容不符的文件（用于修复）。</summary>
    public static IReadOnlyList<PackDamagedFile> FindDamaged(string zipPath, ModpackManifest manifest, string instanceDir)
    {
        var damaged = new List<PackDamagedFile>();

        using var zip = ZipFile.OpenRead(zipPath);
        foreach (var file in manifest.Files)
        {
            var destination = Path.Combine(instanceDir, file.Path.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(destination))
            {
                damaged.Add(new PackDamagedFile(file.Path, "缺失"));
                continue;
            }

            var expected = file.Sha1;
            if (string.IsNullOrWhiteSpace(expected) && file.FromZip is { Length: > 0 } entryName)
                expected = Sha1OfEntry(zip, entryName);

            if (string.IsNullOrWhiteSpace(expected))
                continue;

            var actual = Sha1OfFile(destination);
            if (actual is null)
            {
                damaged.Add(new PackDamagedFile(file.Path, "无法读取"));
                continue;
            }

            if (!actual.Equals(expected, StringComparison.OrdinalIgnoreCase))
                damaged.Add(new PackDamagedFile(file.Path, "内容不符"));
        }

        return damaged;
    }

    // ------------------------------------------------------------ 加载器规则

    /// <summary>把清单里的加载器写法归一成 fabric / forge / neoforge / quilt。</summary>
    public static string NormalizeLoader(string raw)
    {
        var text = raw.Trim().ToLowerInvariant();
        return text switch
        {
            "fabric" or "fabric-loader" or "fabricloader" => "fabric",
            "quilt" or "quilt-loader" or "quiltloader" => "quilt",
            "forge" => "forge",
            "neoforge" => "neoforge",
            "vanilla" or "none" or "原版" or "" => "",
            _ => text,
        };
    }

    /// <summary>加载器的显示名。</summary>
    public static string DisplayLoader(string loader) => loader switch
    {
        "fabric" => "Fabric",
        "forge" => "Forge",
        "neoforge" => "NeoForge",
        "quilt" => "Quilt",
        "" => "原版",
        _ => loader,
    };

    /// <summary>校验加载器与游戏版本是否匹配；跨加载器直接判不匹配。</summary>
    public static PackLoaderVerdict CheckLoader(string loader, string packLoader, string loaderVersion, string gameVersion)
    {
        var want = NormalizeLoader(loader);
        if (want.Length == 0)
            return new PackLoaderVerdict(false, "未知加载器：" + loader);

        if (gameVersion.Trim().Length == 0)
            return new PackLoaderVerdict(false, "缺少游戏版本，无法校验加载器");

        var declared = NormalizeLoader(packLoader);
        if (declared.Length > 0 && !declared.Equals(want, StringComparison.Ordinal))
        {
            return new PackLoaderVerdict(false,
                "整合包声明的是 " + DisplayLoader(declared) + "，与要校验的 " + DisplayLoader(want)
                + " 不一致；跨加载器不能直接套用。");
        }

        var name = DisplayLoader(want) + (loaderVersion.Length > 0 ? " " + loaderVersion : "");
        var parsed = ParseVersion(gameVersion);

        if (parsed is null)
        {
            return new PackLoaderVerdict(true,
                "游戏版本 " + gameVersion + " 不是正式版号（快照或自定义版本），" + name
                + " 只能按常规支持范围提示，不做拦截。");
        }

        var current = parsed.Value;
        var floor = MinVersion(want);
        if (floor is { } minimum && current.CompareTo(minimum) < 0)
        {
            return new PackLoaderVerdict(false,
                DisplayLoader(want) + " 需要 Minecraft " + VersionText(minimum) + " 或更高，当前是 " + gameVersion + "。");
        }

        var message = name + " 与 Minecraft " + gameVersion + " 匹配";
        if (want == "forge" && current.CompareTo((1, 20, 2)) >= 0)
            message += "；1.20.2 之后社区转向 NeoForge，模组若是 NeoForge 版要改用 neoforge";
        if (want == "quilt")
            message += "；Quilt 兼容大部分 Fabric 模组，但加载器本体要用 Quilt 版";

        return new PackLoaderVerdict(true, message);
    }

    private static (int Major, int Minor, int Patch)? MinVersion(string loader) => loader switch
    {
        "fabric" => (1, 14, 0),
        "quilt" => (1, 18, 2),
        "neoforge" => (1, 20, 2),
        "forge" => (1, 7, 10),
        _ => null,
    };

    private static (int Major, int Minor, int Patch)? ParseVersion(string raw)
    {
        var match = VersionRegex.Match(raw.Trim());
        if (!match.Success)
            return null;

        var major = int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
        var minor = int.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture);
        var patch = match.Groups[3].Success
            ? int.Parse(match.Groups[3].Value, CultureInfo.InvariantCulture)
            : 0;

        return (major, minor, patch);
    }

    private static string VersionText((int Major, int Minor, int Patch) version)
        => version.Major + "." + version.Minor + "." + version.Patch;

    // ------------------------------------------------------------ 实例 id 推导

    /// <summary>当前最新实例的 id，没有实例时返回空串。</summary>
    public static string LatestInstanceId() => InstanceRegistry.Latest()?.InstanceId ?? "";

    /// <summary>按清单推导目标实例 id：优先「游戏版本-加载器」，否则用包名。</summary>
    public static string SuggestInstanceId(ModpackManifest manifest)
    {
        var loader = NormalizeLoader(manifest.Loader);
        if (manifest.GameVersion.Length > 0 && loader.Length > 0)
            return manifest.GameVersion + "-" + loader;
        if (manifest.GameVersion.Length > 0)
            return manifest.GameVersion;
        return SanitizeId(manifest.Name);
    }

    /// <summary>实例 id →（游戏版本, 加载器）；加载器实例按 {版本}-{加载器} 命名。</summary>
    public static (string Version, string Loader) SplitInstanceId(string instanceId)
    {
        foreach (var loader in new[] { "neoforge", "forge", "quilt", "fabric" })
        {
            var suffix = "-" + loader;
            if (instanceId.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
                return (instanceId[..^suffix.Length], loader);
        }

        return (instanceId, "");
    }

    /// <summary>把任意文本压成可做目录名的实例 id。</summary>
    public static string SanitizeId(string raw)
    {
        var builder = new StringBuilder();
        foreach (var ch in raw)
        {
            if (char.IsLetterOrDigit(ch) || ch == '-' || ch == '_' || ch == '.')
                builder.Append(ch);
            else if (char.IsWhiteSpace(ch))
                builder.Append('-');
        }

        var id = builder.ToString().Trim('-', '.', '_');
        return id.Length == 0 ? "pack-" + DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) : id;
    }

    // ------------------------------------------------------------ 临时目录与导入记录

    /// <summary>最近导入记录文件。</summary>
    public static string RecentFile() => Path.Combine(Boot.Runtime.MetaDir, "pack-recent.json");

    /// <summary>读取最近导入记录，最新的排在最前。</summary>
    public static IReadOnlyList<PackRecentEntry> Recent()
    {
        try
        {
            var file = RecentFile();
            if (!File.Exists(file))
                return Array.Empty<PackRecentEntry>();

            var list = JsonSerializer.Deserialize<List<PackRecentEntry>>(File.ReadAllText(file), RecordJson);
            if (list is null)
                return Array.Empty<PackRecentEntry>();

            return list.OrderByDescending(e => e.At).ToList();
        }
        catch (Exception ex)
        {
            AppLog.Warn("Packs", "读取整合包导入记录失败：" + ex.Message);
            return Array.Empty<PackRecentEntry>();
        }
    }

    /// <summary>追加一条导入记录（最多保留 <see cref="RecentLimit"/> 条）。</summary>
    public static void AppendRecent(PackRecentEntry entry)
    {
        try
        {
            var file = RecentFile();
            var folder = Path.GetDirectoryName(file);
            if (!string.IsNullOrEmpty(folder))
                Directory.CreateDirectory(folder);

            var list = Recent().Take(RecentLimit - 1).ToList();
            list.Insert(0, entry);
            File.WriteAllText(file, JsonSerializer.Serialize(list, RecordJson), new UTF8Encoding(false));
        }
        catch (Exception ex)
        {
            AppLog.Warn("Packs", "写入整合包导入记录失败：" + ex.Message);
        }
    }

    /// <summary>
    /// 列出导入过程留下的临时内容：本执行器的打包暂存目录、中断的实例解压目录、
    /// 下载中断留下的 .part 碎片，以及（可选）过期的导出包。
    /// </summary>
    public static IReadOnlyList<string> TempArtifacts(bool includePartFiles, bool includeStaleExports)
    {
        var found = new List<string>();

        Collect(Path.GetTempPath(), "salmon-pack-*", found);
        Collect(Path.Combine(Boot.Runtime.Root, "tmp"), "pack-*", found);
        // InstanceRegistry.ImportInstanceZip 的解压暂存目录，导入中断时会残留
        Collect(Path.GetTempPath(), "sl-extract-*", found);

        if (includePartFiles)
            Collect(Path.Combine(Boot.Runtime.Root, "tmp"), "*.part", found);

        if (includeStaleExports)
        {
            var exports = Path.Combine(Boot.Runtime.Root, "exports");
            try
            {
                if (Directory.Exists(exports))
                {
                    var limit = DateTime.UtcNow.AddDays(-7);
                    foreach (var file in Directory.EnumerateFiles(exports, "*.zip", SearchOption.TopDirectoryOnly))
                    {
                        if (File.GetLastWriteTimeUtc(file) < limit)
                            found.Add(file);
                    }
                }
            }
            catch (IOException)
            {
                // 导出目录读不到就当作没有过期包
            }
        }

        return found.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>统计一组文件 / 目录的总字节数，读不到的部分按 0 计。</summary>
    public static long Measure(IEnumerable<string> paths)
    {
        var total = 0L;

        foreach (var path in paths)
        {
            try
            {
                if (File.Exists(path))
                {
                    total += new FileInfo(path).Length;
                }
                else if (Directory.Exists(path))
                {
                    foreach (var file in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories))
                        total += new FileInfo(file).Length;
                }
            }
            catch (IOException)
            {
                // 单个文件读不到不影响整体统计
            }
            catch (UnauthorizedAccessException)
            {
                // 同上
            }
        }

        return total;
    }

    /// <summary>人类可读的大小文本。</summary>
    public static string SizeText(long bytes)
    {
        if (bytes <= 0)
            return "0 B";

        string[] units = ["B", "KB", "MB", "GB", "TB"];
        var value = (double)bytes;
        var index = 0;
        while (value >= 1024 && index < units.Length - 1)
        {
            value /= 1024;
            index++;
        }

        return value.ToString("0.#", CultureInfo.InvariantCulture) + " " + units[index];
    }

    // ------------------------------------------------------------ 内部工具

    private static bool IsUnder(string relativePath, string prefix)
        => relativePath.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);

    private static string Normalize(string path) => path.Replace('\\', '/').TrimStart('/');

    private static string? Sha1OfFile(string path)
    {
        try
        {
            using var stream = File.OpenRead(path);
            return Convert.ToHexString(SHA1.HashData(stream));
        }
        catch (IOException)
        {
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static string Sha1OfEntry(ZipArchive zip, string entryName)
    {
        var entry = zip.Entries.FirstOrDefault(e =>
            Normalize(e.FullName).Equals(Normalize(entryName), StringComparison.OrdinalIgnoreCase));
        if (entry is null)
            return "";

        using var stream = entry.Open();
        return Convert.ToHexString(SHA1.HashData(stream));
    }

    private static void Collect(string dir, string pattern, List<string> found)
    {
        try
        {
            if (!Directory.Exists(dir))
                return;

            found.AddRange(Directory.EnumerateFileSystemEntries(dir, pattern, SearchOption.TopDirectoryOnly));
        }
        catch (IOException)
        {
            // 目录被占用或已消失：跳过
        }
        catch (UnauthorizedAccessException)
        {
            // 无权限：跳过
        }
    }
}
