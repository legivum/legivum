#!/usr/bin/env sh
# SPDX-License-Identifier: AGPL-3.0-only
# Installs a version the way a reader does, saves it, puts it back, and removes
# it again. LEGIVUM_IMAGE names the image to try.
set -eu
version=${1:?version}
: "${LEGIVUM_IMAGE:?}"
root=$(CDPATH='' cd -- "$(dirname -- "$0")/../.." && pwd)
work=$(mktemp -d)
# Never the name of a real installation: everything under it is deleted below.
export LEGIVUM_PROJECT="legivum-try-$$"
port=${LEGIVUM_TRY_PORT:-18080}

remove() {
  code=$?
  if [ -f "$work/legivum/.env" ]; then
    cd "$work/legivum"
    [ "$code" -eq 0 ] || ./legivum logs || true
    docker compose -p "$LEGIVUM_PROJECT" --env-file .env -f compose.yaml down --volumes >/dev/null 2>&1 || true
  fi
  cd /
  rm -rf "$work"
  exit "$code"
}
trap remove EXIT
trap 'exit 1' HUP INT TERM

"$root/scripts/release/bundle.sh" "$version" "$work/release"
tar -xzf "$work/release/legivum-selfhost.tar.gz" -C "$work"
cd "$work/legivum"
./legivum setup --local --port "$port" > "$work/setup.txt"
grep -q "http://127.0.0.1:$port/setup#" "$work/setup.txt" || { echo 'No link for the first account.' >&2; exit 1; }
curl -fsS "http://127.0.0.1:$port/health/ready" | grep -q healthy
curl -fsS "http://127.0.0.1:$port/" | grep -q '<div id="root"'
./legivum backup
name=$(./legivum backups | awk 'NR == 1 { print $1 }')
./legivum restore "$name" --yes
curl -fsS "http://127.0.0.1:$port/health/ready" | grep -q healthy
echo "Version $version installs, runs, and can be saved and put back."
