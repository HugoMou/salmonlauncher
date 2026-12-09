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
using SL.Core.Instances;
using SL.Core.Logging;

namespace SL.Core.Capabilities.Executors;

/// <summary>
/// 包域：资源包与光影包走同一套目录规则，只有目录名与文案不同，
/// 因此工具函数带 <see cref="PackDomain"/> 参数复用一份实现。
/// </summary>
internal enum PackDomain
{
    /// <summary>实例下的 resourcepacks 目录。</summary>
    ResourcePack,

    /// <summary>实例下的 shaderpacks 目录。</summary>
    Shader,
}

/// <summary>包目录里的一个条目：压缩包文件或目录形式；名字带 .disabled 即视为停用。</summary>
/// <param name="FileName">相对包目录的路径（分隔符统一为 /，可能带 .disabled 后缀）</param>
/// <param name="BaseName">去掉 .disabled 与扩展名之后的显示名</param>
/// <param name="IsDirectory">true 表示目录形式的包（解压好的资源包）</param>
/// <param name="SizeBytes">文件大小或目录内文件总字节数</param>
/// <param name="Enabled">没有 .disabled 后缀即启用</param>
/// <param name="ModifiedAt">最后写入时间</param>
internal sealed record PackEntry(
    string FileName,
    string BaseName,
    bool IsDirectory,
    long SizeBytes,
    bool Enabled,
    DateTimeOffset ModifiedAt);

/// <summary>从包内清单（pack.mcmeta / shaders.properties）读到的元信息。</summary>
/// <param name="HasManifest">包内是否存在清单文件</param>
/// <param name="PackFormat">pack_format 数值，读不到时为 0</param>
/// <param name="Description">清单里的描述文本</param>
/// <param name="Notes">读取过程中的提示或问题</param>
internal sealed record PackMeta(
    bool HasManifest,
    int PackFormat,
    string Description,
    IReadOnlyList<string> Notes);

/// <summary>启停翻转的结果。</summary>
internal enum PackToggle
{
    /// <summary>已翻转并落盘。</summary>
    Changed,

    /// <summary>本来就是这个状态，无需操作。</summary>
    AlreadyInState,

    /// <summary>目标名字已被占用，且未允许覆盖。</summary>
    Conflict,

    /// <summary>条目已经不存在。</summary>
    Missing,
}

/// <summary>
/// 资源包 / 光影包共用的包壳工具：目录解析、枚举、启停、回收站、清单读取与报表输出。
/// 与执行器同目录存放，保证「新建文件只落在执行器目录」这条约定。
/// </summary>
internal static class ResourcePackSupport
{
    /// <summary>停用后缀：游戏不会加载带这个后缀的文件。</summary>
    internal const string DisabledSuffix = ".disabled";

    /// <summary>回收站目录名：位于包目录内部，枚举时会跳过隐藏目录。</summary>
    internal const string TrashFolder = ".sl-trash";

    /// <summary>加载顺序文件名：一行一个包名，决定 options.txt 之外的推荐顺序。</summary>
    internal const string OrderFileName = ".sl-order.txt";

    /// <summary>允许作为包主体的扩展名。</summary>
    private static readonly string[] PackExtensions = { ".zip", ".jar" };

    // ------------------------------------------------------------ 目录与文案

    internal static string DirName(PackDomain domain)
        => domain == PackDomain.Shader ? "shaderpacks" : "resourcepacks";

    internal static string Label(PackDomain domain)
        => domain == PackDomain.Shader ? "光影包" : "资源包";

    internal static string FailPrefix(PackDomain domain)
        => domain == PackDomain.Shader ? "SHADER" : "RESPACK";

    internal static string DirOf(PackDomain domain, string instanceId)
        => Path.Combine(InstanceRegistry.InstanceDirOf(instanceId), DirName(domain));

    internal static string ExportDirOf(string instanceId)
        => Path.Combine(InstanceRegistry.InstanceDirOf(instanceId), "exports");

    internal static string IconDirOf(PackDomain domain, string instanceId)
        => Path.Combine(InstanceRegistry.InstanceDirOf(instanceId), "icons", DirName(domain));

