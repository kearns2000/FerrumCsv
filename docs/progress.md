# Progress

- `Csv.Scan` reads a local UTF-8 file through `native/ferrum_csv`, projects header columns, and can apply `CsvFilter.AtLeast` before a row is staged.
- Release harness on osx-arm64 (Apple M2 Ultra, .NET 11.0.1, rustc 1.92.0) met the every-sample bar for 100,000 and 1,000,000 rows, filtered and unfiltered, against Sep 0.19.0 (quotes on and quotes disabled) and Sylvan.Data.Csv 1.4.4. Tables are in `docs/benchmarks.md`.
- Re-measured 2026-12-13 after the batch-text fix. Filtered 1,000,000-row warm samples were 242,684–251,400 µs versus Sylvan.Data.Csv's fastest warm sample of 382,243 µs. Peak RSS stays high because the file is mapped (348 MB versus about 58 MB on the 294 MB file).
- CsvHelper 33.1.0 and NReco.Csv 1.0.3 were scouted on the 100,000-row file, matched checksums, and were far behind (423 ms and 362 ms unfiltered warm). They stay available behind `--scout`.
- FourLambda.Csv 1.1.0 was not timed on this host. Its UTF-8 reader documents AVX2.
- Windows and Linux are in CI and have not been timed.
