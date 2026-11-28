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
using System.IO.Compression;
using System.Text;

namespace SL.Core.Capabilities.Executors;

/// <summary>
/// 存档备份执行器：快照、还原、删除、克隆、导出、导入、快照清单与快照比对。
/// 写入前一律先校验；DryRun 只返回计划，不落盘。
/// </summary>
public sealed partial class WorldBackupCapabilities : IExecutor
{
    /// <inheritdoc />
    public string Group => "worlds";

    /// <inheritdoc />
    public IEnumerable<CapabilityDescriptor> Describe()
    {
        yield return new CapabilityDescriptor(
            "world.backup",
            Group,
            "备份存档",
            "把单个存档按选择的范围打成 zip / tar / 目录快照，落在实例的 backups/worlds 下，可选写 SHA-256 校验文件。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("worldName", true, "存档目录名"),
                CapabilityParam.Text("instanceId", false, "实例 id（留空取最近安装的实例）"),
                CapabilityParam.Choice("compress", new[] { "none", "zip", "tar" }, "zip", "打包方式：目录快照 / zip / tar"),
                CapabilityParam.Bool("includeLevelDat", true, "包含 level.dat"),
                CapabilityParam.Bool("includePlayerData", true, "包含 playerdata、stats、advancements"),
                CapabilityParam.Bool("includeRegionFiles", true, "包含 region 与 DIM* 下的区域文件"),
                CapabilityParam.Bool("includeIcons", true, "包含 icon.png"),
                CapabilityParam.Choice("verify", new[] { "sha256", "none" }, "sha256", "是否写校验文件"),
            });

        yield return new CapabilityDescriptor(
            "world.restore",
            Group,
            "还原存档",
            "从快照或归档还原单个存档；可先把现有目录整份挪进 backups/worlds，按冲突策略合并，并可按归档裁剪多余文件。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("worldName", false, "目标存档名（留空用归档文件名推断）"),
                CapabilityParam.Text("instanceId", false, "实例 id（留空取最近安装的实例）"),
                CapabilityParam.Text("archive", false, "快照或归档路径（留空取最新快照）"),
                CapabilityParam.Choice("overwrite", new[] { "skip", "replace", "rename" }, "replace", "同名文件的处理方式"),
                CapabilityParam.Bool("backupCurrent", true, "还原前把现有存档整份挪进备份目录"),
                CapabilityParam.Choice("verify", new[] { "sha256", "none" }, "sha256", "有校验文件时是否先校验"),
                CapabilityParam.Choice("target", new[] { "world", "new-world" }, "world", "还原到现有存档还是新建存档"),
                CapabilityParam.Bool("pruneExtra", false, "删掉归档里没有的文件"),
            });

        yield return new CapabilityDescriptor(
            "world.delete",
            Group,
            "删除存档",
            "默认挪进实例回收站（trash/worlds），也可以直接永久删除；支持删除前自动备份与严格确认。",
            CapabilityRisk.Destructive,
            new[]
            {
                CapabilityParam.Text("worldName", true, "存档目录名"),
                CapabilityParam.Text("instanceId", false, "实例 id（留空取最近安装的实例）"),
                CapabilityParam.Text("confirmName", false, "严格确认时需原样再输一次存档名"),
                CapabilityParam.Choice("trash", new[] { "move", "permanent" }, "move", "挪进回收站或永久删除"),
                CapabilityParam.Bool("backupFirst", true, "删除前先打一份快照"),
                CapabilityParam.Bool("includePlayerData", true, "备份时带上玩家数据"),
                CapabilityParam.Bool("includeIcons", true, "备份时带上 icon.png"),
                CapabilityParam.Choice("confirm", new[] { "standard", "strict" }, "standard", "确认强度"),
                CapabilityParam.Choice("format", new[] { "txt", "json" }, "txt", "结果格式"),
            });

        yield return new CapabilityDescriptor(
            "world.clone",
            Group,
            "克隆存档",
            "把一份存档复制成新存档，可选择不带玩家数据与图标，并给显示名加上副本后缀，避免两份同名存档混淆。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("worldName", true, "源存档目录名"),
                CapabilityParam.Text("newName", false, "新存档名（留空自动生成 -copyN）"),
                CapabilityParam.Text("instanceId", false, "实例 id（留空取最近安装的实例）"),
                CapabilityParam.Bool("copyPlayerData", true, "复制玩家数据"),
                CapabilityParam.Bool("copyIcon", true, "复制 icon.png"),
                CapabilityParam.Bool("copyStats", true, "复制 stats 与 advancements"),
                CapabilityParam.Bool("resetLevelName", true, "显示名后追加「（副本）」"),
                CapabilityParam.Choice("overwrite", new[] { "skip", "replace", "rename" }, "rename", "目标已存在时的处理方式"),
                CapabilityParam.Choice("verify", new[] { "sha256", "none" }, "sha256", "复制后是否比对指纹"),
            });

        yield return new CapabilityDescriptor(
            "world.export",
            Group,
            "导出存档",
            "把存档导出成 zip / tar / 目录到实例的 backups/exports（或指定目录），方便发给朋友或换机。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("worldName", true, "存档目录名"),
                CapabilityParam.Text("instanceId", false, "实例 id（留空取最近安装的实例）"),
                CapabilityParam.Text("exportDir", false, "导出目录（留空用 backups/exports）"),
                CapabilityParam.Choice("format", new[] { "zip", "tar", "folder" }, "zip", "导出格式"),
                CapabilityParam.Bool("includeLevelDat", true, "包含 level.dat"),
                CapabilityParam.Bool("includePlayerData", true, "包含玩家数据"),
                CapabilityParam.Bool("includeRegion", true, "包含区域文件"),
                CapabilityParam.Bool("includeIcons", true, "包含图标"),
                CapabilityParam.Choice("verify", new[] { "sha256", "none" }, "sha256", "是否写校验文件"),
            });

        yield return new CapabilityDescriptor(
            "world.import",
            Group,
            "导入存档",
            "把 zip / tar / 目录导入实例的 saves；自动剥掉多余的根目录、清洗非法字符、校验 level.dat。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("source", true, "归档文件或存档目录路径"),
                CapabilityParam.Text("instanceId", false, "实例 id（留空取最近安装的实例）"),
                CapabilityParam.Text("worldName", false, "导入后的存档名（留空用来源名）"),
                CapabilityParam.Choice("overwrite", new[] { "skip", "replace", "rename" }, "rename", "目标已存在时的处理方式"),
                CapabilityParam.Choice("verify", new[] { "sha256", "none" }, "sha256", "有校验文件时是否先校验"),
                CapabilityParam.Bool("sanitizeName", true, "清洗存档名里的非法字符"),
                CapabilityParam.Bool("includePlayerData", true, "导入时带上玩家数据"),
                CapabilityParam.Choice("conflictName", new[] { "use-source", "rename" }, "rename", "命名冲突时沿用来源名或自动改名"),
                CapabilityParam.Choice("format", new[] { "txt", "json" }, "txt", "结果格式"),
            });

        yield return new CapabilityDescriptor(
            "world.snapshotList",
            Group,
            "列出存档快照",
            "列出 backups/worlds 下的快照（zip、tar 或目录），可查体积、创建时间、校验文件与距今时长。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id（留空取最近安装的实例）"),
                CapabilityParam.Choice("scope", new[] { "instance", "all" }, "instance", "只查单个实例或全部实例"),
                CapabilityParam.Choice("format", new[] { "txt", "json", "csv" }, "txt", "输出格式"),
                CapabilityParam.Choice("sort", new[] { "recent", "size", "name" }, "recent", "排序依据"),
                CapabilityParam.Bool("includeHash", false, "计算并显示快照的 SHA-256"),
                CapabilityParam.Bool("includeAge", true, "显示距今时长"),
            });

        yield return new CapabilityDescriptor(
            "world.snapshotDiff",
            Group,
            "比对快照差异",
            "把快照条目与当前存档逐文件比对，列出新增、缺失、大小变化，并可比对 level.dat 的关键字段。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("worldName", true, "存档目录名"),
                CapabilityParam.Text("instanceId", false, "实例 id（留空取最近安装的实例）"),
                CapabilityParam.Text("archive", false, "快照路径（留空取最新快照）"),
                CapabilityParam.Choice("compare", new[] { "files", "levelDat", "both" }, "both", "比对范围"),
                CapabilityParam.Choice("format", new[] { "txt", "json", "md" }, "txt", "输出格式"),
                CapabilityParam.Bool("includeHashes", true, "同体积文件再比对 SHA-256"),
                CapabilityParam.Bool("ignoreIcons", true, "忽略 icon.png 的差异"),
                CapabilityParam.Bool("deepScan", true, "连 DIM* 维度目录一起比对"),
            });
