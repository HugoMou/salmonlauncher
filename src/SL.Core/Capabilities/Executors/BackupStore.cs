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
using System.Buffers.Binary;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace SL.Core.Capabilities.Executors;

/// <summary>备份清单里的一条记录：文件名里已经带了实例、时间戳与标签。</summary>
/// <param name="FullPath">归档文件的绝对路径</param>
/// <param name="FileName">归档文件名（含扩展名）</param>
/// <param name="InstanceId">从文件名解析出的实例 id</param>
/// <param name="Label">可选标签，没有则为空串</param>
/// <param name="CreatedAt">创建时间（优先取文件名里的时间戳）</param>
/// <param name="SizeBytes">归档体积</param>
/// <param name="Encrypted">是否是口令加密的 .slbe 文件</param>
internal sealed record BackupEntry(
    string FullPath,
    string FileName,
    string InstanceId,
    string Label,
    DateTimeOffset CreatedAt,
    long SizeBytes,
    bool Encrypted);

/// <summary>
/// 备份目录布局与归档读写。所有备份文件统一落在 <c>数据目录/backups</c>，
/// 文件名形如 <c>{实例id}-{yyyyMMdd-HHmmss}[-{标签}].zip</c>，加密后扩展名为 <c>.slbe</c>。
/// </summary>
internal static class BackupStore
{
    /// <summary>备份根目录。</summary>
    public static string Root => Path.Combine(Boot.Runtime.Root, "backups");

    /// <summary>普通归档扩展名。</summary>
    public const string ArchiveExtension = ".zip";

    /// <summary>加密归档扩展名。</summary>
    public const string EncryptedExtension = ".slbe";

    /// <summary>备份计划配置文件名。</summary>
    public const string ScheduleFileName = "schedule.json";

