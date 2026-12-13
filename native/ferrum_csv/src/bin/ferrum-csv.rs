use std::env;
use std::path::Path;
use std::process::ExitCode;
use std::time::Instant;

use ferrum_csv::{scan_path, ScanOptions};

fn main() -> ExitCode {
    let mut args = env::args().skip(1);
    let Some(path) = args.next() else {
        eprintln!("usage: ferrum-csv <file.csv> [--filter Column] [--min N] [--cols a,b,c]");
        return ExitCode::from(2);
    };
    let mut filter: Option<String> = None;
    let mut minimum = 0i64;
    let mut columns = "PolicyId,Region,PremiumCents".to_owned();
    while let Some(arg) = args.next() {
        match arg.as_str() {
            "--filter" => {
                filter = args.next();
                if filter.is_none() {
                    eprintln!("--filter needs a column name");
                    return ExitCode::from(2);
                }
            }
            "--min" => {
                let Some(text) = args.next() else {
                    eprintln!("--min needs an integer");
                    return ExitCode::from(2);
                };
                match text.parse() {
                    Ok(value) => minimum = value,
                    Err(_) => {
                        eprintln!("--min is not an integer");
                        return ExitCode::from(2);
                    }
                }
            }
            "--cols" => {
                let Some(text) = args.next() else {
                    eprintln!("--cols needs a comma-separated list");
                    return ExitCode::from(2);
                };
                columns = text;
            }
            other => {
                eprintln!("unknown argument {other}");
                return ExitCode::from(2);
            }
        }
    }
    let owned: Vec<String> = columns
        .split(',')
        .map(str::trim)
        .filter(|name| !name.is_empty())
        .map(str::to_owned)
        .collect();
    let refs: Vec<&str> = owned.iter().map(String::as_str).collect();
    let filter_ref = filter.as_deref();
    let started = Instant::now();
    let summary = scan_path(
        Path::new(&path),
        ScanOptions {
            columns: &refs,
            filter_column: filter_ref,
            filter_min: minimum,
            max_rows: 1024,
            max_bytes: 1024 * 1024,
            delimiter: b',',
            quote: b'"',
            has_header: true,
            cancel: None,
        },
        |_batch| 0,
    );
    match summary {
        Ok(summary) => {
            let elapsed = started.elapsed();
            println!(
                "rows {} batches {} input {} open_us {} scan_us {} total_us {}",
                summary.timings.accepted_rows,
                summary.timings.batches,
                summary.timings.input_rows,
                summary.timings.open.as_micros(),
                summary.timings.scan.as_micros(),
                elapsed.as_micros()
            );
            ExitCode::SUCCESS
        }
        Err(error) => {
            eprintln!(
                "error {} row {} column {}: {}",
                error.code, error.row, error.column, error.message
            );
            ExitCode::from(1)
        }
    }
}
