# SalmonLauncher — Context Summary for New AI Session

## Project
SalmonLauncher (SL) — Minecraft Java launcher, WinUI 3 / Windows App SDK 1.8 / .NET 10, C#, x64.
GitHub: `https://github.com/HugoMou/salmonlauncher`（remote `origin` = HTTPS，凭据由 credential helper 提供，本机可直接推送）。

## Standing Goals
1. "一直增加功能不要停" — keep adding features, never stop
2. "一直查找bug和不合理的地方要联网参考" — keep hunting bugs, reference external sources
3. User said "Bug太多" then "全部！！！" — fix ALL bug categories
4. 本轮目标：把交接文档里列出的全部未完成任务做完（见下方「本轮完成」）

## Current State（2026-12-09 刷新）
- 本地 HEAD = `origin/main` = `c89d612`（**已推送**，0 领先 / 0 落后）
- 仓库两部分布局（2026-12-10 起）：`windows/`（SL.App + SL.Cli + installer）、`shared/`（SL.Core + SL.Data + SL.Shared + tools + tests + docs + scripts + promo）；30 个历史 patch 脚本在 `shared/tools/legacy/`；`web/` 独立顶层。**安卓版已于 2026-12-10 按用户决定整体废除**（android/ 目录、android.yml、CampfireAndroid/AppUpdater/AppPaths.Android、官网 Android 卡片与 android-app.json、publish-android-release.sh 全部删除；SL.Core/SL.Data 回到 net10.0 单目标；29/29 测试、62/62 selfcheck 通过）
- 架构：三层单向依赖 `SL.App → SL.Core → SL.Data`；`windows/SL.Cli` 是独立第二实现（不引用 SL.Core）
- 能力系统：47 个执行器 / 465 个能力 / 33384 个真实功能点（`docs/features.generated.json`）
- 版本策略：**2.0.18 = 开发中版本**（`windows/SL.App/SL.App.csproj`、`windows/SL.App/WhatsNew.cs`）；
  **2.0.17 = 最新已发布版本**（README、`web/assets/data/releases.json`、GitHub Releases）。不要凭空造 v2.0.18 的 release。
- 行尾：仓库已加 `.gitattributes`（`* text=auto`，脚本/JSON 用 LF，ps1/bat 用 CRLF），本地 `core.autocrlf=input`
- 密钥：`SL.pem` / `*.pem` / `*.pfx` / `*.p12` 已在 `.gitignore` 中，**永远不要提交**（重组时误入提交的 SalmonLauncher.pfx 已在推送前移除）

## 本轮完成（HANDOVER §3 未完成任务）
1. **第三方 OAuth 登录**：新增 `shared/SL.Core/Account/ThirdPartyAuth.cs`（Google / GitHub 设备码流程）、
   `windows/SL.App/Dialogs/ThirdPartyLoginDialog.xaml(.cs)`，账户页接入「Google 登录 / GitHub 登录 / 配置客户端」。
   第三方身份是**社区身份**，不能作为启动账户（`AccountStore.UpsertOAuth` 不改 ActiveId）。
   client id 来自环境变量 `SL_OAUTH_GOOGLE_CLIENT_ID` / `SL_OAUTH_GITHUB_CLIENT_ID`，或界面里填一次后存
   `<数据目录>/config/oauth.json`。
2. **官网 JS 仓库同步**：新增 `shared/scripts/sync-web-repo.sh`（rsync 到独立官网仓库或服务器，支持 `--dry-run`、
   `--commit`、`PUSH_REMOTE` 自动 push），并写进 `web/DEPLOY.md`。
3. **本地化流水线**：新增 `shared/tools/l10n_extract.py`（扫描/工作清单/合并，纯 Python 不依赖 .NET）、
   `docs/LOCALIZATION.md`；能力名称/说明、XAML 静态文案、能力参数说明全部补齐 EN/JA。
   `shared/tools/sl-capgen` 新增 `--names --loc-out <path>` 导出能力文本表。
4. **界面本地化接线**：`PageCatalog` / `CommandPaletteDialog` / `CapabilityDetailPage` / `CapabilityGroupPage` /
   `FavoritesPage` / `RecentPage` / `CapabilityBridge` 统一走 `Loc.T(...)`，搜索也匹配译名。
5. **版本号与仓库卫生**：安装脚本自动读取 csproj 版本号；官网/README 的旧版本号已更新；行尾统一；密钥忽略。