    // 文件名里的时间戳是固定宽度，所以用贪婪匹配回退即可正确切出实例 id。
    private static readonly Regex NamePattern = new(
        "^(?<inst>.+)-(?<stamp>[0-9]{8}-[0-9]{6})(?:-(?<label>.+))?$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    /// <summary>确保备份根目录存在并返回路径。</summary>
    public static string EnsureRoot()
    {
        var root = Root;
        Directory.CreateDirectory(root);
        return root;
    }

    /// <summary>把任意文本清成合法文件名字符。</summary>
    public static string Sanitize(string raw)
    {
        if (raw.Length == 0)
            return "";

        var builder = new StringBuilder(raw.Length);
        foreach (var ch in raw.Trim())
        {
            if (ch is '<' or '>' or ':' or '"' or '/' or '\\' or '|' or '?' or '*' or '\t' or '\r' or '\n')
                builder.Append('_');
            else
                builder.Append(ch);
        }

        var text = builder.ToString().Trim('.', ' ');
        return text.Length == 0 ? "" : text;
    }

    /// <summary>生成带时间戳与可选标签的归档基名（不含扩展名）。</summary>
    public static string BuildName(string instanceId, string label)
    {
        var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        var id = Sanitize(instanceId);
        if (id.Length == 0)
            id = "instance";

        var tail = label.Length == 0 ? "" : "-" + Sanitize(label);
        return id + "-" + stamp + tail;
    }

    /// <summary>在备份目录里生成一个不冲突的归档路径。</summary>
    public static string UniquePath(string baseName, string extension)
    {
        var root = EnsureRoot();
        var candidate = Path.Combine(root, baseName + extension);
        for (var i = 2; File.Exists(candidate) && i < 1000; i++)
            candidate = Path.Combine(root, baseName + "-" + i.ToString(CultureInfo.InvariantCulture) + extension);
        return candidate;
    }

    /// <summary>列出备份目录里的全部归档，最新在前。</summary>
    public static IReadOnlyList<BackupEntry> List()
    {
        var root = Root;
        var list = new List<BackupEntry>();
        if (!Directory.Exists(root))
            return list;

        try
        {
            foreach (var path in Directory.EnumerateFiles(root, "*", SearchOption.TopDirectoryOnly))
            {
                var extension = Path.GetExtension(path).ToLowerInvariant();
                if (extension is not (ArchiveExtension or EncryptedExtension))
                    continue;

                var entry = Read(path);
                if (entry is not null)
                    list.Add(entry);
            }
        }
        catch (IOException)
        {
            // 目录在遍历中消失：返回已读到的部分。
        }
        catch (UnauthorizedAccessException)
        {
        }

        return list.OrderByDescending(e => e.CreatedAt).ToList();
    }

    /// <summary>把一个归档文件读成清单记录；名字不合规时用文件时间兜底。</summary>
    public static BackupEntry? Read(string path)
    {
        if (!File.Exists(path))
            return null;

        var fileName = Path.GetFileName(path);
        var stem = Path.GetFileNameWithoutExtension(fileName);
        var encrypted = Path.GetExtension(fileName).Equals(EncryptedExtension, StringComparison.OrdinalIgnoreCase);

        var instanceId = "";
        var label = "";
        var created = new DateTimeOffset(File.GetLastWriteTime(path));

        var match = NamePattern.Match(stem);
        if (match.Success)
        {
            instanceId = match.Groups["inst"].Value;
            label = match.Groups["label"].Success ? match.Groups["label"].Value : "";
            var stamp = match.Groups["stamp"].Value;
            if (DateTime.TryParseExact(stamp, "yyyyMMdd-HHmmss", CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out var parsed))
                created = new DateTimeOffset(DateTime.SpecifyKind(parsed, DateTimeKind.Local));
        }

        long size = 0L;
        try
        {
            size = new FileInfo(path).Length;
        }
        catch (IOException)
        {
        }

        return new BackupEntry(path, fileName, instanceId, label, created, size, encrypted);
    }

    /// <summary>按名字、文件名或绝对路径找一份备份；找不到返回 null。</summary>
    public static BackupEntry? Find(string name)
    {
        if (name.Length == 0)
            return null;

        var trimmed = name.Trim().Trim('"');
        if (File.Exists(trimmed))
            return Read(trimmed);

        var inRoot = Path.Combine(Root, Path.GetFileName(trimmed));
        if (File.Exists(inRoot))
            return Read(inRoot);

        // 允许省略扩展名。
        foreach (var extension in new[] { ArchiveExtension, EncryptedExtension })
        {
            var withExtension = Path.Combine(Root, Path.GetFileName(trimmed) + extension);
            if (File.Exists(withExtension))
                return Read(withExtension);
        }

        return null;
    }

    /// <summary>校验文件的伴生摘要路径。</summary>
    public static string SidecarOf(string archivePath) => archivePath + ".sha256";

    /// <summary>计算并写入 sha256 伴生文件，返回摘要。</summary>
    public static string WriteSidecar(string archivePath)
    {
        var hash = Sha256Of(archivePath);
        var text = hash + "  " + Path.GetFileName(archivePath) + Environment.NewLine;
        File.WriteAllText(SidecarOf(archivePath), text, new UTF8Encoding(false));
        return hash;
    }

    /// <summary>读取伴生摘要；没有文件或内容异常时返回 null。</summary>
    public static string? ReadSidecar(string archivePath)
    {
        var path = SidecarOf(archivePath);
        if (!File.Exists(path))
            return null;

        try
        {
            var text = File.ReadAllText(path).Trim();
            if (text.Length == 0)
                return null;

            var first = text.Split(' ', '\t')[0];
            return first.Length == 64 ? first.ToLowerInvariant() : null;
        }
        catch (IOException)
        {
            return null;
        }
    }

    /// <summary>计算文件 sha256（小写十六进制）。</summary>
    public static string Sha256Of(string path)
    {
        using var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        using var sha = SHA256.Create();
        return Convert.ToHexString(sha.ComputeHash(stream)).ToLowerInvariant();
    }

    /// <summary>体积格式化：1.23 GB 这种。</summary>
    public static string Human(long bytes)
    {
        if (bytes < 1024)
            return bytes.ToString(CultureInfo.InvariantCulture) + " B";

        string[] units = { "KB", "MB", "GB", "TB" };
        var value = bytes / 1024d;
        var unit = 0;
        while (value >= 1024d && unit < units.Length - 1)
        {
            value /= 1024d;
            unit++;
        }

        return value.ToString("0.##", CultureInfo.InvariantCulture) + " " + units[unit];
    }

    /// <summary>递归统计目录体积；读不到的文件跳过。</summary>
    public static long DirectorySize(string dir)
    {
        if (!Directory.Exists(dir))
            return 0;

        var total = 0L;
        try
        {
            foreach (var file in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
            {
                try
                {
                    total += new FileInfo(file).Length;
                }
                catch (IOException)
                {
                }
                catch (UnauthorizedAccessException)
                {
                }
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }

        return total;
    }

    /// <summary>时间范围过滤：all / today / 7d / 30d。</summary>
    public static bool MatchesAge(DateTimeOffset created, string age)
    {
        var now = DateTimeOffset.Now;
        return age.ToLowerInvariant() switch
        {
            "today" => created.LocalDateTime.Date == now.LocalDateTime.Date,
            "7d" => created >= now.AddDays(-7),
            "30d" => created >= now.AddDays(-30),
            _ => true,
        };
    }

    /// <summary>把保留策略名换算成保留份数。</summary>
    public static int KeepOf(string prune) => prune.ToLowerInvariant() switch
    {
        "keep3" => 3,
        "keep7" => 7,
        "keep30" => 30,
        "keep-all" => int.MaxValue,
        _ => 7,
    };

    /// <summary>
    /// 按份数裁剪旧备份：每个实例只留最新 <paramref name="keep"/> 份。
    /// <paramref name="onlyInstance"/> 为空表示对所有实例统一裁剪。返回被删除的文件名。
    /// </summary>
    public static IReadOnlyList<string> PruneOld(IReadOnlyList<BackupEntry> entries, int keep, string onlyInstance)
    {
        var removed = new List<string>();
        if (keep <= 0 || keep == int.MaxValue)
            return removed;

        var groups = new Dictionary<string, List<BackupEntry>>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in entries)
        {
            if (onlyInstance.Length > 0 && !string.Equals(entry.InstanceId, onlyInstance, StringComparison.OrdinalIgnoreCase))
                continue;

            var key = entry.InstanceId.Length == 0 ? "_" : entry.InstanceId;
            if (!groups.TryGetValue(key, out var bucket))
            {
                bucket = new List<BackupEntry>();
                groups[key] = bucket;
            }

            bucket.Add(entry);
        }

        foreach (var bucket in groups.Values)
        {
            foreach (var stale in bucket.OrderByDescending(e => e.CreatedAt).Skip(keep))
            {
                if (TryDelete(stale.FullPath))
                    removed.Add(stale.FileName);
            }
        }

        return removed;
    }

    /// <summary>删文件连同伴生摘要，返回是否真的删掉了。</summary>
    public static bool TryDelete(string path)
    {
        try
        {
            var deleted = false;
            if (File.Exists(path))
            {
                File.Delete(path);
                deleted = true;
            }

            var sidecar = SidecarOf(path);
            if (File.Exists(sidecar))
                File.Delete(sidecar);

            return deleted;
        }
        catch (IOException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }

    // ------------------------------------------------------------ 归档内容

    /// <summary>按 scope 收集要归档的目录与文件，返回 (绝对路径, 归档内前缀) 列表。</summary>
    public static List<(string Source, string Entry)> ScopeEntries(string instanceDir, string instanceId,
        string scope, bool includeLogs)
    {
        var list = new List<(string Source, string Entry)>();

        void AddDir(string sub, string entry)
        {
            var path = Path.Combine(instanceDir, sub);
            if (Directory.Exists(path))
                list.Add((path, entry));
        }

        void AddFile(string sub)
        {
            var path = Path.Combine(instanceDir, sub);
            if (File.Exists(path))
                list.Add((path, sub.Replace('\\', '/')));
        }

        switch (scope.ToLowerInvariant())
        {
            case "saves":
                AddDir("saves", "saves");
                break;

            case "mods":
                AddDir("mods", "mods");
                break;

            case "config":
                AddDir("config", "config");
                AddFile("options.txt");
                AddFile("servers.dat");
                break;

            default:
                AddDir("mods", "mods");
                AddDir("config", "config");
                AddDir("saves", "saves");
                AddDir("resourcepacks", "resourcepacks");
                AddDir("shaderpacks", "shaderpacks");
                AddDir("meta", "meta");
                AddFile("options.txt");
                AddFile("servers.dat");
                AddDir("crash-reports", "crash-reports");
                var coreJar = Path.Combine(instanceDir, "versions", instanceId + ".jar");
                if (File.Exists(coreJar))
                    list.Add((coreJar, "versions/" + instanceId + ".jar"));
                break;
        }

        if (includeLogs)
        {
            AddDir("logs", "logs");
            AddDir("crash-reports", "crash-reports");
        }

        return list;
    }

    /// <summary>把收集到的内容写成 zip，返回 (文件数, 未压缩总字节)。</summary>
    public static (int Files, long Bytes) WriteZip(IReadOnlyList<(string Source, string Entry)> entries,
        string target, string compress, CancellationToken cancellation)
    {
        var level = compress.ToLowerInvariant() == "none" ? CompressionLevel.NoCompression : CompressionLevel.Optimal;
        var files = 0;
        var bytes = 0L;

        using var zip = new ZipArchive(File.Create(target), ZipArchiveMode.Create);

        foreach (var (source, entry) in entries)
        {
            cancellation.ThrowIfCancellationRequested();

            if (File.Exists(source))
            {
                if (AddOne(zip, source, entry, level, cancellation))
                {
                    files++;
                    try
                    {
                        bytes += new FileInfo(source).Length;
                    }
                    catch (IOException)
                    {
                    }
                }

                continue;
            }

            if (!Directory.Exists(source))
                continue;

            IEnumerable<string> found;
            try
            {
                found = Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories);
            }
            catch (IOException)
            {
                continue;
            }
            catch (UnauthorizedAccessException)
            {
                continue;
            }

            foreach (var file in found)
            {
                cancellation.ThrowIfCancellationRequested();

                var relative = Path.GetRelativePath(source, file).Replace('\\', '/');
                var name = entry.Length == 0 ? relative : entry + "/" + relative;
                if (!AddOne(zip, file, name, level, cancellation))
                    continue;

                files++;
                try
                {
                    bytes += new FileInfo(file).Length;
                }
                catch (IOException)
                {
                }
            }
        }

        return (files, bytes);
    }

    private static bool AddOne(ZipArchive zip, string file, string entryName, CompressionLevel level,
        CancellationToken cancellation)
    {
        try
        {
            cancellation.ThrowIfCancellationRequested();
            zip.CreateEntryFromFile(file, entryName, level);
            return true;
        }
        catch (IOException)
        {
            // 被占用的文件跳过，不让整次备份失败。
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>按 scope 过滤归档条目名。</summary>
    public static bool ScopeWants(string entryName, string scope)
    {
        var name = entryName.Replace('\\', '/');
        return scope.ToLowerInvariant() switch
        {
            "saves" => name.StartsWith("saves/", StringComparison.OrdinalIgnoreCase),
            "mods" => name.StartsWith("mods/", StringComparison.OrdinalIgnoreCase),
            "config" => name.StartsWith("config/", StringComparison.OrdinalIgnoreCase)
                        || name.Equals("options.txt", StringComparison.OrdinalIgnoreCase)
                        || name.Equals("servers.dat", StringComparison.OrdinalIgnoreCase),
            _ => true,
        };
    }

    /// <summary>把归档解到实例目录，条目路径做越界校验。返回 (解出数, 跳过数)。</summary>
    public static (int Restored, int Skipped) ExtractZip(string archivePath, string rootDir, string scope,
        bool overwrite)
    {
        var restored = 0;
        var skipped = 0;
        var root = Path.GetFullPath(rootDir);

        using var zip = ZipFile.OpenRead(archivePath);
        foreach (var entry in zip.Entries)
        {
            if (!ScopeWants(entry.FullName, scope))
                continue;

            var destination = SafeJoin(root, entry.FullName);
            if (destination is null)
                continue;

            if (string.IsNullOrEmpty(entry.Name))
            {
                Directory.CreateDirectory(destination);
                continue;
            }

            if (!overwrite && File.Exists(destination))
            {
                skipped++;
                continue;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            entry.ExtractToFile(destination, overwrite);
            restored++;
        }

        return (restored, skipped);
    }

    /// <summary>把归档条目拼到根目录下，越界（zip slip）返回 null。</summary>
    public static string? SafeJoin(string root, string entryName)
    {
        var trimmed = entryName.Trim();
        if (trimmed.Length == 0)
            return null;

        var candidate = Path.GetFullPath(Path.Combine(root, trimmed.Replace('/', Path.DirectorySeparatorChar)));
        var prefix = root.EndsWith(Path.DirectorySeparatorChar) ? root : root + Path.DirectorySeparatorChar;
        return candidate.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ? candidate : null;
    }

    /// <summary>把一个 zip 按新的压缩级别重写。返回 (文件数, 新体积)。</summary>
    public static (int Files, long Bytes) Recompress(string source, string target, string level,
        CancellationToken cancellation)
    {
        var files = 0;
        using var input = ZipFile.OpenRead(source);
        using var output = new ZipArchive(File.Create(target), ZipArchiveMode.Create);

        foreach (var entry in input.Entries)
        {
            cancellation.ThrowIfCancellationRequested();
            if (string.IsNullOrEmpty(entry.Name))
                continue;

            var created = output.CreateEntry(entry.FullName, LevelOf(level));
            using var from = entry.Open();
            using var to = created.Open();
            from.CopyTo(to);
            files++;
        }

        return (files, new FileInfo(target).Length);
    }

    private static CompressionLevel LevelOf(string level) => level.ToLowerInvariant() switch
    {
        "store" => CompressionLevel.NoCompression,
        "fast" => CompressionLevel.Fastest,
        "smallest" => CompressionLevel.SmallestSize,
        _ => CompressionLevel.Optimal,
    };

    /// <summary>读归档条目名与未压缩体积，供 diff 使用。</summary>
    public static Dictionary<string, long> ReadEntries(string archivePath)
    {
        var map = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        using var zip = ZipFile.OpenRead(archivePath);
        foreach (var entry in zip.Entries)
        {
            if (string.IsNullOrEmpty(entry.Name))
                continue;
            map[entry.FullName.Replace('\\', '/')] = entry.Length;
        }

        return map;
    }

    /// <summary>逐条目读一遍，确认归档能完整解压（不落盘）。返回破损条目数。</summary>
    public static int DeepCheck(string archivePath, CancellationToken cancellation, out int entries)
    {
        var broken = 0;
        entries = 0;

        using var zip = ZipFile.OpenRead(archivePath);
        var buffer = new byte[81920];
        foreach (var entry in zip.Entries)
        {
            cancellation.ThrowIfCancellationRequested();
            if (string.IsNullOrEmpty(entry.Name))
                continue;

            entries++;
            try
            {
                using var stream = entry.Open();
                while (stream.Read(buffer, 0, buffer.Length) > 0)
                {
                    // 只读校验：读完即确认 CRC 与压缩流可用。
                }
            }
            catch (InvalidDataException)
            {
                broken++;
            }
            catch (IOException)
            {
                broken++;
            }
        }

        return broken;
    }
}

/// <summary>
/// 归档口令加密（AES-256-GCM 分块）。文件头固定为
/// 魔数 SLBE1 + 16 字节盐 + 12 字节基准随机数 + 4 字节 PBKDF2 迭代次数；
/// 之后每块写成 4 字节长度 + 密文 + 16 字节标签，长度 -1 表示结束。
/// </summary>
internal static class BackupCipher
{
    private const int SaltSize = 16;
    private const int NonceSize = 12;
    private const int TagSize = 16;
    private const int HeaderSize = 5 + SaltSize + NonceSize + 4;

    /// <summary>是否是本模块产出的加密归档。</summary>
    public static bool LooksEncrypted(string path)
        => Path.GetExtension(path).Equals(BackupStore.EncryptedExtension, StringComparison.OrdinalIgnoreCase);

    /// <summary>加密一个文件，返回密文体积。</summary>
    public static long Encrypt(string sourcePath, string targetPath, string password, int iterations, int chunkSize,
        CancellationToken cancellation)
    {
        var salt = RandomNumberGenerator.GetBytes(SaltSize);
        var baseNonce = RandomNumberGenerator.GetBytes(NonceSize);
        var key = Derive(password, salt, iterations);

        try
        {
            using var input = new FileStream(sourcePath, FileMode.Open, FileAccess.Read, FileShare.Read);
            using var output = new FileStream(targetPath, FileMode.Create, FileAccess.Write, FileShare.None);

            output.Write(Encoding.ASCII.GetBytes("SLBE1"));
            output.Write(salt, 0, SaltSize);
            output.Write(baseNonce, 0, NonceSize);

            var header = new byte[4];
            BinaryPrimitives.WriteInt32LittleEndian(header, iterations);
            output.Write(header, 0, 4);

            using var aes = new AesGcm(key, TagSize);
            var plain = new byte[chunkSize];
            var cipher = new byte[chunkSize];
            var tag = new byte[TagSize];
            var length = new byte[4];
            var index = 0;

            while (true)
            {
                cancellation.ThrowIfCancellationRequested();
                var read = ReadFull(input, plain);
                if (read == 0)
                {
                    BinaryPrimitives.WriteInt32LittleEndian(length, -1);
                    output.Write(length, 0, 4);
                    break;
                }

                var nonce = ChunkNonce(baseNonce, index);
                index++;
                aes.Encrypt(nonce, plain.AsSpan(0, read), cipher.AsSpan(0, read), tag);

                BinaryPrimitives.WriteInt32LittleEndian(length, read);
                output.Write(length, 0, 4);
                output.Write(cipher, 0, read);
                output.Write(tag, 0, TagSize);
            }
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
        }

        return new FileInfo(targetPath).Length;
    }

    /// <summary>把加密归档解到临时目录的一个文件里，调用方负责删除。</summary>
    public static string DecryptToTemp(string sourcePath, string password, CancellationToken cancellation)
    {
        var temp = Path.Combine(Path.GetTempPath(),
            "sl-backup-" + Guid.NewGuid().ToString("N") + BackupStore.ArchiveExtension);

        try
        {
            using var input = new FileStream(sourcePath, FileMode.Open, FileAccess.Read, FileShare.Read);
            using var output = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None);

            var header = new byte[HeaderSize];
            if (ReadFull(input, header) != HeaderSize)
                throw new InvalidDataException("加密备份的头部不完整");

            var magic = Encoding.ASCII.GetString(header, 0, 5);
            if (magic != "SLBE1")
                throw new InvalidDataException("不是本程序产出的加密备份（魔数不符）");

            var salt = header.AsSpan(5, SaltSize).ToArray();
            var baseNonce = header.AsSpan(5 + SaltSize, NonceSize).ToArray();
            var iterations = BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(5 + SaltSize + NonceSize, 4));
            if (iterations < 1000 || iterations > 5_000_000)
                throw new InvalidDataException("加密备份的迭代次数异常");

            var key = Derive(password, salt, iterations);
            try
            {
                using var aes = new AesGcm(key, TagSize);
                var lengthBytes = new byte[4];
                var index = 0;

                while (true)
                {
                    cancellation.ThrowIfCancellationRequested();
                    if (ReadFull(input, lengthBytes) != 4)
                        throw new InvalidDataException("加密备份在块长度处被截断");

                    var length = BinaryPrimitives.ReadInt32LittleEndian(lengthBytes);
                    if (length < 0)
                        break;
                    if (length == 0)
                    {
                        index++;
                        continue;
                    }

                    var cipher = new byte[length];
                    var tag = new byte[TagSize];
                    if (ReadFull(input, cipher) != length || ReadFull(input, tag) != TagSize)
                        throw new InvalidDataException("加密备份在数据块处被截断");

                    var plain = new byte[length];
                    var nonce = ChunkNonce(baseNonce, index);
                    index++;
                    aes.Decrypt(nonce, cipher, tag, plain);
                    output.Write(plain, 0, plain.Length);
                }
            }
            finally
            {
                CryptographicOperations.ZeroMemory(key);
            }

            return temp;
        }
        catch (Exception)
        {
            TryDelete(temp);
            throw;
        }
    }

    /// <summary>把已存在的密文再解一小段来验证口令正确（只解第一块）。</summary>
    public static bool VerifyPassword(string sourcePath, string password, CancellationToken cancellation)
    {
        try
        {
            using var input = new FileStream(sourcePath, FileMode.Open, FileAccess.Read, FileShare.Read);
            var header = new byte[HeaderSize];
            if (ReadFull(input, header) != HeaderSize)
                return false;
            if (Encoding.ASCII.GetString(header, 0, 5) != "SLBE1")
                return false;

            var salt = header.AsSpan(5, SaltSize).ToArray();
            var baseNonce = header.AsSpan(5 + SaltSize, NonceSize).ToArray();
            var iterations = BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(5 + SaltSize + NonceSize, 4));
            if (iterations < 1000 || iterations > 5_000_000)
                return false;

            var lengthBytes = new byte[4];
            if (ReadFull(input, lengthBytes) != 4)
                return false;

            var length = BinaryPrimitives.ReadInt32LittleEndian(lengthBytes);
            if (length <= 0)
                return true;

            var cipher = new byte[length];
            var tag = new byte[TagSize];
            if (ReadFull(input, cipher) != length || ReadFull(input, tag) != TagSize)
                return false;

            var key = Derive(password, salt, iterations);
            try
            {
                using var aes = new AesGcm(key, TagSize);
                var plain = new byte[length];
                aes.Decrypt(ChunkNonce(baseNonce, 0), cipher, tag, plain);
                cancellation.ThrowIfCancellationRequested();
                return true;
            }
            finally
            {
                CryptographicOperations.ZeroMemory(key);
            }
        }
        catch (CryptographicException)
        {
            return false;
        }
        catch (IOException)
        {
            return false;
        }
    }

    private static byte[] Derive(string password, byte[] salt, int iterations)
        => Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(password), salt, iterations, HashAlgorithmName.SHA256, 32);

    private static byte[] ChunkNonce(byte[] baseNonce, int index)
    {
        var nonce = new byte[NonceSize];
        Array.Copy(baseNonce, nonce, NonceSize);
        BinaryPrimitives.WriteInt32BigEndian(nonce.AsSpan(NonceSize - 4, 4), index);
        return nonce;
    }

    private static int ReadFull(Stream stream, byte[] buffer)
    {
        var total = 0;
        while (total < buffer.Length)
        {
            var read = stream.Read(buffer, total, buffer.Length - total);
            if (read <= 0)
                break;
            total += read;
        }

        return total;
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
        }
    }

