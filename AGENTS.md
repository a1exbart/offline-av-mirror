# `offline-av-mirror` — Engineering Charter

## Project Overview

| Key | Value |
| --- | --- |
| **Domain** | Portable single-file GUI + CLI utility to mirror Kaspersky (KESL / KES Windows) and Dr.Web (Linux / Windows) antivirus databases into air-gap mirror folders or SHA-256 verified archives, with pause/resume and incremental caching |
| **Tech Stack** | .NET 10 (LTS) / C# 14 · Avalonia UI · `PublishSingleFile` + `PublishTrimmed` (`win-x64`, `linux-x64`) · xUnit · `git-cliff` |
| **Supply Chain** | GitHub Actions (`contents: read` default) · MIT `gitleaks` CLI · NuGet vulnerability gate · Keyless Sigstore Cosign (`.bundle`) · SPDX SBOM (`syft`) · SLSA Build Provenance |
| **License** | Apache-2.0 |

## Engineering Invariants

- **Public OSS hygiene:** Never commit personal paths, private IPs, internal hostnames, or credentials. Keep `LICENSE`, `NOTICE`, `SECURITY.md`, `CONTRIBUTING.md`, `CHANGELOG.md`, and bilingual `README.md` / `README.ru.md` accurate.
- **AOT/Trimming safety:** `OfflineAvMirror.Core` must stay trim/AOT-clean with zero reflection hacks.
- **Release policy:** Tag-driven releases (`v0.x` stay Pre-release until explicit `v1.0.0` GA sign-off).

## Key Files

| File | Purpose |
| --- | --- |
| [README.md](README.md) | English user guide and CLI/GUI usage |
| [README.ru.md](README.ru.md) | Russian user guide |
| [docs/kaspersky-protocol.md](docs/kaspersky-protocol.md) | Kaspersky CDN mirror protocol & profile mappings |
| [docs/protocol.md](docs/protocol.md) | Dr.Web mirror protocol specification |
| [llms.txt](llms.txt) | Machine-readable architecture & CLI index for AI agents |
| [SECURITY.md](SECURITY.md) | Vulnerability reporting and security invariants |
| [CHANGELOG.md](CHANGELOG.md) | Public release changelog |
| [.github/workflows/ci.yml](.github/workflows/ci.yml) | Build, test, vulnerability scan, secret scan, and signed release workflow |
