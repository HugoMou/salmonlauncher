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

namespace SL.Core.Capabilities.Executors;

/// <summary>
/// Java 选择的会话内状态：实例绑定与默认运行时。
/// 这里刻意不写 AppConfig（配置文件不归本执行器维护），因此进程退出即失效，
/// 所有相关能力的 Message 都会注明「本次会话内生效」。
/// </summary>
internal static class JavaSessionState
{
    private static readonly object Gate = new();
    private static readonly Dictionary<string, int> Bindings = new(StringComparer.OrdinalIgnoreCase);

    private static int _defaultMajor;
    private static string _defaultPath = "";

    /// <summary>当前已登记的绑定条数。</summary>
    public static int Count
    {
        get
        {
            lock (Gate)
                return Bindings.Count;
        }
    }

    /// <summary>登记一条实例绑定（重复登记直接覆盖）。</summary>
    public static void Bind(string instanceId, int major)
    {
        if (string.IsNullOrWhiteSpace(instanceId))
            return;

        lock (Gate)
            Bindings[instanceId.Trim()] = major;
    }

    /// <summary>查询实例绑定。</summary>
    public static bool TryGetBinding(string instanceId, out int major)
    {
        lock (Gate)
            return Bindings.TryGetValue(instanceId.Trim(), out major);
    }

    /// <summary>解除单个实例绑定；返回是否存在。</summary>
    public static bool Unbind(string instanceId)
    {
        lock (Gate)
            return Bindings.Remove(instanceId.Trim());
    }

    /// <summary>清空全部绑定，返回清理条数。</summary>
    public static int ClearAll()
    {
        lock (Gate)
        {
            var removed = Bindings.Count;
            Bindings.Clear();
            return removed;
        }
    }

    /// <summary>解除指向某个主版本的全部绑定，返回清理条数。</summary>
    public static int DetachMajor(int major)
    {
        lock (Gate)
        {
            var hits = Bindings.Where(pair => pair.Value == major).Select(pair => pair.Key).ToList();
            foreach (var key in hits)
                Bindings.Remove(key);
            return hits.Count;
        }
    }

    /// <summary>绑定快照（按实例 id 排序）。</summary>
    public static IReadOnlyList<KeyValuePair<string, int>> Snapshot()
    {
        lock (Gate)
            return Bindings
                .OrderBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase)
                .ToList();
    }

    /// <summary>设置默认 Java（会话内）。</summary>
    public static void SetDefault(int major, string path)
    {
        lock (Gate)
        {
            _defaultMajor = major;
            _defaultPath = path;
        }
    }

    /// <summary>读取默认 Java（会话内）。</summary>
    public static bool TryGetDefault(out int major, out string path)
    {
        lock (Gate)
        {
            major = _defaultMajor;
            path = _defaultPath;
            return _defaultMajor > 0 && _defaultPath.Length > 0;
        }
    }

    /// <summary>清空默认 Java（会话内）。</summary>
    public static void ClearDefault()
    {
        lock (Gate)
        {
            _defaultMajor = 0;
            _defaultPath = "";
        }
    }

    /// <summary>枚举磁盘上已有的实例 id（以存在核心 jar 为准，与启动管线一致）。</summary>
    public static IReadOnlyList<string> InstanceIds()
    {
        var root = Boot.Runtime.InstancesDir;
        if (!Directory.Exists(root))
            return Array.Empty<string>();

        var ids = new List<string>();
        try
        {
            foreach (var dir in Directory.EnumerateDirectories(root))
            {
                var id = Path.GetFileName(dir);
                if (id.Length == 0)
                    continue;
                if (File.Exists(Path.Combine(dir, "versions", id + ".jar")))
                    ids.Add(id);
            }
        }
        catch (Exception ex)
        {
            Logging.AppLog.Warn("JavaCapabilities", "枚举实例失败：" + ex.Message);
        }

        ids.Sort(StringComparer.OrdinalIgnoreCase);
        return ids;
    }
}