    /// <summary>PBKDF2 迭代次数：fast / normal / strong。</summary>
    public static int IterationsOf(string stretch) => stretch.ToLowerInvariant() switch
    {
        "fast" => 50_000,
        "strong" => 300_000,
        _ => 120_000,
    };

    /// <summary>分块大小：1m / 4m。</summary>
    public static int ChunkOf(string chunks) => chunks.ToLowerInvariant() switch
    {
        "4m" => 4 * 1024 * 1024,
        _ => 1024 * 1024,
    };
}

/// <summary>
/// 统一表格渲染：同一批数据可按 txt / json / csv / md 输出，
/// 界面、命令行与导出文件共用一套列定义，避免三处各写一遍。
/// </summary>
internal static class ReportTable
{
    /// <summary>按格式渲染一张表。</summary>
    public static string Render(string title, IReadOnlyList<string> columns,
        IReadOnlyList<IReadOnlyDictionary<string, string>> rows, string format)
    {
        return format.ToLowerInvariant() switch
        {
            "json" => ToJson(title, columns, rows),
            "csv" => ToCsv(columns, rows),
            "md" => ToMarkdown(title, columns, rows),
            _ => ToText(title, columns, rows),
        };
    }

    private static string ToText(string title, IReadOnlyList<string> columns,
        IReadOnlyList<IReadOnlyDictionary<string, string>> rows)
    {
        var builder = new StringBuilder();
        builder.AppendLine(title);

        if (rows.Count == 0)
        {
            builder.Append("（无数据）");
            return builder.ToString();
        }

        var widths = new int[columns.Count];
        for (var i = 0; i < columns.Count; i++)
        {
            widths[i] = Width(columns[i]);
            foreach (var row in rows)
                widths[i] = Math.Max(widths[i], Width(Cell(row, columns[i])));
        }

        for (var i = 0; i < columns.Count; i++)
        {
            builder.Append(Pad(columns[i], widths[i]));
            builder.Append(i == columns.Count - 1 ? "" : "  ");
        }

        builder.AppendLine();
        for (var i = 0; i < columns.Count; i++)
        {
            builder.Append(new string('-', widths[i]));
            builder.Append(i == columns.Count - 1 ? "" : "  ");
        }

        builder.AppendLine();
        foreach (var row in rows)
        {
            for (var i = 0; i < columns.Count; i++)
            {
                builder.Append(Pad(Cell(row, columns[i]), widths[i]));
                builder.Append(i == columns.Count - 1 ? "" : "  ");
            }

            builder.AppendLine();
        }

        return builder.ToString().TrimEnd();
    }

