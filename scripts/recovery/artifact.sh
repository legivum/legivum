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

  [ -f "$recovery_artifact_directory/manifest.txt" ] &&
    [ ! -L "$recovery_artifact_directory/manifest.txt" ] ||
    recovery_fail "$recovery_failure_message"
  recovery_format=$(sed -n '1p' "$recovery_artifact_directory/manifest.txt")
  if [ "$recovery_format" = 'format=legivum-postgresql-media-v2' ]; then
    recovery_validate_media_artifact "$recovery_artifact_directory" "$recovery_failure_message"
    return
  fi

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

recovery_validate_media_artifact() {
  media_artifact=$1
  media_error=$2
  media_entries=0
  for media_entry in "$media_artifact"/* "$media_artifact"/.[!.]* "$media_artifact"/..?*
  do
    if [ ! -e "$media_entry" ] && [ ! -L "$media_entry" ]; then continue; fi
    media_entries=$((media_entries + 1))
    [ ! -L "$media_entry" ] || recovery_fail "$media_error"
    case ${media_entry##*/} in
      database.dump|manifest.txt|SHA256SUMS|objects.txt)
        [ -f "$media_entry" ] || recovery_fail "$media_error" ;;
      objects) [ -d "$media_entry" ] || recovery_fail "$media_error" ;;
      *) recovery_fail "$media_error" ;;
    esac
  done
  [ "$media_entries" -eq 5 ] || recovery_fail "$media_error"
  [ "$(wc -c < "$media_artifact/manifest.txt")" -le 4096 ] || recovery_fail "$media_error"
  awk '
    NR == 1 { valid = $0 == "format=legivum-postgresql-media-v2"; next }
    NR == 2 { valid = valid && $0 ~ /^created_at=[0-9]{4}-[0-9]{2}-[0-9]{2}T[0-9]{2}:[0-9]{2}:[0-9]{2}Z$/; next }
    NR == 3 { valid = valid && $0 ~ /^postgres_server_version_num=[0-9]{5,6}$/; next }
    NR == 4 { valid = valid && $0 ~ /^postgres_dump_major=[0-9]{1,2}$/; next }
    NR == 5 { valid = valid && $0 ~ /^migration_count=[0-9]{1,10}$/; next }
    NR == 6 { valid = valid && $0 ~ /^latest_migration=[0-9]{14}_[A-Za-z0-9_]{1,150}$/; next }
    NR == 7 {
      image = substr($0, length("legivum_image=") + 1)
      valid = valid && index($0, "legivum_image=") == 1 &&
        length(image) >= 1 && length(image) <= 256 &&
        substr(image, 1, 1) ~ /^[A-Za-z0-9]$/ && image !~ /[^A-Za-z0-9._:@\/+\-]/
      next
    }
    NR == 8 { valid = valid && $0 ~ /^object_count=[0-9]{1,6}$/; next }
    NR == 9 { valid = valid && $0 ~ /^object_bytes=[0-9]{1,11}$/; next }
    { valid = 0 }
    END { exit !(NR == 9 && valid) }
  ' "$media_artifact/manifest.txt" || recovery_fail "$media_error"
  [ "$(wc -c < "$media_artifact/SHA256SUMS")" -le 768 ] || recovery_fail "$media_error"
  [ "$(wc -l < "$media_artifact/SHA256SUMS")" -eq 3 ] || recovery_fail "$media_error"
  sed -n '1p' "$media_artifact/SHA256SUMS" | grep -Eq '^[0-9a-f]{64}  database[.]dump$' || recovery_fail "$media_error"
  sed -n '2p' "$media_artifact/SHA256SUMS" | grep -Eq '^[0-9a-f]{64}  manifest[.]txt$' || recovery_fail "$media_error"
  sed -n '3p' "$media_artifact/SHA256SUMS" | grep -Eq '^[0-9a-f]{64}  objects[.]txt$' || recovery_fail "$media_error"
  ( cd -- "$media_artifact" && sha256sum -c SHA256SUMS ) >/dev/null 2>&1 || recovery_fail "$media_error"
  pg_restore --list "$media_artifact/database.dump" >/dev/null 2>&1 || recovery_fail "$media_error"

  [ "$(wc -c < "$media_artifact/objects.txt")" -le 11000000 ] || recovery_fail "$media_error"
  media_expected_count=$(sed -n '8s/^object_count=//p' "$media_artifact/manifest.txt")
  media_expected_bytes=$(sed -n '9s/^object_bytes=//p' "$media_artifact/manifest.txt")
  media_actual_count=0
  media_actual_bytes=0
  media_previous=
  # read can deliver an unterminated final row and still return failure. Keep
  # the whole row until validation so neither data nor whitespace is skipped.
  while IFS= read -r media_row || [ -n "$media_row" ]
  do
    printf '%s\n' "$media_row" | grep -Eq '^[0-9a-f]{32}[.]jpg [0-9a-f]{64} [1-9][0-9]{0,6}$' || recovery_fail "$media_error"
    media_name=${media_row%% *}
    media_fields=${media_row#* }
    media_sha=${media_fields%% *}
    media_size=${media_fields#* }
    [ "$media_size" -le 1048576 ] && [ "$media_name" \> "$media_previous" ] || recovery_fail "$media_error"
    media_file="$media_artifact/objects/$media_name"
    [ -f "$media_file" ] && [ ! -L "$media_file" ] || recovery_fail "$media_error"
    [ "$(wc -c < "$media_file")" -eq "$media_size" ] || recovery_fail "$media_error"
    media_actual_sha=$(sha256sum "$media_file" | awk '{ print $1 }') || recovery_fail "$media_error"
    [ "$media_actual_sha" = "$media_sha" ] || recovery_fail "$media_error"
    media_actual_count=$((media_actual_count + 1))
    media_actual_bytes=$((media_actual_bytes + media_size))
    [ "$media_actual_count" -le 100000 ] && [ "$media_actual_bytes" -le 1073741824 ] || recovery_fail "$media_error"
    media_previous=$media_name
  done < "$media_artifact/objects.txt"
  [ "$media_actual_count" -eq "$media_expected_count" ] &&
    [ "$media_actual_bytes" -eq "$media_expected_bytes" ] || recovery_fail "$media_error"
  media_disk_count=0
  for media_file in "$media_artifact/objects"/* "$media_artifact/objects"/.[!.]* "$media_artifact/objects"/..?*
  do
    if [ ! -e "$media_file" ] && [ ! -L "$media_file" ]; then continue; fi
    [ -f "$media_file" ] && [ ! -L "$media_file" ] || recovery_fail "$media_error"
    media_disk_count=$((media_disk_count + 1))
  done
  [ "$media_disk_count" -eq "$media_actual_count" ] || recovery_fail "$media_error"
}
