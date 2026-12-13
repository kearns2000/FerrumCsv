# Ferrum.Csv measurements

Times cover file open through consumption of the policy id, region, and premium, including disposal. Checksums were compared across readers and are not part of the timed section. Fixture generation is excluded. Each launch is a fresh process. Cold is the first scan in that process. Warm is the second. Peak resident memory is `getrusage` `ru_maxrss` (bytes on macOS). Batch limits are 1,024 accepted rows or 1 MiB, except the Ferrum batch-size rows.

Raw samples: `/Users/patrickkearns/FerrumCsv/artifacts/benchmarks/policies-100000-20261213-095516.jsonl`.

## Environment

- Recorded: 2026-12-13 09:55:16 +00:00
- Fixture: policies-100000.csv (100,000 data rows, 40 columns)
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
| Unfiltered | Ferrum | 56266 | 42335 | 41878..44564 | 100000 | 4005104 | 85344256 | 2,362,112 |
| Unfiltered | Sep | 87984 | 65833 | 65231..68485 | 100000 | 7212584 | 60751872 | 1,518,995 |
| Unfiltered | Sep.Unquoted | 82730 | 59934 | 59511..63030 | 100000 | 7212584 | 60669952 | 1,668,502 |
| Unfiltered | Sylvan.Data.Csv | 228858 | 208348 | 206225..216877 | 100000 | 7326824 | 61440000 | 479,966 |
| Filtered | Ferrum | 28811 | 28385 | 28174..29182 | 10000 | 405144 | 77365248 | 3,522,987 |
| Filtered | Sep | 81163 | 58883 | 57033..59489 | 10000 | 731328 | 53952512 | 1,698,283 |
| Filtered | Sep.Unquoted | 76373 | 52439 | 51016..52927 | 10000 | 731328 | 53952512 | 1,906,978 |
| Filtered | Sylvan.Data.Csv | 216424 | 195696 | 193723..206256 | 10000 | 846600 | 54378496 | 510,997 |

## Every-sample bar

A workload passes when every Ferrum warm sample is strictly faster than every correct competitor warm sample at batch 1024.

Unfiltered: Ferrum warm 41878..44564 us. Every Ferrum warm sample beat every competitor warm sample. Sep fastest warm 65231 us (beat); Sep.Unquoted fastest warm 59511 us (beat); Sylvan.Data.Csv fastest warm 206225 us (beat).
Filtered: Ferrum warm 28174..29182 us. Every Ferrum warm sample beat every competitor warm sample. Sep fastest warm 57033 us (beat); Sep.Unquoted fastest warm 51016 us (beat); Sylvan.Data.Csv fastest warm 193723 us (beat).

