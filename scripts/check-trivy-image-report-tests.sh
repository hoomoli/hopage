#!/usr/bin/env bash
set -euo pipefail

repo_root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
checker="$repo_root/scripts/check-trivy-image-report.sh"
test_root="$(mktemp -d "${TMPDIR:-/tmp}/trivy-report-policy-tests.XXXXXX")"
trap 'rm -rf -- "$test_root"' EXIT

run_case() {
  local name="$1"
  local expected_exit="$2"
  local report="$test_root/$name.json"

  printf '%s\n' "$3" > "$report"
  set +e
  "$checker" "$report" > /dev/null 2>&1
  local actual_exit=$?
  set -e

  if [[ "$actual_exit" -ne "$expected_exit" ]]; then
    printf 'Case %s returned %s, expected %s.\n' "$name" "$actual_exit" "$expected_exit" >&2
    exit 1
  fi
}

run_case clean 0 '{"Results":[{"Vulnerabilities":[{"Severity":"MEDIUM"}],"Secrets":null}]}'
run_case secret 1 '{"Results":[{"Secrets":[{"RuleID":"fixture","Severity":"UNKNOWN"}]}]}'
run_case high_vulnerability 1 '{"Results":[{"Vulnerabilities":[{"VulnerabilityID":"CVE-FIXTURE","Severity":"HIGH"}]}]}'
run_case critical_vulnerability 1 '{"Results":[{"Vulnerabilities":[{"VulnerabilityID":"CVE-FIXTURE","Severity":"CRITICAL"}]}]}'
run_case malformed 1 '{"Results":{}}'

printf 'Trivy image report policy self-tests passed.\n'
