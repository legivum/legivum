#!/usr/bin/env sh
# SPDX-License-Identifier: AGPL-3.0-only
# Makes the key that signs the Android app and gives it to GitHub's "release"
# environment. Run it once, on your own computer, and keep the folder safe:
# phones accept an update only when it is signed with the same key.
set -eu
folder=${1:-$HOME/legivum-release-key}
repository=${LEGIVUM_REPOSITORY:-legivum/legivum}
[ ! -e "$folder" ] || { printf '%s exists already. The key must stay the same, so nothing was changed.\n' "$folder" >&2; exit 1; }
for needed in keytool gh base64; do
  command -v "$needed" >/dev/null 2>&1 || { printf '%s is needed.\n' "$needed" >&2; exit 1; }
done
umask 077
mkdir -p "$folder"
od -An -N24 -tx1 /dev/urandom | tr -d ' \n' > "$folder/password"
keytool -genkeypair -keystore "$folder/legivum-release.p12" -storetype PKCS12 \
  -alias legivum -keyalg RSA -keysize 4096 -validity 18250 -dname 'CN=Legivum' \
  -storepass:file "$folder/password" -keypass:file "$folder/password"
gh api --method PUT "repos/$repository/environments/release" --silent
base64 < "$folder/legivum-release.p12" | tr -d '\n' |
  gh secret set ANDROID_KEYSTORE_BASE64 --env release --repo "$repository"
gh secret set ANDROID_KEYSTORE_PASSWORD --env release --repo "$repository" < "$folder/password"
printf '\nThe key is in %s\nCopy that folder to a safe place, such as a password manager or a USB stick.\nWithout it nobody can update the app on phones that have it.\n' "$folder"
