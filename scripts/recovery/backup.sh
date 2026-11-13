#!/usr/bin/env sh
set -eu

SCRIPT_DIRECTORY=$(CDPATH= cd -- "$(dirname -- "$0")" && pwd)
# shellcheck source=artifact.sh
. "$SCRIPT_DIRECTORY/artifact.sh"

CONFIGURATION_ERROR="Backup configuration is invalid."
BACKUP_ERROR="Backup could not be created."

backup_root=${LEGIVUM_BACKUP_ROOT:-}
media_root=${LEGIVUM_MEDIA_ROOT:-}
password_file=${LEGIVUM_POSTGRES_PASSWORD_FILE:-}
image_reference=${LEGIVUM_IMAGE_REFERENCE:-}
backup_budget=${LEGIVUM_BACKUP_TIMEOUT_SECONDS:-600}
case "$backup_budget" in
  ''|0*|*[!0-9]*) recovery_fail "$CONFIGURATION_ERROR" ;;
esac
[ "${#backup_budget}" -le 3 ] && [ "$backup_budget" -le 600 ] || recovery_fail "$CONFIGURATION_ERROR"

recovery_is_absolute_path "$backup_root" || recovery_fail "$CONFIGURATION_ERROR"
[ -d "$backup_root" ] || recovery_fail "$CONFIGURATION_ERROR"
[ ! -L "$backup_root" ] || recovery_fail "$CONFIGURATION_ERROR"
[ -w "$backup_root" ] || recovery_fail "$CONFIGURATION_ERROR"
recovery_is_absolute_path "$media_root" || recovery_fail "$CONFIGURATION_ERROR"
[ -d "$media_root" ] && [ ! -L "$media_root" ] || recovery_fail "$CONFIGURATION_ERROR"

recovery_is_absolute_path "$password_file" || recovery_fail "$CONFIGURATION_ERROR"
[ -f "$password_file" ] || recovery_fail "$CONFIGURATION_ERROR"
[ ! -L "$password_file" ] || recovery_fail "$CONFIGURATION_ERROR"
password_size=$(wc -c < "$password_file")
[ "$password_size" -ge 1 ] && [ "$password_size" -le 4096 ] ||
  recovery_fail "$CONFIGURATION_ERROR"
password_lines=$(awk 'END { print NR }' "$password_file")
[ "$password_lines" -eq 1 ] || recovery_fail "$CONFIGURATION_ERROR"

printf '%s\n' "$image_reference" |
  grep -Eq '^[A-Za-z0-9][A-Za-z0-9._:@/+\-]{0,255}$' ||
  recovery_fail "$CONFIGURATION_ERROR"

for required_command in awk cat chmod cp date grep id mkfifo od pg_dump pg_restore psql rm sed sha256sum timeout tr wc
do
  command -v "$required_command" >/dev/null 2>&1 ||
    recovery_fail "$CONFIGURATION_ERROR"
done
[ "$(id -u)" -ne 0 ] || recovery_fail "$CONFIGURATION_ERROR"

case ${PGPORT:-} in
  ''|*[!0-9]*) recovery_fail "$CONFIGURATION_ERROR" ;;
esac
[ -n "${PGHOST:-}" ] && [ -n "${PGDATABASE:-}" ] && [ -n "${PGUSER:-}" ] ||
  recovery_fail "$CONFIGURATION_ERROR"

database_password=$(cat -- "$password_file")
[ -n "$database_password" ] || recovery_fail "$CONFIGURATION_ERROR"
case "$database_password" in
  *"
"*) recovery_fail "$CONFIGURATION_ERROR" ;;
esac

unset PGPASSFILE PGSERVICE PGSERVICEFILE PGOPTIONS
export PGPASSWORD=$database_password
export PGCONNECT_TIMEOUT=10

partial_directory=
lock_pid=
cleanup_backup() {
  exit_code=$?
  if [ -n "$lock_pid" ]; then
    kill -KILL "$lock_pid" >/dev/null 2>&1 || true
    wait "$lock_pid" >/dev/null 2>&1 || true
  fi
  unset PGPASSWORD database_password
  if [ -n "$partial_directory" ] && [ -d "$partial_directory" ] &&
     [ ! -L "$partial_directory" ]
  then
    rm -rf -- "$partial_directory"
  fi
  exit "$exit_code"
}
trap cleanup_backup 0
trap 'exit 1' HUP INT TERM

created_at=$(date -u '+%Y-%m-%dT%H:%M:%SZ') || recovery_fail "$BACKUP_ERROR"
artifact_timestamp=$(date -u '+%Y%m%dT%H%M%SZ') || recovery_fail "$BACKUP_ERROR"
artifact_entropy=$(od -An -N6 -tx1 /dev/urandom | tr -d ' \n') ||
  recovery_fail "$BACKUP_ERROR"
printf '%s\n' "$artifact_entropy" | grep -Eq '^[0-9a-f]{12}$' ||
  recovery_fail "$BACKUP_ERROR"

