# Hopage

Hopage is a self-hosted navigation dashboard for home labs and small teams. The React SPA and .NET 10 API are packaged in a single container. A unique local administrator owns the default configuration, OAuth/OIDC providers such as Authentik sign in regular users, and SQLite stores the local administrator credential record and dashboard configurations.

- [Deployment guide](docs/DEPLOYMENT.md)
- [HTTP API reference](docs/API.md)
- [Contributing guide](CONTRIBUTING.md)
- [Security policy](SECURITY.md)

## Usage Model

- On first start, the application is locked until a unique local administrator account is created.
- After setup, anonymous users have read-only access to the default configuration maintained by that administrator.
- Signing in does not create personal data. When a user makes their first successful change, the backend copies the current default configuration and applies the change within a SQLite transaction.
- Once a personal configuration exists, the user has full create, read, update, and delete control over its services. Deleting every website still leaves an empty personal configuration in place.
- “Restore default” deletes the personal configuration, after which the latest default configuration is read again.
- The local administrator still has an independent personal configuration and modifies the global default only after explicitly entering “Manage default.”
- Only the local administrator can change a dashboard title. The pencil beside the sidebar brand edits the currently selected personal or default target without requiring edit mode.
- Authentik, Google, and GitHub identities are always regular users; provider groups and roles cannot grant default-configuration access.

## Features

- Service names and HTTP(S) URLs are required; groups, descriptions, icon text, tags, and uploaded icons are optional. The editor offers existing groups for selection while keeping the Group field open to new names, and accepts a host or IP address without a scheme and adds `http://` before saving.
- PNG, JPEG, WebP, and GIF icons, limited to 1 MiB after decoding. Uploaded transparent icons are fitted without cropping, and services without an icon use a label derived from their name.
- Optional group sections, sidebar group drag ordering and service drag ordering in edit mode, dashboard-wide Custom/Name/Recent sorting, group filtering, full-text search, and live HTTP(S) reachability probes. View preferences and recent-use timestamps stay in the current browser; custom order is stored with the dashboard.
- Browser bookmark HTML import and export. An imported group is skipped only when its name and complete set of link names and URLs already match an existing group; otherwise the whole group is imported.
- English, light and dark themes, and a mobile sidebar.
- A local administrator login plus Authentik, Google, and GitHub authentication adapters for regular users. The toolbar shows the current username and administrator or regular-user role, and only the administrator sees the site-name pencil beside the sidebar brand.
- Full archive backups to S3-compatible object storage, including the default configuration and every personal configuration.
- Single-container, same-origin deployment, with SQLite and Data Protection keys stored in the same persistent volume.
- Custom services in personal configurations probe public addresses only by default. Services in the default configuration, and personal copies with exactly matching IDs and URLs, may probe private addresses.
- Each configuration is limited to 256 services and 8 MiB. The entire workspace is limited to 40 MiB and 1000 personal configurations. A single bookmark import is limited to 5 MiB and 1024 valid link candidates, and the result remains subject to the 256-service limit. Archives are limited to 50 MiB.

## Local Development

Requires .NET 10 and Node.js 20.19, 22.12, or later.

Start the API:

```bash
dotnet run --project server/Hopage.Api/Hopage.Api.csproj
```

Start the frontend:

```bash
cd client
npm ci
npm run dev
```

Default endpoints:

- Frontend: http://127.0.0.1:5173
- API: http://localhost:5088
- Health check: http://localhost:5088/health

During local development, Vite proxies `/api`, `/health`, and `/signin-*` to the API. The production build does not require a frontend API URL setting.

Default local SQLite path:

```text
server/Hopage.Api/Data/navigation.db
```

If the database does not yet contain a default configuration and the following current versioned JSON document exists, the application imports it once at startup:

```text
server/Hopage.Api/Data/services.json
```

If the file does not exist, the application creates an empty default configuration. After either configuration has been stored in the database, the legacy file is no longer read or dual-written. The runtime no longer includes a compatibility path for the legacy array format.

Service metadata uses the `group` JSON property. The former `category` property is not migrated or accepted as an alias; startup normalization discards existing category values. Rename stored or archived `category` properties to `group` before upgrading if those values must be retained.

Open the application immediately after its first start and create the local administrator. Until this setup succeeds, dashboard and OAuth APIs remain locked. The password must contain 12 to 128 characters and is stored only as a password hash in SQLite.

An upgraded database without a `local_administrator` row enters the same setup gate even when dashboard data already exists. Back up `/data`, isolate the public entry point, create the administrator through a trusted channel, and only then restore public access.

## Authentik

Minimum configuration:

```text
AUTH_PROVIDERS=authentik
AUTHENTIK_ISSUER=https://auth.example.com/application/o/hopage/
AUTHENTIK_CLIENT_ID=...
AUTHENTIK_CLIENT_SECRET=...
AUTHENTIK_ALLOW_INSECURE_HTTP=false
TRUST_FORWARDED_HEADERS=true
FORWARDED_HEADERS_KNOWN_PROXIES=<reverse proxy IP>
```

