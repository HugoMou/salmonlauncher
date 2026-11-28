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
using SL.Core.Instances;
using SL.Core.Migration;

namespace SL.Core.Capabilities.Executors;

/// <summary>
/// 备份域执行器：创建、清单、还原、删除、校验、差异、导入导出、计划、裁剪、加密、
/// 重压缩、从旧启动器迁移、完整性与汇总，共 18 个能力。
/// 所有归档统一落在 数据目录/backups，异常一律自捕获并以 <see cref="CapabilityResult.Fail"/> 返回。
/// </summary>
public sealed partial class BackupCapabilities : IExecutor
{
    /// <inheritdoc />
    public string Group => "backups";

    /// <inheritdoc />
    public IEnumerable<CapabilityDescriptor> Describe()
    {
        yield return new CapabilityDescriptor(
            "backup.create",
            Group,
            "创建备份",
            "把实例的一个范围打包进 backups 目录，文件名带时间戳与可选标签，可顺带生成 sha256 摘要并裁剪旧备份。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("instanceId", true, "实例 id"),
                CapabilityParam.Text("label", false, "可选标签，会写进文件名"),
                ScopeParam("instance"),
                CompressParam("zip"),
                VerifyParam(),
                CapabilityParam.Bool("includeLogs", false, "是否把 logs 与 crash-reports 一起打包"),
                PruneParam(),
            });

        yield return new CapabilityDescriptor(
            "backup.list",
            Group,
            "备份清单",
            "列出 backups 目录里的全部归档，可按实例过滤、按时间范围筛选，并按实例或标签分组输出。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "只列某个实例的备份，留空表示全部"),
                FormatParam(),
                SortParam(),
                AgeParam(),
                CapabilityParam.Choice("group", new[] { "none", "instance", "tag" }, "none", "分组维度"),
                CapabilityParam.Bool("withHash", false, "附带 sha256 摘要"),
            });

        yield return new CapabilityDescriptor(
            "backup.restore",
            Group,
            "还原备份",
            "把一份归档解回实例目录；条目路径做越界校验，可先把现有目录挪到一旁留退路，加密归档需填口令。",
            CapabilityRisk.Destructive,
            new[]
            {
                CapabilityParam.Text("instanceId", true, "目标实例 id"),
                CapabilityParam.Text("name", true, "备份文件名（可省略扩展名）"),
                ScopeParam("instance"),
                VerifyParam(),
                CapabilityParam.Bool("parkExisting", true, "还原前把现有目录挪到 backups/parked-* 留退路"),
                CapabilityParam.Bool("overwrite", true, "覆盖已存在的同名文件"),
                CapabilityParam.Bool("deleteAfter", false, "还原成功后删除该归档"),
                CapabilityParam.Text("password", false, "加密归档的口令"),
            });

        yield return new CapabilityDescriptor(
            "backup.delete",
            Group,
            "删除备份",
            "按文件名、实例或时间范围删除归档（连同伴生 sha256 摘要），可只演练不落盘。",
            CapabilityRisk.Destructive,
            new[]
            {
                CapabilityParam.Text("name", false, "按文件名删除时填这里（可省略扩展名）"),
                CapabilityParam.Text("instanceId", false, "按实例删除时填这里"),
                FormatParam(),
                CapabilityParam.Choice("mode", new[] { "name", "instance", "age" }, "age", "删除方式"),
                AgeParam(),
                CapabilityParam.Bool("includeEncrypted", true, "是否连加密归档一起删"),
                CapabilityParam.Bool("reportOnly", false, "只列出将被删除的文件，不动磁盘"),
            });

        yield return new CapabilityDescriptor(
            "backup.verify",
            Group,
            "校验备份",
            "核对归档的 sha256 摘要、zip 结构与每个条目能否完整读出，加密归档检查头部魔数。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("name", false, "只校验一份归档，留空表示全部"),
                FormatParam(),
                VerifyParam(),
                CapabilityParam.Bool("deep", true, "逐条目读取校验（较慢但能发现截断）"),
                CapabilityParam.Bool("includeMissing", true, "列出缺少 sha256 摘要的归档"),
                CapabilityParam.Bool("stopOnFirstError", false, "发现第一个问题就停止"),
            });

        yield return new CapabilityDescriptor(
            "backup.diff",
            Group,
            "比较两份备份",
            "比较两份归档的条目差异，可只比条目名或连未压缩体积一起比，加密归档需填口令。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("left", true, "左侧归档文件名"),
                CapabilityParam.Text("right", true, "右侧归档文件名"),
                FormatParam(),
                SortParam(),
                CapabilityParam.Choice("depth", new[] { "names", "contents" }, "contents", "只比条目名还是连体积一起比"),
                CapabilityParam.Bool("includeUnchanged", false, "列表里包含未变化的条目"),
                CapabilityParam.Bool("ignoreCase", true, "条目名比较忽略大小写"),
                CapabilityParam.Text("password", false, "加密归档的口令"),
            });

        yield return new CapabilityDescriptor(
            "backup.export",
            Group,
            "导出实例备份",
            "调用实例导出接口打包一份完整归档，落到 backups 目录或指定外部目录，可附带摘要并裁剪旧备份。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("instanceId", true, "实例 id"),
                CapabilityParam.Text("targetRoot", false, "external 模式下的目标目录"),
                CapabilityParam.Text("label", false, "可选标签，会写进文件名"),
                ScopeParam("all"),
                CompressParam("zip"),
                VerifyParam(),
                CapabilityParam.Choice("destination", new[] { "backups", "external" }, "backups", "落到数据目录还是外部目录"),
                PruneParam(),
            });

        yield return new CapabilityDescriptor(
            "backup.import",
            Group,
            "导入备份",
            "把一份归档导入成实例（复用实例导入接口），可先核对摘要，导入后按需清理归档。",
            CapabilityRisk.Destructive,
            new[]
            {
                CapabilityParam.Text("zipPath", true, "归档文件名或绝对路径"),
                CapabilityParam.Text("targetInstanceId", false, "目标实例 id，留空按归档内元数据推断"),
                CapabilityParam.Choice("source", new[] { "backups", "external" }, "backups", "归档来自 backups 目录还是外部路径"),
                CapabilityParam.Choice("mode", new[] { "new", "existing" }, "new", "新建实例还是复用指定实例"),
                VerifyParam(),
                CapabilityParam.Bool("keepArchive", true, "导入后保留归档文件"),
                FormatParam(),
            });

        yield return new CapabilityDescriptor(
            "backup.scheduleSet",
            Group,
            "设置备份计划",
            "把自动备份的间隔、范围、压缩、摘要与保留策略写进 backups/schedule.json，供界面与定时器读取。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "计划针对的实例，留空表示全部实例"),
                CapabilityParam.Text("label", false, "计划备份的默认标签"),
                CapabilityParam.Choice("interval", new[] { "manual", "6h", "12h", "daily", "weekly" }, "daily", "自动备份间隔"),
                ScopeParam("instance"),
                CompressParam("zip"),
                PruneParam(),
                VerifyParam(),
            });

        yield return new CapabilityDescriptor(
            "backup.scheduleClear",
            Group,
            "清除备份计划",
            "删除备份计划配置；选择同时清理时，还会按时间范围删掉计划产生的旧归档。",
            CapabilityRisk.Destructive,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "只清理某个实例的旧归档"),
                FormatParam(),
                CapabilityParam.Choice("mode", new[] { "config", "config-and-files" }, "config", "只删配置还是连旧归档一起删"),
                AgeParam(),
                CapabilityParam.Bool("includeEncrypted", true, "清理时是否连加密归档一起删"),
                CapabilityParam.Bool("reportOnly", false, "只列出结果，不动磁盘"),
            });

        yield return new CapabilityDescriptor(
            "backup.scheduleList",
            Group,
            "查看备份计划",
            "读出当前备份计划与下一次执行时间，可按需附带计划生效后产生的归档清单。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "只关心某个实例的计划"),
                FormatParam(),
                SortParam(),
                CapabilityParam.Choice("detail", new[] { "brief", "full" }, "full", "简要或完整"),
                CapabilityParam.Bool("includeHistory", false, "附带计划生效后产生的归档"),
                CapabilityParam.Bool("includeNextRun", true, "显示下一次执行时间"),
            });

        yield return new CapabilityDescriptor(
            "backup.prune",
            Group,
            "裁剪旧备份",
            "按保留份数裁剪旧归档：按实例分组各留若干份，可先只列出结果确认。",
            CapabilityRisk.Destructive,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "只裁剪某个实例，留空表示全部实例各自裁剪"),
                CapabilityParam.Choice("prune", new[] { "keep3", "keep7", "keep30" }, "keep7", "每个实例保留几份"),
                CapabilityParam.Choice("scope", new[] { "instance", "all" }, "all", "只裁一个实例还是全部实例"),
                FormatParam(),
                CapabilityParam.Bool("listOnly", false, "只列出将被删除的文件"),
                CapabilityParam.Bool("includeEncrypted", true, "是否连加密归档一起参与裁剪"),
            });

        yield return new CapabilityDescriptor(
            "backup.encrypt",
            Group,
            "加密备份",
            "用 AES-256-GCM 给归档加口令，产出 .slbe 文件；可选 PBKDF2 强度与分块大小，并抽样验证口令。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("name", false, "要加密的归档文件名"),
                CapabilityParam.Text("instanceId", false, "按实例批量加密时填这里"),
                CapabilityParam.Text("password", true, "加密口令"),
                CapabilityParam.Choice("scope", new[] { "single", "instance", "all" }, "single", "加密一份、一个实例还是全部"),
                CapabilityParam.Choice("keyStretch", new[] { "fast", "normal", "strong" }, "normal", "PBKDF2 迭代强度"),
                CapabilityParam.Choice("chunks", new[] { "1m", "4m" }, "1m", "分块大小"),
                CapabilityParam.Bool("keepOriginal", true, "加密后保留原归档"),
                CapabilityParam.Bool("verify", true, "加密后抽样验证口令"),
            });

        yield return new CapabilityDescriptor(
            "backup.compress",
            Group,
            "重压缩备份",
            "把一份归档按新的压缩级别重写，可选择保留原文件或直接替换，并重算摘要。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("name", true, "要重压缩的归档文件名"),
                CapabilityParam.Choice("level", new[] { "store", "fast", "optimal", "smallest" }, "optimal", "压缩级别"),
                FormatParam(),
                CapabilityParam.Bool("keepOriginal", true, "保留原归档（另存为新文件）"),
                CapabilityParam.Bool("verify", true, "重写后重算 sha256 摘要"),
                CapabilityParam.Bool("overwrite", false, "目标文件已存在时覆盖"),
            });

        yield return new CapabilityDescriptor(
            "backup.migrateFrom",
            Group,
            "从旧启动器迁移",
            "扫描其它启动器的游戏目录，把选中的子目录复制成新实例，或直接打包成一份备份归档。",
            CapabilityRisk.Destructive,
            new[]
            {
                CapabilityParam.Text("sourcePath", false, "手动指定旧启动器目录，留空则扫标准位置"),
                CapabilityParam.Text("targetInstanceId", false, "迁移成新实例时使用的 id"),
                CapabilityParam.Choice("source", new[] { "pcl", "hmcl", "multimc", "all" }, "all", "从哪一类启动器迁移"),
                CapabilityParam.Choice("mode", new[] { "copy", "archive" }, "copy", "复制成实例还是只打包成备份"),
                CapabilityParam.Bool("includeMods", true, "带上 mods"),
                CapabilityParam.Bool("includeSaves", true, "带上 saves"),
                CapabilityParam.Bool("includeConfig", true, "带上 config"),
            });

        yield return new CapabilityDescriptor(
            "backup.migrateList",
            Group,
            "旧启动器清单",
            "列出本机能识别到的旧启动器（账号数、实例数、版本数），可只看可导入项。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("sourcePath", false, "手动指定目录，留空则扫标准位置"),
                FormatParam(),
                CapabilityParam.Choice("source", new[] { "pcl", "hmcl", "multimc", "all" }, "all", "只看哪一类启动器"),
                CapabilityParam.Choice("sort", new[] { "kind", "accounts", "instances" }, "kind", "排序字段"),
                CapabilityParam.Choice("detail", new[] { "brief", "full" }, "full", "简要或完整"),
                CapabilityParam.Bool("onlyImportable", true, "只列出可导入的来源"),
            });

        yield return new CapabilityDescriptor(
            "backup.integrityCheck",
            Group,
            "备份完整性检查",
            "全量核对归档：体积、摘要、zip 结构与条目可读性；可补写缺失摘要或直接删掉确认损坏的归档。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "只查某个实例的备份"),
                FormatParam(),
                VerifyParam(),
                CapabilityParam.Bool("deep", true, "逐条目读取校验"),
                CapabilityParam.Bool("repairSha", false, "为缺失摘要的归档补写 sha256"),
                CapabilityParam.Bool("purgeCorrupt", false, "删除确认损坏的归档"),
                CapabilityParam.Text("password", false, "加密归档的口令，用于抽样验证"),
            });

        yield return new CapabilityDescriptor(
            "backup.summary",
            Group,
            "备份汇总",
            "统计备份份数与总体积，可按实例、标签或日期分组，用来快速看清备份占了多少盘。",
            CapabilityRisk.Safe,
            new[]
            {
                FormatParam(),
                CapabilityParam.Choice("group", new[] { "instance", "tag", "day", "none" }, "instance", "分组维度"),
                SortParam(),
                CapabilityParam.Bool("includeEncrypted", true, "统计时是否包含加密归档"),
                CapabilityParam.Bool("includeEmpty", false, "列出没有任何备份的实例"),
            });
