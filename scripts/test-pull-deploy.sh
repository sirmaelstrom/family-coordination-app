#!/bin/bash
# test-pull-deploy.sh — runs deploy/host/fca-apply and fca-poll against stub docker, cosign, git, curl and sudo, and
# checks what each scenario changes: the calls made, the state files, the exit status. Also checks deploy.sh's
# refusal once the pull deploy is installed. Needs bash, jq and flock (util-linux); no network, no docker daemon.
# Usage: scripts/test-pull-deploy.sh

set -uo pipefail

HERE="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
ROOT="$HERE/.."
APPLY="$ROOT/deploy/host/fca-apply"
POLL="$ROOT/deploy/host/fca-poll"
WORK="$(mktemp -d)"
trap 'rm -rf "$WORK"' EXIT

REPO_IMG=ghcr.io/sirmaelstrom/family-coordination-app
D1=sha256:$(printf '1%.0s' {1..64})
D2=sha256:$(printf '2%.0s' {1..64})
S1=$(printf 'a%.0s' {1..40})
S0=$(printf 'b%.0s' {1..40})
SIGNER=https://github.com/sirmaelstrom/family-coordination-app/.github/workflows/publish.yml@refs/heads/master

# ── Stubs. Each logs its argv to $CASE/calls and behaves as $CASE/scenario says. ──
STUB="$WORK/stub"
mkdir -p "$STUB"
cat > "$STUB/docker" <<'EOF'
#!/bin/bash
source "$CASE/scenario"
case "$1" in
  compose) echo "docker compose FCA_IMAGE=$FCA_IMAGE POSTGRES_SECRET_FILE=$POSTGRES_SECRET_FILE ${*:2}" >> "$CASE/calls"
           # The image this compose run starts is what the version URL serves from now on.
           if [[ "$FCA_IMAGE" == *"@$NEW_DIGEST" ]]; then
             [[ "${NEW_HEALTHY:-1}" == 1 ]] && echo "${NEW_SHA:-}" > "$CASE/served" || echo broken > "$CASE/served"
           else echo "previous:$FCA_IMAGE" > "$CASE/served"; fi
           exit 0 ;;
esac
echo "docker $*" >> "$CASE/calls"
case "$1 ${2:-}" in
  "pull "*) exit "${PULL_RC:-0}" ;;
  "image inspect") printf 'PATH=/usr/bin\n'; [[ -n "${IMAGE_SHA:-}" ]] && printf 'FCA_BUILD_SHA=%s\n' "$IMAGE_SHA"; exit 0 ;;
  "ps "*) [[ "${PG_RUNNING:-1}" == 1 ]] && echo familyapp-postgres; exit 0 ;;
  "exec familyapp-postgres") [[ "$*" == *pg_dump* ]] && { [[ "${DUMP_RC:-0}" == 0 ]] && echo "-- dump" || exit 1; }; [[ "$*" == *PG_VERSION* ]] && exit "${PG_VERSION_RC:-0}"; exit 0 ;;
  "inspect familyapp-app") [[ -n "${PREV_IMAGE:-}" ]] && echo "$PREV_IMAGE" && exit 0; exit 1 ;;
  *) exit 0 ;;
esac
EOF
cat > "$STUB/cosign" <<'EOF'
#!/bin/bash
source "$CASE/scenario"
echo "cosign $*" >> "$CASE/calls"
exit "${COSIGN_RC:-0}"
EOF
cat > "$STUB/git" <<'EOF'
#!/bin/bash
source "$CASE/scenario"
echo "git $*" >> "$CASE/calls"
case "$*" in
  *merge-base*) exit "${ANCESTOR_RC:-0}" ;;
  *fetch*) exit "${FETCH_RC:-0}" ;;
  *"remote get-url"*) echo "https://github.com/sirmaelstrom/family-coordination-app.git" ;;