Authentik provider:

- Client type: Confidential
- Flow: Authorization Code
- PKCE: S256
- Scopes: `openid profile`
- Redirect URI: `https://nav.example.com/signin-authentik`

The application uses the OIDC `issuer + subject` pair as the identity key for personal configurations. It does not use email addresses or usernames, and Authentik groups never grant administrator access.

Keep `AUTHENTIK_ALLOW_INSECURE_HTTP=false` and use an HTTPS Hopage origin in production. Only an isolated, trusted LAN that intentionally exposes Hopage over plain HTTP may set it to `true`. The opt-in changes the Authentik callback to query response mode and permits its temporary correlation and nonce cookies on the HTTP origin. The final application session cookie is then also transmitted without transport encryption and can be stolen by anyone able to observe that network. Keep `AUTHENTIK_REQUIRE_HTTPS_METADATA=true` when the Authentik issuer is HTTPS; it controls provider metadata independently. The provider redirect URI must exactly match the real origin, including `/signin-authentik`.

Login cookies expire after a fixed 8 hours and do not use sliding expiration. Every authenticated `/api` write request must include an `Origin` or `Referer` matching the current site's origin. When `TRUST_FORWARDED_HEADERS=true`, trusted proxy IP addresses or CIDR networks must also be configured; forwarded headers from arbitrary sources must never be trusted.

## API Overview

Public endpoints:

```text
GET  /health
GET  /api/setup/status
POST /api/setup
GET  /api/config
GET  /api/auth/me
POST /api/auth/local/login
GET  /api/auth/login/{provider}
POST /api/auth/logout
GET  /api/dashboard
```

Before the local administrator exists, only `/health`, the SPA, `/api/setup/status`, and `/api/setup` are available. Setup and local login require a same-origin browser request and are rate-limited.

Personal service configuration for signed-in users:

```text
POST   /api/dashboard/services
PUT    /api/dashboard/services/{id}
DELETE /api/dashboard/services/{id}
PUT    /api/dashboard/layout
POST   /api/dashboard/bookmarks/import
GET    /api/dashboard/bookmarks/export
POST   /api/dashboard/reset
```

The local administrator can additionally change the title of its personal target:

```text
PUT /api/dashboard/settings
```

Administrator default configuration:

```text
GET    /api/admin/dashboard
PUT    /api/admin/dashboard/settings
POST   /api/admin/dashboard/services
PUT    /api/admin/dashboard/services/{id}
DELETE /api/admin/dashboard/services/{id}
PUT    /api/admin/dashboard/layout
POST   /api/admin/dashboard/bookmarks/import
GET    /api/admin/dashboard/bookmarks/export
POST   /api/admin/dashboard/backup
POST   /api/admin/dashboard/backup/restore
```

See [the HTTP API reference](docs/API.md) for authentication, request bodies, response examples, access rules, and failure semantics.

## CI/CD Container Images

The GitHub Actions workflow [`.github/workflows/container.yml`](.github/workflows/container.yml) scans the complete Git history and sensitive filenames first, then runs backend verification, .NET formatting, frontend verification, and the event-specific container build concurrently:

| Event | Result |
| --- | --- |
| Pull Request | Runs Gitleaks, verifies the source, builds `linux/amd64`, and scans the final archive for secrets and fixable HIGH/CRITICAL vulnerabilities without pushing |
| Push to `main` | Builds and scans `linux/amd64`, then publishes amd64-only `latest`, `edge`, and `sha-<full commit SHA>` |
| Version tag `v1.2.3` | Builds and scans `linux/amd64`, then publishes amd64-only `1.2.3` and the full SHA tag |
| Manual **Run workflow** | Runs only the native `ubuntu-24.04-arm` release path and publishes `sha-<full commit SHA>-arm64`; the current `main` HEAD also publishes `latest-arm64` |

The automatic amd64 and manual arm64 tag families are independent and are never combined into a multi-platform manifest. Before publishing, the workflow retrieves the current ref state from GitHub again. Only the current `main` HEAD may update `latest`, `edge`, or `latest-arm64`, and a semver tag may publish the amd64 full version only while it still points to the commit being built. Pre-release versions likewise publish only the amd64 full version and SHA and do not update floating tags. If the GitHub API cannot prove the current state, only the matching architecture's SHA tag is published. The workflow deliberately does not generate `MAJOR.MINOR` tags.

Publishing also retains a run-scoped `build-<SHA>-<run id>-<attempt>-amd64` or `-arm64` candidate for the path that ran. Deployments should use the corresponding final tag above or an image digest. The unsuffixed tags are amd64-only; ARM64 deployments must use `latest-arm64`, `sha-<SHA>-arm64`, or their digest.

