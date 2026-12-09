#!/usr/bin/env python3
# SalmonLauncher (SL) — a Minecraft Java edition launcher
# Copyright (C) 2026 Hugo Mou
#
# This program is free software: you can redistribute it and/or modify it under
# the terms of the GNU General Public License as published by the Free Software
# Foundation, either version 3 of the License, or (at your option) any later version.
#
# This program is distributed in the hope that it will be useful, but WITHOUT
# ANY WARRANTY; without even the implied warranty of MERCHANTABILITY or FITNESS
# FOR A PARTICULAR PURPOSE. See the GNU General Public License for more details.
#
# You should have received a copy of the GNU General Public License along with
# this program. If not, see <https://www.gnu.org/licenses/>.
#
# SPDX-License-Identifier: GPL-3.0-or-later
"""本地化清单工具（不依赖 .NET SDK，可在任意平台运行）。

作用：
1. 扫描能力注册表源码里的能力名称/描述，以及 XAML 里的静态中文文案；
2. 与 windows/SL.App/Localization/LocStrings.En.cs / LocStrings.Ja.cs 的现有词条比对，
   输出“还缺哪些语言”的工作清单；
3. 把翻译结果（JSON）合并回 C# 词表，跳过已存在的键，不产生重复键。

用法：
    python3 tools/l10n_extract.py --scan
    python3 tools/l10n_extract.py --worklist /tmp/sl-loc/worklist.json
    python3 tools/l10n_extract.py --merge /tmp/sl-loc/out
"""
from __future__ import annotations

import argparse
import glob
import json
import os
import re
import sys
from typing import Dict, List, Tuple

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
EXECUTORS = os.path.join(ROOT, "src", "shared", "SL.Core", "Capabilities", "Executors")
APP_DIR = os.path.join(ROOT, "src", "desktop", "SL.App")
LOC_DIR = os.path.join(ROOT, "shared", "SL.Shared", "Localization")
EN_FILE = os.path.join(LOC_DIR, "LocStrings.En.cs")
JA_FILE = os.path.join(LOC_DIR, "LocStrings.Ja.cs")

CJK = re.compile(r"[㐀-䶿一-鿿豈-﫿]")
# new CapabilityDescriptor("id", <group expr>, "name", "desc", ...)
RE_DESCRIPTOR = re.compile(
    r'new\s+CapabilityDescriptor\(\s*"((?:[^"\\]|\\.)*)"\s*,\s*[^,]+,\s*'
    r'"((?:[^"\\]|\\.)*)"\s*,\s*"((?:[^"\\]|\\.)*)"'
)
# Make("id", "name", "desc", ...)
RE_MAKE = re.compile(
    r'\bMake\(\s*"((?:[^"\\]|\\.)*)"\s*,\s*"((?:[^"\\]|\\.)*)"\s*,\s*"((?:[^"\\]|\\.)*)"'
)
RE_XAML_ATTR = re.compile(
    r'(?:Text|Header|Content|Title|Subtitle|PlaceholderText|ToolTipService\.ToolTip|'
    r'AutomationProperties\.Name)="([^"]*)"'
)
RE_XAML_TEXT = re.compile(r">([^<>{}]*[\u4e00-\u9fff][^<>{}]*)<")
RE_LOC_ENTRY = re.compile(r'\[\s*"((?:[^"\\]|\\.)*)"\s*\]\s*=\s*"((?:[^"\\]|\\.)*)"')
RE_PARAM_CALL = re.compile(r"CapabilityParam\.(?:Text|Bool|Choice|Integer)\s*\(")
RE_STRING_LIT = re.compile(r'"((?:[^"\\]|\\.)*)"')
# Loc.T("…") / Loc.Count(…, "…") —— C# 代码里的运行时文案（Android/WinUI 壳都可能有）
RE_LOCT_CALL = re.compile(r'\bLoc\.T\(\s*"((?:[^"\\]|\\.)*)"\s*\)')


