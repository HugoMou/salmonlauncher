#!/usr/bin/env bash
# SalmonLauncher — one-shot website deploy using the server key (SL.pem).
#
# WHY THIS SCRIPT EXISTS
#   The dev machine's agent sandbox is not allowed to touch SL.pem (a private
#   key), so deployment has to be executed by the user. Everything is prepared
#   here: run this script from the repository root and it will
#     1) rsync the committed site files to the web root,
#     2) trigger the server-side release sync,
#     3) verify the live releases.json.
#
# USAGE
#   bash scripts/deploy-web.sh                     # defaults below
#   SSH_KEY=/path/key SSH_HOST=root@sl.hugomou.com bash scripts/deploy-web.sh
#
# SECURITY
#   - SL.pem must never be committed (already covered by .gitignore).
#   - chmod 600 the key before use.

set -euo pipefail

# Default key: SL.pem; fall back to DSHSL.pem (server key) when present.
if [ -z "${SSH_KEY:-}" ]; then
    if [ -f "DSHSL.pem" ]; then SSH_KEY="DSHSL.pem"; else SSH_KEY="SL.pem"; fi
fi
SSH_HOST="${SSH_HOST:-root@sl.hugomou.com}"
WEB_ROOT="${WEB_ROOT:-/www/wwwroot/sl.hugomou.com}"

cd "$(dirname "$0")/../.."

if [ ! -f "$SSH_KEY" ]; then
    echo "ERROR: SSH key not found: $SSH_KEY" >&2
    exit 1
fi
chmod 600 "$SSH_KEY" 2>/dev/null || true

SSH="ssh -i $SSH_KEY -o IdentitiesOnly=yes"

echo "==> 1/3 rsync site files to $SSH_HOST:$WEB_ROOT"
rsync -av --delete \
    -e "$SSH" \
    --exclude 'downloads/' \
    --exclude 'assets/data/releases.json' \
    web/ "$SSH_HOST:$WEB_ROOT/"

echo "==> 2/3 server-side release sync"
$SSH "$SSH_HOST" "WEB_ROOT=$WEB_ROOT /root/sl-sync/sync-web-releases.sh"

echo "==> 3/3 verify"
$SSH "$SSH_HOST" "head -c 200 $WEB_ROOT/assets/data/releases.json"
echo
echo "Done. Open https://sl.hugomou.com/ (hard-refresh, Ctrl+F5) and confirm the hero screenshot and version."
