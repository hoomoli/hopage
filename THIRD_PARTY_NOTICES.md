# Third-Party Notices

Hopage incorporates the third-party components listed below. These notices cover the application artifacts produced by the current locked dependency graph: the JavaScript and CSS emitted by Vite, and the assemblies and native SQLite library emitted by `dotnet publish`.

The Node.js, Vite, Tailwind build plugins, TypeScript compiler, native build helpers, .NET SDK, test SDK, xUnit packages, and other build/test-only dependencies are not copied into the final application image and are intentionally excluded from this runtime notice. The base container image has its own operating-system and .NET Runtime license material; those upstream files must remain in the image and are not duplicated here.

SPDX identifiers are summaries only. The linked files contain the controlling upstream license and attribution text.

## Web bundle

### React — MIT

Source: <https://github.com/facebook/react>

- `react` 19.2.8
- `react-dom` 19.2.8
- `scheduler` 0.27.0

License: [React MIT license](licenses/npm/react-MIT.txt)

### Radix UI Primitives — MIT

Source: <https://github.com/radix-ui/primitives>

- `@radix-ui/primitive` 1.1.7
- `@radix-ui/react-alert-dialog` 1.1.23
- `@radix-ui/react-arrow` 1.1.15
- `@radix-ui/react-compose-refs` 1.1.5
- `@radix-ui/react-context` 1.2.2
- `@radix-ui/react-dialog` 1.1.23
- `@radix-ui/react-dismissable-layer` 1.1.19
- `@radix-ui/react-focus-guards` 1.1.6
- `@radix-ui/react-focus-scope` 1.1.16
- `@radix-ui/react-id` 1.1.4
- `@radix-ui/react-label` 2.1.15
- `@radix-ui/react-popper` 1.3.7
- `@radix-ui/react-portal` 1.1.17
- `@radix-ui/react-presence` 1.1.10
- `@radix-ui/react-primitive` 2.1.10
- `@radix-ui/react-separator` 1.1.15
- `@radix-ui/react-slot` 1.3.3
- `@radix-ui/react-tooltip` 1.2.16
- `@radix-ui/react-use-callback-ref` 1.1.4
- `@radix-ui/react-use-controllable-state` 1.2.6
- `@radix-ui/react-use-escape-keydown` 1.1.5
- `@radix-ui/react-use-layout-effect` 1.1.4
- `@radix-ui/react-use-size` 1.1.4
- `@radix-ui/react-visually-hidden` 1.2.11

License: [Radix UI MIT license](licenses/npm/radix-ui-MIT.txt)

### Floating UI — MIT

Source: <https://github.com/floating-ui/floating-ui>

- `@floating-ui/core` 1.8.0
- `@floating-ui/dom` 1.8.0
- `@floating-ui/react-dom` 2.1.9
- `@floating-ui/utils` 0.2.12

License: [Floating UI MIT license](licenses/npm/floating-ui-MIT.txt)

### dnd kit — MIT

Source: <https://github.com/clauderic/dnd-kit>

- `@dnd-kit/accessibility` 3.1.1
- `@dnd-kit/core` 6.3.1
- `@dnd-kit/sortable` 10.0.0
- `@dnd-kit/utilities` 3.2.2

License: [dnd kit MIT license](licenses/npm/dnd-kit-MIT.txt)

### Anton Korzunov packages — MIT

Sources: <https://github.com/theKashey>

- `aria-hidden` 1.2.6
- `react-remove-scroll` 2.7.2
- `react-style-singleton` 2.2.3
- `use-callback-ref` 1.3.3
- `use-sidecar` 1.1.3

License: [Anton Korzunov 2017 MIT license](licenses/npm/anton-korzunov-2017-MIT.txt)

- `get-nonce` 1.0.1 — [MIT license](licenses/npm/get-nonce-MIT.txt)
- `react-remove-scroll-bar` 2.3.8 — [MIT license](licenses/npm/react-remove-scroll-bar-MIT.txt)

### Other web components

