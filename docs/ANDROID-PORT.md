# Android 移植调研（goal: 安卓版启动器）

> 2026-12-06 首轮调研。目标：制作 SalmonLauncher 安卓版，联机用 Campfire 安卓版。

## 1. Campfire 安卓版（已确认存在）

- 上游仓库：`https://github.com/Xocio/Campfire`（GPL-3.0，与 Windows 版同源）
- Android 发布通道：**独立 tag 线 `android-vX.Y.Z`**，与 Windows 的 `vX.Y.Z` 并行
- 最新安卓版：**`android-v0.1.2`**，资产 `Campfire.apk`（约 34.6 MB）
  - https://github.com/Xocio/Campfire/releases/tag/android-v0.1.2
- 历史安卓版：`android-v0.1.0`、`android-v0.1.1`（APK 均约 34.6 MB）
- Windows 版当前随包版本：`v1.1.32`（`Campfire.exe`，随 SalmonLauncher 2.0.17 分发）
  - 注意：Windows 线已到 `v1.1.35`，安卓版线还在 `v0.1.x`，两边版本号不同步

**打包义务（沿用现有做法）**：APK 是官方发布原物，随安装包分发时必须
- 不重打包、不修改（`campfire/SOURCE-OFFER.txt` 的义务同样适用于 APK）
- 附带 LICENSE 与源码获取说明（tag `android-v0.1.2` 即对应源码）
- 下载更新时按 GitHub 公布的 SHA-256 校验

## 2. 现有代码的可移植性盘点

| 层 | 现状 | Android 可复用性 |
|---|---|---|
| `SL.Core`（465 能力/47 执行器） | `net10.0`，无 Windows 依赖 | **高**：可直接指向 `net10.0-android`，能力系统、下载器、Modrinth、诊断逻辑全部保留 |
| `SL.Data` | `net10.0` | **高**：路径与设置层只需适配 Android 数据目录 |
| `SL.App`（WinUI 3） | `net10.0-windows10.0.26100.0` | **不可复用**：XAML 树与 `Microsoft.UI` 全要重写 |
| 本地化词表（3376 条 EN/JA + 简繁） | 纯数据 | **完全复用**：`Loc.T` 机制可原样搬 |
| `tools/sl-selfcheck` | `net10.0` | **高**：大部分检查可直接跑 |

## 3. 技术选型候选

1. **.NET MAUI（`net10.0-android`）**——`SL.Core`/`SL.Data` 零改动引用，App 层用 MAUI XAML 重写；与现有 C# 资产（能力系统、词表、自检）同语言同工具链，迁移成本最低
2. **Avalonia UI**——跨 XAML 经验可迁移，但需要另一套 UI 工具链，且与 `SL.Core` 的集成要手工接线
3. **原生 Kotlin 重写**——放弃 465 能力与词表的全部复用，成本最高，仅在性能/兼容性有硬需求时考虑

**初步建议：方案 1（MAUI）**，把 `SL.Core`/`SL.Data` 加 `net10.0-android` target，App 层重写为 MAUI，WinUI 版保持并行。

## 4. 环境与构建限制

- 本机 Linux，**没有 Android SDK / JDK / gradle**；APK 构建需要：
  - .NET Android workload（`dotnet workload install android`，数 GB）
  - Android SDK + platform-tools + 至少 API 24+ platform
  - 或走 GitHub Actions / 服务器 CI（仓库无 Actions 配置，需新建）
- Minecraft Java 版在 Android 上本身依赖第三方 Java 运行时（PojavLauncher 一类方案）——Campfire APK 内部如何承载 Minecraft 运行时需要在其 README/文档里进一步确认，这是安卓版能否"直接玩"的关键未知项

## 5. 开工清单（下一轮）

1. 确认 Campfire APK 的运行前提（README：是否自带 Minecraft 加载/需要 PojavLauncher）
2. `SL.Core`/`SL.Data` 增加 `net10.0-android` target，静态检查编译通过
3. 新建 MAUI 壳工程（`src/SL.Android`），接 `SL.Core`，先跑通 3 个代表性能力（版本列表、实例列表、诊断）
4. 联机页接入 Campfire Android：下载 APK（SHA-256 校验）、安装引导、邀请码展示
5. `tools/sl-selfcheck` 增加 Android 兼容断言；CI 或远程构建产出 APK
6. 更新 `HANDOVER.md` / `CONTEXT.md`
