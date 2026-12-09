<div align="center">

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="assets/banner-dark.svg">
  <source media="(prefers-color-scheme: light)" srcset="assets/banner-light.svg">
  <img alt="offline-av-mirror — Portable single-file GUI &amp; CLI mirror for Kaspersky and Dr.Web air-gap updates" src="assets/banner-light.svg" width="100%">
</picture>

<p>
  <strong>English</strong> · <a href="README.ru.md">Русский</a>
</p>

<p>
  <a href="https://github.com/a1exbart/offline-av-mirror/releases"><img src="https://img.shields.io/github/v/release/a1exbart/offline-av-mirror?style=flat-square&color=1f6b3a&label=release" alt="Release"></a>
  <a href="https://github.com/a1exbart/offline-av-mirror/actions/workflows/ci.yml"><img src="https://img.shields.io/github/actions/workflow/status/a1exbart/offline-av-mirror/ci.yml?style=flat-square&color=1f6b3a&label=ci" alt="CI Status"></a>
  <a href="global.json"><img src="https://img.shields.io/badge/.NET-10%20LTS%20%7C%20C%23%2014-1f2229?style=flat-square" alt=".NET 10 LTS"></a>
  <a href="https://github.com/a1exbart/offline-av-mirror/releases"><img src="https://img.shields.io/badge/targets-win--x64%20%7C%20linux--x64-1f2229?style=flat-square" alt="Targets"></a>
  <a href="LICENSE"><img src="https://img.shields.io/badge/license-Apache--2.0-1f6b3a?style=flat-square" alt="Apache-2.0 License"></a>
</p>

<p>
  <a href="#quick-start">Quick Start</a> ·
  <a href="#interface-preview">CLI &amp; GUI</a> ·
  <a href="#architecture">Architecture</a> ·
  <a href="#supported-profiles--benchmarks">Profiles &amp; Benchmarks</a> ·
  <a href="#design-philosophy--non-goals">Design &amp; Non-Goals</a> ·
  <a href="#supply-chain-verification">Verification</a> ·
  <a href="#documentation--license">Docs</a>
</p>

</div>

---

Download **Kaspersky** (`KESL 12.2 / 12.4`, `KES Windows 12.8.0.505 / 12.12.0.522 AES-56`, plus an editable `config/profiles.json` pool) and **Dr.Web** (Linux / Windows) antivirus databases on a connected workstation, carry them across an air gap, and update offline endpoints using each vendor's native update-from-folder flow.

One trimmed self-contained binary (`~22 MB` on Windows, zero runtime dependencies) with both an Avalonia desktop UI and a scriptable headless CLI.

*(Kaspersky and Dr.Web are trademarks of their respective owners. This project is an independent open-source utility, not affiliated with or endorsed by either vendor.)*

## Quick Start

### Desktop Window (GUI)