def _match_paren(text: str, open_index: int) -> int:
    """返回与 open_index 处 '(' 配对的 ')' 下标；找不到返回 -1。"""
    depth = 0
    in_string = False
    escaped = False
    for i in range(open_index, len(text)):
        ch = text[i]
        if in_string:
            if escaped:
                escaped = False
            elif ch == "\\":
                escaped = True
            elif ch == '"':
                in_string = False
            continue
        if ch == '"':
            in_string = True
        elif ch == "(":
            depth += 1
        elif ch == ")":
            depth -= 1
            if depth == 0:
                return i
    return -1


def extract_param_descriptions() -> List[Tuple[str, str]]:
    """返回 (来源文件, 参数说明)。能力参数说明也是界面文案，需要一并本地化。"""
    items: List[Tuple[str, str]] = []
    for path in sorted(glob.glob(os.path.join(EXECUTORS, "*.cs"))):
        with open(path, encoding="utf-8") as fh:
            text = fh.read()
        for match in RE_PARAM_CALL.finditer(text):
            open_index = text.index("(", match.start())
            close = _match_paren(text, open_index)
            if close < 0:
                continue
            literals = RE_STRING_LIT.findall(text[open_index + 1:close])
            if len(literals) < 2:
                continue
            desc = unescape_cs(literals[-1])
            if CJK.search(desc):
                items.append((os.path.basename(path), desc))
    return items



def unescape_cs(text: str) -> str:
    out = []
    i = 0
    while i < len(text):
        ch = text[i]
        if ch == "\\" and i + 1 < len(text):
            nxt = text[i + 1]
            mapping = {"n": "\n", "r": "\r", "t": "\t", "\\": "\\", '"': '"', "'": "'", "0": "\0"}
            if nxt in mapping:
                out.append(mapping[nxt])
                i += 2
                continue
            out.append(nxt)
            i += 2
            continue
        out.append(ch)
        i += 1
    return "".join(out)


def escape_cs(text: str) -> str:
    return (
        text.replace("\\", "\\\\")
        .replace('"', '\\"')
        .replace("\r", "\\r")
        .replace("\n", "\\n")
        .replace("\t", "\\t")
    )


def load_loc(path: str) -> Dict[str, str]:
    if not os.path.exists(path):
        return {}
    with open(path, encoding="utf-8") as fh:
        text = fh.read()
    return {unescape_cs(k): unescape_cs(v) for k, v in RE_LOC_ENTRY.findall(text)}


def extract_capabilities() -> List[Tuple[str, str, str, str]]:
    """返回 (来源文件, 能力 id, 中文名称, 中文描述)。"""
    items: List[Tuple[str, str, str, str]] = []
    for path in sorted(glob.glob(os.path.join(EXECUTORS, "*.cs"))):
        with open(path, encoding="utf-8") as fh:
            text = fh.read()
        for regex in (RE_DESCRIPTOR, RE_MAKE):
            for match in regex.finditer(text):
                cap_id, name, desc = match.group(1), match.group(2), match.group(3)
                items.append((os.path.basename(path), unescape_cs(cap_id),
                              unescape_cs(name), unescape_cs(desc)))
    return items


def extract_xaml() -> List[Tuple[str, str]]:
    """返回 (来源文件, 静态中文文案)。"""
    items: List[Tuple[str, str]] = []
    for path in sorted(glob.glob(os.path.join(APP_DIR, "**", "*.xaml"), recursive=True)):
        with open(path, encoding="utf-8") as fh:
            text = fh.read()
        rel = os.path.relpath(path, ROOT)
        for value in RE_XAML_ATTR.findall(text):
            if CJK.search(value):
                items.append((rel, value))
        for value in RE_XAML_TEXT.findall(text):
            value = value.strip()
            if value and CJK.search(value):
                items.append((rel, value))
    return items


