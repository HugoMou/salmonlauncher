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
using System.Diagnostics;
using System.Globalization;
using System.IO;
using SL.Core.Instances;

namespace SL.Core.Capabilities.Executors;

/// <summary>
/// 实例命名与标注执行器：重命名、图标、备注、标签三件套、打开目录、复制路径。
/// 标注数据统一落在实例目录的 meta/sl-instance-profile.json，随实例一起迁移、导出。
/// </summary>
public sealed class InstanceNamingCapabilities : IExecutor
{
    /// <inheritdoc />
    public string Group => "instances";

    /// <inheritdoc />
    public IEnumerable<CapabilityDescriptor> Describe()
    {
        yield return new CapabilityDescriptor(
            "inst.rename",
            Group,
            "重命名实例",
            "把实例目录与核心 jar 一并改名，改名后实例列表仍能识别。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("instanceId", true, "实例 id"),
                CapabilityParam.Text("newName", true, "新实例名"),
                CapabilityParam.Bool("keepCoreJar", true, "同步改名 versions/<实例名>.jar"),
                CapabilityParam.Choice("collision", new[] { "abort", "suffix" }, "abort", "同名目录已存在时"),
            });

        yield return new CapabilityDescriptor(
            "inst.setIcon",
            Group,
            "设置实例图标",
            "把图片登记为实例图标；embed 为真时复制进 meta/icon.<扩展名>，否则只记录原路径。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("instanceId", true, "实例 id"),
                CapabilityParam.Text("iconPath", true, "图片文件路径"),
                CapabilityParam.Bool("embed", true, "把图片复制进实例目录"),
                CapabilityParam.Choice("fit", new[] { "cover", "contain", "stretch" }, "cover", "界面填充方式"),
            });

        yield return new CapabilityDescriptor(
            "inst.noteSet",
            Group,
            "设置实例备注",
            "写入实例备注：profile 存进实例档案，readme 写到实例根目录的 SL-NOTE.txt。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("instanceId", true, "实例 id"),
                CapabilityParam.Text("note", true, "备注内容"),
                CapabilityParam.Bool("append", false, "追加而不是覆盖"),
                CapabilityParam.Choice("scope", new[] { "profile", "readme" }, "profile", "备注存放位置"),
            });

        yield return new CapabilityDescriptor(
            "inst.tagAdd",
            Group,
            "添加标签",
            "给实例打一个带命名空间的标签，便于分组筛选。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("instanceId", true, "实例 id"),
                CapabilityParam.Text("tag", true, "标签名"),
                CapabilityParam.Choice("namespace", new[] { "general", "version", "modpack", "custom" }, "general", "标签命名空间"),
                CapabilityParam.Bool("replaceNamespace", false, "先清空同命名空间的旧标签"),
            });

        yield return new CapabilityDescriptor(
            "inst.tagRemove",
            Group,
            "移除标签",
            "按名称移除实例标签，可限定命名空间。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("instanceId", true, "实例 id"),
                CapabilityParam.Text("tag", true, "标签名"),
                CapabilityParam.Choice("namespace", new[] { "any", "general", "version", "modpack", "custom" }, "any", "限定命名空间"),
                CapabilityParam.Bool("ignoreCase", true, "忽略大小写"),
            });

        yield return new CapabilityDescriptor(
            "inst.tagList",
            Group,
            "列出标签",
            "按命名空间筛选并排序输出实例标签。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("instanceId", true, "实例 id"),
                CapabilityParam.Choice("sort", new[] { "name", "added" }, "name", "排序方式"),
                CapabilityParam.Choice("filter", new[] { "all", "general", "version", "modpack", "custom" }, "all", "只看某个命名空间"),
            });

        yield return new CapabilityDescriptor(
            "inst.openFolder",
            Group,
            "打开实例目录",
            "用资源管理器打开实例下的指定目录，不写磁盘。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("instanceId", true, "实例 id"),
                CapabilityParam.Choice("target", new[] { "instance", "mods", "saves", "config", "logs", "backups" }, "instance", "要打开的目录"),
            });

        yield return new CapabilityDescriptor(
            "inst.copyPath",
            Group,
            "复制实例路径",
            "解析实例目录路径并按指定格式返回，供界面层写入剪贴板。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("instanceId", true, "实例 id"),
                CapabilityParam.Choice("target", new[] { "instance", "mods", "saves", "config", "logs", "backups" }, "instance", "要复制的目录"),
                CapabilityParam.Choice("format", new[] { "full", "relative", "uri" }, "full", "路径格式"),
            });
    }

    /// <inheritdoc />
    public Task<CapabilityResult> ExecuteAsync(CapabilityContext context)
    {
        var id = context.CapabilityId.ToLowerInvariant();
        try
        {
            return id switch
            {
                "inst.rename" => Task.FromResult(Rename(context)),
                "inst.seticon" => Task.FromResult(SetIcon(context)),
                "inst.noteset" => Task.FromResult(NoteSet(context)),
                "inst.tagadd" => Task.FromResult(TagAdd(context)),
                "inst.tagremove" => Task.FromResult(TagRemove(context)),
                "inst.taglist" => Task.FromResult(TagList(context)),
                "inst.openfolder" => Task.FromResult(OpenFolder(context)),
                "inst.copypath" => Task.FromResult(CopyPath(context)),
                _ => Task.FromResult(CapabilityResult.Fail("CAP_UNSUPPORTED", "未实现：" + context.CapabilityId)),
            };
        }
        catch (Exception ex)
        {
            return Task.FromResult(CapabilityResult.Fail("CAP_EXCEPTION", ex.Message));
        }
    }

    // ------------------------------------------------------------ 重命名

    private static CapabilityResult Rename(CapabilityContext context)
    {
        var instanceId = context.Get("instanceId");
        var newName = context.Get("newName").Trim();

        if (instanceId.Length == 0)
            return CapabilityResult.Fail("INST_NO_SOURCE", "缺少实例 id");
        if (newName.Length == 0)
            return CapabilityResult.Fail("INST_NO_NAME", "新实例名不能为空");
        if (newName.Length > 64)
            return CapabilityResult.Fail("INST_NAME_TOO_LONG", "实例名最长 64 个字符");
        if (newName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            return CapabilityResult.Fail("INST_NAME_INVALID", "实例名含有非法字符");
        if (newName is "." or "..")
            return CapabilityResult.Fail("INST_NAME_INVALID", "实例名不能是 . 或 ..");

        var sourceDir = InstanceRegistry.InstanceDirOf(instanceId);
        if (!Directory.Exists(sourceDir))
            return CapabilityResult.Fail("INST_NOT_FOUND", "实例不存在：" + instanceId);

        var targetDir = InstanceRegistry.InstanceDirOf(newName);
        if (string.Equals(Path.GetFullPath(sourceDir), Path.GetFullPath(targetDir), StringComparison.OrdinalIgnoreCase))
            return CapabilityResult.Fail("INST_SAME_NAME", "新名称与原名相同");

        if (Directory.Exists(targetDir))
        {
            if (!string.Equals(context.Get("collision", "abort"), "suffix", StringComparison.OrdinalIgnoreCase))
                return CapabilityResult.Fail("INST_NAME_TAKEN", "已存在同名实例：" + newName);

            newName = NextFreeName(newName);
            targetDir = InstanceRegistry.InstanceDirOf(newName);
        }

        if (context.DryRun)
            return CapabilityResult.Planned("将把实例 " + instanceId + " 重命名为 " + newName);

        try
        {
            Directory.Move(sourceDir, targetDir);

            // 实例列表按 versions/<实例名>.jar 识别实例，核心文件必须跟着改名。
            if (context.GetBool("keepCoreJar", true))
                RenameCoreJar(targetDir, instanceId, newName);

            return CapabilityResult.Success("已重命名为 " + newName, new[] { targetDir });
        }
        catch (Exception ex)
        {
            return CapabilityResult.Fail("INST_RENAME_FAILED", ex.Message);
        }
    }

    private static string NextFreeName(string baseName)
    {
        for (var i = 2; i < 1000; i++)
        {
            var candidate = baseName + "-" + i.ToString(CultureInfo.InvariantCulture);
            if (!Directory.Exists(InstanceRegistry.InstanceDirOf(candidate)))
                return candidate;
        }

        return baseName + "-" + Guid.NewGuid().ToString("N").Substring(0, 6);
    }

    private static void RenameCoreJar(string targetDir, string oldId, string newId)
    {
        var versions = Path.Combine(targetDir, "versions");
        if (!Directory.Exists(versions))
            return;

        var oldJar = Path.Combine(versions, oldId + ".jar");
        var newJar = Path.Combine(versions, newId + ".jar");
        if (!File.Exists(oldJar) || File.Exists(newJar))
            return;

        File.Move(oldJar, newJar);
    }

    // ------------------------------------------------------------ 图标

    private static CapabilityResult SetIcon(CapabilityContext context)
    {
        var instanceId = context.Get("instanceId");
        var iconPath = context.Get("iconPath");

        if (instanceId.Length == 0)
            return CapabilityResult.Fail("INST_NO_SOURCE", "缺少实例 id");
        if (iconPath.Length == 0)
            return CapabilityResult.Fail("INST_NO_ICON", "缺少图标文件路径");
        if (!File.Exists(iconPath))
            return CapabilityResult.Fail("INST_NO_ICON", "图标文件不存在：" + iconPath);
        if (!InstanceProfileStore.Exists(instanceId))
            return CapabilityResult.Fail("INST_NOT_FOUND", "实例不存在：" + instanceId);

        var ext = Path.GetExtension(iconPath).ToLowerInvariant();
        var allowed = new[] { ".png", ".jpg", ".jpeg", ".ico", ".webp", ".svg" };
        if (Array.IndexOf(allowed, ext) < 0)
            return CapabilityResult.Fail("INST_ICON_FORMAT", "图标格式仅支持 png/jpg/jpeg/ico/webp/svg");

        var embed = context.GetBool("embed", true);
        var fit = context.Get("fit", "cover");
        if (context.DryRun)
            return CapabilityResult.Planned("将把 " + Path.GetFileName(iconPath) + " 设为实例 " + instanceId + " 的图标（embed=" + embed + "）");

        try
        {
            var profile = InstanceProfileStore.Load(instanceId);
            var changed = new List<string>();

            if (embed)
            {
                var metaDir = Path.Combine(InstanceProfileStore.InstanceDirOf(instanceId), "meta");
                Directory.CreateDirectory(metaDir);
                var target = Path.Combine(metaDir, "icon" + ext);
                File.Copy(iconPath, target, overwrite: true);
                profile.IconPath = "meta/icon" + ext;
                changed.Add(target);
            }
            else
            {
                profile.IconPath = Path.GetFullPath(iconPath);
            }

            profile.IconEmbedded = embed;
            profile.IconFit = fit;
            InstanceProfileStore.Save(instanceId, profile);

            return CapabilityResult.Success("已设置实例图标（" + fit + "）", changed);
        }
        catch (Exception ex)
        {
            return CapabilityResult.Fail("INST_ICON_FAILED", ex.Message);
        }
    }

    // ------------------------------------------------------------ 备注

    private static CapabilityResult NoteSet(CapabilityContext context)
    {
        var instanceId = context.Get("instanceId");
        var note = context.Get("note");

        if (instanceId.Length == 0)
            return CapabilityResult.Fail("INST_NO_SOURCE", "缺少实例 id");
        if (note.Trim().Length == 0)
            return CapabilityResult.Fail("INST_NO_NOTE", "备注内容不能为空");
        if (!InstanceProfileStore.Exists(instanceId))
            return CapabilityResult.Fail("INST_NOT_FOUND", "实例不存在：" + instanceId);

        var append = context.GetBool("append", false);
        var scope = context.Get("scope", "profile");

        if (context.DryRun)
            return CapabilityResult.Planned("将把备注" + (append ? "追加" : "写入") + "到实例 " + instanceId + " 的 " + scope);

        try
        {
            if (string.Equals(scope, "readme", StringComparison.OrdinalIgnoreCase))
            {
                var readme = Path.Combine(InstanceProfileStore.InstanceDirOf(instanceId), "SL-NOTE.txt");
                var text = append && File.Exists(readme)
                    ? File.ReadAllText(readme).TrimEnd('\r', '\n') + Environment.NewLine + note + Environment.NewLine
                    : note + Environment.NewLine;
                File.WriteAllText(readme, text);
                return CapabilityResult.Success("备注已写入 SL-NOTE.txt", new[] { readme });
            }

            var profile = InstanceProfileStore.Load(instanceId);
            profile.Note = append && !string.IsNullOrEmpty(profile.Note)
                ? profile.Note + Environment.NewLine + note
                : note;
            InstanceProfileStore.Save(instanceId, profile);

            return CapabilityResult.Success("备注已写入实例档案", new[] { InstanceProfileStore.PathOf(instanceId) });
        }
        catch (Exception ex)
        {
            return CapabilityResult.Fail("INST_NOTE_FAILED", ex.Message);
        }
    }

    // ------------------------------------------------------------ 标签

    private static CapabilityResult TagAdd(CapabilityContext context)
    {
        var instanceId = context.Get("instanceId");
        var tag = context.Get("tag").Trim();
        var space = context.Get("namespace", "general");

        if (instanceId.Length == 0)
            return CapabilityResult.Fail("INST_NO_SOURCE", "缺少实例 id");
        if (tag.Length == 0)
            return CapabilityResult.Fail("INST_NO_TAG", "标签名不能为空");
        if (tag.Length > 32)
            return CapabilityResult.Fail("INST_TAG_TOO_LONG", "标签名最长 32 个字符");
        if (!InstanceProfileStore.Exists(instanceId))
            return CapabilityResult.Fail("INST_NOT_FOUND", "实例不存在：" + instanceId);

        if (context.DryRun)
            return CapabilityResult.Planned("将给实例 " + instanceId + " 添加标签 " + space + ":" + tag);

        try
        {
            var profile = InstanceProfileStore.Load(instanceId);
            var tags = new List<InstanceTag>();
            var replace = context.GetBool("replaceNamespace", false);

            foreach (var existing in profile.Tags)
            {
                if (replace && string.Equals(existing.Namespace, space, StringComparison.OrdinalIgnoreCase))
                    continue;
                tags.Add(existing);
            }

            var existed = tags.Exists(t => SameTag(t, space, tag));
            if (!existed)
                tags.Add(new InstanceTag { Namespace = space, Name = tag, AddedAt = DateTimeOffset.Now });

            profile.Tags = tags;
            InstanceProfileStore.Save(instanceId, profile);

            return CapabilityResult.Success(
                existed ? "标签已存在：" + space + ":" + tag : "已添加标签 " + space + ":" + tag,
                new[] { InstanceProfileStore.PathOf(instanceId) });
        }
        catch (Exception ex)
        {
            return CapabilityResult.Fail("INST_TAG_FAILED", ex.Message);
        }
    }

    private static CapabilityResult TagRemove(CapabilityContext context)
    {
        var instanceId = context.Get("instanceId");
        var tag = context.Get("tag").Trim();
        var space = context.Get("namespace", "any");

        if (instanceId.Length == 0)
            return CapabilityResult.Fail("INST_NO_SOURCE", "缺少实例 id");
        if (tag.Length == 0)
            return CapabilityResult.Fail("INST_NO_TAG", "标签名不能为空");
        if (!InstanceProfileStore.Exists(instanceId))
            return CapabilityResult.Fail("INST_NOT_FOUND", "实例不存在：" + instanceId);

        if (context.DryRun)
            return CapabilityResult.Planned("将从实例 " + instanceId + " 移除标签 " + space + ":" + tag);

        try
        {
            var profile = InstanceProfileStore.Load(instanceId);
            var comparison = context.GetBool("ignoreCase", true)
                ? StringComparison.OrdinalIgnoreCase
                : StringComparison.Ordinal;

            var kept = new List<InstanceTag>();
            var removed = 0;

            foreach (var existing in profile.Tags)
            {
                var spaceHit = string.Equals(space, "any", StringComparison.OrdinalIgnoreCase)
                              || string.Equals(existing.Namespace, space, StringComparison.OrdinalIgnoreCase);
                if (spaceHit && string.Equals(existing.Name, tag, comparison))
                {
                    removed++;
                    continue;
                }

                kept.Add(existing);
            }

            if (removed == 0)
                return CapabilityResult.Fail("INST_TAG_MISSING", "没有找到标签：" + space + ":" + tag);

            profile.Tags = kept;
            InstanceProfileStore.Save(instanceId, profile);

            return CapabilityResult.Success("已移除 " + removed + " 个标签", new[] { InstanceProfileStore.PathOf(instanceId) });
        }
        catch (Exception ex)
        {
            return CapabilityResult.Fail("INST_TAG_FAILED", ex.Message);
        }
    }

    private static CapabilityResult TagList(CapabilityContext context)
    {
        var instanceId = context.Get("instanceId");
        if (instanceId.Length == 0)
            return CapabilityResult.Fail("INST_NO_SOURCE", "缺少实例 id");
        if (!InstanceProfileStore.Exists(instanceId))
            return CapabilityResult.Fail("INST_NOT_FOUND", "实例不存在：" + instanceId);

        if (context.DryRun)
            return CapabilityResult.Planned("将列出实例 " + instanceId + " 的标签（sort=" + context.Get("sort", "name") + "）");

        var profile = InstanceProfileStore.Load(instanceId);
        var filter = context.Get("filter", "all");
        var sort = context.Get("sort", "name");

        var tags = profile.Tags
            .Where(t => string.Equals(filter, "all", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(t.Namespace, filter, StringComparison.OrdinalIgnoreCase))
            .ToList();

        if (tags.Count == 0)
            return CapabilityResult.Success("没有标签（筛选：" + filter + "）");

        tags = string.Equals(sort, "added", StringComparison.OrdinalIgnoreCase)
            ? tags.OrderByDescending(t => t.AddedAt).ToList()
            : tags.OrderBy(t => t.Namespace, StringComparer.OrdinalIgnoreCase)
                  .ThenBy(t => t.Name, StringComparer.OrdinalIgnoreCase)
                  .ToList();

        var text = string.Join("、", tags.Select(t => t.Namespace + ":" + t.Name));
        return CapabilityResult.Success("共 " + tags.Count + " 个标签：" + text);
    }

    private static bool SameTag(InstanceTag tag, string space, string name)
        => string.Equals(tag.Namespace, space, StringComparison.OrdinalIgnoreCase)
           && string.Equals(tag.Name, name, StringComparison.OrdinalIgnoreCase);

    // ------------------------------------------------------------ 目录与路径

    private static CapabilityResult OpenFolder(CapabilityContext context)
    {
        var instanceId = context.Get("instanceId");
        if (instanceId.Length == 0)
            return CapabilityResult.Fail("INST_NO_SOURCE", "缺少实例 id");
        if (!InstanceProfileStore.Exists(instanceId))
            return CapabilityResult.Fail("INST_NOT_FOUND", "实例不存在：" + instanceId);

        var target = context.Get("target", "instance");
        var path = InstanceFiles.Resolve(InstanceProfileStore.InstanceDirOf(instanceId), target);
        if (path is null)
            return CapabilityResult.Fail("INST_BAD_TARGET", "未知的目录目标：" + target);
        if (!Directory.Exists(path))
            return CapabilityResult.Fail("INST_NO_DIR", "目录还不存在：" + path);

        if (context.DryRun)
            return CapabilityResult.Planned("将打开目录 " + path);

        try
        {
            var start = new ProcessStartInfo
            {
                FileName = "explorer.exe",
                Arguments = "\"" + path + "\"",
                UseShellExecute = true,
            };
            Process.Start(start);
            return CapabilityResult.Success("已打开 " + path);
        }
        catch (Exception ex)
        {
            return CapabilityResult.Fail("INST_OPEN_FAILED", ex.Message);
        }
    }

    private static CapabilityResult CopyPath(CapabilityContext context)
    {
        var instanceId = context.Get("instanceId");
        if (instanceId.Length == 0)
            return CapabilityResult.Fail("INST_NO_SOURCE", "缺少实例 id");
        if (!InstanceProfileStore.Exists(instanceId))
            return CapabilityResult.Fail("INST_NOT_FOUND", "实例不存在：" + instanceId);

        var target = context.Get("target", "instance");
        var path = InstanceFiles.Resolve(InstanceProfileStore.InstanceDirOf(instanceId), target);
        if (path is null)
            return CapabilityResult.Fail("INST_BAD_TARGET", "未知的目录目标：" + target);

        var format = context.Get("format", "full");
        string text;
        try
        {
            text = format switch
            {
                "relative" => Path.GetRelativePath(Boot.Runtime.Root, path),
                "uri" => new Uri(path).AbsoluteUri,
                _ => Path.GetFullPath(path),
            };
        }
        catch (Exception ex)
        {
            return CapabilityResult.Fail("INST_PATH_FAILED", ex.Message);
        }

        if (context.DryRun)
            return CapabilityResult.Planned("将复制路径 " + text);

        // 剪贴板由界面层负责写入；这里只把结果路径交出去，避免 Core 依赖平台 UI。
        return CapabilityResult.Success("路径：" + text);
    }
}

/// <summary>实例档案里的一个标签。</summary>
internal sealed class InstanceTag
{
    /// <summary>命名空间：general / version / modpack / custom。</summary>
    public string Namespace { get; set; } = "general";

    /// <summary>标签名。</summary>
    public string Name { get; set; } = "";

    /// <summary>添加时间。</summary>
    public DateTimeOffset AddedAt { get; set; }
}

/// <summary>实例档案：备注、图标、标签，以及后续的启动参数档位。</summary>
internal sealed class InstanceProfile
{
    /// <summary>备注。</summary>
    public string? Note { get; set; }

    /// <summary>图标路径（embed 时为实例内相对路径）。</summary>
    public string? IconPath { get; set; }

    /// <summary>图标填充方式。</summary>
    public string? IconFit { get; set; }

    /// <summary>图标是否已复制进实例目录。</summary>
    public bool IconEmbedded { get; set; }

    /// <summary>标签列表。</summary>
    public List<InstanceTag> Tags { get; set; } = new();

    /// <summary>内存档位（MB），0 表示未设置。</summary>
    public int MemoryMb { get; set; }

    /// <summary>窗口预设。</summary>
    public string? WindowPreset { get; set; }

    /// <summary>是否把窗口居中。</summary>
    public bool WindowCenter { get; set; } = true;

    /// <summary>JVM 参数模板。</summary>
    public string? JvmTemplate { get; set; }

    /// <summary>垃圾回收器选择。</summary>
    public string? JvmGc { get; set; }

    /// <summary>是否输出 GC 日志。</summary>
    public bool JvmPrintGc { get; set; } = true;

    /// <summary>上次生成的 JVM 参数。</summary>
    public List<string> JvmArguments { get; set; } = new();

    /// <summary>环境变量覆盖。</summary>
    public Dictionary<string, string> Environment { get; set; } = new();

    /// <summary>环境变量覆盖作用域。</summary>
    public string? EnvScope { get; set; }

    /// <summary>最后更新时间。</summary>
    public DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>实例档案的读写：统一落盘到实例目录的 meta/sl-instance-profile.json。</summary>
internal static class InstanceProfileStore
{
    /// <summary>档案文件名。</summary>
    public const string FileName = "sl-instance-profile.json";

    /// <summary>实例目录。</summary>
    public static string InstanceDirOf(string instanceId) => InstanceRegistry.InstanceDirOf(instanceId);

    /// <summary>实例是否存在于磁盘。</summary>
    public static bool Exists(string instanceId)
        => instanceId.Length > 0 && Directory.Exists(InstanceDirOf(instanceId));

    /// <summary>档案文件路径。</summary>
    public static string PathOf(string instanceId)
        => Path.Combine(InstanceDirOf(instanceId), "meta", FileName);

    /// <summary>读取档案；缺失或损坏时返回默认档案（不抛异常）。</summary>
    public static InstanceProfile Load(string instanceId)
    {
        var profile = SL.Data.Storage.AtomicJsonFile.Load<InstanceProfile>(PathOf(instanceId));
        if (profile.Tags is null)
            profile.Tags = new List<InstanceTag>();
        if (profile.JvmArguments is null)
            profile.JvmArguments = new List<string>();
        if (profile.Environment is null)
            profile.Environment = new Dictionary<string, string>();
        return profile;
    }

    /// <summary>写回档案（原子替换，写失败不会留下半个文件）。</summary>
    public static void Save(string instanceId, InstanceProfile profile)
    {
        profile.UpdatedAt = DateTimeOffset.Now;
        SL.Data.Storage.AtomicJsonFile.Save(PathOf(instanceId), profile);
    }
}

/// <summary>实例目录内的小工具：目标解析、体积统计、大小格式化。</summary>
internal static class InstanceFiles
{
    /// <summary>把界面给的目标选项解析成实例内的目录；未知选项返回 null。</summary>
    public static string? Resolve(string instanceDir, string target) => target.ToLowerInvariant() switch
    {
        "instance" => instanceDir,
        "mods" => Path.Combine(instanceDir, "mods"),
        "saves" => Path.Combine(instanceDir, "saves"),
        "config" => Path.Combine(instanceDir, "config"),
        "logs" => Path.Combine(instanceDir, "logs"),
        "backups" => Path.Combine(instanceDir, "backups"),
        _ => null,
    };

    /// <summary>递归统计目录占用字节数；读不到的文件直接跳过。</summary>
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
                    // 文件刚好被删除或占用：不计入，不影响整体统计。
                }
                catch (UnauthorizedAccessException)
                {
                    // 无权限的文件跳过。
                }
            }
        }
        catch (IOException)
        {
            // 目录在遍历过程中消失：返回已统计到的部分。
        }
        catch (UnauthorizedAccessException)
        {
        }

        return total;
    }

    /// <summary>把字节数格式化成 1.23 GB 这类字符串。</summary>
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

    /// <summary>删除目录并返回释放的字节数；目录不存在时返回 0。</summary>
    public static long DeleteTree(string dir)
    {
        if (!Directory.Exists(dir))
            return 0;

        var size = DirectorySize(dir);
        Directory.Delete(dir, recursive: true);
        return size;
    }
}
