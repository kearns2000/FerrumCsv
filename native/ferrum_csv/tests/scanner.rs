use std::io::Write;
use std::path::PathBuf;
use std::sync::atomic::{AtomicBool, AtomicUsize, Ordering};

use ferrum_csv::{
    scan_path, CellKind, Outcome, ScanOptions, ERROR_AMBIGUOUS_HEADER, ERROR_BAD_UTF8,
    ERROR_HEADER_NOT_FOUND, ERROR_MALFORMED, ERROR_NON_NUMERIC_FILTER,
};

fn write_temp(name: &str, bytes: &[u8]) -> PathBuf {
    let path = std::env::temp_dir().join(format!("ferrum-csv-{name}-{}", std::process::id()));
    let mut file = std::fs::File::create(&path).unwrap();
    file.write_all(bytes).unwrap();
    path
}

fn options<'a>(columns: &'a [&'a str], filter: Option<&'a str>, minimum: i64) -> ScanOptions<'a> {
    ScanOptions {
        columns,
        filter_column: filter,
        filter_min: minimum,
        max_rows: 1024,
        max_bytes: 1024 * 1024,
        delimiter: b',',
        quote: b'"',
        has_header: true,
        cancel: None,
    }
}

struct Row {
    line: u32,
    kinds: Vec<CellKind>,
    texts: Vec<String>,
    ints: Vec<i64>,
    floats: Vec<f64>,
}

fn collect(path: &std::path::Path, options: ScanOptions<'_>) -> (Outcome, Vec<Row>) {
    let mut rows = Vec::new();
    let summary = scan_path(path, options, |batch| {
        for index in 0..batch.source_rows.len() {
            let mut kinds = Vec::new();
            let mut texts = Vec::new();
            let mut ints = Vec::new();
            let mut floats = Vec::new();
            for column in 0..batch.column_count {
                let cell = batch.cell(index, column);
                let kind = ferrum_csv::PreparedBatch::kind(cell);
                kinds.push(kind);
                texts.push(match kind {
                    CellKind::String => batch.text(cell).unwrap().to_owned(),
                    _ => String::new(),
                });
                ints.push(cell.int_value);
                floats.push(cell.float_value);
            }
            rows.push(Row {
                line: batch.source_rows[index],
                kinds,
                texts,
                ints,
                floats,
            });
        }
        0
    })
    .unwrap();
    (summary.outcome, rows)
}

#[test]
fn projects_headers_quotes_and_types() {
    let path = write_temp(
        "basic",
        b"Name,Note,Amount,Fraction\n\
a,\"b,c\",10,1.5\n\
\"quote \"\"x\"\"\",,\n\
\"line\nbreak\",z,-3,0\n",
    );
    let (_outcome, rows) = collect(
        &path,
        options(&["Amount", "Name", "Note", "Fraction"], None, 0),
    );
    assert_eq!(rows.len(), 3);
    assert_eq!(rows[0].line, 2);
    assert_eq!(rows[0].kinds[0], CellKind::Int64);
    assert_eq!(rows[0].ints[0], 10);
    assert_eq!(rows[0].texts[1], "a");
    assert_eq!(rows[0].texts[2], "b,c");
    assert_eq!(rows[0].kinds[3], CellKind::Float64);
    assert!((rows[0].floats[3] - 1.5).abs() < 1e-12);

    assert_eq!(rows[1].texts[1], "quote \"x\"");
    assert_eq!(rows[1].kinds[0], CellKind::Null);
    assert_eq!(rows[1].kinds[2], CellKind::Null);
    assert_eq!(rows[1].texts[3], "");

    assert_eq!(rows[2].line, 4);
    assert_eq!(rows[2].texts[1], "line\nbreak");
    assert_eq!(rows[2].texts[2], "z");
    assert_eq!(rows[2].ints[0], -3);
}

#[test]
fn filter_keeps_the_bound_and_rejects_blanks() {
    let path = write_temp("filter", b"Id,N\na,99\nb,\nc,100\nd,101\n");
    let (_outcome, rows) = collect(&path, options(&["Id"], Some("N"), 100));
    let ids: Vec<_> = rows.iter().map(|row| row.texts[0].as_str()).collect();
    assert_eq!(ids, ["c", "d"]);
}

#[test]
fn non_numeric_filter_names_the_row() {
    let path = write_temp("bad-filter", b"Id,N\na,12\nb,nope\n");
    let error = scan_path(&path, options(&["Id"], Some("N"), 0), |_| 0).unwrap_err();
    assert_eq!(error.code, ERROR_NON_NUMERIC_FILTER);
    assert_eq!(error.row, 3);
    assert_eq!(error.column, 2);
}

#[test]
fn malformed_quote_and_bad_utf8() {
    let path = write_temp("quote", b"A\n\"unterminated\n");
    let error = scan_path(&path, options(&["A"], None, 0), |_| 0).unwrap_err();
    assert_eq!(error.code, ERROR_MALFORMED);

    let path = write_temp("utf8", b"A,B\n\xff,1\n");
    let error = scan_path(&path, options(&["A"], None, 0), |_| 0).unwrap_err();
    assert_eq!(error.code, ERROR_BAD_UTF8);
}