artifact_name="legivum-backup-$artifact_timestamp-$artifact_entropy"
partial_directory="$backup_root/.partial-$artifact_name"
final_directory="$backup_root/$artifact_name"
[ ! -e "$partial_directory" ] && [ ! -L "$partial_directory" ] ||
  recovery_fail "$BACKUP_ERROR"
[ ! -e "$final_directory" ] && [ ! -L "$final_directory" ] ||
  recovery_fail "$BACKUP_ERROR"

umask 077
export LC_ALL=C
mkdir -- "$partial_directory" || recovery_fail "$BACKUP_ERROR"
chmod 700 "$partial_directory" || recovery_fail "$BACKUP_ERROR"
backup_deadline=$(($(date +%s) + backup_budget)) || recovery_fail "$BACKUP_ERROR"
backup_time_left() {
  seconds_left=$((backup_deadline - $(date +%s)))
  [ "$seconds_left" -gt 0 ] || recovery_fail "$BACKUP_ERROR"
  printf '%s\n' "$seconds_left"
}

# BusyBox and GNU timeout both support -s/-k. Every potentially blocking
# database, copy and validation command consumes the SAME remaining budget.
backup_run() {
  timeout -s TERM -k 5 "$(backup_time_left)" "$@"
}
backup_ack() {
  ack_budget=$(backup_time_left)
  [ "$ack_budget" -le 15 ] || ack_budget=15
  timeout -s TERM -k 5 "$ack_budget" sh -c 'IFS= read -r line <&4 && printf "%s" "$line"'
}

# Keep one database backend alive while a separate pg_dump and all immutable
# file copies run. A dead backend cannot be mistaken for a successful snapshot:
# publication requires an acknowledgement from that SAME backend after copying.
mkfifo "$partial_directory/lock.in" "$partial_directory/lock.out" || recovery_fail "$BACKUP_ERROR"
psql --no-psqlrc --set=ON_ERROR_STOP=1 --tuples-only --no-align --quiet \
  < "$partial_directory/lock.in" > "$partial_directory/lock.out" 2>/dev/null &
