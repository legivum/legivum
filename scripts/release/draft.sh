#!/usr/bin/env sh
# SPDX-License-Identifier: AGPL-3.0-only
# Joins the images of both processors under one version and prepares a draft
# release with everything an installation downloads.
set -eu
output=${1:?folder with the Android app}
cd -- "$(dirname -- "$0")/../.."
. scripts/release/version.sh
: "${IMAGE:?}" "${GH_TOKEN:?}" "${GITHUB_REPOSITORY:?}" "${GITHUB_ACTOR:?}"

[ -f "$output/legivum-$VERSION.apk" ]
scripts/release/bundle.sh "$VERSION" "$output"
(cd "$output" && sha256sum "legivum-$VERSION.apk" >> SHA256SUMS)

printf '%s' "$GH_TOKEN" | docker login ghcr.io --username "$GITHUB_ACTOR" --password-stdin
docker buildx imagetools create --tag "$IMAGE:$VERSION" "$IMAGE:$VERSION-amd64" "$IMAGE:$VERSION-arm64"
docker logout ghcr.io

prerelease=
case $VERSION in *-rc.*) prerelease=--prerelease ;; esac
# shellcheck disable=SC2086 # Empty or one word.
gh release create "v$VERSION" --repo "$GITHUB_REPOSITORY" --verify-tag --draft $prerelease \
  --title "Legivum $VERSION" --generate-notes \
  "$output/legivum-selfhost.tar.gz" "$output/install.sh" \
  "$output/legivum-$VERSION.apk" "$output/SHA256SUMS"
