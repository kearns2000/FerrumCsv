# Ferrum.Csv measurements

Times cover file open through consumption of the policy id, region, and premium, including disposal. Checksums were compared across readers and are not part of the timed section. Fixture generation is excluded. Each launch is a fresh process. Cold is the first scan in that process. Warm is the second. Peak resident memory is `getrusage` `ru_maxrss` (bytes on macOS). Batch limits are 1,024 accepted rows or 1 MiB, except the Ferrum batch-size rows.

Raw samples: `/Users/patrickkearns/FerrumCsv/artifacts/benchmarks/policies-1000000-20261213-201153.jsonl`.

## Environment

- Recorded: 2026-12-13 20:11:53 +00:00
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
| Unfiltered | Ferrum | 433490 | 298714 | 287535..372245 | 1000000 | 40005104 | 364642304 | 3,347,684 |
| Unfiltered | Sep | 757411 | 456086 | 455049..489848 | 1000000 | 72012560 | 61259776 | 2,192,569 |
| Unfiltered | Sep.Unquoted | 682487 | 487726 | 469738..503216 | 1000000 | 72012560 | 61259776 | 2,050,332 |
| Unfiltered | Sylvan.Data.Csv | 1369108 | 425144 | 416703..429296 | 1000000 | 72127056 | 62865408 | 2,352,144 |
| Filtered | Ferrum | 255002 | 250008 | 242684..251400 | 100000 | 4005144 | 363921408 | 3,999,872 |
| Filtered | Sep | 697515 | 643852 | 605223..674725 | 100000 | 7212592 | 61898752 | 1,553,152 |
| Filtered | Sep.Unquoted | 610886 | 541248 | 483848..640524 | 100000 | 7212592 | 61734912 | 1,847,582 |
| Filtered | Sylvan.Data.Csv | 1136317 | 439824 | 382243..445730 | 100000 | 7326848 | 63078400 | 2,273,637 |

## Every-sample bar

A workload passes when every Ferrum warm sample is strictly faster than every correct competitor warm sample at batch 1024.

Unfiltered: Ferrum warm 287535..372245 us. Every Ferrum warm sample beat every competitor warm sample. Sep fastest warm 455049 us (beat); Sep.Unquoted fastest warm 469738 us (beat); Sylvan.Data.Csv fastest warm 416703 us (beat).
Filtered: Ferrum warm 242684..251400 us. Every Ferrum warm sample beat every competitor warm sample. Sep fastest warm 605223 us (beat); Sep.Unquoted fastest warm 483848 us (beat); Sylvan.Data.Csv fastest warm 382243 us (beat).

