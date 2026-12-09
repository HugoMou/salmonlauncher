# Website deployment

The static site lives in `web/` and is served from `https://sl.hugomou.com`.

Pushing to `main` updates the **source only** — it does not publish anything.
The live site keeps serving whatever was last copied to the server, which is
why the site once stayed on 1.0.3 while the repository was already on 2.0.4.

## What is generated, what is committed

| Path | Owner |
| --- | --- |
| `web/*.html`, `web/assets/{css,js,fonts,img}` | committed in the repo, deploy by hand |
| `web/assets/data/releases.json` | **generated** by `shared/scripts/sync-web-releases.sh` on the server |
| `web/downloads/<tag>/…` | **generated** on the server, git-ignored |

Never hand-edit `releases.json` as the source of truth: the sync script
rewrites it from the GitHub API and recomputes every SHA-256. Editing it in the
repository is only useful as a preview.

## Deploying a new version

1. Create the GitHub release first (for example `v2.0.4`) with
   `SL-Setup-<version>-win64.exe` attached. The site has nothing to link to
   until that exists.
2. Copy the committed site files to the web root, skipping the generated
   folders:

   ```bash
   rsync -av --delete \
     --exclude 'downloads/' \
     --exclude 'assets/data/releases.json' \
     web/ /www/wwwroot/sl.hugomou.com/
   ```

3. Run the release sync so the download page and version history pick up the
   new tag:

   ```bash
   WEB_ROOT=/www/wwwroot/sl.hugomou.com /root/sl-sync/sync-web-releases.sh
   ```

4. Check `https://sl.hugomou.com/assets/data/releases.json` lists the new tag
   as the first entry.

The sync script is also on cron, so step 3 happens within a couple of hours on
its own; running it by hand just makes the release visible immediately.

## Syncing the site to a separate website repository

The site front-end (HTML/CSS/JS) is committed in this repository, but it is often
edited in a dedicated website repository. `shared/scripts/sync-web-repo.sh` mirrors
`web/` into that repository (or straight onto the server) with the same
exclusions as the manual rsync above:

```bash
# preview the diff first
shared/scripts/sync-web-repo.sh --target ../salmonlauncher-web --dry-run

# write it into the website repository and commit
shared/scripts/sync-web-repo.sh --target ../salmonlauncher-web --commit "chore: sync site"

# or push it straight to the web root
shared/scripts/sync-web-repo.sh --target root@server:/www/wwwroot/sl.hugomou.com
```

If the target is a git repository and `PUSH_REMOTE` is set, the script pushes the
current branch after committing:

```bash
PUSH_REMOTE=origin shared/scripts/sync-web-repo.sh --target ../salmonlauncher-web --commit "chore: sync site"
```

`downloads/` and `assets/data/releases.json` are always excluded — they are
generated on the server and must not travel with the front-end.

## Verifying a deploy

```bash
curl -s https://sl.hugomou.com/assets/data/releases.json \
  | python3 -c 'import json,sys; d=json.load(sys.stdin); r=d["releases"][0]; print(r["tag"], r["assets"][0]["name"], r["assets"][0]["sha256"])'
```

Compare that SHA-256 with the one attached to the GitHub release; they must
match, since both come from the same uploaded file.

Also open `https://sl.hugomou.com/` and confirm the version in the hero and the
download page match the newest release — if they do not, step 2 was skipped.

## Dynamic endpoints (subscriptions & contact)

`web/api/` is plain PHP 8 (no framework, no Composer) served by the host nginx.
It backs the two forms on `contact.html` and a release-notify cron hook.

- `POST /api/subscribe.php` `{email, lang}` — adds a subscriber. With working
  outbound mail it sends a double-opt-in confirmation link; without it
  (`smtp_enabled: false`) the address is confirmed directly.
- `GET  /api/confirm.php?t=<token>` — confirms a pending subscriber, sends the
  welcome mail, bounces to `contact.html?ok=subscribe` (or `?ok=badlink`).
- `GET  /api/unsubscribe.php?t=<token>` — marks unsubscribed, bounces to
  `contact.html?ok=unsubscribe`.
- `POST /api/contact.php` `{name, email, message, lang}` — stores the message,
  tries to notify the maintainer by mail (best effort).
- `php api/notify-release.php <tag>` — CLI: mails confirmed subscribers about a
  release. Idempotent per tag; a fully failed run is not marked, so the next
  run retries. `/root/sl-sync/sync-web-releases.sh` calls it after each sync.
- `GET  /api/admin/index.php` — login with `admin_token`, lists subscribers
  and messages, CSV export, mark-read/delete.

State lives **outside** the web root at `/www/sl-private/` (0700 `www:www`):
`config.json` (site base, SMTP user/pass, admin token, `smtp_enabled`),
`data.sqlite` (subscribers, messages), `notify-state.json`, `notify.log`.
`config.sample.json` in the repo is a placeholder only — real secrets never
enter git.

Anti-spam: JSON honeypot field `website`, sliding-window rate limit
(8 requests / hour / IP), message length cap 5000.

**SMTP status**: this host (overseas) cannot reach `smtp.163.com` — port 25 is
blocked by the provider, 465/587 are reset by Coremail anti-spam for
datacenter IPs. `smtp_enabled` is therefore `false`: subscriptions confirm
directly, contact messages are stored (visible in the admin panel), and
release mails stay queued until a working mail path exists. To enable mail:
put reachable SMTP credentials (or an API-based mailer) into
`/www/sl-private/config.json`, set `smtp_enabled: true`, and new subscribers
automatically go through double opt-in again.
