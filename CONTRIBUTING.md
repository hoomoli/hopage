# Contributing to Hopage

Thank you for helping improve Hopage. Keep changes focused, reviewable, and consistent with the existing single-container architecture.

## Before You Start

- Search existing issues and pull requests before proposing duplicate work.
- Open an issue before a large feature, data-model change, authentication change, or architecture change.
- Report security problems through the process in [SECURITY.md](SECURITY.md), not through a public issue.

## Development Setup

Install .NET 10 and a Node.js version supported by `client/package.json`. The recommended Node.js major version is recorded in `.nvmrc`.

```bash
git config core.hooksPath .githooks
dotnet restore Hopage.sln --locked-mode
cd client
npm ci
```

Run the API and frontend in separate terminals:

```bash
dotnet run --project server/Hopage.Api/Hopage.Api.csproj
```

```bash
cd client
npm run dev
```

Never commit `.env`, databases, credentials, local dashboard data, generated output, editor state, screenshots, or maintenance notes.

## Making a Change

- Add or update tests when behavior changes.
- Keep source code, comments, commit messages, and tracked documentation in English.
- Explain only non-obvious constraints in comments; avoid comments that restate code.
- Update the relevant public documentation when commands, configuration, API behavior, or deployment behavior changes.
- Do not add compatibility paths or abstractions without a current use case.

## Verification

Run the checks relevant to your change. The complete baseline is:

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

Docker and network access are required for the container-backed secret scanners. Container changes should also pass `docker buildx build --check .`.

## Pull Requests

Describe the problem, the chosen scope, security or migration effects, and the commands you actually ran. Keep unrelated cleanup in a separate pull request. A pull request is ready for review when its checks pass and its documentation matches the implemented behavior.
