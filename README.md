# Legivum

Legivum is an open-source, self-hostable platform for personal and shared
libraries. It is designed to keep bibliographic works, editions, physical or
digital copies, reading progress, and reading activity distinct while still
making the collection easy to search and use.

## Status

Legivum is in private development. There is no versioned installable release,
hosted service, stable API, or supported upgrade path yet. The repository will
remain private until a separate public-readiness review is complete.

The repository now includes a usable self-hosted Base: accounts, shared
libraries, book copies, reading records, backup/restore, and responsive web
intake. An Android debug APK, barcode/OCR intake, and limited offline behavior
are under active development. Planned capabilities are summarized in the
[public roadmap](ROADMAP.md); it is intentionally not a release commitment.

## Project principles

- Self-hosting must remain a first-class, low-friction path.
- The same codebase must support a multi-user hosted deployment.
- Web and mobile clients must be responsive, accessible, and offline-capable.
- Public APIs and integrations must make user data portable and automation
  practical.
- Privacy and authorization are enforced at query and data boundaries, not
  added as UI-only checks.
- Features are delivered as usable vertical slices with automated evidence.

## Contributing

The repository is not accepting public contributions while it is private.
The contribution contract is already documented so the project can open
without changing engineering expectations. See [CONTRIBUTING.md](CONTRIBUTING.md)
and [AGENTS.md](AGENTS.md).

Security issues must follow [SECURITY.md](SECURITY.md), not a public issue.

## Licensing

Legivum uses a component-based license model:

- server-side components are licensed under `AGPL-3.0-only`;
- client applications, public contracts, SDKs, MCP integrations, and
  integration examples are licensed under `Apache-2.0`.

The exact path matrix and canonical license texts are in [LICENSE](LICENSE).
The Legivum name and marks are governed separately by
[TRADEMARKS.md](TRADEMARKS.md).

Public project material is maintained in English. The product UI will be
localized, including English and Turkish.

## Development

The repository contains the pinned monorepo toolchain, product modules, and a
source-built container deployment. This is still a development checkout, not a
versioned production release or supported upgrade channel.

Required toolchain:

- .NET SDK `10.0.100`, or any newer patch in the same `10.0.1xx` feature band
- Node.js `24.18.0` LTS
- pnpm `11.17.0` through Corepack

The .NET SDK is pinned as a feature band rather than a single patch because
`global.json` declares `rollForward: latestPatch`. Bootstrap accepts every SDK
that policy accepts and rejects everything else, so the documented toolchain
and the enforced pin cannot drift apart. The shipped container image stays
byte-deterministic through its tag- and digest-pinned SDK image.

Bootstrap and validate the current workspace on Unix with:

```bash
./scripts/legivum bootstrap
./scripts/legivum verify
```

On PowerShell, replace `./scripts/legivum` with `./scripts/legivum.ps1`.
The bootstrap command validates all pinned tool versions and disables
dependency lifecycle scripts by design. The complete provider-neutral command
contract is documented in [docs/commands.md](docs/commands.md).

Every pull request runs the same commands through `ci / required`, the single
GitHub Actions check the `main` branch protection binds to. It always reports
a result, so a failed, skipped, or cancelled gate cannot merge silently;
`docs/commands.md` documents the workflow's exact contract.

## Local self-host evaluation

The current Compose topology is available for source-based local evaluation.
It binds to loopback by default; an explicit, insecure trusted-private-LAN
override is available for local Android testing. It is not a public-network
production profile or a stable release.
Follow the [self-hosting guide](docs/self-hosting.md) for its exact requirements,
security boundary, secret-file setup, and lifecycle commands. Installing a
release with one command is described in [Install Legivum](docs/install.md); it
works once the first release is published.

## PWA and offline boundary

The production web build is installable as a Progressive Web App. Its current
offline behavior and privacy boundary are documented in
[docs/offline.md](docs/offline.md).

Where book details come from, and how to connect a library catalogue, is
documented in [docs/book-sources.md](docs/book-sources.md).
