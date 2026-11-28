# api-push4.ps1 — 用 GitHub REST API 把本地 HEAD 与远端 head 的差异推送上去
# 修复点：
#   1) 通过 trees?recursive=1 拉远端全量 path→sha，逐文件比对，只上传真正变化的 blob
#   2) tree 只用 base_tree + 变更条目，不再发送 sha=null 的删除条目（此前 422 的根因）
#   3) 排除构建产物、版本备份、依赖目录，避免把几 GB 文件塞进仓库
param(
  [string]$Repo = 'HugoMou/salmonlauncher',
  [string]$Branch = 'main',
  [string]$Message = 'chore: 同步本地改动'
)
$ErrorActionPreference = 'Stop'
$root = 'D:\SalmonLauncher'

$excluded = @(
  'promo/versions/', 'promo/node_modules/', 'promo/out/', 'promo/.tmp/', 'promo/test-shots/',
  'dist/', 'artifacts/', '.vs/', '.promo-profile-backup/',
  '/bin/', '/obj/'
)
function Test-Excluded([string]$path) {
  foreach ($prefix in $excluded) {
    if ($path.StartsWith($prefix, [StringComparison]::OrdinalIgnoreCase)) { return $true }
    if ($prefix.StartsWith('/') -and $path.Contains($prefix, [StringComparison]::OrdinalIgnoreCase)) { return $true }
  }
  return $false
}

$remoteHead = (gh api "repos/$Repo/git/ref/heads/$Branch" --jq '.object.sha')
$remoteTree = (gh api "repos/$Repo/git/commits/$remoteHead" --jq '.tree.sha')
"remote head = $remoteHead"
"remote tree = $remoteTree"

# ---- 远端 path -> sha ----
$remoteMap = @{}
$treeJson = gh api "repos/$Repo/git/trees/$remoteTree`?recursive=1"
$treeObj = $treeJson | ConvertFrom-Json
if ($treeObj.truncated) { "WARN: remote tree truncated, 远端比对可能不完整" }
foreach ($item in $treeObj.tree) {
  if ($item.type -eq 'blob') { $remoteMap[$item.path] = $item.sha }
}
"remote blobs = $($remoteMap.Count)"

# ---- 本地 HEAD 文件清单（path -> blob sha）----
$ls = git -C $root ls-tree -r HEAD --format='%(objectname) %(path)'
$uploaded = 0
$entries = @()

foreach ($line in $ls) {
  if ([string]::IsNullOrWhiteSpace($line)) { continue }
  $sp = $line.IndexOf(' ')
  if ($sp -lt 0) { continue }
  $sha = $line.Substring(0, $sp)
  $path = $line.Substring($sp + 1)

  if (Test-Excluded $path) { continue }
  if ($remoteMap.ContainsKey($path) -and $remoteMap[$path] -eq $sha) { continue }

  # 该 blob 需要存在于远端：用同样的 git sha 创建（GitHub 会去重）
  $full = Join-Path $root $path
  if (-not (Test-Path $full)) { continue }

  $b64 = [Convert]::ToBase64String([System.IO.File]::ReadAllBytes($full))
  $payload = @{ content = $b64; encoding = 'base64' } | ConvertTo-Json -Compress
  $tmp = Join-Path $env:TEMP ("blob-" + [guid]::NewGuid().ToString('N') + '.json')
  Set-Content -Path $tmp -Value $payload -Encoding utf8 -NoNewline
  $blob = gh api "repos/$Repo/git/blobs" --input $tmp | ConvertFrom-Json
  Remove-Item $tmp -Force

  if (-not $blob.sha) { throw "blob 创建失败: $path" }
  $entries += @{ path = $path; mode = '100644'; type = 'blob'; sha = $blob.sha }
  $uploaded++
  "blob $path"
}

"changed files = $uploaded"
if ($uploaded -eq 0) { "nothing to push"; exit 0 }

# ---- 分片创建 tree（每次最多 100 条，累积 children）----
$baseTree = $remoteTree
$chunkSize = 100
for ($i = 0; $i -lt $entries.Count; $i += $chunkSize) {
  $chunk = $entries[$i..([Math]::Min($i + $chunkSize - 1, $entries.Count - 1))]
  $body = @{ base_tree = $baseTree; tree = $chunk } | ConvertTo-Json -Depth 6 -Compress
  $tmp = Join-Path $env:TEMP ("tree-" + [guid]::NewGuid().ToString('N') + '.json')
  Set-Content -Path $tmp -Value $body -Encoding utf8 -NoNewline
  $newTree = (gh api "repos/$Repo/git/trees" --input $tmp | ConvertFrom-Json)
  Remove-Item $tmp -Force
  if (-not $newTree.sha) { throw "tree 创建失败(分片 $i)" }
  $baseTree = $newTree.sha
  "tree chunk -> $baseTree"
}

# ---- 提交并移动 ref ----
$commitBody = @{ message = $Message; tree = $baseTree; parents = @($remoteHead) } | ConvertTo-Json -Depth 4 -Compress
$tmp = Join-Path $env:TEMP ("commit-" + [guid]::NewGuid().ToString('N') + '.json')
Set-Content -Path $tmp -Value $commitBody -Encoding utf8 -NoNewline
$newCommit = (gh api "repos/$Repo/git/commits" --input $tmp | ConvertFrom-Json)
Remove-Item $tmp -Force
if (-not $newCommit.sha) { throw "commit 创建失败" }
"new commit = $($newCommit.sha)"

$refBody = @{ sha = $newCommit.sha; force = $false } | ConvertTo-Json -Compress
$tmp = Join-Path $env:TEMP ("ref-" + [guid]::NewGuid().ToString('N') + '.json')
Set-Content -Path $tmp -Value $refBody -Encoding utf8 -NoNewline
gh api -X PATCH "repos/$Repo/git/refs/heads/$Branch" --input $tmp | Out-Null
Remove-Item $tmp -Force
"ref updated to $($newCommit.sha)"