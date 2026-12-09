# Changelog

All notable changes to **offline-av-mirror** are documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [2.0.0] - 2026-12-09

### Added
- **Kaspersky parallel mirror engine:** direct 16-stream HTTP downloader across `dnl-01..19.geo.kaspersky.com` (failover across up to 4 mirrors) with built-in profiles for `kesl-12.2`, `kesl-12.4`, `kesw-12.8-aes56`, and `kesw-12.12-aes56`, plus an extensible `config/profiles.json` pool (`profiles list` / `profiles export`) and optional `--merge` deduplicated mode (`combined/`).
- **Zero-loss resume & cooperative pause:** persistent `.stage/stage-state.json` checkpoints, deterministic tag priority (`2:DSKM2 > 1:DSKM > Date`), hardlink/copy cache reuse from `current/`, stale pruning, atomic swap via `current.prev`, and cooperative Pause/Resume for both Kaspersky and Dr.Web (`--resume` in CLI / default in GUI).
- **Portable home & remembered Dr.Web credentials:** Windows GUI bootstrap into an adjacent `OfflineAvMirror/` workspace (`config/`, `mirrors/`, `archives/`) with custom folder icon (`desktop.ini` + `SHChangeNotify`), silent `IsNewerVersion` auto-upgrade, and local Dr.Web key/zone persistence in `config/drweb/` (never copied into mirrors or archives).
- **Smart on-demand archive packing & storage management:** per-slot SHA-256 state fingerprinting (`Archive ✓` / `Archive outdated`), inline packing with live progress and guaranteed POSIX `/` ZIP entry paths, automatic cleanup of superseded archives, disk usage summary (`Bases / Archives / Free`), and 2-step per-slot deletion.
- **Live transfer telemetry:** 3-second rolling-window speed (`MB/s`), downloaded and cached volume, active elapsed time, and pause-aware ETA in GUI and CLI.
- **Fail-closed GitHub Releases self-updater:** on-demand update check and SHA-256-verified in-place upgrade in GUI (header button) and CLI (`offline-av-mirror update [--check]`).
- **Flagship documentation & AI-agent kit:** adaptive dark/light SVG banners, CLI/GUI vector previews, `llms.txt`, `skills/offline-av-mirror/SKILL.md`, and trimmed `linux-x64` runtime smoke checks in CI.

### Changed
- **Breaking (GUI / Portable Layout):** Desktop GUI now defaults to persistent slot layout under `OfflineAvMirror/mirrors/<vendor>/<profile>/current/` with on-demand archive packing instead of one-shot `av-bases-*` output folders. Existing Dr.Web CLI scripts without `--resume` retain backwards-compatible classic output behavior.
- Redesigned Avalonia UI with unified light/dark design tokens, compact two-line profile cards, and inline packing/update banners.

## [1.0.0] - 2026-12-06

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
