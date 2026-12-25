#!/usr/bin/env sh
# SPDX-License-Identifier: AGPL-3.0-only
# Builds the signed Android app: scripts/release/android.sh artifacts/release
set -eu
output=${1:?output folder}
cd -- "$(dirname -- "$0")/../.."
. scripts/release/version.sh

if [ -z "${ANDROID_KEYSTORE_BASE64:-}" ] || [ -z "${ANDROID_KEYSTORE_PASSWORD:-}" ]; then
  printf 'The signing key is missing. Run scripts/release/android-key.sh once.\n' >&2
  exit 1
fi
mkdir -p "$output"
output=$(CDPATH='' cd -- "$output" && pwd)
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT
trap 'exit 1' HUP INT TERM
umask 077
printf '%s' "$ANDROID_KEYSTORE_BASE64" | base64 -d > "$work/key.p12"
umask 022
export LEGIVUM_ANDROID_KEYSTORE="$work/key.p12"
export LEGIVUM_VERSION="$VERSION"
# The runner's image has several; the Android build needs this one.
[ -z "${JAVA_HOME_21_X64:-}" ] || export JAVA_HOME="$JAVA_HOME_21_X64"

corepack enable
corepack pnpm install --frozen-lockfile
corepack pnpm --filter @legivum/web run build
corepack pnpm --filter @legivum/web run android:sync
(cd apps/web/android && ./gradlew --no-daemon -q assembleRelease)

app=apps/web/android/app/build/outputs/apk/release/app-release.apk
tools=$(find "${ANDROID_HOME:?}/build-tools" -mindepth 1 -maxdepth 1 | sort -V | tail -n 1)
"$tools/apksigner" verify --min-sdk-version 24 "$app"
"$tools/aapt2" dump badging "$app" | grep -q "versionName='$VERSION'"
if "$tools/aapt2" dump badging "$app" | grep -q application-debuggable; then
  printf 'The app is a debug build.\n' >&2
  exit 1
fi
cp "$app" "$output/legivum-$VERSION.apk"
