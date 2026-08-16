#!/usr/bin/env bash
set -euo pipefail

script_dir="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
policy_script="$script_dir/check-repository-policy.sh"
test_root="$(mktemp -d "${TMPDIR:-/tmp}/repository-policy-tests.XXXXXX")"

cleanup() {
  rm -rf -- "$test_root"
}
trap cleanup EXIT

create_repository() {
  local name="$1"
  local repository="$test_root/$name"

  mkdir "$repository"
  git -C "$repository" init -q -b main
  printf '%s\n' "$repository"
}

clean_repository="$(create_repository clean)"
printf 'Open source project\n' > "$clean_repository/README.md"
git -C "$clean_repository" add README.md
(
  cd "$clean_repository"
  "$policy_script"
)

chinese_repository="$(create_repository chinese-content)"
printf '\344\270\255\n' > "$chinese_repository/content.txt"
git -C "$chinese_repository" add content.txt
if (
  cd "$chinese_repository"
  "$policy_script"
) >/dev/null 2>&1; then
  printf 'Expected Chinese content to be rejected.\n' >&2
  exit 1
fi

maintenance_repository="$(create_repository maintenance-path)"
printf 'Local handoff notes\n' > "$maintenance_repository/HANDOFF.md"
git -C "$maintenance_repository" add HANDOFF.md
if (
  cd "$maintenance_repository"
  "$policy_script"
) >/dev/null 2>&1; then
  printf 'Expected local maintenance material to be rejected.\n' >&2
  exit 1
fi

filename_repository="$(create_repository non-ascii-filename)"
non_ascii_name="$(printf 'caf\303\251.txt')"
printf 'ASCII content\n' > "$filename_repository/$non_ascii_name"
git -C "$filename_repository" add "$non_ascii_name"
if (
  cd "$filename_repository"
  "$policy_script"
) >/dev/null 2>&1; then
  printf 'Expected a non-ASCII filename to be rejected.\n' >&2
  exit 1
fi

printf 'Repository policy self-tests passed.\n'
