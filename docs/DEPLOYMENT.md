# Deployment Guide

Hopage is designed to run as one container and one origin. ASP.NET Core serves the React application, API, OAuth callbacks, and health endpoint. Runtime data is stored under `/data`.

## Production Image

Use an image tagged with a full commit SHA, or pin the registry digest for a fully immutable deployment:

```bash
export HOPAGE_IMAGE=ghcr.io/hoomoli/hopage:sha-<full-commit-sha>
docker compose config --quiet
docker compose up -d --pull always --no-build
```

Pushes publish amd64 images automatically. The current `main` HEAD is published as amd64-only `latest` and `edge`, with `sha-<full-commit-sha>` as the immutable tag family. ARM64 images are built only through the Actions **Run workflow** control on the native `ubuntu-24.04-arm` runner; they use the separate `latest-arm64` and `sha-<full-commit-sha>-arm64` tag family. The two architectures are never combined into one manifest.

These floating tags are convenient for evaluation, but production deployments should continue to pin the matching architecture's full commit SHA or digest. Stale runs and runs that cannot verify the current GitHub ref publish only their architecture-specific SHA tag; version-tag workflows publish amd64 and do not update `latest` or `edge`.

After the final architecture-specific tags are published, the workflow resolves the SHA tag's GHCR digest and attaches GitHub/Sigstore build provenance to that exact digest. This happens after Trivy scanning and does not rebuild the image. Verify the provenance against the source repository with GitHub CLI:

```bash
gh attestation verify \
  oci://ghcr.io/hoomoli/hopage:sha-<full-commit-sha> \
  --repo hoomoli/hopage
```

Public-repository attestations are recorded in Sigstore's public transparency log. They establish the claimed workflow origin and digest binding, not that the image is vulnerability-free or appropriate for a particular environment.

`docker compose config --quiet` validates the configuration without printing expanded credentials. `--no-build` prevents a failed pull from silently falling back to a source build on the deployment host.

The default address is `http://127.0.0.1:8080`. Set `HOPAGE_BIND_ADDRESS=0.0.0.0` only when direct network exposure is intentional and protected by the host firewall.

## Initial Administrator Setup

Before a local administrator exists, the application exposes only the SPA, `/health`, `/api/setup/status`, and `/api/setup`. Dashboard and OAuth endpoints remain unavailable.

The setup endpoint has no pre-shared secret. Keep a new or upgraded instance isolated from untrusted networks, create the administrator through a trusted local connection or tunnel, verify login, and only then enable the public reverse proxy. The administrator password must contain 12 to 128 characters and is stored as a password hash in SQLite.

An upgraded database without a `local_administrator` row enters the same setup gate. Back up `/data` before upgrading.

## Persistent Data

Compose uses the `hopage-data` named volume by default. It contains:

- `/data/hopage.db`, including dashboard data and the administrator password hash
- SQLite journal sidecars created during writes or recovery
- `/data/keys`, the ASP.NET Core Data Protection key ring
- an optional `/data/services.json` source used for one-time legacy import

Back up the complete volume while writes are stopped. Treat every volume backup as credential-bearing sensitive data, restrict its permissions, encrypt off-host copies, and test restoration into a new volume. Do not run `docker compose down -v` unless permanent deletion of the database and login keys is intended.

For an existing bind mount, set `HOPAGE_DATA_SOURCE` to the host path and ensure UID/GID `1654` owns it:

```bash
sudo install -d -o 1654 -g 1654 -m 0700 /srv/hopage/data
export HOPAGE_DATA_SOURCE=/srv/hopage/data
```

SQLite supports a single application writer. Do not attach the same volume to multiple Hopage instances.

## Configuration and Secrets

Copy `.env.example` to an ignored `.env` file for local use, or configure equivalent values in the deployment platform's secret store. Never commit real values.

OAuth providers are enabled only when their required configuration is complete. Callback paths are:

```text
/signin-authentik
/signin-google
/signin-github
```

Use the public HTTPS origin in each provider's redirect URI. Login cookies have a fixed eight-hour lifetime.

`AUTHENTIK_ALLOW_INSECURE_HTTP` defaults to `false`. Keep that default for production. An isolated, trusted LAN that intentionally serves the Hopage browser origin over plain HTTP may set it to `true`; this switches only the Authentik handler to query response mode and HTTP-compatible correlation/nonce cookies. It does not relax HTTPS metadata validation. On plain HTTP, the final application session cookie has no transport encryption and can be stolen by anyone able to observe the network. The one-time callback code and state also appear in the URL query, so proxy access logs should not retain full query strings. Use this mode only when that risk is explicitly accepted, and register the exact HTTP origin plus `/signin-authentik` as the provider redirect URI.

S3-compatible archive backups require `S3_ENDPOINT`, `S3_BUCKET`, `S3_REGION`, `S3_ACCESS_KEY_ID`, and `S3_SECRET_ACCESS_KEY`. Use HTTPS, least-privilege credentials, bucket versioning, server-side encryption, and an independent retention policy. Application archives do not include administrator credentials or Data Protection keys, so they do not replace volume backups.

## Reverse Proxy

Keep `TRUST_FORWARDED_HEADERS=false` unless Hopage runs behind a trusted proxy. When it is enabled, configure at least one explicit address or network in `FORWARDED_HEADERS_KNOWN_PROXIES` or `FORWARDED_HEADERS_KNOWN_NETWORKS`. Never trust forwarded headers from arbitrary sources.

The proxy must preserve the original scheme and host, pass Web requests to port `8080`, and allow the OAuth callback paths. Keep Hopage bound to loopback when the proxy runs on the same host.

Hopage emits its browser security headers itself and disables the Kestrel server banner. Preserve those response headers at the proxy. The application deliberately does not emit HSTS because it can also serve direct HTTP and only the TLS terminator can know that the public origin is HTTPS-only. After confirming that the public origin is permanently HTTPS-only, configure HSTS at that proxy; for Nginx, a conservative starting point is:

```nginx
add_header Strict-Transport-Security "max-age=31536000" always;
```

## Health and Upgrade Checks

The container health check requests `/health`. After an upgrade, verify:

```bash
docker compose ps
curl --fail --silent --show-error http://127.0.0.1:8080/health
```

Also verify administrator login, anonymous read-only access, an enabled OAuth provider, and a backup restore in a non-production volume before relying on the new version.

To roll back, stop writes and restore both the previously pinned image and a compatible `/data` backup. Image rollback alone cannot reverse a data migration.
