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
using System.IO;
using SL.Core.Instances;

namespace SL.Core.Capabilities.Executors;

/// <summary>实例域执行器：克隆、导出、导入、重复。</summary>
public sealed class InstanceCapabilities : IExecutor
{
    /// <inheritdoc />
    public string Group => "instances";

    /// <inheritdoc />
    public IEnumerable<CapabilityDescriptor> Describe()
    {
        yield return new CapabilityDescriptor(
            "inst.clone",
            Group,
            "克隆实例",
            "复制一份独立实例副本。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Bool("includeMods", true, "包含模组"),
                CapabilityParam.Bool("includeConfig", true, "包含配置"),
                CapabilityParam.Bool("includeSaves", true, "包含存档"),
                CapabilityParam.Choice("overwrite", new[] { "skip", "replace" }, "skip", "同名实例已存在时"),
            });

        yield return new CapabilityDescriptor(
            "inst.export",
            Group,
            "导出实例备份",
            "把实例打包成 zip。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Bool("includeMods", true, "包含模组"),
                CapabilityParam.Bool("includeSaves", true, "包含存档"),
                CapabilityParam.Choice("scope", new[] { "instance", "saves-only" }, "instance", "导出范围"),
            });

        yield return new CapabilityDescriptor(
            "inst.import",
            Group,
            "导入实例备份",
            "从 zip 恢复到指定实例。",
            CapabilityRisk.Destructive,
            new[]
            {
                CapabilityParam.Text("zip", true, "备份文件路径"),
                CapabilityParam.Bool("overwriteExisting", false, "覆盖同名文件"),
                CapabilityParam.Choice("mode", new[] { "new", "merge" }, "merge", "导入方式"),
            });

        yield return new CapabilityDescriptor(
            "inst.delete",
            Group,
            "删除实例",
            "删除实例目录（共享库与资源保留）。",
            CapabilityRisk.Destructive,
            new[]
            {
                CapabilityParam.Text("instanceId", true, "实例 id"),
                CapabilityParam.Bool("keepSaves", true, "保留存档到备份目录"),
            });
    }

    /// <inheritdoc />
    public Task<CapabilityResult> ExecuteAsync(CapabilityContext context)
    {
        return context.CapabilityId.ToLowerInvariant() switch
        {
            "inst.clone" => Task.FromResult(Clone(context)),
            "inst.export" => Task.FromResult(Export(context)),
            "inst.import" => Task.FromResult(Import(context)),
            "inst.delete" => Task.FromResult(Delete(context)),
            _ => Task.FromResult(CapabilityResult.Fail("CAP_UNSUPPORTED", "未实现：" + context.CapabilityId)),
        };
    }

    private static CapabilityResult Clone(CapabilityContext context)
    {
        var sourceId = context.Get("instanceId");
        if (sourceId.Length == 0)
            return CapabilityResult.Fail("INST_NO_SOURCE", "缺少实例 id");

        if (context.DryRun)
            return CapabilityResult.Planned("将克隆实例 " + sourceId);

        var created = InstanceRegistry.DuplicateInstance(sourceId);
        return created is null
            ? CapabilityResult.Fail("INST_CLONE_FAILED", "克隆失败，请检查磁盘空间")
            : CapabilityResult.Success("已克隆为 " + created);
    }

    private static CapabilityResult Export(CapabilityContext context)
    {
        var instanceId = context.Get("instanceId");
        if (instanceId.Length == 0)
            return CapabilityResult.Fail("INST_NO_SOURCE", "缺少实例 id");

        if (context.DryRun)
            return CapabilityResult.Planned("将导出实例 " + instanceId);

        var zip = InstanceRegistry.ExportInstanceZip(
            instanceId,
            includeMods: context.GetBool("includeMods", true),
            includeConfig: true,
            includeSaves: context.GetBool("includeSaves", true));

        return zip is null
            ? CapabilityResult.Fail("INST_EXPORT_FAILED", "导出失败，实例目录可能不存在")
            : CapabilityResult.Success("已导出到 " + Path.GetFileName(zip), new[] { zip });
    }

    private static CapabilityResult Import(CapabilityContext context)
    {
        var zip = context.Get("zip");
        if (zip.Length == 0 || !File.Exists(zip))
            return CapabilityResult.Fail("INST_NO_ZIP", "备份文件不存在");

        if (context.DryRun)
            return CapabilityResult.Planned("将从 " + Path.GetFileName(zip) + " 导入");

        var target = context.GetBool("overwriteExisting", false) ? context.Get("instanceId") : null;
        var restored = InstanceRegistry.ImportInstanceZip(zip, target);
        return string.IsNullOrWhiteSpace(restored)
            ? CapabilityResult.Fail("INST_IMPORT_FAILED", "导入失败")
            : CapabilityResult.Success("已导入到实例 " + restored);
    }

    private static CapabilityResult Delete(CapabilityContext context)
    {
        var instanceId = context.Get("instanceId");
        if (instanceId.Length == 0)
            return CapabilityResult.Fail("INST_NO_SOURCE", "缺少实例 id");

        var dir = InstanceRegistry.InstanceDirOf(instanceId);
        if (!Directory.Exists(dir))
            return CapabilityResult.Fail("INST_NOT_FOUND", "实例不存在");

        if (context.DryRun)
            return CapabilityResult.Planned("将删除 " + dir);

        try
        {
            Directory.Delete(dir, recursive: true);
            return CapabilityResult.Success("已删除实例 " + instanceId);
        }
        catch (Exception ex)
        {
            return CapabilityResult.Fail("INST_DELETE_FAILED", ex.Message);
        }
    }
}