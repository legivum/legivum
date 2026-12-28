#!/usr/bin/env sh
# SPDX-License-Identifier: AGPL-3.0-only
# An app store replaces the image without asking Legivum. So before another
# version touches the database, this saves the books. Without a good backup the
# new version does not start.
set -eu

tools=$(CDPATH='' cd -- "$(dirname -- "$0")" && pwd)
backups=${LEGIVUM_BACKUP_ROOT:?}
version=${LEGIVUM_IMAGE_REFERENCE:?}
keep=${LEGIVUM_AUTOMATIC_BACKUPS:-3}
marker=$backups/.saved-for
made=$backups/.automatic # only these are ever removed

[ "$(cat "$marker" 2>/dev/null || true)" != "$version" ] || exit 0

PGPASSWORD=$(cat -- "${LEGIVUM_POSTGRES_PASSWORD_FILE:?}")
export PGPASSWORD
ask() { psql --no-psqlrc --set=ON_ERROR_STOP=1 --tuples-only --no-align --command="$1"; }

tries=0
until started=$(ask "SELECT to_regclass('operations.\"__EFMigrationsHistory\"') IS NOT NULL" 2>/dev/null); do
  tries=$((tries + 1))
  [ "$tries" -lt 60 ] || { printf 'The database does not answer.\n' >&2; exit 1; }
  sleep 1
done
unset PGPASSWORD

if [ "$started" = t ]; then
  result=$("$tools/backup.sh")
  name=$(printf '%s\n' "$result" | sed -n 's/^Backup completed: //p')
  [ -f "$backups/$name/manifest.txt" ] || { printf 'The backup is missing.\n' >&2; exit 1; }
  printf '%s\n' "$name" >> "$made"
  printf 'Saved before the update: %s\n' "$name"

  # Keep the newest ones. A backup somebody made or copied here is not listed.
  count=$(wc -l < "$made")
  if [ "$count" -gt "$keep" ]; then
    head -n "$((count - keep))" "$made" | while IFS= read -r old; do
      printf '%s\n' "$old" | grep -Eq '^legivum-backup-[0-9]{8}T[0-9]{6}Z-[0-9a-f]{12}$' || continue
      rm -rf -- "${backups:?}/$old"
    done
    tail -n "$keep" "$made" > "$made.new"
    mv "$made.new" "$made"
  fi
fi

printf '%s' "$version" > "$marker"
