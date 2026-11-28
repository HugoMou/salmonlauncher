// 模组分享码 / 打开源码页：ModInspect 侧的轻量实现。
using System.IO;
using System.IO.Compression;
using System.Text;
using SL.Core.Capabilities;
using SL.Core.Instances;

namespace SL.Core.Capabilities.Executors;

public sealed partial class ModInspectCapabilities
{
    /// <summary>把当前模组清单编码成可分享的字符串。</summary>
    private static CapabilityResult ShareCode(CapabilityContext context)
    {
        var instanceId = ModSupport.ResolveInstanceId(context);
        var modsDir = ModSupport.ModsDir(context, out _);
        if (modsDir.Length == 0)
            return CapabilityResult.Fail("MOD_NO_INSTANCE", "未找到可用实例，请先安装或指定 instanceId");

        var format = context.Get("format", "base64").ToLowerInvariant();
        if (format is not ("base64" or "hex" or "qr"))
            return SettingsGuard.BadArg("format", format, new[] { "base64", "hex", "qr" });

        var includeDisabled = context.GetBool("includeDisabled", false);
        var mods = ModSupport.SafeListMods(instanceId)
            .Where(mod => includeDisabled || mod.Enabled)
            .ToList();

        if (mods.Count == 0)
            return CapabilityResult.Fail("MOD_EMPTY", "没有可分享的模组");

        if (context.DryRun)
            return CapabilityResult.Planned("将把 " + mods.Count + " 个模组编码成 " + format + " 分享码");

        var builder = new StringBuilder();
        builder.AppendLine("# SalmonLauncher 模组清单 v1");
        builder.AppendLine("# instance=" + instanceId);
        foreach (var mod in mods)
        {
            context.Cancellation.ThrowIfCancellationRequested();
            var descriptor = ModSupport.Describe(modsDir, mod.FileName);
            builder.AppendLine(string.Join('|',
                descriptor?.ModId ?? ModSupport.ModBaseName(mod.FileName),
                descriptor?.Version ?? "",
                mod.FileName,
                mod.Enabled ? "1" : "0"));
        }

        var payload = Encoding.UTF8.GetBytes(builder.ToString());
        var code = format switch
        {
            "hex" => Convert.ToHexString(payload).ToLowerInvariant(),
            "qr" => Convert.ToBase64String(payload),
            _ => Convert.ToBase64String(payload),
        };

        var note = format == "qr"
            ? "（qr 需要界面层渲染成图片，这里给出等价的 base64 载荷）"
            : "";

        return CapabilityResult.Success("模组分享码（" + format + "，"
            + mods.Count.ToString(System.Globalization.CultureInfo.InvariantCulture) + " 个模组，"
            + code.Length + " 字符）" + note + Environment.NewLine + code);
    }

    /// <summary>打开模组的来源页面。</summary>
    private static CapabilityResult OpenSource(CapabilityContext context)
    {
        var instanceId = ModSupport.ResolveInstanceId(context);
        var modsDir = ModSupport.ModsDir(context, out _);
        if (modsDir.Length == 0)
            return CapabilityResult.Fail("MOD_NO_INSTANCE", "未找到可用实例，请先安装或指定 instanceId");

        var requested = context.Get("modFile");
        if (requested.Length == 0)
            return CapabilityResult.Fail("MOD_NO_FILE", "缺少 modFile：模组文件名");

        var fileName = ModSupport.ResolveFile(modsDir, requested);
        if (fileName is null)
            return CapabilityResult.Fail("MOD_NOT_FOUND", "模组不存在：" + requested);

        var source = context.Get("source", "auto").ToLowerInvariant();
        if (source is not ("modrinth" or "curseforge" or "github" or "auto"))
            return SettingsGuard.BadArg("source", source, new[] { "modrinth", "curseforge", "github", "auto" });

        var descriptor = ModSupport.Describe(modsDir, fileName);
        var modId = descriptor is null || descriptor.ModId.Length == 0
            ? ModSupport.ModBaseName(fileName)
            : descriptor.ModId;

        // JAR 里的 manifest 常常带 Homepage / Source，先看它
        string? homepage = null;
        try
        {
            using var archive = ZipFile.OpenRead(Path.Combine(modsDir, fileName));
            var manifest = archive.GetEntry("META-INF/MANIFEST.MF");
            if (manifest is not null)
            {
                using var reader = new StreamReader(manifest.Open(), Encoding.UTF8);
                foreach (var line in reader.ReadToEnd().Split('\n'))
                {
                    var trimmed = line.Trim();
                    if (trimmed.StartsWith("Homepage:", StringComparison.OrdinalIgnoreCase)
                        || trimmed.StartsWith("Source:", StringComparison.OrdinalIgnoreCase)
                        || trimmed.StartsWith("Implementation-URL:", StringComparison.OrdinalIgnoreCase))
                    {
                        homepage = trimmed[(trimmed.IndexOf(':') + 1)..].Trim();
                        break;
                    }
                }
            }
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException)
        {
            // 读不到就用仓库搜索页兜底
        }

        var url = homepage
                  ?? source switch
                  {
                      "curseforge" => "https://www.curseforge.com/minecraft/search?search=" + Uri.EscapeDataString(modId),
                      "github" => "https://github.com/search?q=" + Uri.EscapeDataString(modId) + "+minecraft+mod",
                      _ => "https://modrinth.com/mods?q=" + Uri.EscapeDataString(modId),
                  };

        if (context.DryRun)
            return CapabilityResult.Planned("将打开 " + url);

        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = url,
                UseShellExecute = true,
            });
            return CapabilityResult.Success("已在浏览器打开：" + url);
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException)
        {
            return CapabilityResult.Fail("MOD_OPEN_FAILED",
                "无法启动浏览器（" + ex.Message + "）；链接是：" + url);
        }
    }
}