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
using System.Security.Cryptography;
using SL.Core.Account;
using SL.Core.Logging;
using SL.Core.Skins;

namespace SL.Core.Capabilities.Executors;

/// <summary>
/// 皮肤域执行器：列表、导入、导出、删除、模型切换、设为本机皮肤、披风开关、预览信息与缓存清理。
/// 皮肤文件按账户分目录存放（skins\&lt;ownerId&gt;\*.png），模型与披风偏好写在 skins\skin-settings.json。
/// </summary>
public sealed class SkinCapabilities : IExecutor
{
    /// <summary>没有选中账户时使用的默认归属（与皮肤站“默认离线账户”一致）。</summary>
    private const string OwnerFallback = "offline:default";

    /// <inheritdoc />
    public string Group => "skins";

    /// <inheritdoc />
    public IEnumerable<CapabilityDescriptor> Describe()
    {
        yield return new CapabilityDescriptor(
            "skin.list",
            Group,
            "列出皮肤",
            "列出当前账户已保存的皮肤（尺寸、模型与本机标记）。",
            CapabilityRisk.Safe,
            Array.Empty<CapabilityParam>());

        yield return new CapabilityDescriptor(
            "skin.import",
            Group,
            "导入皮肤",
            "把本地 PNG 复制进当前账户的皮肤库；同名自动加序号。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("pngPath", true, "PNG 文件完整路径"),
            });

        yield return new CapabilityDescriptor(
            "skin.export",
            Group,
            "导出皮肤",
            "把指定皮肤复制到 skins\\exports。",
            CapabilityRisk.Safe,
            new[]
            {
                CapabilityParam.Text("name", true, "皮肤名（不含扩展名）"),
            });

        yield return new CapabilityDescriptor(
            "skin.delete",
            Group,
            "删除皮肤",
            "删除当前账户的皮肤文件；若它正是本机皮肤会一并清空设置。",
            CapabilityRisk.Destructive,
            new[]
            {
                CapabilityParam.Text("name", true, "皮肤名（不含扩展名）"),
            });

