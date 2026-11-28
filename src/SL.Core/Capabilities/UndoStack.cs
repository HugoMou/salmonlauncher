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
using SL.Core.Logging;

namespace SL.Core.Capabilities;

/// <summary>一条可撤销记录。</summary>
public sealed record UndoEntry(string Token, string Description, DateTimeOffset CreatedAt);

/// <summary>
/// 撤销栈：删除类操作先进这里，界面给 5 秒撤销窗口，命令行支持 --undo。
/// </summary>
public sealed class UndoStack
{
    private const int Capacity = 32;

    private readonly List<(UndoEntry Entry, Func<Task> Action)> _entries = new();

    /// <summary>当前可撤销的操作（新的在前）。</summary>
    public IReadOnlyList<UndoEntry> Pending
        => _entries.Select(e => e.Entry).Reverse().ToList();

    /// <summary>可撤销数量。</summary>
    public int Count => _entries.Count;

    /// <summary>压入一步可撤销操作。</summary>
    public void Push(string token, string description, Func<Task> action)
    {
        if (string.IsNullOrWhiteSpace(token))
            return;

        _entries.Add((new UndoEntry(token, description, DateTimeOffset.Now), action));

        while (_entries.Count > Capacity)
            _entries.RemoveAt(0);
    }

    /// <summary>撤销最近一步；返回是否成功。</summary>
    public async Task<bool> UndoLastAsync()
    {
        if (_entries.Count == 0)
            return false;

        var last = _entries[^1];
        _entries.RemoveAt(_entries.Count - 1);

        try
        {
            await last.Action().ConfigureAwait(false);
            AppLog.Info("Undo", "已撤销：" + last.Entry.Description);
            return true;
        }
        catch (Exception ex)
        {
            AppLog.Error("Undo", ex);
            return false;
        }
    }

    /// <summary>撤销指定令牌；返回是否成功。</summary>
    public async Task<bool> UndoAsync(string token)
    {
        var index = _entries.FindIndex(e =>
            string.Equals(e.Entry.Token, token, StringComparison.OrdinalIgnoreCase));

        if (index < 0)
            return false;

        var target = _entries[index];
        _entries.RemoveAt(index);

        try
        {
            await target.Action().ConfigureAwait(false);
            return true;
        }
        catch (Exception ex)
        {
            AppLog.Error("Undo", ex);
            return false;
        }
    }

    /// <summary>清空（切换实例或退出时调用）。</summary>
    public void Clear() => _entries.Clear();
}