def extract_cs_loc_calls() -> List[Tuple[str, str]]:
    """返回 (来源文件, Loc.T 的中文文案)。C# 里运行时取值的文案也要进词表。"""
    items: List[Tuple[str, str]] = []
    for pattern in ("windows/**/*.cs", "android/**/*.cs", "shared/**/*.cs", "tools/**/*.cs"):
        for path in sorted(glob.glob(os.path.join(ROOT, pattern), recursive=True)):
            if os.sep + "obj" + os.sep in path or os.sep + "bin" + os.sep in path:
                continue
            # promo/（宣传截图与旧版本快照）与 legacy/（历史补丁脚本）不是活代码，不参与扫描
            if os.sep + "promo" + os.sep in path or os.sep + "legacy" + os.sep in path:
                continue
            with open(path, encoding="utf-8") as fh:
                text = fh.read()
            rel = os.path.relpath(path, ROOT)
            for value in RE_LOCT_CALL.findall(text):
                text_value = unescape_cs(value)
                if CJK.search(text_value):
                    items.append((rel, text_value))
    return items


def build_items() -> Tuple[List[dict], Dict[str, dict]]:
    en = load_loc(EN_FILE)
    ja = load_loc(JA_FILE)
    caps = extract_capabilities()
    xaml = extract_xaml()
    code = extract_cs_loc_calls()

    kinds: Dict[str, dict] = {}
    order: List[str] = []

    def touch(key: str, kind: str, source: str) -> None:
        if key not in kinds:
            kinds[key] = {"key": key, "kind": kind, "sources": [], "need_en": False, "need_ja": False}
            order.append(key)
        entry = kinds[key]
        if len(entry["sources"]) < 4 and source not in entry["sources"]:
            entry["sources"].append(source)

    for src, cap_id, name, desc in caps:
        touch(name, "ability-name", f"{src}:{cap_id}")
        touch(desc, "ability-desc", f"{src}:{cap_id}")

    for src, desc in extract_param_descriptions():
        touch(desc, "param-desc", src)

    for rel, value in xaml:
        touch(value, "xaml", rel)

    for rel, value in code:
        touch(value, "code", rel)

    for key, entry in kinds.items():
        entry["need_en"] = key not in en
        entry["need_ja"] = key not in ja

    items = [kinds[key] for key in order]
    return items, {"en": en, "ja": ja}


def cmd_scan(args: argparse.Namespace) -> int:
    items, tables = build_items()
    en, ja = tables["en"], tables["ja"]
    names = [i for i in items if i["kind"] == "ability-name"]
    descs = [i for i in items if i["kind"] == "ability-desc"]
    xamls = [i for i in items if i["kind"] == "xaml"]
    codes = [i for i in items if i["kind"] == "code"]
    print(f"词条总数 EN={len(en)} JA={len(ja)}")
    print(f"能力名称 {len(names)} 条：EN 缺 {sum(1 for i in names if i['need_en'])}，JA 缺 {sum(1 for i in names if i['need_ja'])}")
    print(f"能力描述 {len(descs)} 条：EN 缺 {sum(1 for i in descs if i['need_en'])}，JA 缺 {sum(1 for i in descs if i['need_ja'])}")
    print(f"XAML 文案 {len(xamls)} 条：EN 缺 {sum(1 for i in xamls if i['need_en'])}，JA 缺 {sum(1 for i in xamls if i['need_ja'])}")
    print(f"代码文案 {len(codes)} 条：EN 缺 {sum(1 for i in codes if i['need_en'])}，JA 缺 {sum(1 for i in codes if i['need_ja'])}")
    need = [i for i in items if i["need_en"] or i["need_ja"]]
    print(f"待翻译工作项 {len(need)} 条（EN {sum(1 for i in need if i['need_en'])} / JA {sum(1 for i in need if i['need_ja'])}）")
    if args.verbose:
        for item in need:
            print(f"  [{item['kind']}] en={int(item['need_en'])} ja={int(item['need_ja'])} {item['key'][:70]}")
    return 0