        yield return new CapabilityDescriptor(
            "skin.setModel",
            Group,
            "切换皮肤模型",
            "经典（4px 手臂）或细臂（3px，Alex）。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Choice("model", new[] { "classic", "slim" }, "classic", "手臂模型"),
            });

        yield return new CapabilityDescriptor(
            "skin.applyLocal",
            Group,
            "设为本机皮肤",
            "把指定皮肤标记为当前账户的本机皮肤。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("name", true, "皮肤名（不含扩展名）"),
            });

        yield return new CapabilityDescriptor(
            "skin.capeToggle",
            Group,
            "披风开关",
            "开启或关闭披风显示。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Bool("enabled", false, "是否显示披风"),
            });

        yield return new CapabilityDescriptor(
            "skin.preview",
            Group,
            "生成预览信息",
            "汇总当前皮肤的尺寸、模型、校验值与文件路径（只读）。",
            CapabilityRisk.Safe,
            Array.Empty<CapabilityParam>());

        yield return new CapabilityDescriptor(
            "skin.clearCache",
            Group,
            "清理皮肤缓存",
            "删除 skins\\cache 下的缓存与半成品临时文件。",
            CapabilityRisk.Confirm,
            Array.Empty<CapabilityParam>());
    }

    /// <inheritdoc />
    public Task<CapabilityResult> ExecuteAsync(CapabilityContext context)
    {
        return context.CapabilityId.ToLowerInvariant() switch
        {
            "skin.list" => Task.FromResult(List(context)),
            "skin.import" => Task.FromResult(Import(context)),
            "skin.export" => Task.FromResult(Export(context)),
            "skin.delete" => Task.FromResult(Delete(context)),
            "skin.setmodel" => Task.FromResult(SetModel(context)),
            "skin.applylocal" => Task.FromResult(ApplyLocal(context)),
            "skin.capetoggle" => Task.FromResult(CapeToggle(context)),
            "skin.preview" => Task.FromResult(Preview(context)),
            "skin.clearcache" => Task.FromResult(ClearCache(context)),
            _ => Task.FromResult(CapabilityResult.Fail("CAP_UNSUPPORTED", "未实现：" + context.CapabilityId)),
        };
    }

    // ------------------------------------------------------------ 执行体

    /// <summary>列出当前账户的皮肤。</summary>
    private static CapabilityResult List(CapabilityContext context)
    {
        try
        {
            var owner = OwnerId();
            var preference = SkinStateStore.Load();
            var items = SkinLibrary.List(owner);

            if (context.DryRun)
                return CapabilityResult.Planned($"将列出账户 {owner} 的 {items.Count} 个皮肤");

            if (items.Count == 0)
                return CapabilityResult.Success($"账户 {owner} 还没有保存皮肤；可用 skin.import 导入 PNG，或从皮肤站下载。");

            var lines = new List<string>
            {
                $"账户 {owner} 共 {items.Count} 个皮肤（手臂模型：{ModelText(preference.Model)}）",
            };

            for (var i = 0; i < items.Count; i++)
            {
                var item = items[i];
                var applied = item.Name.Equals(preference.AppliedSkin, StringComparison.OrdinalIgnoreCase);
                lines.Add($"{i + 1}. {item.Name}  {item.SizeText}  {item.ModelText}{(applied ? " · 本机皮肤" : "")}");
            }

            return CapabilityResult.Success(string.Join("\n", lines));
        }
        catch (Exception ex)
        {
            return CapabilityResult.Fail("SKIN_LIST_FAILED", "读取皮肤列表失败：" + ex.Message);
        }
    }

    /// <summary>导入本地 PNG。</summary>
    private static CapabilityResult Import(CapabilityContext context)
    {
        try
        {
            var pngPath = context.Get("pngPath").Trim().Trim('"');
            if (pngPath.Length == 0)
                return CapabilityResult.Fail("SKIN_NO_PATH", "缺少 pngPath 参数");

            var owner = OwnerId();
            var stem = Path.GetFileNameWithoutExtension(pngPath);

            // 演练只校验参数形式：文件当场缺失或非 PNG 时仍返回 Planned，并在消息里说明执行时的结果
            if (context.DryRun)
            {
                string note;
                if (!File.Exists(pngPath))
                    note = "（当前找不到该文件，执行时会返回 SKIN_NO_FILE）";
                else if (!pngPath.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
                    note = "（不是 PNG，执行时会返回 SKIN_NOT_PNG）";
                else
                    note = "";
                return CapabilityResult.Planned($"将把 {Path.GetFileName(pngPath)} 导入账户 {owner} 的皮肤库{note}");
            }

            if (!File.Exists(pngPath))
                return CapabilityResult.Fail("SKIN_NO_FILE", "找不到文件：" + pngPath);
            if (!pngPath.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
                return CapabilityResult.Fail("SKIN_NOT_PNG", "皮肤必须是 PNG 文件");

            var written = SkinLibrary.Import(owner, pngPath);
            var target = Path.Combine(SkinLibrary.DirOf(owner), written);
            AppLog.Info("Capabilities", $"已导入皮肤 {Path.GetFileName(written)} → {owner}");

            return CapabilityResult.Success(
                $"已导入皮肤 {stem}（保存为 {Path.GetFileName(written)}）",
                new[] { target });
        }
        catch (Exception ex)
        {
            return CapabilityResult.Fail("SKIN_IMPORT_FAILED", "导入皮肤失败：" + ex.Message);
        }
    }

    /// <summary>导出到 skins\exports。</summary>
    private static CapabilityResult Export(CapabilityContext context)
    {
        try
        {
            var name = context.Get("name").Trim();
            if (name.Length == 0)
                return CapabilityResult.Fail("SKIN_NO_NAME", "缺少皮肤名");

            var owner = OwnerId();
            var item = Find(owner, name);

            // 演练只校验参数形式，不因皮肤当前不存在而失败
            if (context.DryRun)
            {
                return CapabilityResult.Planned(item is null
                    ? $"将导出皮肤 {name}（当前不存在，执行时会返回 SKIN_NOT_FOUND）"
                    : $"将导出皮肤 {item.Name}（{item.SizeText}）到 skins\\exports");
            }

            if (item is null)
                return CapabilityResult.Fail("SKIN_NOT_FOUND", $"账户 {owner} 下找不到皮肤：{name}");

            Directory.CreateDirectory(SkinStateStore.ExportDir);
            var target = Path.Combine(SkinStateStore.ExportDir, item.Name + ".png");
            for (var i = 2; File.Exists(target); i++)
                target = Path.Combine(SkinStateStore.ExportDir, $"{item.Name} ({i}).png");

            File.Copy(item.Path, target);
            return CapabilityResult.Success(
                $"已导出皮肤 {item.Name}（{item.SizeText}）到 {Path.GetFileName(target)}",
                new[] { target });
        }
        catch (Exception ex)
        {
            return CapabilityResult.Fail("SKIN_EXPORT_FAILED", "导出皮肤失败：" + ex.Message);
        }
    }

    /// <summary>删除皮肤；若删的正是本机皮肤，一并清空偏好里的标记。</summary>
    private static CapabilityResult Delete(CapabilityContext context)
    {
        try
        {
            var name = context.Get("name").Trim();
            if (name.Length == 0)
                return CapabilityResult.Fail("SKIN_NO_NAME", "缺少皮肤名");

            var owner = OwnerId();
            var item = Find(owner, name);

            // 演练只校验参数形式，不因皮肤当前不存在而失败
            if (context.DryRun)
            {
                return CapabilityResult.Planned(item is null
                    ? $"将删除皮肤 {name}（当前不存在，执行时会返回 SKIN_NOT_FOUND）"
                    : $"将删除皮肤 {item.Name}（{item.SizeText}）");
            }

            if (item is null)
                return CapabilityResult.Fail("SKIN_NOT_FOUND", $"账户 {owner} 下找不到皮肤：{name}");

            SkinLibrary.Delete(owner, item.FileName);
            if (File.Exists(item.Path))
                return CapabilityResult.Fail("SKIN_DELETE_FAILED", "删除失败，文件仍被占用：" + item.Path);

            var preference = SkinStateStore.Load();
            var cleared = preference.AppliedSkin.Equals(item.Name, StringComparison.OrdinalIgnoreCase);
            if (cleared)
                SkinStateStore.Save(preference with { AppliedSkin = "" });

            AppLog.Info("Capabilities", $"已删除皮肤 {item.Name} ← {owner}");
            var tail = cleared ? "，本机皮肤设置已清空" : "";
            return CapabilityResult.Success("已删除皮肤 " + item.Name + tail, new[] { item.Path });
        }
        catch (Exception ex)
        {
            return CapabilityResult.Fail("SKIN_DELETE_FAILED", "删除皮肤失败：" + ex.Message);
        }
    }

    /// <summary>切换手臂模型。</summary>
    private static CapabilityResult SetModel(CapabilityContext context)
    {
        try
        {
            var model = context.Get("model", "classic").Trim().ToLowerInvariant();
            if (model != "classic" && model != "slim")
                return CapabilityResult.Fail("SKIN_BAD_MODEL", "model 只能是 classic 或 slim");

            if (context.DryRun)
                return CapabilityResult.Planned("将把皮肤模型切换为 " + ModelText(model));

            var preference = SkinStateStore.Load();
            SkinStateStore.Save(preference with { Model = model });

            var hint = model == "slim" ? "细臂皮肤请确认 PNG 为 Alex 布局" : "经典皮肤请确认 PNG 为 Steve 布局";
            return CapabilityResult.Success(
                "已把皮肤模型切换为 " + ModelText(model) + "（" + hint + "）",
                new[] { SkinStateStore.SettingsPath });
        }
        catch (Exception ex)
        {
            return CapabilityResult.Fail("SKIN_MODEL_FAILED", "切换皮肤模型失败：" + ex.Message);
        }
    }

    /// <summary>把皮肤设为本机皮肤。</summary>
    private static CapabilityResult ApplyLocal(CapabilityContext context)
    {
        try
        {
            var name = context.Get("name").Trim();
            if (name.Length == 0)
                return CapabilityResult.Fail("SKIN_NO_NAME", "缺少皮肤名");

            var owner = OwnerId();
            var item = Find(owner, name);

            // 演练只校验参数形式，不因皮肤当前不存在而失败
            if (context.DryRun)
            {
                return CapabilityResult.Planned(item is null
                    ? $"将把 {name} 设为本机皮肤（当前不存在，执行时会返回 SKIN_NOT_FOUND）"
                    : $"将把 {item.Name}（{item.SizeText}）设为本机皮肤");
            }

            if (item is null)
                return CapabilityResult.Fail("SKIN_NOT_FOUND", $"账户 {owner} 下找不到皮肤：{name}");

            var preference = SkinStateStore.Load();
            SkinStateStore.Save(preference with { AppliedSkin = item.Name });

            return CapabilityResult.Success(
                $"已把 {item.Name} 设为本机皮肤（{item.SizeText} · {item.ModelText}）",
                new[] { item.Path, SkinStateStore.SettingsPath });
        }
        catch (Exception ex)
        {
            return CapabilityResult.Fail("SKIN_APPLY_FAILED", "设为本机皮肤失败：" + ex.Message);
        }
    }

    /// <summary>披风开关。</summary>
    private static CapabilityResult CapeToggle(CapabilityContext context)
    {
        try
        {
            var enabled = context.GetBool("enabled", false);

            if (context.DryRun)
                return CapabilityResult.Planned("将" + (enabled ? "开启" : "关闭") + "披风显示");

            var preference = SkinStateStore.Load();
            SkinStateStore.Save(preference with { CapeEnabled = enabled });

            return CapabilityResult.Success(
                "披风显示已" + (enabled ? "开启" : "关闭"),
                new[] { SkinStateStore.SettingsPath });
        }
        catch (Exception ex)
        {
            return CapabilityResult.Fail("SKIN_CAPE_FAILED", "切换披风失败：" + ex.Message);
        }
    }

    /// <summary>生成预览信息：尺寸、模型、字节数、SHA-256 前缀与路径。</summary>
    private static CapabilityResult Preview(CapabilityContext context)
    {
        try
        {
            var owner = OwnerId();
            var preference = SkinStateStore.Load();
            var items = SkinLibrary.List(owner);

            if (context.DryRun)
                return CapabilityResult.Planned($"将生成账户 {owner} 的皮肤预览信息");

            var item = items.FirstOrDefault(s =>
                           s.Name.Equals(preference.AppliedSkin, StringComparison.OrdinalIgnoreCase))
                       ?? items.FirstOrDefault();

            if (item is null)
            {
                return CapabilityResult.Fail("SKIN_NONE",
                    $"账户 {owner} 没有可预览的皮肤；先 skin.import 导入 PNG，再用 skin.applyLocal 设为本机皮肤");
            }

            var bytes = File.ReadAllBytes(item.Path);
            var hash = Convert.ToHexString(SHA256.HashData(bytes));
            var lines = new List<string>
            {
                "皮肤预览信息",
                "账户：" + owner,
                "名称：" + item.Name,
                "画布：" + item.SizeText + "（" + item.ModelText + "）",
                "手臂模型：" + ModelText(preference.Model),
                "文件：" + item.FileName + "（" + bytes.Length + " 字节）",
                "SHA-256：" + hash[..16] + "…",
                "路径：" + item.Path,
                "披风：" + (preference.CapeEnabled ? "已开启" : "已关闭"),
                "本机皮肤：" + (preference.AppliedSkin.Length == 0 ? "未设置" : preference.AppliedSkin),
            };

            return CapabilityResult.Success(string.Join("\n", lines));
        }
        catch (Exception ex)
        {
            return CapabilityResult.Fail("SKIN_PREVIEW_FAILED", "生成预览信息失败：" + ex.Message);
        }
    }

    /// <summary>清理缓存目录与半成品临时文件。</summary>
    private static CapabilityResult ClearCache(CapabilityContext context)
    {
        try
        {
            var cacheDir = SkinStateStore.CacheDir;

            if (context.DryRun)
                return CapabilityResult.Planned("将清理皮肤缓存目录 " + cacheDir);

            var removed = 0;
            long bytes = 0;

            if (Directory.Exists(cacheDir))
            {
                foreach (var file in Directory.EnumerateFiles(cacheDir, "*", SearchOption.AllDirectories))
                {
                    try
                    {
                        bytes += new FileInfo(file).Length;
                        removed++;
                    }
                    catch (IOException)
                    {
                        // 正在被读取的缓存文件跳过，不影响整体清理
                    }
                }

                Directory.Delete(cacheDir, recursive: true);
            }

            var skinsRoot = Path.Combine(Boot.Runtime.Root, "skins");
            if (Directory.Exists(skinsRoot))
            {
                foreach (var tmp in Directory.EnumerateFiles(skinsRoot, "*.tmp", SearchOption.TopDirectoryOnly))
                {
                    File.Delete(tmp);
                    removed++;
                }
            }

            return CapabilityResult.Success(
                $"已清理 {removed} 个缓存文件，释放 {SizeText(bytes)}",
                removed > 0 ? new[] { cacheDir } : Array.Empty<string>());
        }
        catch (Exception ex)
        {
            return CapabilityResult.Fail("SKIN_CACHE_FAILED", "清理皮肤缓存失败：" + ex.Message);
        }
    }

    // ------------------------------------------------------------ 工具

    /// <summary>皮肤归属：当前账户；没有任何账户时回落到默认离线账户。</summary>
    private static string OwnerId()
    {
        var repo = AccountStore.Load();
        var active = repo.Accounts.FirstOrDefault(a => a.Id == repo.ActiveId)
                     ?? repo.Accounts.FirstOrDefault();
        return active?.Id ?? OwnerFallback;
    }

    /// <summary>按皮肤名（不含或含扩展名）查找。</summary>
    private static SkinItem? Find(string owner, string name)
    {
        var clean = name.Trim();
        if (clean.Length == 0)
            return null;

        var items = SkinLibrary.List(owner);
        return items.FirstOrDefault(s => s.Name.Equals(clean, StringComparison.OrdinalIgnoreCase))
               ?? items.FirstOrDefault(s => s.FileName.Equals(clean, StringComparison.OrdinalIgnoreCase));
    }

    private static string ModelText(string model)
        => model == "slim" ? "细臂（3px，Alex）" : "经典（4px，Steve）";

    private static string SizeText(long bytes)
    {
        if (bytes < 1024)
            return bytes + " 字节";
        if (bytes < 1024 * 1024)
            return (bytes / 1024.0).ToString("0.#") + " KB";
        return (bytes / (1024.0 * 1024.0)).ToString("0.#") + " MB";
    }
}
