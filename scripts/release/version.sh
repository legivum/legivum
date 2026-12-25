#!/usr/bin/env sh
# SPDX-License-Identifier: AGPL-3.0-only
# Sets VERSION from the tag being released.
tag=${GITHUB_REF_NAME:?the tag being released}
# shellcheck disable=SC2034 # Read by the scripts that source this file.
VERSION=${tag#v}
printf '%s\n' "$tag" | grep -Eq '^v[0-9]+\.[0-9]+\.[0-9]+(-rc\.[0-9]+)?$' ||
  { printf 'A release tag looks like v0.1.0 or v0.1.0-rc.1.\n' >&2; exit 2; }
