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
using SL.Core.Launch;

namespace SL.Core.Capabilities.Executors;

/// <summary>
/// Java 选择域执行器：默认运行时与实例绑定。
/// 绑定关系只保存在内存里（不写 AppConfig），因此每条结果都会说明「本次会话内生效」；
/// launch.start / launch.dryRun 会读取这里的绑定来决定使用哪个 Java。
/// </summary>
public sealed class JavaBindingCapabilities : IExecutor
{
    private static readonly string[] Majors = { "8", "17", "21" };

    /// <inheritdoc />
    public string Group => "java";

    /// <inheritdoc />
    public IEnumerable<CapabilityDescriptor> Describe()
    {
        yield return new CapabilityDescriptor(
            "java.setDefault",
            Group,
            "设为默认 Java",
            "把某个主版本的运行时设为默认，可同时下沉到尚未绑定 Java 的实例。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Choice("major", Majors, "21", "默认主版本"),
                CapabilityParam.Choice("source", new[] { "auto", "downloaded" }, "auto", "运行时来源"),
                CapabilityParam.Choice("scope", new[] { "session", "session-and-unbound" }, "session", "作用范围"),
                CapabilityParam.Bool("verify", true, "设置前运行 java -version 校验"),
                CapabilityParam.Choice("plan", new[] { "apply", "preview" }, "apply", "仅预览还是真正设置"),
            });

