#!/usr/bin/env sh
set -eu

SCRIPT_DIRECTORY=$(CDPATH= cd -- "$(dirname -- "$0")" && pwd)
# shellcheck source=artifact.sh
. "$SCRIPT_DIRECTORY/artifact.sh"

CONFIGURATION_ERROR="Restore check configuration is invalid."
RESTORE_ERROR="Restore check failed."

[ "$#" -eq 1 ] || recovery_fail "$CONFIGURATION_ERROR"
artifact_directory=$1
password_file=${LEGIVUM_POSTGRES_PASSWORD_FILE:-}
restore_media_root=${LEGIVUM_RESTORE_MEDIA_ROOT:-}

[ "${PGHOST:-}" = "restore-database" ] || recovery_fail "$CONFIGURATION_ERROR"
[ "${PGPORT:-}" = "5432" ] || recovery_fail "$CONFIGURATION_ERROR"
[ "${PGDATABASE:-}" = "legivum_restore" ] || recovery_fail "$CONFIGURATION_ERROR"
[ "${PGUSER:-}" = "postgres" ] || recovery_fail "$CONFIGURATION_ERROR"

recovery_is_absolute_path "$password_file" || recovery_fail "$CONFIGURATION_ERROR"
[ -f "$password_file" ] || recovery_fail "$CONFIGURATION_ERROR"
[ ! -L "$password_file" ] || recovery_fail "$CONFIGURATION_ERROR"
password_size=$(wc -c < "$password_file")
[ "$password_size" -ge 1 ] && [ "$password_size" -le 4096 ] ||
  recovery_fail "$CONFIGURATION_ERROR"
[ "$(awk 'END { print NR }' "$password_file")" -eq 1 ] ||
  recovery_fail "$CONFIGURATION_ERROR"

for required_command in awk cat cmp cp grep id ls pg_restore psql sed sha256sum wc
do
  command -v "$required_command" >/dev/null 2>&1 ||
    recovery_fail "$CONFIGURATION_ERROR"
done
[ "$(id -u)" -ne 0 ] || recovery_fail "$CONFIGURATION_ERROR"

# The untrusted artifact is structurally and cryptographically rejected before
# any connection to the fresh restore database is attempted.
recovery_validate_artifact "$artifact_directory" "$RESTORE_ERROR"
export LC_ALL=C
recovery_is_absolute_path "$restore_media_root" || recovery_fail "$CONFIGURATION_ERROR"
[ -d "$restore_media_root" ] && [ ! -L "$restore_media_root" ] &&
  [ -w "$restore_media_root" ] || recovery_fail "$CONFIGURATION_ERROR"
[ -z "$(ls -A "$restore_media_root")" ] || recovery_fail "$CONFIGURATION_ERROR"
artifact_format=$(sed -n '1p' "$artifact_directory/manifest.txt")

database_password=$(cat -- "$password_file")
[ -n "$database_password" ] || recovery_fail "$CONFIGURATION_ERROR"
case "$database_password" in
  *"
"*) recovery_fail "$CONFIGURATION_ERROR" ;;
esac

unset PGPASSFILE PGSERVICE PGSERVICEFILE PGOPTIONS
export PGPASSWORD=$database_password
export PGCONNECT_TIMEOUT=10
cleanup_restore_check() {
  restore_exit_code=$?
  unset PGPASSWORD database_password
  exit "$restore_exit_code"
}
trap cleanup_restore_check 0
trap 'exit 1' HUP INT TERM

psql_value() {
  psql --no-psqlrc --set=ON_ERROR_STOP=1 --tuples-only --no-align \
    --command="$1"
}

existing_objects=$(psql_value "SELECT count(*) FROM pg_catalog.pg_class c JOIN pg_catalog.pg_namespace n ON n.oid = c.relnamespace WHERE n.nspname NOT IN ('pg_catalog', 'information_schema') AND n.nspname !~ '^pg_toast' AND c.relkind IN ('r', 'p', 'v', 'm', 'S', 'f')") ||
  recovery_fail "$RESTORE_ERROR"
[ "$existing_objects" = "0" ] || recovery_fail "$RESTORE_ERROR"

pg_restore --exit-on-error --no-owner --no-privileges \
  --dbname="$PGDATABASE" "$artifact_directory/database.dump" >/dev/null 2>&1 ||
  recovery_fail "$RESTORE_ERROR"

expected_migration_count=$(awk -F= '$1 == "migration_count" { print $2 }' \
  "$artifact_directory/manifest.txt")