| Component | Version | License | Source | License text |
| --- | --- | --- | --- | --- |
| `class-variance-authority` | 0.7.1 | Apache-2.0 | <https://github.com/joe-bell/cva> | [Apache License 2.0](licenses/npm/class-variance-authority-Apache-2.0.txt) |
| `clsx` | 2.1.1 | MIT | <https://github.com/lukeed/clsx> | [MIT](licenses/npm/clsx-MIT.txt) |
| `lucide-react` | 1.31.0 | ISC and MIT | <https://github.com/lucide-icons/lucide> | [Lucide ISC and Feather-derived icon MIT notices](licenses/npm/lucide-react-ISC-and-Feather-MIT.txt) |
| `tailwind-merge` | 3.6.0 | MIT | <https://github.com/dcastil/tailwind-merge> | [MIT](licenses/npm/tailwind-merge-MIT.txt) |
| `tailwindcss` | 4.3.3 | MIT | <https://github.com/tailwindlabs/tailwindcss> | [MIT](licenses/npm/tailwindcss-MIT.txt) |
| `tslib` | 2.8.1 | 0BSD | <https://github.com/microsoft/tslib> | [0BSD](licenses/npm/tslib-0BSD.txt) |
| `tw-animate-css` | 1.4.0 | MIT | <https://github.com/Wombosvideo/tw-animate-css> | [MIT](licenses/npm/tw-animate-css-MIT.txt) |

The Lucide license file is intentionally preserved as a composite document: the bundle contains Lucide icons derived from Feather, so the embedded Feather MIT notice applies in addition to Lucide's ISC terms.

## .NET publish output

### AWS SDK for .NET — Apache-2.0

Source: <https://github.com/aws/aws-sdk-net>

- `AWSSDK.Core` 4.0.101
- `AWSSDK.S3` 4.0.102.1

License: [AWS SDK for .NET Apache License 2.0](licenses/nuget/aws-sdk-net-Apache-2.0.txt)

### .NET libraries — MIT

Source: <https://github.com/dotnet/dotnet>

- `Microsoft.AspNetCore.Authentication.Google` 10.0.11
- `Microsoft.AspNetCore.Authentication.OpenIdConnect` 10.0.11
- `Microsoft.Bcl.Cryptography` 10.0.2
- `Microsoft.Data.Sqlite` 10.0.11
- `Microsoft.Data.Sqlite.Core` 10.0.11

License: [.NET MIT license](licenses/nuget/dotnet-MIT.txt)

The two ASP.NET Core authentication packages carry the same upstream third-party notice file, so it is retained once: [ASP.NET Core authentication third-party notices](licenses/nuget/dotnet-aspnetcore-authentication-THIRD-PARTY-NOTICES.txt). `Microsoft.Bcl.Cryptography` carries a different file: [.NET BCL cryptography third-party notices](licenses/nuget/dotnet-bcl-cryptography-THIRD-PARTY-NOTICES.txt).

### Microsoft IdentityModel — MIT

Source: <https://github.com/AzureAD/azure-activedirectory-identitymodel-extensions-for-dotnet>

- `Microsoft.IdentityModel.Abstractions` 8.19.2
- `Microsoft.IdentityModel.JsonWebTokens` 8.19.2
- `Microsoft.IdentityModel.Logging` 8.19.2
- `Microsoft.IdentityModel.Protocols` 8.19.2
- `Microsoft.IdentityModel.Protocols.OpenIdConnect` 8.19.2
- `Microsoft.IdentityModel.Tokens` 8.19.2
- `System.IdentityModel.Tokens.Jwt` 8.19.2

License: [Microsoft IdentityModel MIT license](licenses/nuget/identitymodel-MIT.txt)

### SQLitePCLRaw and SQLite — Apache-2.0 and public domain

Sources: <https://github.com/ericsink/SQLitePCL.raw>, <https://github.com/sourcegear/sqlite-builds>, and <https://sqlite.org>

- `SQLitePCLRaw.bundle_e_sqlite3` 3.0.5
- `SQLitePCLRaw.config.e_sqlite3` 3.0.5
- `SQLitePCLRaw.core` 3.0.5
- `SQLitePCLRaw.provider.e_sqlite3` 3.0.5

License and attribution: [SQLitePCLRaw Apache License 2.0](licenses/nuget/sqlitepclraw-Apache-2.0.txt) and [SQLitePCLRaw NOTICE](licenses/nuget/sqlitepclraw-NOTICE.txt)

- `SourceGear.sqlite3` 3.53.4, which supplies the published native SQLite library

License statement: [SQLite public-domain statement](licenses/nuget/sqlite-public-domain.txt)

## Scope and regeneration

This inventory was derived from `client/package-lock.json`, a source-map build of the production SPA, and `server/Hopage.Api/obj/project.assets.json`. The package-lock development flags are not sufficient for this repository because several build tools are declared under `dependencies`; the emitted bundle, CSS inputs, and actual .NET publish graph are the runtime source of truth.

Re-run the inventory whenever either lock file, a project package reference, or the frontend import graph changes. Do not remove copyright, permission, attribution, or upstream third-party notice text when regenerating these files.
