# Ferrum.Csv measurements

Times cover file open through consumption of the policy id, region, and premium, including disposal. Checksums were compared across readers and are not part of the timed section. Fixture generation is excluded. Each launch is a fresh process. Cold is the first scan in that process. Warm is the second. Peak resident memory is `getrusage` `ru_maxrss` (bytes on macOS). Batch limits are 1,024 accepted rows or 1 MiB, except the Ferrum batch-size rows.

Both tables below are from three launches on the same machine. A workload passes when every Ferrum warm sample is strictly faster than every release-set competitor warm sample. Both fixtures passed. The filtered 1,000,000-row margin is small: Ferrum's slowest warm sample was 249,662 µs and Sep's fastest was 253,731 µs.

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
- The 100,000-row file is 28 MB. The 1,000,000-row file is 294 MB. Ferrum maps the file, so peak RSS tracks the file size (about 81 MB and 363 MB). Sep and Sylvan streamed it (about 58–60 MB).

## 100,000 rows

Recorded 2026-12-13 09:55:16 +00:00. Raw samples: `artifacts/benchmarks/policies-100000-20261213-095516.jsonl`.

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

Unfiltered: Ferrum warm 41878..44564 µs beat Sep 65231 µs, Sep.Unquoted 59511 µs, and Sylvan 206225 µs (each figure is that reader's fastest warm sample).

Filtered: Ferrum warm 28174..29182 µs beat Sep 57033 µs, Sep.Unquoted 51016 µs, and Sylvan 193723 µs.

## 1,000,000 rows

Recorded 2026-12-13 09:56:00 +00:00. Raw samples: `artifacts/benchmarks/policies-1000000-20261213-095600.jsonl`.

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

Unfiltered: Ferrum warm 293837..387138 µs beat Sep 438854 µs, Sep.Unquoted 439124 µs, and Sylvan 415408 µs.

Filtered: Ferrum warm 239524..249662 µs beat Sep 253731 µs, Sep.Unquoted 527037 µs, and Sylvan 374710 µs.
