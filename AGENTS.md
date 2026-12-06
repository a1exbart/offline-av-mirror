# `offline-av-mirror` — Engineering Charter

## Project Overview

| Key | Value |
| --- | --- |
| **Domain** | Portable single-file GUI + CLI utility to mirror Dr.Web antivirus databases (Windows & Linux lines) into an air-gap transfer archive with SHA-256 verification |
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
| [SECURITY.md](SECURITY.md) | Vulnerability reporting and security invariants |
| [CHANGELOG.md](CHANGELOG.md) | Public release changelog |
| [.github/workflows/ci.yml](.github/workflows/ci.yml) | Build, test, vulnerability scan, secret scan, and signed release workflow |
