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
using System.Text.RegularExpressions;

namespace SL.Core.Capabilities.Executors;

/// <summary>
/// 一条内置崩溃规则：正则签名 + 中文标题 + 修复建议。
/// 规则全部内联在代码里，不读外部文件、不引入任何新依赖。
/// </summary>
public sealed class DiagCrashRule
{
    public DiagCrashRule(string code, string pattern, string title, string suggestion)
    {
        Code = code;
        Pattern = pattern;
        Title = title;
        Suggestion = suggestion;
        Matcher = new Regex(
            pattern,
            RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }

    /// <summary>规则短码，稳定不变，可写进报告与日志。</summary>
    public string Code { get; }

    /// <summary>正则签名（不区分大小写匹配）。</summary>
    public string Pattern { get; }

    /// <summary>一眼看懂的问题名称。</summary>
    public string Title { get; }

    /// <summary>对应的修复建议。</summary>
    public string Suggestion { get; }

    /// <summary>已编译的匹配器。</summary>
    public Regex Matcher { get; }
}

/// <summary>一次规则命中的结果。</summary>
public sealed record DiagCrashRuleHit(string Code, string Title, string Suggestion, int Count);

/// <summary>
/// 内置崩溃规则表：26 条正则签名覆盖启动失败、模组冲突、图形、内存、存档损坏等常见面。
/// 只在内存里做文本匹配，不写磁盘、不改实例。
/// </summary>
public static class DiagCrashRuleCatalog
{
    /// <summary>只匹配日志末尾这么多字符：崩溃现场总在尾部，同时避免整份大日志被反复扫描。</summary>
    public const int ScanWindow = 512 * 1024;

