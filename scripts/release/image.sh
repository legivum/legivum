#!/usr/bin/env sh
# SPDX-License-Identifier: AGPL-3.0-only
# Builds the image for this machine's processor, installs it from a fresh
# bundle, and only then publishes it.
set -eu
cd -- "$(dirname -- "$0")/../.."
. scripts/release/version.sh

: "${IMAGE:?}" "${ARCH:?}" "${GH_TOKEN:?}" "${GITHUB_SHA:?}" "${GITHUB_REPOSITORY:?}" "${GITHUB_ACTOR:?}"

# Only what was reviewed and merged is released.
place=$(gh api "repos/$GITHUB_REPOSITORY/compare/main...$GITHUB_SHA" --jq .status)
case $place in
  identical | behind) ;;
  *) printf 'The tag is not on main.\n' >&2; exit 1 ;;
esac

docker build --target runtime \
  --label "org.opencontainers.image.version=$VERSION" \
  --label "org.opencontainers.image.revision=$GITHUB_SHA" \
  --label "org.opencontainers.image.source=https://github.com/$GITHUB_REPOSITORY" \
  --tag "$IMAGE:$VERSION-$ARCH" .

LEGIVUM_IMAGE="$IMAGE:$VERSION-$ARCH" scripts/release/try.sh "$VERSION"
scripts/release/try-store.sh "$IMAGE:$VERSION-$ARCH"

printf '%s' "$GH_TOKEN" | docker login ghcr.io --username "$GITHUB_ACTOR" --password-stdin
docker push "$IMAGE:$VERSION-$ARCH"
docker logout ghcr.io