## 仍然未完成 / 需要人工
- **推送到 GitHub**：本机没有任何 GitHub 凭据（无 SSH 私钥、无 PAT、无 gh），SSH 报 `Host key verification failed`，
  HTTPS 被本机代理的 MITM 证书挡住（`curl -k` 可通）。代码已本地提交，推送命令见 HANDOVER §3.A。
- 编译/自检/截图验证需要在 Windows + .NET 10 SDK 上做（本机是 Linux，无 dotnet，目标 `net10.0-windows10.0.26100.0`）。

## Android 版（进行中，goal `goal-fdfe0765`）
- 方案：.NET for Android（`net10.0-android`）壳工程 `android/SL.Android` 接 `SL.Core`/`SL.Shared`，WinUI 版并行保留
- 已落地：`SL.Shared`（词表+平台无关 Loc）、`AppPaths.Android.cs`（应用专属外部存储）、`CampfireAndroid.cs`（APK 下载+SHA-256 校验）、Android 首屏 MVP（注册表统计 + `dl.game.list` 干跑 + Campfire 下载/启动按钮）
- Campfire 安卓版：上游 `android-v0.1.2`（`Campfire.apk` 34.6MB），独立发布线，只下载原物不重打包
- 本机构建环境：.NET Android workload 36.1.2 + Android SDK(platform-36/build-tools 36) + Temurin JDK17
- **APK 已产出**：`android/SL.Android/bin/Release/net10.0-android/com.hugomou.salmonlauncher-Signed.apk`（14MB，2.0.18，minSdk24/targetSdk36），selfcheck 62/62、l10n 0 缺口保持通过
- 待做：完整 UI（版本安装/实例/联机页）、selfcheck Android 断言、APK 上传 CI（GitHub Actions 本机无凭据无法触发）
- 构建环境已跑通：workload 重装对齐后模板与 SL.Core/SL.Android 均可编译（nuget.org 被镜像到 azure.cn 的坑见 docs/ANDROID-PORT.md）

## Key APIs
- `CapabilityBridge.Stats()` → (47 执行器, 465 能力, 33384 功能点)
- `CapabilityBridge.RunAsync(descriptor, args, dryRun)` → CapabilityResult
- `CapabilityBridge.FavoriteAbilities()` / `RecentAbilities()` / `ClearRecent()` / `ClearFavorites()`
- `CapabilityHistory.Load()` / `Append(record)` / `Clear()` — max 200
- `CapabilityPresets.Load(id)` / `Save(id, name, args)` / `Delete(id, name)` — max 12/ability
- `Loc.T(key)` / `Loc.Count(count, unit)` / `Loc.ApplyTo(root)` / `Loc.SwitchTo(lang, root)`
- `AppServices.Nav.Navigate(key)` / `AppServices.Settings.Current` / `.Update(...)`
- `AppServices.Dialogs.ConfirmAsync/AlertAsync/PromptAsync/ChooseAsync/ShowCustomAsync`
- `AppServices.Notify.Publish(kind, message)`
- `AccountStore.Load()/UpsertMsa(session)/UpsertOAuth(profile)/AddOffline(name)/Remove(id)/SetActive(id)`
- `ThirdPartyAuth.StartAsync(provider)` / `LoginAsync(provider, deviceCode, interval, maxSeconds, step)` / `ClientId(provider)` / `SetClientId(provider, id)`

## 本地化流水线（不依赖 .NET）
```bash
python3 shared/tools/l10n_extract.py --scan                         # 覆盖率报告
python3 shared/tools/l10n_extract.py --worklist .l10n-work/worklist.json
python3 shared/tools/l10n_extract.py --merge .l10n-work/out        # 合并（幂等、不产生重复键）
```

## Capture Recipe（Windows）
```
$env:SL_DATA_DIR = "D:\SalmonLauncher\.trial-data"
cmd /c start "" "src\SL.App\bin\x64\Release\net10.0-windows10.0.26100.0\win-x64\SL.exe" --capture ".cap12" --capture-page "tools.features"
# 每个路由跑两次（LastPageKey 竞态）
```

## DSH 插件
HANDOVER §7 有完整清单。当前这个 Linux profile 只装了 `dsh-base` + `dsh-web-app` 两个官方 bundle，
社区插件未安装（安装需要用户批准，本会话策略是"永不询问"，因此未尝试）。

## Environment
- 本轮环境：Linux `/home/hugomou/SalmonLauncher`，无 dotnet SDK，目标工程是 Windows-only
- 代理 MITM 导致 HTTPS 证书链不可信（`curl -k` 可绕过）
- `.trial-data`、`.cap*` 已 gitignore
