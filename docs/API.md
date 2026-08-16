# Hopage HTTP API

This document describes the HTTP contract implemented by the current Minimal API. The browser UI uses the same endpoints; there is no separate public or cross-origin API service.

## Conventions

- The SPA, API, authentication callbacks, and cookie must share one origin.
- JSON requests use `Content-Type: application/json`. JSON property names are camel case.
- Authentication uses the `hopage` HTTP-only cookie. Bearer tokens and API keys are not supported.
- The cookie expires after a fixed eight hours and is not renewed on activity.
- Every `/api` response, including errors, carries `Cache-Control: no-store`.
- Every response carries a restrictive Content Security Policy, `X-Content-Type-Options: nosniff`, `Referrer-Policy: strict-origin-when-cross-origin`, and both modern and legacy framing denial. Kestrel does not expose its `Server` header.
- Application validation and security failures use `application/problem+json` where noted. Authentication middleware can return an empty `401` or `403`, so clients must use the HTTP status rather than depend on an error body.
- An unknown `/api/*` path never falls through to the SPA HTML shell. After setup it normally returns `404`; the same-origin write check can return `403` first for an authenticated non-safe request. Before setup, the initialization gate returns `503` first.

Example Problem Details response (additional standard fields may be present):

```json
{
  "title": "Cross-site request blocked.",
  "status": 403,
  "detail": "Authenticated API writes require a same-origin Origin or Referer header."
}
```

## Same-origin write protection

Every authenticated non-safe `/api` request (`POST`, `PUT`, or `DELETE`) must identify the current origin. The unauthenticated setup and local-login requests have the same requirement. Send either:

```http
Origin: https://nav.example.com
```

or, when `Origin` is absent, an absolute same-origin `Referer`. Scheme, host, and port must all match the request as seen by the application. If `Origin` is present but does not match, a matching `Referer` does not override it.

Setup and local login share these additional controls:

- a 16 KiB request-body limit (`413` when exceeded); and
- a fixed limit of 10 requests per minute for each source IP (`429` when exceeded).