    internal static string TrashDirOf(PackDomain domain, string instanceId)
        => Path.Combine(DirOf(domain, instanceId), TrashFolder);

    internal static string OrderFileOf(PackDomain domain, string instanceId)
        => Path.Combine(DirOf(domain, instanceId), OrderFileName);

    // ------------------------------------------------------------ 实例解析

    /// <summary>解析实例 id：参数优先，其次最近安装的实例。</summary>
    internal static string ResolveInstanceId(CapabilityContext context)
    {
        var explicitId = context.Get("instanceId").Trim().Trim('"');
        if (explicitId.Length > 0)
            return explicitId;

        return InstanceRegistry.Latest()?.InstanceId ?? "";
    }

    /// <summary>本次操作涉及的实例：scope=global 时是全部已装实例，否则只有一个。</summary>
    internal static IReadOnlyList<string> TargetInstances(CapabilityContext context)
    {
        var global = context.Get("scope", "instance").Equals("global", StringComparison.OrdinalIgnoreCase);
        if (!global)
        {
            var single = ResolveInstanceId(context);
            return single.Length == 0 ? Array.Empty<string>() : new[] { single };
        }

        try
        {
            return InstanceRegistry.List().Select(i => i.InstanceId).ToList();
        }
        catch (Exception ex)
        {
            AppLog.Warn("PackCaps", "枚举实例失败：" + ex.Message);
            return Array.Empty<string>();
        }
    }

    /// <summary>
    /// 在目标实例集合上跑同一段写操作并合并结果；单个实例时原样返回，避免多余的包装文案。
    /// </summary>
    internal static CapabilityResult AcrossInstances(
        IReadOnlyList<string> instanceIds,
        Func<string, CapabilityResult> action)
    {
        if (instanceIds.Count == 0)
            return CapabilityResult.Fail("PACK_NO_INSTANCE", "未找到可用实例，请先安装或指定 instanceId");

        if (instanceIds.Count == 1)
            return action(instanceIds[0]);

        var done = new List<string>();
        var failed = new List<string>();
        var changed = new List<string>();
        var planned = true;
        var code = "PACK_PARTIAL";

        foreach (var instanceId in instanceIds)
        {
            var result = action(instanceId);
            if (!result.Ok)
            {
                failed.Add(instanceId + "：" + result.Message);
                code = result.Code;
                continue;
            }

            done.Add(instanceId + "：" + result.Message);
            changed.AddRange(result.ChangedPaths);
            if (!string.Equals(result.Code, "DRY_RUN", StringComparison.Ordinal))
                planned = false;
        }

        if (done.Count == 0)
            return CapabilityResult.Fail(code, "全部实例均未完成：" + Brief(failed, 3));

        var message = "涉及 " + done.Count.ToString(CultureInfo.InvariantCulture) + " 个实例：" + Brief(done, 3);
        if (failed.Count > 0)
            message += "；失败 " + failed.Count.ToString(CultureInfo.InvariantCulture) + " 个：" + Brief(failed, 2);

        return planned
            ? CapabilityResult.Planned(message)
            : CapabilityResult.Success(message, changed);
    }

    internal static CapabilityResult NoInstance(PackDomain domain)
        => CapabilityResult.Fail(FailPrefix(domain) + "_NO_INSTANCE",
            "未找到可用实例，请先安装实例或用 instanceId 指定");

    internal static CapabilityResult NoPack(PackDomain domain, string requested)
        => CapabilityResult.Fail(FailPrefix(domain) + "_NO_PACK",
            "在 " + DirName(domain) + " 里找不到「" + requested + "」");

    // ------------------------------------------------------------ 枚举