Download `offline-av-mirror-win-x64.exe` (or `offline-av-mirror-linux-x64`) from [GitHub Releases](https://github.com/a1exbart/offline-av-mirror/releases) and run it with no arguments:

- On Windows GUI launch, the executable automatically bootstraps an adjacent `OfflineAvMirror/` portable home (`config/`, `mirrors/`, `archives/`) and runs from inside it so downloaded bases, custom profiles, and remembered Dr.Web keys stay in one organized folder.
- Choose **Kaspersky** or **Dr.Web**, select product versions, and click **Download**. Use **Pause / Resume** or **Stop & save progress** at any time without losing completed files.

### Command Line (CLI)

```console
# Inspect the active Kaspersky profile pool and verify CDN reachability (no payload downloaded)
$ offline-av-mirror profiles list
$ offline-av-mirror download --vendor kaspersky --profile all --dry-run

# Mirror individual profiles into mirrors/kaspersky/<id>/current/
$ offline-av-mirror download --vendor kaspersky --profile kesl-12.4 --profile kesw-12.12-aes56 --out /media/usb

# Or merge all selected profiles into one deduplicated mirror + archive with .sha256
$ offline-av-mirror download --vendor kaspersky --profile all --merge --archive --out /media/usb

# Export editable profile pool template (add/edit/disable versions without rebuilding)
$ offline-av-mirror profiles export --out /media/usb/config/profiles.json

# Dr.Web (resumable slot mode with remembered key/zone support)
$ offline-av-mirror download --vendor drweb --line unix --resume --archive --out /media/usb

# Check or apply a SHA-256-verified self-update from GitHub Releases
$ offline-av-mirror update --check
```

<details>
<summary><b>CLI Options Reference &amp; Exit Codes</b></summary>

| Option | Meaning |
| --- | --- |
| `--vendor kaspersky\|drweb` | Vendor to mirror (auto-detected when `--profile` or `--merge` is passed) |
| `--profile ID` | Kaspersky profile ID (repeatable, or `all`) |
| `--merge` | Combine selected Kaspersky profiles into `mirrors/kaspersky/combined/current/` |
| `--profiles FILE` | Custom `profiles.json` overlay to add, tune, or disable versions |
| `--dry-run` | Crawl Kaspersky XML indexes and print counts without downloading payloads |
| `--jobs N` | Parallel Kaspersky download streams (default: `16`) |
| `--out DIR` | Portable home / output directory (default: current directory) |
| `--key FILE` | Dr.Web license key (default: remembered `config/drweb/drweb32.key` or `drweb32.key`) |
| `--zone FILE` | Dr.Web zone file (`zone.ini` / `drwzones.xml`) |
| `--line unix\|windows` | Dr.Web update line when `--zone` is omitted (default: `unix`) |
| `--resume` | Persist `.stage/stage-state.json` checkpoint for Dr.Web zero-loss resume |
| `--archive` | Pack finished mirror into `.tar.gz` / `.zip` with a `.sha256` file |
| `--proxy HOST:PORT` | Route HTTP traffic through a proxy |

Exit codes: `0` done, `1` failed, `2` invalid usage, `130` interrupted (progress kept in `.stage/` for Kaspersky and `--resume` runs). Set `OFFLINE_AV_MIRROR_LANG=en` or `ru` to override UI/CLI language.

</details>

---

## Interface Preview

### CLI (`profiles list` &amp; Live `--dry-run`)

<img src="assets/cli-preview.svg" alt="offline-av-mirror CLI preview showing profiles list and live dry-run output" width="100%">

### Avalonia Desktop GUI (Kaspersky / Dr.Web, Pause &amp; Checkpoint Resume)

<img src="assets/gui-preview.svg" alt="offline-av-mirror Avalonia desktop window preview" width="100%">

---

## Architecture

```mermaid
flowchart LR
    CDN["Vendor Update CDN\nKaspersky dnl-01..19 (16 streams)\nDr.Web zone mirrors (X-DrWeb-Validate)"]
    STAGE[".stage/ Workspace\nPer-file .part -> atomic move\nstage-state.json checkpoint + PauseController"]
    CACHE["Incremental Cache\nHardlink / copy unchanged files\nfrom current/ (2:DSKM2 > 1:DSKM > Date)"]
    CURRENT["current/ Atomic Mirror\nSwapped via current.prev rollback\nAlways complete and verifiable"]
    AIRGAP["Air-Gap Transfer\nFolder or .tar.gz/.zip + .sha256\nOffline KESL / KESW / Dr.Web update"]

    CDN --> STAGE
    CACHE -.->|"0 network bytes"| STAGE
    STAGE -->|"Prune + Validate + Swap"| CURRENT
    CURRENT -->|"USB / Archive"| AIRGAP
```

### Portable Home Layout

```text
OfflineAvMirror/
├── config/
│   ├── settings.json                   remembered GUI preferences
│   ├── profiles.json                   editable Kaspersky profile pool
│   └── drweb/                          remembered key & zones (never copied to mirrors/archives)
├── mirrors/
│   ├── kaspersky/
│   │   ├── kesl-12.2/current/          index/ + updates/ + updaters/
│   │   ├── kesl-12.4/current/
│   │   ├── kesw-12.8-aes56/current/
│   │   ├── kesw-12.12-aes56/current/
│   │   └── combined/current/           when --merge is enabled
│   └── drweb/
│       ├── unix/current/vdb64/
│       └── windows/current/Dr.Web Update Mirror/
└── archives/                           optional .tar.gz / .zip + .sha256
```

---

## Supported Profiles &amp; Benchmarks

| Profile ID / Line | Vendor Product | Catalog Mapping | Live Crawl Count | Disk / Notes |
| --- | --- | --- | --- | --- |
| `kesl-12.2` | KESL 12.2 (Linux x64) | `KSLS 12.2.0.2412` | `119` XML + `5,839` files | `blst=True`, `msi=0`, x64 bases only |
| `kesl-12.4` | KESL 12.4 (Linux x64) | `KSLS 12.4.0.1225` | `123` XML + `5,845` files | **`868 MiB`**, cold `03:43`, repeat `00:04`, offline `BasesApplied` in `29s` |
| `kesw-12.8-aes56` | KES Windows 12.8.0.505 (AES-56) | `KES 21.20.8.505` | `197` XML + `12,126` files | `blst=True`, `msi=0` (`KES11_CM56` MSI upgrades off by default) |
| `kesw-12.12-aes56` | KES Windows 12.12.0.522 (AES-56) | `KES 21.24.8.522` | `197` XML + `12,127` files | `blst=True`, `msi=0` (`KES11_CM56` MSI upgrades off by default) |
| `combined` (`--merge`) | All 4 Kaspersky profiles merged | Union `index/` + `updates/` | `237` XML + `17,068` files | **−53% file deduplication** vs separate slots |
| `drweb` (`unix` / `windows`) | Dr.Web Linux &amp; Windows | `zone.ini` / `drwzones.xml` | Per zone index | SHA-256 + size verified per file, `.stage/` resume |

- **Binary footprint:** `22 MB` trimmed single-file `win-x64` (`PublishSingleFile` + `PublishTrimmed`, `OfflineAvMirror.Core` 100% AOT/trim-clean).
- **Offline apply:**
  - **Kaspersky (KESL):** `kesl-control --set-settings 6 --add-source /path/to/current && kesl-control --start-task 6`
  - **Kaspersky (KES Windows / KSC):** point the local update task source at `mirrors/kaspersky/<profile>/current/`
  - **Dr.Web (Linux):** `drweb-ctl update --from /path/to/mirrors/drweb/unix/current`
  - **Dr.Web (Windows):** point the product's update-from-folder setting at `Dr.Web Update Mirror`

---

## Design Philosophy &amp; Non-Goals

### When It Fits Best

- **Air-Gapped &amp; Certified Perimeters:** Transfers only verified antivirus bases and blacklists without modifying installed product binaries (`KES11_CM56` full MSI upgrades and Dr.Web `comps` are excluded by default).
- **Unreliable Links &amp; Portable Media:** Every completed file is checkpointed in `.stage/stage-state.json`; `current/` is swapped atomically only after full completion and stale-file pruning.
- **Zero-Install Operations:** Single self-contained binary on Windows and Linux with an editable `config/profiles.json` pool for future product versions.

### Design Trade-offs &amp; Non-Goals

- **No Antivirus Installation or Host Mutation:** The tool only downloads and verifies files; it never installs, patches, or reconfigures local security software.
- **No Built-in Keys or License Bypass:** Kaspersky public mirrors require no license; Dr.Web requires your own valid `drweb32.key` (stored locally in `config/drweb/` if remembered, never logged, never copied into mirrors or archives).
- **Zero Telemetry:** No analytics, update pings, or background services.

---

## Supply-Chain Verification

Every GitHub Release ships `SHA256SUMS.txt`, Keyless Sigstore Cosign bundles (`.bundle`), an SPDX-2.3 SBOM (`.spdx.json`), and GitHub SLSA Build Provenance:

```bash
# 1. Verify SHA-256 checksum
sha256sum -c SHA256SUMS.txt --ignore-missing

# 2. Verify Keyless Sigstore Cosign signature (OIDC)
cosign verify-blob \
  --bundle offline-av-mirror-linux-x64.bundle \
  --certificate-identity-regexp '^https://github\.com/a1exbart/offline-av-mirror/\.github/workflows/ci\.yml@refs/(tags/v.*|heads/main)$' \
  --certificate-oidc-issuer 'https://token.actions.githubusercontent.com' \
  offline-av-mirror-linux-x64

# 3. Verify GitHub SLSA Build Provenance
gh attestation verify offline-av-mirror-linux-x64 --repo a1exbart/offline-av-mirror
```

---

## Documentation &amp; License

- **Protocol Specs:** [Kaspersky Mirror Protocol](docs/kaspersky-protocol.md) · [Dr.Web Mirror Protocol](docs/protocol.md)
- **AI-Agent Context:** [llms.txt](llms.txt) · [Agent Skill](skills/offline-av-mirror/SKILL.md)
- **Governance &amp; Security:** [Security Policy](SECURITY.md) · [Contributing](CONTRIBUTING.md) · [Changelog](CHANGELOG.md) · [Code of Conduct](CODE_OF_CONDUCT.md)

```bash
task check   # dotnet format --verify-no-changes + Release build + xUnit tests
```

Released under the [Apache-2.0 License](LICENSE). See [NOTICE](NOTICE) for attribution details.
