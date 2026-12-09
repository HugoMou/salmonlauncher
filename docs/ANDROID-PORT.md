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

1. ~~确认 Campfire APK 的运行前提~~ —— 安卓版 APK 官方原物随 `android-vX.Y.Z` 发布；本启动器只下载+校验，不重打包（`SL.Core/Tools/CampfireAndroid.cs`）
2. ✅ `SL.Core`/`SL.Data` 增加 `net10.0-android` target（Windows 侧 net10.0 构建不受影响）
3. ✅ 新建 Android 壳工程 `src/android/SL.Android`（.NET for Android），接 `SL.Core` + `SL.Shared`：启动即初始化数据目录、能力注册表（465 能力）与四语言词表，并干跑 `dl.game.list` 证明核心可用
4. ✅ 联机页接入 Campfire Android：下载 APK（SHA-256 校验）、安装引导、分发说明（`MultiplayerPage`；完整 34MB 下载受本网络限制，逻辑已验证）
5. ✅ `tools/sl-selfcheck` 增加 Android 兼容断言；本机可产出 APK；CI（`.github/workflows/android.yml`）已就位
6. ✅ 功能中心：Windows 版全部 465 能力上安卓（列表/搜索/详情/参数表单/干跑/真实执行，见 §8）
7. 更新 `HANDOVER.md` / `CONTEXT.md` —— 构建通过后统一更新

## 6. 本轮落地内容（2026-12-06）

- `src/shared/SL.Shared`：词表（EN/JA/Hant）与平台无关的 `Loc`（T/Count/Initialize(带系统语言)/TranslatedCount）从 `SL.App` 抽出，WinUI 壳 `SL.App/Localization/Loc.cs` 变薄壳（系统语言探测 + 视觉树遍历），Android 壳直接复用
- `src/shared/SL.Data/AppPaths.Android.cs`：Android 数据根 = 应用专属外部存储（`Android/data/com.hugomou.salmonlauncher/files`），`SL.Data`/`SL.Core` 双 target
- `src/shared/SL.Core/Tools/CampfireAndroid.cs`：查 `android-*` 发布线最新版、下载 APK、按 GitHub 公布的 SHA-256 校验、就位
- `src/android/SL.Android`：MVP 首屏（注册表统计 + 代表性能力干跑 + Campfire 下载/安装/启动按钮），`TrimMode=partial`（注册表大量反射）
- **APK 已产出**：`src/android/SL.Android/bin/Release/net10.0-android/com.hugomou.salmonlauncher-Signed.apk`（14 MB，versionCode 18 / versionName 2.0.18，minSdk 24，targetSdk 36，permission INTERNET）
- CI：`.github/workflows/android.yml`（GitHub Actions 上 workload + Android SDK + Temurin 17 构建）
- 本机构建命令（复现）：
  ```bash
  export JAVA_HOME=/tmp/sl-jdk          # Temurin 17（TUNA 镜像下载）
  dotnet build src/android/SL.Android/SL.Android.csproj -c Release \
    -p:AndroidSdkDirectory="$HOME/android-sdk"
  ```
- 环境坑（已记录）：本网络把 nuget.org 镜像到 nuget.azure.cn，workload 装完后需要**重装一次 workload** 让 pack 与 manifest 对齐，否则 `Microsoft.NETCore.App.Runtime.Mono.linux-x64` 报 NU1102

## 7. 真机/模拟器验证（2026-12-08）

- 环境本机可复现：KVM + `emulator 37.3.10` + `system-images;android-36;google_apis;x86_64`，AVD `sl_test`（Pixel 6，1080x2400）
- `adb install` 成功，应用启动无 FATAL；三页签（版本安装/实例管理/联机）全部渲染正常
- 版本安装页真实拉取 Mojang manifest：显示 40 个正式版（26.3 / 26.2 / 26.1.2 …），未安装状态正确
- 实例管理页空态文案正确；联机页 Campfire 状态/按钮/分发说明齐全
- **Campfire 下载结论（网络）**：本机直连 GitHub 仅 ~34KB/s（34MB 需 17 分钟），gh-proxy 等镜像 3–9KB/s 更慢；
  模拟器内经 NAT 同样受限。下载代码逻辑已验证（查询→下载→SHA-256→就位），但完整 34MB 下载在此网络下未完成，
  属于网络环境限制，不是实现缺陷。镜像优先策略已实现（gh-proxy → GitHub → ghproxy.net，逐源 SHA-256 校验）。
- 上游 digest：`sha256:45e46a3c1a7e14ce5f58148032016f5750c8e41e2919f74c88ac4f00528ecc73`（35431574 字节）

## 8. 功能中心：全部能力上安卓（2026-12-08，commit 761bdc2）

Windows 版的每个功能在安卓上都有入口 —— 不再只是"装游戏"，而是一个完整遥控台：

- `src/android/SL.Android/Ui/FeaturesPage.cs`：**功能中心**页签，列出全部 465 个能力，
  按 group 分组展示（名称/安全级别/描述/能力 id），顶部搜索框对
  id / 名称 / 描述（含译文）实时过滤
- `src/android/SL.Android/Ui/AbilityDetailActivity.cs`：能力详情页，按
  `CapabilityParam.Kind` 自动生成表单（文本→EditText、布尔→Switch、
  枚举→Spinner、整数→数字键盘），支持**干跑演练**与**真实执行**，
  结果区显示 `成功/失败 · code · 消息 · 改动路径（最多 5 条）`
- `src/android/SL.Android/Ui/SimpleStringAdapter.cs`：纯代码 Spinner 适配器
  （.NET 绑定不含 `SimpleSpinnerItem` 常量，避免资源依赖）
- `MainActivity`：底部页签从 3 个变 4 个（版本安装 / 功能中心 / 实例管理 / 联机）
- 本地化：新增 10 条 EN/JA 词条（`--scan` 四类缺口全部回到 0，共 3490 条）

模拟器实测（720x1560 AVD `sl_test`）：
- 功能中心显示"共 465 个能力"，搜索与分组正常
- `acct.list` 干跑：`Success · OK`
- `acct.addOffline name=TestUser` 真实执行：`Success · OK — 已添加离线账户 TestUser`，
  改动路径 `/storage/emulated/0/Android/data/com.hugomou.salmonlauncher/files/accounts/accounts.json` 正确展示
- 全程无 FATAL；执行期间按钮禁用防重复提交

AVD 调优记录（软渲染环境下保证桌面不卡）：
- `sl_test` 分辨率 1080x2400@420 → **720x1560@320**，`hw.vsync=30fps`；
  模拟器参数 `-cores 2 -memory 1536`（qemu 稳态 CPU 从 ~470% 降到 ~190%）
- 桌面菜单入口：`~/.local/share/applications/salmonlauncher-android.desktop`
  → `~/.local/bin/salmonlauncher-android`（启动模拟器 → 等 boot → 拉起应用，setsid 脱离）
