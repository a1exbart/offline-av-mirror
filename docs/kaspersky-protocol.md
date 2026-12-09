# Kaspersky Update Mirror Protocol & Fast Downloader Specification

This document specifies how to mirror Kaspersky antivirus databases (both
**Linux** and **Windows** product lines) directly over HTTP in parallel, with
per-file incremental caching and zero-loss resume — replacing the slow
single-threaded vendor `UpdateUtility-Console` (KUU).

Everything below was empirically verified against live public Kaspersky CDN
mirrors and a clean offline **KESL 12.4.0-1225** installation
(`EventType=BasesIntegrityCheckOk` -> `BasesAttached` -> `BasesApplied`,
zero `ModuleNotDownloaded` errors).

## 1. Unified CDN & Transport (Shared by Linux and Windows)

Kaspersky uses **the same CDN hosts and the same root XML indexes** for all
product lines (Linux `KSLS`, Windows `KES`/`KESW`, `KSWS`, `KSC`, etc.).

- **Mirrors:** `http://dnl-01.geo.kaspersky.com` through
  `http://dnl-19.geo.kaspersky.com` (19 regional mirrors, round-robin +
  per-file failover across up to 4 mirrors on retry).
- **Transport:** Plain HTTP (`http://`). Public `dnl-*.geo.kaspersky.com`
  endpoints do not use public WebPKI TLS certificates; cryptographic integrity
  is enforced by Kaspersky's own embedded **DSKM / DSKM2** signatures appended
  to every XML index and every module, verified offline by the target antivirus
  engine (`BasesIntegrityCheckOk`).
- **Admission:** No license key or authentication header is required to fetch
  public update mirrors.

## 2. Root Entry Indexes

Crawl starts from these four root indexes (paths relative to the CDN root):

1. `index/u1313g.xml` (legacy/universal catalog)
2. `index/u1901g.xml` (modern primary catalog)
3. `index/retr1901-u1313g.xml` (retranslation index)
4. `updaters/updater.xml` (updater metadata)

Every fetched XML index is itself part of the output mirror and must be saved
at its exact relative path (e.g. `index/u1901g.xml`, `updates/apd/...xml`).

## 3. XML Format & Parsing Rules (Empirically Proven Traps)

Each XML file has a trailing binary/ASCII DSKM signature block after
`</Update>`. Slice strictly from the first `<Update` through `</Update>`
before passing to an XML parser.

### 3.1 Single vs. Tabular Elements

Indexes declare sub-indexes, modules, and key blacklists in **three tag pairs**:

- `<Index .../>` and `<Indexes Item="col1;col2;..." List="row1;row2;..." />`
- `<File .../>` and `<Files Item="..." List="..." />`
- `<Blst .../>` and `<Blsts Item="..." List="..." />`

**Trap #1 — Do NOT skip `<Blst>` / `<Blsts>`:** Key blacklists (e.g.
`updates/blst/bl0051.dat`) live in `<Blst>`/`<Blsts>` rather than
`<File>`/`<Files>`. Missing them causes `ModuleNotDownloaded` on target update.