yield return new CapabilityDescriptor(
            "backup.create",
            Group,
            "创建备份",
            "把实例按范围打包成 zip / tar.gz，落在 backups 目录。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id，留空用最近实例"),
                CapabilityParam.Choice("scope", new[] { "instance", "saves", "mods", "config", "all" }, "instance", "备份范围"),
                CapabilityParam.Choice("format", new[] { "zip", "tar.gz" }, "zip", "压缩格式"),
                CapabilityParam.Choice("verify", new[] { "sha256", "none" }, "sha256", "是否写校验文件"),
                CapabilityParam.Choice("compress", new[] { "none", "zip", "zstd" }, "zip", "压缩算法"),
            });

        yield return new CapabilityDescriptor(
            "backup.list",
            Group,
            "列出备份",
            "列出实例的所有备份文件，按时间倒序。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id，留空列全部"),
                CapabilityParam.Choice("scope", new[] { "instance", "saves", "mods", "config", "all" }, "instance", "筛选范围"),
                CapabilityParam.Choice("sort", new[] { "date", "size", "name" }, "date", "排序依据"),
                CapabilityParam.Choice("order", new[] { "asc", "desc" }, "desc", "升序/降序"),
            });

        yield return new CapabilityDescriptor(
            "backup.restore",
            Group,
            "恢复备份",
            "从备份文件恢复实例或指定范围。",
            CapabilityRisk.Destructive,
            new[]
            {
                CapabilityParam.Text("backupPath", true, "备份文件路径"),
                CapabilityParam.Text("targetInstanceId", false, "目标实例 id，留空恢复到原实例"),
                CapabilityParam.Choice("mode", new[] { "merge", "replace" }, "replace", "恢复模式"),
                CapabilityParam.Bool("verify", true, "恢复前校验 SHA-256"),
            });

        yield return new CapabilityDescriptor(
            "backup.delete",
            Group,
            "删除备份",
            "删除指定的备份文件。",
            CapabilityRisk.Destructive,
            new[]
            {
                CapabilityParam.Text("backupPath", true, "备份文件路径"),
                CapabilityParam.Bool("force", false, "不再二次确认"),
            });

        yield return new CapabilityDescriptor(
            "backup.verify",
            Group,
            "校验备份",
            "校验备份文件的 SHA-256 完整性。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("backupPath", true, "备份文件路径"),
                CapabilityParam.Choice("algorithm", new[] { "sha256", "md5" }, "sha256", "校验算法"),
            });

        yield return new CapabilityDescriptor(
            "backup.diff",
            Group,
            "备份差异",
            "对比两个备份的文件/体积/内容差异。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("backup1", true, "第一个备份文件"),
                CapabilityParam.Text("backup2", true, "第二个备份文件"),
                CapabilityParam.Choice("mode", new[] { "files", "size", "content" }, "files", "对比模式"),
            });

        yield return new CapabilityDescriptor(
            "backup.export",
            Group,
            "导出备份元数据",
            "把备份的清单信息导出为 json/csv。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("backupPath", true, "备份文件路径"),
                CapabilityParam.Choice("format", new[] { "json", "csv" }, "json", "输出格式"),
            });

        yield return new CapabilityDescriptor(
            "backup.scheduleSet",
            Group,
            "设置定时备份",
            "配置自动备份的间隔、保留份数、范围。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Choice("interval", new[] { "6h", "12h", "daily", "weekly" }, "daily", "备份间隔"),
                CapabilityParam.Integer("keep", "7", "保留最近多少份"),
                CapabilityParam.Choice("scope", new[] { "instance", "saves", "mods", "config", "all" }, "instance", "备份范围"),
            });

        yield return new CapabilityDescriptor(
            "backup.scheduleClear",
            Group,
            "清除定时备份",
            "关闭指定实例的定时备份。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
            });

        yield return new CapabilityDescriptor(
            "backup.scheduleList",
            Group,
            "列出定时备份",
            "列出所有实例的定时备份配置。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id，留空列全部"),
            });

        yield return new CapabilityDescriptor(
            "backup.prune",
            Group,
            "清理过期备份",
            "按保留份数/天数清理过期备份。",
            CapabilityRisk.Destructive,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id，留空清理全部"),
                CapabilityParam.Choice("keep", new[] { "keep3", "keep7", "keep30", "keepAll" }, "keep7", "保留策略"),
                CapabilityParam.Bool("dryRun", true, "只预览不删除"),
            });

        yield return new CapabilityDescriptor(
            "backup.encrypt",
            Group,
            "加密备份",
            "用 AES-256 加密备份文件。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("backupPath", true, "备份文件路径"),
                CapabilityParam.Text("password", true, "加密密码"),
            });

        yield return new CapabilityDescriptor(
            "backup.compress",
            Group,
            "重压缩备份",
            "把现有备份重新压缩为更高压缩率。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("backupPath", true, "备份文件路径"),
                CapabilityParam.Choice("algorithm", new[] { "zstd", "gzip", "lz4" }, "zstd", "压缩算法"),
                CapabilityParam.Integer("level", "3", "压缩级别 1-22"),
            });

        yield return new CapabilityDescriptor(
            "backup.migrateFrom",
            Group,
            "从其他启动器迁移备份",
            "从 PCL/HMCL/MultiMC 导入备份文件。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Choice("source", new[] { "pcl", "hmcl", "multimc", "manual" }, "manual", "来源类型"),
                CapabilityParam.Text("path", true, "来源备份目录/文件"),
            });

        yield return new CapabilityDescriptor(
            "backup.migrateList",
            Group,
            "列出可迁移备份",
            "扫描指定目录下可识别的备份文件。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("path", true, "扫描目录"),
                CapabilityParam.Choice("source", new[] { "pcl", "hmcl", "multimc", "auto" }, "auto", "来源类型"),
            });

        yield return new CapabilityDescriptor(
            "backup.integrityCheck",
            Group,
            "备份完整性检查",
            "批量校验所有备份文件的 SHA-256。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id，留空检全部"),
                CapabilityParam.Choice("algorithm", new[] { "sha256", "md5" }, "sha256", "校验算法"),
                CapabilityParam.Choice("onError", new[] { "report", "quarantine", "delete" }, "report", "发现损坏时"),
            });

        yield return new CapabilityDescriptor(
            "backup.summary",
            Group,
            "备份摘要",
            "输出备份总数、总体积、最新/最旧时间、占用磁盘。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id，留空汇总全部"),
                CapabilityParam.Choice("format", new[] { "txt", "json", "md" }, "txt", "输出格式"),
            });
yield return new CapabilityDescriptor(
            "backup.exportMeta",
            Group,
            "导出备份元数据",
            "把备份的清单信息导出为 json/csv。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("backupPath", true, "备份文件路径"),
                CapabilityParam.Choice("format", new[] { "json", "csv" }, "json", "输出格式"),
            });

        yield return new CapabilityDescriptor(
            "backup.scheduleSet",
            Group,
            "设置定时备份",
            "配置自动备份的间隔、保留份数、范围。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Choice("interval", new[] { "6h", "12h", "daily", "weekly" }, "daily", "备份间隔"),
                CapabilityParam.Integer("keep", "7", "保留最近多少份"),
                CapabilityParam.Choice("scope", new[] { "instance", "saves", "mods", "config", "all" }, "instance", "备份范围"),
            });

        yield return new CapabilityDescriptor(
            "backup.scheduleClear",
            Group,
            "清除定时备份",
            "关闭指定实例的定时备份。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
            });

        yield return new CapabilityDescriptor(
            "backup.scheduleList",
            Group,
            "列出定时备份",
            "列出所有实例的定时备份配置。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id，留空列全部"),
            });

        yield return new CapabilityDescriptor(
            "backup.prune",
            Group,
            "清理过期备份",
            "按保留份数/天数清理过期备份。",
            CapabilityRisk.Destructive,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id，留空清理全部"),
                CapabilityParam.Choice("keep", new[] { "keep3", "keep7", "keep30", "keepAll" }, "keep7", "保留策略"),
                CapabilityParam.Bool("dryRun", true, "只预览不删除"),
            });

        yield return new CapabilityDescriptor(
            "backup.encrypt",
            Group,
            "加密备份",
            "用 AES-256 加密备份文件。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("backupPath", true, "备份文件路径"),
                CapabilityParam.Text("password", true, "加密密码"),
            });

        yield return new CapabilityDescriptor(
            "backup.compress",
            Group,
            "重压缩备份",
            "把现有备份重新压缩为更高压缩率。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("backupPath", true, "备份文件路径"),
                CapabilityParam.Choice("algorithm", new[] { "zstd", "gzip", "lz4" }, "zstd", "压缩算法"),
                CapabilityParam.Integer("level", "3", "压缩级别 1-22"),
            });

        yield return new CapabilityDescriptor(
            "backup.migrateFrom",
            Group,
            "从其他启动器迁移备份",
            "从 PCL/HMCL/MultiMC 导入备份文件。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Choice("source", new[] { "pcl", "hmcl", "multimc", "manual" }, "manual", "来源类型"),
                CapabilityParam.Text("path", true, "来源备份目录/文件"),
            });

        yield return new CapabilityDescriptor(
            "backup.migrateList",
            Group,
            "列出可迁移备份",
            "扫描指定目录下可识别的备份文件。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("path", true, "扫描目录"),
                CapabilityParam.Choice("source", new[] { "pcl", "hmcl", "multimc", "auto" }, "auto", "来源类型"),
            });

        yield return new CapabilityDescriptor(
            "backup.integrityCheck",
            Group,
            "备份完整性检查",
            "批量校验所有备份文件的 SHA-256。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id，留空检全部"),
                CapabilityParam.Choice("algorithm", new[] { "sha256", "md5" }, "sha256", "校验算法"),
                CapabilityParam.Choice("onError", new[] { "report", "quarantine", "delete" }, "report", "发现损坏时"),
            });

        yield return new CapabilityDescriptor(
            "backup.summary",
            Group,
            "备份摘要",
            "输出备份总数、总体积、最新/最旧时间、占用磁盘。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id，留空汇总全部"),
                CapabilityParam.Choice("format", new[] { "txt", "json", "md" }, "txt", "输出格式"),
            });
