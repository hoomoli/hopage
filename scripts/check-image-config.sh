#!/usr/bin/env bash
set -euo pipefail

if (( $# == 0 )); then
  printf 'Usage: %s IMAGE [IMAGE...]\n' "$0" >&2
  exit 2
fi

# Runtime credentials must be injected by Compose or the deployment platform, never baked into image ENV.
sensitive_names='^(AUTHENTIK_CLIENT_SECRET|GOOGLE_CLIENT_SECRET|GITHUB_CLIENT_SECRET|S3_ACCESS_KEY_ID|S3_SECRET_ACCESS_KEY|S3_SESSION_TOKEN|GHCR_TOKEN|DATABASE_URL|CONNECTION_STRING)='
expected_license='Apache-2.0'
failed=0

for image in "$@"; do
  config="$(docker image inspect "$image" --format '{{json .Config}}')"
  matches="$(
    jq -r --arg pattern "$sensitive_names" \
      '.Env[]? | select(test($pattern; "i")) | split("=")[0]' <<< "$config"
  )"

  if [[ -n "$matches" ]]; then
    while IFS= read -r name; do
      printf 'Image %s contains forbidden environment variable %s.\n' "$image" "$name" >&2
      done <<< "$matches"
    failed=1
  fi

  actual_license="$(
    jq -r '.Labels["org.opencontainers.image.licenses"] // empty' <<< "$config"
  )"
  if [[ "$actual_license" != "$expected_license" ]]; then
    printf 'Image %s has OCI license %s; expected %s.\n' \
      "$image" "${actual_license:-<missing>}" "$expected_license" >&2
    failed=1
  fi
done

exit "$failed"