    /// <summary>枚举包目录；depth=1 只看顶层，depth 越大往下走得越深。</summary>
    internal static IReadOnlyList<PackEntry> Entries(
        PackDomain domain,
        string instanceId,
        bool includeDisabled,
        int depth)
    {
        var dir = DirOf(domain, instanceId);
        var entries = new List<PackEntry>();
        if (!Directory.Exists(dir))
            return entries;

        if (depth < 1)
            depth = 1;

        try
        {
            foreach (var folder in Directory.EnumerateDirectories(dir, "*", SearchOption.TopDirectoryOnly))
            {
                var name = Path.GetFileName(folder);
                if (IsHidden(name))
                    continue;

                entries.Add(new PackEntry(name, name, true, FolderSize(folder), true,
                    new DateTimeOffset(Directory.GetLastWriteTime(folder))));
            }

            var search = depth > 1 ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly;
            foreach (var path in Directory.EnumerateFiles(dir, "*", search))
            {
                var relative = Path.GetRelativePath(dir, path).Replace('\\', '/');
                if (InHiddenFolder(relative) || !IsPackFileName(relative))
                    continue;
                if (DepthOf(relative) > depth)
                    continue;

                var enabled = IsEnabledName(relative);
                if (!includeDisabled && !enabled)
                    continue;

                var info = new FileInfo(path);
                entries.Add(new PackEntry(relative, DisplayName(relative), false, info.Length, enabled,
                    new DateTimeOffset(info.LastWriteTime)));
            }
        }
        catch (Exception ex)
        {
            AppLog.Warn("PackCaps", "枚举 " + DirName(domain) + " 失败：" + ex.Message);
        }

        return entries;
    }

    /// <summary>按名称 / 体积 / 时间排序；体积与时间默认从小到大。</summary>
    internal static IReadOnlyList<PackEntry> Sort(IEnumerable<PackEntry> entries, string by, bool descending)
    {
        var ordered = by switch
        {
            "size" => entries.OrderBy(e => e.SizeBytes),
            "time" => entries.OrderBy(e => e.ModifiedAt),
            _ => entries.OrderBy(e => e.BaseName, StringComparer.OrdinalIgnoreCase),
        };

        var list = ordered.ToList();
        if (descending)
            list.Reverse();
        return list;
    }

    /// <summary>把用户给的名字解析成目录里真实存在的条目名（允许省略 .disabled、忽略大小写）。</summary>
    internal static string? Resolve(PackDomain domain, string instanceId, string requested)
    {
        var name = requested.Trim().Trim('"');
        if (name.Length == 0)
            return null;
        if (name.IndexOfAny(new[] { '/', '\\' }) >= 0)
            return null;

        var dir = DirOf(domain, instanceId);
        if (!Directory.Exists(dir))
            return null;

        foreach (var candidate in Candidates(name))
        {
            var path = Path.Combine(dir, candidate);
            if (File.Exists(path) || Directory.Exists(path))
                return candidate;
        }

        try
        {
            foreach (var path in Directory.EnumerateFileSystemEntries(dir, "*", SearchOption.TopDirectoryOnly))
            {
                var fileName = Path.GetFileName(path);
                foreach (var candidate in Candidates(name))
                {
                    if (fileName.Equals(candidate, StringComparison.OrdinalIgnoreCase))
                        return fileName;
                }
            }
        }
        catch (Exception ex)
        {
            AppLog.Warn("PackCaps", "枚举 " + DirName(domain) + " 失败：" + ex.Message);
        }

        return null;
    }

    /// <summary>是否包主体文件（.zip / .jar，可带 .disabled）。</summary>
    internal static bool IsPackFileName(string fileName)
    {
        var name = IsEnabledName(fileName) ? fileName : fileName[..^DisabledSuffix.Length];
        return HasPackExtension(name);
    }

