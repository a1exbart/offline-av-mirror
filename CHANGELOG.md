# Changelog

All notable changes to **offline-av-mirror** are documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [Unreleased]

### Changed
- Upgraded GitHub Actions CI & Release pipeline to industrial SLSA/Sigstore supply chain:
  - Least-privilege job-scoped permissions (`contents: read` default)
  - SHA-256-verified MIT `gitleaks` CLI secret scanning & NuGet vulnerability gate
  - Keyless Sigstore Cosign OIDC `.bundle` signatures, SPDX SBOM (`syft`), and SLSA Build Provenance (`actions/attest-build-provenance@v2`)
- Added `.gitleaks.toml`, `AGENTS.md`, `Taskfile.yml`, and Issue/PR templates.

## [0.2.1] - 2026-09-20

### Fixed
- CLI redirected output stream handling on Windows.

## [0.2.0] - 2026-09-20

### Added
- Embedded exact build version metadata in published binaries.

## [0.1.0] - 2026-09-20

### Added
- Initial public release: portable single-file GUI + CLI Dr.Web antivirus database mirror for Windows & Linux with SHA-256 verification.
