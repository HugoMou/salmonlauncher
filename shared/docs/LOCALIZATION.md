# 本地化流水线（能力文案 / XAML 静态文案）

本文件说明 `tools/l10n_extract.py` 的用法。它不依赖 .NET SDK，在任何平台都能跑，
用来在 **简体中文原文 → 英文 / 日文** 之间建立一条可重复的补全流程。

## 1. 词表与键

- 源语言固定为 **简体中文**，**中文原文本身就是词表的键**。
- 词表文件：
  - `src/SL.Shared/Localization/LocStrings.En.cs`（英文）
  - `src/SL.Shared/Localization/LocStrings.Ja.cs`（日文）
  - `src/SL.Shared/Localization/LocStrings.Hant.cs`（繁体：由简体自动转换，不单独维护）
- 运行时取值一律走 `Loc.T(key)`；`Loc.ApplyTo(root)` 会遍历控件树，把
  `TextBlock.Text`、`TextBox.PlaceholderText`、`ToggleSwitch.On/OffContent`、
  `ContentControl.Content`、`ToolTipService.ToolTip`、`AutomationProperties.Name`
  里的静态文案按词表替换。因此 **XAML 里写死的中文只要进了词表就会被翻译**。

## 2. 三个命令

```bash
# 覆盖率报告：EN/JA 各缺多少条
python3 tools/l10n_extract.py --scan

# 导出待翻译清单（JSON）
python3 tools/l10n_extract.py --worklist .l10n-work/worklist.json

# 把翻译结果合并回 C# 词表（跳过已存在的键，可重复执行）
python3 tools/l10n_extract.py --merge .l10n-work/out
```

- `--scan` 会分别报告：能力名称、能力描述、XAML 静态文案三类在 EN/JA 下的缺口。
- `--merge` 只会 **追加** 词条，不会覆盖已有译文，也不会产生重复键；
  新增内容统一追加在字典结尾 `};` 之前，并带一行自动生成标记：
  `// ---- 本地化补全（tools/l10n_extract.py --merge 自动生成，勿手工重排） ----`

## 3. 翻译结果格式

每个分片输出一个 JSON 文件（文件名任意，扩展名 `.json`）：

```json
{
  "entries": [
    { "key": "简体中文原文", "en": "English text", "ja": "日本語テキスト" }
  ]
}
```

- `key` 必须与清单里的中文 **逐字一致**（包含标点与全角/半角）。
- 不需要的语言填空字符串 `""`；合并时会被自动忽略。
- 占位符（`{0}` 等）与技术标识（Minecraft、Fabric、Modrinth、Java、`.jar`、能力 id …）保持原样。

## 4. 扫描范围

| 类别 | 来源 | 典型调用 |
| --- | --- | --- |
| 能力名称 | `new CapabilityDescriptor("id", <group>, "名称", "说明", …)` | `src/SL.Core/Capabilities/Executors/*.cs` |
| 能力说明 | 同上（第四个参数） | 同上 |
| 能力参数说明 | `CapabilityParam.Text/Bool/Choice/Integer(...)` 最后一个字符串参数 | 同上 |
| XAML 静态文案 | `Text/Header/Content/Title/Subtitle/PlaceholderText/ToolTipService.ToolTip/AutomationProperties.Name` 属性值与元素文本 | `src/SL.App/**/*.xaml` |

> 扫描基于正则，属于“尽力而为”：新增能力时如果名称或说明被换行拼接、插值或放在
> 非常规位置，扫描可能漏掉。合并后请用 `--scan` 复核，必要时手工补一条词条。

## 5. 导出能力文本表（capgen）

`tools/sl-capgen` 可以把能力名称、说明与参数说明导出成 JSON 文本表，便于喂给
翻译流水线或做批量校对：

```bash
dotnet run --project tools/sl-capgen -- --names --loc-out docs/ability-texts.json
```

不带 `--loc-out` 时，`--names` 仍然输出 `id \t 名称 \t 分组` 的 TSV。

## 6. 提交前自查

```bash
python3 tools/l10n_extract.py --scan            # 期望：EN / JA 缺口为 0
python3 - <<'PY'
import re
for f in ["src/SL.Shared/Localization/LocStrings.En.cs", "src/SL.Shared/Localization/LocStrings.Ja.cs"]:
    keys = re.findall(r'\[\s*"((?:[^"\\]|\\.)*)"\s*\]\s*=', open(f, encoding="utf-8").read())
    dups = [k for k in set(keys) if keys.count(k) > 1]
    print(f, len(keys), "dups", len(dups))
PY
```