    private static bool HasPackExtension(string fileName)
    {
        var ext = Path.GetExtension(fileName);
        foreach (var candidate in PackExtensions)
        {
            if (ext.Equals(candidate, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }

    internal static bool IsEnabledName(string fileName)
        => !fileName.EndsWith(DisabledSuffix, StringComparison.OrdinalIgnoreCase);

    /// <summary>去掉 .disabled 与扩展名之后的显示名。</summary>
    internal static string DisplayName(string fileName)
    {
        var name = IsEnabledName(fileName) ? fileName : fileName[..^DisabledSuffix.Length];
        var baseName = Path.GetFileNameWithoutExtension(name);
        return baseName.Length > 0 ? baseName : name;
    }

    private static IEnumerable<string> Candidates(string name)
    {
        yield return name;

        if (name.EndsWith(DisabledSuffix, StringComparison.OrdinalIgnoreCase))
        {
            yield return name[..^DisabledSuffix.Length];
            yield break;
        }

        yield return name + DisabledSuffix;

        if (HasPackExtension(name))
            yield break;

        foreach (var ext in PackExtensions)
        {
            yield return name + ext;
            yield return name + ext + DisabledSuffix;
        }
    }

    // ------------------------------------------------------------ 启停

    internal static PackToggle SetEnabled(
        PackDomain domain,
        string instanceId,
        string fileName,
        bool enabled,
        bool force,
        out string newName)
        => SetEnabledIn(DirOf(domain, instanceId), fileName, enabled, force, out newName);

    /// <summary>
    /// 通过增删 .disabled 后缀翻转状态；force=true 时允许覆盖已经占用的目标名字。
    /// </summary>
    internal static PackToggle SetEnabledIn(
        string dir,
        string fileName,
        bool enabled,
        bool force,
        out string newName)
    {
        newName = fileName;
        var path = Path.Combine(dir, fileName);
        var isDirectory = Directory.Exists(path);
        if (!isDirectory && !File.Exists(path))
            return PackToggle.Missing;

        var currentlyEnabled = IsEnabledName(fileName);
        if (enabled == currentlyEnabled)
            return PackToggle.AlreadyInState;

        var target = enabled ? fileName[..^DisabledSuffix.Length] : fileName + DisabledSuffix;
        var targetPath = Path.Combine(dir, target);

        if (File.Exists(targetPath) || Directory.Exists(targetPath))
        {
            if (!force)
                return PackToggle.Conflict;

            try
            {
                if (Directory.Exists(targetPath))
                    Directory.Delete(targetPath, recursive: true);
                else
                    File.Delete(targetPath);
            }
            catch (Exception ex)
            {
                AppLog.Warn("PackCaps", "覆盖同名包失败 " + target + "：" + ex.Message);
                return PackToggle.Conflict;
            }
        }

        try
        {
            if (isDirectory)
                Directory.Move(path, targetPath);
            else
                File.Move(path, targetPath);

            newName = target;
            return PackToggle.Changed;
        }
        catch (Exception ex)
        {
            AppLog.Warn("PackCaps", "启停失败 " + fileName + "：" + ex.Message);
            return PackToggle.Conflict;
        }
    }

    // ------------------------------------------------------------ 回收站与重命名

    /// <summary>回收站里的文件名：时间戳前缀保证同名多次删除不会互相覆盖。</summary>
    internal static string TrashNameFor(string fileName)
        => DateTime.Now.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture) + "__" + fileName;

    /// <summary>从回收站文件名还原原始文件名；不像回收站命名时原样返回。</summary>
    internal static string UntrashName(string trashName)
    {
        var index = trashName.IndexOf("__", StringComparison.Ordinal);
        if (index != 14)
            return trashName;

        for (var i = 0; i < index; i++)
        {
            if (!char.IsDigit(trashName[i]))
                return trashName;
        }

        return trashName[(index + 2)..];
    }

    /// <summary>把条目移进回收站；返回回收站文件的完整路径，源不存在时返回 null。</summary>
    internal static string? MoveToTrash(PackDomain domain, string instanceId, string fileName)
    {
        var dir = DirOf(domain, instanceId);
        var source = Path.Combine(dir, fileName);
        var isDirectory = Directory.Exists(source);
        if (!isDirectory && !File.Exists(source))
            return null;

        var trash = TrashDirOf(domain, instanceId);
        Directory.CreateDirectory(trash);
        var target = UniqueTarget(trash, TrashNameFor(fileName));

        if (isDirectory)
            Directory.Move(source, target);
        else
            File.Move(source, target);

        return target;
    }

    /// <summary>在目录内取一个不冲突的目标路径（追加 (2)、(3)……）。</summary>
    internal static string UniqueTarget(string dir, string fileName)
    {
        var target = Path.Combine(dir, fileName);
        if (!File.Exists(target) && !Directory.Exists(target))
            return target;

        var stem = Path.GetFileNameWithoutExtension(fileName);
        var ext = Path.GetExtension(fileName);
        for (var i = 2; i < 1000; i++)
        {
            var candidate = Path.Combine(dir,
                stem + " (" + i.ToString(CultureInfo.InvariantCulture) + ")" + ext);
            if (!File.Exists(candidate) && !Directory.Exists(candidate))
                return candidate;
        }

        return Path.Combine(dir, stem + "-" + Guid.NewGuid().ToString("N")[..8] + ext);
    }

    /// <summary>复制一条包条目（文件或目录）到目标路径。</summary>
    internal static void CopyEntry(string source, string target, bool isDirectory)
    {
        if (!isDirectory)
        {
            var dir = Path.GetDirectoryName(target);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);
            File.Copy(source, target, overwrite: true);
            return;
        }

        Directory.CreateDirectory(target);
        foreach (var folder in Directory.EnumerateDirectories(source, "*", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(source, folder);
            Directory.CreateDirectory(Path.Combine(target, relative));
        }

        foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(source, file);
            var destination = Path.Combine(target, relative);
            var dir = Path.GetDirectoryName(destination);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);
            File.Copy(file, destination, overwrite: true);
        }
    }

