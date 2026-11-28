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
using System.Text.Encodings.Web;
using System.Text.Json;
using SL.Core.Logging;

namespace SL.Core.Capabilities.Executors;

/// <summary>一条快捷键绑定：组合键 → 目标动作，并带上所属作用域通道。</summary>
internal sealed record KeyBinding(
    string Chord,
    string Action,
    string Scope,
    string Page,
    bool Enabled,
    string Source)
{
    /// <summary>所属通道：global / page:&lt;page&gt; / instance:&lt;page&gt;。</summary>
    public string Channel => KeyBindingStore.ChannelOf(Scope, Page);
}

/// <summary>一处键位冲突：同一通道里同一个组合键指向了多个动作。</summary>
internal sealed record KeyConflict(
    string Channel,
    string Chord,
    IReadOnlyList<string> Actions,
    bool Hard);

/// <summary>
/// 快捷键绑定表：内存副本 + 落盘 <c>keys/bindings.json</c>。
///
/// 设计取舍：绑定表是启动器全局状态，但没有宿主服务可挂载（不像设置那样有
/// <see cref="SettingsBridge"/>），所以这里自己持有静态表；写盘一律先写 .tmp 再整体替换，
/// dry-run 由能力执行器在调用写入前拦截，本类不感知 dry-run。
/// </summary>
internal static class KeyBindingStore
{
    /// <summary>可用的绑定作用域。</summary>
    internal static readonly string[] Scopes = { "global", "page", "instance" };

    /// <summary>可用的输出格式。</summary>
    internal static readonly string[] Formats = { "txt", "json", "md" };

    /// <summary>安全 / 强制两种写入姿态。</summary>
    internal static readonly string[] Modes = { "safe", "force" };

    /// <summary>风险过滤档位（从最严格到不过滤）。</summary>
    internal static readonly string[] Risks = { "safe", "confirm", "destructive", "all" };

    /// <summary>排序维度。</summary>
    internal static readonly string[] Sorts = { "id", "name", "risk" };

    /// <summary>数量上限档位。</summary>
    internal static readonly string[] Limits = { "20", "50", "200" };

    /// <summary>校验级别。</summary>
    internal static readonly string[] Levels = { "basic", "strict", "full" };

    /// <summary>描述详细度。</summary>
    internal static readonly string[] Details = { "brief", "normal", "full" };

    /// <summary>统计分组维度。</summary>
    internal static readonly string[] Groups = { "page", "action", "custom", "all" };

    private static readonly object Gate = new();

    private static List<KeyBinding>? _cache;

    /// <summary>绑定表落盘路径。</summary>
    internal static string BindingsPath => Path.Combine(Boot.Runtime.Root, "keys", "bindings.json");

    /// <summary>清空前的备份路径。</summary>
    internal static string BackupPath => Path.Combine(Boot.Runtime.Root, "keys", "bindings.backup.json");

    /// <summary>作用域 + 页面 → 通道名。</summary>
    internal static string ChannelOf(string? scope, string? page)
    {
        var value = (scope ?? "").Trim().ToLowerInvariant();
        if (value.Length == 0 || value == "global")
            return "global";

        var name = (page ?? "").Trim().ToLowerInvariant();
        if (name.Length == 0)
            name = KeyActions.FallbackPage;

        return (value == "instance" ? "instance:" : "page:") + name;
    }

    /// <summary>当前绑定表快照；首次访问时从磁盘读取，文件缺失则用启动器默认预设。</summary>
    internal static IReadOnlyList<KeyBinding> Snapshot()
    {
        lock (Gate)
            return LoadLocked().ToArray();
    }

    /// <summary>整体替换内存表（不落盘）。</summary>
    internal static void ReplaceAll(IEnumerable<KeyBinding> bindings)
    {
        lock (Gate)
        {
            var cache = LoadLocked();
            cache.Clear();
            cache.AddRange(bindings);
        }
    }

    /// <summary>在通道内新增一条绑定；overwrite 为 true 时先移除同组合键的旧项。</summary>
    internal static void Upsert(KeyBinding binding, bool overwrite)
    {
        lock (Gate)
        {
            var cache = LoadLocked();
            var channel = binding.Channel;
            var chord = KeyChord.NormalizeOrRaw(binding.Chord);
            if (overwrite)
            {
                cache.RemoveAll(item => item.Channel.Equals(channel, StringComparison.OrdinalIgnoreCase)
                                        && item.Chord.Equals(chord, StringComparison.OrdinalIgnoreCase));
            }

            cache.Add(binding with { Chord = chord });
        }
    }

