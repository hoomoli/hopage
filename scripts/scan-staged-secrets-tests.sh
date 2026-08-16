#!/usr/bin/env bash
set -euo pipefail

script_dir="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
scanner_script="$script_dir/scan-staged-secrets.sh"
test_root="$(mktemp -d "${TMPDIR:-/tmp}/staged-secret-tests.XXXXXX")"

cleanup() {
  rm -rf -- "$test_root"
}
trap cleanup EXIT

clean_repository="$test_root/clean"
mkdir "$clean_repository"
git -C "$clean_repository" init -q -b main
printf 'Open source project\n' > "$clean_repository/README.md"
git -C "$clean_repository" add README.md
(
  cd "$clean_repository"
  "$scanner_script"
)

secret_repository="$test_root/secret"
mkdir "$secret_repository"
git -C "$secret_repository" init -q -b main
printf 'token=%s%s\n' 'ghp_' 'A1b2C3d4E5f6G7h8I9j0K1l2M3n4O5p6Q7r8' > "$secret_repository/config.txt"
git -C "$secret_repository" add config.txt
if (
  cd "$secret_repository"
  "$scanner_script"
) >/dev/null 2>&1; then
  printf 'Expected a staged token to be rejected.\n' >&2
  exit 1
fi

printf 'Staged secret scanner self-tests passed.\n'