    // ------------------------------------------------------------ 清单与图标

    /// <summary>读包内 packet 清单（pack.mcmeta）；读取失败只进 Notes，不抛异常。</summary>
    internal static PackMeta ReadMeta(PackDomain domain, string path, bool isDirectory)
    {
        var notes = new List<string>();
        var text = "";
        var hasManifest = false;

        try
        {
            if (isDirectory)
            {
                var manifest = Path.Combine(path, "pack.mcmeta");
                if (File.Exists(manifest))
                {
                    text = File.ReadAllText(manifest);
                    hasManifest = true;
                }
            }
            else if (File.Exists(path) && Path.GetExtension(path).Equals(".zip", StringComparison.OrdinalIgnoreCase))
            {
                using var archive = ZipFile.OpenRead(path);
                var entry = FindEntry(archive, "pack.mcmeta");
                if (entry is not null)
                {
                    using var reader = new StreamReader(entry.Open(), Encoding.UTF8);
                    text = reader.ReadToEnd();
                    hasManifest = true;
                }
            }
        }
        catch (Exception ex)
        {
            notes.Add("清单读取失败：" + ex.Message);
        }

        if (!hasManifest)
        {
            notes.Add(domain == PackDomain.Shader
                ? "包内没有 pack.mcmeta，光影仍可凭 shaders/ 目录加载"
                : "包内没有 pack.mcmeta，游戏无法识别包格式");
            return new PackMeta(false, 0, "", notes);
        }

        var description = "";
        var format = 0;

        try
        {
            using var doc = JsonDocument.Parse(text);
            var root = doc.RootElement;
            if (root.ValueKind == JsonValueKind.Object
                && root.TryGetProperty("pack", out var pack)
                && pack.ValueKind == JsonValueKind.Object)
            {
                if (pack.TryGetProperty("pack_format", out var formatElement)
                    && formatElement.ValueKind == JsonValueKind.Number)
                {
                    format = formatElement.GetInt32();
                }

                if (pack.TryGetProperty("description", out var descElement))
                {
                    description = descElement.ValueKind == JsonValueKind.String
                        ? descElement.GetString() ?? ""
                        : descElement.GetRawText();
                }
            }
            else
            {
                notes.Add("pack.mcmeta 里没有 pack 段");
            }
        }
        catch (JsonException ex)
        {
            notes.Add("pack.mcmeta 不是合法 JSON：" + ex.Message);
        }

        return new PackMeta(true, format, description.Trim(), notes);
    }