    private static string ToMarkdown(string title, IReadOnlyList<string> columns,
        IReadOnlyList<IReadOnlyDictionary<string, string>> rows)
    {
        var builder = new StringBuilder();
        builder.Append("### ").AppendLine(title);
        builder.AppendLine();

        builder.Append("| ");
        builder.Append(string.Join(" | ", columns));
        builder.AppendLine(" |");

        builder.Append("|");
        foreach (var unused in columns)
            builder.Append(" --- |");
        builder.AppendLine();

        foreach (var row in rows)
        {
            builder.Append("| ");
            builder.Append(string.Join(" | ", columns.Select(c => Cell(row, c).Replace("|", "\\|"))));
            builder.AppendLine(" |");
        }

        return builder.ToString().TrimEnd();
    }

    private static string ToCsv(IReadOnlyList<string> columns,
        IReadOnlyList<IReadOnlyDictionary<string, string>> rows)
    {
        var builder = new StringBuilder();
        builder.AppendLine(string.Join(",", columns.Select(Quote)));
        foreach (var row in rows)
            builder.AppendLine(string.Join(",", columns.Select(c => Quote(Cell(row, c)))));
        return builder.ToString().TrimEnd();
    }

    private static string ToJson(string title, IReadOnlyList<string> columns,
        IReadOnlyList<IReadOnlyDictionary<string, string>> rows)
    {
        var array = new JsonArray();
        foreach (var row in rows)
        {
            var item = new JsonObject();
            foreach (var column in columns)
                item[column] = Cell(row, column);
            array.Add(item);
        }

        var payload = new JsonObject
        {
            ["title"] = title,
            ["count"] = rows.Count,
            ["rows"] = array,
        };

        return payload.ToJsonString(new JsonSerializerOptions { WriteIndented = false });
    }

    private static string Quote(string value)
        => value.Contains(',', StringComparison.Ordinal)
           || value.Contains('"', StringComparison.Ordinal)
           || value.Contains('\n', StringComparison.Ordinal)
            ? "\"" + value.Replace("\"", "\"\"", StringComparison.Ordinal) + "\""
            : value;

    private static string Cell(IReadOnlyDictionary<string, string> row, string column)
        => row.TryGetValue(column, out var value) ? value : "";

    private static int Width(string text)
    {
        var width = 0;
        foreach (var ch in text)
            width += ch > 0x2E80 ? 2 : 1;
        return width;
    }

    private static string Pad(string text, int width)
        => text + new string(' ', Math.Max(0, width - Width(text)));
}
