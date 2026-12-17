# Production deploy

Production runs on one host behind its nginx. The host **pulls** signed images; nothing on GitHub reaches into it, and no GitHub Actions runner runs there. This repository is public, and a public repository's workflows run code from fork pull requests, so a self-hosted runner here would hand that code a production shell. CI fails if a workflow targets one.

## How a merge reaches production

1. **`publish.yml` → build** (GitHub-hosted, push to `master` only). Builds the image without a cache, pushes `ghcr.io/sirmaelstrom/family-coordination-app:sha-<commit>`, and signs the digest with cosign keyless. The signing certificate names this workflow, `refs/heads/master`, the `push` event and the commit, and the signature is logged in Rekor.
2. **`publish.yml` → promote** (environment `production`). Runs `deploy/host/fca-apply --verify` (the same check the host runs), moves the `prod` tag to the digest without changing its bytes (`deploy/retag.sh`), then reads `prod` back anonymously the way the host does.
3. **Host → `fca-deploy.timer`** (every two minutes). `fca-poll` runs as the unprivileged `fca-deploy` user (no docker group, no secrets). It reads the digest `prod` names and, when it differs from the deployed one, passes it to `fca-apply` through one sudoers line.
4. **Host → `fca-apply`** (root). It pulls the digest. It then has cosign check that the signature's certificate names `publish.yml` on `master` for the commit in the image's `FCA_BUILD_SHA`, and that this commit is on `master`. Next it checks out that commit's compose files in `/opt/fca/src`, guards and dumps the database, and runs `docker compose up -d` with `FCA_IMAGE=<repo>@<digest>`. It then waits until `/health/version` reports the commit. If the commit never answers, it puts the previous image back, adds the digest to the failed list and exits 4.
5. **`publish.yml` → confirm** waits for the public site's `/health/version` to report the commit, then **notify** posts the result to Discord.

A pull request cannot push packages or obtain the signing identity, so no PR build can satisfy step 4.

## Files on the host

| Path | Owner, mode | What |
|---|---|---|
| `/usr/local/lib/fca-deploy/fca-poll`, `fca-apply` | root 0755 | from `deploy/host/` |
| `/etc/fca-deploy/deploy.conf` | root 0644 | from `deploy/host/deploy.conf`; no secrets |
| `/etc/fca-deploy/pin` | root 0644, normally absent | one digest; overrides the tag |
| `/etc/sudoers.d/fca-deploy` | root 0440 | from `deploy/host/sudoers.fca-deploy` |
| `/etc/systemd/system/fca-deploy.{service,timer}` | root 0644 | from `deploy/host/` |
| `/etc/fca/app.env` | root 0600 | rendered secrets (below) |
| `/etc/fca/postgres_password` | root 0600 plus ACL `user:1654:r` | rendered secret; the app (uid 1654) reads it through its bind mount |
| `APP_DATAPROTECTION_PATH`, `APP_UPLOADS_PATH`, `APP_LOGS_PATH` | existing owners, plus ACL `user:1654:rwX` and the same default ACL | the app's keyring, uploads and logs (below) |
| `/opt/fca/src` | root | clone of this repository; fca-apply checks out the deployed commit |
| `/var/lib/fca-deploy/` | root 0755 | `current`, `current_sha`, `previous_ref`, `previous_sha`, `failed` |
| `/var/backups/fca/` | root 0700 | pre-deploy dumps, 14 days |
| `/usr/local/bin/cosign` | root 0755 | pinned release, checksum-verified |

## Operating it

- **Status:** `sudo /usr/local/lib/fca-deploy/fca-apply --status`; `journalctl -u fca-deploy.service -n 50`; `sudo /usr/local/lib/fca-deploy/fca-apply --check`.
- **Roll back to an earlier build:** Actions → Publish and Deploy → Run workflow on `master` with `rollback_digest` = an earlier digest (from `--status`, a run summary, or the package page). The promote job verifies it, and the host deploys it within two minutes.
- **Pin without GitHub:** `echo sha256:<digest> | sudo tee /etc/fca-deploy/pin`. The pin is still signature-checked. Remove it to follow `prod` again.
- **Retry a digest on the failed list:** `sudo /usr/local/lib/fca-deploy/fca-apply --force sha256:<digest>`.
- **Rotate a secret:** update it in Bitwarden, then in `~/familyapp`: `./deploy.sh --secrets-only`, `sudo install -m 0600 -o root -g root .env /etc/fca/app.env`, `sudo install -m 0600 -o root -g root secrets/postgres_password /etc/fca/postgres_password`, `sudo setfacl -m u:1654:r /etc/fca/postgres_password` (install replaces the file and its ACL; without this line the app cannot read the password and the deploy rolls back), then `sudo /usr/local/lib/fca-deploy/fca-apply --force "$(sudo cat /var/lib/fca-deploy/current)"`.
- **Break-glass (GitHub or GHCR down):** `sudo systemctl stop fca-deploy.timer`, then `FCA_LEGACY_DEPLOY=1 ./deploy.sh --build` in `~/familyapp`. Start the timer again once a new `prod` digest exists. `deploy.sh` refuses to deploy without that variable while the pull deploy is installed, because it would bring back a stale local `familyapp:latest`.