yield return new CapabilityDescriptor(
            "world.snapshotList",
            Group,
            "快照列表",
            "列出存档的所有历史快照。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Text("worldName", true, "存档名称"),
                CapabilityParam.Choice("format", new[] { "txt", "json", "csv" }, "txt", "输出格式"),
            });

        yield return new CapabilityDescriptor(
            "world.snapshotDiff",
            Group,
            "快照差异",
            "对比两个快照的文件/体积/实体/方块实体差异。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Text("worldName", true, "存档名称"),
                CapabilityParam.Text("snapshot1", true, "第一个快照时间戳"),
                CapabilityParam.Text("snapshot2", true, "第二个快照时间戳"),
                CapabilityParam.Choice("mode", new[] { "files", "entities", "blocks", "all" }, "all", "对比维度"),
            });

        yield return new CapabilityDescriptor(
            "world.validateLevelDat",
            Group,
            "校验 level.dat",
            "校验 level.dat 格式、版本、Data/Player/ChunkSections 完整性。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Text("worldName", true, "存档名称"),
                CapabilityParam.Choice("mode", new[] { "basic", "strict" }, "basic", "校验深度"),
            });

        yield return new CapabilityDescriptor(
            "world.summary",
            Group,
            "存档摘要",
            "输出存档的关键信息：版本、游戏模式、难度、生成时间、玩家数、实体数、区块数、体积。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Text("worldName", true, "存档名称"),
                CapabilityParam.Choice("format", new[] { "txt", "json", "md" }, "txt", "输出格式"),
            });
yield return new CapabilityDescriptor(
            "world.snapshotList",
            Group,
            "快照列表",
            "列出存档的所有历史快照。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Text("worldName", true, "存档名称"),
                CapabilityParam.Choice("format", new[] { "txt", "json", "csv" }, "txt", "输出格式"),
            });

        yield return new CapabilityDescriptor(
            "world.snapshotDiff",
            Group,
            "快照差异",
            "对比两个快照的文件/体积/实体/方块实体差异。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Text("worldName", true, "存档名称"),
                CapabilityParam.Text("snapshot1", true, "第一个快照时间戳"),
                CapabilityParam.Text("snapshot2", true, "第二个快照时间戳"),
                CapabilityParam.Choice("mode", new[] { "files", "entities", "blocks", "all" }, "all", "对比维度"),
            });

        yield return new CapabilityDescriptor(
            "world.validateLevelDat",
            Group,
            "校验 level.dat",
            "校验 level.dat 格式、版本、Data/Player/ChunkSections 完整性。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Text("worldName", true, "存档名称"),
                CapabilityParam.Choice("mode", new[] { "basic", "strict" }, "basic", "校验深度"),
            });

        yield return new CapabilityDescriptor(
            "world.summary",
            Group,
            "存档摘要",
            "输出存档的关键信息：版本、游戏模式、难度、生成时间、玩家数、实体数、区块数、体积。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Text("worldName", true, "存档名称"),
                CapabilityParam.Choice("format", new[] { "txt", "json", "md" }, "txt", "输出格式"),
            });
