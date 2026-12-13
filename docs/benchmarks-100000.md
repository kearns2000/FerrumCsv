# Ferrum.Csv measurements

Times cover file open through consumption of the policy id, region, and premium, including disposal. Checksums were compared across readers and are not part of the timed section. Fixture generation is excluded. Each launch is a fresh process. Cold is the first scan in that process. Warm is the second. Peak resident memory is `getrusage` `ru_maxrss` (bytes on macOS). Batch limits are 1,024 accepted rows or 1 MiB, except the Ferrum batch-size rows.

Raw samples: `/Users/patrickkearns/FerrumCsv/artifacts/benchmarks/policies-100000-20261213-201119.jsonl`.

## Environment

- Recorded: 2026-12-13 20:11:19 +00:00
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
| Unfiltered | Ferrum | 52087 | 40903 | 40756..44548 | 100000 | 4005104 | 84590592 | 2,444,808 |
| Unfiltered | Sep | 85016 | 65560 | 63299..67716 | 100000 | 7212584 | 60391424 | 1,525,320 |
| Unfiltered | Sep.Unquoted | 80015 | 57545 | 57307..57595 | 100000 | 7212584 | 60473344 | 1,737,770 |
| Unfiltered | Sylvan.Data.Csv | 227228 | 231218 | 208523..234129 | 100000 | 7326824 | 61554688 | 432,492 |
| Filtered | Ferrum | 28143 | 27744 | 27478..27903 | 10000 | 405144 | 77234176 | 3,604,383 |
| Filtered | Sep | 78766 | 56890 | 56712..57244 | 10000 | 731328 | 53903360 | 1,757,778 |
| Filtered | Sep.Unquoted | 74243 | 51243 | 51164..52875 | 10000 | 731328 | 54018048 | 1,951,486 |
| Filtered | Sylvan.Data.Csv | 210224 | 190209 | 190055..190622 | 10000 | 846600 | 54165504 | 525,737 |

## Every-sample bar

A workload passes when every Ferrum warm sample is strictly faster than every correct competitor warm sample at batch 1024.

Unfiltered: Ferrum warm 40756..44548 us. Every Ferrum warm sample beat every competitor warm sample. Sep fastest warm 63299 us (beat); Sep.Unquoted fastest warm 57307 us (beat); Sylvan.Data.Csv fastest warm 208523 us (beat).
Filtered: Ferrum warm 27478..27903 us. Every Ferrum warm sample beat every competitor warm sample. Sep fastest warm 56712 us (beat); Sep.Unquoted fastest warm 51164 us (beat); Sylvan.Data.Csv fastest warm 190055 us (beat).

