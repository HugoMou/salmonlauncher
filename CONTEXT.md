# SalmonLauncher — Context Summary for New AI Session

## Project
SalmonLauncher (SL) — Minecraft Java launcher, WinUI 3 / .NET 10, at `D:\SalmonLauncher`.
GitHub: `https://github.com/HugoMou/salmonlauncher` (push currently failing with HTTP 408).

## Standing Goals
1. "一直增加功能不要停" — keep adding features, never stop
2. "一直查找bug和不合理的地方要联网参考" — keep hunting bugs, reference external sources
3. User said "Bug太多" then "全部！！！" — fix ALL bug categories

## Current State
- HEAD: `de18a03` (portable mode support)
- Build: 0 warnings, 0 errors ✅
- Selfcheck: 56/56 pass ✅
- 33376 real feature-point rows (was 32000 with 7670 fake)
- 464 abilities across 47 executors
- 34 app screenshots captured and deployed to website
- Website live at sl.hugomou.com

## Completed
- UI overhaul: FeatureCenter hub, CapabilityGroupPage, CapabilityDetailPage, 7 split settings pages
- Theme: black/white + follow-system only (removed density/corner/font/animation/import-export)
- WorldDetailPage, RulesPage, KeysPage with real resource keys
- Bug fixes: integer formatting, settings persistence, duplicate reload, tile truncation
- Features: Favorites (50), Recent (12), History (200), Presets (12/ability), Last-run card
- Localization: 116+89+22+5 loc keys added, 3 duplicates removed, ~1105 keys per language
- Theme: 8 accent colors, 6 wallpapers + custom
- Portable mode: `portable` marker file → data in exe_dir/data/
- Website: real screenshots, READMEs updated, sl.hugomou.com deployed

## Unfinished
1. **GitHub push** — HTTP 408, SSH host key rotated but not yet verified
2. **Core ability names/descriptions** — 464 abilities still Chinese-only in EN/JA
3. **XAML static Chinese** — ~479 strings untranslated in existing pages
4. **Third-party auth** — Google/GitHub OAuth not yet added
5. **Website JS repo sync** — not started

## Key APIs
- `CapabilityBridge.Stats()` → (47 executors, 464 abilities, 33376 features)
- `CapabilityBridge.RunAsync(descriptor, args, dryRun)` → CapabilityResult
- `CapabilityBridge.FavoriteAbilities()` / `RecentAbilities()` / `ClearRecent()` / `ClearFavorites()`
- `CapabilityHistory.Load()` / `Append(record)` / `Clear()` — max 200
- `CapabilityPresets.Load(id)` / `Save(id, name, args)` / `Delete(id, name)` — max 12/ability
- `Loc.T(key)` / `Loc.Count(count, unit)` — localization helpers
- `AppServices.Nav.Navigate(key)` — navigation
- `AppServices.Settings.Current` / `.Update(...)` — settings
- `AppServices.Dialogs.ConfirmAsync(...)` / `AlertAsync(...)` / `PromptAsync(...)` — dialogs
- `AppServices.Notify.Publish(kind, message)` — notifications

## Capture Recipe
```
$env:SL_DATA_DIR = "D:\SalmonLauncher\.trial-data"
cmd /c start "" "src\SL.App\bin\x64\Release\net10.0-windows10.0.26100.0\win-x64\SL.exe" --capture ".cap12" --capture-page "tools.features"
# Run TWICE per route (LastPageKey race)
```

## DSH Plugins to Install
See HANDOVER.md §7 for full list. Key ones:
- dshmarket, @liustack/modlens, dsh-our-free-model, dsh-vision-router
- @vectorize-io/hindsight-coding-agents, treg-dsh, @wxg-prc-cpg/dsh-weknora
- @openviking/dsh-memory-plugin, billion-context, dsh-volcengine-plugin
- dsh-better-sidebar, @michengai/dsh-codex-ui, dsh-trash, @local/scratchpad

## DSH Configuration

### Model Providers
- **ms (ModelScope)**: 30 models including DeepSeek-V4-Flash/Pro, Kimi-K3.1-Pro, MiniMax-M3, Qwen3.5/3.8, GLM-5.2, XingChen-AGI/Xing4.1-Preview (default)
- **nvidia**: 20 models including deepseek-v4.1-flash (1M ctx), nemotron-3-ultra-550b, kimi-k2.6, glm-5.3
- **volcengine (火山方舟)**: 22 agent-plan models (doubao-seed, deepseek-v4.1-flash, kimi-k3, glm-5.3, minimax-m3)

### Default Model
`XingChen-AGI/Xing4.1-Preview` via provider `ms`

### Installed Plugins (16)
dshmarket, @liustack/modlens, dsh-our-free-model, dsh-trash, dsh-vision-router, @vectorize-io/hindsight-coding-agents, treg-dsh, @wxg-prc-cpg/dsh-weknora, @openviking/dsh-memory-plugin, billion-context, dsh-volcengine-plugin, @local/pojia-dsh, dsh-better-sidebar, @michengai/dsh-codex-ui, @local/scratchpad, @deepseek-ai/dsh-experimental-plugin-market-bundle

### Workspaces
- default-workspace → C:\Users\Hugo Mou\Documents\deepseek-harness\default-workspace
- SalmonLauncher → D:\SalmonLauncher

## Environment
- Windows PowerShell 5.1 (no head/tail/grep)
- Sandboxed shell: use `cmd /c start ""` for GUI exes
- Build ~76s, selfcheck ~60s
- Git push: HTTP 408 (GitHub service issue)
