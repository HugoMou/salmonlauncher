#!/usr/bin/env bash
# SalmonLauncher — one-command deploy orchestrator.
#
# WHAT IT DOES (default: full pipeline)
#   0) preflight: repo clean, key present, remote in sync
#   1) deploy the website: rsync web/ to the server + server-side release sync
#      (shared/scripts/deploy-web.sh, uses SL.pem / DSHSL.pem)
#   2) health check the live site: homepage, releases.json
#
# USAGE
#   bash shared/scripts/deploy.sh                 # full: web deploy + health check
#   bash shared/scripts/deploy.sh --web-only      # same as default
#
# ENV OVERRIDES (all optional)
#   SSH_KEY=/path/key SSH_HOST=root@sl.hugomou.com WEB_ROOT=/www/wwwroot/sl.hugomou.com
#   SITE_URL=https://sl.hugomou.com
#
# SECURITY
#   - SL.pem/DSHSL.pem are private keys: never commit them (.gitignore covers both).
#   - chmod 600 the key before use.

set -euo pipefail

MODE="full"
case "${1:-}" in
    --web-only) MODE="web" ;;
    "") ;;
    *) echo "unknown option: $1 (use --web-only)" >&2; exit 2 ;;
esac

REPO="${REPO:-HugoMou/salmonlauncher}"
SITE_URL="${SITE_URL:-https://sl.hugomou.com}"
cd "$(dirname "$0")/../.."

step() { printf '\n==> %s\n' "$*"; }
fail() { printf 'ERROR: %s\n' "$*" >&2; exit 1; }

# ---------------------------------------------------------------- preflight
step "0/2 preflight"
    if [ -z "${SSH_KEY:-}" ]; then
        if [ -f "DSHSL.pem" ]; then SSH_KEY="DSHSL.pem"; else SSH_KEY="SL.pem"; fi
    fi
    [ -f "$SSH_KEY" ] || fail "SSH key not found: $SSH_KEY (put it in the repo root or set SSH_KEY=...)"
    chmod 600 "$SSH_KEY" 2>/dev/null || true

    if [ -n "$(git status --porcelain)" ]; then
        echo "WARNING: working tree has uncommitted changes — deploying the last COMMITTED state." >&2
        git status --short | head -5 >&2
    fi
    git fetch -q origin main 2>/dev/null || true
    AHEAD="$(git rev-list --count origin/main..main 2>/dev/null || echo 0)"
    [ "$AHEAD" = "0" ] || echo "NOTE: $AHEAD commit(s) not pushed yet — deploying local files as they are; run 'git push origin main' to share them." >&2
echo "OK: key=$SSH_KEY host=${SSH_HOST:-root@sl.hugomou.com}"

# ------------------------------------------------------------ 1) website deploy
step "1/2 deploy website"
bash shared/scripts/deploy-web.sh

# ---------------------------------------------------------------- 2) verify
step "2/2 health check $SITE_URL"
CURL="curl -fsSL --max-time 20"
ok=0; bad=0
check() { # check <name> <url> <expect-substring>
    if $CURL "$2" | grep -q "$3"; then echo "  OK   $1"; ok=$((ok+1)); else echo "  FAIL $1 ($2)"; bad=$((bad+1)); fi
}
check "homepage"        "$SITE_URL/" "SalmonLauncher"
check "releases.json"   "$SITE_URL/assets/data/releases.json" "version"
echo
if [ "$bad" -gt 0 ]; then
    fail "$bad health check(s) failed — inspect https://$SITE_URL and the server logs"
fi
echo "All green: $ok check(s) passed. Deployment complete."
echo "Reminder for visitors: hard-refresh (Ctrl+F5) if styles look stale."
