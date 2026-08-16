#!/usr/bin/env bash
set -euo pipefail

if [[ $# -ne 1 ]]; then
  printf 'Usage: %s <trivy-json-report>\n' "${0##*/}" >&2
  exit 2
fi

report="$1"
if ! jq -e '(.Results | type) == "array"' "$report" > /dev/null 2>&1; then
  printf 'Trivy image report is missing a Results array.\n' >&2
  exit 1
fi

findings="$({
  jq -r '
    .Results[]? |
    ((.Secrets // [])[]? |
      "secret \(.RuleID // .Category // "unknown")"),
    ((.Vulnerabilities // [])[]? |
      select(.Severity == "HIGH" or .Severity == "CRITICAL") |
      "\(.Severity | ascii_downcase) vulnerability \(.VulnerabilityID // "unknown")")
  ' "$report"
} 2>/dev/null)" || {
  printf 'Unable to parse Trivy image report.\n' >&2
  exit 1
}

if [[ -n "$findings" ]]; then
  printf 'Trivy image policy rejected the report:\n%s\n' "$findings" >&2
  exit 1
fi

printf 'Trivy image policy check passed.\n'