When a reverse proxy supplies the public scheme or host, configure trusted forwarded headers as described in the [Authentik section of the README](../README.md#authentik). Otherwise a legitimate browser origin can appear different to the application.

## Initialization and authentication

Before the local administrator exists, only the SPA, `/health`, `/api/setup/status`, and `/api/setup` are available. Every other `/api` request and every `/signin-*` OAuth callback returns `503 Problem Details`.

### Health and setup

| Method | Path | Success | Notes |
| --- | --- | --- | --- |
| `GET` | `/health` | `200` JSON | Process and storage are initialized before this endpoint can serve traffic. |
| `GET` | `/api/setup/status` | `200` JSON | Available before and after setup. |
| `POST` | `/api/setup` | `204` | Creates the only local administrator and signs it in. Requires a same-origin header. |

Health response:

```json
{
  "status": "ok",
  "service": "Hopage.Api",
  "timestamp": "2026-07-24T08:00:00Z"
}
```

Setup status response:

```json
{
  "setupRequired": true
}
```

Setup request:

```json
{
  "username": "admin",
  "password": "correct horse battery staple"
}
```

The username is trimmed and must contain 3 to 64 non-control characters. The password must contain 12 to 128 characters and cannot be only whitespace. A second or concurrent losing setup request returns `409 Problem Details`; invalid credentials return `400 Problem Details`.

### Configuration and current session

| Method | Path | Success | Authentication |
| --- | --- | --- | --- |
| `GET` | `/api/config` | `200` JSON | Public after setup |
| `GET` | `/api/auth/me` | `200` JSON | Public after setup |

Configuration response:

```json
{
  "authProviders": ["authentik", "google", "github"],
  "backupAvailable": true
}
```

`authProviders` contains only requested providers whose required configuration is complete. `backupAvailable` is the S3 configuration status used by the UI; it does not test bucket access or network reachability.

Session responses:

```json
{
  "authenticated": false,
  "isAdmin": false,
  "name": null
}
```

```json
{
  "authenticated": true,
  "isAdmin": true,
  "name": "admin"
}
```

Only the local administrator can have `isAdmin: true`. Authentik, Google, and GitHub identities are always regular users. `name` is the current display name used by the toolbar; dashboard ownership continues to use the authenticated issuer and subject rather than this mutable value.

### Local login and logout

| Method | Path | Success | Notes |
| --- | --- | --- | --- |
| `POST` | `/api/auth/local/login` | `204` | Accepts the same credentials JSON as setup and sets the cookie. Requires a same-origin header. |
| `POST` | `/api/auth/logout` | `302` to `/` | Clears the cookie. An authenticated request requires a same-origin header. |

An incorrect username and an incorrect password deliberately return the same `401 Problem Details` response. The username comparison is case-sensitive.

### OAuth/OIDC login

Start a configured provider challenge with:

```text
GET /api/auth/login/authentik
GET /api/auth/login/google
GET /api/auth/login/github
```

A valid configured provider returns a `302` redirect to that provider. An unknown, disabled, or incompletely configured provider returns `404`. Successful callbacks set the same application cookie and return the browser to `/`.

Callback paths are:

```text
/signin-authentik
/signin-google
/signin-github
```

These callback paths are authentication-middleware endpoints, not JSON API endpoints. Authentik uses Authorization Code with PKCE. By default it retains the framework's secure cross-site correlation and nonce cookies. `AUTHENTIK_ALLOW_INSECURE_HTTP=true` is an explicit trusted-LAN compatibility mode: it uses query response mode and `SameSite=Lax` transient cookies with request-matched secure policy so a plain HTTP callback can return them. The setting defaults to `false`, does not relax HTTPS metadata validation, and causes the final application session cookie to cross the LAN without transport encryption. External-provider claims never grant administrator access.

## Dashboard resources

There are two route bases:

| Base path | Target | Access |
| --- | --- | --- |
| `/api/dashboard` | The current user's effective dashboard | Public `GET` on the base path; authenticated access to its subroutes, with `/settings` restricted to the local administrator |
| `/api/admin/dashboard` | The shared default dashboard | Local administrator only |

For an anonymous user, `GET /api/dashboard` returns the default dashboard. For a signed-in user, it returns that user's personal dashboard when one exists and otherwise returns the current default. A local administrator still uses `/api/dashboard` for its own personal configuration; it must explicitly use `/api/admin/dashboard` to modify the default.

Dashboard response:

```json
{
  "source": "default",
  "settings": {
    "title": "Hopage"
  },
  "groupOrder": ["Observability", ""],
  "services": [
    {
      "id": "grafana",
      "name": "Grafana",
      "url": "https://grafana.example.com",
      "group": "Observability",
      "description": "Metrics dashboards",
      "iconText": "GF",
      "status": "online",
      "tags": ["metrics"],
      "iconDataUrl": null
    }
  ]
}
```

`source` is `personal` only when a personal document exists. An empty personal service list does not change it back to `default`. `groupOrder` lists every current group exactly once and uses the empty string for ungrouped services. The `services` array order is the custom tile order. On dashboard reads, `status` is the derived reachability result `online` or `error`; it is not persisted.

### Shared mutation routes

The following suffixes exist under both dashboard bases. Mutations under `/api/dashboard` change the signed-in user's personal target; mutations under `/api/admin/dashboard` change the default target. Only the local administrator can use either `/settings` route. Other personal mutations remain available to authenticated regular users. Bookmark export reads the corresponding target.

| Method | Suffix | Success | Other expected result |
| --- | --- | --- | --- |
| `PUT` | `/settings` | `200` settings JSON | `400` invalid input; `403` regular user on `/api/dashboard` |
| `PUT` | `/layout` | `200` layout JSON | `400` incomplete, duplicate, or unknown service/group values |
| `POST` | `/services` | `200` service JSON | `400` invalid input or limit |
| `PUT` | `/services/{id}` | `200` service JSON | `404` unknown ID; `400` invalid input |
| `DELETE` | `/services/{id}` | `204` | `404` unknown ID |
| `POST` | `/bookmarks/import` | `200` import result | `400` invalid input or limit |
| `GET` | `/bookmarks/export` | `200` HTML file | — |

Settings request and response:

```json
{
  "title": "Home Lab"
}
```

Layout request and response:

```json
{
  "serviceIds": ["grafana", "prometheus", "router"],
  "groupOrder": ["Observability", ""]
}
```

Both arrays must be complete permutations of the current services and groups. The empty string represents the ungrouped section. The update is atomic. A first personal layout change uses the same copy-on-write behavior as other personal mutations.

Service create or update request:

```json
{
  "name": "Grafana",
  "url": "https://grafana.example.com",
  "group": "Observability",
  "description": "Metrics dashboards",
  "iconText": "GF",
  "tags": ["metrics", "dashboards"],
  "iconDataUrl": null
}
```

Service create response:

```json
{
  "id": "grafana",
  "name": "Grafana",
  "url": "https://grafana.example.com",
  "group": "Observability",
  "description": "Metrics dashboards",
  "iconText": "GF",
  "status": "unknown",
  "tags": ["metrics", "dashboards"],
  "iconDataUrl": null
}
```

The server generates a stable slug ID on creation and keeps it on update. Mutation responses use `status: "unknown"`; a subsequent dashboard read performs reachability checks.

`group` replaces the former `category` property without a compatibility alias. Requests that still send `category` do not set a group. Existing SQLite documents and archives are normalized to the current shape, so category values are discarded; rename those properties to `group` before upgrading if they must be retained. Dashboard document version 2 adds `groupOrder`; version 1 documents migrate at startup while preserving their service-array order and deriving first-seen group order.

Relevant validation limits are:

- title: 1 to 80 characters;
- service name: 1 to 120 characters;
- URL: an absolute HTTP or HTTPS URL, at most 2,048 characters;
- group: optional, at most 120 characters;
- description: optional, at most 1,000 characters;
- icon text: optional, at most 4 characters, normalized to uppercase when present;
- tags: optional, at most 32 distinct values, each at most 64 characters; and
- icon data URL: optional base64 PNG, JPEG, WebP, or GIF with matching file signature, at most 1 MiB decoded.

A dashboard can contain at most 256 services and 8 MiB of persisted JSON. The complete workspace is limited to 1,000 personal dashboards and 40 MiB. Invalid writes fail before commit. A personal no-op does not create a personal document.

### Personal reset

```text
POST /api/dashboard/reset
```

The response is always `204`. It deletes the signed-in user's complete personal document, if present, so later reads use the latest default dashboard. It does not clear only the services array.

## Bookmark import and export

Bookmark import is a JSON request, not `multipart/form-data`:

```json
{
  "content": "<!DOCTYPE NETSCAPE-Bookmark-file-1>\n<DL><p>\n<DT><A HREF=\"https://grafana.example.com\">Grafana</A>\n</DL><p>",
  "group": "Imported"
}
```

`group` may be `null` or empty to retain parsed bookmark folders. Folder parsing is best-effort: the current Netscape HTML parser remembers the most recently seen folder but does not reconstruct a nested `<DL>` hierarchy. Import candidates are compared one group at a time. A group is skipped only when an existing group has the same name and the same complete multiset of link names and URLs; link order does not matter, while names and URLs must match exactly. If any link differs, every link in that imported group is added. The response reports newly imported links and links skipped as part of identical groups:

```json
{
  "imported": 1,
  "skipped": 0
}
```

Non-HTTP(S), untitled, or otherwise unrecognized entries are ignored and are not included in either count. The 5 MiB limit applies to the UTF-8 byte count of the deserialized JSON `content` string, not to the endpoint's complete HTTP request body; only setup and local login have the explicit 16 KiB HTTP body limit. An import may contain at most 1,024 valid link candidates, and the resulting dashboard must still fit the dashboard limits.

Bookmark export returns `text/html; charset=utf-8` with attachment filename `hopage-bookmarks.html`.

## S3 archive backup and restore

Backup readiness is reported by `GET /api/config` as `backupAvailable`. Both operations require the local administrator and configured S3 settings.

### Create or replace the backup object

```text
POST /api/admin/dashboard/backup
```

The request has no body. Success returns `200`:

```json
{
  "objectName": "hopage.json",
  "bytes": 1842
}
```

Each run writes the complete dashboard archive to the configured `S3_OBJECT_KEY`, replacing that key's current object. Use bucket versioning and retention when historical recovery points are required.

### Restore the backup object

```text
POST /api/admin/dashboard/backup/restore
```

The request has no body. Success returns `204`. The server downloads the configured object, requires valid UTF-8, validates the entire archive, and then transactionally replaces every row in `dashboard_documents`: the default dashboard and all personal dashboards.

The archive limit is 50 MiB. A restore does not replace the local administrator username, password hash, security stamp, or Data Protection keys. Those values require a whole `/data` volume backup.

## curl quick start

These examples require Bash, `curl`, and `jq`. They assume that initial setup has already been completed in a trusted browser. They sign in as the local administrator; OAuth sessions are browser-oriented and are not covered here.

Set the public origin without a trailing slash, create a temporary cookie jar, and define a request helper:

```bash
hopage_origin=https://nav.example.com
hopage_cookie_jar="$(mktemp)"
trap 'rm -f "$hopage_cookie_jar"' EXIT

hopage_curl() {
  curl --fail-with-body --silent --show-error \
    --cookie "$hopage_cookie_jar" \
    --cookie-jar "$hopage_cookie_jar" \
    --header "Origin: $hopage_origin" \
    "$@"
}

hopage_curl "$hopage_origin/api/setup/status" | jq
```

The cookie jar contains an authenticated session after login. Keep it private and retain the cleanup trap. The password prompt below avoids placing the password in shell history:

```bash
printf 'Administrator username: '
IFS= read -r hopage_username
printf 'Administrator password: '
IFS= read -r -s hopage_password
printf '\n'

printf '%s\n%s\n' "$hopage_username" "$hopage_password" |
  jq -Rn '[inputs] | {username: .[0], password: .[1]}' |
  hopage_curl \
    --request POST \
    --header 'Content-Type: application/json' \
    --data-binary @- \
    "$hopage_origin/api/auth/local/login" &&
  printf 'Logged in.\n'

unset hopage_password
hopage_curl "$hopage_origin/api/auth/me" | jq
```

Choose the target for the following dashboard commands. The administrator base modifies the shared default. The personal base modifies the local administrator's own personal configuration:

```bash
# Shared default dashboard:
hopage_dashboard_base="$hopage_origin/api/admin/dashboard"

# Alternatively, use the local administrator's personal dashboard:
# hopage_dashboard_base="$hopage_origin/api/dashboard"

hopage_curl "$hopage_dashboard_base" | jq
```

Update the selected dashboard title:

```bash
hopage_curl \
  --request PUT \
  --header 'Content-Type: application/json' \
  --data '{"title":"Home Lab"}' \
  "$hopage_dashboard_base/settings" | jq
```

Create a service. The response contains the server-generated `id` needed for later updates or deletion:

```bash
hopage_curl \
  --request POST \
  --header 'Content-Type: application/json' \
  --data '{
    "name": "Grafana",
    "url": "https://grafana.example.com",
    "group": "Observability",
    "description": "Metrics dashboards",
    "iconText": "GF",
    "tags": ["metrics", "dashboards"],
    "iconDataUrl": null
  }' \
  "$hopage_dashboard_base/services" | jq
```

Update or delete a service using that returned ID:

```bash
hopage_service_id=grafana

hopage_curl \
  --request PUT \
  --header 'Content-Type: application/json' \
  --data '{
    "name": "Grafana Cloud",
    "url": "https://grafana.example.com",
    "group": "Observability",
    "description": "Hosted metrics dashboards",
    "iconText": "GC",
    "tags": ["metrics", "cloud"],
    "iconDataUrl": null
  }' \
  "$hopage_dashboard_base/services/$hopage_service_id" | jq

hopage_curl \
  --request DELETE \
  "$hopage_dashboard_base/services/$hopage_service_id"
```

Import or export browser bookmarks for the selected dashboard:

```bash
jq --null-input \
  --rawfile content bookmarks.html \
  --arg group Imported \
  '{content: $content, group: $group}' |
  hopage_curl \
    --request POST \
    --header 'Content-Type: application/json' \
    --data-binary @- \
    "$hopage_dashboard_base/bookmarks/import" | jq

hopage_curl \
  --output hopage-bookmarks.html \
  "$hopage_dashboard_base/bookmarks/export"
```

Create an S3 archive backup. This always backs up the shared default and every personal dashboard, regardless of `hopage_dashboard_base`:

```bash
hopage_curl \
  --request POST \
  "$hopage_origin/api/admin/dashboard/backup" | jq
```

Restoring is destructive: it replaces the shared default and every personal dashboard with the current S3 archive. Require an explicit confirmation before calling it:

```bash
printf 'Type RESTORE to replace every dashboard from the S3 archive: '
IFS= read -r hopage_confirmation
if [[ "$hopage_confirmation" == "RESTORE" ]]; then
  hopage_curl \
    --request POST \
    "$hopage_origin/api/admin/dashboard/backup/restore"
fi
unset hopage_confirmation
```

Log out and remove the cookie jar when finished:

```bash
hopage_curl \
  --request POST \
  --output /dev/null \
  "$hopage_origin/api/auth/logout"

rm -f "$hopage_cookie_jar"
trap - EXIT
```

## Access matrix

| Capability | Before setup | Anonymous after setup | OAuth user | Local administrator |
| --- | --- | --- | --- | --- |
| `/health` | `200` | `200` | `200` | `200` |
| `GET /api/setup/status` | `200` | `200` | `200` | `200` |
| `POST /api/setup` | `204`, `400`, or `409` | `400` or `409` | `400` or `409` | `400` or `409` |
| Config, session, and login endpoints | `503` | Public | Public | Public |
| `GET /api/dashboard` | `503` | Default | Default or personal | Default or personal |
| Personal service mutations, export, and reset | `503` | `401` | Allowed | Allowed |
| `PUT /api/dashboard/settings` | `503` | `401` | `403` | Allowed |
| Admin dashboard routes | `503` | `401` | `403` | Allowed |
| OAuth callbacks (`/signin-*`) | `503` | Provider flow | Provider flow | Provider flow |

“Allowed” still means that non-safe methods require a matching origin and valid input. OAuth users cannot become administrators through provider groups, roles, or similarly named claims.

## Status code reference

| Status | Meaning in this API |
| --- | --- |
| `200` | Successful JSON response, dashboard mutation, bookmark transfer, or backup. |
| `204` | Successful setup, local login, delete, personal reset, or archive restore. |
| `302` | OAuth challenge or logout redirect. |
| `400` | Malformed JSON, invalid credentials during setup, invalid dashboard input, or an application limit was exceeded. |
| `401` | Local credentials were rejected, or authentication is missing/invalid for a protected route. |
| `403` | Same-origin protection failed, or an authenticated regular user requested an administrator route or site-title update. |
| `404` | Unknown API path after setup and applicable write checks, unavailable provider, or unknown service ID. |
| `409` | Initial setup has already been completed or another setup request won the race. |
| `413` | The setup or local-login body exceeded 16 KiB (a reverse proxy may impose a smaller limit). |
| `429` | The per-IP setup/local-login rate limit was exceeded. |
| `503` | Initial setup is still required for this API or callback path. |

Storage failures, S3 transport failures, and other unhandled server errors return `500`; callers must not treat `backupAvailable: true` as proof that a backup or restore will succeed.