lock_pid=$!
exec 3> "$partial_directory/lock.in"
exec 4< "$partial_directory/lock.out"
printf '%s\n' "SELECT 'LOCKED:' || pg_backend_pid() FROM (SELECT pg_advisory_lock(1280724273, 1)) AS barrier;" >&3 || recovery_fail "$BACKUP_ERROR"
lock_ack=$(backup_ack) || recovery_fail "$BACKUP_ERROR"
printf '%s\n' "$lock_ack" | grep -Eq '^LOCKED:[1-9][0-9]{0,9}$' || recovery_fail "$BACKUP_ERROR"
lock_backend=${lock_ack#LOCKED:}

server_version=$(backup_run psql --no-psqlrc --set=ON_ERROR_STOP=1 --tuples-only --no-align \
  --command='show server_version_num') || recovery_fail "$BACKUP_ERROR"
migration_count=$(backup_run psql --no-psqlrc --set=ON_ERROR_STOP=1 --tuples-only --no-align \
  --command='select count(*) from operations."__EFMigrationsHistory"') ||
  recovery_fail "$BACKUP_ERROR"
latest_migration=$(backup_run psql --no-psqlrc --set=ON_ERROR_STOP=1 --tuples-only --no-align \
  --command='select "MigrationId" from operations."__EFMigrationsHistory" order by "MigrationId" desc limit 1') ||
  recovery_fail "$BACKUP_ERROR"
dump_major=$(pg_dump --version | awk '{ split($NF, version, "."); print version[1] }') ||
  recovery_fail "$BACKUP_ERROR"

printf '%s\n' "$server_version" | grep -Eq '^[0-9]{5,6}$' ||
  recovery_fail "$BACKUP_ERROR"
printf '%s\n' "$dump_major" | grep -Eq '^[0-9]{1,2}$' ||
  recovery_fail "$BACKUP_ERROR"
printf '%s\n' "$migration_count" | grep -Eq '^[0-9]{1,10}$' ||
  recovery_fail "$BACKUP_ERROR"
printf '%s\n' "$latest_migration" |
  grep -Eq '^[0-9]{14}_[A-Za-z0-9_]{1,150}$' ||
  recovery_fail "$BACKUP_ERROR"

backup_run pg_dump --format=custom --no-owner --no-privileges \
  --file="$partial_directory/database.dump" || recovery_fail "$BACKUP_ERROR"
chmod 600 "$partial_directory/database.dump" || recovery_fail "$BACKUP_ERROR"
backup_run pg_restore --list "$partial_directory/database.dump" >/dev/null 2>&1 ||
  recovery_fail "$BACKUP_ERROR"

mkdir -- "$partial_directory/objects" || recovery_fail "$BACKUP_ERROR"
backup_run psql --no-psqlrc --set=ON_ERROR_STOP=1 --tuples-only --no-align --quiet \
  --command="SELECT replace(id::text, '-', '') || '.jpg ' || sha256 || ' ' || bytes::text FROM media.cover_objects WHERE state = 'Ready' ORDER BY id" \
  > "$partial_directory/objects.txt" || recovery_fail "$BACKUP_ERROR"
object_count=0
object_bytes=0
previous_object=
while IFS=' ' read -r object_name object_sha object_size object_extra
do
  backup_time_left >/dev/null
  [ -n "$object_name" ] && [ -z "$object_extra" ] || recovery_fail "$BACKUP_ERROR"
  printf '%s\n' "$object_name" | grep -Eq '^[0-9a-f]{32}[.]jpg$' || recovery_fail "$BACKUP_ERROR"
  printf '%s\n' "$object_sha" | grep -Eq '^[0-9a-f]{64}$' || recovery_fail "$BACKUP_ERROR"
  printf '%s\n' "$object_size" | grep -Eq '^[1-9][0-9]{0,6}$' || recovery_fail "$BACKUP_ERROR"
  [ "$object_size" -le 1048576 ] && [ "$object_name" \> "$previous_object" ] || recovery_fail "$BACKUP_ERROR"
  source_object="$media_root/$object_name"
  [ -f "$source_object" ] && [ ! -L "$source_object" ] || recovery_fail "$BACKUP_ERROR"
  [ "$(wc -c < "$source_object")" -eq "$object_size" ] || recovery_fail "$BACKUP_ERROR"
  object_actual_sha=$(backup_run sha256sum "$source_object" | awk '{ print $1 }') || recovery_fail "$BACKUP_ERROR"
  [ "$object_actual_sha" = "$object_sha" ] || recovery_fail "$BACKUP_ERROR"
  backup_run cp -- "$source_object" "$partial_directory/objects/$object_name" || recovery_fail "$BACKUP_ERROR"
  chmod 600 "$partial_directory/objects/$object_name" || recovery_fail "$BACKUP_ERROR"
  object_count=$((object_count + 1))
  object_bytes=$((object_bytes + object_size))
  [ "$object_count" -le 100000 ] && [ "$object_bytes" -le 1073741824 ] || recovery_fail "$BACKUP_ERROR"
  previous_object=$object_name
done < "$partial_directory/objects.txt"
backup_time_left >/dev/null

printf '%s\n' "SELECT 'ALIVE:' || pg_backend_pid() || ':' || (SELECT count(*) FROM pg_locks WHERE pid = pg_backend_pid() AND locktype = 'advisory' AND mode = 'ExclusiveLock' AND granted AND classid = 1280724273::oid AND objid = 1::oid AND objsubid = 2);" >&3 || recovery_fail "$BACKUP_ERROR"
lock_final=$(backup_ack) || recovery_fail "$BACKUP_ERROR"
[ "$lock_final" = "ALIVE:$lock_backend:1" ] || recovery_fail "$BACKUP_ERROR"
printf '%s\n' "SELECT CASE WHEN pg_advisory_unlock(1280724273, 1) THEN 'UNLOCKED' ELSE 'ERROR' END;" >&3 || recovery_fail "$BACKUP_ERROR"
unlock_ack=$(backup_ack) || recovery_fail "$BACKUP_ERROR"
[ "$unlock_ack" = "UNLOCKED" ] || recovery_fail "$BACKUP_ERROR"
printf '%s\n' '\q' >&3 || recovery_fail "$BACKUP_ERROR"
exec 3>&-
exec 4<&-
wait "$lock_pid" || recovery_fail "$BACKUP_ERROR"
lock_pid=
rm -- "$partial_directory/lock.in" "$partial_directory/lock.out" || recovery_fail "$BACKUP_ERROR"

cat > "$partial_directory/manifest.txt" <<EOF
format=legivum-postgresql-media-v2
created_at=$created_at
postgres_server_version_num=$server_version
postgres_dump_major=$dump_major
migration_count=$migration_count
latest_migration=$latest_migration
legivum_image=$image_reference
object_count=$object_count
object_bytes=$object_bytes
EOF
chmod 600 "$partial_directory/manifest.txt" || recovery_fail "$BACKUP_ERROR"
(
  cd -- "$partial_directory"
  backup_run sha256sum database.dump manifest.txt objects.txt > SHA256SUMS
  chmod 600 SHA256SUMS
) || recovery_fail "$BACKUP_ERROR"

backup_run sh "$SCRIPT_DIRECTORY/verify-artifact.sh" "$partial_directory" >/dev/null 2>&1 || recovery_fail "$BACKUP_ERROR"
backup_time_left >/dev/null
mv -- "$partial_directory" "$final_directory" || recovery_fail "$BACKUP_ERROR"
partial_directory=
unset PGPASSWORD database_password
trap - 0 HUP INT TERM
printf 'Backup completed: %s\n' "$artifact_name"
