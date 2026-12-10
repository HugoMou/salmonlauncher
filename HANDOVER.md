# SalmonLauncher — Handover Document

> Written 2026-12-05 by the lead agent for the next DSH session.
> This document carries the full state of the project: what was done, what's in flight, what's blocked, and what to do next.

## 0. Status Update — 2026-12-10 (latest round)

- **Android build retired** (user decision, this round): the whole `android/` tree, `.github/workflows/android.yml`,
  `shared/docs/ANDROID-PORT.md`, `shared/SL.Core/Tools/CampfireAndroid.cs` + `AppUpdater.cs` (both Android-only:
  APK download/verify/install handoff), `shared/SL.Data/AppPaths.Android.cs`, `web/assets/data/android-app.json`
  and `shared/scripts/publish-android-release.sh` are **deleted**. `SL.Core`/`SL.Data` are single-target
  `net10.0` again; `deploy.sh` lost `--with-apk`; `l10n_extract.py` no longer scans `android/**`; README and the
  site (index/download cards, `releases.js` android renderer) are Windows-only. Verified after removal:
  SL.Core/SL.Data/SL.Shared/SL.Cli build green, **29/29 tests pass**, selfcheck **62/62**.
- **Site cleaned**: the Android preview card is gone from `index.html` + `download.html`; the server copy of
  `web/apk/` should be removed too (site mirror no longer ships an APK).
- **Admin panel entry**: `/admin` and `/admin/` now 302-redirect to `/api/admin/` (added to the server-only
  nginx conf `/www/server/panel/vhost/nginx/sl.hugomou.com.conf`, backup kept at `*.bak-admin-redirect`) —
  users no longer hit a bare 404 when typing /admin. Password stays `SalmonLauncher1` (config `admin_password`).
- **Mail theming this round**: uniform NVIDIA-bulletin-style shells (white letterhead with the real salmon-logo
  PNG, salmon hero band, legal footer) across all five mail flows; admin panel gained preview / test-send /
  button support; real logo replaced the fish emoji in mails and on `verify.html`.

### Earlier — 2026-12-09 round

- **Desktop feature pages migrated to Android** (commit `fea4241`, version 2.0.21): the Android shell now
  has 9 tabs — 欢迎页/版本安装/实例管理/模组仓库/联机/账户/设置/更新/功能中心 — all sharing the same
  SL.Core as Windows. New pages, all verified live on the emulator (pixel-verified screenshots):
  - `Ui/ModsPage.cs` — Modrinth search + install (mods/shaderpacks/resourcepacks) into the active instance;
    real end-to-end pass: searched "sodium", installed `sodium-fabric-0.9.4+mc26.4.jar` into
    `files/instances/26.4-rc-2/mods/`.
  - `Ui/AccountPage.cs` — Microsoft device-code sign-in (`MsAuth`), offline accounts, list/set-active/remove
    through shared `AccountStore`; adding offline "Steve" persisted to `accounts.json`.
  - `Ui/SettingsPage.cs` — memory / JVM args / download source / concurrency / UI language; saving writes the
    same `config/settings.json` fields as desktop (verified on device: `TransferConcurrency: 8`).
  - `Ui/UpdatePage.cs` (earlier commit) + onboarding layer (`Ui/OnboardingView.cs`).
- **Two real bugs found & fixed in this round**:
  1. `SL.Core/Net/Modrinth.cs` — root-relative URLs became `file://` URIs on Unix/Android
     (`Uri.TryCreate("/search?…", Absolute)` succeeds there, fails on Windows); now forced to http(s).
  2. `MainActivity.cs` — `_pages` cache was a 5-slot array while the shell grew to 9 tabs; the
     `_pages.Length <= index` guard silently ignored tabs ≥ 4 (Multiplayer rendered blank, Account/Settings/
     Update/Feature center did nothing). Now sized 9 + auto-resizes.
- Emulator quirks (for future UI testing): `uiautomator dump` can lag one interaction behind — trust
  screenshots; a focused `EditText` swallows vertical drags (start content swipes on label text); the nav
  column is inside its own ScrollView (9 items exceed the 720px landscape height).