    /// <summary>从包内取 pack.png；取不到返回 null。</summary>
    internal static byte[]? ReadIconBytes(string path, bool isDirectory)
    {
        try
        {
            if (isDirectory)
            {
                var file = Path.Combine(path, "pack.png");
                return File.Exists(file) ? File.ReadAllBytes(file) : null;
            }

            if (!File.Exists(path) || !Path.GetExtension(path).Equals(".zip", StringComparison.OrdinalIgnoreCase))
                return null;

            using var archive = ZipFile.OpenRead(path);
            var entry = FindEntry(archive, "pack.png");
            if (entry is null)
                return null;

            using var stream = entry.Open();
            using var memory = new MemoryStream();
            stream.CopyTo(memory);
            return memory.ToArray();
        }
        catch (Exception ex)
        {
            AppLog.Warn("PackCaps", "读取包图标失败 " + Path.GetFileName(path) + "：" + ex.Message);
            return null;
        }
    }

    /// <summary>读 PNG 头部尺寸；不是 PNG 时返回 false。</summary>
    internal static bool TryPngSize(byte[] bytes, out int width, out int height)
    {
        width = 0;
        height = 0;
        if (bytes.Length < 24)
            return false;
        if (bytes[0] != 0x89 || bytes[1] != 0x50 || bytes[2] != 0x4E || bytes[3] != 0x47)
            return false;

        width = (bytes[16] << 24) | (bytes[17] << 16) | (bytes[18] << 8) | bytes[19];
        height = (bytes[20] << 24) | (bytes[21] << 16) | (bytes[22] << 8) | bytes[23];
        return width > 0 && height > 0;
    }

    internal static ZipArchiveEntry? FindEntry(ZipArchive archive, string name)
    {
        foreach (var entry in archive.Entries)
        {
            if (entry.FullName.Equals(name, StringComparison.OrdinalIgnoreCase))
                return entry;
        }

        return null;
    }

    /// <summary>列出压缩包条目名（最多 max 条），读不动时返回已读到的部分。</summary>
    internal static IReadOnlyList<string> ZipEntries(string path, int max)
    {
        var names = new List<string>();
        try
        {
            using var archive = ZipFile.OpenRead(path);
            foreach (var entry in archive.Entries)
            {
                names.Add(entry.FullName);
                if (names.Count >= max)
                    break;
            }
        }
        catch (Exception ex)
        {
            AppLog.Warn("PackCaps", "读取压缩包失败 " + Path.GetFileName(path) + "：" + ex.Message);
        }

        return names;
    }

    // ------------------------------------------------------------ 大小与摘要

    internal static long FolderSize(string dir)
    {
        var total = 0L;
        try
        {
            foreach (var file in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
                total += new FileInfo(file).Length;
        }
        catch (Exception ex)
        {
            AppLog.Warn("PackCaps", "统计目录大小失败 " + dir + "：" + ex.Message);
        }

        return total;
    }

    internal static int CountFiles(string dir)
    {
        try
        {
            return Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories).Count();
        }
        catch (Exception ex)
        {
            AppLog.Warn("PackCaps", "统计文件数失败 " + dir + "：" + ex.Message);
            return 0;
        }
    }

    internal static string Sha1Of(string path)
    {
        try
        {
            using var stream = File.OpenRead(path);
            using var sha = SHA1.Create();
            return Convert.ToHexString(sha.ComputeHash(stream)).ToLowerInvariant();
        }
        catch (Exception ex)
        {
            AppLog.Warn("PackCaps", "计算 SHA-1 失败 " + Path.GetFileName(path) + "：" + ex.Message);
            return "";
        }
    }

    internal static string SizeText(long bytes)
    {
        if (bytes >= 1 << 20)
            return (bytes / (1024.0 * 1024.0)).ToString("F1", CultureInfo.InvariantCulture) + " MB";
        if (bytes >= 1024)
            return (bytes / 1024.0).ToString("F1", CultureInfo.InvariantCulture) + " KB";
        return bytes.ToString(CultureInfo.InvariantCulture) + " B";
    }

    // ------------------------------------------------------------ 报表输出

