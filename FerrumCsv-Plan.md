# FerrumCsv — plan and build instructions

**Status:** plan only. This file is the shape and order of work for a later implementation session.  
**Do not invent benchmark numbers.** README performance claims ship only after measured harness results exist.  
**Template:** `/Users/patrickkearns/FerrumExcel` (layout, native/managed split, harness honesty rules, CI, NuGet packaging).

---

## Goal

FerrumCsv reads and parses CSV as fast as possible. Rust owns the parse; .NET exposes a thin `Csv.Scan`-style API. Keep the project shape close to FerrumExcel so the two repos stay similar: native scanner, managed ABI wrapper, comparison adapters, harness vs the current fastest .NET CSV libraries, tests, then docs/CI/package.

**NuGet package id:** `Ferrum.Csv`  
**Primary public type:** `Ferrum.Csv.Csv` with `Csv.Scan(...)`  
**Native crate:** `native/ferrum_csv` (cdylib + rlib), binary name patterned as `ferrum_csv` / `libferrum_csv.{dylib|so|dll}`

---

## 1. Mirror FerrumExcel

Skim FerrumExcel and copy the same skeleton with CSV naming. Do not redesign the repo layout unless a CSV-specific need appears later.

### Layout to mirror

| FerrumExcel | FerrumCsv |
| --- | --- |
| `Ferrum.Excel.slnx` | `Ferrum.Csv.slnx` |
| `src/Ferrum.Excel/` | `src/Ferrum.Csv/` |
| `src/Ferrum.Excel.Comparisons/` | `src/Ferrum.Csv.Comparisons/` |
| `native/ferrum_excel/` | `native/ferrum_csv/` |
| `benchmarks/Ferrum.Excel.Benchmarks/` | `benchmarks/Ferrum.Csv.Benchmarks/` |
| `tests/Ferrum.Excel.Tests/` | `tests/Ferrum.Csv.Tests/` |
| `samples/Ferrum.Excel.Sample/` | `samples/Ferrum.Csv.Sample/` |
| `eng/dotnet.sh`, `eng/build.sh`, Windows siblings | same scripts, paths retargeted |
| `Directory.Build.props`, `Directory.Packages.props`, `global.json` | same (net11.0 / SDK 11.0.101 unless FerrumExcel has moved) |
| `.github/workflows/ci.yml` | same matrix and package smoke pattern |
| `artifacts/native/{rid}/`, `artifacts/packages/`, `artifacts/benchmarks/` | same |
| `docs/benchmarks.md`, `docs/progress.md` | same roles |
| `assets/ferrum-logo.png` (optional share/copy) | package icon when packaging |

### Patterns to keep

- **Native/managed split:** Rust crate builds via MSBuild `BuildFerrumNative` into `artifacts/native/{rid}/`, packed under `runtimes/{rid}/native/`. `NativeLibrary.SetDllImportResolver` + `FerrumSkipNativeBuild` for multi-RID pack.
- **ABI:** versioned C ABI (`abi.rs`), status codes (ok / early exit / cancelled / callback exception / error / panic / ABI mismatch), batch view structs, cancel handle — same discipline as Excel.
- **API shape:** static `Csv.Scan` overloads, `CsvBatchCallback`, `CsvScanSettings` (default **1024 rows or 1 MiB**), borrowed `CsvBatch` / `CsvRow` valid only for the callback, `batch.Stop()`, `CancellationToken`, typed accessors.
- **Comparisons project:** adapters for competitor libraries + shared fixtures, checksum helpers, expected totals — harness and tests both consume this.
- **Harness rules (honesty):** same machine; warm = second scan in a fresh process; ≥3 independent launches; matching checksums outside the timed section; every Ferrum warm sample beats every correct competitor warm sample before any “faster” claim; no claim until measured; record machine/OS/SDK/rustc and fixture names in `docs/benchmarks.md` + JSONL under `artifacts/benchmarks/`.
- **CI / package:** matrix `osx-arm64` / `linux-x64` / `win-x64`; upload native artifacts; assemble nupkg; smoke install from local feed; tag `v*` → NuGet trusted publishing (when wired).
- **First RID:** develop and time on **osx-arm64** first; then widen CI and cross-host timing like FerrumExcel.

### Suggested solution folders

