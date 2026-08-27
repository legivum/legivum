#!/usr/bin/env sh

# Shared fail-closed validation for Legivum PostgreSQL recovery artifacts.
# The caller selects the user-facing error because backup configuration and
# untrusted artifact failures have deliberately different stable messages.

recovery_fail() {
  printf '%s\n' "$1" >&2
  exit 1
}

recovery_is_absolute_path() {
  case "$1" in
    /*) return 0 ;;
    *) return 1 ;;
  esac
}

recovery_validate_artifact() {
  recovery_artifact_directory=$1
  recovery_failure_message=$2

  recovery_is_absolute_path "$recovery_artifact_directory" || recovery_fail "$recovery_failure_message"
  [ -d "$recovery_artifact_directory" ] || recovery_fail "$recovery_failure_message"
  [ ! -L "$recovery_artifact_directory" ] || recovery_fail "$recovery_failure_message"

  recovery_artifact_entry_count=0
  for recovery_artifact_entry in \
    "$recovery_artifact_directory"/* \
    "$recovery_artifact_directory"/.[!.]* \
    "$recovery_artifact_directory"/..?*
  do
    if [ ! -e "$recovery_artifact_entry" ] && [ ! -L "$recovery_artifact_entry" ]; then
      continue
    fi
    recovery_artifact_entry_count=$((recovery_artifact_entry_count + 1))
    recovery_artifact_entry_name=${recovery_artifact_entry##*/}
    case "$recovery_artifact_entry_name" in
      database.dump|manifest.txt|SHA256SUMS) ;;
      *) recovery_fail "$recovery_failure_message" ;;
    esac
    [ -f "$recovery_artifact_entry" ] || recovery_fail "$recovery_failure_message"
    [ ! -L "$recovery_artifact_entry" ] || recovery_fail "$recovery_failure_message"
  done
  [ "$recovery_artifact_entry_count" -eq 3 ] || recovery_fail "$recovery_failure_message"

  [ "$(wc -c < "$recovery_artifact_directory/manifest.txt")" -le 4096 ] ||
    recovery_fail "$recovery_failure_message"
  awk '
    NR == 1 { valid = ($0 == "format=legivum-postgresql-custom-v1"); next }
    NR == 2 { valid = valid && ($0 ~ /^created_at=[0-9]{4}-[0-9]{2}-[0-9]{2}T[0-9]{2}:[0-9]{2}:[0-9]{2}Z$/); next }
    NR == 3 { valid = valid && ($0 ~ /^postgres_server_version_num=[0-9]{5,6}$/); next }
    NR == 4 { valid = valid && ($0 ~ /^postgres_dump_major=[0-9]{1,2}$/); next }
    NR == 5 { valid = valid && ($0 ~ /^migration_count=[0-9]{1,10}$/); next }
    NR == 6 { valid = valid && ($0 ~ /^latest_migration=[0-9]{14}_[A-Za-z0-9_]{1,150}$/); next }
    NR == 7 {
      image = substr($0, length("legivum_image=") + 1)
      valid = valid && index($0, "legivum_image=") == 1 &&
        length(image) >= 1 && length(image) <= 256 &&
        substr(image, 1, 1) ~ /^[A-Za-z0-9]$/ &&
        image !~ /[^A-Za-z0-9._:@\/+\-]/
      next
    }
    { valid = 0 }
    END { exit !(NR == 7 && valid) }
  ' "$recovery_artifact_directory/manifest.txt" || recovery_fail "$recovery_failure_message"

  [ "$(wc -c < "$recovery_artifact_directory/SHA256SUMS")" -le 512 ] ||
    recovery_fail "$recovery_failure_message"
  [ "$(wc -l < "$recovery_artifact_directory/SHA256SUMS")" -eq 2 ] ||
    recovery_fail "$recovery_failure_message"
  sed -n '1p' "$recovery_artifact_directory/SHA256SUMS" |
    grep -Eq '^[0-9a-f]{64}  database[.]dump$' ||
    recovery_fail "$recovery_failure_message"
  sed -n '2p' "$recovery_artifact_directory/SHA256SUMS" |
    grep -Eq '^[0-9a-f]{64}  manifest[.]txt$' ||
    recovery_fail "$recovery_failure_message"

  (
    cd -- "$recovery_artifact_directory"
    sha256sum -c SHA256SUMS
  ) >/dev/null 2>&1 || recovery_fail "$recovery_failure_message"

  pg_restore --list "$recovery_artifact_directory/database.dump" >/dev/null 2>&1 ||
    recovery_fail "$recovery_failure_message"
}