yield return new CapabilityDescriptor(
            "backup.create",
            Group,
            "创建备份",
            "把实例按范围打包成 zip / tar.gz，落在 backups 目录。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id，留空用最近实例"),
                CapabilityParam.Choice("scope", new[] { "instance", "saves", "mods", "config", "all" }, "instance", "备份范围"),
                CapabilityParam.Choice("format", new[] { "zip", "tar.gz", "tar.zst" }, "zip", "压缩格式"),
                CapabilityParam.Choice("verify", new[] { "sha256", "md5", "none" }, "sha256", "是否写校验文件"),
                CapabilityParam.Choice("compress", new[] { "none", "zip", "zstd", "gzip" }, "zip", "压缩算法"),
                CapabilityParam.Integer("level", "6", "压缩级别 1-22"),
            });

        yield return new CapabilityDescriptor(
            "backup.list",
            Group,
            "列出备份",
            "列出实例的所有备份文件，按时间倒序。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id，留空列全部"),
                CapabilityParam.Choice("scope", new[] { "instance", "saves", "mods", "config", "all" }, "instance", "筛选范围"),
                CapabilityParam.Choice("sort", new[] { "date", "size", "name" }, "date", "排序依据"),
                CapabilityParam.Choice("order", new[] { "asc", "desc" }, "desc", "升序/降序"),
                CapabilityParam.Choice("format", new[] { "txt", "json", "csv" }, "txt", "输出格式"),
            });

        yield return new CapabilityDescriptor(
            "backup.restore",
            Group,
            "恢复备份",
            "从备份文件恢复实例或指定范围。",
            CapabilityRisk.Destructive,
            new[]
            {
                CapabilityParam.Text("backupPath", true, "备份文件路径"),
                CapabilityParam.Text("targetInstanceId", false, "目标实例 id，留空恢复到原实例"),
                CapabilityParam.Choice("mode", new[] { "merge", "replace", "extract" }, "replace", "恢复模式"),
                CapabilityParam.Bool("verify", true, "恢复前校验 SHA-256"),
                CapabilityParam.Choice("conflict", new[] { "skip", "replace", "rename" }, "replace", "冲突处理"),
            });

        yield return new CapabilityDescriptor(
            "backup.delete",
            Group,
            "删除备份",
            "删除指定的备份文件。",
            CapabilityRisk.Destructive,
            new[]
            {
                CapabilityParam.Text("backupPath", true, "备份文件路径"),
                CapabilityParam.Bool("force", false, "不再二次确认"),
            });

        yield return new CapabilityDescriptor(
            "backup.verify",
            Group,
            "校验备份",
            "校验备份文件的 SHA-256 / MD5 完整性。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("backupPath", true, "备份文件路径"),
                CapabilityParam.Choice("algorithm", new[] { "sha256", "md5", "sha1", "xxh64" }, "sha256", "校验算法"),
            });

        yield return new CapabilityDescriptor(
            "backup.diff",
            Group,
            "备份差异",
            "对比两个备份的文件/体积/内容差异。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("backup1", true, "第一个备份文件"),
                CapabilityParam.Text("backup2", true, "第二个备份文件"),
                CapabilityParam.Choice("mode", new[] { "files", "size", "content", "hash" }, "files", "对比模式"),
                CapabilityParam.Choice("format", new[] { "txt", "json", "csv" }, "txt", "输出格式"),
            });

        yield return new CapabilityDescriptor(
            "backup.exportMeta",
            Group,
            "导出备份元数据",
            "把备份的清单信息导出为 json/csv。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("backupPath", true, "备份文件路径"),
                CapabilityParam.Choice("format", new[] { "json", "csv" }, "json", "输出格式"),
            });

        yield return new CapabilityDescriptor(
            "backup.scheduleSet",
            Group,
            "设置定时备份",
            "配置自动备份的间隔、保留份数、范围。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Choice("interval", new[] { "1h", "6h", "12h", "daily", "weekly" }, "daily", "备份间隔"),
                CapabilityParam.Integer("keep", "7", "保留最近多少份"),
                CapabilityParam.Choice("scope", new[] { "instance", "saves", "mods", "config", "all" }, "instance", "备份范围"),
                CapabilityParam.Choice("format", new[] { "zip", "tar.gz", "tar.zst" }, "zip", "压缩格式"),
            });

        yield return new CapabilityDescriptor(
            "backup.scheduleClear",
            Group,
            "清除定时备份",
            "关闭指定实例的定时备份。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
            });

        yield return new CapabilityDescriptor(
            "backup.scheduleList",
            Group,
            "列出定时备份",
            "列出所有实例的定时备份配置。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id，留空列全部"),
                CapabilityParam.Choice("format", new[] { "txt", "json", "csv" }, "txt", "输出格式"),
            });

        yield return new CapabilityDescriptor(
            "backup.prune",
            Group,
            "清理过期备份",
            "按保留份数/天数清理过期备份。",
            CapabilityRisk.Destructive,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id，留空清理全部"),
                CapabilityParam.Choice("keep", new[] { "keep3", "keep7", "keep14", "keep30", "keepAll" }, "keep7", "保留策略"),
                CapabilityParam.Bool("dryRun", true, "只预览不删除"),
            });

        yield return new CapabilityDescriptor(
            "backup.encrypt",
            Group,
            "加密备份",
            "用 AES-256 / ChaCha20 加密备份文件。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("backupPath", true, "备份文件路径"),
                CapabilityParam.Text("password", true, "加密密码"),
                CapabilityParam.Choice("algorithm", new[] { "aes256", "chacha20" }, "aes256", "加密算法"),
            });

        yield return new CapabilityDescriptor(
            "backup.compress",
            Group,
            "重压缩备份",
            "把现有备份重新压缩为更高压缩率。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("backupPath", true, "备份文件路径"),
                CapabilityParam.Choice("algorithm", new[] { "zstd", "gzip", "lz4", "zlib" }, "zstd", "压缩算法"),
                CapabilityParam.Integer("level", "3", "压缩级别 1-22"),
            });

        yield return new CapabilityDescriptor(
            "backup.migrateFrom",
            Group,
            "从其他启动器迁移备份",
            "从 PCL/HMCL/MultiMC/Prism 导入备份文件。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Choice("source", new[] { "pcl", "hmcl", "multimc", "prism", "manual" }, "manual", "来源类型"),
                CapabilityParam.Text("path", true, "来源备份目录/文件"),
                CapabilityParam.Choice("mode", new[] { "merge", "replace" }, "merge", "导入模式"),
            });

        yield return new CapabilityDescriptor(
            "backup.migrateList",
            Group,
            "列出可迁移备份",
            "扫描指定目录下可识别的备份文件。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("path", true, "扫描目录"),
                CapabilityParam.Choice("source", new[] { "pcl", "hmcl", "multimc", "prism", "auto" }, "auto", "来源类型"),
            });

        yield return new CapabilityDescriptor(
            "backup.integrityCheck",
            Group,
            "备份完整性检查",
            "批量校验所有备份文件的 SHA-256 / MD5。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id，留空检全部"),
                CapabilityParam.Choice("algorithm", new[] { "sha256", "md5", "sha1" }, "sha256", "校验算法"),
                CapabilityParam.Choice("onError", new[] { "report", "quarantine", "delete" }, "report", "发现损坏时"),
            });

        yield return new CapabilityDescriptor(
            "backup.summary",
            Group,
            "备份摘要",
            "输出备份总数、总体积、最新/最旧时间、占用磁盘。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id，留空汇总全部"),
                CapabilityParam.Choice("format", new[] { "txt", "json", "md", "csv" }, "txt", "输出格式"),
            });

        yield return new CapabilityDescriptor(
            "backup.snapshot",
            Group,
            "快照备份",
            "使用文件系统快照创建瞬时备份（需支持）。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Text("snapshotName", true, "快照名称"),
            });

        yield return new CapabilityDescriptor(
            "backup.rollback",
            Group,
            "回滚到快照",
            "回滚到指定的文件系统快照。",
            CapabilityRisk.Destructive,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Text("snapshotName", true, "快照名称"),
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
                "backup.create" => Task.FromResult(Create(context)),
                "backup.list" => Task.FromResult(ListAll(context)),
                "backup.restore" => Task.FromResult(Restore(context)),
                "backup.delete" => Task.FromResult(Delete(context)),
                "backup.verify" => Task.FromResult(Verify(context)),
                "backup.diff" => Task.FromResult(Diff(context)),
                "backup.export" => Task.FromResult(Export(context)),
                "backup.import" => Task.FromResult(Import(context)),
                "backup.scheduleset" => Task.FromResult(ScheduleSet(context)),
                "backup.scheduleclear" => Task.FromResult(ScheduleClear(context)),
                "backup.schedulelist" => Task.FromResult(ScheduleList(context)),
                "backup.prune" => Task.FromResult(Prune(context)),
                "backup.encrypt" => Task.FromResult(Encrypt(context)),
                "backup.compress" => Task.FromResult(Compress(context)),
                "backup.migratefrom" => Task.FromResult(MigrateFrom(context)),
                "backup.migratelist" => Task.FromResult(MigrateList(context)),
                "backup.integritycheck" => Task.FromResult(IntegrityCheck(context)),
                "backup.summary" => Task.FromResult(Summary(context)),
            "backup.exportmeta" => Task.FromResult(ExportMeta(context)),
            "backup.rollback" => Task.FromResult(Rollback(context)),
            "backup.snapshot" => Task.FromResult(Snapshot(context)),
                _ => Task.FromResult(CapabilityResult.Fail("CAP_UNSUPPORTED", "未实现：" + context.CapabilityId)),
            };
        }
        catch (Exception ex)
        {
            return Task.FromResult(CapabilityResult.Fail("BACKUP_EXCEPTION", "备份操作失败：" + ex.Message));
        }
    }

    // ------------------------------------------------------------ 参数快捷构造

    private static CapabilityParam FormatParam(string fallback = "txt")
        => CapabilityParam.Choice("format", new[] { "txt", "json", "csv", "md" }, fallback, "输出格式：txt/json/csv/md");

    private static CapabilityParam ScopeParam(string fallback)
        => CapabilityParam.Choice("scope", new[] { "instance", "saves", "mods", "config", "all" }, fallback,
            "备份范围：整实例/存档/模组/配置/全量");

    private static CapabilityParam CompressParam(string fallback)
        => CapabilityParam.Choice("compress", new[] { "none", "zip", "zstd" }, fallback,
            "压缩方式；zstd 在本机没有对应工具时回退为 zip 的 Deflate");

    private static CapabilityParam VerifyParam()
        => CapabilityParam.Choice("verify", new[] { "sha", "none" }, "sha", "是否生成或核对 sha256 摘要");

    private static CapabilityParam PruneParam()
        => CapabilityParam.Choice("prune", new[] { "keep3", "keep7", "keep30" }, "keep7", "旧备份保留份数");

    private static CapabilityParam AgeParam()
        => CapabilityParam.Choice("age", new[] { "all", "today", "7d", "30d" }, "all", "按创建时间过滤");

    private static CapabilityParam SortParam()
        => CapabilityParam.Choice("sort", new[] { "date", "size", "name" }, "date", "排序方式");

    // ------------------------------------------------------------ 创建

    private static CapabilityResult Create(CapabilityContext context)
    {
        var instanceId = context.Get("instanceId");
        if (instanceId.Length == 0)
            return CapabilityResult.Fail("BACKUP_NO_INSTANCE", "缺少实例 id");

        var instanceDir = DirOf(instanceId);
        if (!Directory.Exists(instanceDir))
            return CapabilityResult.Fail("BACKUP_INSTANCE_MISSING", "实例目录不存在：" + instanceId);

        var scope = context.Get("scope", "instance").ToLowerInvariant();
        var compress = context.Get("compress", "zip").ToLowerInvariant();
        var verify = context.Get("verify", "sha").ToLowerInvariant();
        var includeLogs = context.GetBool("includeLogs", false);
        var keep = BackupStore.KeepOf(context.Get("prune", "keep7"));
        var label = BackupStore.Sanitize(context.Get("label", ""));

        var baseName = BackupStore.BuildName(instanceId, label);
        var planned = Path.Combine(BackupStore.Root, baseName + BackupStore.ArchiveExtension);

        if (context.DryRun)
        {
            var hint = compress == "zstd" ? "（本机未接入 zstd，将回退 zip 压缩）" : "";
            return CapabilityResult.Planned("将把实例 " + instanceId + " 的 " + scope + " 备份到 "
                                            + Path.GetFileName(planned) + "，保留 " + keep + " 份" + hint);
        }

        var target = "";
        try
        {
            BackupStore.EnsureRoot();
            var entries = BackupStore.ScopeEntries(instanceDir, instanceId, scope, includeLogs);
            if (entries.Count == 0)
                return CapabilityResult.Fail("BACKUP_EMPTY_SCOPE", "没有可备份的内容（scope=" + scope + "）");

            target = BackupStore.UniquePath(baseName, BackupStore.ArchiveExtension);
            var (files, bytes) = BackupStore.WriteZip(entries, target, compress, context.Cancellation);
            if (files == 0)
            {
                BackupStore.TryDelete(target);
                return CapabilityResult.Fail("BACKUP_EMPTY_SCOPE", "备份包里没有任何文件（scope=" + scope + "）");
            }

            var digest = verify == "none" ? "" : "，sha256 " + BackupStore.WriteSidecar(target)[..12];
            var pruned = BackupStore.PruneOld(BackupStore.List(), keep, instanceId);
            var notes = compress == "zstd" ? "；本机未找到 zstd，已用 zip 的 Deflate 压缩" : "";
            if (pruned.Count > 0)
                notes += "；清理 " + pruned.Count + " 份旧备份";

            return CapabilityResult.Success(
                "已创建备份 " + Path.GetFileName(target) + "（" + files + " 个文件、"
                + BackupStore.Human(bytes) + digest + notes + "）",
                new[] { target });
        }
        catch (Exception ex)
        {
            if (target.Length > 0)
                BackupStore.TryDelete(target);
            return CapabilityResult.Fail("BACKUP_CREATE_FAILED", "创建备份失败：" + ex.Message);
        }
    }

    // ------------------------------------------------------------ 清单

    private static CapabilityResult ListAll(CapabilityContext context)
    {
        var format = context.Get("format", "txt");
        var sort = context.Get("sort", "date").ToLowerInvariant();
        var age = context.Get("age", "all");
        var group = context.Get("group", "none").ToLowerInvariant();
        var withHash = context.GetBool("withHash", false);
        var filter = context.Get("instanceId");

        if (context.DryRun)
            return CapabilityResult.Planned("将列出 backups 目录的归档（group=" + group + "，age=" + age + "）");

        var entries = BackupStore.List()
            .Where(e => filter.Length == 0 || string.Equals(e.InstanceId, filter, StringComparison.OrdinalIgnoreCase))
            .Where(e => BackupStore.MatchesAge(e.CreatedAt, age))
            .ToList();

        var columns = new List<string> { "文件", "实例", "标签", "创建时间", "大小" };
        if (group != "none")
            columns.Insert(0, "分组");
        if (withHash)
            columns.Add("SHA256");

        var ordered = group switch
        {
            "instance" => entries.OrderBy(e => e.InstanceId, StringComparer.OrdinalIgnoreCase)
                .ThenByDescending(e => e.CreatedAt).ToList(),
            "tag" => entries.OrderBy(e => e.Label, StringComparer.OrdinalIgnoreCase)
                .ThenByDescending(e => e.CreatedAt).ToList(),
            _ => entries,
        };

        ordered = sort switch
        {
            "size" => ordered.OrderByDescending(e => e.SizeBytes).ToList(),
            "name" => ordered.OrderBy(e => e.FileName, StringComparer.OrdinalIgnoreCase).ToList(),
            _ => ordered.OrderByDescending(e => e.CreatedAt).ToList(),
        };

        var rows = new List<IReadOnlyDictionary<string, string>>();
        foreach (var entry in ordered)
        {
            var row = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["文件"] = entry.FileName,
                ["实例"] = entry.InstanceId.Length == 0 ? "-" : entry.InstanceId,
                ["标签"] = entry.Label.Length == 0 ? "-" : entry.Label,
                ["创建时间"] = entry.CreatedAt.LocalDateTime.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
                ["大小"] = BackupStore.Human(entry.SizeBytes),
            };

            if (group != "none")
                row["分组"] = GroupKeyOf(entry, group);
            if (withHash)
                row["SHA256"] = SafeSha(entry.FullPath);

            rows.Add(row);
        }

        var total = entries.Sum(e => e.SizeBytes);
        var table = ReportTable.Render("备份清单", columns, rows, format);
        return CapabilityResult.Success(
            "共 " + entries.Count + " 份备份，合计 " + BackupStore.Human(total) + Environment.NewLine + table);
    }

    private static string SafeSha(string path)
    {
        try
        {
            return BackupStore.Sha256Of(path);
        }
        catch (IOException)
        {
            return "读取失败";
        }
        catch (UnauthorizedAccessException)
        {
            return "读取失败";
        }
    }

    private static string GroupKeyOf(BackupEntry entry, string group) => group switch
    {
        "instance" => entry.InstanceId.Length == 0 ? "(未知实例)" : entry.InstanceId,
        "tag" => entry.Label.Length == 0 ? "(无标签)" : entry.Label,
        "day" => entry.CreatedAt.LocalDateTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        _ => "",
    };

    // ------------------------------------------------------------ 还原

    private static CapabilityResult Restore(CapabilityContext context)
    {
        var instanceId = context.Get("instanceId");
        var name = context.Get("name");
        if (instanceId.Length == 0)
            return CapabilityResult.Fail("BACKUP_NO_INSTANCE", "缺少目标实例 id");
        if (name.Length == 0)
            return CapabilityResult.Fail("BACKUP_NO_NAME", "缺少备份文件名");

        var entry = BackupStore.Find(name);
        if (entry is null)
            return CapabilityResult.Fail("BACKUP_NOT_FOUND", "找不到备份：" + name);

        var instanceDir = DirOf(instanceId);
        var scope = context.Get("scope", "instance").ToLowerInvariant();
        var overwrite = context.GetBool("overwrite", true);
        var park = context.GetBool("parkExisting", true);
        var verify = context.Get("verify", "sha").ToLowerInvariant();
        var password = context.Get("password");

        if (entry.Encrypted && password.Length == 0)
            return CapabilityResult.Fail("BACKUP_NEED_PASSWORD", "该备份已加密，请填写口令再还原");

        var sidecar = BackupStore.ReadSidecar(entry.FullPath);
        var verifyNote = "";
        if (verify != "none" && sidecar is not null)
        {
            var actual = SafeSha(entry.FullPath);
            if (!string.Equals(actual, sidecar, StringComparison.OrdinalIgnoreCase))
                return CapabilityResult.Fail("BACKUP_SHA_MISMATCH", "摘要不符，归档可能已损坏：" + entry.FileName);
            verifyNote = "，摘要一致";
        }
        else if (verify != "none")
        {
            verifyNote = "，无摘要对照";
        }

        if (context.DryRun)
            return CapabilityResult.Planned("将把 " + entry.FileName + " 还原到 " + instanceDir
                                            + "（scope=" + scope + "，parkExisting=" + park + verifyNote + "）");

        var decrypted = "";
        try
        {
            Directory.CreateDirectory(instanceDir);
            var archive = entry.FullPath;
            if (entry.Encrypted)
            {
                decrypted = BackupCipher.DecryptToTemp(entry.FullPath, password, context.Cancellation);
                archive = decrypted;
            }

            var parked = park ? ParkExisting(instanceDir, archive, scope) : "";
            var (restored, skipped) = BackupStore.ExtractZip(archive, instanceDir, scope, overwrite);
            if (restored == 0 && skipped == 0)
                return CapabilityResult.Fail("BACKUP_RESTORE_EMPTY", "归档里没有可还原到该范围的条目");

            if (context.GetBool("deleteAfter", false))
                BackupStore.TryDelete(entry.FullPath);

            var parts = new List<string>
            {
                "已还原 " + restored + " 个文件到 " + instanceId,
            };
            if (skipped > 0)
                parts.Add("跳过 " + skipped + " 个已存在文件");
            if (parked.Length > 0)
                parts.Add("原目录已挪到 " + Path.GetFileName(parked));
            if (verifyNote.Length > 0)
                parts.Add(verifyNote.TrimStart('，'));

            return CapabilityResult.Success(string.Join("；", parts) + "。", new[] { instanceDir });
        }
        catch (Exception ex)
        {
            return CapabilityResult.Fail("BACKUP_RESTORE_FAILED", "还原失败：" + ex.Message);
        }
        finally
        {
            if (decrypted.Length > 0)
            {
                try
                {
                    File.Delete(decrypted);
                }
                catch (IOException)
                {
                    // 临时文件删不掉不影响还原结果。
                }
            }
        }
    }

    /// <summary>还原前把会被覆盖的顶层目录挪到 backups/parked-时间戳 下，返回停放目录；没有可挪的返回空串。</summary>
    private static string ParkExisting(string instanceDir, string archivePath, string scope)
    {
        var tops = new List<string>();
        try
        {
            using var zip = System.IO.Compression.ZipFile.OpenRead(archivePath);
            foreach (var entry in zip.Entries)
            {
                if (!BackupStore.ScopeWants(entry.FullName, scope))
                    continue;
                var normalized = entry.FullName.Replace('\\', '/');
                var slash = normalized.IndexOf('/');
                var top = slash < 0 ? normalized : normalized[..slash];
                if (top.Length > 0 && !tops.Contains(top, StringComparer.OrdinalIgnoreCase))
                    tops.Add(top);
            }
        }
        catch (InvalidDataException)
        {
            return "";
        }

        var parkedRoot = Path.Combine(BackupStore.Root,
            "parked-" + DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture));
        var moved = 0;

        foreach (var top in tops)
        {
            var source = Path.Combine(instanceDir, top);
            if (!File.Exists(source) && !Directory.Exists(source))
                continue;

            Directory.CreateDirectory(parkedRoot);
            var destination = Path.Combine(parkedRoot, top);
            try
            {
                if (Directory.Exists(source))
                    Directory.Move(source, destination);
                else
                    File.Move(source, destination, overwrite: true);
                moved++;
            }
            catch (IOException)
            {
                // 单个条目挪不动就保留原地，覆盖策略继续按 overwrite 决定。
            }
            catch (UnauthorizedAccessException)
            {
            }
        }

        return moved == 0 ? "" : parkedRoot;
    }

    // ------------------------------------------------------------ 删除

    private static CapabilityResult Delete(CapabilityContext context)
    {
        var mode = context.Get("mode", "age").ToLowerInvariant();
        var name = context.Get("name");
        var instanceId = context.Get("instanceId");
        var age = context.Get("age", "all");
        var includeEncrypted = context.GetBool("includeEncrypted", true);
        var reportOnly = context.GetBool("reportOnly", false);
        var format = context.Get("format", "txt");

        var all = BackupStore.List();
        var targets = new List<BackupEntry>();

        switch (mode)
        {
            case "name":
                var single = BackupStore.Find(name);
                if (single is null)
                    return CapabilityResult.Fail("BACKUP_NOT_FOUND", "找不到备份：" + name);
                targets.Add(single);
                break;

            case "instance":
                if (instanceId.Length == 0)
                    return CapabilityResult.Fail("BACKUP_NO_INSTANCE", "按实例删除时必须填实例 id");
                targets.AddRange(all.Where(e => string.Equals(e.InstanceId, instanceId, StringComparison.OrdinalIgnoreCase)));
                break;

            default:
                targets.AddRange(all.Where(e => BackupStore.MatchesAge(e.CreatedAt, age)));
                break;
        }

        if (!includeEncrypted)
            targets = targets.Where(e => !e.Encrypted).ToList();

        if (targets.Count == 0)
            return CapabilityResult.Success("没有符合条件的备份可删除");

        var columns = new[] { "文件", "实例", "大小", "结果" };
        if (reportOnly || context.DryRun)
        {
            var preview = targets
                .OrderByDescending(e => e.CreatedAt)
                .Select(e => RowOf(e, "计划删除"))
                .ToList();
            return CapabilityResult.Planned("将删除 " + targets.Count + " 份备份" + Environment.NewLine
                                            + ReportTable.Render("待删除备份", columns, preview, format));
        }

        var rows = new List<IReadOnlyDictionary<string, string>>();
        var removed = 0;
        var freed = 0L;
        foreach (var entry in targets.OrderByDescending(e => e.CreatedAt))
        {
            var size = entry.SizeBytes;
            var ok = BackupStore.TryDelete(entry.FullPath);
            if (ok)
            {
                removed++;
                freed += size;
            }

            rows.Add(RowOf(entry, ok ? "已删除" : "删除失败"));
        }

        return removed == 0
            ? CapabilityResult.Fail("BACKUP_DELETE_FAILED", "没有删除任何文件，可能被占用")
            : CapabilityResult.Success("已删除 " + removed + " 份备份，释放 " + BackupStore.Human(freed)
                                       + Environment.NewLine
                                       + ReportTable.Render("删除结果", columns, rows, format));
    }

    private static IReadOnlyDictionary<string, string> RowOf(BackupEntry entry, string result)
        => new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["文件"] = entry.FileName,
            ["实例"] = entry.InstanceId.Length == 0 ? "-" : entry.InstanceId,
            ["大小"] = BackupStore.Human(entry.SizeBytes),
            ["结果"] = result,
        };

    // ------------------------------------------------------------ 校验

    private static CapabilityResult Verify(CapabilityContext context)
    {
        var name = context.Get("name");
        var format = context.Get("format", "txt");
        var verify = context.Get("verify", "sha").ToLowerInvariant();
        var deep = context.GetBool("deep", true);
        var includeMissing = context.GetBool("includeMissing", true);
        var stopOnFirst = context.GetBool("stopOnFirstError", false);

        var targets = new List<BackupEntry>();
        if (name.Length > 0)
        {
            var one = BackupStore.Find(name);
            if (one is null)
                return CapabilityResult.Fail("BACKUP_NOT_FOUND", "找不到备份：" + name);
            targets.Add(one);
        }
        else
        {
            targets.AddRange(BackupStore.List());
        }

        if (targets.Count == 0)
            return CapabilityResult.Success("还没有任何备份可校验");

        if (context.DryRun)
            return CapabilityResult.Planned("将校验 " + targets.Count + " 份备份（verify=" + verify + "，deep=" + deep + "）");

        var rows = new List<IReadOnlyDictionary<string, string>>();
        var problems = 0;
        var missing = 0;

        foreach (var entry in targets.OrderByDescending(e => e.CreatedAt))
        {
            context.Cancellation.ThrowIfCancellationRequested();

            var findings = new List<string>();
            if (entry.SizeBytes <= 0)
                findings.Add("文件为空");

            if (verify != "none")
            {
                var sidecar = BackupStore.ReadSidecar(entry.FullPath);
                if (sidecar is null)
                {
                    missing++;
                    if (includeMissing)
                        findings.Add("缺少摘要");
                }
                else if (!string.Equals(SafeSha(entry.FullPath), sidecar, StringComparison.OrdinalIgnoreCase))
                {
                    findings.Add("摘要不符");
                }
            }

            if (entry.Encrypted)
            {
                findings.Add("加密归档（跳过 zip 结构检查）");
            }
            else if (deep)
            {
                try
                {
                    var broken = BackupStore.DeepCheck(entry.FullPath, context.Cancellation, out var entries);
                    if (broken > 0)
                        findings.Add(broken + "/" + entries + " 个条目读不出");
                }
                catch (InvalidDataException ex)
                {
                    findings.Add("zip 结构损坏：" + ex.Message);
                }
            }
            else
            {
                try
                {
                    using var zip = System.IO.Compression.ZipFile.OpenRead(entry.FullPath);
                    if (zip.Entries.Count == 0)
                        findings.Add("归档内没有任何条目");
                }
                catch (InvalidDataException)
                {
                    findings.Add("zip 头不可读");
                }
            }

            var bad = findings.Any(f => !f.StartsWith("加密归档", StringComparison.Ordinal)
                                        && !f.StartsWith("缺少摘要", StringComparison.Ordinal));
            if (bad)
                problems++;

            rows.Add(new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["文件"] = entry.FileName,
                ["大小"] = BackupStore.Human(entry.SizeBytes),
                ["结果"] = findings.Count == 0 ? "正常" : string.Join("、", findings),
            });

            if (bad && stopOnFirst)
                break;
        }

        var table = ReportTable.Render("备份校验", new[] { "文件", "大小", "结果" }, rows, format);
        if (problems > 0)
            return CapabilityResult.Fail("BACKUP_VERIFY_FAILED",
                "发现 " + problems + " 份备份有问题" + Environment.NewLine + table);

        var note = missing > 0 ? "（其中 " + missing + " 份缺摘要）" : "";
        return CapabilityResult.Success("已校验 " + rows.Count + " 份备份，全部可读" + note + Environment.NewLine + table);
    }

    // ------------------------------------------------------------ 差异

    private static CapabilityResult Diff(CapabilityContext context)
    {
        var leftName = context.Get("left");
        var rightName = context.Get("right");
        if (leftName.Length == 0 || rightName.Length == 0)
            return CapabilityResult.Fail("BACKUP_NO_NAME", "需要同时给出 left 与 right 两个归档");

        var left = BackupStore.Find(leftName);
        var right = BackupStore.Find(rightName);
        if (left is null)
            return CapabilityResult.Fail("BACKUP_NOT_FOUND", "找不到左侧备份：" + leftName);
        if (right is null)
            return CapabilityResult.Fail("BACKUP_NOT_FOUND", "找不到右侧备份：" + rightName);

        if (context.DryRun)
            return CapabilityResult.Planned("将比较 " + left.FileName + " 与 " + right.FileName);

        var password = context.Get("password");
        var format = context.Get("format", "txt");
        var depth = context.Get("depth", "contents").ToLowerInvariant();
        var includeUnchanged = context.GetBool("includeUnchanged", false);
        var ignoreCase = context.GetBool("ignoreCase", true);

        if ((left.Encrypted || right.Encrypted) && password.Length == 0)
            return CapabilityResult.Fail("BACKUP_NEED_PASSWORD", "归档已加密，请填写口令再比较");

        var tempLeft = "";
        var tempRight = "";
        try
        {
            var leftPath = left.FullPath;
            if (left.Encrypted)
            {
                tempLeft = BackupCipher.DecryptToTemp(left.FullPath, password, context.Cancellation);
                leftPath = tempLeft;
            }

            var rightPath = right.FullPath;
            if (right.Encrypted)
            {
                tempRight = BackupCipher.DecryptToTemp(right.FullPath, password, context.Cancellation);
                rightPath = tempRight;
            }

            var comparer = ignoreCase ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
            var a = new Dictionary<string, long>(BackupStore.ReadEntries(leftPath), comparer);
            var b = new Dictionary<string, long>(BackupStore.ReadEntries(rightPath), comparer);

            var names = new SortedSet<string>(comparer);
            foreach (var key in a.Keys)
                names.Add(key);
            foreach (var key in b.Keys)
                names.Add(key);

            var rows = new List<IReadOnlyDictionary<string, string>>();
            var added = 0;
            var removedCount = 0;
            var changed = 0;
            var unchanged = 0;

            foreach (var entryName in names)
            {
                var inLeft = a.TryGetValue(entryName, out var leftSize);
                var inRight = b.TryGetValue(entryName, out var rightSize);

                string state;
                if (inLeft && inRight)
                {
                    if (depth == "contents" && leftSize != rightSize)
                    {
                        state = "体积变化";
                        changed++;
                    }
                    else
                    {
                        state = "未变化";
                        unchanged++;
                    }
                }
                else if (inRight)
                {
                    state = "新增";
                    added++;
                }
                else
                {
                    state = "删除";
                    removedCount++;
                }

                if (state == "未变化" && !includeUnchanged)
                    continue;

                rows.Add(new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["条目"] = entryName,
                    ["变化"] = state,
                    ["左侧"] = inLeft ? BackupStore.Human(leftSize) : "-",
                    ["右侧"] = inRight ? BackupStore.Human(rightSize) : "-",
                });
            }

            var sorted = SortDiffRows(rows, context.Get("sort", "date"));
            var table = ReportTable.Render("备份差异", new[] { "条目", "变化", "左侧", "右侧" }, sorted, format);
            return CapabilityResult.Success(
                "比较 " + left.FileName + " → " + right.FileName + "：新增 " + added + "、删除 " + removedCount
                + "、体积变化 " + changed + "、未变化 " + unchanged + Environment.NewLine + table);
        }
        catch (Exception ex)
        {
            return CapabilityResult.Fail("BACKUP_DIFF_FAILED", "比较失败：" + ex.Message);
        }
        finally
        {
            DeleteQuietly(tempLeft);
            DeleteQuietly(tempRight);
        }
    }

    private static List<IReadOnlyDictionary<string, string>> SortDiffRows(
        List<IReadOnlyDictionary<string, string>> rows, string sort)
    {
        if (sort == "name")
            return rows.OrderBy(r => r["条目"], StringComparer.OrdinalIgnoreCase).ToList();
        return rows.OrderBy(r => r["变化"], StringComparer.Ordinal).ThenBy(r => r["条目"], StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static void DeleteQuietly(string path)
    {
        if (path.Length == 0)
            return;
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch (IOException)
        {
            // 临时文件删不掉不影响结果。
        }
    }

    // ------------------------------------------------------------ 导出

    private static CapabilityResult Export(CapabilityContext context)
    {
        var instanceId = context.Get("instanceId");
        if (instanceId.Length == 0)
            return CapabilityResult.Fail("BACKUP_NO_INSTANCE", "缺少实例 id");

        var instanceDir = DirOf(instanceId);
        if (!Directory.Exists(instanceDir))
            return CapabilityResult.Fail("BACKUP_INSTANCE_MISSING", "实例目录不存在：" + instanceId);

        var scope = context.Get("scope", "all").ToLowerInvariant();
        var compress = context.Get("compress", "zip").ToLowerInvariant();
        var verify = context.Get("verify", "sha").ToLowerInvariant();
        var destination = context.Get("destination", "backups").ToLowerInvariant();
        var targetRoot = context.Get("targetRoot").Trim().Trim('"');
        var keep = BackupStore.KeepOf(context.Get("prune", "keep7"));
        var label = BackupStore.Sanitize(context.Get("label", ""));

        var includeSaves = scope is "all" or "instance" or "saves";
        var includeMods = scope is "all" or "instance" or "mods";
        var includeConfig = scope is "all" or "instance" or "config";

        var baseName = BackupStore.BuildName(instanceId, label);
        if (destination == "external" && targetRoot.Length == 0)
            return CapabilityResult.Fail("BACKUP_NO_TARGET_ROOT", "导出到外部目录时必须填写 targetRoot");

        if (context.DryRun)
            return CapabilityResult.Planned("将导出实例 " + instanceId + " 为 " + baseName + ".zip（"
                                            + (destination == "external" ? targetRoot : "backups") + "）");

        string? temp = null;
        try
        {
            temp = InstanceRegistry.ExportInstanceZip(instanceId, includeMods, includeConfig, includeSaves);
            if (temp is null || !File.Exists(temp))
                return CapabilityResult.Fail("BACKUP_EXPORT_FAILED", "实例导出接口没有产出归档");

            string target;
            if (destination == "external")
            {
                Directory.CreateDirectory(targetRoot);
                target = Path.Combine(targetRoot, baseName + BackupStore.ArchiveExtension);
            }
            else
            {
                BackupStore.EnsureRoot();
                target = BackupStore.UniquePath(baseName, BackupStore.ArchiveExtension);
            }

            File.Move(temp, target, overwrite: true);
            temp = null;

            var notes = "";
            if (compress == "none")
            {
                var recompressed = target + ".store";
                var (files, bytes) = BackupStore.Recompress(target, recompressed, "store", context.Cancellation);
                if (files > 0)
                {
                    File.Move(recompressed, target, overwrite: true);
                    notes += "；已按 none 重写为仅打包（" + BackupStore.Human(bytes) + "）";
                }
                else
                {
                    DeleteQuietly(recompressed);
                }
            }
            else if (compress == "zstd")
            {
                notes += "；本机未接入 zstd，压缩仍由 zip 的 Deflate 完成";
            }

            if (verify != "none")
            {
                BackupStore.WriteSidecar(target);
                notes += "；已写 sha256 摘要";
            }

            if (destination != "external")
            {
                var pruned = BackupStore.PruneOld(BackupStore.List(), keep, instanceId);
                if (pruned.Count > 0)
                    notes += "；清理 " + pruned.Count + " 份旧备份";
            }

            return CapabilityResult.Success(
                "已导出 " + Path.GetFileName(target) + "（" + BackupStore.Human(new FileInfo(target).Length)
                + notes + "）",
                new[] { target });
        }
        catch (Exception ex)
        {
            return CapabilityResult.Fail("BACKUP_EXPORT_FAILED", "导出失败：" + ex.Message);
        }
        finally
        {
            DeleteQuietly(temp ?? "");
        }
    }

    // ------------------------------------------------------------ 导入

    private static CapabilityResult Import(CapabilityContext context)
    {
        var raw = context.Get("zipPath").Trim().Trim('"');
        if (raw.Length == 0)
            return CapabilityResult.Fail("BACKUP_NO_NAME", "缺少要导入的归档");

        var source = context.Get("source", "backups").ToLowerInvariant();
        var mode = context.Get("mode", "new").ToLowerInvariant();
        var verify = context.Get("verify", "sha").ToLowerInvariant();
        var keepArchive = context.GetBool("keepArchive", true);
        var format = context.Get("format", "txt");
        var targetId = context.Get("targetInstanceId").Trim();

        string path;
        if (source == "backups")
        {
            var found = BackupStore.Find(raw);
            if (found is null)
                return CapabilityResult.Fail("BACKUP_NOT_FOUND", "backups 目录里没有这个归档：" + raw);
            path = found.FullPath;
        }
        else
        {
            path = raw;
        }

        if (!File.Exists(path))
            return CapabilityResult.Fail("BACKUP_NOT_FOUND", "归档文件不存在：" + path);

        var entry = BackupStore.Read(path);
        if (entry is not null && entry.Encrypted)
            return CapabilityResult.Fail("BACKUP_ENCRYPTED_IMPORT", "加密归档要先还原成实例，不能直接当 zip 导入");

        var verifyNote = "";
        if (verify != "none")
        {
            var sidecar = BackupStore.ReadSidecar(path);
            if (sidecar is null)
            {
                verifyNote = "无摘要对照";
            }
            else if (!string.Equals(SafeSha(path), sidecar, StringComparison.OrdinalIgnoreCase))
            {
                return CapabilityResult.Fail("BACKUP_SHA_MISMATCH", "摘要不符，导入已中止");
            }
            else
            {
                verifyNote = "摘要一致";
            }
        }

        if (mode == "existing" && targetId.Length == 0)
            return CapabilityResult.Fail("BACKUP_NO_INSTANCE", "复用实例时必须填写 targetInstanceId");

        if (context.DryRun)
            return CapabilityResult.Planned("将把 " + Path.GetFileName(path) + " 导入为实例（mode=" + mode + "）");

        try
        {
            var newId = InstanceRegistry.ImportInstanceZip(path, targetId.Length == 0 ? null : targetId);
            if (!keepArchive && source == "backups")
                BackupStore.TryDelete(path);

            var rows = new List<IReadOnlyDictionary<string, string>>
            {
                new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["归档"] = Path.GetFileName(path),
                    ["实例"] = newId,
                    ["模式"] = mode,
                    ["摘要核对"] = verifyNote.Length == 0 ? "跳过" : verifyNote,
                    ["归档处理"] = keepArchive ? "保留" : "已清理",
                },
            };

            return CapabilityResult.Success(
                "已导入为实例 " + newId + "（" + (verifyNote.Length == 0 ? "未核对摘要" : verifyNote) + "）"
                + Environment.NewLine
                + ReportTable.Render("导入结果", new[] { "归档", "实例", "模式", "摘要核对", "归档处理" }, rows, format),
                new[] { DirOf(newId) });
        }
        catch (Exception ex)
        {
            return CapabilityResult.Fail("BACKUP_IMPORT_FAILED", "导入失败：" + ex.Message);
        }
    }

    // ------------------------------------------------------------ 备份计划

    private static CapabilityResult ScheduleSet(CapabilityContext context)
    {
        var interval = context.Get("interval", "daily").ToLowerInvariant();
        var scope = context.Get("scope", "instance").ToLowerInvariant();
        var compress = context.Get("compress", "zip").ToLowerInvariant();
        var prune = context.Get("prune", "keep7").ToLowerInvariant();
        var verify = context.Get("verify", "sha").ToLowerInvariant();
        var instanceId = context.Get("instanceId").Trim();
        var label = BackupStore.Sanitize(context.Get("label", ""));

        var path = Path.Combine(BackupStore.Root, BackupStore.ScheduleFileName);
        var next = NextRunOf(interval);

        if (context.DryRun)
            return CapabilityResult.Planned("将写入备份计划：间隔 " + interval + "、范围 " + scope
                                            + (next is null ? "（手工触发）" : "，下次 " + DescribeTime(next.Value)));

        try
        {
            BackupStore.EnsureRoot();
            var schedule = new BackupSchedule
            {
                Interval = interval,
                Scope = scope,
                Compress = compress,
                Prune = prune,
                Verify = verify,
                InstanceId = instanceId,
                Label = label,
                UpdatedAt = DateTimeOffset.Now,
                NextRun = next,
            };

            SL.Data.Storage.AtomicJsonFile.Save(path, schedule);

            var rows = new List<IReadOnlyDictionary<string, string>>
            {
                ScheduleRow(schedule),
            };

            return CapabilityResult.Success(
                "已保存备份计划：" + (next is null ? "仅手工触发" : "下次执行 " + DescribeTime(next.Value))
                + Environment.NewLine
                + ReportTable.Render("备份计划", new[] { "间隔", "范围", "压缩", "保留", "摘要", "实例", "标签", "下次执行" },
                    rows, "txt"),
                new[] { path });
        }
        catch (Exception ex)
        {
            return CapabilityResult.Fail("BACKUP_SCHEDULE_FAILED", "写入备份计划失败：" + ex.Message);
        }
    }

    private static CapabilityResult ScheduleClear(CapabilityContext context)
    {
        var path = Path.Combine(BackupStore.Root, BackupStore.ScheduleFileName);
        var mode = context.Get("mode", "config").ToLowerInvariant();
        var age = context.Get("age", "all");
        var includeEncrypted = context.GetBool("includeEncrypted", true);
        var reportOnly = context.GetBool("reportOnly", false);
        var instanceId = context.Get("instanceId").Trim();
        var format = context.Get("format", "txt");

        var hasConfig = File.Exists(path);
        var files = mode == "config-and-files"
            ? BackupStore.List()
                .Where(e => instanceId.Length == 0
                            || string.Equals(e.InstanceId, instanceId, StringComparison.OrdinalIgnoreCase))
                .Where(e => BackupStore.MatchesAge(e.CreatedAt, age))
                .Where(e => includeEncrypted || !e.Encrypted)
                .ToList()
            : new List<BackupEntry>();

        if (!hasConfig && files.Count == 0)
            return CapabilityResult.Success("当前没有备份计划，也没有符合条件的旧归档");

        if (context.DryRun || reportOnly)
        {
            var preview = files.Select(e => RowOf(e, "计划删除")).ToList();
            var message = "将删除备份计划配置" + (hasConfig ? "" : "（当前不存在）")
                          + (files.Count > 0 ? "，并清理 " + files.Count + " 份旧归档" : "");
            return CapabilityResult.Planned(message + Environment.NewLine
                                            + ReportTable.Render("待清理备份", new[] { "文件", "实例", "大小", "结果" },
                                                preview, format));
        }

        try
        {
            if (hasConfig)
                File.Delete(path);

            var removed = 0;
            var freed = 0L;
            foreach (var entry in files)
            {
                if (!BackupStore.TryDelete(entry.FullPath))
                    continue;
                removed++;
                freed += entry.SizeBytes;
            }

            var parts = new List<string>();
            if (hasConfig)
                parts.Add("已删除备份计划");
            if (removed > 0)
                parts.Add("清理 " + removed + " 份旧归档（释放 " + BackupStore.Human(freed) + "）");

            return CapabilityResult.Success(
                parts.Count == 0 ? "没有需要清理的内容" : string.Join("；", parts),
                hasConfig ? new[] { path } : null);
        }
        catch (Exception ex)
        {
            return CapabilityResult.Fail("BACKUP_SCHEDULE_FAILED", "清除备份计划失败：" + ex.Message);
        }
    }

    private static CapabilityResult ScheduleList(CapabilityContext context)
    {
        var path = Path.Combine(BackupStore.Root, BackupStore.ScheduleFileName);
        var format = context.Get("format", "txt");
        var detail = context.Get("detail", "full").ToLowerInvariant();
        var includeHistory = context.GetBool("includeHistory", false);
        var includeNextRun = context.GetBool("includeNextRun", true);
        var sort = context.Get("sort", "date").ToLowerInvariant();
        var instanceId = context.Get("instanceId").Trim();

        if (context.DryRun)
            return CapabilityResult.Planned("将读取 " + path);

        if (!File.Exists(path))
            return CapabilityResult.Success("尚未设置备份计划（" + path + " 不存在）");

        var schedule = SL.Data.Storage.AtomicJsonFile.Load<BackupSchedule>(path);
        var message = new System.Text.StringBuilder();
        message.Append("当前备份计划：间隔 ").Append(schedule.Interval)
            .Append("，范围 ").Append(schedule.Scope)
            .Append("，压缩 ").Append(schedule.Compress)
            .Append("，保留 ").Append(schedule.Prune)
            .Append("，摘要 ").Append(schedule.Verify)
            .Append("，实例 ").Append(schedule.InstanceId.Length == 0 ? "全部" : schedule.InstanceId);

        if (detail == "full")
        {
            message.Append("，标签 ").Append(schedule.Label.Length == 0 ? "无" : schedule.Label);
            message.Append("，更新于 ").Append(DescribeTime(schedule.UpdatedAt));
        }

        if (includeNextRun)
        {
            message.Append("，下次执行 ")
                .Append(schedule.NextRun is null ? "未安排（手工触发）" : DescribeTime(schedule.NextRun.Value));
        }

        if (includeHistory)
        {
            var history = BackupStore.List()
                .Where(e => instanceId.Length == 0
                            || string.Equals(e.InstanceId, instanceId, StringComparison.OrdinalIgnoreCase))
                .Where(e => e.CreatedAt >= schedule.UpdatedAt.AddMinutes(-1))
                .ToList();

            history = sort switch
            {
                "size" => history.OrderByDescending(e => e.SizeBytes).ToList(),
                "name" => history.OrderBy(e => e.FileName, StringComparer.OrdinalIgnoreCase).ToList(),
                _ => history.OrderByDescending(e => e.CreatedAt).ToList(),
            };

            var rows = history.Select(e => RowOf(e, BackupStore.Human(e.SizeBytes))).ToList();
            if (rows.Count > 0)
            {
                message.AppendLine();
                message.Append(ReportTable.Render("计划生效后的归档",
                    new[] { "文件", "实例", "大小", "结果" }, rows, format));
            }
            else
            {
                message.AppendLine().Append("计划生效后还没有产生归档。");
            }
        }

        return CapabilityResult.Success(message.ToString());
    }

    private static IReadOnlyDictionary<string, string> ScheduleRow(BackupSchedule schedule)
        => new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["间隔"] = schedule.Interval,
            ["范围"] = schedule.Scope,
            ["压缩"] = schedule.Compress,
            ["保留"] = schedule.Prune,
            ["摘要"] = schedule.Verify,
            ["实例"] = schedule.InstanceId.Length == 0 ? "全部" : schedule.InstanceId,
            ["标签"] = schedule.Label.Length == 0 ? "无" : schedule.Label,
            ["下次执行"] = schedule.NextRun is null ? "手工触发" : DescribeTime(schedule.NextRun.Value),
        };

    private static DateTimeOffset? NextRunOf(string interval) => interval.ToLowerInvariant() switch
    {
        "6h" => DateTimeOffset.Now.AddHours(6),
        "12h" => DateTimeOffset.Now.AddHours(12),
        "daily" => DateTimeOffset.Now.AddDays(1),
        "weekly" => DateTimeOffset.Now.AddDays(7),
        _ => null,
    };

    private static string DescribeTime(DateTimeOffset time)
        => time.LocalDateTime.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);

    // ------------------------------------------------------------ 裁剪

    private static CapabilityResult Prune(CapabilityContext context)
    {
        var scope = context.Get("scope", "all").ToLowerInvariant();
        var instanceId = context.Get("instanceId").Trim();
        var keep = BackupStore.KeepOf(context.Get("prune", "keep7"));
        var includeEncrypted = context.GetBool("includeEncrypted", true);
        var listOnly = context.GetBool("listOnly", false);
        var format = context.Get("format", "txt");

        if (scope == "instance" && instanceId.Length == 0)
            return CapabilityResult.Fail("BACKUP_NO_INSTANCE", "scope=instance 时必须填写实例 id");

        var only = scope == "instance" ? instanceId : "";
        var entries = BackupStore.List()
            .Where(e => includeEncrypted || !e.Encrypted)
            .ToList();

        if (entries.Count == 0)
            return CapabilityResult.Success("还没有任何备份需要裁剪");

        var groups = entries
            .Where(e => only.Length == 0 || string.Equals(e.InstanceId, only, StringComparison.OrdinalIgnoreCase))
            .GroupBy(e => e.InstanceId.Length == 0 ? "(未知实例)" : e.InstanceId, StringComparer.OrdinalIgnoreCase);

        var stale = new List<BackupEntry>();
        foreach (var group in groups)
            stale.AddRange(group.OrderByDescending(e => e.CreatedAt).Skip(keep));

        if (stale.Count == 0)
            return CapabilityResult.Success("按 " + context.Get("prune", "keep7") + " 策略没有需要裁剪的备份");

        var columns = new[] { "文件", "实例", "大小", "结果" };
        if (listOnly || context.DryRun)
        {
            var preview = stale.OrderByDescending(e => e.CreatedAt).Select(e => RowOf(e, "计划删除")).ToList();
            return CapabilityResult.Planned("将裁剪 " + stale.Count + " 份旧备份" + Environment.NewLine
                                            + ReportTable.Render("待裁剪备份", columns, preview, format));
        }

        var rows = new List<IReadOnlyDictionary<string, string>>();
        var removed = 0;
        var freed = 0L;
        foreach (var entry in stale.OrderByDescending(e => e.CreatedAt))
        {
            var ok = BackupStore.TryDelete(entry.FullPath);
            if (ok)
            {
                removed++;
                freed += entry.SizeBytes;
            }

            rows.Add(RowOf(entry, ok ? "已删除" : "删除失败"));
        }

        return removed == 0
            ? CapabilityResult.Fail("BACKUP_PRUNE_FAILED", "没有删除任何文件，可能被占用")
            : CapabilityResult.Success("已裁剪 " + removed + " 份旧备份，释放 " + BackupStore.Human(freed)
                                       + Environment.NewLine
                                       + ReportTable.Render("裁剪结果", columns, rows, format));
    }

    // ------------------------------------------------------------ 加密

    private static CapabilityResult Encrypt(CapabilityContext context)
    {
        var password = context.Get("password");
        if (password.Length == 0)
            return CapabilityResult.Fail("BACKUP_NEED_PASSWORD", "缺少加密口令");

        var scope = context.Get("scope", "single").ToLowerInvariant();
        var iterations = BackupCipher.IterationsOf(context.Get("keyStretch", "normal"));
        var chunk = BackupCipher.ChunkOf(context.Get("chunks", "1m"));
        var keepOriginal = context.GetBool("keepOriginal", true);
        var verify = context.GetBool("verify", true);
        var name = context.Get("name");
        var instanceId = context.Get("instanceId").Trim();

        var all = BackupStore.List();
        var targets = new List<BackupEntry>();

        switch (scope)
        {
            case "single":
                var one = BackupStore.Find(name);
                if (one is null)
                    return CapabilityResult.Fail("BACKUP_NOT_FOUND", "找不到备份：" + name);
                targets.Add(one);
                break;

            case "instance":
                if (instanceId.Length == 0)
                    return CapabilityResult.Fail("BACKUP_NO_INSTANCE", "按实例加密时必须填写 instanceId");
                targets.AddRange(all.Where(e => string.Equals(e.InstanceId, instanceId, StringComparison.OrdinalIgnoreCase)));
                break;

            default:
                targets.AddRange(all);
                break;
        }

        targets = targets.Where(e => !e.Encrypted).ToList();
        if (targets.Count == 0)
            return CapabilityResult.Success("没有需要加密的归档（可能都已经是 .slbe）");

        if (context.DryRun)
            return CapabilityResult.Planned("将加密 " + targets.Count + " 份归档（PBKDF2 "
                                            + iterations.ToString(CultureInfo.InvariantCulture) + " 次迭代）");

        var encrypted = 0;
        var failed = new List<string>();
        var bytes = 0L;

        foreach (var entry in targets)
        {
            var targetPath = Path.ChangeExtension(entry.FullPath, BackupStore.EncryptedExtension);
            try
            {
                bytes += BackupCipher.Encrypt(entry.FullPath, targetPath, password, iterations, chunk,
                    context.Cancellation);

                if (verify && !BackupCipher.VerifyPassword(targetPath, password, context.Cancellation))
                {
                    BackupStore.TryDelete(targetPath);
                    failed.Add(entry.FileName + "（口令复核失败）");
                    continue;
                }

                if (!keepOriginal)
                    BackupStore.TryDelete(entry.FullPath);

                encrypted++;
            }
            catch (Exception ex)
            {
                BackupStore.TryDelete(targetPath);
                failed.Add(entry.FileName + "（" + ex.Message + "）");
            }
        }

        var note = failed.Count == 0 ? "" : "；失败 " + failed.Count + " 份：" + string.Join("、", failed);
        if (encrypted == 0)
            return CapabilityResult.Fail("BACKUP_ENCRYPT_FAILED", "没有成功加密任何归档" + note);

        return CapabilityResult.Success(
            "已加密 " + encrypted + " 份归档（共 " + BackupStore.Human(bytes) + "）"
            + (keepOriginal ? "，原归档保留" : "，原归档已删除") + note,
            targets.Where(e => File.Exists(Path.ChangeExtension(e.FullPath, BackupStore.EncryptedExtension)))
                .Select(e => Path.ChangeExtension(e.FullPath, BackupStore.EncryptedExtension))
                .ToList());
    }

    // ------------------------------------------------------------ 重压缩

    private static CapabilityResult Compress(CapabilityContext context)
    {
        var name = context.Get("name");
        if (name.Length == 0)
            return CapabilityResult.Fail("BACKUP_NO_NAME", "缺少要重压缩的归档文件名");

        var entry = BackupStore.Find(name);
        if (entry is null)
            return CapabilityResult.Fail("BACKUP_NOT_FOUND", "找不到备份：" + name);
        if (entry.Encrypted)
            return CapabilityResult.Fail("BACKUP_IS_ENCRYPTED", "加密归档不能直接重压缩，先按口令还原再压缩");

        var level = context.Get("level", "optimal").ToLowerInvariant();
        var keepOriginal = context.GetBool("keepOriginal", true);
        var verify = context.GetBool("verify", true);
        var overwrite = context.GetBool("overwrite", false);
        var format = context.Get("format", "txt");

        var stem = Path.GetFileNameWithoutExtension(entry.FileName);
        var targetPath = keepOriginal
            ? Path.Combine(BackupStore.Root, stem + "-" + level + BackupStore.ArchiveExtension)
            : entry.FullPath;

        if (keepOriginal && File.Exists(targetPath) && !overwrite)
            return CapabilityResult.Fail("BACKUP_TARGET_EXISTS", "目标文件已存在：" + Path.GetFileName(targetPath));

        if (context.DryRun)
            return CapabilityResult.Planned("将把 " + entry.FileName + " 以 " + level + " 级别重写为 "
                                            + Path.GetFileName(targetPath));

        var staging = Path.Combine(BackupStore.Root, stem + ".tmp-" + Guid.NewGuid().ToString("N")[..8]
                                                           + BackupStore.ArchiveExtension);
        try
        {
            var (files, bytes) = BackupStore.Recompress(entry.FullPath, staging, level, context.Cancellation);
            if (files == 0)
            {
                DeleteQuietly(staging);
                return CapabilityResult.Fail("BACKUP_COMPRESS_EMPTY", "归档里没有可重写的条目");
            }

            File.Move(staging, targetPath, overwrite: true);
            if (verify)
                BackupStore.WriteSidecar(targetPath);
            else
                DeleteQuietly(BackupStore.SidecarOf(targetPath));

            var before = entry.SizeBytes;
            var delta = bytes - before;
            var percent = before > 0 ? delta * 100.0 / before : 0d;

            var rows = new List<IReadOnlyDictionary<string, string>>
            {
                new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["归档"] = Path.GetFileName(targetPath),
                    ["级别"] = level,
                    ["条数"] = files.ToString(CultureInfo.InvariantCulture),
                    ["压缩前"] = BackupStore.Human(before),
                    ["压缩后"] = BackupStore.Human(bytes),
                    ["变化"] = percent.ToString("+0.0;-0.0;0.0", CultureInfo.InvariantCulture) + "%",
                },
            };

            return CapabilityResult.Success(
                "已按 " + level + " 重写 " + Path.GetFileName(targetPath) + "（" + BackupStore.Human(before)
                + " → " + BackupStore.Human(bytes) + "）" + Environment.NewLine
                + ReportTable.Render("重压缩结果", new[] { "归档", "级别", "条数", "压缩前", "压缩后", "变化" },
                    rows, format),
                new[] { targetPath });
        }
        catch (Exception ex)
        {
            DeleteQuietly(staging);
            return CapabilityResult.Fail("BACKUP_COMPRESS_FAILED", "重压缩失败：" + ex.Message);
        }
    }

    // ------------------------------------------------------------ 旧启动器迁移

    private static CapabilityResult MigrateFrom(CapabilityContext context)
    {
        var wanted = context.Get("source", "all").ToLowerInvariant();
        var mode = context.Get("mode", "copy").ToLowerInvariant();
        var includeMods = context.GetBool("includeMods", true);
        var includeSaves = context.GetBool("includeSaves", true);
        var includeConfig = context.GetBool("includeConfig", true);
        var manual = context.Get("sourcePath").Trim().Trim('"');
        var wantedId = BackupStore.Sanitize(context.Get("targetInstanceId"));

        if (!includeMods && !includeSaves && !includeConfig)
            return CapabilityResult.Fail("BACKUP_NO_SCOPE", "至少要勾选 mods、saves 或 config 之一");

        var sources = (manual.Length > 0 ? MigrationDetector.ScanPath(manual) : MigrationDetector.ScanAll())
            .Where(s => SourceWants(s, wanted))
            .Where(s => s.CanImport)
            .ToList();

        if (sources.Count == 0)
            return CapabilityResult.Fail("BACKUP_NO_SOURCE", "没有找到可迁移的旧启动器目录");

        var roots = new List<(MigrationSource Source, string Root)>();
        foreach (var source in sources)
        {
            foreach (var root in GameRootsOf(source))
                roots.Add((source, root));
        }

        if (context.DryRun)
            return CapabilityResult.Planned("将从 " + roots.Count + " 个游戏目录迁移（mode=" + mode + "）");

        var rows = new List<IReadOnlyDictionary<string, string>>();
        var done = 0;

        foreach (var (source, root) in roots)
        {
            try
            {
                var entries = ForeignEntries(root, includeMods, includeSaves, includeConfig);
                if (entries.Count == 0)
                    continue;

                if (mode == "archive")
                {
                    BackupStore.EnsureRoot();
                    var baseName = BackupStore.BuildName(Path.GetFileName(root.TrimEnd(Path.DirectorySeparatorChar)),
                        "migrated");
                    var target = BackupStore.UniquePath(baseName, BackupStore.ArchiveExtension);
                    var (files, bytes) = BackupStore.WriteZip(entries, target, "zip", context.Cancellation);
                    if (files == 0)
                    {
                        BackupStore.TryDelete(target);
                        continue;
                    }

                    rows.Add(new Dictionary<string, string>(StringComparer.Ordinal)
                    {
                        ["来源"] = source.DisplayName,
                        ["目录"] = root,
                        ["结果"] = "归档 " + Path.GetFileName(target) + "（" + BackupStore.Human(bytes) + "）",
                    });
                    done++;
                }
                else
                {
                    var newId = UniqueInstanceId(wantedId.Length > 0 ? wantedId : Path.GetFileName(root.TrimEnd(
                        Path.DirectorySeparatorChar)) + "-migrated");
                    var instanceDir = DirOf(newId);
                    Directory.CreateDirectory(instanceDir);
                    var copied = CopyEntries(entries, instanceDir);

                    SL.Data.Storage.AtomicJsonFile.Save(
                        Path.Combine(instanceDir, "meta", "sl-migration.json"),
                        new MigrationNote
                        {
                            SourceKind = source.Kind.ToString(),
                            SourceDisplayName = source.DisplayName,
                            SourceRoot = root,
                            CopiedAt = DateTimeOffset.Now,
                            Entries = copied,
                        });

                    rows.Add(new Dictionary<string, string>(StringComparer.Ordinal)
                    {
                        ["来源"] = source.DisplayName,
                        ["目录"] = root,
                        ["结果"] = "实例 " + newId + "（" + copied.Count + " 项）",
                    });
                    done++;
                }
            }
            catch (Exception ex)
            {
                rows.Add(new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["来源"] = source.DisplayName,
                    ["目录"] = root,
                    ["结果"] = "失败：" + ex.Message,
                });
            }
        }

        if (done == 0)
            return CapabilityResult.Fail("BACKUP_MIGRATE_EMPTY", "旧启动器目录里没有可迁移的内容");

        return CapabilityResult.Success(
            "已从 " + done + " 个目录完成迁移" + Environment.NewLine
            + ReportTable.Render("迁移结果", new[] { "来源", "目录", "结果" }, rows, "txt"));
    }

    private static CapabilityResult MigrateList(CapabilityContext context)
    {
        var wanted = context.Get("source", "all").ToLowerInvariant();
        var format = context.Get("format", "txt");
        var sort = context.Get("sort", "kind").ToLowerInvariant();
        var detail = context.Get("detail", "full").ToLowerInvariant();
        var onlyImportable = context.GetBool("onlyImportable", true);
        var manual = context.Get("sourcePath").Trim().Trim('"');

        if (context.DryRun)
            return CapabilityResult.Planned("将扫描旧启动器目录（source=" + wanted + "）");

        var sources = (manual.Length > 0 ? MigrationDetector.ScanPath(manual) : MigrationDetector.ScanAll())
            .Where(s => SourceWants(s, wanted))
            .Where(s => !onlyImportable || s.CanImport)
            .ToList();

        if (sources.Count == 0)
            return CapabilityResult.Success("本机没有检测到可迁移的旧启动器");

        var ordered = sort switch
        {
            "accounts" => sources.OrderByDescending(s => s.AccountCount).ToList(),
            "instances" => sources.OrderByDescending(s => s.InstanceCount).ToList(),
            _ => sources.OrderBy(s => s.Kind).ToList(),
        };

        var columns = new List<string> { "来源", "类型" };
        if (detail == "full")
            columns.Add("目录");
        columns.AddRange(new[] { "账号", "实例", "版本", "可导入" });

        var rows = new List<IReadOnlyDictionary<string, string>>();
        foreach (var source in ordered)
        {
            var row = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["来源"] = source.DisplayName,
                ["类型"] = source.Kind.ToString(),
                ["账号"] = source.AccountCount.ToString(CultureInfo.InvariantCulture),
                ["实例"] = source.InstanceCount.ToString(CultureInfo.InvariantCulture),
                ["版本"] = source.GameVersionCount.ToString(CultureInfo.InvariantCulture),
                ["可导入"] = source.CanImport ? "是" : "否",
            };

            if (detail == "full")
                row["目录"] = source.RootPath;

            rows.Add(row);
        }

        return CapabilityResult.Success(
            "检测到 " + ordered.Count + " 个旧启动器来源" + Environment.NewLine
            + ReportTable.Render("旧启动器清单", columns, rows, format));
    }

    private static bool SourceWants(MigrationSource source, string wanted) => wanted.ToLowerInvariant() switch
    {
        "hmcl" => source.Kind == LauncherKind.HMCL,
        "multimc" => source.Kind == LauncherKind.MultiMC,
        // PCL 与官方启动器共用 .minecraft 目录，所以把官方与纯 Minecraft 目录都算作 PCL 这一支。
        "pcl" => source.Kind is LauncherKind.Official or LauncherKind.GenericMinecraft,
        _ => true,
    };

    private static List<string> GameRootsOf(MigrationSource source)
    {
        var list = new List<string>();
        var instances = Path.Combine(source.RootPath, "instances");
        if (Directory.Exists(instances))
        {
            try
            {
                foreach (var dir in Directory.EnumerateDirectories(instances))
                {
                    var inner = Path.Combine(dir, ".minecraft");
                    list.Add(Directory.Exists(inner) ? inner : dir);
                }
            }
            catch (IOException)
            {
            }

            return list;
        }

        if (Directory.Exists(source.RootPath))
            list.Add(source.RootPath);
        return list;
    }

    /// <summary>把外部目录里选中的子目录映射成 (绝对路径, 归档内前缀)。</summary>
    private static List<(string Source, string Entry)> ForeignEntries(string root, bool includeMods,
        bool includeSaves, bool includeConfig)
    {
        var list = new List<(string Source, string Entry)>();

        void Add(string sub)
        {
            var path = Path.Combine(root, sub);
            if (Directory.Exists(path))
                list.Add((path, sub));
        }

        if (includeMods)
            Add("mods");
        if (includeSaves)
            Add("saves");
        if (includeConfig)
        {
            Add("config");
            var options = Path.Combine(root, "options.txt");
            if (File.Exists(options))
                list.Add((options, "options.txt"));
        }

        return list;
    }

    /// <summary>把 (源, 前缀) 列表复制进实例目录，返回复制成功的条目名。</summary>
    private static List<string> CopyEntries(IReadOnlyList<(string Source, string Entry)> entries, string instanceDir)
    {
        var copied = new List<string>();
        foreach (var (source, entry) in entries)
        {
            try
            {
                if (File.Exists(source))
                {
                    var target = Path.Combine(instanceDir, entry.Replace('/', Path.DirectorySeparatorChar));
                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    File.Copy(source, target, overwrite: true);
                    copied.Add(entry);
                    continue;
                }

                if (!Directory.Exists(source))
                    continue;

                var root = Path.Combine(instanceDir, entry);
                foreach (var dir in Directory.EnumerateDirectories(source, "*", SearchOption.AllDirectories))
                {
                    var relative = Path.GetRelativePath(source, dir);
                    Directory.CreateDirectory(Path.Combine(root, relative));
                }

                foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
                {
                    var relative = Path.GetRelativePath(source, file);
                    var target = Path.Combine(root, relative);
                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    File.Copy(file, target, overwrite: true);
                }

                copied.Add(entry);
            }
            catch (IOException)
            {
                // 单个条目复制失败不影响其余内容。
            }
            catch (UnauthorizedAccessException)
            {
            }
        }

        return copied;
    }

    private static string UniqueInstanceId(string raw)
    {
        var id = BackupStore.Sanitize(raw);
        if (id.Length == 0)
            id = "migrated";

        var candidate = id;
        for (var i = 2; Directory.Exists(DirOf(candidate)) && i < 1000; i++)
            candidate = id + "-" + i.ToString(CultureInfo.InvariantCulture);

        return candidate;
    }

    // ------------------------------------------------------------ 完整性检查

    private static CapabilityResult IntegrityCheck(CapabilityContext context)
    {
        var instanceId = context.Get("instanceId").Trim();
        var format = context.Get("format", "txt");
        var verify = context.Get("verify", "sha").ToLowerInvariant();
        var deep = context.GetBool("deep", true);
        var repairSha = context.GetBool("repairSha", false);
        var purgeCorrupt = context.GetBool("purgeCorrupt", false);
        var password = context.Get("password");

        var entries = BackupStore.List()
            .Where(e => instanceId.Length == 0 || string.Equals(e.InstanceId, instanceId, StringComparison.OrdinalIgnoreCase))
            .ToList();

        if (entries.Count == 0)
            return CapabilityResult.Success("没有备份需要检查");

        if (context.DryRun)
            return CapabilityResult.Planned("将检查 " + entries.Count + " 份备份的完整性");

        var rows = new List<IReadOnlyDictionary<string, string>>();
        var corrupt = 0;
        var repaired = 0;
        var purged = 0;

        foreach (var entry in entries)
        {
            var findings = new List<string>();
            var bad = false;

            if (entry.SizeBytes <= 0)
            {
                findings.Add("空文件");
                bad = true;
            }

            if (verify != "none")
            {
                var sidecar = BackupStore.ReadSidecar(entry.FullPath);
                if (sidecar is null)
                {
                    if (repairSha)
                    {
                        try
                        {
                            BackupStore.WriteSidecar(entry.FullPath);
                            findings.Add("已补写摘要");
                            repaired++;
                        }
                        catch (IOException ex)
                        {
                            findings.Add("补写摘要失败：" + ex.Message);
                            bad = true;
                        }
                    }
                    else
                    {
                        findings.Add("缺摘要");
                    }
                }
                else if (!string.Equals(SafeSha(entry.FullPath), sidecar, StringComparison.OrdinalIgnoreCase))
                {
                    findings.Add("摘要不符");
                    bad = true;
                }
            }

            if (entry.Encrypted)
            {
                if (password.Length > 0)
                {
                    if (BackupCipher.VerifyPassword(entry.FullPath, password, context.Cancellation))
                        findings.Add("口令可解");
                    else
                    {
                        findings.Add("口令无法解开");
                        bad = true;
                    }
                }
                else
                {
                    findings.Add("加密归档未抽查");
                }
            }
            else if (deep)
            {
                try
                {
                    var broken = BackupStore.DeepCheck(entry.FullPath, context.Cancellation, out var total);
                    if (broken > 0)
                    {
                        findings.Add(broken + "/" + total + " 条目损坏");
                        bad = true;
                    }
                }
                catch (InvalidDataException ex)
                {
                    findings.Add("zip 结构损坏：" + ex.Message);
                    bad = true;
                }
            }

            if (bad)
                corrupt++;

            if (bad && purgeCorrupt)
            {
                if (BackupStore.TryDelete(entry.FullPath))
                {
                    purged++;
                    findings.Add("已删除");
                }
            }

            rows.Add(new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["文件"] = entry.FileName,
                ["大小"] = BackupStore.Human(entry.SizeBytes),
                ["结论"] = findings.Count == 0 ? "正常" : string.Join("、", findings),
            });
        }

        var table = ReportTable.Render("备份完整性", new[] { "文件", "大小", "结论" }, rows, format);
        var summary = "检查 " + entries.Count + " 份备份：损坏 " + corrupt + " 份"
                      + (repaired > 0 ? "，补写摘要 " + repaired + " 份" : "")
                      + (purged > 0 ? "，已删除 " + purged + " 份" : "");

        return corrupt > 0 && !purgeCorrupt
            ? CapabilityResult.Fail("BACKUP_INTEGRITY_FAILED", summary + Environment.NewLine + table)
            : CapabilityResult.Success(summary + Environment.NewLine + table);
    }

    // ------------------------------------------------------------ 汇总

    private static CapabilityResult Summary(CapabilityContext context)
    {
        var format = context.Get("format", "txt");
        var group = context.Get("group", "instance").ToLowerInvariant();
        var sort = context.Get("sort", "size").ToLowerInvariant();
        var includeEncrypted = context.GetBool("includeEncrypted", true);
        var includeEmpty = context.GetBool("includeEmpty", false);

        if (context.DryRun)
            return CapabilityResult.Planned("将汇总 backups 目录（group=" + group + "）");

        var entries = BackupStore.List()
            .Where(e => includeEncrypted || !e.Encrypted)
            .ToList();

        var columns = new List<string> { "分组", "份数", "总大小", "最新时间" };
        var rows = new List<IReadOnlyDictionary<string, string>>();

        if (group == "none")
        {
            rows.Add(new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["分组"] = "全部",
                ["份数"] = entries.Count.ToString(CultureInfo.InvariantCulture),
                ["总大小"] = BackupStore.Human(entries.Sum(e => e.SizeBytes)),
                ["最新时间"] = entries.Count == 0 ? "-" : DescribeTime(entries[0].CreatedAt),
            });
        }
        else
        {
            var buckets = new Dictionary<string, List<BackupEntry>>(StringComparer.OrdinalIgnoreCase);
            foreach (var entry in entries)
            {
                var key = GroupKeyOf(entry, group);
                if (key.Length == 0)
                    key = "(未分组)";
                if (!buckets.TryGetValue(key, out var bucket))
                {
                    bucket = new List<BackupEntry>();
                    buckets[key] = bucket;
                }

                bucket.Add(entry);
            }

            if (includeEmpty && group == "instance")
            {
                foreach (var instance in ListInstanceIds())
                {
                    if (!buckets.ContainsKey(instance))
                        buckets[instance] = new List<BackupEntry>();
                }
            }

            var shaped = buckets.Select(kv => new
            {
                Key = kv.Key,
                Count = kv.Value.Count,
                Size = kv.Value.Sum(e => e.SizeBytes),
                Latest = kv.Value.Count == 0 ? DateTimeOffset.MinValue : kv.Value.Max(e => e.CreatedAt),
            });

            shaped = sort switch
            {
                "name" => shaped.OrderBy(s => s.Key, StringComparer.OrdinalIgnoreCase),
                "count" => shaped.OrderByDescending(s => s.Count).ThenBy(s => s.Key, StringComparer.OrdinalIgnoreCase),
                _ => shaped.OrderByDescending(s => s.Size).ThenBy(s => s.Key, StringComparer.OrdinalIgnoreCase),
            };

            foreach (var item in shaped)
            {
                rows.Add(new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["分组"] = item.Key,
                    ["份数"] = item.Count.ToString(CultureInfo.InvariantCulture),
                    ["总大小"] = BackupStore.Human(item.Size),
                    ["最新时间"] = item.Latest == DateTimeOffset.MinValue ? "-" : DescribeTime(item.Latest),
                });
            }
        }

        var total = entries.Sum(e => e.SizeBytes);
        var encrypted = entries.Count(e => e.Encrypted);
        return CapabilityResult.Success(
            "备份合计 " + entries.Count + " 份 / " + BackupStore.Human(total)
            + "（加密 " + encrypted + " 份，占盘 " + BackupStore.Human(BackupStore.DirectorySize(BackupStore.Root)) + "）"
            + Environment.NewLine
            + ReportTable.Render("备份汇总", columns, rows, format));
    }

    private static IEnumerable<string> ListInstanceIds()
        => InstanceRegistry.List().Select(i => i.InstanceId);

    // ------------------------------------------------------------ 公用

    private static string DirOf(string instanceId) => Path.Combine(Boot.Runtime.InstancesDir, instanceId);
}