    /// <summary>把表格按 txt / json / csv / md 输出成一段文本。</summary>
    internal static string Structure(
        string format,
        string title,
        IReadOnlyList<string> headers,
        IReadOnlyList<string[]> rows)
    {
        switch (format)
        {
            case "json":
            {
                var records = new List<Dictionary<string, string>>();
                foreach (var row in rows)
                {
                    var record = new Dictionary<string, string>(StringComparer.Ordinal);
                    for (var i = 0; i < headers.Count; i++)
                        record[headers[i]] = i < row.Length ? row[i] : "";
                    records.Add(record);
                }

                return JsonSerializer.Serialize(new Dictionary<string, object>
                {
                    ["title"] = title,
                    ["count"] = records.Count,
                    ["rows"] = records,
                }, new JsonSerializerOptions { WriteIndented = true });
            }

            case "csv":
            {
                var builder = new StringBuilder();
                builder.AppendLine(string.Join(",", headers.Select(Csv)));
                foreach (var row in rows)
                    builder.AppendLine(string.Join(",", row.Select(Csv)));
                return builder.ToString().TrimEnd();
            }

            case "md":
            {
                var builder = new StringBuilder();
                builder.AppendLine("### " + title);
                builder.AppendLine();
                builder.AppendLine("| " + string.Join(" | ", headers) + " |");
                builder.AppendLine("| " + string.Join(" | ", headers.Select(_ => "---")) + " |");
                foreach (var row in rows)
                    builder.AppendLine("| " + string.Join(" | ", row.Select(Cell)) + " |");
                return builder.ToString().TrimEnd();
            }

            default:
            {
                var builder = new StringBuilder();
                builder.Append(title);
                if (rows.Count == 0)
                {
                    builder.Append("：没有条目");
                    return builder.ToString();
                }

                builder.AppendLine("（" + rows.Count.ToString(CultureInfo.InvariantCulture) + " 条）");
                foreach (var row in rows)
                    builder.AppendLine("- " + string.Join(" · ", row));
                return builder.ToString().TrimEnd();
            }
        }
    }

    internal static bool TryFormat(string raw, out string format)
    {
        format = raw.Trim().ToLowerInvariant();
        return format is "txt" or "json" or "csv" or "md";
    }

    internal static CapabilityResult BadFormat(PackDomain domain)
        => CapabilityResult.Fail(FailPrefix(domain) + "_BAD_FORMAT", "format 只能是 txt / json / csv / md");

    /// <summary>只读能力的返回：dry-run 时标成计划，其余照常把内容交回去。</summary>
    internal static CapabilityResult Text(CapabilityContext context, string text)
        => context.DryRun ? CapabilityResult.Planned("（演练）" + text) : CapabilityResult.Success(text);

    internal static int Limit(int requested, int fallback, int max)
    {
        var value = requested <= 0 ? fallback : requested;
        return value > max ? max : value;
    }

    /// <summary>depth 参数：1 只看顶层，3 走三层，all 不限。</summary>
    internal static int DepthLimit(string raw)
        => raw.Trim().ToLowerInvariant() switch
        {
            "1" => 1,
            "3" => 3,
            _ => int.MaxValue,
        };

    internal static string Brief(IReadOnlyList<string> items, int limit)
    {
        if (items.Count == 0)
            return "无";
        if (items.Count <= limit)
            return string.Join("、", items);
        return string.Join("、", items.Take(limit)) + " 等 "
               + items.Count.ToString(CultureInfo.InvariantCulture) + " 项";
    }

    internal static string Csv(string value)
        => "\"" + value.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";

    private static string Cell(string value)
        => value.Replace("|", "\\|", StringComparison.Ordinal);

    // ------------------------------------------------------------ 加载顺序

    internal static IReadOnlyList<string> ReadOrder(PackDomain domain, string instanceId)
    {
        var path = OrderFileOf(domain, instanceId);
        if (!File.Exists(path))
            return Array.Empty<string>();

        try
        {
            return File.ReadAllLines(path)
                .Select(line => line.Trim())
                .Where(line => line.Length > 0)
                .ToList();
        }
        catch (Exception ex)
        {
            AppLog.Warn("PackCaps", "读取加载顺序失败：" + ex.Message);
            return Array.Empty<string>();
        }
    }

    internal static void WriteOrder(PackDomain domain, string instanceId, IReadOnlyList<string> names)
    {
        var path = OrderFileOf(domain, instanceId);
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        File.WriteAllLines(path, names, new UTF8Encoding(false));
    }

    // ------------------------------------------------------------ 游戏配置联动

