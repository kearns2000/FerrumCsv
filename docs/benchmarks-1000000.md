# Ferrum.Csv measurements

Times cover file open through consumption of the policy id, region, and premium, including disposal. Checksums were compared across readers and are not part of the timed section. Fixture generation is excluded. Each launch is a fresh process. Cold is the first scan in that process. Warm is the second. Peak resident memory is `getrusage` `ru_maxrss` (bytes on macOS). Batch limits are 1,024 accepted rows or 1 MiB, except the Ferrum batch-size rows.

Raw samples: `/Users/patrickkearns/FerrumCsv/artifacts/benchmarks/policies-1000000-20261213-095600.jsonl`.

## Environment

- Recorded: 2026-12-13 09:56:00 +00:00
- Fixture: policies-1000000.csv (1,000,000 data rows, 40 columns)
- Launches: 3
- OS: Unix 26.7.1 Arm64
- CPU: Apple M2 Ultra
- Runtime: 11.0.1
- Rust: rustc 1.92.0 (ded5c06cf 2025-12-08)
- Sep 0.19.0 (`Sep` parses quotes; `Sep.Unquoted` sets `DisableQuotesParsing`, which is correct for this unquoted fixture)
- Sylvan.Data.Csv 1.4.4, CsvHelper 33.1.0, NReco.Csv 1.0.3
- FourLambda.Csv 1.1.0 is included only when AVX2 is available. Its UTF-8 reader documents AVX2 and is not part of the osx-arm64 set.
- CsvHelper 33.1.0 and NReco.Csv 1.0.3 were scouted on the 100,000-row file (one launch, 2026-12-13). Unfiltered warm times were about 423 ms and 362 ms, against about 61 ms for Sep with quote parsing disabled. They are correct and are not in the release set because they are not close to the leader. Pass `--scout` to time them again.

## Primary comparison (batch 1024)

| Workload | Reader | Cold median us | Warm median us | Warm min..max us | Accepted | Allocated median | Peak RSS median | Input rows/s |
| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| Unfiltered | Ferrum | 453846 | 365607 | 293837..387138 | 1000000 | 40005104 | 380764160 | 2,735,177 |
| Unfiltered | Sep | 756696 | 441114 | 438854..577445 | 1000000 | 72012560 | 61390848 | 2,266,988 |
| Unfiltered | Sep.Unquoted | 692837 | 545568 | 439124..592059 | 1000000 | 72012560 | 61227008 | 1,832,952 |
| Unfiltered | Sylvan.Data.Csv | 1342362 | 416360 | 415408..466475 | 1000000 | 72127056 | 62849024 | 2,401,768 |
| Filtered | Ferrum | 252654 | 241056 | 239524..249662 | 100000 | 4005144 | 364642304 | 4,148,414 |
| Filtered | Sep | 714002 | 552722 | 253731..727118 | 100000 | 7212592 | 61865984 | 1,809,228 |
| Filtered | Sep.Unquoted | 634330 | 586286 | 527037..632344 | 100000 | 7212592 | 61784064 | 1,705,652 |
| Filtered | Sylvan.Data.Csv | 1119446 | 378187 | 374710..429783 | 100000 | 7326848 | 62849024 | 2,644,195 |

## Every-sample bar

A workload passes when every Ferrum warm sample is strictly faster than every correct competitor warm sample at batch 1024.

Unfiltered: Ferrum warm 293837..387138 us. Every Ferrum warm sample beat every competitor warm sample. Sep fastest warm 438854 us (beat); Sep.Unquoted fastest warm 439124 us (beat); Sylvan.Data.Csv fastest warm 415408 us (beat).
Filtered: Ferrum warm 239524..249662 us. Every Ferrum warm sample beat every competitor warm sample. Sep fastest warm 253731 us (beat); Sep.Unquoted fastest warm 527037 us (beat); Sylvan.Data.Csv fastest warm 374710 us (beat).