        yield return new CapabilityDescriptor(
            "java.bind",
            Group,
            "绑定实例 Java",
            "把某个实例固定到指定主版本的 Java，仅本次会话内生效。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("instanceId", true, "实例 id"),
                CapabilityParam.Choice("major", Majors, "21", "绑定的主版本"),
                CapabilityParam.Bool("overwrite", false, "已存在绑定时是否覆盖"),
                CapabilityParam.Choice("source", new[] { "auto", "downloaded" }, "auto", "运行时来源"),
                CapabilityParam.Bool("alsoSetDefault", false, "同时设为默认 Java"),
                CapabilityParam.Bool("verify", true, "绑定前运行 java -version 校验"),
            });

        yield return new CapabilityDescriptor(
            "java.unbind",
            Group,
            "解绑实例 Java",
            "解除单个实例或全部实例的 Java 绑定，仅本次会话内生效。",
            CapabilityRisk.Confirm,
            new[]
            {
                CapabilityParam.Text("instanceId", false, "实例 id（mode=all 时可留空）"),
                CapabilityParam.Choice("mode", new[] { "one", "all" }, "one", "解绑范围"),
                CapabilityParam.Bool("keepDefault", true, "保留默认 Java"),
                CapabilityParam.Choice("plan", new[] { "apply", "preview" }, "apply", "仅预览还是真正解绑"),
            });
    }

    /// <inheritdoc />
    public async Task<CapabilityResult> ExecuteAsync(CapabilityContext context)
    {
        context.Cancellation.ThrowIfCancellationRequested();

        try
        {
            var id = context.CapabilityId.ToLowerInvariant();
            return id switch
            {
                "java.setdefault" => await SetDefaultAsync(context).ConfigureAwait(false),
                "java.bind" => await BindAsync(context).ConfigureAwait(false),
                "java.unbind" => Unbind(context),
                _ => CapabilityResult.Fail("CAP_UNSUPPORTED", "未实现：" + context.CapabilityId),
            };
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            Logging.AppLog.Error("JavaCapabilities", ex);
            return CapabilityResult.Fail("JAVA_EXCEPTION", "Java 绑定操作失败：" + ex.Message);
        }
    }

    // ------------------------------------------------------------ java.setDefault

    private static async Task<CapabilityResult> SetDefaultAsync(CapabilityContext context)
    {
        var major = JavaRuntimeProbe.ParseMajor(context.Get("major", "21"), 21);
        var source = context.Get("source", "auto");
        var scope = context.Get("scope", "session");
        var verify = context.GetBool("verify", true);

        var info = JavaRuntimeProbe.PickExact(major, source);
        if (info is null)
            return CapabilityResult.Fail(
                "JAVA_NOT_FOUND",
                "未找到 Java " + major + (source == "downloaded" ? "（数据目录内）" : "") + "；可先执行 java.download");

        if (context.DryRun || context.Get("plan", "apply") == "preview")
            return CapabilityResult.Planned("将把 " + info.Path + " 设为默认 Java " + major + "（本次会话内生效）");

        if (verify)
        {
            var versionText = await JavaRuntimeProbe.ReadVersionAsync(info.Path, context.Cancellation).ConfigureAwait(false);
            if (versionText is null)
                return CapabilityResult.Fail("JAVA_VERIFY_FAILED", "java.exe 无法运行，未设为默认：" + info.Path);
        }

        JavaSessionState.SetDefault(major, info.Path);

        var message = "已把 Java " + major + " 设为默认（" + info.Path + "），本次会话内生效";
        if (scope == "session-and-unbound")
        {
            var bound = 0;
            foreach (var instanceId in JavaSessionState.InstanceIds())
            {
                if (JavaSessionState.TryGetBinding(instanceId, out _))
                    continue;
                JavaSessionState.Bind(instanceId, major);
                bound++;
            }
            message += Environment.NewLine + "已把默认 Java 下沉到 " + bound + " 个未绑定实例（本次会话内生效）";
        }

        return CapabilityResult.Success(message);
    }

    // ------------------------------------------------------------ java.bind

    private static async Task<CapabilityResult> BindAsync(CapabilityContext context)
    {
        var instanceId = context.Get("instanceId");
        if (instanceId.Length == 0)
            return CapabilityResult.Fail("JAVA_NO_INSTANCE", "缺少 instanceId 参数");

        var major = JavaRuntimeProbe.ParseMajor(context.Get("major", "21"), 21);
        var source = context.Get("source", "auto");
        var overwrite = context.GetBool("overwrite", false);
        var verify = context.GetBool("verify", true);

        if (JavaSessionState.TryGetBinding(instanceId, out var existing) && !overwrite)
            return CapabilityResult.Fail(
                "JAVA_BIND_EXISTS",
                "实例 " + instanceId + " 已绑定 Java " + existing + "；如需替换请把 overwrite 设为 true");

        var info = JavaRuntimeProbe.PickExact(major, source);
        if (info is null)
            return CapabilityResult.Fail(
                "JAVA_NOT_FOUND",
                "未找到 Java " + major + (source == "downloaded" ? "（数据目录内）" : "") + "；可先执行 java.download");

        if (context.DryRun)
            return CapabilityResult.Planned("将把实例 " + instanceId + " 绑定到 Java " + major + "（" + info.Path + "）");

        if (verify)
        {
            var versionText = await JavaRuntimeProbe.ReadVersionAsync(info.Path, context.Cancellation).ConfigureAwait(false);
            if (versionText is null)
                return CapabilityResult.Fail("JAVA_VERIFY_FAILED", "java.exe 无法运行，未建立绑定：" + info.Path);
        }

        JavaSessionState.Bind(instanceId, major);

        if (context.GetBool("alsoSetDefault", false))
            JavaSessionState.SetDefault(major, info.Path);

        var message = "已把实例 " + instanceId + " 绑定到 Java " + major + "（" + info.Path + "），本次会话内生效";
        if (!Directory.Exists(Path.Combine(Boot.Runtime.InstancesDir, instanceId)))
            message += Environment.NewLine + "提示：实例目录当前不存在，绑定只做登记";

        if (context.GetBool("alsoSetDefault", false))
            message += Environment.NewLine + "同时把 Java " + major + " 设为默认（本次会话内生效）";

        return CapabilityResult.Success(message);
    }

    // ------------------------------------------------------------ java.unbind

    private static CapabilityResult Unbind(CapabilityContext context)
    {
        var mode = context.Get("mode", "one");
        var instanceId = context.Get("instanceId");

        if (mode != "all" && instanceId.Length == 0)
            return CapabilityResult.Fail("JAVA_NO_INSTANCE", "解绑单个实例需要 instanceId；清空全部请把 mode 设为 all");

        if (context.DryRun || context.Get("plan", "apply") == "preview")
            return CapabilityResult.Planned(mode == "all"
                ? "将清空 " + JavaSessionState.Count + " 条实例绑定"
                : "将解除实例 " + instanceId + " 的 Java 绑定");

        var notes = new List<string>();
        if (mode == "all")
        {
            var removed = JavaSessionState.ClearAll();
            notes.Add("已清空 " + removed + " 条实例绑定（本次会话内生效）");
        }
        else if (JavaSessionState.Unbind(instanceId))
        {
            notes.Add("已解除实例 " + instanceId + " 的 Java 绑定（本次会话内生效）");
        }
        else
        {
            return CapabilityResult.Fail("JAVA_NOT_BOUND", "实例 " + instanceId + " 没有绑定记录");
        }

        if (!context.GetBool("keepDefault", true) && JavaSessionState.TryGetDefault(out var major, out _))
        {
            JavaSessionState.ClearDefault();
            notes.Add("默认 Java " + major + " 已一并清空（本次会话内生效）");
        }

        var remaining = JavaSessionState.Count;
        notes.Add("剩余绑定 " + remaining.ToString(CultureInfo.InvariantCulture) + " 条");
        return CapabilityResult.Success(string.Join("；", notes));
    }
}
