#!/usr/bin/env bash
set -euo pipefail

repo_root="$(git rev-parse --show-toplevel)"
cd "$repo_root"

shopt -s nocasematch
failed=0

check_path() {
  local path="$1"
  local name="${path##*/}"

  case "$name" in
    .env.example|.env.sample|.env.template)
      return
      ;;
  esac

  case "$name" in
    .env|.env.*|services.json|*.db|*.db-wal|*.db-shm|*.db-journal|*.sqlite|*.sqlite3|\
    *.pem|*.key|*.p8|*.p12|*.pfx|*.snk|*.jks|*.keystore|*.kdbx|\
    *.mobileprovision|.npmrc|.pypirc|.netrc|secrets.json|credentials.json|\
    client_secret*.json|appsettings.*.local.json)
      printf 'Refusing sensitive file candidate: %s\n' "$path" >&2
      failed=1
      ;;
  esac

  shopt -u nocasematch
  case "$path" in
    backups/*|*/backups/*)
      printf 'Refusing backup artifact: %s\n' "$path" >&2
      failed=1
      ;;
  esac
  shopt -s nocasematch
}

while IFS= read -r -d '' path; do
  check_path "$path"
done < <(git ls-files -z --cached --others --exclude-standard)

while IFS= read -r -d '' path; do
  if [[ -n "$path" ]]; then
    check_path "$path"
  fi
done < <(git log --all --name-only --pretty=format: -z)

if (( failed )); then
  printf 'Move secrets to runtime environment variables or the deployment secret store.\n' >&2
  exit 1
fi