- **Android polish round done** (commit `49d1df8`): welcome page added as the first tab, app forced to
  `SensorLandscape`, .NET template icon replaced with a generated salmon icon set (5 densities + adaptive
  fg/bg + round). Fixed a real bug found during that round: `MainActivity.OnResume` refresh was a no-op
  (`_current == index` guard made `ShowPage` skip the rebuild) — stale pages now rebuild after returning from
  the system installer. Selfcheck 62/62, localization gaps 0 (EN=JA=3546 after this round's 31 new strings).
- **Website deploy script** (commit this round): `shared/scripts/deploy-web.sh` — one-shot rsync + server-side
  release sync + verify, using the server key. See item 2 below.
- **SL.pem policy**: the server private key lives in the repo root. The agent sandbox refuses any
  command that touches it (`secret.ext.pem` safety rule), so **the user runs the deploy/push
  commands themselves**. Keep `SL.pem` out of git (already in `.gitignore`); `chmod 600` it.
- **GitHub credentials**: still unconfigured on this machine. If `SL.pem` is (or gets) registered at
  GitHub as an account/deploy key, run:
  Since 2026-12-09 the remote is HTTPS (`https://github.com/HugoMou/salmonlauncher.git`) with a stored credential helper, and pushes work from this machine.
- **Website update this round**: download page Android card describes the landscape nine-tab UI.
  Changelog stays release-only per site policy.

---

## 1. Project Identity

- **Name**: SalmonLauncher (SL)
- **Repo**: `D:\SalmonLauncher` (GitHub: `https://github.com/HugoMou/salmonlauncher`)
- **Tech**: WinUI 3 / Windows App SDK 1.8, .NET 10, C#, x64
- **Architecture**: Repo split into two parts — `windows/` (SL.App + SL.Cli + installer) and `shared/` (SL.Core/SL.Data/SL.Shared + tools + tests + docs + scripts + promo); layering inside code: `SL.App` → `SL.Core` → `SL.Data`. The former `android/` part was **retired on 2026-12-10** (user decision).
- **Version**: 2.0.18 (development) / 2.0.17 (latest published release); current HEAD: `c89d612` (pushed to origin)
- **Capability manifest**: 47 executors / 465 abilities / 33384 real feature points
- **Goal**: "一直增加功能不要停" — keep adding features, user's standing instruction
- **Secondary goal**: "一直查找bug和不合理的地方要联网参考" — keep hunting bugs and referencing external sources
- **User complaint history**: "Bug太多" (m00769) → "全部！！！" (fix ALL categories)

---

## 2. Completed Work (Commits)

### Phase 1 — UI Overhaul (commit `903f45a`)
- Replaced topup 7670 filler rows with real parameter axes (33 Integer sample values added)
- FeatureCenterPage → hub (search, stats, group tiles, recent, favorites)
- CapabilityGroupPage (`fn.group.<g>`) and CapabilityDetailPage (`fn.<id>`) — per-ability parameter forms
- SettingsPage split into 7 per-section pages: AccountPage, AppearancePage, DownloadSettingsPage, UpdatePage, LanguagePage, PolicyPage, DataPage
- Theme trimmed to black/white + follow-system only (removed density, corner, font, animation, import/export)
- New WorldDetailPage (`inst.world`), RulesPage, KeysPage with real resource keys
- 33376 real feature-point rows (was 32000 with 7670 fake), all from real parameter axes

### Phase 2 — Bug Fixes (commit `678afad`)
- Integer editor `"G"` formatting → `Math.Round(...).ToString("0", InvariantCulture)` (was "1E+06")
- Settings persistence: `ActiveAccountId`, `EnableCardAnimation` added to AppSettings + both Map() overloads + Clone + ConfigEquals
- `UseMicaBackdrop` default flipped to `true`
- Removed duplicate first-open reload in FeatureCenterPage
- Tile subtitle `TextWrapping="Wrap"` + `MaxLines="2"` (was cut mid-phrase)
- `CapabilityGroups.NameOf` now uses `Loc.T()` for EN/JA translation

### Phase 3 — Features (commits `bd91147`, `353259a`, `baac009`, `f66afbf`, `b0fa340`, `f5e2a3c`, `690f9a6`, `1765ab6`)
- **收藏 (Favorites)**: max 50, toggle/favorite/clear, FavoritesPage (`tools.favorites`)
- **最近执行 (Recent)**: max 12, track last 12 executed abilities, RecentPage (`tools.recent`)
- **执行历史 (History)**: max 200 records, stats (avg cost, ability count, last time), filter (all/fail/success/dryrun), HistoryPage (`tools.history`)
- **参数预设 (Presets)**: max 12 per ability, save/load/delete, inline dialog for naming
- **最近一次执行 card**: on detail page showing last run result/time/cost
- **Plural fix**: `Loc.Count(count, unit)` helper for singular/plural (1 variant / 96 variants)

### Phase 4 — Localization (commit `065a054` + loc-fill)
- 116 entries added to EN and JA dictionaries
- 89 XAML-only literals translated (new pages' static strings)
- 22 sidebar/group labels translated
- 5 favorite keys translated
- 3 pre-existing duplicate keys removed (管理账户, 删除残留, Campfire)
- `LocStrings.En.cs` / `.Ja.cs` ~1105 keys each, 0 duplicates
- Core ability Name/Description still Chinese-only (464 abilities) — NOT YET DONE

### Phase 5 — Theme & Wallpaper (commit `065a054`)
- Black/white theme (跟随系统/浅色/深色), 8 accent colors, 6 built-in wallpapers + custom background image
- `ThemeCapabilities.theme.setWallpaper` capability
- MainWindow.ApplyTheme renders wallpaper layer
- AccentColor/WallpaperId/CustomWallpaperPath persisted both ways

### Phase 6 — Website & GitHub (commit `8eaf9f1`)
- 34 real app screenshots captured via `--capture-page` CLI
- `web/index.html`, `web/features.html`, `web/download.html` updated with real screenshots
- All 4 READMEs (EN, zh-CN, zh-Hant, ja) updated to v2.0.17 with screenshot galleries
- **sl.hugomou.com** deployed: SSL cert fixed, nginx configured, site live and verified
- **GitHub push FAILED**: HTTP 408 (GitHub service issue), SSH key rotated (removed old host key, new connection not yet verified)

### Phase 7 — Portable Mode (commit `de18a03`)
- `AppPaths.IsPortableMode()`: checks for `portable` marker file next to exe
- In portable mode: all data stored in `exe_dir/data/` instead of `%AppData%/SalmonLauncher`
- `SL_DATA_DIR` env var still takes precedence over portable mode
- Build 0/0, selfcheck 56/56 verified

### Phase 8 — Handover Cleanup Round (2026-12-06, local commits)
- **Third-party OAuth**: `ThirdPartyAuth.cs` + `ThirdPartyLoginDialog` + AccountPage buttons (see §3.D)
- **Localization**: ability names/descriptions (465), XAML literals (568), param descriptions — all EN/JA complete; `shared/tools/l10n_extract.py` + `docs/LOCALIZATION.md` pipeline; UI wiring through `Loc.T` everywhere
- **Website repo sync**: `shared/scripts/sync-web-repo.sh` + `web/DEPLOY.md` section
- **Version/hygiene**: installer auto-detects csproj version; `.gitattributes` line endings; `SL.pem` ignored
- **Verification on Linux**: .NET 10 SDK 10.0.404; selfcheck 62/62, capgen 47/465/33384, l10n scan 0 gaps; App build blocked by Windows-only XAML compiler (see §4)

### Phase 9 — Android Port (2026-12-06; **RETIRED 2026-12-10** — kept for history only, the Android build was removed by user decision; see Status Update 2026-12-10)
- **Plan**: `docs/ANDROID-PORT.md` — .NET for Android (`net10.0-android`) shell reusing `SL.Core` (465 abilities) + `SL.Shared` (localization), WinUI version stays parallel
- **Campfire Android**: upstream `android-v0.1.2` APK (34.6 MB) on its own release line; `SL.Core/Tools/CampfireAndroid.cs` queries/downloads/verifies SHA-256, never repacks
- **Built**: `SL.Core`/`SL.Data` multi-target `net10.0;net10.0-android` (both compile); `AppPaths.Android.cs` data root = app-specific external storage; Android MVP screen (registry stats + live `dl.game.list` dry-run + Campfire download/install/open)
- **CI**: `.github/workflows/android.yml` builds the APK on GitHub Actions (workload install + Android SDK + Temurin 17)
- **Local build env**: .NET Android workload 36.1.2, Android SDK (platform-36, build-tools 36, platform-tools), Temurin JDK 17 via TUNA mirror (nuget.org is mirrored to azure.cn on this network — workload reinstall was needed to align packs)
- **Remaining**: full Android UI (version install / instance / multiplayer pages), selfcheck Android assertions, artifact upload
- **Final verification (2026-12-06)**: `SL.Core`/`SL.Data` multi-target green (0 errors, pass `-p:AndroidSdkDirectory` for the android target), first signed APK verified via `aapt2 dump badging` (2.0.18, minSdk 24 / targetSdk 36, INTERNET permission), selfcheck 62/62, l10n scan 0 gaps; note the net10.0-android target **requires** `AndroidSdkDirectory` when the SDK lives outside the default location

---

## 2.b 订阅者通知约定（用户长期要求，2026-12-10）

**凡有更新或重大通知，必须通知官网订阅者**（sl.hugomou.com/api/data.sqlite 的 confirmed 订阅者）：

1. **新版本发布** — 自动：`/root/sl-sync/sync-web-releases.sh`（cron 每 2h）同步 releases.json 后调 `php api/notify-release.php <tag>`，未通知过的 tag 自动群发（幂等 by tag）。
2. **重大通知（非版本）** — 两个入口：
   - 管理面板：`https://sl.hugomou.com/api/admin/` → "发公告"卡片（标题≤120字、正文≤4000字，发全员，CSRF 防护）；
   - CLI：`cd /www/wwwroot/sl.hugomou.com/api && php notify-release.php --notice "标题" "正文（支持\n换行）"`。
3. 邮件走 curl smtps（163 授权码，已实测 sent=2 fail=0）；对同一收件人重复发信间隔 ≥1 分钟（163 频控）。
4. 官网入口：首页/下载页 sub-band 订阅表单（site.js `initInlineSubscribe`，四语言状态提示）+ contact.html#subscribe 完整表单 + 独立订阅页 subscribe.html（2026-12-10，hero+表单+三卡+验证流程说明，全站 nav/footer/sitemap 已加链接）；全站页脚"订阅更新"链接。
5. 部署 web/ 时 rsync 必须排除 `api/config.json`、`api/data.sqlite*`、`api/*.log`（--delete 会删掉服务器上的邮件配置与订阅库），规则已写进 web/DEPLOY.md。
6. 退订（2026-12-10，commit `8ba9445`）：每封邮件 footer 与 List-Unsubscribe 头都指向 `/api/unsubscribe.php?t=TOKEN`——`?t=` GET 一键退订（幂等，confirmed/pending → unsub）并 302 到落地页 unsubscribe.html；POST 是 RFC 8058 One-Click（204）；`?json=1` 只读 peek（打码邮箱）；`?do=1` 落地页确认按钮。E2E 全过（302 done / already / 204 / 恢复再订阅 pending→confirm→confirmed / 坏 token 404）。重新订阅会复用原行走标准双确认。

## 3. In-Flight / Unfinished Work

### A. GitHub Push (DONE — 2026-12-09)
- **Repo**: remote `origin` = `https://github.com/HugoMou/salmonlauncher.git` (HTTPS + stored credential helper; pushes from this machine work)
- **State**: local `main` = `origin/main` = `c89d612` (0 ahead / 0 behind). The full commit history, including the three-part repo restructure, is on GitHub.
- Earlier blocker resolved: SSH `Permission denied (publickey)` and the MITM-proxy CA issue are gone; a credential helper now authenticates HTTPS pushes.
- `git push origin main` takes a few minutes (slow uplink; promo backup snapshot contains 35 files of 60–88 MB that GitHub only warns about, hard limit is 100 MB).
- **Do not commit `SL.pem` or any `*.pfx`/`*.p12`** (both gitignored; the accidental `SalmonLauncher.pfx` blob was removed from the restructure commit before pushing)

### B. Core Ability Name/Description Localization (DONE)
- All 465 ability names and descriptions are now translated in EN and JA (`LocStrings.En.cs` / `LocStrings.Ja.cs`).
- UI wiring: `CapabilityDetailPage`, `CapabilityBridge` confirm/search, `PageCatalog`, `CommandPaletteDialog`, `CapabilityGroupPage`, `FavoritesPage`, `RecentPage` all use `Loc.T(descriptor.Name)` / `Loc.T(descriptor.Description)`; search also matches translated text.
- Workflow: `shared/tools/l10n_extract.py` (scan / worklist / merge, no .NET SDK needed) + `docs/LOCALIZATION.md`; `sl-capgen --names --loc-out docs/ability-texts.json` exports the ability text table.

### C. XAML Static Chinese Strings (DONE)
- All 568 scanned XAML literals are translated in EN and JA, including TermsPage legal text, ScreenshotsPage, and the new OAuth dialog.
- Runtime translation goes through `Loc.ApplyTo()`; new OAuth-dialog strings live in the dictionaries too.

### D. Third-Party Auth Login (DONE)
- New `shared/SL.Core/Account/ThirdPartyAuth.cs`: OAuth 2.0 device-authorization flow for Google (`https://oauth2.googleapis.com/device/code`) and GitHub (`https://github.com/login/device/code`), token polling, userinfo fetch.
- New `windows/SL.App/Dialogs/ThirdPartyLoginDialog.xaml(.cs)`: device-code UI with copy/open buttons and polling status, mirroring `DeviceCodeLoginDialog`.
- Account page: Google/GitHub sign-in buttons + client-id config buttons; `AccountVM.LoginThirdPartyAsync` / `ConfigureThirdPartyAsync`.
- Client id comes from env `SL_OAUTH_GOOGLE_CLIENT_ID` / `SL_OAUTH_GITHUB_CLIENT_ID`, or one-time UI entry saved to `<data>/config/oauth.json`.
- Design: third-party identities are **community identities** only — `AccountStore.UpsertOAuth` never touches the active launch account, and `HomeVM.LaunchAsync` / account deletion fallback skip `Kind == "oauth"` entries.

### E. Website JS Repo Sync (DONE)
- New `shared/scripts/sync-web-repo.sh`: rsync `web/` to a sibling website repo or server path; `--dry-run`, `--commit`, and `PUSH_REMOTE` auto-push; excludes generated `downloads/` and `assets/data/releases.json`.
- Documented in `web/DEPLOY.md` under "Syncing the site to a separate website repository".

### F. Dynamic Website: Contact + Subscribe + Release Mail (DONE 2026-12-09)
- `web/contact.html`: subscription + message forms POST to the site's own PHP API (JSON, fetch, localized status lines, honeypot `website` field); `?ok=subscribe|unsubscribe|badlink` bounce banners; mailto fallback links kept.
- `web/api/` (PHP 8, no framework): `bootstrap.php` (config/sqlite/rate-limit/handwritten SMTP), `subscribe.php`, `confirm.php`, `unsubscribe.php`, `contact.php`, `notify-release.php` (CLI, idempotent per tag, failed runs stay unmarked for retry), `admin/index.php` (token login, lists, CSV, read/delete).
- State outside web root `/www/sl-private/` (0700): `config.json` (SMTP user/pass, admin_token, `smtp_enabled`), `data.sqlite` (subscribers + messages), `notify-state.json`.
- Anti-spam: honeypot, 8 req/h/IP sliding window, 5000-char cap. Verified live on sl.hugomou.com (422 invalid / 429 limit / honeypot fake-ok / admin list all confirmed).
- **SMTP SOLVED (2026-12-10)**: hand-written SMTP over PHP streams failed against 163 — PHP's `fgets` returns `false` at TLS record boundaries and 163's Coremail frontend drips multi-line replies line-by-line, so the dialogue desynced. Final fix: `smtp_send_via()` now uses **curl `smtps://`** (libcurl runs the whole EHLO/AUTH/DATA dialogue itself) with a retry wrapper in `smtp_mail()`. Verified live: 163 SMTP connected 6/6, release-notify `sent=1 fail=0` in 3 s, subscribe → confirmation mail sent, confirm link → 302 `?ok=subscribe` + welcome mail, resubscribe → `already`, notify re-run → idempotent. Watch-outs: 163 rate-limits repeat mails to the same recipient (spread ~1 min apart); `smtp_enabled: true` is now set in `/www/sl-private/config.json`.
- Release-notify hook appended to `/root/sl-sync/sync-web-releases.sh` (calls `php api/notify-release.php <latest-tag>` after every sync; logs to `/www/sl-private/notify.log`).
- `web/DEPLOY.md` gained the "Dynamic endpoints" section (routes, private dir, admin panel, SMTP status, enable path).
- 管理后台密码（用户 2026-12-10 指定）：`SalmonLauncher1`，存于服务器 `/www/sl-private/config.json` 的 `admin_password`（旧 admin_token 已删除）。登录框文案已改为"管理员密码"。
- 邮件 HTML 统一（commit `d2d29e8`）：所有邮件共用 `mail_wrap($title, $inner, $unsubUrl, $unsubLine, $unsubLabel)` + `mail_btn($url, $label)` —— 🐟 品牌带+标题 / 正文 / footer（SalmonLauncher · sl.hugomou.com · 退订链接 + 语言化说明行）。notify-release 此前完全无壳、公告邮件 HTML 无退订链接，均已修复。
- 服务器 nginx：`/www/server/panel/vhost/nginx/sl.hugomou.com.conf` 的 index 指令已加 `index.php`（否则 /api/admin/ 目录请求 403）。此文件只在服务器上，不在仓库。
- 163 mailbox IMAP auth code lives only in `/www/sl-private/config.json` on the server — never in git; rotate it after any exposure.

### F. Capability Text Export (DONE)
- `shared/tools/sl-capgen --names --loc-out <path>` now emits JSON with ability id/group/name/description + parameter name/description/kind for the localization pipeline.

### G. Version & Repo Hygiene (DONE)
- `installer/build-installer.ps1` auto-detects the version from `src\SL.App\SL.App.csproj` (`<Version>2.0.18</Version>`) with a fallback; `installer/SL.iss` `#define AppVersion` matches.
- READMEs and website pages updated from stale 2.0.16/2.0.17 where appropriate; historical changelog references stay untouched.
- `.gitattributes` enforces line endings (`* text=auto`, LF for scripts/JSON, CRLF for ps1/bat); `core.autocrlf=input` set locally.
- `.gitignore` now ignores `SL.pem` / `*.pem` (installer cert — never commit).

### H. Repo Restructure into windows / android / shared (DONE 2026-12-09, commit `c89d612`)
- New top-level layout: `windows/` = `SL.App` + `SL.Cli` + `installer/`; `android/` = `SL.Android`; `shared/` = `SL.Core` + `SL.Data` + `SL.Shared` + `tools/` + `tests/` + `docs/` + `scripts/` + `promo/` (the "everything else" part). 30 legacy patch/fix scripts archived under `shared/tools/legacy/`.
- Reference updates: `SalmonLauncher.sln` project paths + solution folder renamed to `windows`; `shared/tools/sl-selfcheck|sl-capgen` and `shared/tests/SL.Tests` csproj refs; `windows/installer/build-installer.ps1` + `SL.iss`; `shared/scripts/*` root derivation (`/../..`) and cross-calls; `.github/workflows/android.yml`; `shared/tools/l10n_extract.py` (ROOT three levels up, `LOC_DIR=shared/SL.Shared/Localization`, glob over windows/android/shared/tools, skip `promo/` and `legacy/` snapshots); `shared/tools/sl-selfcheck/Program.cs` hardcoded repo paths; docs paths rewritten to zero stale `src/` hits.
- Verified after the move: `sl-selfcheck` builds 0 errors and **62/62 checks pass**; `android/SL.Android` full chain builds 0 errors; `l10n_extract.py --scan` EN=JA=3546 entries with **0 gaps** in all four categories; all four sln project paths exist on disk.
- README gained a "Repository layout" table mapping windows/android/shared(+web).

---

## 4. Build & Verification State

- **Build (Windows)**: `dotnet build SalmonLauncher.sln -c Release` → 0 warnings, 0 errors (verified in earlier Windows sessions)
- **Build (Linux, this round)**: .NET 10 SDK 10.0.404 installed locally; `shared/tools/sl-selfcheck` and `shared/tools/sl-capgen` build with **0 warnings / 0 errors** ✅
  - `windows/SL.App` itself still cannot build on Linux: the WinUI XAML compiler (`XamlCompiler.exe`) is a Windows PE binary and fails with `Exec format error` under Linux. App-level verification still requires Windows.
- **Selfcheck**: `dotnet run --project shared/tools/sl-selfcheck -c Release` → 通过 62 项，失败 0 项 ✅
  - 清单功能点 33384（真实参数轴，全部由参数穷举而来）
  - 清单与注册表完全一致（无截断/无填充）
  - 清单条目演练 33384 条（全量）；465 个能力全部有可执行实现
- **Capgen**: `dotnet run --project shared/tools/sl-capgen -- --names --loc-out docs/ability-texts.json` → 47 执行器 / 465 能力 / 33384 功能点 ✅
- **Localization**: `python3 shared/tools/l10n_extract.py --scan` → 词表 EN=JA=3546；能力名称、能力描述、XAML 文案、代码文案四类缺口均为 0；词表无重复键 ✅（扫描范围 windows/android/shared 的活代码，跳过 promo 快照与 legacy）
- **Screenshots**: 34 pages captured via `--capture-page` CLI, all clean (no ERROR/WARN/Crash in log)

---

## 5. Key File Locations

| File | Purpose |
|------|---------|
| `windows/SL.App/Navigation/PageCatalog.cs` | All page routes (fixed + dynamic `fn.*`/`fn.group.*`) |
| `windows/SL.App/Navigation/NavService.cs` | Navigation service, LastPageKey persistence |
| `windows/SL.App/Capabilities/CapabilityBridge.cs` | Bridge between UI and Core capabilities |
| `windows/SL.App/Capabilities/CapabilityGroups.cs` | Group name/glyph/order mapping (25 groups) |
| `windows/SL.App/Capabilities/CapabilityHistory.cs` | Execution history (max 200) |
| `windows/SL.App/Capabilities/CapabilityPresets.cs` | Parameter presets (max 12/ability) |
| `windows/SL.App/Pages/FeatureCenterPage.xaml(.cs)` | Feature hub: search, stats, tiles, recent, favorites |
| `windows/SL.App/Pages/CapabilityGroupPage.xaml(.cs)` | Per-group ability list |
| `windows/SL.App/Pages/CapabilityDetailPage.xaml(.cs)` | Per-ability parameter form + presets + last-run |
| `windows/SL.App/Pages/CapabilityHistoryPage.xaml(.cs)` | Execution history with stats/filter |
| `windows/SL.App/Pages/FavoritesPage.xaml(.cs)` | Favorites page |
| `windows/SL.App/Pages/RecentPage.xaml(.cs)` | Recent executions page |
| `windows/SL.App/Pages/WorldDetailPage.xaml(.cs)` | World detail (region files, level.dat, session lock) |
| `windows/SL.App/Pages/RulesPage.xaml(.cs)` | Rule library CRUD, import/export |
| `windows/SL.App/Pages/KeysPage.xaml(.cs)` | Key bindings, conflict detection |
| `windows/SL.App/Pages/AccountPage.xaml(.cs)` | Account management, Microsoft login |
| `windows/SL.App/Pages/AppearancePage.xaml(.cs)` | Theme mode (black/white), Mica, wallpaper |
| `windows/SL.App/Themes/ThemeManager.cs` | Theme rendering, accent colors, wallpapers |
| `shared/SL.Core/Settings/AppConfig.cs` | All settings fields |
| `shared/SL.Core/Settings/SettingsService.cs` | Settings load/save, Map() overloads |
| `shared/SL.Data/Settings/AppSettings.cs` | Persisted settings shape |
| `shared/SL.Data/AppPaths.cs` | Data root (portable mode + SL_DATA_DIR) |
| `shared/SL.Core/Account/MsAuth.cs` | Microsoft auth (device code, browser, refresh) |
| `shared/SL.Core/Account/AccountStore.cs` | Multi-account store (premium + offline) |
| `windows/SL.App/Localization/LocStrings.En.cs` | English translations (~1105 keys) |
| `windows/SL.App/Localization/LocStrings.Ja.cs` | Japanese translations (~1105 keys) |
| `shared/tools/sl-capgen/Program.cs` | Capability manifest generator |
| `shared/tools/sl-selfcheck/Program.cs` | 56-check verification suite |
| `web/index.html` | Website home page |
| `web/features.html` | Feature showcase |
| `web/download.html` | Download page |
| `README.md` / `README.zh-CN.md` / `README.zh-Hant.md` / `README.ja.md` | Documentation |

---

## 6. Capture Recipe (for screenshot verification)

```
$env:SL_DATA_DIR = "D:\SalmonLauncher\.trial-data"
$exe = "src\SL.App\bin\x64\Release\net10.0-windows10.0.26100.0\win-x64\SL.exe"
cmd /c start "" $exe --capture "D:\SalmonLauncher\.cap12" --capture-page "tools.features"
# Poll .cap12 for PNG; run TWICE per route (LastPageKey race)
```

- `.trial-data` has: OnboardingCompleted=true, TermsAccepted=true, ActiveInstanceId=1.21.4-fabric, one save "world"
- Seed history: `.trial-data\config\capability-history.json`
- Seed presets: `.trial-data\config\capability-presets.json`
- Seed favorites: regex-replace `"FavoriteAbilities": []` → `["acct.list","world.info"]`
- Log: `.trial-data\logs\app-YYYYMMDD.log` — check for `[ERROR]`, `[WARN]`, `[Crash]` (use `-SimpleMatch`, not regex)

---

## 7. DSH Plugin Installation Guide

The current DSH installation has these bundles/plugins installed. The next DSH session should install the same set:

### Core Bundles (auto-installed)
- `@deepseek-ai/dsh-base` (v0.2.2-rc.5) — core tools, session, compaction, subagent, web
- `@deepseek-ai/dsh-web-app` (v0.2.2-rc.5) — web GUI, sidebar, settings UI

### Community Plugins (installed via `dsh plugin install`)
```bash
# Market
dsh plugin install dshmarket

# Vision (for text-only LLMs)
dsh plugin install @liustack/modlens@3.27.6

# Free model access (DeepSeek V4.1 Flash, Kimi K3, etc.)
dsh plugin install dsh-our-free-model@^2.1.0

# Trash/recycle bin
dsh plugin install dsh-trash

# Vision router (built-in free vision chain)
dsh plugin install dsh-vision-router@3.5.0

# Long-term memory
dsh plugin install @vectorize-io/hindsight-coding-agents@0.9.0

# Tool marketplace (4000+ tools)
dsh plugin install treg-dsh

# Knowledge retrieval (WeKnora)
dsh plugin install @wxg-prc-cpg/dsh-weknora@0.1.0

# OpenViking memory
dsh plugin install @openviking/dsh-memory-plugin@0.5.44

# Context compression (billion-context)
dsh plugin install billion-context@0.1.218

# Volcengine (火山方舟)
dsh plugin install dsh-volcengine-plugin@^0.8.5

# 蓝甲 (pojia armor)
dsh plugin install @local/pojia-dsh@file:C:\Users\Hugo Mou\Downloads\蓝甲-pojia-dsh-7.0.0.tgz

# Better sidebar
dsh plugin install dsh-better-sidebar@0.33.0

# Codex UI (settings skin, sidebar, theme)
dsh plugin install @michengai/dsh-codex-ui@2.4.8

# Scratchpad
dsh plugin install @local/scratchpad

# Plugin market (official)
dsh plugin install @deepseek-ai/dsh-experimental-plugin-market-bundle
```

### Missing Bundles (need installation)
```bash
dsh plugin install @agents-anywhere/dsh-bridge-next
dsh plugin install @deepseek-ai/dsh-experimental-subagent-oar
```

### Settings to Preserve
- `SL_DATA_DIR` env var (if set)
- `.trial-data` directory (test data with seeded history/favorites)
- GitHub SSH: `ssh-keygen -R github.com` already done; test `ssh -T git@github.com`

---

## 8. DSH Configuration (Model Bindings & Plugins)

### Model Providers (from `~/.dsh/profiles/desktop/cordis.patch.yml`)

**Provider `ms` (ModelScope)** — apiKeyEnv: `MS_API_KEY`, baseURL: `https://api-inference.modelscope.cn/v1`, protocol: openai-completions
Models (30):
- deepseek-ai/DeepSeek-V4-Flash-0731, DeepSeek-V4-Pro, DeepSeek-V4-Pro-0813
- deepseek-ai/DeepSeek-V4.1-Flash, DeepSeek-V4.1-Flash-1017
- early-access/EA-29B-A4B
- MedAIBase/AntAngelMed
- meituan-longcat/LongCat-Flash-Lite
- MiniMax/MiniMax-M1-80k, MiniMax-M3
- mistralai/Mistral-Large-Instruct-2407
- moonshotai/Kimi-K3.1-Pro
- MusePublic/Qwen-Image-Edit, Qwen/Qwen-Image-Edit
- nex-agi/Nex-N2.5-mini, Nex-N2.5-Pro
- opencompass/CompassJudger-1-32B-Instruct
- OpenGVLab/InternVL3_5-241B-A28B
- PaddlePaddle/ERNIE-4.5-0.3B-PT, ERNIE-4.5-21B-A3B-PT, ERNIE-4.5-300B-A47B-PT, ERNIE-4.5-VL-28B-A3B-PT
- Qwen/Qwen3.5-122B-A10B, Qwen3.5-27B, Qwen3.5-35B-A3B, Qwen3.5-397B-A17B, Qwen3.8-27B, Qwen3.8-Flash-Next, Qwen4-35B-A3B
- Shanghai_AI_Laboratory/Intern-S1, Intern-S1-mini, Intern-S2-Preview
- stepfun-ai/Step-3.5-Flash, Step-3.7-Flash, Step-5-Preview
- XGenerationLab/XiYanSQL-QwenCoder-32B-2412, XiYanSQL-QwenCoder-32B-2504
- **XingChen-AGI/Xing4.1-Preview** ← current default model
- ZhipuAI/GLM-4.7-Flash, GLM-5.2

**Provider `nvidia`** — apiKeyEnv: `NVIDIA_API_KEY`
Models (20, all with contextWindow/maxTokens/input):
- deepseek-ai/deepseek-v4.1-flash (1M ctx, 384K max, text+image)
- google/diffusiongemma-26b-a4b-it (250K, 32K, text+image)
- google/gemma-3-12b-it (131K, 16K, text+image)
- google/gemma-3-4b-it (131K, 16K, text+image)
- meta/llama-3.2-11b-vision-instruct (128K, 4K, text+image)
- meta/llama-3.2-90b-vision-instruct (128K, 8K, text+image)
- meta/muse-glimmer-30b (131K, 131K, text+image)
- mistralai/mistral-7b-instruct-v0.3 (65K, 65K, text)
- moonshotai/kimi-k2.6 (262K, 262K, text+image)
- nvidia/cosmos-reason2-8b (131K, 16K, text+image)
- nvidia/llama-3.1-nemotron-70b-instruct (128K, 8K, text)
- nvidia/llama-3.1-nemotron-ultra-253b-v1 (128K, 16K, text)
- nvidia/nemotron-3-nano-omni-30b-a3b-reasoning (256K, 65K, text+image)
- nvidia/nemotron-3-ultra-550b-a55b (1M, 65K, text)
- nvidia/nemotron-3.5-lightning-30b-a3b (262K, 262K, text)
- nvidia/nemotron-3.5-super-vl-120b-a12b (1M, 8K, text+image)
- openai/gpt-oss-20b (131K, 32K, text)
- poolside/laguna-xs-2.1 (262K, 16K, text)
- z-ai/glm-5.3 (1M, 131K, text)
- z-ai/glm-5.3-flash (1M, 131K, text+image)

**Provider `volcengine` (火山方舟)** — apiKeyEnv: `ARK_API_KEY`, baseURL: `https://ark.cn-beijing.volces.com/api/v3`, protocol: anthropic-messages
Agent Plan models (22):
- ark-code-latest, doubao-seed-evolving, doubao-seed-2.1-pro, doubao-seed-2.1-turbo
- doubao-seed-2.0-lite, doubao-seed-2.1-lite, doubao-seed-2.0-mini
- deepseek-v4.1-flash, deepseek-v4.1-flash-economy, kimi-k3, glm-5.3, glm-5.3-flash
- minimax-m3, kimi-k2.7-code, deepseek-v4-flash, deepseek-v4-pro, kimi-k2.8-preview
- deepseek-latest, minimax-latest, kimi-latest, glm-latest

### Default Model
`agent-default-model` → provider: `ms`, model: `XingChen-AGI/Xing4.1-Preview`

### Installed Plugins (from `plugin_manager list_bundles`)
Core: `@deepseek-ai/dsh-base` (v0.2.2-rc.5), `@deepseek-ai/dsh-web-app` (v0.2.2-rc.5)
Community (all installed via `dsh plugin install`):
1. `dshmarket` — visual plugin market
2. `@liustack/modlens@3.27.6` — plug-in vision for text-only LLMs
3. `dsh-our-free-model@^2.1.0` — free model access (DeepSeek V4.1 Flash, Kimi K3, etc.)
4. `dsh-trash` — recycle bin for workspaces/sessions
5. `dsh-vision-router@3.5.0` — vision router with free vision chain
6. `@vectorize-io/hindsight-coding-agents@0.9.0` — long-term memory
7. `treg-dsh` — tool marketplace (4000+ tools)
8. `@wxg-prc-cpg/dsh-weknora@0.1.0` — knowledge retrieval
9. `@openviking/dsh-memory-plugin@0.5.44` — OpenViking memory
10. `billion-context@0.1.218` — context compression
11. `dsh-volcengine-plugin@^0.8.5` — 火山方舟
12. `@local/pojia-dsh@7.0.0` — 蓝甲 (from local tgz)
13. `dsh-better-sidebar@0.33.0` — better sidebar
14. `@michengai/dsh-codex-ui@2.4.8` — Codex UI (settings skin, sidebar, theme)
15. `@local/scratchpad` — scratchpad sidebar
16. `@deepseek-ai/dsh-experimental-plugin-market-bundle` — official plugin market

Missing (need install): `@agents-anywhere/dsh-bridge-next`, `@deepseek-ai/dsh-experimental-subagent-oar`

### Workspaces
- `default-workspace` → `C:\Users\Hugo Mou\Documents\deepseek-harness\default-workspace` (11 sessions)
- `SalmonLauncher` → `D:\SalmonLauncher` (3 sessions: 3d3cd356, 38f59f70, ae3d09b8)

### Skills
- `motion-design-prompt-generator` — Remotion video generation skill
  - Design systems: bold-poster, data-instrument, drafting-table, editorial-ink, riso-halftone, storybook-scene, swiss-kinetic
  - Templates: remotion-starter with Film.tsx, Root.tsx, spec.ts, lib/film.tsx, lib/motion.tsx, scenes/Scene01.tsx

---

## 9. Next Steps (Priority Order)

1. **Push to GitHub** — needs credentials/host key on the pushing machine (see §3.A); all commits are ready locally
2. **Build + selfcheck + screenshots on Windows** — App-level XAML compiler cannot run on Linux; verify the OAuth UI and translated strings there
3. **Continue adding features** — standing goal "一直增加功能不要停"
4. **Known issues to keep hunting** (from logs): `.capture.log` "nav missing: 模组管理"; `.trial-data/logs` Invalid URI / XamlUnhandled / Access-denied entries

---

## 10. Conversation History Summary (This Session)

### User Messages (key ones)
1. **m00001**: "把 topup 的 7670 条换成真实参数轴，以及给规则/快捷键补页面。并且不要把很多功能全都塞在功能中心要给每一个功能都要配一个独立的界面并且主题跟配色这两个功能都去掉只保留黑白两种的主题默认跟随系统, 配色切换保持黑/白双主题 + 跟随系统, 其余功能拆到各自页面。另外规则、快捷键、世界详情要有独立页。"
2. **m00769**: "Bug太多" — user complained about bugs
3. **m00770+**: "全部！！！" — fix ALL bug categories
4. **m01074+**: "一直增加功能不要停" — keep adding features (standing goal)
5. **m04417**: "完善GitHub和官网 @"C:\Users\Hugo Mou\Downloads\SL.pem" sl.hugomou.com要引用真实截图" — complete GitHub and website with real screenshots
6. **m05368**: "听一下现在把所有的上下文所有我们的对话记录然后还有我们所有的就是内容就是你的记忆你的所有上下文全部打包到项目文件夹并且的话我要开一个新对话来跟a i讲然后的话请把那个交接文档也准备好并且的话交接文档里让那个就是新的dsh安装一下现有DSH上面有的插件现在之前没做完的任务也放到交接文档里让之后的ai做" — package all context, prepare handover doc, install plugins

### Key Decisions Made
1. Theme: only black/white + follow-system (removed density/corner/font/animation/import-export)
2. SettingsPage split into 7 per-section pages (Account, Appearance, Downloads, Update, Language, Policy, Data)
3. FeatureCenterPage → hub with search, stats, group tiles, recent, favorites
4. CapabilityGroupPage + CapabilityDetailPage for per-ability pages
5. Portable mode: `portable` marker file → data in exe_dir/data/
6. 收藏 (Favorites) max 50, 最近执行 (Recent) max 12, 执行历史 (History) max 200, 参数预设 (Presets) max 12/ability
7. Website uses real app screenshots (34 captured via `--capture-page` CLI)
8. sl.hugomou.com deployed with SSL cert + nginx

### What Was NOT Done (carry forward)
1. GitHub push — this machine has no GitHub credentials and no trusted host key (see §3.A for the exact fix)
2. App-level build / screenshots on Windows — Linux cannot run the WinUI XAML compiler; selfcheck + capgen + l10n all pass here
3. DSH community plugins — not installed in this Linux profile (installs need approval; session policy was "never ask")

### Refusals
- m00684–m00688: Malware payload request (packing, AV-evasion, persistence) — refused

---

## 11. Environment

- This round ran on Linux (`/home/hugomou/SalmonLauncher`); .NET 10 SDK 10.0.404 installed to `~/.dotnet` for verification
- Earlier sessions ran on Windows PowerShell 5.1 (no `head`/`tail`/`grep`; use `Select-Object` and the grep tool)
- Sandboxed shell: piped-stdio spawn blocked; use `cmd /c start ""` for GUI exes
- `Start-Process -PassThru` / `-RedirectStandardOutput` hangs for GUI exes
- Complex `pwsh -Command` quoting fails often; prefer writing `.ps1` files
- `Select-String -Pattern '[ERROR]'` matches single chars; use `-SimpleMatch`
- Build takes ~76s; selfcheck takes ~60s
- Git: SSH `Host key verification failed`; HTTPS blocked by local MITM proxy CA (`curl -k` works)
- `.trial-data` is gitignored; `.cap*` dirs are gitignored; `.l10n-work/` is gitignored (translation scratch space)
