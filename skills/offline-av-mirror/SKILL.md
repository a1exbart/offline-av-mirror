---
name: offline-av-mirror
description: >-
  Safely operate, extend, and verify offline-av-mirror for air-gapped Kaspersky
  (KESL / KES Windows) and Dr.Web antivirus database mirroring. Use when adding
  Kaspersky product profiles, running dry-run CDN smoke checks, scripting CLI
  downloads, or verifying release signatures.
---

# `offline-av-mirror` — Agent Operator Guide

## 1. Non-Negotiable Safety Guardrails

- **Never embed or leak Dr.Web license keys:** `drweb32.key` belongs strictly in local operator storage (`config/drweb/`) and must never be committed, logged, or copied into `mirrors/` or `archives/`.
- **Keep `includeAppUpgrades: false` by default for Kaspersky Windows profiles:** `KES11_CM56` / `KES64_CM56` ship multi-gigabyte `.msi`/`.cab` product upgrades across 46 locales that replace binaries on target endpoints. Only enable `includeAppUpgrades: true` (with explicit `upgradeLocales`, e.g. `["ru", "en"]`) when the operator explicitly requests binary product upgrades.
- **Verify every new Kaspersky profile with `--dry-run` before full download:** confirm non-empty file count, `blst=True`, and `msi=0` (when bases-only).

## 2. Inspecting and Extending the Kaspersky Profile Pool

```bash
# List active built-in + custom profiles
offline-av-mirror profiles list

# Export editable template into config/profiles.json
offline-av-mirror profiles export --out config/profiles.json
```

To add a new product version (e.g. a future KESL or KES Windows build):

1. Check the internal catalog `AppCode` and `Version` in `u1901g.xml` / `updates/bin/klp-1901g.xml` (note: KES Windows 12.x uses internal `KES 21.x` version numbers, e.g. `12.8.0.505` -> `21.20.8.505`, `12.12.0.522` -> `21.24.8.522`).
2. Add an entry to `config/profiles.json` with a unique `id`, `os` (`linux` or `windows`), `appCode`, `version`, `allowedArches`, `components`, and path exclusions. To disable a built-in profile, override its `id` with `"enabled": false`.
3. Validate with a live crawl dry-run:

```bash
offline-av-mirror download --vendor kaspersky --profile <new-id> --dry-run --profiles config/profiles.json
```

## 3. Standard Mirroring Workflows

```bash
# Separate mirror per profile with incremental caching & zero-loss resume
offline-av-mirror download --vendor kaspersky --profile kesl-12.4 --profile kesw-12.12-aes56 --out /path/to/workspace

# Single deduplicated mirror for mixed Linux + Windows air-gap networks
offline-av-mirror download --vendor kaspersky --profile all --merge --archive --out /path/to/workspace

# Resumable Dr.Web mirror (key & zone remembered in config/drweb/)
offline-av-mirror download --vendor drweb --line unix --resume --archive --out /path/to/workspace
```

Pressing `Ctrl+C` during Kaspersky or Dr.Web `--resume` downloads preserves `.stage/stage-state.json`; running the same command again resumes from the exact checkpoint.

## 4. Development & Release Verification

```bash
task check   # dotnet format --verify-no-changes + Release build + xUnit tests
```

When modifying `OfflineAvMirror.Core`, keep `<IsTrimmable>true</IsTrimmable>` and `<IsAotCompatible>true</IsAotCompatible>` warning-free (register all new JSON DTOs in `CoreJsonContext` and use `{ get; set; }` rather than `init`-only defaults on optional JSON properties).