#[test]
fn duplicate_and_missing_headers() {
    let path = write_temp("dup", b"A,A\n1,2\n");
    let error = scan_path(&path, options(&["A"], None, 0), |_| 0).unwrap_err();
    assert_eq!(error.code, ERROR_AMBIGUOUS_HEADER);

    let path = write_temp("miss", b"A\n1\n");
    let error = scan_path(&path, options(&["B"], None, 0), |_| 0).unwrap_err();
    assert_eq!(error.code, ERROR_HEADER_NOT_FOUND);
}

#[test]
fn stop_and_cancel() {
    let path = write_temp("stop", b"A\n1\n2\n3\n4\n");
    let mut seen = 0;
    let summary = scan_path(
        &path,
        ScanOptions {
            max_rows: 1,
            ..options(&["A"], None, 0)
        },
        |_| {
            seen += 1;
            1
        },
    )
    .unwrap();
    assert_eq!(summary.outcome, Outcome::EarlyExit);
    assert_eq!(seen, 1);

    let flag = AtomicBool::new(true);
    let summary = scan_path(
        &path,
        ScanOptions {
            cancel: Some(&flag),
            ..options(&["A"], None, 0)
        },
        |_| 0,
    )
    .unwrap();
    assert_eq!(summary.outcome, Outcome::Cancelled);
}

#[test]
fn crlf_and_leading_zeroes() {
    let path = write_temp("crlf", b"Id,N\r\n00100,42\r\n");
    let (_outcome, rows) = collect(&path, options(&["Id", "N"], None, 0));
    assert_eq!(rows.len(), 1);
    assert_eq!(rows[0].line, 2);
    assert_eq!(rows[0].texts[0], "00100");
    assert_eq!(rows[0].kinds[0], CellKind::String);
    assert_eq!(rows[0].ints[1], 42);
}

#[test]
fn wide_unquoted_projection_counts() {
    let mut body = String::from("PolicyId,Region,PremiumCents,Extra\n");
    for n in 1..=1000 {
        body.push_str(&format!("P{n:06},R{},{},x\n", n % 4, 10_000 + 100 * (n % 1_000)));
    }
    let path = write_temp("wide", body.as_bytes());
    let accepted = AtomicUsize::new(0);
    scan_path(
        &path,
        options(&["PolicyId", "PremiumCents"], Some("PremiumCents"), 100_000),
        |batch| {
            accepted.fetch_add(batch.source_rows.len(), Ordering::Relaxed);
            0
        },
    )
    .unwrap();
    // n % 1000 >= 900 → 100 per 1000.
    assert_eq!(accepted.load(Ordering::Relaxed), 100);
}

#[test]
fn custom_quote_unescape_uses_that_quote() {
    let path = write_temp("apos", b"Name\n'it''s'\n");
    let (_outcome, rows) = collect(
        &path,
        ScanOptions {
            quote: b'\'',
            ..options(&["Name"], None, 0)
        },
    );
    assert_eq!(rows[0].texts[0], "it's");
}

#[test]
fn bare_cr_inside_quotes_advances_the_next_row() {
    let path = write_temp("cr", b"A\r\"x\ry\"\rz\r");
    let (_outcome, rows) = collect(&path, options(&["A"], None, 0));
    assert_eq!(rows.len(), 2);
    assert_eq!(rows[0].line, 2);
    assert_eq!(rows[0].texts[0], "x\ry");
    assert_eq!(rows[1].line, 4);
    assert_eq!(rows[1].texts[0], "z");
}

#[test]
fn leading_zero_float_stays_text_and_large_threshold_stays_exact() {
    let path = write_temp("zero", b"N\n00.5\n0.5\n");
    let (_outcome, rows) = collect(&path, options(&["N"], None, 0));
    assert_eq!(rows[0].kinds[0], CellKind::String);
    assert_eq!(rows[0].texts[0], "00.5");
    assert_eq!(rows[1].kinds[0], CellKind::Float64);

    let path = write_temp("big", b"N\n9007199254740992.0\n9007199254740994.0\n");
    let (_outcome, rows) = collect(&path, options(&["N"], Some("N"), (1i64 << 53) + 1));
    assert_eq!(rows.len(), 1);
    assert!((rows[0].floats[0] - 9_007_199_254_740_994.0).abs() < 1.0);
}

#[test]
fn batch_text_does_not_keep_earlier_rows() {
    let path = write_temp("mem", b"R,Id\nIE,abcdefgh\nIE,ijklmnop\nIE,qrstuvwx\n");
    let mut lengths = Vec::new();
    let mut ids = Vec::new();
    scan_path(
        &path,
        ScanOptions {
            max_rows: 1,
            ..options(&["Id", "R"], None, 0)
        },
        |batch| {
            lengths.push(batch.utf8.len());
            ids.push(batch.text(batch.cell(0, 0)).unwrap().to_owned());
            assert_eq!(batch.text(batch.cell(0, 1)).unwrap(), "IE");
            0
        },
    )
    .unwrap();
    assert_eq!(ids, ["abcdefgh", "ijklmnop", "qrstuvwx"]);
    assert!(lengths.iter().all(|len| *len <= 2 + 8), "{lengths:?}");
}