```text
Ferrum.Csv.slnx
  /src/          Ferrum.Csv, Ferrum.Csv.Comparisons
  /tests/        Ferrum.Csv.Tests
  /benchmarks/   Ferrum.Csv.Benchmarks
  /samples/      Ferrum.Csv.Sample
native/ferrum_csv/   Cargo.toml, src/{lib,abi,scan}.rs, tests/
eng/
.github/workflows/ci.yml
```

---

## 2. Competitors — who to beat, how to pick them

### Always include (required)

| Package | Why |
| --- | --- |
| **[Sep](https://www.nuget.org/packages/Sep/)** (`nietras`) | Current SIMD-heavy leader in most independent .NET CSV throughput write-ups (incl. ARM NEON). Primary bar for raw parse + field access. |
| **[Sylvan.Data.Csv](https://www.nuget.org/packages/Sylvan.Data.Csv/)** | Mature, low-allocation `DbDataReader`-style reader; historically among the fastest and still a standard comparison. |

### Measure if they look competitive on *this* harness

| Package | Note |
| --- | --- |
| **CsvHelper** | Feature-rich default for many apps; usually slower on raw parse in Sep/Sylvan/bepis-style benches. Recent CsvHelper-published benches (vs Sep/Sylvan on some record/file scenarios) claim wins — **do not assume**; if a warmup run shows it close or ahead on Ferrum fixtures, keep it in the release harness. |
| **NReco.Csv** | Lightweight; often mid-pack vs Sep/Sylvan. Include in an early scout pass; drop from the “must beat every sample” set if clearly behind. |
| **FourLambda.Csv** (or similarly named micro-parsers) | Appears near Sep on some UTF-8 “skip to end” public benches. Scout once; promote only if it is correct and competitive on Ferrum fixtures. |

### How to pick the final harness set

1. Lock fixture files and a fixed consumption model (see §5–§6): e.g. file open → parse → touch the same projected columns every accepted row → dispose; checksum outside the timer.
2. Run a **scout pass** on osx-arm64 with Sep, Sylvan.Data.Csv, CsvHelper, and any other NuGet/known-bench contender that looks fast on the same workload class (UTF-8 file read, not only in-memory `string`).
3. Keep every library that is **correct** (matching row counts + checksum) and within striking distance of the leader on warm medians.
4. The **release claim bar** is: Ferrum warm samples beat **every** remaining correct competitor’s warm samples on the claimed fixtures/workloads (same honesty rule as FerrumExcel). If Sep alone is the closest, say so; do not quietly drop a faster correct reader.
5. Re-check NuGet versions at harness time; pin versions in `Directory.Packages.props` and record them in `docs/benchmarks.md`.

**Research snapshot (planning only — not Ferrum results):** public material (Sep README / nietras posts, Sylvan package page, bepis.io CSV bench, Joel Verhagen’s parser survey, Lemire’s 2024 C# CSV post) consistently puts **Sep** at or near the top for raw parse; **Sylvan.Data.Csv** next among mainstream libraries; **CsvHelper** usually slower for parse-only, with occasional scenario-dependent claims. FerrumCsv must re-measure — do not copy those numbers into the README.

---

## 3. Performance bar (honesty)

Copy FerrumExcel’s claim discipline:

- Same machine for a given claim table; name OS, CPU, .NET SDK, rustc.
- **Warm** = second scan in a **fresh process** (`--child`-style launches).
- At least **three** independent launches for release numbers.
- Checksums compared **outside** the timed section; fixture generation and console I/O excluded.
- Timed work includes file open through consumption of the projected fields on every accepted row, including disposal.
- **Bar:** every Ferrum warm sample beats every correct competitor warm sample on each claimed fixture × workload (e.g. filtered / unfiltered, 100k / 1M).
- Peak RSS / working set may be reported but does not replace the speed bar.
- **No README “faster than …” until those numbers exist.** Placeholder prose is fine (“harness TBD”); invented tables are not.

---

## 4. Suggested public API sketch

Namespace `Ferrum.Csv`. Mirror Excel naming with CSV-specific parameters (no worksheet name).

```csharp
using Ferrum.Csv;

long count = 0;

Csv.Scan(
    path: "policies.csv",
    // Optional: delimiter, hasHeader, culture — keep v1 options small and explicit.
    columns: ["PolicyId", "Region", "PremiumCents"],  // header names or ordinals — pick one v1 rule and document it
    filter: CsvFilter.AtLeast("PremiumCents", 100_000), // optional; apply in Rust before ABI when possible
    settings: CsvScanSettings.Default, // MaxRows = 1024, MaxBytes = 1 MiB
    onBatch: batch =>
    {
        foreach (var row in batch)
        {
            count++;
            _ = row.GetString(0);
            _ = row.GetString(1);
            _ = row.GetInt64(2);
        }
        // batch.Stop();
    },
    cancellationToken: CancellationToken.None);
```

### Types (sketch)

| Type | Role |
| --- | --- |
| `Csv` | Static entry; overload set like `Excel.Scan` |
| `CsvBatchCallback` | `void(CsvBatch batch)` |
| `CsvScanSettings` | `MaxRows`, `MaxBytes` |
| `CsvBatch` | `ref struct`; `RowCount`, `ColumnCount`, indexer, `Stop()` |
| `CsvRow` | Borrowed; `RowNumber` (1-based source), `GetString` / `GetUtf8`, `GetInt64`, `GetDouble`, null checks; `Copy` for owned values |
| `CsvFilter` | Start with `AtLeast(column, long)` if filter stays in scope; otherwise ship unfiltered Scan first |
| `CsvException` | Code + row/column when known |
| `CsvScanOptions` (optional) | Delimiter (default `,`), quote, header present, UTF-8 only for v1 |

### v1 product bounds (keep narrow)

- Local UTF-8 CSV files (RFC 4180-ish: commas, quotes, CRLF/LF).
- Column projection + synchronous batch callback.
- Optional numeric lower-bound filter in native code when it helps the harness.
- No object mapping, no `DbDataReader`, no write path, no async scan API in v1 unless forced by competitor fairness (prefer sync file→consume like Excel).
- 64-bit only; RIDs `osx-arm64`, then `win-x64` / `linux-x64`.

### Batch callback contract

- Invoked on the calling thread, once per non-empty batch.
- `CsvBatch` / `CsvRow` / `GetUtf8` spans die when the callback returns.
- `Stop()` ends after the current callback; cancel → `OperationCanceledException`; callback exceptions rethrown after native cleanup.

---

## 5. Fixture ideas

Generate deterministically (same idea as FerrumExcel `PolicyWorkbook` / `PolicyExpectations`), emit `.csv` instead of `.xlsx`.

| Fixture | Purpose |
| --- | --- |
| `policies-100000.csv` | Wide-ish (e.g. ~40 cols), mixed text + integral `PremiumCents`; primary warm claim size |
| `policies-1000000.csv` | Same schema at 1M rows; scale claim |
| Narrow / quoted stress | Quoted fields with commas, escaped quotes, embedded newlines |
| Header-only + empty rows | Correctness edge cases for tests, not necessarily timed |
| No-quote dense numeric | Scout SIMD / memchr paths; optional secondary timing |

**Generation rules:** fixed regions, `PolicyId` / `PremiumCents` formulas, known filter threshold (e.g. `PremiumCents ≥ 100_000` → exact accepted counts). Shared checksum of projected columns across Ferrum and every competitor adapter.

Store large generated files under `artifacts/` (gitignored) or regenerate in the harness; keep generators in `Ferrum.Csv.Comparisons`.

---

## 6. Build order (follow in sequence)

A later session should not re-decide shape — execute these stages in order.

### Stage A — Scaffold (empty behavior OK)

1. Init git repo in `/Users/patrickkearns/FerrumCsv` if not already.
2. Copy/adapt from FerrumExcel: `global.json`, `Directory.Build.props`, `Directory.Packages.props`, `.gitignore`, `.gitattributes`, `eng/*`, MIT license / CoC stubs as desired.
3. Create `Ferrum.Csv.slnx` and empty projects: `Ferrum.Csv`, `Ferrum.Csv.Comparisons`, `Ferrum.Csv.Tests`, `Ferrum.Csv.Benchmarks`, `Ferrum.Csv.Sample`.
4. Stub `native/ferrum_csv` Cargo crate (`cdylib`+`rlib`, release LTO/codegen-units like Excel).
5. Wire MSBuild native build + copy into `artifacts/native/{rid}/` (clone `Ferrum.Excel.csproj` targets; rename lib to `ferrum_csv`).
6. Smoke: `cargo build --release` and `dotnet build` on osx-arm64.

### Stage B — Rust scanner

1. Implement streaming CSV parse in Rust (`scan` module): delimiter/quote/newline state machine; prefer `memchr` / SIMD-friendly hot paths where measured.
2. Column projection by header name (or document ordinal-only if simpler for first green path — prefer headers to match Excel’s column list).
3. Optional `AtLeast` filter before rows are staged for the ABI.
4. Batch assembly: flush on MaxRows / MaxBytes.
5. Native unit tests with tiny fixtures under `native/ferrum_csv/tests/`.
6. Optional CLI bin `ferrum-csv` for local timing without .NET.

### Stage C — ABI + thin .NET API

1. Define C ABI structs/callbacks in `abi.rs` (batch view, cell kinds, cancel, status codes, ABI version).
2. P/Invoke layer in `Ferrum.Csv/Native/*`.
3. Implement `Csv.Scan` overload surface, `CsvBatch` / `CsvRow`, settings, exceptions.
4. DllImport resolver + pack layout for `runtimes/{rid}/native/`.
5. Sample project that scans a generated CSV and prints counts.

### Stage D — Fixtures + comparison adapters

1. CSV generator + expectations + checksum helpers in `Ferrum.Csv.Comparisons`.
2. Adapters implementing a shared `ICsvReader.Scan(...)` (or equivalent) for **Ferrum**, **Sep**, **Sylvan.Data.Csv**, and scout adapters for CsvHelper / others.
3. Normalize consumption so every reader touches the same fields and produces the same checksum.

### Stage E — Harness vs Sep / Sylvan (and survivors)

1. Port FerrumExcel harness patterns: `--child`, warm/cold, `--release`, JSONL under `artifacts/benchmarks/`, optional BenchmarkDotNet mode.
2. Scout competitors; lock the final reader list and package versions.
3. Run ≥3 launches on osx-arm64 for 100k and 1M, filtered and unfiltered (if filter exists).
4. Only then draft claim tables. If Ferrum is not ahead, optimize Rust/ABI (do not weaken honesty rules).

### Stage F — Tests

1. Managed tests: headers, projection, quotes/escapes, empty fields, filter, `Stop()`, cancel, bad UTF-8 / malformed quotes → `CsvException`.
2. Checksum parity: Ferrum vs Sep (and Sylvan) on generated fixtures.
3. `cargo test` in CI.

### Stage G — Docs, CI, package

1. README: API, bounds, build commands — **performance section only after Stage E numbers**.
2. `docs/benchmarks.md` + `docs/progress.md`.
3. CI matrix like FerrumExcel (`macos-15` / `ubuntu-24.04` / `windows-2022`), native artifact upload, pack, smoke consume `Ferrum.Csv` from the nupkg.
4. `dotnet pack` → `artifacts/packages`; PackageId **`Ferrum.Csv`**.
5. Multi-RID timing on Windows/Linux when ready; widen claims the same way FerrumExcel did (closest competitor named; every-sample rule).

---

## 7. Suggested commands (after scaffold exists)

```bash
./eng/dotnet.sh build Ferrum.Csv.slnx -c Release
cargo test --manifest-path native/ferrum_csv/Cargo.toml
./eng/dotnet.sh test tests/Ferrum.Csv.Tests -c Release
./eng/dotnet.sh run --project samples/Ferrum.Csv.Sample -c Release -- /path/to/file.csv
./eng/dotnet.sh run --project benchmarks/Ferrum.Csv.Benchmarks -c Release -- --rows 1000
./eng/dotnet.sh run --project benchmarks/Ferrum.Csv.Benchmarks -c Release -- --release
./eng/dotnet.sh pack src/Ferrum.Csv/Ferrum.Csv.csproj -c Release -o artifacts/packages
```

---

## 8. Out of scope for v1 (unless forced)

- Writing CSV.
- Async parse API, parallel multi-file scan, object materialization.
- Non-UTF-8 encodings, exotic dialects (unless a competitor fairness issue appears).
- Claiming cross-platform wins before those hosts are measured.
- Publishing NuGet before CI smoke + documented harness results.

---

## 9. Definition of done (first release candidate)

- [ ] Repo mirrors FerrumExcel layout with CSV names.
- [ ] `Csv.Scan` + batch callback works on osx-arm64 with native `ferrum_csv`.
- [ ] Harness includes Sep and Sylvan.Data.Csv; other libs kept only if competitive and correct.
- [ ] Honesty bar met on documented fixtures; raw JSONL saved.
- [ ] Tests + CI for three RIDs; `Ferrum.Csv` nupkg smokes.
- [ ] README claims match measured tables only.
