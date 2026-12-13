//! Streaming CSV scans. The CLI and the C ABI both call [`scan_path`].
//!
//! The scanner reads a local UTF-8 file, projects named columns, optionally
//! applies a numeric lower bound before a row is staged, and flushes
//! accepted rows in batches.

mod abi;
mod scan;

pub use abi::{
    FerrumBatchView, FerrumByteSpan, FerrumCell, FerrumErrorInfo, FerrumScanRequest, ABI_VERSION,
    CELL_BOOL, CELL_FLOAT, CELL_INT, CELL_NULL, CELL_STRING,
};
pub use scan::{
    scan_path, CellKind, Outcome, PreparedBatch, ScanError, ScanOptions, ScanSummary, Timings,
    ERROR_AMBIGUOUS_HEADER, ERROR_BAD_UTF8, ERROR_CALLBACK, ERROR_DUPLICATE_NAME, ERROR_EMPTY_NAME,
    ERROR_HEADER_NOT_FOUND, ERROR_INVALID_SETTINGS, ERROR_IO, ERROR_MALFORMED,
    ERROR_NON_NUMERIC_FILTER, ERROR_OVERSIZED_ROW, ERROR_UNSUPPORTED,
};