    /// <summary>按通道 + 组合键移除；cascade 为 true 时跨全部通道清理。返回移除条数。</summary>
    internal static int Remove(string chord, string channel, bool cascade, bool enabledOnly)
    {
        lock (Gate)
        {
            var cache = LoadLocked();
            var key = KeyChord.NormalizeOrRaw(chord);
            return cache.RemoveAll(item => item.Chord.Equals(key, StringComparison.OrdinalIgnoreCase)
                                           && (cascade || item.Channel.Equals(channel, StringComparison.OrdinalIgnoreCase))
                                           && (!enabledOnly || item.Enabled));
        }
    }

    /// <summary>移除通道内指向指定动作的绑定；返回移除条数。</summary>
    internal static int RemoveAction(string action, string channel, bool cascade)
    {
        lock (Gate)
        {
            var cache = LoadLocked();
            return cache.RemoveAll(item => item.Action.Equals(action, StringComparison.OrdinalIgnoreCase)
                                           && (cascade || item.Channel.Equals(channel, StringComparison.OrdinalIgnoreCase)));
        }
    }

    /// <summary>把内存表落盘到 bindings.json。</summary>
    internal static bool TrySave(out string? problem)
        => TryWriteBindings(BindingsPath, Snapshot(), true, out problem);

    /// <summary>把指定绑定行写成 JSON 文件（先写临时文件再替换）。</summary>
    internal static bool TryWriteBindings(string path, IReadOnlyList<KeyBinding> rows, bool indented, out string? problem)
    {
        problem = null;
        try
        {
            var directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);

            var temp = path + ".tmp";
            using (var stream = File.Create(temp))
            using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions
                   {
                       Indented = indented,
                       Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
                   }))
            {
                writer.WriteStartObject();
                writer.WriteString("format", "sl-keys-v1");
                writer.WriteString("savedAt", DateTimeOffset.Now.ToString("O", CultureInfo.InvariantCulture));
                writer.WriteNumber("count", rows.Count);
                writer.WriteStartArray("bindings");
                foreach (var row in rows)
                {
                    writer.WriteStartObject();
                    writer.WriteString("chord", row.Chord);
                    writer.WriteString("action", row.Action);
                    writer.WriteString("scope", row.Scope);
                    writer.WriteString("page", row.Page);
                    writer.WriteBoolean("enabled", row.Enabled);
                    writer.WriteString("source", row.Source);
                    writer.WriteEndObject();
                }

                writer.WriteEndArray();
                writer.WriteEndObject();
            }

            File.Move(temp, path, overwrite: true);
            AppLog.Info("Keys", "已写出键位表：" + path);
            return true;
        }
        catch (Exception ex)
        {
            problem = ex.Message;
            AppLog.Error("Keys", ex);
            return false;
        }
    }

    /// <summary>把纯文本写入文件（同样走临时文件替换）。</summary>
    internal static bool TryWriteText(string path, string text, out string? problem)
    {
        problem = null;
        try
        {
            var directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);

            var temp = path + ".tmp";
            File.WriteAllText(temp, text);
            File.Move(temp, path, overwrite: true);
            AppLog.Info("Keys", "已写出键位文件：" + path);
            return true;
        }
        catch (Exception ex)
        {
            problem = ex.Message;
            AppLog.Error("Keys", ex);
            return false;
        }
    }

    /// <summary>解析绑定表 JSON；problem 非空表示整份文件不可用。</summary>
    internal static List<KeyBinding> Parse(string text, out string? problem)
    {
        problem = null;
        var rows = new List<KeyBinding>();
        try
        {
            using var document = JsonDocument.Parse(text);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                problem = "根节点必须是 JSON 对象";
                return rows;
            }

            var found = false;
            foreach (var property in document.RootElement.EnumerateObject())
            {
                if (!property.Name.Equals("bindings", StringComparison.OrdinalIgnoreCase))
                    continue;

                if (property.Value.ValueKind != JsonValueKind.Array)
                {
                    problem = "bindings 字段必须是数组";
                    return rows;
                }

                found = true;
                foreach (var item in property.Value.EnumerateArray())
                {
                    if (item.ValueKind != JsonValueKind.Object)
                        continue;

                    var chord = ReadText(item, "chord", "");
                    var action = ReadText(item, "action", "");
                    if (chord.Length == 0 || action.Length == 0)
                        continue;

                    rows.Add(new KeyBinding(
                        KeyChord.NormalizeOrRaw(chord),
                        action.Trim(),
                        KeyActions.CanonicalScope(ReadText(item, "scope", "global")),
                        ReadText(item, "page", ""),
                        ReadBool(item, "enabled", true),
                        ReadText(item, "source", "import")));
                }
            }

            if (!found)
                problem = "缺少 bindings 数组";
        }
        catch (Exception ex)
        {
            problem = ex.Message;
        }

        return rows;
    }

    /// <summary>找出同一通道里重复使用同一组合键的绑定。</summary>
    internal static IReadOnlyList<KeyConflict> Conflicts(IReadOnlyList<KeyBinding> rows)
    {
        var buckets = new Dictionary<string, List<KeyBinding>>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in rows)
        {
            if (!row.Enabled)
                continue;

            var key = row.Channel + "|" + row.Chord;
            if (!buckets.TryGetValue(key, out var bucket))
            {
                bucket = new List<KeyBinding>();
                buckets[key] = bucket;
            }

            bucket.Add(row);
        }

        var found = new List<KeyConflict>();
        foreach (var bucket in buckets.Values)
        {
            var actions = bucket
                .Select(item => item.Action)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(item => item, StringComparer.Ordinal)
                .ToList();
            if (actions.Count < 2)
                continue;

            // 只要其中任一动作带确认/破坏性，冲突就必须拦住（软冲突只提示即可）
            var hard = actions.Any(action => !KeyActions.RiskOf(action).Equals("safe", StringComparison.Ordinal));
            found.Add(new KeyConflict(bucket[0].Channel, bucket[0].Chord, actions, hard));
        }

        return found
            .OrderBy(item => item.Channel, StringComparer.OrdinalIgnoreCase)
            .ThenBy(item => item.Chord, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>读取（必要时初始化）内存表；调用方必须持有 Gate。</summary>
    private static List<KeyBinding> LoadLocked()
    {
        if (_cache is not null)
            return _cache;

        var loaded = new List<KeyBinding>();
        var path = BindingsPath;
        try
        {
            if (File.Exists(path))
            {
                var parsed = Parse(File.ReadAllText(path), out var problem);
                if (problem is null)
                {
                    loaded.AddRange(parsed);
                }
                else
                {
                    AppLog.Warn("Keys", "键位表读取失败，改用默认键位：" + problem);
                    loaded.AddRange(KeyPresets.Build("default", "global"));
                }
            }
            else
            {
                loaded.AddRange(KeyPresets.Build("default", "global"));
            }
        }
        catch (Exception ex)
        {
            AppLog.Warn("Keys", "键位表读取失败，改用默认键位：" + ex.Message);
            loaded.AddRange(KeyPresets.Build("default", "global"));
        }

        _cache = loaded;
        return _cache;
    }

    private static string ReadText(JsonElement root, string name, string fallback)
    {
        foreach (var property in root.EnumerateObject())
        {
            if (!property.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
                continue;

            return property.Value.ValueKind == JsonValueKind.String
                ? property.Value.GetString() ?? fallback
                : fallback;
        }

        return fallback;
    }

    private static bool ReadBool(JsonElement root, string name, bool fallback)
    {
        foreach (var property in root.EnumerateObject())
        {
            if (!property.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
                continue;

            return property.Value.ValueKind switch
            {
                JsonValueKind.True => true,
                JsonValueKind.False => false,
                _ => fallback,
            };
        }

        return fallback;
    }
}

/// <summary>一个可绑定动作：页面跳转或启动器操作。</summary>
internal sealed record KeyActionSpec(string Id, string Name, string Risk, string Category);

/// <summary>可绑定动作目录（页面 id 与 PageCatalog 的路由保持一致，避免绑到不存在的页面）。</summary>
internal static class KeyActions
{
    /// <summary>页面级绑定的默认页面。</summary>
    internal const string FallbackPage = "launch.home";

    /// <summary>全部可绑定动作。</summary>
    internal static readonly IReadOnlyList<KeyActionSpec> All = new[]
    {
        new KeyActionSpec("page.launch.home", "打开启动面板", "safe", "page"),
        new KeyActionSpec("page.launch.tasks", "打开任务中心", "safe", "page"),
        new KeyActionSpec("page.inst.overview", "打开实例概览", "safe", "page"),
        new KeyActionSpec("page.inst.mods", "打开模组管理", "safe", "page"),
        new KeyActionSpec("page.inst.cfg", "打开实例设置", "safe", "page"),
        new KeyActionSpec("page.dl.game", "打开游戏版本", "safe", "page"),
        new KeyActionSpec("page.dl.pack", "打开模组仓库", "safe", "page"),
        new KeyActionSpec("page.tools.online", "打开联机", "safe", "page"),
        new KeyActionSpec("page.tools.diag", "打开崩溃诊断", "safe", "page"),
        new KeyActionSpec("page.tools.log", "打开应用日志", "safe", "page"),
        new KeyActionSpec("page.tools.features", "打开功能中心", "safe", "page"),
        new KeyActionSpec("page.st.global", "打开全局偏好", "safe", "page"),
        new KeyActionSpec("page.st.launch", "打开外观与设置", "safe", "page"),
        new KeyActionSpec("page.st.theme", "打开主题工坊", "safe", "page"),
        new KeyActionSpec("page.st.about", "打开关于", "safe", "page"),
        new KeyActionSpec("action.launch.start", "启动当前实例", "confirm", "action"),
        new KeyActionSpec("action.palette.open", "打开命令面板", "safe", "action"),
        new KeyActionSpec("action.search.focus", "聚焦搜索框", "safe", "action"),
        new KeyActionSpec("action.refresh", "刷新当前页面", "safe", "action"),
        new KeyActionSpec("action.reload", "重新载入数据", "safe", "action"),
        new KeyActionSpec("action.task.cancel", "取消全部任务", "destructive", "action"),
    };

    /// <summary>按 id 查动作；未知返回 null。</summary>
    internal static KeyActionSpec? Find(string id)
    {
        var target = (id ?? "").Trim();
        foreach (var item in All)
        {
            if (item.Id.Equals(target, StringComparison.OrdinalIgnoreCase))
                return item;
        }

        return null;
    }

    /// <summary>动作是否存在。</summary>
    internal static bool Exists(string id) => Find(id) is not null;

    /// <summary>动作风险；未知动作按 unknown 处理。</summary>
    internal static string RiskOf(string id) => Find(id)?.Risk ?? "unknown";

    /// <summary>动作显示名；未知动作回退到 id。</summary>
    internal static string NameOf(string id) => Find(id)?.Name ?? id;

    /// <summary>动作归类：page / action / 其它记为 custom。</summary>
    internal static string CategoryOf(string id) => Find(id)?.Category ?? "custom";

    /// <summary>把任意输入折成三个作用域之一。</summary>
    internal static string CanonicalScope(string? scope)
    {
        var value = (scope ?? "").Trim().ToLowerInvariant();
        return value switch
        {
            "page" => "page",
            "instance" => "instance",
            _ => "global",
        };
    }

    /// <summary>动作 id 是否像页面跳转。</summary>
    internal static bool IsPage(string id) => CategoryOf(id) == "page";
}

/// <summary>组合键规范化：统一修饰键顺序、主键大写，并拒绝系统保留组合。</summary>
internal static class KeyChord
{
    private static readonly string[] ModifierOrder = { "Ctrl", "Alt", "Shift", "Win" };

    private static readonly string[] NamedKeys =
    {
        "Space", "Tab", "Enter", "Escape", "Delete", "Backspace", "Insert", "Home", "End",
        "PageUp", "PageDown", "Up", "Down", "Left", "Right", "Plus", "Minus", "Comma",
        "Period", "Slash", "Backslash", "Semicolon", "Quote", "Backquote",
        "BracketLeft", "BracketRight",
    };

    /// <summary>规范化组合键；失败时给出中文原因。</summary>
    internal static bool TryNormalize(string? raw, out string chord, out string reason)
    {
        chord = "";
        reason = "";

        var text = (raw ?? "").Trim();
        if (text.Length == 0)
        {
            reason = "组合键为空";
            return false;
        }

        var modifiers = new List<string>();
        string? main = null;
        foreach (var part in text.Split('+'))
        {
            var token = part.Trim();
            if (token.Length == 0)
            {
                reason = "组合键里有空片段";
                return false;
            }

            var modifier = ModifierOf(token);
            if (modifier is not null)
            {
                if (modifiers.Contains(modifier, StringComparer.Ordinal))
                {
                    reason = "修饰键 " + modifier + " 重复出现";
                    return false;
                }

                modifiers.Add(modifier);
                continue;
            }

            if (main is not null)
            {
                reason = "只能有一个主键（当前同时出现 " + main + " 与 " + token + "）";
                return false;
            }

            if (!TryCanonicalKey(token, out var key))
            {
                reason = "无法识别的主键：" + token;
                return false;
            }

            main = key;
        }

        if (main is null)
        {
            reason = "缺少主键";
            return false;
        }

        if (modifiers.Count == 0 && !IsFunctionKey(main))
        {
            reason = "至少需要一个修饰键（单按 F1~F24 除外）";
            return false;
        }

        var ordered = ModifierOrder
            .Where(item => modifiers.Contains(item, StringComparer.Ordinal))
            .ToList();
        var result = string.Join("+", ordered.Append(main));

        if (result.Equals("Ctrl+Alt+Delete", StringComparison.OrdinalIgnoreCase))
        {
            reason = "Ctrl+Alt+Delete 是系统保留组合";
            return false;
        }

        chord = result;
        return true;
    }

    /// <summary>尽量规范化；失败时保留原样（用于展示导入的脏数据）。</summary>
    internal static string NormalizeOrRaw(string? raw)
        => TryNormalize(raw, out var chord, out _) ? chord : (raw ?? "").Trim();

    private static bool IsFunctionKey(string key)
    {
        if (key.Length < 2 || key[0] != 'F')
            return false;

        return int.TryParse(key.AsSpan(1), NumberStyles.Integer, CultureInfo.InvariantCulture, out var number)
               && number >= 1
               && number <= 24;
    }

    private static string? ModifierOf(string token)
    {
        return token.ToLowerInvariant() switch
        {
            "ctrl" or "control" or "ctl" => "Ctrl",
            "alt" or "option" or "opt" => "Alt",
            "shift" => "Shift",
            "win" or "meta" or "cmd" or "command" or "super" => "Win",
            _ => null,
        };
    }

    private static bool TryCanonicalKey(string token, out string key)
    {
        key = "";
        if (token.Length == 1 && char.IsLetterOrDigit(token[0]))
        {
            key = char.ToUpperInvariant(token[0]).ToString();
            return true;
        }

        if (token.Length is 2 or 3
            && (token[0] == 'f' || token[0] == 'F')
            && int.TryParse(token.AsSpan(1), NumberStyles.Integer, CultureInfo.InvariantCulture, out var number)
            && number is >= 1 and <= 24)
        {
            key = "F" + number.ToString(CultureInfo.InvariantCulture);
            return true;
        }

        foreach (var named in NamedKeys)
        {
            if (!named.Equals(token, StringComparison.OrdinalIgnoreCase))
                continue;

            key = named;
            return true;
        }

        return false;
    }
}

/// <summary>内置键位预设：默认 / VS Code 风格 / PCL 风格。</summary>
internal static class KeyPresets
{
    /// <summary>可用预设 id。</summary>
    internal static readonly string[] Ids = { "default", "vscode", "pcl" };

    /// <summary>预设显示名。</summary>
    internal static string NameOf(string preset) => preset.Trim().ToLowerInvariant() switch
    {
        "vscode" => "VS Code 风格",
        "pcl" => "PCL 启动器风格",
        _ => "启动器默认",
    };

    /// <summary>按目标作用域构造一套预设绑定。</summary>
    internal static IReadOnlyList<KeyBinding> Build(string preset, string scope)
    {
        var id = preset.Trim().ToLowerInvariant();
        if (!KeyPresetsInternal.Contains(id))
            id = "default";

        var channelScope = KeyActions.CanonicalScope(scope);
        var page = channelScope == "global" ? "" : KeyActions.FallbackPage;

        var rows = new List<KeyBinding>();
        foreach (var pair in Pairs(id))
        {
            rows.Add(new KeyBinding(pair.Chord, pair.Action, channelScope, page, true, "preset:" + id));
        }

        return rows;
    }

    private static IReadOnlyList<(string Chord, string Action)> Pairs(string preset) => preset switch
    {
        "vscode" => new[]
        {
            ("Ctrl+Shift+P", "action.palette.open"),
            ("Ctrl+P", "action.search.focus"),
            ("Ctrl+Comma", "page.st.global"),
            ("Ctrl+B", "page.inst.mods"),
            ("F5", "action.reload"),
        },
        "pcl" => new[]
        {
            ("F5", "action.refresh"),
            ("Ctrl+N", "action.launch.start"),
            ("F11", "page.launch.tasks"),
            ("Ctrl+E", "page.inst.overview"),
            ("Ctrl+Q", "page.dl.game"),
            ("F3", "page.tools.diag"),
        },
        _ => new[]
        {
            ("Ctrl+K", "action.palette.open"),
            ("Ctrl+F", "action.search.focus"),
            ("Ctrl+R", "action.reload"),
            ("F1", "page.tools.features"),
            ("Alt+Enter", "action.launch.start"),
            ("F5", "action.refresh"),
        },
    };

    /// <summary>预设 id 是否合法（忽略大小写）。</summary>
    private static class KeyPresetsInternal
    {
        internal static bool Contains(string preset)
        {
            foreach (var item in KeyPresets.Ids)
            {
                if (item.Equals(preset, StringComparison.OrdinalIgnoreCase))
                    return true;
            }

            return false;
        }
    }
}