Build and scan jobs have read-only permissions. Each final image archive is analyzed once for both secrets and vulnerabilities; the report policy rejects every secret and every fixable HIGH/CRITICAL vulnerability. A candidate publisher cannot start until the complete-history scan, backend verification, .NET formatting, frontend verification, and its matching architecture build all succeed. Each 1-day artifact contains only one scanned tar archive and its checksum; no executable repository script crosses into a registry-write job. The matching candidate publisher verifies the allowlisted files and pushes one run-scoped image, the read-only tag-selection job checks the current GitHub ref, and the final publisher validates those outputs before assigning architecture-specific tags. Registry-write jobs neither check out nor execute repository source. Rerunning only failed jobs degrades stale tag selections to the matching SHA tag.

Container build jobs load the image into the ephemeral runner's local Docker store, export it with `docker image save`, and scan that archive before the image artifact is uploaded. This keeps the runner-provided Docker driver on the native architecture and avoids creating a redundant isolated Buildx builder. Final tag publishers only use `imagetools` and also reuse the runner-provided Buildx client.

After final tag publication, the workflow resolves the architecture-specific SHA tag's registry digest and generates GitHub/Sigstore build provenance for that exact digest. The separate attestation job does not check out source, download artifacts, or rebuild the image. Pull Request images and run-scoped candidates are not attested, and Buildx's pre-scan provenance remains disabled.

Container registry:

```text
ghcr.io/hoomoli/hopage
```

Production deployments should at least pin the commit SHA tag. Pin the registry digest when a fully immutable reference is required:

```bash
export HOPAGE_IMAGE=ghcr.io/hoomoli/hopage:sha-<full commit SHA>
docker compose up -d --pull always --no-build
```

`--pull always` ensures that the target image is pulled. `--no-build` prevents the deployment host from silently falling back to a local source build when the pull fails. Private GHCR packages require logging in first with a token that has `read:packages` permission.

Verify a published image's provenance against this repository with GitHub CLI:

```bash
gh attestation verify \
  oci://ghcr.io/hoomoli/hopage:sha-<full commit SHA> \
  --repo hoomoli/hopage
```

An attestation proves the claimed workflow origin and digest binding; it is not by itself a guarantee that an image is vulnerability-free or safe for a specific deployment.

After cloning the repository for the first time, enable the repository's commit and push gates:

```bash
git config core.hooksPath .githooks
```

The pre-commit gate rejects Chinese content, local maintenance material, generated artifacts, sensitive candidate filenames such as `.env` files, databases, private keys, and `services.json`, then scans the complete staged tree with a digest-pinned version of Gitleaks. The pre-push gate repeats the repository checks and scans the history being pushed. The scanner container has no network access, uses a read-only root filesystem and repository mount, and drops every Linux capability. The GitHub repository should also enable Secret scanning and Push protection under Settings → Code security. CI can block merges and artifact publishing, but it cannot retract the first push after it has already reached GitHub.

The scanning script first looks for Docker in the current `PATH` and also supports the common macOS `/usr/local/bin`, Homebrew, and OrbStack CLI paths. The complete gate therefore still runs when pushing from a Git GUI with a minimal `PATH`.

Create a stable release image:

```bash
git tag v1.0.0
git push origin v1.0.0
```

## Container Startup (Build from Local Source)

```bash
cp .env.example .env
docker compose up --build
```

Replace the sample values in `.env` or use your deployment platform's secret store. Keep `.env` out of source control.

Default URL: http://127.0.0.1:8080

By default, Compose binds only to the host loopback address and uses a Docker named volume:

```text
hopage-data -> /data
```

The container runs as a non-root user with UID/GID `1654`. To continue using a legacy host directory, first ensure that UID `1654` can write to it, then set `HOPAGE_DATA_SOURCE=./data/navigation`. Exposing the port directly to the local network requires explicitly setting `HOPAGE_BIND_ADDRESS=0.0.0.0`.

The volume contains:

- `/data/hopage.db`
- SQLite journal sidecar files such as `hopage.db-journal` while writes are in progress
- The Data Protection key ring at `/data/keys`
- An optional legacy `/data/services.json` source for one-time import

The SQLite database includes the local administrator password hash and security stamp. Treat whole-volume backups as credential-bearing secrets. S3 dashboard archives deliberately exclude administrator credentials.

See [`.env.example`](.env.example) for all supported settings and the [deployment guide](docs/DEPLOYMENT.md) for production security, persistence, reverse-proxy, backup, and upgrade guidance.

## License

Hopage is licensed under the [Apache License 2.0](LICENSE). Third-party components remain subject to their respective licenses; see [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md).

## Verification

```bash
dotnet restore Hopage.sln --locked-mode
dotnet format Hopage.sln --verify-no-changes --no-restore
dotnet build Hopage.sln --configuration Release --no-restore --no-incremental
dotnet test server/Hopage.Api.Tests/Hopage.Api.Tests.csproj --configuration Release --no-restore --no-build
cd client && npm ci && npm audit --audit-level=high && npm run build
docker compose config --quiet
./scripts/check-repository-policy-tests.sh
./scripts/check-repository-policy.sh
./scripts/check-sensitive-files.sh
./scripts/scan-staged-secrets-tests.sh
./scripts/scan-staged-secrets.sh
./scripts/scan-git-secrets.sh
git diff --check
```
