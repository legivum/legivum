#!/usr/bin/env sh
set -eu

SCRIPT_DIRECTORY=$(CDPATH= cd -- "$(dirname -- "$0")" && pwd)
# shellcheck source=artifact.sh
. "$SCRIPT_DIRECTORY/artifact.sh"

CONFIGURATION_ERROR="Backup configuration is invalid."
BACKUP_ERROR="Backup could not be created."

backup_root=${LEGIVUM_BACKUP_ROOT:-}
password_file=${LEGIVUM_POSTGRES_PASSWORD_FILE:-}
image_reference=${LEGIVUM_IMAGE_REFERENCE:-}

recovery_is_absolute_path "$backup_root" || recovery_fail "$CONFIGURATION_ERROR"
[ -d "$backup_root" ] || recovery_fail "$CONFIGURATION_ERROR"
[ ! -L "$backup_root" ] || recovery_fail "$CONFIGURATION_ERROR"
[ -w "$backup_root" ] || recovery_fail "$CONFIGURATION_ERROR"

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

for required_command in awk date grep id od pg_dump pg_restore psql sed sha256sum tr wc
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
cleanup_backup() {
  exit_code=$?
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
mkdir -- "$partial_directory" || recovery_fail "$BACKUP_ERROR"
chmod 700 "$partial_directory" || recovery_fail "$BACKUP_ERROR"

server_version=$(psql --no-psqlrc --set=ON_ERROR_STOP=1 --tuples-only --no-align \
  --command='show server_version_num') || recovery_fail "$BACKUP_ERROR"
migration_count=$(psql --no-psqlrc --set=ON_ERROR_STOP=1 --tuples-only --no-align \
  --command='select count(*) from operations."__EFMigrationsHistory"') ||
  recovery_fail "$BACKUP_ERROR"
latest_migration=$(psql --no-psqlrc --set=ON_ERROR_STOP=1 --tuples-only --no-align \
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

pg_dump --format=custom --no-owner --no-privileges \
  --file="$partial_directory/database.dump" || recovery_fail "$BACKUP_ERROR"
chmod 600 "$partial_directory/database.dump" || recovery_fail "$BACKUP_ERROR"
pg_restore --list "$partial_directory/database.dump" >/dev/null 2>&1 ||
  recovery_fail "$BACKUP_ERROR"

cat > "$partial_directory/manifest.txt" <<EOF
format=legivum-postgresql-custom-v1
created_at=$created_at
postgres_server_version_num=$server_version
postgres_dump_major=$dump_major
migration_count=$migration_count
latest_migration=$latest_migration
legivum_image=$image_reference
EOF
chmod 600 "$partial_directory/manifest.txt" || recovery_fail "$BACKUP_ERROR"
(
  cd -- "$partial_directory"
  sha256sum database.dump manifest.txt > SHA256SUMS
  chmod 600 SHA256SUMS
) || recovery_fail "$BACKUP_ERROR"

recovery_validate_artifact "$partial_directory" "$BACKUP_ERROR"
mv -- "$partial_directory" "$final_directory" || recovery_fail "$BACKUP_ERROR"
partial_directory=
unset PGPASSWORD database_password
trap - 0 HUP INT TERM
printf 'Backup completed: %s\n' "$artifact_name"