expected_latest_migration=$(awk -F= '$1 == "latest_migration" { print $2 }' \
  "$artifact_directory/manifest.txt")
actual_migration_count=$(psql_value 'SELECT count(*) FROM operations."__EFMigrationsHistory"') ||
  recovery_fail "$RESTORE_ERROR"
actual_latest_migration=$(psql_value 'SELECT "MigrationId" FROM operations."__EFMigrationsHistory" ORDER BY "MigrationId" DESC LIMIT 1') ||
  recovery_fail "$RESTORE_ERROR"
[ "$actual_migration_count" = "$expected_migration_count" ] ||
  recovery_fail "$RESTORE_ERROR"
[ "$actual_latest_migration" = "$expected_latest_migration" ] ||
  recovery_fail "$RESTORE_ERROR"

unvalidated_constraints=$(psql_value 'SELECT count(*) FROM pg_catalog.pg_constraint WHERE NOT convalidated') ||
  recovery_fail "$RESTORE_ERROR"
invalid_indexes=$(psql_value 'SELECT count(*) FROM pg_catalog.pg_index WHERE NOT indisvalid OR NOT indisready') ||
  recovery_fail "$RESTORE_ERROR"
[ "$unvalidated_constraints" = "0" ] || recovery_fail "$RESTORE_ERROR"
[ "$invalid_indexes" = "0" ] || recovery_fail "$RESTORE_ERROR"

# A logical restore can reuse committed version numbers. Retire its previous
# cursor identity before the restored application accepts any pull requests.
has_sync_stream=$(psql_value "SELECT pg_catalog.to_regclass('libraries.library_sync_stream') IS NOT NULL") ||
  recovery_fail "$RESTORE_ERROR"
if [ "$has_sync_stream" = "t" ]; then
  psql_value 'UPDATE libraries.library_sync_stream SET incarnation = pg_catalog.gen_random_uuid() WHERE singleton' >/dev/null ||
    recovery_fail "$RESTORE_ERROR"
  [ "$(psql_value 'SELECT count(*) FROM libraries.library_sync_stream WHERE singleton')" = "1" ] ||
    recovery_fail "$RESTORE_ERROR"
fi

if [ "$artifact_format" = 'format=legivum-postgresql-media-v2' ]; then
  [ "$(psql_value "SELECT count(*) FROM pg_catalog.pg_class c JOIN pg_catalog.pg_namespace n ON n.oid = c.relnamespace WHERE n.nspname = 'media' AND c.relname = 'cover_objects' AND c.relkind = 'r'")" = 1 ] || recovery_fail "$RESTORE_ERROR"
  psql_value "SELECT replace(id::text, '-', '') || '.jpg ' || sha256 || ' ' || bytes::text FROM media.cover_objects WHERE state = 'Ready' ORDER BY id" > /tmp/restored-objects.txt || recovery_fail "$RESTORE_ERROR"
  cmp -s "$artifact_directory/objects.txt" /tmp/restored-objects.txt || recovery_fail "$RESTORE_ERROR"
  while IFS=' ' read -r object_name object_sha object_size object_extra
  do
    [ -n "$object_name" ] && [ -z "$object_extra" ] || recovery_fail "$RESTORE_ERROR"
    cp -- "$artifact_directory/objects/$object_name" "$restore_media_root/$object_name" || recovery_fail "$RESTORE_ERROR"
    [ "$(wc -c < "$restore_media_root/$object_name")" -eq "$object_size" ] || recovery_fail "$RESTORE_ERROR"
    [ "$(sha256sum "$restore_media_root/$object_name" | awk '{ print $1 }')" = "$object_sha" ] || recovery_fail "$RESTORE_ERROR"
  done < "$artifact_directory/objects.txt"
else
  media_table_count=$(psql_value "SELECT count(*) FROM pg_catalog.pg_class c JOIN pg_catalog.pg_namespace n ON n.oid = c.relnamespace WHERE n.nspname = 'media' AND c.relname = 'cover_objects' AND c.relkind = 'r'") || recovery_fail "$RESTORE_ERROR"
  if [ "$media_table_count" = 1 ]; then
    [ "$(psql_value 'SELECT count(*) FROM media.cover_objects')" = 0 ] || recovery_fail "$RESTORE_ERROR"
  fi
fi

unset PGPASSWORD database_password
trap - 0 HUP INT TERM
printf 'Restore check passed.\n'