    /// <summary>全部内置规则（按登记顺序）。</summary>
    public static IReadOnlyList<DiagCrashRule> Catalog { get; } = new[]
    {
        new DiagCrashRule("native-arch",
            @"UnsatisfiedLinkError|Failed to locate library|no lwjgl",
            "本地库（natives）架构不符",
            "natives 与系统架构不一致或目录不完整：确认使用 64 位系统，并在实例页重建 natives 后重试。"),
        new DiagCrashRule("class-missing",
            @"NoClassDefFoundError|ClassNotFoundException",
            "类初始化失败或依赖类缺失",
            "先找报告中“第一次出现的异常”，多为 native 加载或前置模组缺失引发，单看本条容易误判。"),
        new DiagCrashRule("out-of-memory",
            @"OutOfMemoryError|GC overhead limit exceeded|Java heap space",
            "内存不足（堆溢出）",
            "在实例设置里把内存调到 2048/8192 MB 再试；同时关闭浏览器等占内存的程序。"),
        new DiagCrashRule("glfw-init",
            @"GLFW_ERROR_INITIALIZATION_FAILED|Failed to initialize GLFW|GLFW error",
            "图形窗口初始化失败",
            "更新显卡驱动到官方最新版，并关闭录屏、杀毒软件“游戏模式”等注入式覆层。"),
        new DiagCrashRule("opengl-error",
            @"OpenGL error|GL_INVALID_(ENUM|VALUE|OPERATION)|Pixel format not accelerated",
            "OpenGL 状态异常",
            "多见于驱动溢出：先更新驱动，再逐个关闭光影与着色类模组定位。"),
        new DiagCrashRule("java-version",
            @"Widen your java installation|Unsupported class file major version|class file version \d+(\.\d+)? is not supported",
            "Java 版本与游戏要求不符",
            "1.20.5 及以上需要 Java 21、1.17~1.20.4 需要 Java 17：在实例设置指定对应 Java 后重试。"),
        new DiagCrashRule("mod-parse",
            @"ModFileParseException|Failed to parse .*\.jar|Invalid mod file",
            "模组 jar 无法解析",
            "通常是下载不完整或版本不匹配：在模组管理里停用可疑 jar，重新下载正确版本。"),
        new DiagCrashRule("fabric-entry",
            @"Fabric preLaunch entrypoint|fabric-loader.*entrypoint|ExceptionInInitializerError",
            "加载器预启动阶段失败",
            "按报告里出现的第一个模组名，在模组管理中停用后逐个加回，定位冲突项。"),
        new DiagCrashRule("exit-code",
            @"Exit Code:|-1073741819|0xC0000005|exit code -?\d+",
            "进程以非零码退出",
            "对照正文最后 60 行找真正原因；-1073741819(0xC0000005) 多为驱动或 native 访问越界。"),
        new DiagCrashRule("auth-401",
            @"Failed to fetch user properties|401 Unauthorized|Invalid session|AuthenticationException",
            "账户凭据校验失败",
            "离线模式下出现 401 属预期现象，单人游戏不受影响；联机请切换到正版账户。"),
        new DiagCrashRule("realms",
            @"Realms authentication error|Realms service",
            "Realms 服务不可用",
            "Realms 需要正版凭据，离线账户无法使用；报错可忽略。"),
        new DiagCrashRule("missing-dep",
            @"Missing or unsupported mandatory dependencies|requires .* which is missing|NoSuchMethodError|NoSuchFieldError",
            "模组依赖缺失或版本不匹配",
            "按提示补装缺失的前置模组（如 Fabric API），或把依赖方与被依赖方升到同一版本。"),
        new DiagCrashRule("mixin-apply",
            @"Mixin apply failed|MixinApplyError|MixinTransformerError|Mixin.*failed",
            "Mixin 注入失败",
            "Mixin 多由模组版本与游戏版本错位造成：把报错里提到的模组升级或降级到该游戏版本对应的版本。"),
        new DiagCrashRule("duplicate-mod",
            @"duplicate mod|Duplicate mods|already registered",
            "同一模组被重复加载",
            "模组目录里只保留一个版本，删除其余同名或同 modId 的 jar。"),
        new DiagCrashRule("json-corrupt",
            @"JsonSyntaxException|JsonParseException|Unexpected character .* at line",
            "配置或元数据 JSON 损坏",
            "删除实例 config 下损坏的 json（启动器会重建默认配置），或先备份后重新安装该模组。"),
        new DiagCrashRule("chunk-corrupt",
            @"Chunk file at .* is missing|Region file .* is corrupted|Chunk \[.*\] was marked",
            "存档区块文件损坏",
            "先备份 saves 目录，再用存档修复工具处理损坏区块；必要时回滚到可用备份。"),
        new DiagCrashRule("world-lock",
            @"session\.lock|already in use|Directory is not empty",
            "存档被占用或未正常退出",
            "确认没有第二个游戏进程占用同一实例，然后删除 saves 下残留的 session.lock 后重试。"),
        new DiagCrashRule("disk-full",
            @"No space left on device|There is not enough space|not enough space on the disk",
            "磁盘空间不足",
            "清理磁盘后重试，建议至少保留 2 GB 余量；可在工具域整理临时文件与重复文件。"),
        new DiagCrashRule("permission-denied",
            @"Access is denied|Permission denied|AccessDeniedException",
            "文件访问被拒绝",
            "把启动器与数据目录移出受保护路径（如 Program Files），或对该目录授予当前用户写权限。"),
        new DiagCrashRule("driver-hang",
            @"The driver does not appear to support OpenGL|Display driver.*stopped responding|nvoglv",
            "显卡驱动异常或崩溃",
            "更新或回滚显卡驱动；笔记本双显卡机型请把 java.exe 指定为独显运行。"),
        new DiagCrashRule("file-locked",
            @"being used by another process|The process cannot access the file",
            "文件被其它进程占用",
            "关闭占用文件的程序（杀毒扫描、同步盘），或把数据目录加入杀软白名单后重试。"),
        new DiagCrashRule("port-bind",
            @"Address already in use|Failed to bind to port|BindException",
            "端口已被占用",
            "关闭占用该端口的程序，或在实例设置里改用其它端口后重试。"),
        new DiagCrashRule("watchdog",
            @"Watchdog Thread|A single server tick took|Server thread dump|Thread dump",
            "线程卡死或看门狗超时",
            "多为某个模组死循环或磁盘卡顿：降低视野/模拟距离，并逐个排查最近安装的模组。"),
        new DiagCrashRule("resource-pack",
            @"Failed to load resource pack|Unable to load resource pack|ResourcePackException",
            "资源包加载失败",
            "移除损坏的资源包文件，或确认资源包版本与游戏版本一致后重新放入 resourcepacks。"),
        new DiagCrashRule("forge-fml",
            @"FML has found a problem|net\.minecraftforge\.fml|LoaderException",
            "Forge 加载器报告问题",
            "按 FML 提示列表逐个处理缺失依赖与版本冲突，必要时把 Forge 版本对齐模组要求。"),
        new DiagCrashRule("shader-compile",
            @"Failed to compile shader|Shader compilation failed|GLSL",
            "着色器编译失败",
            "关闭或更换光影包，并确认光影版本支持当前游戏版本与显卡驱动。"),
    };

    /// <summary>规则条数。</summary>
    public static int Count => Catalog.Count;

    /// <summary>
    /// 在文本里按全部规则做一次匹配；只扫描末尾 <see cref="ScanWindow"/> 个字符。
    /// 返回按命中次数从多到少排序的结果。
    /// </summary>
    public static IReadOnlyList<DiagCrashRuleHit> Match(string text)
    {
        var hits = new List<DiagCrashRuleHit>();
        if (string.IsNullOrEmpty(text))
            return hits;

        var sample = text.Length > ScanWindow ? text[^ScanWindow..] : text;

        foreach (var rule in Catalog)
        {
            MatchCollection matches;
            try
            {
                matches = rule.Matcher.Matches(sample);
            }
            catch (RegexMatchTimeoutException)
            {
                continue;
            }

            if (matches.Count > 0)
                hits.Add(new DiagCrashRuleHit(rule.Code, rule.Title, rule.Suggestion, matches.Count));
        }

        return hits.OrderByDescending(h => h.Count).ToList();
    }

    /// <summary>规则表的一行摘要，供界面直接显示。</summary>
    public static string Summarize(DiagCrashRule rule)
        => rule.Code + " | " + rule.Title + " | " + rule.Pattern;
}