    /// <summary>把资源包同步进 options.txt 的 resourcePacks 列表。</summary>
    internal static bool TouchOptionsTxt(string instanceId, string packFileName, bool enabled)
    {
        var path = Path.Combine(InstanceRegistry.InstanceDirOf(instanceId), "options.txt");
        if (!File.Exists(path))
            return false;

        var entry = "file/" + packFileName;
        try
        {
            var lines = File.ReadAllLines(path).ToList();
            var index = lines.FindIndex(line => line.StartsWith("resourcePacks:", StringComparison.Ordinal));
            var list = new List<string> { "vanilla" };

            if (index >= 0)
            {
                var raw = lines[index]["resourcePacks:".Length..].Trim();
                if (raw.Length > 0)
                {
                    try
                    {
                        list = JsonSerializer.Deserialize<List<string>>(raw) ?? list;
                    }
                    catch (JsonException)
                    {
                        // 值不是合法数组：保留已有条目按只读方式处理
                        list = new List<string> { "vanilla" };
                    }
                }
            }

            var present = list.Any(item => item.Equals(entry, StringComparison.OrdinalIgnoreCase));
            if (enabled && !present)
                list.Add(entry);
            if (!enabled && present)
                list.RemoveAll(item => item.Equals(entry, StringComparison.OrdinalIgnoreCase));

            var merged = "resourcePacks:" + JsonSerializer.Serialize(list);
            if (index >= 0)
                lines[index] = merged;
            else
                lines.Add(merged);

            File.WriteAllLines(path, lines, new UTF8Encoding(false));
            return true;
        }
        catch (Exception ex)
        {
            AppLog.Warn("PackCaps", "写 options.txt 失败：" + ex.Message);
            return false;
        }
    }

    /// <summary>按给定顺序重写 options.txt 的 resourcePacks 列表。</summary>
    internal static bool WriteOptionsOrder(string instanceId, IReadOnlyList<string> packFileNames)
    {
        var path = Path.Combine(InstanceRegistry.InstanceDirOf(instanceId), "options.txt");
        if (!File.Exists(path))
            return false;

        try
        {
            var lines = File.ReadAllLines(path).ToList();
            var index = lines.FindIndex(line => line.StartsWith("resourcePacks:", StringComparison.Ordinal));

            var list = new List<string> { "vanilla" };
            list.AddRange(packFileNames.Select(name => "file/" + name));

            var merged = "resourcePacks:" + JsonSerializer.Serialize(list);
            if (index >= 0)
                lines[index] = merged;
            else
                lines.Add(merged);

            File.WriteAllLines(path, lines, new UTF8Encoding(false));
            return true;
        }
        catch (Exception ex)
        {
            AppLog.Warn("PackCaps", "写 options.txt 失败：" + ex.Message);
            return false;
        }
    }

    /// <summary>把光影包同步进 Iris 的 config/iris.properties。</summary>
    internal static bool TouchIrisConfig(string instanceId, string packName, bool enabled)
    {
        var path = Path.Combine(InstanceRegistry.InstanceDirOf(instanceId), "config", "iris.properties");
        try
        {
            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);

            var lines = File.Exists(path)
                ? File.ReadAllLines(path).ToList()
                : new List<string> { "enableShaders=true" };

            var index = lines.FindIndex(line => line.StartsWith("shaderPack=", StringComparison.Ordinal));
            var merged = "shaderPack=" + (enabled ? packName : "");
            if (index >= 0)
                lines[index] = merged;
            else
                lines.Add(merged);

            File.WriteAllLines(path, lines, new UTF8Encoding(false));
            return true;
        }
        catch (Exception ex)
        {
            AppLog.Warn("PackCaps", "写 iris.properties 失败：" + ex.Message);
            return false;
        }
    }

    // ------------------------------------------------------------ 路径细节

    private static bool IsHidden(string name)
        => name.Length > 0 && name[0] == '.';

    private static bool InHiddenFolder(string relative)
    {
        foreach (var segment in relative.Split('/'))
        {
            if (IsHidden(segment))
                return true;
        }

        return false;
    }

    private static int DepthOf(string relative)
        => relative.Count(c => c == '/') + 1;
}
