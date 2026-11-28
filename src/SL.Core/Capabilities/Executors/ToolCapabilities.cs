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
using System.Threading.Tasks;
using SL.Core.Capabilities;
using SL.Core.Logging;

namespace SL.Core.Capabilities.Executors;

/// <summary>工具域能力包装器：把静态工具类包装为 IExecutor。</summary>
public sealed partial class ToolCapabilities : IExecutor
{
    /// <inheritdoc />
    public string Group => "tools";

    /// <inheritdoc />
    public IEnumerable<CapabilityDescriptor> Describe()
    {
        yield return new CapabilityDescriptor(
            "tool.duplicateFinder",
            Group,
            "重复文件查找",
            "在指定目录按 SHA-256 / 大小去重。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("root", true, "扫描根目录"),
                CapabilityParam.Choice("by", new[] { "sha256", "size" }, "sha256", "去重依据"),
            });

        yield return new CapabilityDescriptor(
            "tool.diskUsage",
            Group,
            "磁盘占用统计",
            "统计目录/文件体积、文件数、最大文件、扩展名分布。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("root", true, "目标路径"),
                CapabilityParam.Choice("unit", new[] { "auto", "B", "KB", "MB", "GB" }, "auto", "单位"),
            });

        yield return new CapabilityDescriptor(
            "tool.launchTiming",
            Group,
            "启动耗时统计",
            "统计实例启动耗时趋势。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Choice("format", new[] { "txt", "json", "csv" }, "txt", "输出格式"),
            });

        yield return new CapabilityDescriptor(
            "tool.oneClickRepair",
            Group,
            "一键修复",
            "自动修复常见的目录/元数据/Java 问题。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
            });

        yield return new CapabilityDescriptor(
            "tool.screenshotList",
            Group,
            "截图列表",
            "列出实例的截图文件。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Choice("format", new[] { "txt", "json" }, "txt", "输出格式"),
            });

        yield return new CapabilityDescriptor(
            "tool.cleanTemp",
            Group,
            "清理临时文件",
            "清理启动器产生的临时文件与缓存。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Bool("dryRun", true, "只预览不删除"),
            });

        yield return new CapabilityDescriptor(
            "tool.featureInventory",
            Group,
            "功能点清单摘要",
            "输出执行器数、能力数、功能点数、分组分布。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Choice("format", new[] { "txt", "json", "md" }, "txt", "输出格式"),
            });

        yield return new CapabilityDescriptor(
            "tool.selfCheck",
            Group,
            "注册表自检",
            "重新实例化程序集内所有执行器，核对 id 唯一、前缀规范、参数合法性。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Choice("format", new[] { "txt", "json", "md" }, "txt", "输出格式"),
            });

        yield return new CapabilityDescriptor(
            "tool.configEdit",
            Group,
            "编辑配置文件",
            "批量修改实例的配置文件（options.txt）内容。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Text("search", true, "查找关键字"),
                CapabilityParam.Text("replace", true, "替换内容"),
                CapabilityParam.Choice("mode", new[] { "replace", "insert", "delete" }, "replace", "操作模式"),
            });

        yield return new CapabilityDescriptor(
            "tool.exportSettings",
            Group,
            "导出配置",
            "把当前实例的配置文件导出为 json 文件。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Choice("format", new[] { "json", "ini" }, "json", "输出格式"),
                CapabilityParam.Choice("scope", new[] { "all", "user", "global" }, "all", "范围"),
            });

        yield return new CapabilityDescriptor(
            "tool.importSettings",
            Group,
            "导入配置",
            "从 json/ini 文件导入配置覆盖当前设置。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Text("file", true, "配置文件路径"),
                CapabilityParam.Choice("mode", new[] { "merge", "replace" }, "merge", "导入模式"),
            });

        yield return new CapabilityDescriptor(
            "tool.settingsList",
            Group,
            "配置列表",
            "列出当前实例的所有配置项及值。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Choice("format", new[] { "txt", "json", "ini" }, "txt", "输出格式"),
                CapabilityParam.Choice("filter", new[] { "all", "user", "global" }, "all", "过滤范围"),
            });

        yield return new CapabilityDescriptor(
            "tool.settingsSearch",
            Group,
            "配置搜索",
            "在配置文件中搜索关键字并返回匹配项。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Text("keyword", true, "搜索关键字"),
                CapabilityParam.Choice("format", new[] { "txt", "json" }, "txt", "输出格式"),
            });

        yield return new CapabilityDescriptor(
            "tool.fileManager",
            Group,
            "文件管理器",
            "在实例目录中执行文件操作（复制、移动、删除、重命名）。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Text("source", true, "源路径"),
                CapabilityParam.Text("target", true, "目标路径"),
                CapabilityParam.Choice("operation", new[] { "copy", "move", "delete", "rename" }, "copy", "操作类型"),
            });

        yield return new CapabilityDescriptor(
            "tool.archive",
            Group,
            "压缩/解压",
            "将文件或目录压缩为 zip / tar.gz，或解压到指定位置。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Text("source", true, "源路径"),
                CapabilityParam.Text("output", true, "输出路径"),
                CapabilityParam.Choice("format", new[] { "zip", "tar.gz" }, "zip", "压缩格式"),
                CapabilityParam.Integer("level", "6", "压缩级别 0-9", 1, 6, 9),
            });

        yield return new CapabilityDescriptor(
            "tool.copyDir",
            Group,
            "复制目录",
            "递归复制目录及其所有内容。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Text("source", true, "源目录路径"),
                CapabilityParam.Text("target", true, "目标目录路径"),
                CapabilityParam.Choice("overwrite", new[] { "skip", "replace" }, "skip", "同名文件"),
                CapabilityParam.Bool("recursive", true, "是否递归复制"),
            });

        yield return new CapabilityDescriptor(
            "tool.deleteFile",
            Group,
            "删除文件",
            "删除指定文件。",
            CapabilityRisk.Destructive,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Text("filePath", true, "文件路径"),
                CapabilityParam.Bool("force", false, "强制删除（不走回收站）"),
            });

        yield return new CapabilityDescriptor(
            "tool.renameFile",
            Group,
            "重命名文件",
            "批量重命名文件或目录。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Text("pattern", true, "查找模式/正则"),
                CapabilityParam.Text("replacement", true, "替换内容"),
            });

        yield return new CapabilityDescriptor(
            "tool.moveToTrash",
            Group,
            "移入回收站",
            "把文件移入实例回收站。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Text("filePath", true, "文件路径"),
                CapabilityParam.Bool("includeConfig", true, "是否同时移入配置"),
            });

        yield return new CapabilityDescriptor(
            "tool.restoreFromTrash",
            Group,
            "从回收站还原",
            "把回收站里的文件还原到原位置。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Text("filePath", true, "回收站文件路径"),
            });


        yield return new CapabilityDescriptor(
            "tool.exportData",
            Group,
            "导出实例数据",
            "导出实例的配置、日志、备份等数据到 zip 文件。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Choice("format", new[] { "zip", "json" }, "zip", "输出格式"),
                CapabilityParam.Choice("scope", new[] { "all", "config", "logs", "backups" }, "all", "导出范围"),
            });

        yield return new CapabilityDescriptor(
            "tool.importData",
            Group,
            "导入实例数据",
            "从 zip 或 json 文件导入实例数据。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Text("file", true, "数据文件路径"),
                CapabilityParam.Choice("mode", new[] { "merge", "replace" }, "merge", "导入模式"),
            });

        yield return new CapabilityDescriptor(
            "tool.settingsSync",
            Group,
            "同步配置",
            "将当前配置同步到其他实例或云端。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Text("targetInstanceId", false, "目标实例 id"),
                CapabilityParam.Choice("mode", new[] { "copy", "diff" }, "copy", "同步模式"),
            });

        yield return new CapabilityDescriptor(
            "tool.scheduleTask",
            Group,
            "调度任务",
            "在实例中设置定时任务（如定期清理、自动备份）。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id"),
                CapabilityParam.Choice("name", new[] { "cleanup", "backup", "report" }, "cleanup", "任务名称"),
                CapabilityParam.Choice("interval", new[] { "daily", "weekly", "monthly" }, "daily", "周期"),
                CapabilityParam.Integer("hour", "2", "执行小时（0-23）", 2, 12, 22),
                CapabilityParam.Choice("weekdays", new[] { "mon", "tue", "wed", "thu", "fri", "sat", "sun" }, "mon", "执行日期"),
            });
    }

    /// <inheritdoc />
    public Task<CapabilityResult> ExecuteAsync(CapabilityContext context)
    {
        return context.CapabilityId.ToLowerInvariant() switch
        {
            "tool.duplicatefinder" => Task.FromResult(DuplicateFinder(context)),
            "tool.diskusage" => Task.FromResult(DiskUsage(context)),
            "tool.launchtiming" => Task.FromResult(LaunchTiming(context)),
            "tool.oneclickrepair" => Task.FromResult(OneClickRepair(context)),
            "tool.screenshotlist" => Task.FromResult(ScreenshotList(context)),
            "tool.cleantemp" => Task.FromResult(CleanTemp(context)),
            "tool.featureinventory" => Task.FromResult(FeatureInventory(context)),
            "tool.selfcheck" => Task.FromResult(SelfCheck(context)),
            "tool.configedit" => Task.FromResult(ConfigEdit(context)),
            "tool.exportsettings" => Task.FromResult(ExportSettings(context)),
            "tool.importsettings" => Task.FromResult(ImportSettings(context)),
            "tool.settingslist" => Task.FromResult(SettingsList(context)),
            "tool.settingssearch" => Task.FromResult(SettingsSearch(context)),
            "tool.filemanager" => Task.FromResult(FileManager(context)),
            "tool.archive" => Task.FromResult(Archive(context)),
            "tool.copydir" => Task.FromResult(CopyDir(context)),
            "tool.deletefile" => Task.FromResult(DeleteFile(context)),
            "tool.renamefile" => Task.FromResult(RenameFile(context)),
            "tool.movetotrash" => Task.FromResult(MoveToTrash(context)),
            "tool.restorefromtrash" => Task.FromResult(RestoreFromTrash(context)),
            "tool.exportdata" => Task.FromResult(ExportData(context)),
            "tool.importdata" => Task.FromResult(ImportData(context)),
            "tool.settingssync" => Task.FromResult(SettingsSync(context)),
            "tool.scheduletask" => Task.FromResult(ScheduleTask(context)),
            _ => Task.FromResult(CapabilityResult.Fail("CAP_UNSUPPORTED", "未实现：" + context.CapabilityId)),
        };
    }

}