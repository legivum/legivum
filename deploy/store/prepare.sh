#!/usr/bin/env sh
# SPDX-License-Identifier: AGPL-3.0-only
# First step of an installation from a home server's app store. Such a store has
# no secrets to give and no terminal, so this makes the folders and a random
# database password. It changes nothing that is already there.
set -eu

data=${LEGIVUM_DATA_ROOT:-/data}
tools=${LEGIVUM_TOOLS_SOURCE:-/app/store}
database_host=${LEGIVUM_DATABASE_HOST:-database}
application=1654 # the user of the Legivum image
postgres=70      # the user of the PostgreSQL image

fail() {
  printf 'Legivum could not be prepared: %s\n' "$1" >&2
  exit 1
}

[ -d "$data" ] || fail 'the data folder is missing.'
printf '%s\n' "$database_host" | grep -Eq '^[A-Za-z0-9][A-Za-z0-9_.-]{0,127}$' ||
  fail 'the name of the database is not valid.'

own_folder() {
  mkdir -p "$data/$1"
  chown "$2" "$data/$1"
  chmod "$3" "$data/$1"
}

own_folder system 0:0 0755
own_folder system/tools 0:0 0755
own_folder setup "$application:$application" 0755
own_folder keys "$application:$application" 0700
own_folder photos "$application:$application" 0750
own_folder photos/covers "$application:$application" 0750
own_folder backups "$application:$application" 0700
mkdir -p "$data/database" # PostgreSQL gives it the owner and rights it wants

for tool in artifact.sh backup.sh verify-artifact.sh backup-before-update.sh; do
  cp "$tools/$tool" "$data/system/tools/$tool"
  chmod 0755 "$data/system/tools/$tool"
done

password=$data/system/postgres-password
connection=$data/system/database-connection
if [ ! -s "$password" ] || [ ! -s "$connection" ]; then
  # A new password would lock everybody out of books that are already there.
  [ -z "$(ls -A "$data/database")" ] ||
    fail 'there is a database, but its password in the folder "system" is gone. Put that folder back from a copy.'
  umask 077
  secret=$(od -An -N32 -tx1 /dev/urandom | tr -d ' \n')
  [ "${#secret}" -eq 64 ] || fail 'no random password could be made.'
  printf '%s' "$secret" > "$password.new"
  printf 'Host=%s;Port=5432;Database=legivum;Username=legivum;Password=%s' \
    "$database_host" "$secret" > "$connection.new"
  chown "$postgres:$application" "$password.new"
  chown "$application:$application" "$connection.new"
  chmod 0440 "$password.new"
  chmod 0400 "$connection.new"
  mv "$password.new" "$password"
  mv "$connection.new" "$connection"
fi

printf 'Legivum is prepared.\n'