yield return new CapabilityDescriptor(
            "world.backupCreate",
            Group,
            "创建存档备份",
            "把指定存档打包备份。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Text("worldName", true, "存档名称"),
                CapabilityParam.Choice("format", new[] { "zip", "tar.gz", "tar.zst" }, "zip", "压缩格式"),
                CapabilityParam.Choice("verify", new[] { "sha256", "md5", "none" }, "sha256", "校验方式"),
                CapabilityParam.Integer("level", "6", "压缩级别 1-22"),
            });

        yield return new CapabilityDescriptor(
            "world.backupList",
            Group,
            "列出存档备份",
            "列出指定存档的所有备份。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Text("worldName", true, "存档名称"),
                CapabilityParam.Choice("sort", new[] { "date", "size", "name" }, "date", "排序依据"),
                CapabilityParam.Choice("order", new[] { "asc", "desc" }, "desc", "升序/降序"),
                CapabilityParam.Choice("format", new[] { "txt", "json", "csv" }, "txt", "输出格式"),
            });

        yield return new CapabilityDescriptor(
            "world.backupRestore",
            Group,
            "恢复存档备份",
            "从备份文件恢复存档。",
            CapabilityRisk.Destructive,
            new[]
            {
                CapabilityParam.Text("backupPath", true, "备份文件路径"),
                CapabilityParam.Text("targetWorldName", false, "目标存档名，留空用原名"),
                CapabilityParam.Choice("mode", new[] { "merge", "replace" }, "replace", "恢复模式"),
                CapabilityParam.Bool("verify", true, "恢复前校验"),
            });

        yield return new CapabilityDescriptor(
            "world.backupDelete",
            Group,
            "删除存档备份",
            "删除指定的存档备份。",
            CapabilityRisk.Destructive,
            new[]
            {
                CapabilityParam.Text("backupPath", true, "备份文件路径"),
                CapabilityParam.Bool("force", false, "不再二次确认"),
            });

        yield return new CapabilityDescriptor(
            "world.snapshotCreate",
            Group,
            "创建快照",
            "创建存档的增量快照（硬链接/副本）。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Text("worldName", true, "存档名称"),
                CapabilityParam.Text("snapshotName", true, "快照名称"),
                CapabilityParam.Choice("mode", new[] { "hardlink", "copy" }, "hardlink", "快照方式"),
            });

        yield return new CapabilityDescriptor(
            "world.snapshotList",
            Group,
            "列出快照",
            "列出存档的所有快照。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Text("worldName", true, "存档名称"),
                CapabilityParam.Choice("format", new[] { "txt", "json", "csv" }, "txt", "输出格式"),
            });

        yield return new CapabilityDescriptor(
            "world.snapshotRestore",
            Group,
            "恢复快照",
            "恢复到指定快照。",
            CapabilityRisk.Destructive,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Text("worldName", true, "存档名称"),
                CapabilityParam.Text("snapshotName", true, "快照名称"),
                CapabilityParam.Bool("verify", true, "恢复前校验"),
            });

        yield return new CapabilityDescriptor(
            "world.snapshotDelete",
            Group,
            "删除快照",
            "删除指定快照。",
            CapabilityRisk.Destructive,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Text("worldName", true, "存档名称"),
                CapabilityParam.Text("snapshotName", true, "快照名称"),
                CapabilityParam.Bool("force", false, "不再二次确认"),
            });

        yield return new CapabilityDescriptor(
            "world.snapshotDiff",
            Group,
            "快照差异",
            "对比两个快照的差异。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Text("worldName", true, "存档名称"),
                CapabilityParam.Text("snapshot1", true, "第一个快照"),
                CapabilityParam.Text("snapshot2", true, "第二个快照"),
                CapabilityParam.Choice("mode", new[] { "files", "entities", "blocks", "all" }, "all", "对比维度"),
            });

        yield return new CapabilityDescriptor(
            "world.validateLevelDat",
            Group,
            "校验 level.dat",
            "校验 level.dat 格式、版本、Data/Player/ChunkSections 完整性。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Text("worldName", true, "存档名称"),
                CapabilityParam.Choice("mode", new[] { "basic", "strict", "deep" }, "basic", "校验深度"),
                CapabilityParam.Choice("format", new[] { "txt", "json", "csv" }, "txt", "输出格式"),
            });

        yield return new CapabilityDescriptor(
            "world.validateRegionFiles",
            Group,
            "校验区域文件",
            "校验 .mca 区域文件的完整性。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Text("worldName", true, "存档名称"),
                CapabilityParam.Choice("mode", new[] { "quick", "full" }, "quick", "校验深度"),
                CapabilityParam.Choice("format", new[] { "txt", "json", "csv" }, "txt", "输出格式"),
            });

        yield return new CapabilityDescriptor(
            "world.summary",
            Group,
            "存档摘要",
            "输出存档的关键信息。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Text("worldName", true, "存档名称"),
                CapabilityParam.Choice("format", new[] { "txt", "json", "md", "csv" }, "txt", "输出格式"),
            });

        yield return new CapabilityDescriptor(
            "world.export",
            Group,
            "导出存档",
            "把存档导出为 zip/文件夹。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Text("worldName", true, "存档名称"),
                CapabilityParam.Choice("format", new[] { "zip", "folder" }, "zip", "导出格式"),
                CapabilityParam.Text("targetPath", true, "目标路径"),
            });

        yield return new CapabilityDescriptor(
            "world.import",
            Group,
            "导入存档",
            "从 zip/文件夹导入存档。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Text("sourcePath", true, "源路径"),
                CapabilityParam.Text("worldName", true, "新存档名称"),
                CapabilityParam.Choice("overwrite", new[] { "skip", "replace", "rename" }, "skip", "同名处理"),
            });

        yield return new CapabilityDescriptor(
            "world.clone",
            Group,
            "克隆存档",
            "在同一实例或跨实例克隆存档。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("sourceInstanceId", false, "源实例 id"),
                CapabilityParam.Text("sourceWorldName", true, "源存档名"),
                CapabilityParam.Text("targetInstanceId", false, "目标实例 id"),
                CapabilityParam.Text("targetWorldName", true, "目标存档名"),
                CapabilityParam.Choice("overwrite", new[] { "skip", "replace" }, "skip", "同名处理"),
            });

        yield return new CapabilityDescriptor(
            "world.delete",
            Group,
            "删除存档",
            "永久删除存档。",
            CapabilityRisk.Destructive,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Text("worldName", true, "存档名称"),
                CapabilityParam.Bool("force", false, "不再二次确认"),
                CapabilityParam.Bool("trash", true, "移入回收站"),
            });

        yield return new CapabilityDescriptor(
            "world.pruneBackups",
            Group,
            "清理过期备份",
            "按保留策略清理存档备份。",
            CapabilityRisk.Destructive,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Text("worldName", true, "存档名称"),
                CapabilityParam.Choice("keep", new[] { "keep3", "keep7", "keep14", "keep30", "keepAll" }, "keep7", "保留策略"),
                CapabilityParam.Bool("dryRun", true, "只预览不删除"),
            });

        yield return new CapabilityDescriptor(
            "world.scheduleBackup",
            Group,
            "设置定时备份",
            "为存档设置定时备份。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Text("worldName", true, "存档名称"),
                CapabilityParam.Choice("interval", new[] { "1h", "6h", "12h", "daily", "weekly" }, "daily", "备份间隔"),
                CapabilityParam.Integer("keep", "7", "保留份数"),
                CapabilityParam.Choice("format", new[] { "zip", "tar.gz" }, "zip", "压缩格式"),
            });
    }

    /// <inheritdoc />
    public Task<CapabilityResult> ExecuteAsync(CapabilityContext context)
    {
        try
        {
            return context.CapabilityId.ToLowerInvariant() switch
            {
                "world.backup" => Task.FromResult(Backup(context)),
                "world.restore" => Task.FromResult(Restore(context)),
                "world.delete" => Task.FromResult(Delete(context)),
                "world.clone" => Task.FromResult(Clone(context)),
                "world.export" => Task.FromResult(Export(context)),
                "world.import" => Task.FromResult(Import(context)),
                "world.snapshotlist" => Task.FromResult(SnapshotList(context)),
                "world.snapshotdiff" => Task.FromResult(SnapshotDiff(context)),
            "world.backuplist" => Task.FromResult(BackupList(context)),
            "world.backupcreate" => Task.FromResult(Backup(context)),
            "world.backuprestore" => Task.FromResult(Restore(context)),
            "world.backupdelete" => Task.FromResult(BackupDelete(context)),
            "world.prunebackups" => Task.FromResult(PruneBackups(context)),
            "world.snapshotcreate" => Task.FromResult(SnapshotCreate(context)),
            "world.snapshotrestore" => Task.FromResult(SnapshotRestore(context)),
            "world.snapshotdelete" => Task.FromResult(SnapshotDelete(context)),
            "world.schedulebackup" => Task.FromResult(ScheduleBackup(context)),
            "world.summary" => Task.FromResult(Summary(context)),
            "world.validateleveldat" => Task.FromResult(ValidateLevelDat(context)),
            "world.validateregionfiles" => Task.FromResult(ValidateRegionFiles(context)),
                _ => Task.FromResult(CapabilityResult.Fail("CAP_UNSUPPORTED", "未实现：" + context.CapabilityId)),
            };
        }
        catch (Exception ex)
        {
            return Task.FromResult(CapabilityResult.Fail("WORLD_EXCEPTION", ex.Message));
        }
    }

    // ------------------------------------------------------------ world.backup

    private static CapabilityResult Backup(CapabilityContext context)
    {
        var worldName = context.Get("worldName");
        var compress = context.Get("compress", "zip").ToLowerInvariant();
        var includeIcons = context.GetBool("includeIcons", true);
        var verify = context.Get("verify", "sha256").ToLowerInvariant();

        var include = new WorldInclude(
            LevelDat: context.GetBool("includeLevelDat", true),
            PlayerData: context.GetBool("includePlayerData", true),
            Region: context.GetBool("includeRegionFiles", true),
            Icon: includeIcons,
            DataPacks: true,
            SessionLock: false);

        if (!WorldPaths.TryResolveInstance(context.Get("instanceId"), out var instanceId, out var error))
            return CapabilityResult.Fail("WORLD_NO_INSTANCE", error);

        if (!WorldPaths.TryResolveWorld(instanceId, worldName, out var worldDir, out error))
            return CapabilityResult.Fail("WORLD_NOT_FOUND", error);

        var fileCount = WorldFiles.FilesIncluding(worldDir, include).Count();
        var bytes = WorldFiles.FilesIncluding(worldDir, include).Sum(p => new FileInfo(p).Length);
        var snapshotDir = WorldPaths.SnapshotDirOf(instanceId);
        var baseName = worldName + "-" + WorldPaths.Stamp();
        var extension = compress switch { "zip" => ".zip", "tar" => ".tar", _ => "" };
        var target = Path.Combine(snapshotDir, baseName + extension);

        if (context.DryRun)
        {
            return CapabilityResult.Planned(
                "演练：将把存档 " + worldName + "（" + fileCount.ToString(CultureInfo.InvariantCulture)
                + " 个文件，" + WorldFiles.Human(bytes) + "）以 " + compress + " 方式备份到 " + target
                + (verify == "sha256" ? " 并写 SHA-256 校验文件" : "") + "，不写磁盘");
        }

        Directory.CreateDirectory(snapshotDir);
        target = UniqueTarget(target);

        int count;
        switch (compress)
        {
            case "none":
                count = WorldArchive.CreateFolder(worldDir, target, include, WorldConflict.Replace);
                break;
            case "tar":
                count = WorldArchive.CreateTar(worldDir, target, include, context.Cancellation);
                break;
            default:
                count = WorldArchive.CreateZip(worldDir, target, include, CompressionLevel.Optimal, context.Cancellation);
                break;
        }

        if (context.Cancellation.IsCancellationRequested)
            return CapabilityResult.Fail("WORLD_CANCELLED", "操作已取消");

        var size = Directory.Exists(target) ? WorldFiles.DirSize(target) : new FileInfo(target).Length;
        var note = "";

        if (verify == "sha256")
        {
            var hash = Directory.Exists(target)
                ? WorldDigest.Compute(target, WorldInclude.All, context.Cancellation).Hash
                : WorldFiles.Sha256OfFile(target);
            WriteSidecar(target, hash);
            note = "，校验文件已写入";
        }

        return CapabilityResult.Success(
            "已备份存档 " + worldName + "：" + Path.GetFileName(target)
            + "（" + count.ToString(CultureInfo.InvariantCulture) + " 个文件，" + WorldFiles.Human(size) + "）" + note,
            new[] { target });
    }

    // ------------------------------------------------------------ world.restore

    private static CapabilityResult Restore(CapabilityContext context)
    {
        var overwrite = ParseConflict(context.Get("overwrite", "replace"));
        var backupCurrent = context.GetBool("backupCurrent", true);
        var verify = context.Get("verify", "sha256").ToLowerInvariant();
        var targetKind = context.Get("target", "world").ToLowerInvariant();
        var pruneExtra = context.GetBool("pruneExtra");
        var format = WorldFormats.Normalize(context.Get("format", "txt"), "txt");

        if (!WorldPaths.TryResolveInstance(context.Get("instanceId"), out var instanceId, out var error))
            return CapabilityResult.Fail("WORLD_NO_INSTANCE", error);

        var archive = context.Get("archive");
        if (archive.Length == 0)
        {
            archive = LatestSnapshot(instanceId);
            if (archive.Length == 0)
                return CapabilityResult.Fail("WORLD_NO_SNAPSHOT", "实例 " + instanceId + " 的 backups/worlds 下没有可用快照");
        }

        if (!File.Exists(archive) && !Directory.Exists(archive))
            return CapabilityResult.Fail("WORLD_NO_SNAPSHOT", "快照不存在：" + archive);

        var isFolderSnapshot = Directory.Exists(archive);
        if (!isFolderSnapshot && !WorldArchive.IsArchive(archive))
            return CapabilityResult.Fail("WORLD_BAD_ARCHIVE", "不是支持的快照格式（zip / tar / 目录）：" + archive);

        var targetName = context.Get("worldName");
        if (targetName.Length == 0)
            targetName = GuessWorldName(archive);
        if (targetName.Length == 0)
            return CapabilityResult.Fail("WORLD_BAD_NAME", "无法从快照推断存档名，请显式传 worldName");

        var worldDir = WorldPaths.WorldDirOf(instanceId, targetName);
        var exists = Directory.Exists(worldDir);

        if (exists && targetKind == "new-world")
        {
            switch (overwrite)
            {
                case WorldConflict.Skip:
                    return CapabilityResult.Fail("WORLD_TARGET_EXISTS", "存档已存在：" + targetName);
                case WorldConflict.Rename:
                    targetName = UniqueWorldName(instanceId, targetName);
                    worldDir = WorldPaths.WorldDirOf(instanceId, targetName);
                    break;
            }
        }

        var entryCount = isFolderSnapshot
            ? WorldFiles.RelativeFiles(archive).Count
            : WorldArchive.ListEntries(archive).Count;

        if (context.DryRun)
        {
            return CapabilityResult.Planned(
                "演练：将从 " + archive + " 还原 " + entryCount.ToString(CultureInfo.InvariantCulture)
                + " 个条目到 " + worldDir + "（冲突策略 " + overwrite.ToString().ToLowerInvariant()
                + (backupCurrent ? "，还原前先挪走现有存档" : "")
                + (pruneExtra ? "，并删除归档里没有的文件" : "") + "），不写磁盘");
        }

        var notes = new List<string>();

        if (verify == "sha256")
        {
            var expected = ReadSidecarHash(archive);
            if (expected is null)
            {
                notes.Add("未找到校验文件，跳过校验");
            }
            else
            {
                var actual = isFolderSnapshot
                    ? WorldDigest.Compute(archive, WorldInclude.All, context.Cancellation).Hash
                    : WorldFiles.Sha256OfFile(archive);
                if (!string.Equals(expected, actual, StringComparison.OrdinalIgnoreCase))
                    return CapabilityResult.Fail("WORLD_HASH_MISMATCH", "快照校验失败：期望 " + expected[..Math.Min(12, expected.Length)] + "… 实际 " + actual[..Math.Min(12, actual.Length)] + "…");
                notes.Add("快照校验通过");
            }
        }

        var changed = new List<string>();

        if (exists && backupCurrent)
        {
            var parked = Path.Combine(WorldPaths.SnapshotDirOf(instanceId), targetName + "-replaced-" + WorldPaths.Stamp());
            Directory.CreateDirectory(WorldPaths.SnapshotDirOf(instanceId));
            parked = UniqueTarget(parked);
            Directory.Move(worldDir, parked);
            changed.Add(parked);
            notes.Add("现有存档已挪到 " + Path.GetFileName(parked));
            exists = false;
        }

        Directory.CreateDirectory(worldDir);
        var written = new List<string>();
        var copied = 0;

        if (isFolderSnapshot)
        {
            var include = context.GetBool("includePlayerData", true)
                ? WorldInclude.All
                : new WorldInclude(true, false, true, true, true, false);
            copied = WorldFiles.CopyTree(archive, worldDir, include, overwrite, out var skipped);
            if (skipped > 0)
                notes.Add("按策略跳过 " + skipped.ToString(CultureInfo.InvariantCulture) + " 个同名文件");
        }
        else
        {
            copied = WorldArchive.Extract(archive, worldDir, overwrite, flattenRoot: true, validateEntries: true, written, out var extractError);
            if (extractError.Length > 0)
                return CapabilityResult.Fail("WORLD_EXTRACT_FAILED", extractError);
        }

        changed.AddRange(written.Take(50));

        if (!File.Exists(Path.Combine(worldDir, "level.dat")))
            notes.Add("警告：还原结果里没有 level.dat，游戏可能无法识别这份存档");

        if (pruneExtra)
        {
            var keep = isFolderSnapshot
                ? WorldFiles.RelativeFiles(archive).ToHashSet(StringComparer.OrdinalIgnoreCase)
                : StripCommonRootSet(WorldArchive.ListEntries(archive));

            var removed = 0;
            foreach (var relative in WorldFiles.RelativeFiles(worldDir))
            {
                if (relative.Equals(WorldPaths.MetaFileName, StringComparison.OrdinalIgnoreCase)
                    || relative.Equals(WorldPaths.LockFileName, StringComparison.OrdinalIgnoreCase))
                    continue;
                if (keep.Contains(relative))
                    continue;

                try
                {
                    File.Delete(Path.Combine(worldDir, relative.Replace('/', Path.DirectorySeparatorChar)));
                    removed++;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // 单个文件删不掉不影响整体结果。
                }
            }

            if (removed > 0)
                notes.Add("已删除归档里没有的 " + removed.ToString(CultureInfo.InvariantCulture) + " 个文件");
        }

        var rows = new List<IReadOnlyDictionary<string, string>>
        {
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["存档"] = targetName,
                ["目录"] = worldDir,
                ["还原文件"] = copied.ToString(CultureInfo.InvariantCulture),
                ["来源"] = Path.GetFileName(archive),
            },
        };

        var message = "已从 " + Path.GetFileName(archive) + " 还原存档 " + targetName + "，写入 "
                      + copied.ToString(CultureInfo.InvariantCulture) + " 个文件"
                      + (notes.Count > 0 ? "；" + string.Join("；", notes) : "");
        if (format == "json")
            message += Environment.NewLine + WorldFormats.Render("json", new[] { "存档", "目录", "还原文件", "来源" }, rows);

        return CapabilityResult.Success(message, changed);
    }

    // ------------------------------------------------------------ world.delete

    private static CapabilityResult Delete(CapabilityContext context)
    {
        var worldName = context.Get("worldName");
        var mode = context.Get("trash", "move").ToLowerInvariant();
        var backupFirst = context.GetBool("backupFirst", true);
        var includePlayerData = context.GetBool("includePlayerData", true);
        var includeIcons = context.GetBool("includeIcons", true);
        var confirm = context.Get("confirm", "standard").ToLowerInvariant();

        if (!WorldPaths.TryResolveInstance(context.Get("instanceId"), out var instanceId, out var error))
            return CapabilityResult.Fail("WORLD_NO_INSTANCE", error);

        if (!WorldPaths.TryResolveWorld(instanceId, worldName, out var worldDir, out error))
            return CapabilityResult.Fail("WORLD_NOT_FOUND", error);

        if (confirm == "strict")
        {
            var typed = context.Get("confirmName");
            if (!string.Equals(typed, worldName, StringComparison.Ordinal))
                return CapabilityResult.Fail("WORLD_CONFIRM_MISMATCH", "严格确认要求 confirmName 与存档名完全一致");
        }

        var meta = WorldMetaStore.Load(worldDir);
        if (meta.Locked)
            return CapabilityResult.Fail("WORLD_LOCKED", "存档已锁定，请先用 world.lockToggle 解锁：" + worldName);

        var size = WorldFiles.DirSize(worldDir);

        if (context.DryRun)
        {
            return CapabilityResult.Planned(
                "演练：将" + (mode == "move" ? "把存档挪进回收站" : "永久删除存档") + " " + worldName
                + "（" + WorldFiles.Human(size) + "）"
                + (backupFirst ? "，删除前先打一份快照" : "") + "，不写磁盘");
        }

        var notes = new List<string>();
        var changed = new List<string>();

        if (backupFirst)
        {
            var include = new WorldInclude(true, includePlayerData, true, includeIcons, true, false);
            var snapshotDir = WorldPaths.SnapshotDirOf(instanceId);
            Directory.CreateDirectory(snapshotDir);
            var target = UniqueTarget(Path.Combine(snapshotDir, worldName + "-" + WorldPaths.Stamp() + ".zip"));
            var count = WorldArchive.CreateZip(worldDir, target, include, CompressionLevel.Optimal, context.Cancellation);
            changed.Add(target);
            notes.Add("已先备份 " + count.ToString(CultureInfo.InvariantCulture) + " 个文件到 " + Path.GetFileName(target));
        }

        if (mode == "move")
        {
            var parked = WorldTrash.MoveToTrash(instanceId, worldDir);
            changed.Add(parked);
            notes.Add("已挪进回收站");
        }
        else
        {
            WorldFiles.DeleteTree(worldDir);
            notes.Add("已永久删除");
        }

        return CapabilityResult.Success(
            "已删除存档 " + worldName + "（" + WorldFiles.Human(size) + "）：" + string.Join("；", notes),
            changed);
    }

    // ------------------------------------------------------------ world.clone

    private static CapabilityResult Clone(CapabilityContext context)
    {
        var worldName = context.Get("worldName");
        var overwrite = ParseConflict(context.Get("overwrite", "rename"));
        var copyPlayerData = context.GetBool("copyPlayerData", true);
        var copyIcon = context.GetBool("copyIcon", true);
        var copyStats = context.GetBool("copyStats", true);
        var resetLevelName = context.GetBool("resetLevelName", true);
        var verify = context.Get("verify", "sha256").ToLowerInvariant();

        if (!WorldPaths.TryResolveInstance(context.Get("instanceId"), out var instanceId, out var error))
            return CapabilityResult.Fail("WORLD_NO_INSTANCE", error);

        if (!WorldPaths.TryResolveWorld(instanceId, worldName, out var worldDir, out error))
            return CapabilityResult.Fail("WORLD_NOT_FOUND", error);

        var newName = context.Get("newName");
        if (newName.Length == 0)
            newName = NextCopyName(instanceId, worldName);

        if (!WorldPaths.IsSafeWorldName(newName))
            return CapabilityResult.Fail("WORLD_BAD_NAME", "新存档名非法：" + newName);

        var targetDir = WorldPaths.WorldDirOf(instanceId, newName);
        if (Directory.Exists(targetDir))
        {
            switch (overwrite)
            {
                case WorldConflict.Skip:
                    return CapabilityResult.Fail("WORLD_TARGET_EXISTS", "新存档已存在：" + newName);
                case WorldConflict.Rename:
                    newName = UniqueWorldName(instanceId, newName);
                    targetDir = WorldPaths.WorldDirOf(instanceId, newName);
                    break;
            }
        }

        var include = new WorldInclude(
            LevelDat: true,
            PlayerData: copyPlayerData && copyStats,
            Region: true,
            Icon: copyIcon,
            DataPacks: true,
            SessionLock: false);

        var fileCount = WorldFiles.FilesIncluding(worldDir, include).Count();

        if (context.DryRun)
        {
            return CapabilityResult.Planned(
                "演练：将把 " + worldName + " 复制为 " + newName + "（"
                + fileCount.ToString(CultureInfo.InvariantCulture) + " 个文件）"
                + (resetLevelName ? "，并把显示名改成「原显示名（副本）」" : "")
                + (verify == "sha256" ? "，复制后比对指纹" : "") + "，不写磁盘");
        }

        if (Directory.Exists(targetDir))
            Directory.Delete(targetDir, recursive: true);

        Directory.CreateDirectory(targetDir);
        var copied = WorldFiles.CopyTree(worldDir, targetDir, include, WorldConflict.Replace, out _);
        var notes = new List<string>();

        if (resetLevelName)
        {
            var level = WorldLevel.Load(targetDir);
            if (level.Ok && level.Root is not null)
            {
                var newLevelName = (level.LevelName.Length > 0 ? level.LevelName : worldName) + "（副本）";
                if (WorldNbt.SetString(level.Root, "Data/LevelName", newLevelName, createMissing: true))
                {
                    var backup = Path.Combine(targetDir, "level.dat_old");
                    try
                    {
                        File.Copy(Path.Combine(targetDir, "level.dat"), backup, overwrite: true);
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        // 备份失败不阻止重写显示名。
                    }

                    if (WorldLevel.SaveRoot(targetDir, level.Root, out var saveError))
                        notes.Add("显示名已改成「" + newLevelName + "」");
                    else
                        notes.Add("显示名改写失败：" + saveError);
                }
            }
            else
            {
                notes.Add("level.dat 无法解析，跳过显示名改写");
            }
        }

        if (verify == "sha256")
        {
            var source = WorldDigest.Compute(worldDir, include, context.Cancellation);
            var target = WorldDigest.Compute(targetDir, include, context.Cancellation);
            if (source.Hash != target.Hash)
                return CapabilityResult.Fail("WORLD_VERIFY_FAILED",
                    "克隆后指纹不一致：源 " + source.Hash[..12] + "… 目标 " + target.Hash[..12] + "…");
            notes.Add("指纹一致（" + source.Files.ToString(CultureInfo.InvariantCulture) + " 个文件）");
        }

        return CapabilityResult.Success(
            "已克隆存档 " + worldName + " → " + newName + "（" + copied.ToString(CultureInfo.InvariantCulture)
            + " 个文件，" + WorldFiles.Human(WorldFiles.DirSize(targetDir)) + "）"
            + (notes.Count > 0 ? "；" + string.Join("；", notes) : ""),
            new[] { targetDir });
    }

    // ------------------------------------------------------------ world.export

    private static CapabilityResult Export(CapabilityContext context)
    {
        var worldName = context.Get("worldName");
        var formatKind = context.Get("format", "zip").ToLowerInvariant();
        var verify = context.Get("verify", "sha256").ToLowerInvariant();

        var include = new WorldInclude(
            LevelDat: context.GetBool("includeLevelDat", true),
            PlayerData: context.GetBool("includePlayerData", true),
            Region: context.GetBool("includeRegion", true),
            Icon: context.GetBool("includeIcons", true),
            DataPacks: true,
            SessionLock: false);

        if (!WorldPaths.TryResolveInstance(context.Get("instanceId"), out var instanceId, out var error))
            return CapabilityResult.Fail("WORLD_NO_INSTANCE", error);

        if (!WorldPaths.TryResolveWorld(instanceId, worldName, out var worldDir, out error))
            return CapabilityResult.Fail("WORLD_NOT_FOUND", error);

        var exportDir = context.Get("exportDir");
        if (exportDir.Length == 0)
            exportDir = WorldPaths.ExportDirOf(instanceId);

        var extension = formatKind switch { "zip" => ".zip", "tar" => ".tar", _ => "" };
        var target = Path.Combine(exportDir, worldName + "-" + WorldPaths.Stamp() + extension);
        var fileCount = WorldFiles.FilesIncluding(worldDir, include).Count();

        if (context.DryRun)
        {
            return CapabilityResult.Planned(
                "演练：将把存档 " + worldName + "（" + fileCount.ToString(CultureInfo.InvariantCulture)
                + " 个文件）导出为 " + formatKind + " 到 " + target + "，不写磁盘");
        }

        Directory.CreateDirectory(exportDir);
        target = UniqueTarget(target);

        int count;
        switch (formatKind)
        {
            case "folder":
                count = WorldArchive.CreateFolder(worldDir, target, include, WorldConflict.Replace);
                break;
            case "tar":
                count = WorldArchive.CreateTar(worldDir, target, include, context.Cancellation);
                break;
            default:
                count = WorldArchive.CreateZip(worldDir, target, include, CompressionLevel.Optimal, context.Cancellation);
                break;
        }

        if (context.Cancellation.IsCancellationRequested)
            return CapabilityResult.Fail("WORLD_CANCELLED", "操作已取消");

        var size = Directory.Exists(target) ? WorldFiles.DirSize(target) : new FileInfo(target).Length;
        var note = "";

        if (verify == "sha256")
        {
            var hash = Directory.Exists(target)
                ? WorldDigest.Compute(target, WorldInclude.All, context.Cancellation).Hash
                : WorldFiles.Sha256OfFile(target);
            WriteSidecar(target, hash);
            note = "，校验文件已写入";
        }

        return CapabilityResult.Success(
            "已导出存档 " + worldName + "：" + target + "（"
            + count.ToString(CultureInfo.InvariantCulture) + " 个文件，" + WorldFiles.Human(size) + "）" + note,
            new[] { target });
    }

    // ------------------------------------------------------------ world.import

    private static CapabilityResult Import(CapabilityContext context)
    {
        var source = context.Get("source");
        var overwrite = ParseConflict(context.Get("overwrite", "rename"));
        var verify = context.Get("verify", "sha256").ToLowerInvariant();
        var sanitize = context.GetBool("sanitizeName", true);
        var includePlayerData = context.GetBool("includePlayerData", true);
        var conflictName = context.Get("conflictName", "rename").ToLowerInvariant();

        if (source.Length == 0)
            return CapabilityResult.Fail("WORLD_NO_SOURCE", "缺少来源路径");

        if (!File.Exists(source) && !Directory.Exists(source))
            return CapabilityResult.Fail("WORLD_NO_SOURCE", "来源不存在：" + source);

        if (!WorldPaths.TryResolveInstance(context.Get("instanceId"), out var instanceId, out var error))
            return CapabilityResult.Fail("WORLD_NO_INSTANCE", error);

        var isFolder = Directory.Exists(source);
        if (!isFolder && !WorldArchive.IsArchive(source))
            return CapabilityResult.Fail("WORLD_BAD_ARCHIVE", "只支持 zip / tar / 目录：" + source);

        var name = context.Get("worldName");
        if (name.Length == 0)
            name = GuessWorldName(source);
        if (sanitize)
            name = WorldPaths.SanitizeWorldName(name);
        if (!WorldPaths.IsSafeWorldName(name))
            return CapabilityResult.Fail("WORLD_BAD_NAME", "存档名非法：" + name);

        var targetDir = WorldPaths.WorldDirOf(instanceId, name);
        if (Directory.Exists(targetDir))
        {
            if (conflictName == "rename" || overwrite == WorldConflict.Rename)
            {
                name = UniqueWorldName(instanceId, name);
                targetDir = WorldPaths.WorldDirOf(instanceId, name);
            }
            else if (overwrite == WorldConflict.Skip)
            {
                return CapabilityResult.Fail("WORLD_TARGET_EXISTS", "存档已存在：" + name);
            }
        }

        if (context.DryRun)
        {
            return CapabilityResult.Planned(
                "演练：将把 " + source + " 导入为实例 " + instanceId + " 的存档 " + name
                + "（冲突策略 " + overwrite.ToString().ToLowerInvariant() + "），不写磁盘");
        }

        if (verify == "sha256" && !isFolder)
        {
            var expected = ReadSidecarHash(source);
            if (expected is not null)
            {
                var actual = WorldFiles.Sha256OfFile(source);
                if (!string.Equals(expected, actual, StringComparison.OrdinalIgnoreCase))
                    return CapabilityResult.Fail("WORLD_HASH_MISMATCH", "来源校验失败，文件可能不完整");
            }
        }

        if (overwrite == WorldConflict.Replace && Directory.Exists(targetDir))
            Directory.Delete(targetDir, recursive: true);

        Directory.CreateDirectory(targetDir);
        var written = new List<string>();
        int count;

        if (isFolder)
        {
            var include = includePlayerData
                ? WorldInclude.All
                : new WorldInclude(true, false, true, true, true, false);
            count = WorldFiles.CopyTree(source, targetDir, include, overwrite, out _);
        }
        else
        {
            count = WorldArchive.Extract(source, targetDir, overwrite, flattenRoot: true, validateEntries: true, written, out var extractError);
            if (extractError.Length > 0)
                return CapabilityResult.Fail("WORLD_EXTRACT_FAILED", extractError);
        }

        if (!File.Exists(Path.Combine(targetDir, "level.dat")))
            return CapabilityResult.Fail("WORLD_NOT_A_WORLD", "导入的内容里没有 level.dat，不能作为存档使用：" + targetDir);

        var level = WorldLevel.Load(targetDir);
        var display = level.Ok && level.LevelName.Length > 0 ? "，显示名「" + level.LevelName + "」" : "";
        var format = WorldFormats.Normalize(context.Get("format", "txt"), "txt");
        var message = "已导入存档 " + name + "：写入 " + count.ToString(CultureInfo.InvariantCulture)
                      + " 个文件" + display + "（" + WorldFiles.Human(WorldFiles.DirSize(targetDir)) + "）";

        if (format == "json")
        {
            var rows = new List<IReadOnlyDictionary<string, string>>
            {
                new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["存档"] = name,
                    ["目录"] = targetDir,
                    ["文件数"] = count.ToString(CultureInfo.InvariantCulture),
                    ["显示名"] = level.Ok ? level.LevelName : "",
                },
            };
            message += Environment.NewLine + WorldFormats.Render("json", new[] { "存档", "目录", "文件数", "显示名" }, rows);
        }

        return CapabilityResult.Success(message, new[] { targetDir });
    }

    // ------------------------------------------------------------ world.snapshotList

    private static CapabilityResult SnapshotList(CapabilityContext context)
    {
        var scope = context.Get("scope", "instance").ToLowerInvariant();
        var format = WorldFormats.Normalize(context.Get("format", "txt"), "txt");
        var sort = context.Get("sort", "recent").ToLowerInvariant();
        var includeHash = context.GetBool("includeHash");
        var includeAge = context.GetBool("includeAge", true);

        var instanceIds = new List<string>();
        if (scope == "all")
        {
            instanceIds.AddRange(WorldPaths.TryResolveInstance("", out var latest, out _)
                ? new[] { latest }
                : Array.Empty<string>());

            var all = Path.Combine(WorldPaths.InstancesRoot);
            if (Directory.Exists(all))
            {
                foreach (var dir in Directory.EnumerateDirectories(all))
                {
                    var id = Path.GetFileName(dir);
                    if (!instanceIds.Contains(id, StringComparer.Ordinal))
                        instanceIds.Add(id);
                }
            }
        }
        else
        {
            if (!WorldPaths.TryResolveInstance(context.Get("instanceId"), out var instanceId, out var error))
                return CapabilityResult.Fail("WORLD_NO_INSTANCE", error);
            instanceIds.Add(instanceId);
        }

        var items = new List<(string Instance, string Name, string Kind, long Size, DateTimeOffset Created, string Path)>();
        foreach (var id in instanceIds)
        {
            var dir = WorldPaths.SnapshotDirOf(id);
            if (!Directory.Exists(dir))
                continue;

            foreach (var entry in Directory.EnumerateFileSystemEntries(dir))
            {
                var isDir = Directory.Exists(entry);
                var name = Path.GetFileName(entry);
                var kind = isDir ? "folder" : Path.GetExtension(entry).TrimStart('.').ToLowerInvariant();
                var size = isDir ? WorldFiles.DirSize(entry) : new FileInfo(entry).Length;
                var created = isDir ? Directory.GetCreationTimeUtc(entry) : File.GetCreationTimeUtc(entry);
                items.Add((id, name, kind, size, new DateTimeOffset(created), entry));
            }
        }

        items = sort switch
        {
            "size" => items.OrderByDescending(i => i.Size).ToList(),
            "name" => items.OrderBy(i => i.Name, StringComparer.OrdinalIgnoreCase).ToList(),
            _ => items.OrderByDescending(i => i.Created).ToList(),
        };

        if (context.DryRun)
        {
            return CapabilityResult.Planned(
                "演练：将扫描 backups/worlds 并列出 " + items.Count.ToString(CultureInfo.InvariantCulture)
                + " 份快照，不写磁盘");
        }

        var headers = new List<string> { "实例", "快照", "类型", "大小", "创建时间(UTC)" };
        if (includeAge)
            headers.Add("距今");
        if (includeHash)
            headers.Add("校验");

        var rows = new List<IReadOnlyDictionary<string, string>>();
        foreach (var item in items)
        {
            var row = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["实例"] = item.Instance,
                ["快照"] = item.Name,
                ["类型"] = item.Kind,
                ["大小"] = WorldFiles.Human(item.Size),
                ["创建时间(UTC)"] = item.Created.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture),
            };

            if (includeAge)
                row["距今"] = DescribeAge(DateTimeOffset.UtcNow - item.Created);

            if (includeHash)
            {
                try
                {
                    var hash = item.Kind == "folder"
                        ? WorldDigest.Compute(item.Path, WorldInclude.All, context.Cancellation).Hash[..16] + "…"
                        : WorldFiles.Sha256OfFile(item.Path)[..16] + "…";
                    row["校验"] = hash;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    row["校验"] = "读取失败";
                }
            }

            rows.Add(row);
        }

        var totalSize = items.Sum(i => i.Size);
        return CapabilityResult.Success(
            "共 " + items.Count.ToString(CultureInfo.InvariantCulture) + " 份快照，合计 "
            + WorldFiles.Human(totalSize) + Environment.NewLine
            + WorldFormats.Render(format, headers, rows));
    }

    // ------------------------------------------------------------ world.snapshotDiff

    private static CapabilityResult SnapshotDiff(CapabilityContext context)
    {
        var worldName = context.Get("worldName");
        var compare = context.Get("compare", "both").ToLowerInvariant();
        var format = WorldFormats.Normalize(context.Get("format", "txt"), "txt");
        var includeHashes = context.GetBool("includeHashes", true);
        var ignoreIcons = context.GetBool("ignoreIcons", true);
        var deepScan = context.GetBool("deepScan", true);

        if (!WorldPaths.TryResolveInstance(context.Get("instanceId"), out var instanceId, out var error))
            return CapabilityResult.Fail("WORLD_NO_INSTANCE", error);

        if (!WorldPaths.TryResolveWorld(instanceId, worldName, out var worldDir, out error))
            return CapabilityResult.Fail("WORLD_NOT_FOUND", error);

        var archive = context.Get("archive");
        if (archive.Length == 0)
        {
            archive = LatestSnapshot(instanceId);
            if (archive.Length == 0)
                return CapabilityResult.Fail("WORLD_NO_SNAPSHOT", "实例 " + instanceId + " 下没有可比对的快照");
        }

        if (!File.Exists(archive) && !Directory.Exists(archive))
            return CapabilityResult.Fail("WORLD_NO_SNAPSHOT", "快照不存在：" + archive);

        var isFolder = Directory.Exists(archive);
        var listError = "";
        Dictionary<string, long> snapshotFiles;

        if (isFolder)
        {
            var archiveRoot = archive;
            snapshotFiles = WorldFiles.RelativeFiles(archiveRoot)
                .ToDictionary(
                    p => p,
                    p => new FileInfo(Path.Combine(archiveRoot, p.Replace('/', Path.DirectorySeparatorChar))).Length,
                    StringComparer.OrdinalIgnoreCase);
        }
        else
        {
            snapshotFiles = BuildEntryMap(archive, out listError);
        }

        if (!isFolder && listError.Length > 0)
            return CapabilityResult.Fail("WORLD_BAD_ARCHIVE", listError);

        var currentFiles = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        foreach (var relative in WorldFiles.RelativeFiles(worldDir))
        {
            if (ignoreIcons && relative.Equals("icon.png", StringComparison.OrdinalIgnoreCase))
                continue;
            if (!deepScan && relative.Count(c => c == '/') > 1)
                continue;
            if (relative.Equals(WorldPaths.MetaFileName, StringComparison.OrdinalIgnoreCase)
                || relative.Equals(WorldPaths.LockFileName, StringComparison.OrdinalIgnoreCase))
                continue;
            currentFiles[relative] = new FileInfo(Path.Combine(worldDir, relative.Replace('/', Path.DirectorySeparatorChar))).Length;
        }

        if (context.DryRun)
        {
            return CapabilityResult.Planned(
                "演练：将把 " + archive + " 的 " + snapshotFiles.Count.ToString(CultureInfo.InvariantCulture)
                + " 个条目与当前存档 " + worldName + " 的 " + currentFiles.Count.ToString(CultureInfo.InvariantCulture)
                + " 个文件比对，不写磁盘");
        }

        var rows = new List<IReadOnlyDictionary<string, string>>();
        var added = 0;
        var removed = 0;
        var changed = 0;

        if (compare is "files" or "both")
        {
            foreach (var pair in currentFiles.OrderBy(p => p.Key, StringComparer.Ordinal))
            {
                if (!snapshotFiles.TryGetValue(pair.Key, out var oldSize))
                {
                    added++;
                    rows.Add(Change("快照里没有", pair.Key, "大小 " + WorldFiles.Human(pair.Value)));
                    continue;
                }

                if (oldSize == pair.Value)
                {
                    if (!includeHashes || pair.Value > 8L * 1024 * 1024)
                        continue;

                    var oldHash = isFolder ? HashFile(archive, pair.Key) : WorldArchive.HashEntry(archive, pair.Key);
                    var newHash = WorldFiles.Sha256OfFile(Path.Combine(worldDir, pair.Key.Replace('/', Path.DirectorySeparatorChar)));
                    if (oldHash is not null && !string.Equals(oldHash, newHash, StringComparison.OrdinalIgnoreCase))
                    {
                        changed++;
                        rows.Add(Change("内容变化", pair.Key, "体积相同但哈希不同"));
                    }

                    continue;
                }

                changed++;
                rows.Add(Change("大小变化", pair.Key, WorldFiles.Human(oldSize) + " → " + WorldFiles.Human(pair.Value)));
            }

            foreach (var pair in snapshotFiles.OrderBy(p => p.Key, StringComparer.Ordinal))
            {
                if (currentFiles.ContainsKey(pair.Key))
                    continue;
                if (ignoreIcons && pair.Key.Equals("icon.png", StringComparison.OrdinalIgnoreCase))
                    continue;
                if (!deepScan && pair.Key.Count(c => c == '/') > 1)
                    continue;
                removed++;
                rows.Add(Change("当前已缺失", pair.Key, "快照里为 " + WorldFiles.Human(pair.Value)));
            }
        }

        var builder = new StringBuilder();
        builder.AppendLine("快照差异（" + Path.GetFileName(archive) + " → " + worldName + "）：新增 "
                           + added.ToString(CultureInfo.InvariantCulture) + "，缺失 "
                           + removed.ToString(CultureInfo.InvariantCulture) + "，变化 "
                           + changed.ToString(CultureInfo.InvariantCulture));

        if (rows.Count > 0)
            builder.AppendLine(WorldFormats.Render(format, new[] { "类型", "文件", "说明" }, rows));

        if (compare is "levelDat" or "both")
        {
            var oldBytes = isFolder
                ? ReadFileBytes(Path.Combine(archive, "level.dat"))
                : WorldArchive.ReadEntry(archive, "level.dat", 48 * 1024 * 1024);

            if (oldBytes is null)
            {
                builder.AppendLine("快照里没有可读的 level.dat");
            }
            else
            {
                var oldLevel = ParseLevel(oldBytes);
                var newLevel = WorldLevel.Load(worldDir);
                var pairs = new List<KeyValuePair<string, string>>
                {
                    new("显示名", (oldLevel.LevelName.Length > 0 ? oldLevel.LevelName : "（无）") + " → "
                                  + (newLevel.Ok ? newLevel.LevelName : "解析失败")),
                    new("数据版本", oldLevel.DataVersion.ToString(CultureInfo.InvariantCulture) + " → "
                                    + (newLevel.Ok ? newLevel.DataVersion.ToString(CultureInfo.InvariantCulture) : "解析失败")),
                    new("游戏版本", (oldLevel.VersionName.Length > 0 ? oldLevel.VersionName : "（无）") + " → "
                                    + (newLevel.Ok && newLevel.VersionName.Length > 0 ? newLevel.VersionName : "（无）")),
                    new("载荷字节", oldLevel.PayloadBytes.ToString(CultureInfo.InvariantCulture) + " → "
                                    + (newLevel.Ok ? newLevel.PayloadBytes.ToString(CultureInfo.InvariantCulture) : "解析失败")),
                };

                builder.AppendLine();
                builder.AppendLine("level.dat 关键字段：");
                builder.AppendLine(WorldFormats.Pairs(format == "json" ? "json" : "txt", pairs));
            }
        }

        return CapabilityResult.Success(builder.ToString().TrimEnd());
    }

    // ------------------------------------------------------------ 工具

    private static IReadOnlyDictionary<string, string> Change(string kind, string file, string detail)
        => new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["类型"] = kind,
            ["文件"] = file,
            ["说明"] = detail,
        };

    private static WorldConflict ParseConflict(string raw)
        => raw.ToLowerInvariant() switch
        {
            "skip" => WorldConflict.Skip,
            "replace" => WorldConflict.Replace,
            _ => WorldConflict.Rename,
        };

    private static string SidecarPath(string target) => target + ".sha256";

    private static void WriteSidecar(string target, string hash)
    {
        try
        {
            File.WriteAllText(SidecarPath(target),
                hash + "  " + Path.GetFileName(target) + "\n", new UTF8Encoding(false));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // 校验文件写不了不影响备份本身。
        }
    }

    private static string? ReadSidecarHash(string target)
    {
        var path = SidecarPath(target);
        if (!File.Exists(path))
            return null;

        try
        {
            var text = File.ReadAllText(path).Trim();
            var space = text.IndexOf(' ');
            var hash = space < 0 ? text : text[..space];
            return hash.Length == 64 ? hash : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static string UniqueTarget(string target)
    {
        if (!File.Exists(target) && !Directory.Exists(target))
            return target;

        for (var i = 2; i < 10000; i++)
        {
            var candidate = target + "-" + i.ToString(CultureInfo.InvariantCulture);
            if (!File.Exists(candidate) && !Directory.Exists(candidate))
                return candidate;
        }

        return target + "-" + Guid.NewGuid().ToString("N")[..6];
    }

    private static string UniqueWorldName(string instanceId, string baseName)
    {
        for (var i = 2; i < 10000; i++)
        {
            var candidate = baseName + "-" + i.ToString(CultureInfo.InvariantCulture);
            if (!Directory.Exists(WorldPaths.WorldDirOf(instanceId, candidate)))
                return candidate;
        }

        return baseName + "-" + Guid.NewGuid().ToString("N")[..6];
    }

    private static string NextCopyName(string instanceId, string worldName)
    {
        for (var i = 1; i < 1000; i++)
        {
            var candidate = worldName + "-copy" + i.ToString(CultureInfo.InvariantCulture);
            if (!Directory.Exists(WorldPaths.WorldDirOf(instanceId, candidate)))
                return candidate;
        }

        return worldName + "-copy-" + Guid.NewGuid().ToString("N")[..6];
    }

    private static string LatestSnapshot(string instanceId)
    {
        var dir = WorldPaths.SnapshotDirOf(instanceId);
        if (!Directory.Exists(dir))
            return "";

        var newest = Directory.EnumerateFileSystemEntries(dir)
            .Where(p => Directory.Exists(p) || WorldArchive.IsArchive(p))
            .Select(p => new
            {
                Path = p,
                Time = Directory.Exists(p) ? Directory.GetLastWriteTimeUtc(p) : File.GetLastWriteTimeUtc(p),
            })
            .OrderByDescending(x => x.Time)
            .FirstOrDefault();

        return newest?.Path ?? "";
    }

    private static string GuessWorldName(string source)
    {
        var trimmed = source.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var name = Directory.Exists(trimmed)
            ? Path.GetFileName(trimmed)
            : Path.GetFileNameWithoutExtension(trimmed);

        if (string.IsNullOrWhiteSpace(name))
            return "";

        // 去掉备份文件名里的 -yyyyMMdd-HHmmss 尾巴。
        var dash = name.LastIndexOf('-');
        if (dash > 0 && name.Length - dash - 1 == 15)
        {
            var tail = name[(dash + 1)..];
            if (tail.Length == 15 && tail[8] == '-' && tail.All(c => char.IsDigit(c) || c == '-'))
                name = name[..dash];
        }

        return name;
    }

    private static HashSet<string> StripCommonRootSet(IReadOnlyList<string> entries)
    {
        var normalized = entries.Select(e => e.Replace('\\', '/')).Where(e => e.Length > 0).ToList();
        if (normalized.Count == 0)
            return new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var first = normalized[0];
        var slash = first.IndexOf('/');
        if (slash <= 0)
            return new HashSet<string>(normalized, StringComparer.OrdinalIgnoreCase);

        var root = first[..slash];
        if (!normalized.All(e => e.StartsWith(root + "/", StringComparison.OrdinalIgnoreCase)))
            return new HashSet<string>(normalized, StringComparer.OrdinalIgnoreCase);

        return new HashSet<string>(normalized.Select(e => e[(root.Length + 1)..]), StringComparer.OrdinalIgnoreCase);
    }

    private static Dictionary<string, long> BuildEntryMap(string archivePath, out string error)
    {
        error = "";
        var map = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);

        try
        {
            foreach (var entry in WorldArchive.ListEntrySizes(archivePath))
            {
                var name = entry.Name.Replace('\\', '/');
                if (name.EndsWith('/'))
                    continue;
                map[name] = entry.Length;
            }

            if (map.Count == 0)
            {
                error = "快照里没有文件条目";
                return map;
            }

            // 剥掉共同根目录，便于和当前存档的相对路径对齐。
            var first = map.Keys.First();
            var slash = first.IndexOf('/');
            if (slash > 0)
            {
                var root = first[..slash];
                if (map.Keys.All(k => k.StartsWith(root + "/", StringComparison.OrdinalIgnoreCase)))
                {
                    var stripped = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
                    foreach (var pair in map)
                        stripped[pair.Key[(root.Length + 1)..]] = pair.Value;
                    map = stripped;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            error = ex.Message;
        }

        return map;
    }

    private static string? HashFile(string root, string relative)
    {
        try
        {
            var path = Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar));
            return File.Exists(path) ? WorldFiles.Sha256OfFile(path) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static byte[]? ReadFileBytes(string path)
    {
        try
        {
            return File.Exists(path) ? File.ReadAllBytes(path) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static WorldLevelData ParseLevel(byte[] bytes)
    {
        var temp = Path.Combine(Path.GetTempPath(), "sl-world-" + Guid.NewGuid().ToString("N") + ".dat");
        try
        {
            File.WriteAllBytes(temp, bytes);
            return WorldLevel.LoadFile(temp);
        }
        finally
        {
            try
            {
                if (File.Exists(temp))
                    File.Delete(temp);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // 临时文件清理失败不影响结果。
            }
        }
    }

    private static string DescribeAge(TimeSpan age)
    {
        if (age.TotalMinutes < 1)
            return "刚刚";
        if (age.TotalHours < 1)
            return ((int)age.TotalMinutes).ToString(CultureInfo.InvariantCulture) + " 分钟前";
        if (age.TotalDays < 1)
            return ((int)age.TotalHours).ToString(CultureInfo.InvariantCulture) + " 小时前";
        return ((int)age.TotalDays).ToString(CultureInfo.InvariantCulture) + " 天前";
    }
}
