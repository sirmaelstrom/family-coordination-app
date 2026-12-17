#!/bin/bash
# retag.sh — point a registry tag at an existing manifest without changing its bytes, so the digest the tag names
# is exactly the digest that was signed. publish.yml's promote job runs it to move `prod`.
#
# Usage: REGISTRY_USER=... REGISTRY_TOKEN=... deploy/retag.sh <registry/path> <sha256:digest> <tag>
#   REGISTRY_SCHEME=http and no REGISTRY_TOKEN talk to a local test registry without auth.

set -euo pipefail

image=${1:?image} digest=${2:?digest} tag=${3:?tag}
[[ "$digest" =~ ^sha256:[0-9a-f]{64}$ ]] || { echo "retag: not a sha256 digest: $digest" >&2; exit 2; }
[[ "$tag" =~ ^[A-Za-z0-9_][A-Za-z0-9._-]{0,127}$ ]] || { echo "retag: not a tag: $tag" >&2; exit 2; }
registry=${image%%/*} path=${image#*/} base="${REGISTRY_SCHEME:-https}://${image%%/*}/v2/${image#*/}"

auth=()
if [[ -n "${REGISTRY_TOKEN:-}" ]]; then
  token=$(curl -fsS -u "${REGISTRY_USER:?REGISTRY_USER}:$REGISTRY_TOKEN" \
    "${REGISTRY_SCHEME:-https}://$registry/token?scope=repository:$path:pull,push&service=$registry" | jq -r '.token // empty')
  [[ -n "$token" ]] || { echo "retag: $registry gave no push token" >&2; exit 1; }
  auth=(-H "Authorization: Bearer $token")
fi

work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT
types='application/vnd.oci.image.index.v1+json,application/vnd.docker.distribution.manifest.list.v2+json,application/vnd.oci.image.manifest.v1+json,application/vnd.docker.distribution.manifest.v2+json'
curl -fsS "${auth[@]}" -H "Accept: $types" -D "$work/headers" -o "$work/manifest" "$base/manifests/$digest"
media=$(tr -d '\r' < "$work/headers" | awk -F': ' 'tolower($1) == "content-type" { print $2 }' | tail -n1)
[[ -n "$media" ]] || { echo "retag: no content type for $image@$digest" >&2; exit 1; }
got="sha256:$(sha256sum "$work/manifest" | cut -d' ' -f1)"
[[ "$got" == "$digest" ]] || { echo "retag: fetched manifest hashes to $got, not $digest" >&2; exit 1; }

curl -fsS "${auth[@]}" -X PUT -H "Content-Type: $media" --data-binary "@$work/manifest" "$base/manifests/$tag" -o /dev/null
now=$(curl -fsSI "${auth[@]}" -H "Accept: $types" "$base/manifests/$tag" | tr -d '\r' | awk -F': ' 'tolower($1) == "docker-content-digest" { print $2 }' | tail -n1)
[[ "$now" == "$digest" ]] || { echo "retag: $image:$tag names $now after the push, not $digest" >&2; exit 1; }
echo "$image:$tag -> $digest"