**Trap #2 — Escaped delimiters inside `List="..."`:** Rows are separated by `;`
and columns within a row by `|`, **but literal `;`, `|`, and `\` are backslash-
escaped** (e.g. `!KSE\|KSH\|KSMO` or `\\|`). A naive `.Split(';')` /
`.Split('|')` corrupts paths and produces 404s. Always parse with an
escape-aware splitter (`SplitUnescaped`) that unescapes `\sep` and `\\`.

**Trap #3 — Inline `<File>` elements:** Some `<File>` nodes carry inline XML
text content instead of a remote downloadable artifact; skip elements with
non-whitespace inner text.

### 3.2 Path Resolution & Traversal Protection

Relative paths are composed as `NormalizeRelativePath(dir(currentXml), SrvPath, Name)`:

- Normalize `\` to `/`, collapse `.` and `..`.
- Reject any path escaping root (`..` on empty stack) or containing `:`.
- Resulting path is used verbatim for both the CDN URL (`{mirror}/{rel}`) and
  the mirror output directory (`{mirrorRoot}/{rel}`).

### 3.3 `App` Matching Semantics (Whitelist vs. Blacklist + Wildcards)

The `App` attribute appears both on the root `<Update App="...">` element and
on individual `<Index>` / `<File>` / `<Blst>` rows.

- Empty or `*` matches every product (**Trap #4:** root `<Update App="*">` is
  common on shared security modules like `qscan.esm`, `licensing_efd.esm`,
  `response.esm` — failing to accept `*` drops them).
- Semicolon-separated rules (`;`) contain positive rules (`KSLS 12.[2,4].*`)
  and negated rules prefixed with `!` (`!KAV|KIS;KIS 21.*`).
- **Trap #5 — Mixed `!` + positive rules = Blacklist mode:** When **any**
  negated (`!`) rule is present, the entry matches by default **unless** a
  negated rule matches and no positive rule re-includes it. Whitelist mode
  applies **only** when there are zero `!` rules. Treating `!A|B;B 5.1` as
  whitelist drops `unmod-apd-1901g.xml`, `unmod-apu-1901g.xml`,
  `unmod-config-1901g.xml`, and `appcat.xms`.
- Each rule splits into `<Name1|Name2|...> [verSeg1.verSeg2...]`. Version
  segments support exact integers (`12`), wildcard (`*`), and bracket ranges
  (`[2,4]` or `[1-5]`).

### 3.4 Component (`CompID`/`AppID`) and OS/Arch Filtering

To avoid downloading unrelated architectures (`i386`, `arm64`, `e2k`, `mips`,
`ppc`) and other operating systems, filter by a target **ProductProfile**:

| Profile Field | Linux Example (`KESL 12.4`) | Windows Example (`KESW 12.x` / `KSWS`) |
| --- | --- | --- |
| `AppCode` | `KSLS` | `KES` (or `KESW` / `KSWS` per catalog) |
| `Version` | `12.4.0.1225` (or `12.2.0.2412`) | e.g. `21.18.x` / `12.x` (exact `App` in `u1901g.xml`) |
| `OS` | Linux (reject `win`/`mac`/`android`/`solaris`/`freebsd` unless `linux`) | Windows (reject `linux`/`mac`/`android`/`solaris`/`freebsd` unless `win`) |
| `Arch` | `x64`, `x64l`, `x86_64`, `amd64`, `*`, `all` | `x64`, `x86`, `i386`, `x86_64`, `amd64`, `*`, `all` (per target) |
| `BaseComponents` | `ADB, APCAT, APD, APU, BLST2, CDB2, CONFIG, ELOC, EMU64L, INTRP, KDB64L, KDBCUT64L, KDBHALF64L, KDSCRL, KSLS12, KSN, OSSL, PLG, QSCAN, SCO, SUPD, SW264L, SW2, UDS, ULKM, UMIDS64L, UPDATER, WA, WCC, WMUF` (+ `RETR1901` & `RETR1901_*` prefix) | Windows equivalents (`KDB`, `KDBX64`, `APCAT`, `BLST2`, `CDB2`, `KSN`, `QSCAN`, `SW2`, `UDS`, `WA`, `WMUF`, `KES*` etc. — verify against `u1901g.xml` + live target update) |
| Path exclusions | Prefix `updates/kdb/x64/` (Windows KDB), fragments `/i386`, `/arm64`, `/a64`, `/e2k`, `/mips`, `/ppc`, `/kdbarm64`, `/kdbel`, `/kdbma64` | Exclude Linux-only `/kdb64l`, `/x64l`, `/nix`, `/arm64`, `/e2k`, `/mac` |

**Trap #6 — Do NOT block `/kdb/x64` as a substring on Linux:**
`updates/rms/kdb/x64/kavbase.rms` IS required by Linux x64 KESL; only the exact
prefix `updates/kdb/x64/` is Windows KDB.

## 4. Incremental Cache, Atomic Swap & Zero-Loss Resume

### 4.1 Deterministic Change-Tag Priority

A file may be referenced by multiple XML indexes (`u1313g.xml` uses `DSKM`,
while `u1901g.xml` uses `DSKM2`).

**Trap #7 — Non-deterministic tag oscillation breaks incremental caching:**
If parallel XML fetches write tags into the file map in arbitrary arrival order,
repeat runs alternate between `DSKM` and `DSKM2` and re-download thousands of
unchanged files. Fix:

1. Prefix tags by strength: `"2:" + DSKM2` > `"1:" + DSKM` > `Date`.
2. Sort fetched XML batches by `RelativePath` before merging, and never let a
   weaker tag overwrite a stronger tag (`2:` beats `1:` beats plain `Date`).

### 4.2 Directory Layout & Checkpoint Resume

Store each product profile under `<root>/<profile-id>/`:

- `current/` + `mirror-state.json`: last verified complete mirror.
- `stage/` + `stage-state.json`: in-progress download workspace.

Algorithm:

1. Load `mirror-state.json` (from `current/`) and `stage-state.json` (from
   `stage/`).
2. Crawl XML indexes in parallel (`MaxDegreeOfParallelism = 12`). Write each
   XML atomically (`.part` -> move) into `stage/`.
3. Deduplicate the target file list (`~5,900` files for KESL 12.4) and run
   `Parallel.ForEachAsync` (`MaxDegreeOfParallelism = 16`):
   - **Cache hit in `stage/`:** if `stageState[rel] == tag` and file exists
     with non-zero size -> reuse immediately.
   - **Cache hit in `current/`:** if `currentState[rel] == tag` and file exists
     with non-zero size -> copy `current/{rel}` -> `stage/{rel}` (or hardlink
     when on the same volume) without hitting the network.
   - **Cache miss:** download from rotating `dnl-01..19` mirror (4 attempts
     across different mirrors) to `.part`, atomically rename into `stage/{rel}`,
     record `stageState[rel] = tag`.
   - Persist `stage-state.json` atomically every 64 files and in a `finally`
     block so cancellation or network outage preserves every completed file.
4. Prune stale files in `stage/` not present in the new manifest, validate
   required index presence (`index/u1901g.xml` or `index/u1313g.xml` +
   `updates/`), atomically swap `stage/` -> `current/` (via `current.prev`
   rollback), and persist `mirror-state.json` (trim-safe source-generated JSON).

## 5. Measured Benchmarks (KESL 12.4, Live Kaspersky CDN)

| Metric | Vendor KUU 4.2 (single-threaded) | Direct Parallel Downloader (16 streams) |
| --- | --- | --- |
| Mirror size on disk | `2.76 GiB` (`12,206` files) | **`867.7 MiB`** (`5,982` files, −69%) |
| Cold download time | Hours | **`03:43`** (~4.13 MB/s) |
| Incremental repeat run | Tens of minutes | **`00:04`** (100% cache reuse) |
| Resume after cancel/drop | Restarts progress | Per-file checkpoint resume |
| Live KESL 12.4 apply | Verified | **`BasesApplied` in 29s** (`0` missing) |

## 6. Verified Windows Profiles & Additional XML Traps

Empirical verification against live `dnl-01..19.geo.kaspersky.com` catalogs
(`u1901g.xml`, `updates/bin/klp-1901g.xml`, `updates/bin/kes11/`,
`updates/bin/kes11_cm56/`, `updates/apcat/apcat-1901g.xml`) confirmed:

1. **Internal `KES` catalog versions for KES Windows 12.x:**
   - **KES Windows 12.8.0.505 (AES-56)** -> `AppCode = KES`, `Version = 21.20.8.505`
   - **KES Windows 12.12.0.522 (AES-56)** -> `AppCode = KES`, `Version = 21.24.8.522`
   - **KESL 12.2 / 12.4** -> `AppCode = KSLS`, `Version = 12.2.0.2412` / `12.4.0.1225`
2. **Bases vs. `KES11_CM56` full MSI upgrades:** `KES11_CM56` (`ObjectType=BIN`)
   contains full multi-language `.msi`/`.cab` product upgrade distributions
   (46 locales, gigabytes of data) that replace binaries on target hosts.
   Default profiles exclude `KES11_CM56` (`includeAppUpgrades: false`) so
   certified offline endpoints receive antivirus bases, blacklists, and `KES11`
   metadata only; operators can opt in per profile via `config/profiles.json`.
3. **Additional XML syntax rules:**
   - **Two-level `List` escaping:** live `apcat-1901g.xml` uses `\\|` inside
     `;`-delimited rows (outer `;` pass unescapes `\\` -> `\` while keeping
     single `\|`, then inner `|` pass unescapes `\|` -> `|`).
   - **Open-ended version ranges:** `KES 21.[13-*].*.*` (`>= 13`).
   - **5th rollout bucket segment:** `KES 21.[13-*].*.*.[0-178257]` and
     `Target="[178258-262143]"` — match all buckets so both `mod` and `unmod`
     sets are mirrored for offline hosts.
   - **`<Patch>` / `<Patches>` tags:** parsed alongside `<File>` / `<Blst>`.

## 7. Implementation in `offline-av-mirror`

1. `KasperskyProfile` + `KasperskyProfileCatalog` ship built-in presets
   (`kesl-12.2`, `kesl-12.4`, `kesw-12.8-aes56`, `kesw-12.12-aes56`) overlaid
   with an editable `config/profiles.json` pool (100% AOT/trim-safe via
   `CoreJsonContext`).
2. `KasperskyCrawler` + `KasperskyMirrorClient` + `KasperskyMirrorJob` support
   both per-profile slots (`mirrors/kaspersky/<id>/current/`) and merged mode
   (`mirrors/kaspersky/combined/current/`), with cooperative pause/resume
   (`PauseController`), `.stage/stage-state.json` checkpoints, hardlink/copy
   cache reuse, stale pruning, and atomic swap.
3. Live smoke verification is built into CLI via
   `offline-av-mirror download --vendor kaspersky --profile all --dry-run`.
