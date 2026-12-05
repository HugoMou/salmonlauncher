# SalmonLauncher — Handover Document

> Written 2026-12-05 by the lead agent for the next DSH session.
> This document carries the full state of the project: what was done, what's in flight, what's blocked, and what to do next.

---

## 1. Project Identity

- **Name**: SalmonLauncher (SL)
- **Repo**: `D:\SalmonLauncher` (GitHub: `https://github.com/HugoMou/salmonlauncher`)
- **Tech**: WinUI 3 / Windows App SDK 1.8, .NET 10, C#, x64
- **Architecture**: Three-layer: `SL.App` (presentation) → `SL.Core` (business) → `SL.Data` (data)
- **Version**: 2.0.17 (current HEAD: `de18a03` feat: portable mode support)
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

---

## 3. In-Flight / Unfinished Work

### A. GitHub Push (BLOCKED — needs user action)
- **Repo**: `https://github.com/HugoMou/salmonlauncher.git` (remote: `origin`, HTTPS)
- **Local commits ahead of origin/main**: `903f45a` → `678afad` → `bd91147` → `353259a` → `baac009` → `f66afbf` → `b0fa340` → `f5e2a3c` → `690f9a6` → `1765ab6` → `065a054` → `8eaf9f1` → `a74ce44` (merge) → `de18a03` (portable) → `d779f89` (handover) → `1f21105` (handover update)
- **Push attempts**: `git push origin main` fails with `HTTP 408` (GitHub service issue, not local). Multiple retries over hours all failed the same way.
- **SSH attempt**: `ssh-keygen -R github.com` removed old host key (GitHub rotated ED25519 key), but `ssh -T git@github.com` hangs/times out — SSH connectivity not yet verified.
- **What to do next**:
  1. Test `ssh -T git@github.com` — if it works, switch remote to SSH: `git remote set-url origin git@github.com:HugoMou/salmonlauncher.git`
  2. If SSH also fails, try HTTPS push again later (HTTP 408 is transient GitHub service issue)
  3. If both fail, user may need to push from a different network or use GitHub web UI to create the repo and push via alternative method
- **GitHub token/SSH key**: User has `SL.pem` file (self-signed cert for installer, NOT a GitHub key). GitHub SSH key is at default `~/.ssh/id_ed25519` (if it exists).

### B. Core Ability Name/Description Localization (NOT STARTED)
- All 464 `CapabilityDescriptor.Name` and `.Description` are Chinese-only
- EN/JA UI shows Chinese ability names in group pages, detail pages, search results
- Plan: add `--names` mode to `tools/sl-capgen` to generate EN/JA name/description tables, then load them at runtime
- This is the biggest remaining localization gap

