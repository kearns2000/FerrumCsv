# Ferrum.Csv measurements

Times cover file open through consumption of the policy id, region, and premium, including disposal. Checksums were compared across readers and are not part of the timed section. Fixture generation is excluded. Each launch is a fresh process. Cold is the first scan in that process. Warm is the second. Peak resident memory is `getrusage` `ru_maxrss` (bytes on macOS). Batch limits are 1,024 accepted rows or 1 MiB, except the Ferrum batch-size rows.

Both tables below are from three launches on the same machine, recorded after the scanner stopped retaining projected text from earlier batches. A workload passes when every Ferrum warm sample is strictly faster than every release-set competitor warm sample. Both fixtures passed.

Per-run writeups: `docs/benchmarks-100000.md`, `docs/benchmarks-1000000.md`.

## Shared environment

- OS: Unix 26.7.1 Arm64
- CPU: Apple M2 Ultra
- Runtime: 11.0.1
- Rust: rustc 1.92.0 (ded5c06cf 2025-12-08)
- Sep 0.19.0 (`Sep` parses quotes; `Sep.Unquoted` sets `DisableQuotesParsing`, which is correct for this unquoted fixture)
- Sylvan.Data.Csv 1.4.4
- CsvHelper 33.1.0 and NReco.Csv 1.0.3 were scouted on the 100,000-row file (one launch, 2026-12-13). Unfiltered warm times were 423,127 µs and 361,582 µs, against 60,537 µs for Sep with quote parsing disabled. They matched checksums and are outside the release set because they are far from the leader. `--scout` times them again.
- FourLambda.Csv 1.1.0 documents an AVX2 UTF-8 reader and was not run on this osx-arm64 host.
- The 100,000-row file is 28 MB. The 1,000,000-row file is 294 MB. Ferrum maps the file, so peak RSS tracks the file size (about 81 MB and 348 MB). Sep and Sylvan streamed it (about 58–60 MB).

## 100,000 rows

Recorded 2026-12-13 20:11:19 +00:00. Raw samples: `artifacts/benchmarks/policies-100000-20261213-201119.jsonl`.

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

Unfiltered: Ferrum warm 40756..44548 µs beat Sep 63299 µs, Sep.Unquoted 57307 µs, and Sylvan 208523 µs (each figure is that reader's fastest warm sample).

Filtered: Ferrum warm 27478..27903 µs beat Sep 56712 µs, Sep.Unquoted 51164 µs, and Sylvan 190055 µs.

## 1,000,000 rows

Recorded 2026-12-13 20:11:53 +00:00. Raw samples: `artifacts/benchmarks/policies-1000000-20261213-201153.jsonl`.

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

Unfiltered: Ferrum warm 287535..372245 µs beat Sep 455049 µs, Sep.Unquoted 469738 µs, and Sylvan 416703 µs.

Filtered: Ferrum warm 242684..251400 µs beat Sep 605223 µs, Sep.Unquoted 483848 µs, and Sylvan 382243 µs.
