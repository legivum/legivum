#!/usr/bin/env bash
# Manage a disposable Legivum review stack that never touches other stacks.
#
# Usage: review-stack.sh build|up|setup-link|status|down|reset
#
# Environment (all optional):
#   LEGIVUM_REVIEW_PROJECT  compose project name   (default: legivum-uireview)
#   LEGIVUM_REVIEW_PORT     loopback HTTP port      (default: 8091)
#   LEGIVUM_REVIEW_IMAGE    image tag to build/run  (default: legivum:ui-review)
#   LEGIVUM_REVIEW_HOME     config + secrets root   (default: ~/.cache/legivum-review)
set -euo pipefail

project="${LEGIVUM_REVIEW_PROJECT:-legivum-uireview}"
port="${LEGIVUM_REVIEW_PORT:-8091}"
image="${LEGIVUM_REVIEW_IMAGE:-legivum:ui-review}"
state="${LEGIVUM_REVIEW_HOME:-${HOME}/.cache/legivum-review}/${project}"
root="$(git -C "$(dirname "$0")" rev-parse --show-toplevel)"

# compose.yaml declares `name: legivum`, which is the project that holds real
# local data. Only a project explicitly named as a review stack may be used.
case "$project" in
  *review*) ;;
  *)
    echo "Refusing project '$project': the name must contain 'review'." >&2
    exit 2
    ;;
esac

compose() {
  docker compose -p "$project" --env-file "$state/.env" -f "$root/compose.yaml" "$@"
}

ensure_config() {
  mkdir -p "$state/secrets" "$state/backups"
  chmod 0700 "$state/secrets"
  # Secrets must stay stable for the lifetime of the database volume, which is
  # initialised with this password. Generate them only once.
  if [ ! -s "$state/secrets/postgres-password" ]; then
    openssl rand -hex 32 > "$state/secrets/postgres-password"
    local password
    password="$(tr -d '\r\n' < "$state/secrets/postgres-password")"
    printf 'Host=database;Port=5432;Database=legivum;Username=legivum;Password=%s' \
      "$password" > "$state/secrets/database-connection"
    chmod 0644 "$state/secrets/postgres-password" "$state/secrets/database-connection"
  fi
  sed -e "s|^LEGIVUM_IMAGE=.*|LEGIVUM_IMAGE=$image|" \
      -e "s|^LEGIVUM_APP_PORT=.*|LEGIVUM_APP_PORT=$port|" \
      -e "s|^LEGIVUM_ORIGIN=.*|LEGIVUM_ORIGIN=http://127.0.0.1:$port|" \
      -e "s|=./secrets/|=$state/secrets/|" \
      -e "s|^LEGIVUM_BACKUP_DIRECTORY=.*|LEGIVUM_BACKUP_DIRECTORY=$state/backups|" \
      -e "s|^LEGIVUM_RECOVERY_UID=.*|LEGIVUM_RECOVERY_UID=$(id -u)|" \
      -e "s|^LEGIVUM_RECOVERY_GID=.*|LEGIVUM_RECOVERY_GID=$(id -g)|" \
      "$root/.env.example" > "$state/.env"
  # The review stack is loopback-only, so the Android app can sign in over USB
  # (adb reverse) through the Host's explicit loopback OAuth seam.
  echo "LEGIVUM_ALLOW_INSECURE_LOOPBACK_OAUTH=true" >> "$state/.env"
}

assert_isolated() {
  local resolved
  resolved="$(compose config 2>/dev/null | sed -n 's/^name: //p' | head -1)"
  if [ "$resolved" != "$project" ]; then
    echo "Compose resolved project '$resolved', expected '$project'. Stopping." >&2
    exit 3
  fi
}

case "${1:-}" in
  build)
    docker build --target runtime --tag "$image" "$root"
    ;;
  up)
    ensure_config
    assert_isolated
    # Recreate so moved secret files and a rebuilt image always take effect.
    compose up --detach --wait --force-recreate
    curl --fail --silent "http://127.0.0.1:$port/health/ready" >/dev/null
    echo "ready http://127.0.0.1:$port"
    ;;
  setup-link)
    ensure_config
    compose run --rm admin setup-link 2>/dev/null \
      | grep -Eo 'https?://[^[:space:]]+/setup#token=[^[:space:]]+' | tail -1
    ;;
  status)
    ensure_config
    compose ps --all
    ;;
  down)
    ensure_config
    compose down
    ;;
  reset)
    ensure_config
    assert_isolated
    compose down --volumes
    ;;
  *)
    sed -n '2,11p' "$0" >&2
    exit 64
    ;;
esac
