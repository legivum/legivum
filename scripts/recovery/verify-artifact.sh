#!/usr/bin/env sh
set -eu

SCRIPT_DIRECTORY=$(CDPATH= cd -- "$(dirname -- "$0")" && pwd)
# shellcheck source=artifact.sh
. "$SCRIPT_DIRECTORY/artifact.sh"

[ "$#" -eq 1 ] || recovery_fail "Backup artifact is invalid."
recovery_validate_artifact "$1" "Backup artifact is invalid."
printf 'Backup artifact verified.\n'