## The app runs as uid 1654

The image runs as the .NET base image's `app` user (uid/gid 1654), not root. Ownership inside the image does
not reach bind mounts, so the host grants uid 1654 access with ACLs and leaves owners and modes as they are.
The app needs to read the postgres secret file, and to read and write its keyring, uploads and logs
directories. The directory containing the secret does not matter: the daemon resolves bind-mount sources as
root.

Before the first non-root image runs (as root):

```sh
v() { sed -n "s/^$1=//p" /etc/fca/app.env | tail -n1 | tr -d '"'; }   # reads one path, not the secrets
APP_DATAPROTECTION_PATH=$(v APP_DATAPROTECTION_PATH) APP_UPLOADS_PATH=$(v APP_UPLOADS_PATH) APP_LOGS_PATH=$(v APP_LOGS_PATH)
B=/root/fca-nonroot-backup-$(date +%Y%m%d)
D="$APP_DATAPROTECTION_PATH $APP_UPLOADS_PATH $APP_LOGS_PATH"
install -d -m 0700 "$B"
tar -C "$(dirname "$APP_DATAPROTECTION_PATH")" -czf "$B/keyring.tgz" "$(basename "$APP_DATAPROTECTION_PATH")"
sha256sum "$APP_DATAPROTECTION_PATH"/*.xml > "$B/keyring.sha256"
getfacl -R -p $D /etc/fca/postgres_password > "$B/acl-before.txt"
setfacl -R -m u:1654:rwX $D && setfacl -R -d -m u:1654:rwX $D
setfacl -m u:1654:r /etc/fca/postgres_password
```

Never fix a keyring permission problem by deleting or regenerating keys: every session, antiforgery token
and protected value depends on them. To undo the grants: `cd / && setfacl --restore="$B/acl-before.txt"`, after
the app is back on a root image (`rollback_digest`). If the keyring is ever damaged, restore `keyring.tgz`.

## Install (root on the production host)

```sh
COSIGN_VERSION=v3.1.6
COSIGN_SHA256=318a99ade4156a0c4113aa983b46c0a0830fa7896a096c63121ee47b610a94c6   # cosign-linux-amd64, from that release's cosign_checksums.txt
curl -fsSLo /tmp/cosign "https://github.com/sigstore/cosign/releases/download/$COSIGN_VERSION/cosign-linux-amd64"
echo "$COSIGN_SHA256  /tmp/cosign" | sha256sum -c - && sudo install -m 0755 -o root -g root /tmp/cosign /usr/local/bin/cosign && rm /tmp/cosign

sudo useradd --system --no-create-home --home-dir /nonexistent --shell /usr/sbin/nologin fca-deploy
sudo git clone --quiet https://github.com/sirmaelstrom/family-coordination-app.git /opt/fca/src
S=/opt/fca/src/deploy/host
sudo install -d -m 0755 /usr/local/lib/fca-deploy /etc/fca-deploy /var/lib/fca-deploy
sudo install -m 0755 -o root -g root $S/fca-poll $S/fca-apply /usr/local/lib/fca-deploy/
sudo install -m 0644 -o root -g root $S/deploy.conf /etc/fca-deploy/deploy.conf
sudo install -m 0644 -o root -g root $S/fca-deploy.service $S/fca-deploy.timer /etc/systemd/system/
sudo install -m 0440 -o root -g root $S/sudoers.fca-deploy /tmp/fca-deploy.sudoers
sudo visudo -cf /tmp/fca-deploy.sudoers && sudo mv /tmp/fca-deploy.sudoers /etc/sudoers.d/fca-deploy

sudo install -d -m 0700 /etc/fca
sudo install -m 0600 -o root -g root ~/familyapp/.env /etc/fca/app.env
sudo install -m 0600 -o root -g root ~/familyapp/secrets/postgres_password /etc/fca/postgres_password
sudo setfacl -m u:1654:r /etc/fca/postgres_password

sudo /usr/local/lib/fca-deploy/fca-apply --check
sudo systemctl daemon-reload && sudo systemctl enable --now fca-deploy.timer
```

The GHCR package must be readable anonymously: package settings → Danger Zone → Change visibility → Public. The repository is public already, so the image reveals nothing new. promote's readback step fails with that instruction if it is not.

To update the host scripts after a merge that changes `deploy/host/`, rerun the `install` lines for the changed files from `/opt/fca/src`, which `fca-apply` has already moved to the deployed commit.
