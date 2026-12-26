#!/usr/bin/env sh
# SPDX-License-Identifier: AGPL-3.0-only
# Packs what a self-hosted installation needs beside the image.
#   scripts/release/bundle.sh 0.1.0 artifacts/release
set -eu
version=${1:?version}
output=${2:?output folder}
printf '%s\n' "$version" | grep -Eq '^[0-9]+\.[0-9]+\.[0-9]+(-[0-9A-Za-z.]+)?$' ||
  { printf 'A version looks like 0.1.0.\n' >&2; exit 2; }
root=$(CDPATH='' cd -- "$(dirname -- "$0")/../.." && pwd)
mkdir -p "$output"
output=$(CDPATH='' cd -- "$output" && pwd)
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT
into=$work/legivum
mkdir -p "$into/scripts/recovery"
cp "$root/compose.insecure-http.yaml" "$root/LICENSE" "$into"
# One file that extends no other: Docker Compose 2.32, which Linux distributions
# still carry, forgets the order in which services start when a file extends
# another one, and the application came up before its database.
{
  printf '# Made from the compose files of Legivum %s. ./legivum uses it.\n' "$version"
  docker compose --profile '*' -f "$root/compose.yaml" config \
    --no-interpolate --no-path-resolution --no-normalize |
    sed 's|source: scripts/recovery$|source: ./scripts/recovery|'
} > "$into/compose.yaml"
grep -q 'condition: service_completed_successfully' "$into/compose.yaml"
if grep -qE 'extends:|: /home/' "$into/compose.yaml"; then
  printf 'The compose file still leans on another file or on this computer.\n' >&2
  exit 1
fi
cp "$root/deploy/compose.https.yaml" "$root/deploy/Caddyfile" "$root/deploy/legivum" "$root/deploy/README.md" "$into"
cp "$root"/scripts/recovery/artifact.sh "$root"/scripts/recovery/backup.sh \
  "$root"/scripts/recovery/restore-check.sh "$root"/scripts/recovery/verify-artifact.sh "$into/scripts/recovery"
printf '%s\n' "$version" > "$into/VERSION"
chmod 755 "$into/legivum" "$into"/scripts/recovery/*.sh
chmod 644 "$into"/*.yaml "$into/Caddyfile" "$into/VERSION" "$into/LICENSE" "$into/README.md"
# The same files always make the same archive.
tar --sort=name --mtime='2026-01-01 00:00Z' --owner=0 --group=0 --numeric-owner \
  -C "$work" -cf - legivum | gzip -n > "$output/legivum-selfhost.tar.gz"
cp "$root/deploy/install.sh" "$output/install.sh"
(cd "$output" && sha256sum legivum-selfhost.tar.gz install.sh > SHA256SUMS)
