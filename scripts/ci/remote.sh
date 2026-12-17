#!/usr/bin/env bash
# Only called in trusted main jobs bound to the protected production environment.
set -euo pipefail
umask 077
: "${RUNNER_TEMP:?}" "${TAYE_DEPLOY_HOST:?}" "${TAYE_DEPLOY_PORT:?}" "${TAYE_DEPLOY_USER:?}" \
  "${TAYE_DEPLOY_PRIVATE_KEY:?}" "${TAYE_DEPLOY_KNOWN_HOSTS:?}"

[[ "$TAYE_DEPLOY_HOST" =~ ^[a-zA-Z0-9][a-zA-Z0-9.-]*$ ]]
[[ "$TAYE_DEPLOY_PORT" =~ ^[1-9][0-9]{0,4}$ ]] && (( TAYE_DEPLOY_PORT <= 65535 ))
[[ "$TAYE_DEPLOY_USER" =~ ^[a-z_][a-z0-9_-]*$ && "$TAYE_DEPLOY_USER" != root ]]

secrets_dir="$(mktemp -d "$RUNNER_TEMP/taye-ssh.XXXXXXXX")"
trap 'rm -f -- "$secrets_dir/key" "$secrets_dir/known_hosts"; rmdir -- "$secrets_dir"' EXIT
printf '%s\n' "$TAYE_DEPLOY_PRIVATE_KEY" > "$secrets_dir/key"
printf '%s\n' "$TAYE_DEPLOY_KNOWN_HOSTS" > "$secrets_dir/known_hosts"

remote() {
  ssh -F /dev/null -T -o BatchMode=yes -o StrictHostKeyChecking=yes -o IdentitiesOnly=yes \
    -o "UserKnownHostsFile=$secrets_dir/known_hosts" -o GlobalKnownHostsFile=/dev/null \
    -o ConnectTimeout=15 -p "$TAYE_DEPLOY_PORT" -i "$secrets_dir/key" \
    -- "$TAYE_DEPLOY_USER@$TAYE_DEPLOY_HOST" "$1"
}

case "${1:-}" in
  status)
    [[ "$#" == 1 ]]
    remote status < /dev/null
    ;;
  promote)
    [[ "$#" == 3 ]]
    target="$2"
    [[ "$target" == web || "$target" == api ]]
    [[ "${GITHUB_SHA:-}" =~ ^[0-9a-f]{40}$ && "${GITHUB_RUN_NUMBER:-}" =~ ^[1-9][0-9]*$ ]]
    archive="$3"
    [[ -f "$archive" && ! -L "$archive" && -f "$archive.sha256" && ! -L "$archive.sha256" ]]
    checksum="$(sha256sum -- "$archive")"
    checksum="${checksum%% *}"
    IFS=' ' read -r expected filename < "$archive.sha256"
    [[ "$checksum" == "$expected" && "$filename" == "taye-$target.zip" ]]
    remote "promote $target $GITHUB_SHA $checksum $GITHUB_RUN_NUMBER" < "$archive"
    ;;
  *)
    printf 'Expected status or promote.\n' >&2
    exit 2
    ;;
esac
