# Security Policy

## Supported Versions

Security fixes are applied to the latest release and the current `main` branch. Older releases may require upgrading before a fix is available.

## Reporting a Vulnerability

Do not open a public issue for a suspected vulnerability or include secrets, exploit details, or private deployment data in an issue.

Use [GitHub Private Vulnerability Reporting](https://github.com/hoomoli/hopage/security/advisories/new) to report the issue privately. Include the affected version or commit, impact, reproduction steps, and any suggested mitigation. The maintainers aim to acknowledge a report within seven days and provide a status update within fourteen days.

If Private Vulnerability Reporting is unavailable, open a public issue that contains no vulnerability details and asks the maintainers to enable a private reporting channel.

## Deployment Responsibility

Operators are responsible for protecting OAuth, object-storage, registry, database, and backup credentials. Keep the initial administrator setup endpoint isolated from untrusted networks until setup is complete. See the [deployment guide](docs/DEPLOYMENT.md) for the security boundaries that apply to reverse proxies, persistent data, and backups.
