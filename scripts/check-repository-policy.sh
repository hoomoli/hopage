#!/usr/bin/env bash
set -euo pipefail

repo_root="$(git rev-parse --show-toplevel)"
cd "$repo_root"

failed=0

while IFS= read -r -d '' tracked_file; do
  if ! printf '%s' "$tracked_file" | LC_ALL=C grep -q '^[ -~]*$'; then
    printf 'Refusing non-ASCII or control characters in filename: %q\n' "$tracked_file" >&2
    failed=1
  fi

  case "$tracked_file" in
    AGENT.md|AGENTS.md|AI_PROJECT_GUIDE.md|CLAUDE.md|CODEX.md|GEMINI.md|HANDOFF.md|DEPLOYMENT.md|*.zh-CN.md|\
    .agents/*|.baoyu-skills/*|.claude/*|.codex/*|.gemini/*|.superpowers/*|docs/superpowers/*)
      printf 'Refusing local-only maintenance or agent material: %s\n' "$tracked_file" >&2
      failed=1
      ;;
    .DS_Store|*/.DS_Store|bin/*|*/bin/*|obj/*|*/obj/*|dist/*|*/dist/*|node_modules/*|*/node_modules/*|\
    coverage/*|*/coverage/*|TestResults/*|*/TestResults/*|playwright-report/*|*/playwright-report/*|\
    test-results/*|*/test-results/*)
      printf 'Refusing generated artifact: %s\n' "$tracked_file" >&2
      failed=1
      ;;
  esac
done < <(git ls-files -z)

set +e
chinese_files="$(git grep --cached -l -I -P '(*UTF)[\x{3400}-\x{4DBF}\x{4E00}-\x{9FFF}\x{F900}-\x{FAFF}\x{20000}-\x{2FFFF}]' -- . 2>&1)"
grep_exit=$?
set -e

if (( grep_exit == 0 )); then
  while IFS= read -r matched_file; do
    printf 'Refusing Chinese content: %s\n' "$matched_file" >&2
  done <<< "$chinese_files"
  failed=1
elif (( grep_exit != 1 )); then
  printf 'Unable to scan repository content for Chinese characters:\n%s\n' "$chinese_files" >&2
  exit 2
fi

if (( failed )); then
  printf 'Keep local material ignored and use English-only public files.\n' >&2
  exit 1
fi
