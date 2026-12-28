#!/usr/bin/env sh
# SPDX-License-Identifier: AGPL-3.0-only
# Installs deploy/store/compose.yaml from nothing, creates the first account with
# the code from the file, moves to another version and looks for the backup.
#   scripts/release/try-store.sh legivum:local
set -eu
image=${1:?image}
root=$(CDPATH='' cd -- "$(dirname -- "$0")/../.." && pwd)
work=$(mktemp -d)
project=legivum-try-store-$$
port=${LEGIVUM_TRY_PORT:-18095}
name=ghcr.io/legivum/legivum
first=0.0.0-try-$$-a
second=0.0.0-try-$$-b
export LEGIVUM_DATA="$work/data" LEGIVUM_PORT="$port"
mkdir "$LEGIVUM_DATA"

run() { LEGIVUM_VERSION=$version docker compose -p "$project" -f "$root/deploy/store/compose.yaml" "$@"; }
# The folders belong to the users of the containers, as on a home server.
inside() { docker run --rm --user 0 --entrypoint sh -v "$LEGIVUM_DATA:/data" "$image" -c "$1"; }
fail() { printf 'The store installation failed: %s\n' "$1" >&2; run logs --no-color --tail 8 2>&1 | cut -c1-300 >&2 || true; exit 1; }
clean() {
  code=$?
  run down --volumes --remove-orphans > /dev/null 2>&1 || true
  inside 'rm -rf /data/* /data/.[!.]*' > /dev/null 2>&1 || true
  docker image rm "$name:$first" "$name:$second" > /dev/null 2>&1 || true
  rm -rf "$work"
  exit "$code"
}
version=$first
trap clean EXIT
trap 'exit 1' HUP INT TERM
docker tag "$image" "$name:$first"
docker tag "$image" "$name:$second"

start() { run up --detach --wait --wait-timeout 150 --quiet-pull app > "$work/up.log" 2>&1 || { cat "$work/up.log" >&2; fail "version $version did not start"; }; }
# A home name, as a browser on the network would send it.
ask() { curl --fail --silent --show-error --max-time 20 --resolve "books.local:$port:127.0.0.1" -b "$work/jar" -c "$work/jar" "$@"; }
at=http://books.local:$port

start
[ -z "$(run logs database backup prepare 2>/dev/null | grep -i 'password=' || true)" ] || fail 'a password is in the log'
tries=0
until code=$(inside 'sed -nE "/^([2-9A-Z]{5}-){3}[2-9A-Z]{5}$/p" /data/setup/SETUP-CODE.txt' 2>/dev/null) && [ -n "$code" ]; do
  tries=$((tries + 1)); [ "$tries" -lt 20 ] || fail 'there is no setup code'; sleep 1
done
case $(run logs app 2>&1) in *"$code"*) fail 'the setup code is in the log' ;; esac
ask "$at/api/v1/setup/status" | grep -q '"acceptsCode":true' || fail 'the setup page does not ask for the code'
token=$(printf '{"credential":"v2.%s","username":"tryer","password":"only-for-this-trial-1"}' "$code" |
  ask -H 'Content-Type: application/json' --data @- "$at/api/v1/setup/complete" | sed -nE 's/.*"csrfToken":"([^"]+)".*/\1/p') || true
[ -n "$token" ] || fail 'the code did not create the first account'
ask -H 'Content-Type: application/json' -H "X-CSRF-Token: $token" -H "Origin: $at" \
  -H 'Idempotency-Key: 5b0c1c86-6f0e-4a53-9b1b-1d1d6a1f0a11' \
  --data '{"name":"Shelf that must stay","description":null}' "$at/api/v1/libraries" > /dev/null || fail 'no library could be made'
[ "$(inside 'ls /data/backups | wc -l')" -eq 0 ] || fail 'a new installation made a backup of nothing'

# The same version again changes nothing; another one saves the books first.
start
[ "$(inside 'ls /data/backups | wc -l')" -eq 0 ] || fail 'a restart made a backup'
version=$second
start
[ "$(inside 'ls /data/backups | wc -l')" -eq 1 ] || fail 'the update made no backup'
inside 'cd /data/backups/legivum-backup-* && sha256sum -c SHA256SUMS' > /dev/null || fail 'the backup is damaged'
ask "$at/api/v1/libraries" | grep -q 'Shelf that must stay' || fail 'the library or the session is gone'
inside '[ ! -e /data/setup/SETUP-CODE.txt ]' || fail 'the setup code is still there'
printf 'The store installation works: code, home address, update, backup.\n'