/// <summary>backups/schedule.json 的结构：界面与定时器读它决定下一次自动备份。</summary>
internal sealed class BackupSchedule
{
    /// <summary>间隔：manual / 6h / 12h / daily / weekly。</summary>
    public string Interval { get; set; } = "manual";

    /// <summary>备份范围。</summary>
    public string Scope { get; set; } = "instance";

    /// <summary>压缩方式。</summary>
    public string Compress { get; set; } = "zip";

    /// <summary>旧备份保留策略。</summary>
    public string Prune { get; set; } = "keep7";

    /// <summary>是否生成 sha256 摘要。</summary>
    public string Verify { get; set; } = "sha";

    /// <summary>计划针对的实例，空表示全部。</summary>
    public string InstanceId { get; set; } = "";

    /// <summary>默认标签。</summary>
    public string Label { get; set; } = "";

    /// <summary>最后修改时间。</summary>
    public DateTimeOffset UpdatedAt { get; set; }

    /// <summary>下一次执行时间；手工触发时为 null。</summary>
    public DateTimeOffset? NextRun { get; set; }
}

/// <summary>迁移痕迹：写在实例的 meta/sl-migration.json，说明这批数据从哪来。</summary>
internal sealed class MigrationNote
{
    /// <summary>来源类型。</summary>
    public string SourceKind { get; set; } = "";

    /// <summary>来源显示名。</summary>
    public string SourceDisplayName { get; set; } = "";

    /// <summary>来源目录。</summary>
    public string SourceRoot { get; set; } = "";

    /// <summary>迁移时间。</summary>
    public DateTimeOffset CopiedAt { get; set; }

    /// <summary>复制进来的子目录。</summary>
    public List<string> Entries { get; set; } = new();
}
