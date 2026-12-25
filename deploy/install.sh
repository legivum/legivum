#!/usr/bin/env sh
# SPDX-License-Identifier: AGPL-3.0-only
# Downloads the newest Legivum into ./legivum and sets it up:
#   curl -fsSL https://github.com/legivum/legivum/releases/latest/download/install.sh | sh
# Options go to "legivum setup": … | sh -s -- --lan
set -eu

main() {
  releases=${LEGIVUM_RELEASES:-https://github.com/legivum/legivum/releases}
  folder=${LEGIVUM_FOLDER:-legivum}
  bundle=legivum-selfhost.tar.gz
  fail() { printf 'legivum: %s\n' "$*" >&2; exit 1; }

  [ ! -e "$folder" ] || fail "There is already a folder named $folder. To update, run ./$folder/legivum update"
  command -v docker >/dev/null 2>&1 ||
    fail 'Docker is needed. Install it from https://docs.docker.com/engine/install/ and try again.'
  if command -v curl >/dev/null 2>&1; then fetch() { curl -fsSL "$1" -o "$2"; }
  elif command -v wget >/dev/null 2>&1; then fetch() { wget -q "$1" -O "$2"; }
  else fail 'curl or wget is needed.'
  fi

  work=$(mktemp -d)
  trap 'rm -rf "$work"' EXIT
  trap 'exit 1' HUP INT TERM
  from=$releases/latest/download
  [ -z "${LEGIVUM_VERSION:-}" ] || from=$releases/download/v${LEGIVUM_VERSION#v}
  fetch "$from/$bundle" "$work/$bundle" && fetch "$from/SHA256SUMS" "$work/SHA256SUMS" ||
    fail 'Legivum could not be downloaded.'
  wanted=$(sed -n "s/^\([0-9a-f]\{64\}\)  $bundle\$/\1/p" "$work/SHA256SUMS")
  if command -v sha256sum >/dev/null 2>&1; then actual=$(sha256sum < "$work/$bundle"); else actual=$(shasum -a 256 < "$work/$bundle"); fi
  [ -n "$wanted" ] && [ "$wanted" = "${actual%% *}" ] || fail 'The download is damaged.'

  mkdir "$folder"
  tar -xzf "$work/$bundle" -C "$folder" --strip-components=1
  rm -rf "$work"
  trap - EXIT
  exec "./$folder/legivum" setup "$@"
}

main "$@"; exit
