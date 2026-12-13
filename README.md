# Ferrum.Csv

![Ferrum](https://raw.githubusercontent.com/kearns2000/FerrumCsv/main/assets/ferrum-logo.png)

[![.NET](https://img.shields.io/badge/.NET-11.0-512BD4?logo=dotnet&logoColor=white)](https://dotnet.microsoft.com/download/dotnet/11.0)
[![Rust](https://img.shields.io/badge/rust-1.92%2B%20%7C%20edition%202021-000000?logo=rust)](https://www.rust-lang.org)
[![Platform](https://img.shields.io/badge/platform-osx--arm64%20%7C%20win--x64%20%7C%20linux--x64-lightgrey)](#limits)
[![License: MIT](https://img.shields.io/badge/license-MIT-blue.svg)](LICENSE)

Ferrum.Csv reads one local UTF-8 CSV file. Rust parses the file. .NET exposes `Csv.Scan`: project columns by header name, optionally apply a numeric lower bound before rows cross the ABI, and consume matching rows through synchronous batches.

On the machine in [docs/benchmarks.md](docs/benchmarks.md), every Ferrum warm sample was faster than every Sep 0.19.0, Sep-with-quotes-disabled, and Sylvan.Data.Csv 1.4.4 warm sample for the 100,000-row and 1,000,000-row policies files, filtered and unfiltered. That is one Apple M2 Ultra running macOS, .NET 11.0.1, and rustc 1.92.0. Windows and Linux have not been timed. The filtered 1,000,000-row gap is small (Ferrum 239,524–249,662 µs versus Sep's fastest warm sample at 253,731 µs). Ferrum's peak resident set on that file was 363 MB, against about 59 MB for Sep, because Ferrum maps the file.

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
- Projects an ordered list of header names. Without a header, pass zero-based ordinals such as `"0"` and set `CsvScanOptions.HasHeader` to false.
- Applies `CsvFilter.AtLeast` in the native scanner before transferring accepted rows. A blank filter value rejects the row. A non-numeric filter value throws `CsvException`.
- Delivers results through a synchronous `onBatch` callback (default batch: 1,024 accepted rows or 1 MiB, whichever comes first).
- Supports `batch.Stop()`, `CancellationToken`, and typed accessors (`GetString` / `GetUtf8`, `GetInt64`, `GetDouble`, null checks).
- Treats a field as `Int64` when it is an optional minus and digits, with no leading zero, and it fits in `Int64`. A decimal point or exponent that parses as a finite `double` is `Float64`. Everything else is text, including leading zeroes. An unquoted empty field is null. A quoted empty field is an empty string.
- Ships a local NuGet layout with the host native binary under `runtimes/{rid}/native/`.

What it does not do: write CSV, map objects, expose `DbDataReader`, scan asynchronously, or read non-UTF-8 encodings.

## Quick start

### Prerequisites

- **.NET SDK 11.0.101**. On Windows this repo keeps it under `.dotnet/` and `eng/dotnet.ps1` selects it. Elsewhere use `./eng/dotnet.sh`. Neither script changes a machine-wide install.
- **Rust 1.92+** and Cargo. The native crate is `native/ferrum_csv`.
- A **64-bit** process. Develop and time on `osx-arm64` first. `win-x64` and `linux-x64` are in CI.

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

`CsvException.Code`, `Row`, and `Column` identify the failure. Row and column are one-based when the failure is a field, and zero otherwise. Bad UTF-8 in a projected field and an unclosed quote throw `CsvException`.

## Performance

The harness times file open through reading `PolicyId`, `Region`, and `PremiumCents` on `policies-100000.csv` (28 MB) and `policies-1000000.csv` (294 MB). Warm is the second scan in a fresh process. Three launches. Checksums matched and were not inside the timer. Full tables, peak RSS, and the JSONL paths are in [docs/benchmarks.md](docs/benchmarks.md).

| Fixture | Workload | Ferrum warm µs | Fastest other warm µs |
| --- | --- | ---: | ---: |
| 100,000 rows | Unfiltered | 41,878–44,564 | 59,511 (Sep, quotes disabled) |
| 100,000 rows | Filtered | 28,174–29,182 | 51,016 (Sep, quotes disabled) |
| 1,000,000 rows | Unfiltered | 293,837–387,138 | 415,408 (Sylvan.Data.Csv) |
| 1,000,000 rows | Filtered | 239,524–249,662 | 253,731 (Sep) |

CsvHelper 33.1.0 and NReco.Csv 1.0.3 matched checksums on the 100,000-row scout and were several times slower (unfiltered warm 423 ms and 362 ms). They are left out of the release table. FourLambda.Csv 1.1.0 targets AVX2 and was not run here.

## Limits

v1 is 64-bit only. The native library names are `libferrum_csv.dylib`, `libferrum_csv.so`, and `ferrum_csv.dll`. Files larger than 4 GiB are rejected. The harness compares Sep 0.19.0, Sylvan.Data.Csv 1.4.4, CsvHelper 33.1.0, and NReco.Csv 1.0.3. FourLambda.Csv 1.1.0 is scouted only where AVX2 is available.

## License

MIT. See [LICENSE](LICENSE).