def cmd_worklist(args: argparse.Namespace) -> int:
    items, _ = build_items()
    need = [i for i in items if i["need_en"] or i["need_ja"]]
    payload = {
        "project": "SalmonLauncher",
        "sourceLanguage": "zh-Hans",
        "note": "key 是简体中文原文（本地化词表的键）；en/ja 为目标语言译文。",
        "items": need,
    }
    os.makedirs(os.path.dirname(os.path.abspath(args.worklist)), exist_ok=True)
    with open(args.worklist, "w", encoding="utf-8") as fh:
        json.dump(payload, fh, ensure_ascii=False, indent=2)
    print(f"已写出 {len(need)} 条待翻译条目 -> {args.worklist}")
    return 0


def _apply_to_file(path: str, entries: Dict[str, str]) -> int:
    with open(path, encoding="utf-8") as fh:
        text = fh.read()
    lines = text.split("\n")
    # 找到字典的收尾 "};"
    close = -1
    for index in range(len(lines) - 1, -1, -1):
        if lines[index].strip() == "};":
            close = index
            break
    if close < 0:
        raise RuntimeError(f"{path}: 找不到字典结尾 '}}'")

    existing = set(load_loc(path).keys())
    added = 0
    block: List[str] = []
    for key, value in entries.items():
        if key in existing or not value:
            continue
        existing.add(key)
        block.append(f'        ["{escape_cs(key)}"] = "{escape_cs(value)}",')
        added += 1
    if not block:
        return 0

    header = [
        "",
        "        // ---- 本地化补全（tools/l10n_extract.py --merge 自动生成，勿手工重排） ----",
    ]
    new_lines = lines[:close] + header + block + lines[close:]
    with open(path, "w", encoding="utf-8", newline="\n") as fh:
        fh.write("\n".join(new_lines))
    return added


def cmd_merge(args: argparse.Namespace) -> int:
    en_entries: Dict[str, str] = {}
    ja_entries: Dict[str, str] = {}
    files = sorted(glob.glob(os.path.join(args.merge, "*.json")))
    if not files:
        print(f"{args.merge} 下没有翻译结果文件", file=sys.stderr)
        return 1
    for path in files:
        with open(path, encoding="utf-8") as fh:
            data = json.load(fh)
        if isinstance(data, dict):
            rows = data.get("entries", data.get("items", []))
        else:
            rows = data
        # 目录里可能混着工作清单等其它 JSON：只接受“每条都是带 key 的对象”
        if not isinstance(rows, list) or any(not isinstance(r, dict) for r in rows):
            print(f"跳过（不是翻译结果文件）: {os.path.basename(path)}", file=sys.stderr)
            continue
        for row in rows:
            key = row.get("key", "")
            if not key:
                continue
            if row.get("en"):
                en_entries.setdefault(key, row["en"])
            if row.get("ja"):
                ja_entries.setdefault(key, row["ja"])
    en_added = _apply_to_file(EN_FILE, en_entries)
    ja_added = _apply_to_file(JA_FILE, ja_entries)
    print(f"合并完成：EN 新增 {en_added} 条，JA 新增 {ja_added} 条")
    return 0


def main(argv: List[str]) -> int:
    parser = argparse.ArgumentParser(description="SalmonLauncher 本地化清单工具")
    parser.add_argument("--scan", action="store_true", help="输出本地化覆盖率")
    parser.add_argument("--worklist", metavar="PATH", help="导出待翻译工作清单 JSON")
    parser.add_argument("--merge", metavar="DIR", help="把翻译结果目录合并进词表")
    parser.add_argument("--verbose", action="store_true", help="打印明细")
    args = parser.parse_args(argv)
    if args.worklist:
        return cmd_worklist(args)
    if args.merge:
        return cmd_merge(args)
    return cmd_scan(args)


if __name__ == "__main__":
    raise SystemExit(main(sys.argv[1:]))
