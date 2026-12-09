#!/usr/bin/env bash
# SalmonLauncher — publish the Android APK: GitHub Release + website mirror data.
#
# WHAT IT DOES
#   1) Downloads the latest successful "salmonlauncher-android" artifact from
#      GitHub Actions (needs `gh` logged in; behind a MITM proxy set
#      https_proxy/HTTP_PROXY env vars before calling).
#   2) Creates (or re-uses) the GitHub Release tagged sl-<version> and uploads
#      SalmonLauncher-android.apk as its asset.
#   3) Writes web/apk/SalmonLauncher-android.apk (site mirror, rsynced to the
#      server by deploy-web.sh) and web/assets/data/android-app.json
#      (fallback version info the app reads when the GitHub API is unreachable).
#
# USAGE
#   bash scripts/publish-android-release.sh [run-id]
#     run-id defaults to the latest successful run of android.yml.

set -euo pipefail

REPO="${REPO:-HugoMou/salmonlauncher}"
ASSET_NAME="SalmonLauncher-android.apk"
WORK="$(mktemp -d)"
trap 'rm -rf "$WORK"' EXIT

cd "$(dirname "$0")/.."

RUN_ID="${1:-}"
if [ -z "$RUN_ID" ]; then
    RUN_ID="$(gh run list --repo "$REPO" --workflow android.yml --status success --limit 1 --json databaseId --jq '.[0].databaseId')"
fi
echo "==> 1/3 downloading artifact from run $RUN_ID"
gh run download "$RUN_ID" --repo "$REPO" --name salmonlauncher-android --dir "$WORK/art"
APK="$(find "$WORK/art" -name '*.apk' | head -1)"
[ -n "$APK" ] || { echo "ERROR: no APK in artifact" >&2; exit 1; }
mv "$APK" "$WORK/$ASSET_NAME"
APK="$WORK/$ASSET_NAME"

# Version from the APK filename or the csproj.
VERSION="$(sed -n 's/.*-\([0-9][0-9.]*\)\.apk/\1/p' <<<"$ASSET_NAME")"
if [ -z "$VERSION" ]; then
    VERSION="$(sed -n 's/.*<ApplicationDisplayVersion>\(.*\)<\/ApplicationDisplayVersion>.*/\1/p' src/android/SL.Android/SL.Android.csproj | head -1)"
fi
[ -n "$VERSION" ] || { echo "ERROR: cannot determine version" >&2; exit 1; }
TAG="sl-$VERSION"
SIZE="$(stat -c '%s' "$APK")"
SHA256="$(sha256sum "$APK" | cut -d' ' -f1)"
echo "    version=$VERSION tag=$TAG size=$SIZE sha256=$SHA256"

echo "==> 2/3 uploading to GitHub Release $TAG"
if gh release view "$TAG" --repo "$REPO" >/dev/null 2>&1; then
    gh release upload "$TAG" "$APK" --repo "$REPO" --clobber
else
    gh release create "$TAG" "$APK" --repo "$REPO" \
        --title "SalmonLauncher Android $VERSION" \
        --notes "Android 预览构建。应用内「更新」页可一键检查并安装此版本。SHA-256: $SHA256"
fi

echo "==> 3/3 writing website mirror data"
mkdir -p web/apk
cp "$APK" "web/apk/$ASSET_NAME"
BROWSER_URL="https://github.com/$REPO/releases/download/$TAG/$ASSET_NAME"
python3 - "$VERSION" "$TAG" "$BROWSER_URL" "$SHA256" "$SIZE" > web/assets/data/android-app.json <<'EOF'
import json, sys
version, tag, apk, sha256, size = sys.argv[1], sys.argv[2], sys.argv[3], sys.argv[4], int(sys.argv[5])
json.dump({
    "version": version,
    "tag": tag,
    "apk": apk,
    "sha256": sha256,
    "size": size,
}, open("web/assets/data/android-app.json", "w"), ensure_ascii=False, indent=2)
EOF
cat web/assets/data/android-app.json
echo
echo "Done. Commit web/assets/data/android-app.json, then re-run scripts/deploy-web.sh"
echo "to push the APK mirror (web/apk/) and version info to the website."
