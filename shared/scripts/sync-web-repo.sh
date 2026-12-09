#!/usr/bin/env bash
# 把仓库里的 web/ 同步到独立的官网仓库（或服务器目录）。
#
# 背景：官网是纯静态站点，HTML/CSS/JS 都在本仓库的 web/ 下；线上站点由服务器托管，
# releases.json 与 downloads/ 由服务器生成。运营侧常常希望把官网前端放到一个
# 单独的仓库里编辑，本脚本负责把 web/ 的内容同步过去（并可选地提交/推送）。
#
# 用法：
#   scripts/sync-web-repo.sh --target ../salmonlauncher-web --dry-run
#   scripts/sync-web-repo.sh --target ../salmonlauncher-web --commit "chore: sync site"
#   scripts/sync-web-repo.sh --target root@server:/www/wwwroot/sl.hugomou.com
#
# 可用环境变量：
#   PUSH_REMOTE   若目标目录是 git 仓库且设置了该变量，同步后自动 push

set -euo pipefail

usage() {
  cat <<'EOF'
用法: scripts/sync-web-repo.sh --target <目标> [--dry-run] [--commit <消息>]

  --target <目标>     目标目录（本地路径）或 user@host:/path（走 ssh 的 rsync）
  --dry-run           只预览差异，不真正写入
  --commit <消息>     同步后若目标目录是 git 仓库，则提交（配合 PUSH_REMOTE 可再 push）
  -h, --help          显示本帮助
EOF
}

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
WEB_DIR="$ROOT/web"

TARGET=""
DRY_RUN=0
COMMIT=0
MESSAGE=""

while [[ $# -gt 0 ]]; do
  case "$1" in
    --target) TARGET="${2:-}"; shift 2 ;;
    --dry-run) DRY_RUN=1; shift ;;
    --commit) COMMIT=1; MESSAGE="${2:-}"; shift 2 || shift ;;
    -h|--help) usage; exit 0 ;;
    *) echo "未知参数: $1" >&2; usage; exit 2 ;;
  esac
done

if [[ -z "$TARGET" ]]; then
  echo "错误: 缺少 --target。" >&2
  usage
  exit 2
fi

if [[ ! -d "$WEB_DIR" ]]; then
  echo "错误: 找不到 web/ 目录（$WEB_DIR）。" >&2
  exit 1
fi

if ! command -v rsync >/dev/null 2>&1; then
  echo "错误: 需要 rsync 才能同步。" >&2
  exit 1
fi

# 服务器生成的目录与文件不参与同步：downloads/ 是安装包镜像，releases.json 真源在服务器。
EXCLUDES=(
  --exclude 'downloads/'
  --exclude 'assets/data/releases.json'
)

if (( DRY_RUN )); then
  echo "== 预览同步: web/ -> $TARGET"
  rsync -avn --delete "${EXCLUDES[@]}" "$WEB_DIR/" "$TARGET/"
  exit 0
fi

if [[ "$TARGET" != *:* ]]; then
  mkdir -p "$TARGET"
fi

echo "== 同步: web/ -> $TARGET"
rsync -av --delete "${EXCLUDES[@]}" "$WEB_DIR/" "$TARGET/"

if (( COMMIT )) && [[ -d "$TARGET/.git" ]]; then
  git -C "$TARGET" add -A
  if git -C "$TARGET" diff --cached --quiet; then
    echo "== 官网仓库无变化，跳过提交。"
  else
    git -C "$TARGET" commit -m "${MESSAGE:-chore: sync website from SalmonLauncher}"
    echo "== 已提交官网仓库。"
    if [[ -n "${PUSH_REMOTE:-}" ]]; then
      branch="$(git -C "$TARGET" rev-parse --abbrev-ref HEAD)"
      git -C "$TARGET" push "$PUSH_REMOTE" "$branch"
      echo "== 已推送 $PUSH_REMOTE/$branch。"
    fi
  fi
elif (( COMMIT )); then
  echo "提示: 目标目录不是 git 仓库，已跳过提交步骤。" >&2
fi

echo "== 完成。"
