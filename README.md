# Ferrum.Csv

![Ferrum](https://raw.githubusercontent.com/kearns2000/FerrumCsv/main/assets/ferrum-logo.png)

[![.NET](https://img.shields.io/badge/.NET-11.0-512BD4?logo=dotnet&logoColor=white)](https://dotnet.microsoft.com/download/dotnet/11.0)
[![Rust](https://img.shields.io/badge/rust-1.92%2B%20%7C%20edition%202021-000000?logo=rust)](https://www.rust-lang.org)
[![Platform](https://img.shields.io/badge/platform-osx--arm64%20%7C%20win--x64%20%7C%20linux--x64-lightgrey)](#limits)
[![License: MIT](https://img.shields.io/badge/license-MIT-blue.svg)](LICENSE)

Ferrum.Csv reads one local UTF-8 CSV file. Rust parses the file. .NET exposes `Csv.Scan`: project columns by header name, optionally apply a numeric lower bound before rows cross the ABI, and consume matching rows through synchronous batches.

On the machine in [docs/benchmarks.md](https://github.com/kearns2000/FerrumCsv/blob/main/docs/benchmarks.md), every Ferrum warm sample was faster than every Sep 0.19.0, Sep-with-quotes-disabled, and Sylvan.Data.Csv 1.4.4 warm sample for the 100,000-row and 1,000,000-row policies files, filtered and unfiltered. That is one Apple M2 Ultra running macOS, .NET 11.0.1, and rustc 1.92.0, recorded 2026-12-13. Windows and Linux have not been timed. On the 1,000,000-row file Ferrum's slowest warm samples were 372,245 µs unfiltered and 251,400 µs filtered. The fastest other warm samples were Sylvan.Data.Csv at 416,703 µs and 382,243 µs. Ferrum's peak resident set on that file was 348 MB, against about 58 MB for Sep, because Ferrum maps the file.

```csharp
using Ferrum.Csv;

long count = 0;
long totalCents = 0;

Csv.Scan(
    path: "policies.csv",
    columns: ["PolicyId", "Region", "PremiumCents"],
    filter: CsvFilter.AtLeast("PremiumCents", 100_000),
    onBatch: batch =>
    {
        foreach (var row in batch)
        {
            count++;
            totalCents += row.GetInt64(2);
        }
    });

Console.WriteLine($"{count} policies, {totalCents} cents");
```

## Features

What `Csv.Scan` does:

- Reads one local UTF-8 CSV file (RFC 4180-ish commas, quotes, CR/LF and LF).
- Projects an ordered list of header names. Names match the header text exactly, including case. Without a header, pass zero-based ordinals such as `"0"` and set `CsvScanOptions.HasHeader` to false. Multi-digit ordinals have no leading zeros.
- Applies `CsvFilter.AtLeast` in the native scanner before transferring accepted rows. The filter column is resolved on its own and can be left out of `columns`. A blank filter value rejects the row. A non-numeric filter value throws `CsvException`.
- Delivers results through a synchronous `onBatch` callback (default batch: 1,024 accepted rows or 1 MiB, whichever comes first).
- Supports `batch.Stop()`, `CancellationToken`, and typed accessors (`GetString` / `GetUtf8`, `GetInt64`, `GetDouble`, null checks).
- Treats a field as `Int64` when it is an optional minus and digits, with no leading zero, and it fits in `Int64`. A finite value with a decimal point or an exponent is `Float64` when its integer part has no extra leading zero (`0.5` is a float, `00.5` stays text). Everything else is text, including leading zeroes. An unquoted empty field is null. A quoted empty field is an empty string.
- Ships a local NuGet layout with the host native binary under `runtimes/{rid}/native/`.

What it does not do: write CSV, map objects, expose `DbDataReader`, scan asynchronously, or read non-UTF-8 encodings.

## Quick start

### Prerequisites

- **.NET SDK 11.0.101**. On Windows this repo keeps it under `.dotnet/` and `eng/dotnet.ps1` selects it. Elsewhere use `./eng/dotnet.sh`. Neither script changes a machine-wide install.
- **Rust 1.92+** and Cargo. The native crate is `native/ferrum_csv`.
- A **64-bit** process. Develop and time on `osx-arm64` first. `win-x64` and `linux-x64` are in CI.

### Install

`Ferrum.Csv` 0.1.0 is packed from this repo. nuget.org does not list it yet. A pack contains the native binary for the machine that built it (`osx-arm64`, `win-x64`, or `linux-x64`).

```bash
./eng/dotnet.sh pack src/Ferrum.Csv/Ferrum.Csv.csproj -c Release -o artifacts/packages
./eng/dotnet.sh add path/to/App.csproj package Ferrum.Csv --version 0.1.0 --source ./artifacts/packages
```

On Windows, run the same commands with `eng/dotnet.ps1`.

### Build, test, pack

```bash
./eng/dotnet.sh build Ferrum.Csv.slnx -c Release
cargo test --manifest-path native/ferrum_csv/Cargo.toml
./eng/dotnet.sh test tests/Ferrum.Csv.Tests -c Release
./eng/dotnet.sh run --project samples/Ferrum.Csv.Sample -c Release -- /path/to/policies.csv
./eng/dotnet.sh run --project benchmarks/Ferrum.Csv.Benchmarks -c Release -- --rows 1000
./eng/dotnet.sh run --project benchmarks/Ferrum.Csv.Benchmarks -c Release -- --release
./eng/dotnet.sh pack src/Ferrum.Csv/Ferrum.Csv.csproj -c Release -o artifacts/packages
```

`./eng/build.sh` builds and tests the solution in Release.

## Usage

There is an unfiltered overload, a `CsvScanSettings` argument, a `CsvScanOptions` argument, and a `CancellationToken`.

```csharp
Csv.Scan(
    path: path,
    columns: ["PolicyId", "Region", "PremiumCents"],
    filter: CsvFilter.AtLeast("PremiumCents", 100_000),
    options: CsvScanOptions.Default, // comma, quote, header present
    settings: CsvScanSettings.Default, // 1024 rows or 1 MiB
    onBatch: batch =>
    {
        foreach (var row in batch)
        {
            _ = row.RowNumber;
            _ = row.GetString(0);
            _ = row.GetString(1);
            _ = row.GetInt64(2);
        }
        // batch.Stop(); // finish after this callback
    },
    cancellationToken: CancellationToken.None);
```

### Callbacks and lifetimes

`Csv.Scan` invokes `onBatch` on the calling thread, once per non-empty batch. `CsvBatch` and `CsvRow` are valid only until that callback returns. `GetUtf8` is a span into the batch buffer and dies with the callback. `GetString` and `CsvRow.Copy` allocate owned values that remain valid after later batches and after the scan returns. Short repeated text (at most four bytes, and only the first 64 distinct values) is interned for the rest of the scan, so `GetString` returns the same instance.

`batch.Stop()` finishes the current callback and does not deliver another batch. An exception thrown from the callback is rethrown after the native scan has cleaned up. A cancelled token throws `OperationCanceledException` and is distinct from `Stop()`.

### Values and errors

`RowNumber` is the 1-based line where the record starts. A quoted field can continue onto later lines.

`GetInt64` requires `CsvCellKind.Int64` and throws `InvalidOperationException` for any other kind. A leading zero keeps the field as text, so `GetInt64` throws on it. `GetDouble` accepts `Float64` and widens `Int64`. `GetString` and `GetUtf8` require text. `IsNull` is the check for an unquoted empty field.

Delimiter and quote are single bytes. They must differ from each other, and neither may be CR, LF, or NUL. The default is a comma and `"`.

`CsvException.Code`, `Row`, and `Column` identify the failure. Row and column are one-based when the failure is a field, and zero otherwise. Codes callers hit include `EmptyName`, `DuplicateName`, `HeaderNotFound`, `AmbiguousHeader`, `NonNumericFilter`, `InvalidSettings`, `Malformed` (an unclosed quote), `BadUtf8` (a projected field), `Io`, and `Unsupported` (a file larger than 4 GiB).

## Performance

The harness times file open through reading `PolicyId`, `Region`, and `PremiumCents` on `policies-100000.csv` (28 MB) and `policies-1000000.csv` (294 MB). Warm is the second scan in a fresh process. Three launches. Checksums matched and were not inside the timer. Full tables and peak RSS are in [docs/benchmarks.md](https://github.com/kearns2000/FerrumCsv/blob/main/docs/benchmarks.md).

| Fixture | Workload | Ferrum warm µs | Fastest other warm µs |
| --- | --- | ---: | ---: |
| 100,000 rows | Unfiltered | 40,756–44,548 | 57,307 (Sep, quotes disabled) |
| 100,000 rows | Filtered | 27,478–27,903 | 51,164 (Sep, quotes disabled) |
| 1,000,000 rows | Unfiltered | 287,535–372,245 | 416,703 (Sylvan.Data.Csv) |
| 1,000,000 rows | Filtered | 242,684–251,400 | 382,243 (Sylvan.Data.Csv) |

CsvHelper 33.1.0 and NReco.Csv 1.0.3 matched checksums on the 100,000-row scout and were several times slower (unfiltered warm 423 ms and 362 ms). They are left out of the release table. FourLambda.Csv 1.1.0 targets AVX2 and was not run here.

## Architecture

- **Rust scanner** (`native/ferrum_csv`): maps the file read-only with `memmap2` and rejects a file larger than 4 GiB. A leading UTF-8 BOM is skipped. The map is dropped when the scan returns.
- **Record scan:** when the delimiter is a comma and the quote is `"`, aarch64 skips 16-byte NEON chunks in which every byte is greater than a comma, so a comma, a quote, CR, and LF stay on the scalar path. That dialect uses a scalar 8-byte unroll on other targets. Any other delimiter and quote pair is scanned one byte at a time. Quoted fields, including doubled quotes and embedded newlines, use a separate state machine.
- **Column-selective decode:** only projected columns and the filter column are classified. The filter runs before a row is copied into the batch.
- **Short text:** values of at most four bytes, up to the first 64 distinct values, stay in the native UTF-8 buffer for the whole scan. Other projected text is dropped when the batch callback returns. `GetString` returns the same managed instance for the interned values.
- **C ABI:** version 1, `LibraryImport` into `ferrum_csv`. `CsvBatch` and `CsvRow` are stack views of a Rust-owned buffer. A panic is caught at the boundary and surfaces as `CsvException` with code `Panic`.
- **Packaging:** the native binary is written to `artifacts/native/{rid}/` and packed under `runtimes/{rid}/native/`. The `ferrum-csv` binary in the same crate is a local CLI (`ferrum-csv <file> [--filter Column] [--min N] [--cols a,b,c]`) and is not part of the NuGet package.

## Correctness

Harness readers must agree on accepted counts and an FNV-1a checksum over the consumed policy id, region, and premium. The checksum is computed outside the timer.

| Fixture | Accepted (filtered / unfiltered) | Filtered checksum | Unfiltered checksum |
| --- | ---: | ---: | ---: |
| 100,000 rows | 10,000 / 100,000 | `2334034112742080765` | `11234747856755406728` |
| 1,000,000 rows | 100,000 / 1,000,000 | `1205522179955032949` | `13148508447580155126` |

The published 100,000-row premium sums are 1,049,500,000 cents filtered and 5,995,000,000 cents unfiltered. xUnit Release covers `Csv.Scan` against the compiled native library. Rust tests cover the scanner and the CLI.

## Limits

v1 is 64-bit only. The native library names are `libferrum_csv.dylib`, `libferrum_csv.so`, and `ferrum_csv.dll`. Files larger than 4 GiB are rejected. The harness compares Sep 0.19.0, Sylvan.Data.Csv 1.4.4, CsvHelper 33.1.0, and NReco.Csv 1.0.3. FourLambda.Csv 1.1.0 is scouted only where AVX2 is available.

## Contributing

Build and test steps are in [CONTRIBUTING.md](https://github.com/kearns2000/FerrumCsv/blob/main/CONTRIBUTING.md). Community expectations are in [CODE_OF_CONDUCT.md](https://github.com/kearns2000/FerrumCsv/blob/main/CODE_OF_CONDUCT.md).

## License and dependencies

Ferrum.Csv is licensed under the [MIT License](https://github.com/kearns2000/FerrumCsv/blob/main/LICENSE). Copyright (c) 2026 Patrick Kearns. The package declares `PackageLicenseExpression` MIT.

The scanner depends on memchr 2.8.4 and memmap2 0.9.8.

These packages are used by tests and benchmarks. They are not dependencies of the `Ferrum.Csv` package:

| Package | Version | Role |
| --- | --- | --- |
| Sep | 0.19.0 | Release comparison, with quotes parsed and with quote parsing disabled |
| Sylvan.Data.Csv | 1.4.4 | Release comparison |
| CsvHelper | 33.1.0 | Scout (`--scout`) |
| NReco.Csv | 1.0.3 | Scout (`--scout`) |
| FourLambda.Csv | 1.1.0 | Scout where AVX2 is available |
| BenchmarkDotNet | 0.15.8 | Benchmark project only |