esac
exit 0
EOF
cat > "$STUB/curl" <<'EOF'
#!/bin/bash
source "$CASE/scenario"
echo "curl $*" >> "$CASE/calls"
url="${*: -1}" dfile=""
args=("$@")
for ((i = 0; i < ${#args[@]}; i++)); do [[ "${args[i]}" == -D ]] && dfile="${args[i+1]}"; done
case "$url" in
  */token*) echo '{"token":"anon"}' ;;
  */manifests/*) printf 'HTTP/1.1 %s\r\ndocker-content-digest: %s\r\n\r\n' "${TAG_CODE:-200}" "${TAG_DIGEST:-}" > "$dfile"; printf '%s' "${TAG_CODE:-200}" ;;
  */health/version) served=$(cat "$CASE/served" 2>/dev/null); [[ "$served" =~ ^[0-9a-f]{40}$ ]] || exit 22; printf '{"sha":"%s"}' "$served" ;;
  */health) served=$(cat "$CASE/served" 2>/dev/null); [[ "$served" == previous:* ]] || exit 22; echo '"healthy"' ;;
esac
exit 0
EOF
cat > "$STUB/sudo" <<'EOF'
#!/bin/bash
source "$CASE/scenario"
echo "sudo $*" >> "$CASE/calls"
exit "${SUDO_RC:-0}"
EOF
printf '#!/bin/bash\nexec /bin/sleep 0.05\n' > "$STUB/sleep"
chmod +x "$STUB"/*

PASS=0
FAILS=0
check() { # description, condition-result (0 = ok)
  if [[ "$2" == 0 ]]; then PASS=$((PASS + 1)); echo "  ok   - $1"; else FAILS=$((FAILS + 1)); echo "  FAIL - $1"; fi
}

# new_case name [scenario lines...]: a fresh state dir, env file and conf for one scenario.
new_case() {
  CASE="$WORK/$1"; shift
  mkdir -p "$CASE/state" "$CASE/backups"
  : > "$CASE/calls"
  printf 'NEW_DIGEST=%s\n' "${NEW_DIGEST:-$D1}" > "$CASE/scenario"
  for line in "$@"; do printf '%s\n' "$line" >> "$CASE/scenario"; done
  printf 'POSTGRES_USER=fam\nPOSTGRES_DATA_PATH=/srv/pg\nAPP_DATAPROTECTION_PATH=/srv/fca/dataprotection\nAPP_UPLOADS_PATH=/srv/fca/uploads\nAPP_LOGS_PATH=/srv/fca/logs\n' > "$CASE/app.env"
  cat > "$CASE/deploy.conf" <<CONF
$(sed '/^PATH=/d' "$ROOT/deploy/host/deploy.conf")
FCA_SRC=$CASE/src
FCA_ENV_FILE=$CASE/app.env
FCA_PG_SECRET_FILE=$CASE/pg_secret
FCA_STATE_DIR=$CASE/state
FCA_BACKUP_DIR=$CASE/backups
FCA_LOCK=$CASE/lock
FCA_PIN_FILE=$CASE/pin
FCA_HEALTH_TIMEOUT=1
FCA_APPLY=/usr/local/lib/fca-deploy/fca-apply
PATH=$STUB:$PATH
CONF
  export CASE
}
apply() { FCA_DEPLOY_CONF="$CASE/deploy.conf" FCA_TEST_NONROOT=1 bash "$APPLY" "$@" > "$CASE/out" 2> "$CASE/err"; echo $?; }
poll() { FCA_DEPLOY_CONF="$CASE/deploy.conf" bash "$POLL" "$@" > "$CASE/out" 2> "$CASE/err"; echo $?; }
called() { grep -qF -- "$1" "$CASE/calls"; }
count() { grep -cF -- "$1" "$CASE/calls"; }
st() { cat "$CASE/state/$1" 2>/dev/null; }
yes_() { "$@"; echo $?; }
no_() { ! "$@"; echo $?; }

echo "(apply) a signed master build deploys"
new_case ok "IMAGE_SHA=$S1" "NEW_SHA=$S1" "PREV_IMAGE=familyapp:latest"
rc=$(apply "$D1")
check "exit 0 (got $rc)" "$([[ $rc == 0 ]]; echo $?)"
check "cosign pins signer, issuer, repo, ref, trigger and the image's commit" "$(yes_ called "cosign verify $REPO_IMG@$D1 --certificate-identity $SIGNER --certificate-oidc-issuer https://token.actions.githubusercontent.com --certificate-github-workflow-repository sirmaelstrom/family-coordination-app --certificate-github-workflow-ref refs/heads/master --certificate-github-workflow-trigger push --certificate-github-workflow-sha $S1")"
check "the signed commit is checked against master, then checked out" "$(yes_ called "merge-base --is-ancestor $S1 origin/master")"
check "compose runs the digest from the root checkout as project familyapp" "$(yes_ called "docker compose FCA_IMAGE=$REPO_IMG@$D1 POSTGRES_SECRET_FILE=$CASE/pg_secret -p familyapp --project-directory $CASE/src -f $CASE/src/docker-compose.yml -f $CASE/src/docker-compose.prod.yml --env-file $CASE/app.env up -d --remove-orphans")"
check "a pre-deploy dump was written before compose" "$([[ -s $(ls "$CASE"/backups/familyapp-*.sql.gz 2>/dev/null | head -n1) ]] && [[ $(grep -n pg_dump "$CASE/calls" | cut -d: -f1) -lt $(grep -n 'docker compose' "$CASE/calls" | cut -d: -f1) ]]; echo $?)"
check "state: current, current_sha, previous_ref" "$([[ "$(st current)" == "$D1" && "$(st current_sha)" == "$S1" && "$(st previous_ref)" == familyapp:latest ]]; echo $?)"

echo "(apply) the digest already deployed is a no-op"
rc=$(apply "$D1")
check "exit 0, no second cosign or compose" "$([[ $rc == 0 && $(count 'cosign verify') == 1 && $(count 'docker compose') == 1 ]]; echo $?)"

echo "(apply) refusals change nothing"
for spec in \
  "not-a-digest|2|IMAGE_SHA=$S1" \
  "cosign-refuses|3|IMAGE_SHA=$S1 COSIGN_RC=12" \
  "no-build-sha|3|IMAGE_SHA=" \
  "not-on-master|3|IMAGE_SHA=$S1 ANCESTOR_RC=1" \
  "pull-fails|7|IMAGE_SHA=$S1 PULL_RC=1" \
  "dump-fails|6|IMAGE_SHA=$S1 DUMP_RC=1" \
  "no-pg-version|6|IMAGE_SHA=$S1 PG_VERSION_RC=1"; do
  IFS='|' read -r name want lines <<<"$spec"
  # shellcheck disable=SC2086
  new_case "$name" $lines "PREV_IMAGE=familyapp:latest"
  [[ "$name" == not-a-digest ]] && rc=$(apply "sha256:XYZ") || rc=$(apply "$D1")
  check "$name: exit $want (got $rc), no compose, no state" "$([[ $rc == "$want" ]] && ! called 'docker compose' && [[ -z "$(st current)" ]]; echo $?)"
done
check "cosign-refuses: never pulled into compose, error names the signer" "$(CASE=$WORK/cosign-refuses; grep -qF "not signed by $SIGNER" "$CASE/err"; echo $?)"
check "no-build-sha: cosign never asked" "$(CASE=$WORK/no-build-sha; no_ called 'cosign verify')"
new_case no-data-path "IMAGE_SHA=$S1"
printf 'POSTGRES_USER=fam\n' > "$CASE/app.env"
rc=$(apply "$D1")
check "no POSTGRES_DATA_PATH: exit 6 (got $rc), no compose" "$([[ $rc == 6 ]] && ! called 'docker compose'; echo $?)"

echo "(apply) data paths that a checkout would wipe are refused before the checkout"
for spec in \
  "uploads-unset|APP_UPLOADS_PATH|" \
  "logs-relative|APP_LOGS_PATH|./data/logs" \
  "keys-under-src|APP_DATAPROTECTION_PATH|@SRC@/data/dataprotection" \
  "pg-dotdot-into-src|POSTGRES_DATA_PATH|@SRC@/../src/pgdata"; do
  IFS='|' read -r name var value <<<"$spec"
  new_case "$name" "IMAGE_SHA=$S1" "NEW_SHA=$S1" "PREV_IMAGE=familyapp:latest"
  value=${value//@SRC@/$CASE/src}
  sed -i "/^$var=/d" "$CASE/app.env"; [[ -n "$value" ]] && echo "$var=$value" >> "$CASE/app.env"
  rc=$(apply "$D1")
  check "$name: exit 6 (got $rc), names $var, no checkout, no compose" "$([[ $rc == 6 ]] && grep -qF "$var" "$CASE/err" && ! called 'checkout' && ! called 'clean' && ! called 'docker compose'; echo $?)"
done
new_case check-paths
sed -i '/^APP_LOGS_PATH=/d' "$CASE/app.env"; echo "APP_LOGS_PATH=data/logs" >> "$CASE/app.env"
FCA_DEPLOY_CONF="$CASE/deploy.conf" FCA_TEST_NONROOT=1 bash "$APPLY" --check > "$CASE/out" 2>&1
check "--check reports the relative data path" "$(grep -q 'FAIL.*APP_LOGS_PATH' "$CASE/out"; echo $?)"

echo "(check) the postgres secret: root 600, or 640 with read for the app uid only"
command -v setfacl >/dev/null || { FAILS=$((FAILS + 1)); echo "  FAIL - setfacl not installed (apt-get install acl)"; }
for spec in \
  "secret-600|ok|chmod 600" \
  "secret-acl-app|ok|chmod 600; setfacl -m u:1654:r" \
  "secret-644|FAIL|chmod 644" \
  "secret-acl-other-uid|FAIL|chmod 600; setfacl -m u:1000:r" \
  "secret-acl-group-read|FAIL|chmod 600; setfacl -m u:1654:r,g::r"; do
  IFS='|' read -r name want steps <<<"$spec"
  new_case "$name"
  printf 'pw\n' > "$CASE/pg_secret"
  IFS=';' read -ra cmds <<<"$steps"
  for c in "${cmds[@]}"; do eval "${c# } \"\$CASE/pg_secret\""; done
  FCA_DEPLOY_CONF="$CASE/deploy.conf" FCA_TEST_NONROOT=1 bash "$APPLY" --check > "$CASE/out" 2>&1
  check "$name: --check says $want for the secret ($(stat -c %a "$CASE/pg_secret"))" "$(grep -qE "^$want +.*pg_secret" "$CASE/out"; echo $?)"
done

echo "(apply) a build that never answers with its commit is rolled back"
new_case unhealthy "IMAGE_SHA=$S1" "NEW_SHA=$S1" "NEW_HEALTHY=0" "PREV_IMAGE=$REPO_IMG@$D2"
echo "$D2" > "$CASE/state/current"; echo "$S0" > "$CASE/state/current_sha"
rc=$(apply "$D1")
check "exit 4 (got $rc)" "$([[ $rc == 4 ]]; echo $?)"
check "compose ran the new digest, then the previous image" "$([[ $(count 'docker compose') == 2 ]] && called "FCA_IMAGE=$REPO_IMG@$D2 "; echo $?)"
check "the previous commit's compose files were checked out for the rollback" "$(yes_ called "checkout --quiet --force --detach $S0")"
check "the rollback checks out the previous commit without fetching again" "$([[ $(count ' fetch ') == 1 ]]; echo $?)"
check "the digest is on the failed list; current still names the old one" "$(grep -qxF "$D1" "$CASE/state/failed" && [[ "$(st current)" == "$D2" ]]; echo $?)"
rc=$(apply "$D1")
check "a known-failed digest is refused without --force (exit 3, got $rc)" "$([[ $rc == 3 && $(count 'cosign verify') == 1 ]]; echo $?)"
rc=$(apply --force "$D1")
check "--force tries it again (cosign asked again)" "$([[ $(count 'cosign verify') == 2 ]]; echo $?)"

echo "(apply) a digest that --force deploys is taken off the failed list"
new_case force-ok "IMAGE_SHA=$S1" "NEW_SHA=$S1" "PREV_IMAGE=$REPO_IMG@$D2"
printf '%s\n%s\n' "$D2" "$D1" > "$CASE/state/failed"
rc=$(apply --force "$D1")
check "exit 0 (got $rc); D1 off the failed list, D2 still on it" "$([[ $rc == 0 ]] && ! grep -qxF "$D1" "$CASE/state/failed" && grep -qxF "$D2" "$CASE/state/failed"; echo $?)"
echo "$D2" > "$CASE/state/current"
rc=$(apply "$D1")
check "a later plain apply of it (a rollback) is not refused (got $rc)" "$([[ $rc == 0 && $(count 'cosign verify') == 2 ]]; echo $?)"

echo "(apply) --verify prints the commit and changes nothing"
new_case verify "IMAGE_SHA=$S1"
rc=$(apply --verify "$D1")
check "exit 0, prints the commit, no compose, no state" "$([[ $rc == 0 && "$(cat "$CASE/out")" == "$S1" ]] && ! called 'docker compose' && [[ -z "$(st current)" ]]; echo $?)"

echo "(poll)"
new_case poll-same "TAG_DIGEST=$D1"
echo "$D1" > "$CASE/state/current"
rc=$(poll)
check "tag names the deployed digest: exit 0, no sudo" "$([[ $rc == 0 ]] && ! called sudo; echo $?)"
new_case poll-new "TAG_DIGEST=$D2"
echo "$D1" > "$CASE/state/current"
rc=$(poll)
check "tag names a new digest: hands exactly it to fca-apply via sudo -n" "$([[ $rc == 0 ]] && called "sudo -n /usr/local/lib/fca-deploy/fca-apply $D2" && [[ $(count sudo) == 1 ]]; echo $?)"
check "the manifest is read anonymously from GHCR" "$(yes_ called "https://ghcr.io/v2/sirmaelstrom/family-coordination-app/manifests/prod")"
new_case poll-failed "TAG_DIGEST=$D2"
echo "$D2" > "$CASE/state/failed"
rc=$(poll)
check "a known-failed digest is not handed over" "$([[ $rc == 0 ]] && ! called sudo; echo $?)"
new_case poll-pin "TAG_DIGEST=$D2"
echo "$D1" > "$CASE/pin"
rc=$(poll)
check "the pin wins over the tag, and the registry is not read" "$(called "fca-apply $D1" && ! called curl; echo $?)"
new_case poll-404 "TAG_CODE=404"
rc=$(poll)
check "no prod tag yet: exit 0, no sudo" "$([[ $rc == 0 ]] && ! called sudo; echo $?)"
new_case poll-401 "TAG_CODE=401"
rc=$(poll)
check "private package: exit 1, says so, no sudo" "$([[ $rc == 1 ]] && grep -q 'is the package public' "$CASE/err" && ! called sudo; echo $?)"
new_case poll-garbage "TAG_DIGEST=sha256:nope"
rc=$(poll)
check "no usable digest: exit 1, no sudo" "$([[ $rc == 1 ]] && ! called sudo; echo $?)"
new_case poll-resolve "TAG_DIGEST=$D2"
rc=$(poll --resolve)
check "--resolve prints the tag's digest" "$([[ $rc == 0 && "$(cat "$CASE/out")" == "$D2" ]]; echo $?)"

echo "(deploy.sh) refuses to deploy once the pull deploy is installed"
CASE="$WORK/legacy"; mkdir -p "$CASE/home"; touch "$CASE/pull.conf"
( cd "$ROOT" && HOME="$CASE/home" FCA_PULL_DEPLOY_CONF="$CASE/pull.conf" bash deploy.sh --build --no-pull ) > "$CASE/out" 2> "$CASE/err"
rc=$?
check "exit 1 with the reason (got $rc)" "$([[ $rc == 1 ]] && grep -q 'The pull deploy is installed' "$CASE/err"; echo $?)"
( cd "$ROOT" && HOME="$CASE/home" FCA_PULL_DEPLOY_CONF="$CASE/pull.conf" FCA_LEGACY_DEPLOY=1 bash deploy.sh --build --no-pull ) > "$CASE/out2" 2> "$CASE/err2"
check "FCA_LEGACY_DEPLOY=1 gets past the guard" "$(! grep -q 'The pull deploy is installed' "$CASE/err2"; echo $?)"
( cd "$ROOT" && HOME="$CASE/home" FCA_PULL_DEPLOY_CONF="$CASE/pull.conf" bash deploy.sh --secrets-only ) > "$CASE/out3" 2> "$CASE/err3"
check "--secrets-only gets past the guard" "$(! grep -q 'The pull deploy is installed' "$CASE/err3"; echo $?)"

echo "$PASS passed, $FAILS failed"
[[ "$FAILS" == 0 ]]