### C. XAML Static Chinese Strings (PARTIALLY DONE)
- 673 Chinese strings found in XAML files; 579 unique
- ~100 translated so far (new pages' literals)
- Remaining ~479 strings in existing pages (OnboardingView, AboutPage, TermsPage, InstanceConfigPage, etc.) still Chinese-only
- These strings are NOT translated by `Loc.ApplyTo()` because they're static XAML literals, not `{x:Bind}` or `Loc.T()` calls

### D. Third-Party Auth Login (NOT STARTED)
- User requested third-party auth login support
- Current auth: Microsoft premium (built-in browser / device code / system browser) + offline accounts
- Need to add: Google, GitHub, or other OAuth providers
- `src/SL.Core/Account/MsAuth.cs` is the auth core; new providers would extend this

### E. Website JS Repo Sync (NOT STARTED)
- User mentioned syncing the website's JS repo
- Website is at `web/` in the repo; deployed to sl.hugomou.com
- Need to set up a separate JS repo or sync mechanism

---

## 4. Build & Verification State

- **Build**: `dotnet build SalmonLauncher.sln -c Release` → 0 warnings, 0 errors ✅
- **Selfcheck**: `dotnet run --project tools\sl-selfcheck -c Release` → 通过 56 项，失败 0 项 ✅
  - 清单功能点达到 32000（真实参数轴）
  - 清单与注册表完全一致（无截断/无填充）
  - 清单条目演练 33384 条（全量）
- **Screenshots**: 34 pages captured via `--capture-page` CLI, all clean (no ERROR/WARN/Crash in log)

---

## 5. Key File Locations

| File | Purpose |
|------|---------|
| `src/SL.App/Navigation/PageCatalog.cs` | All page routes (fixed + dynamic `fn.*`/`fn.group.*`) |
| `src/SL.App/Navigation/NavService.cs` | Navigation service, LastPageKey persistence |
| `src/SL.App/Capabilities/CapabilityBridge.cs` | Bridge between UI and Core capabilities |
| `src/SL.App/Capabilities/CapabilityGroups.cs` | Group name/glyph/order mapping (25 groups) |
| `src/SL.App/Capabilities/CapabilityHistory.cs` | Execution history (max 200) |
| `src/SL.App/Capabilities/CapabilityPresets.cs` | Parameter presets (max 12/ability) |
| `src/SL.App/Pages/FeatureCenterPage.xaml(.cs)` | Feature hub: search, stats, tiles, recent, favorites |
| `src/SL.App/Pages/CapabilityGroupPage.xaml(.cs)` | Per-group ability list |
| `src/SL.App/Pages/CapabilityDetailPage.xaml(.cs)` | Per-ability parameter form + presets + last-run |
| `src/SL.App/Pages/CapabilityHistoryPage.xaml(.cs)` | Execution history with stats/filter |
| `src/SL.App/Pages/FavoritesPage.xaml(.cs)` | Favorites page |
| `src/SL.App/Pages/RecentPage.xaml(.cs)` | Recent executions page |
| `src/SL.App/Pages/WorldDetailPage.xaml(.cs)` | World detail (region files, level.dat, session lock) |
| `src/SL.App/Pages/RulesPage.xaml(.cs)` | Rule library CRUD, import/export |
| `src/SL.App/Pages/KeysPage.xaml(.cs)` | Key bindings, conflict detection |
| `src/SL.App/Pages/AccountPage.xaml(.cs)` | Account management, Microsoft login |
| `src/SL.App/Pages/AppearancePage.xaml(.cs)` | Theme mode (black/white), Mica, wallpaper |
| `src/SL.App/Themes/ThemeManager.cs` | Theme rendering, accent colors, wallpapers |
| `src/SL.Core/Settings/AppConfig.cs` | All settings fields |
| `src/SL.Core/Settings/SettingsService.cs` | Settings load/save, Map() overloads |
| `src/SL.Data/Settings/AppSettings.cs` | Persisted settings shape |
| `src/SL.Data/AppPaths.cs` | Data root (portable mode + SL_DATA_DIR) |
| `src/SL.Core/Account/MsAuth.cs` | Microsoft auth (device code, browser, refresh) |
| `src/SL.Core/Account/AccountStore.cs` | Multi-account store (premium + offline) |
| `src/SL.App/Localization/LocStrings.En.cs` | English translations (~1105 keys) |
| `src/SL.App/Localization/LocStrings.Ja.cs` | Japanese translations (~1105 keys) |
| `tools/sl-capgen/Program.cs` | Capability manifest generator |
| `tools/sl-selfcheck/Program.cs` | 56-check verification suite |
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

1. **Push to GitHub** — test SSH, push local commits
2. **Core ability name/description localization** — add `--names` mode to capgen, generate EN/JA tables, load at runtime
3. **XAML static Chinese strings** — translate remaining ~479 strings in existing pages
4. **Third-party auth** — add Google/GitHub OAuth to AccountPage
5. **Continue adding features** — standing goal "一直增加功能不要停"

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
1. GitHub push — HTTP 408 (GitHub service issue)
2. Core ability name/description localization — 464 abilities Chinese-only
3. XAML static Chinese strings — ~479 untranslated
4. Third-party auth (Google/GitHub OAuth)
5. Website JS repo sync
6. SSH to GitHub — host key rotated but not yet verified

### Refusals
- m00684–m00688: Malware payload request (packing, AV-evasion, persistence) — refused

---

## 11. Environment

- Windows PowerShell 5.1 (no `head`/`tail`/`grep`; use `Select-Object` and the grep tool)
- Sandboxed shell: piped-stdio spawn blocked; use `cmd /c start ""` for GUI exes
- `Start-Process -PassThru` / `-RedirectStandardOutput` hangs for GUI exes
- Complex `pwsh -Command` quoting fails often; prefer writing `.ps1` files
- `Select-String -Pattern '[ERROR]'` matches single chars; use `-SimpleMatch`
- Build takes ~76s; selfcheck takes ~60s
- Git push: HTTP 408 (GitHub service issue); SSH host key rotated
- `.trial-data` is gitignored; `.cap*` dirs are gitignored
