use std::collections::HashMap;
use std::fs::File;
use std::path::Path;
use std::sync::atomic::{AtomicBool, Ordering};
use std::time::{Duration, Instant};

use memmap2::Mmap;

use crate::abi::FerrumCell;
use crate::{CELL_FLOAT, CELL_INT, CELL_NULL, CELL_STRING};

pub const ERROR_EMPTY_NAME: i32 = 1;
pub const ERROR_DUPLICATE_NAME: i32 = 2;
pub const ERROR_HEADER_NOT_FOUND: i32 = 4;
pub const ERROR_AMBIGUOUS_HEADER: i32 = 5;
pub const ERROR_NON_NUMERIC_FILTER: i32 = 6;
pub const ERROR_UNSUPPORTED: i32 = 7;
pub const ERROR_OVERSIZED_ROW: i32 = 8;
pub const ERROR_INVALID_SETTINGS: i32 = 9;
pub const ERROR_MALFORMED: i32 = 10;
pub const ERROR_IO: i32 = 11;
pub const ERROR_CALLBACK: i32 = 12;
pub const ERROR_BAD_UTF8: i32 = 13;
pub const ERROR_PANIC: i32 = 101;

const CELL_BYTES: u64 = 32;
const MAX_COLUMNS: usize = 16_384;
const INTERN_LIMIT: usize = 64;
const FLAG_QUOTED: u8 = 1;
const FLAG_SCRATCH: u8 = 2;

#[derive(Debug)]
pub struct ScanError {
    pub code: i32,
    pub message: String,
    pub row: u32,
    pub column: u32,
}

impl ScanError {
    pub fn new(code: i32, message: impl Into<String>) -> Self {
        Self {
            code,
            message: message.into(),
            row: 0,
            column: 0,
        }
    }

    fn at(code: i32, message: impl Into<String>, row: u32, column: u32) -> Self {
        Self {
            code,
            message: message.into(),
            row,
            column,
        }
    }
}

#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum CellKind {
    Null,
    Boolean,
    Int64,
    Float64,
    String,
}

#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum Outcome {
    Completed,
    EarlyExit,
    Cancelled,
}

#[derive(Clone, Copy, Debug, Default)]
pub struct Timings {
    pub open: Duration,
    pub scan: Duration,
    pub accepted_rows: u64,
    pub batches: u64,
    pub input_rows: u64,
}

#[derive(Clone, Copy, Debug)]
pub struct ScanSummary {
    pub outcome: Outcome,
    pub timings: Timings,
}

pub struct ScanOptions<'a> {
    pub columns: &'a [&'a str],
    pub filter_column: Option<&'a str>,
    pub filter_min: i64,
    pub max_rows: u32,
    pub max_bytes: u32,
    pub delimiter: u8,
    pub quote: u8,
    pub has_header: bool,
    pub cancel: Option<&'a AtomicBool>,
}

pub struct PreparedBatch<'a> {
    pub source_rows: &'a [u32],
    pub cells: &'a [FerrumCell],
    pub column_count: usize,
    pub utf8: &'a [u8],
}

impl PreparedBatch<'_> {
    pub fn cell(&self, row: usize, column: usize) -> &FerrumCell {
        &self.cells[row * self.column_count + column]
    }

    pub fn text(&self, cell: &FerrumCell) -> Result<&str, ScanError> {
        let start = cell.str_offset as usize;
        let end = start + cell.str_len as usize;
        let bytes = self.utf8.get(start..end).ok_or_else(|| {
            ScanError::new(ERROR_MALFORMED, "string offset is outside the batch buffer")
        })?;
        std::str::from_utf8(bytes)
            .map_err(|_| ScanError::new(ERROR_MALFORMED, "batch text is not UTF-8"))
    }

    pub fn kind(cell: &FerrumCell) -> CellKind {
        match cell.ty {
            CELL_INT => CellKind::Int64,
            CELL_FLOAT => CellKind::Float64,
            CELL_STRING => CellKind::String,
            _ => CellKind::Null,
        }
    }
}

#[derive(Clone, Copy)]
struct FieldLoc {
    start: u32,
    end: u32,
    flags: u8,
}

struct RecordEnd {
    next: usize,
    next_line: u32,
    start_line: u32,
}

struct Plan {
    /// Physical index for each output column, in request order.
    output: Vec<usize>,
    /// Physical index of the filter column, when one was requested.
    filter: Option<usize>,
    /// How many physical fields a record must expose (last needed index + 1).
    keep: usize,
}

struct BatchBuf {
    source_rows: Vec<u32>,
    cells: Vec<FerrumCell>,
    utf8: Vec<u8>,
    /// Bytes in `utf8[0..intern_end]` are the intern pool. They stay for the scan.
    /// Text after that belongs to the current batch and is dropped in `clear_rows`.
    intern_end: usize,
    intern: HashMap<u64, (u32, u32, u32)>,
    next_intern: u32,
    column_count: usize,
    bytes: u64,
}

impl BatchBuf {
    fn new(column_count: usize, max_rows: u32) -> Self {
        let rows = max_rows.min(65_536) as usize;
        Self {
            source_rows: Vec::with_capacity(rows),
            cells: Vec::with_capacity(rows.saturating_mul(column_count)),
            utf8: Vec::with_capacity(64 * 1024),
            intern_end: 0,
            intern: HashMap::with_capacity(8),
            next_intern: 0,
            column_count,
            bytes: 0,
        }
    }

    fn is_empty(&self) -> bool {
        self.source_rows.is_empty()
    }

    fn len(&self) -> usize {
        self.source_rows.len()
    }

    fn clear_rows(&mut self) {
        self.source_rows.clear();
        self.cells.clear();
        self.bytes = 0;
        self.utf8.truncate(self.intern_end);
    }

    /// Copy a new interned value into the stable prefix. Cells already staged in this
    /// batch keep pointing at their bytes when the prefix grows underneath them.
    fn remember_intern(&mut self, bytes: &[u8]) -> (u32, u32) {
        let insert_at = self.intern_end;
        let extra = bytes.len();
        if extra == 0 {
            return (insert_at as u32, 0);
        }
        if self.utf8.len() != insert_at {
            let tail = self.utf8.len() - insert_at;
            self.utf8.resize(self.utf8.len() + extra, 0);
            self.utf8
                .copy_within(insert_at..insert_at + tail, insert_at + extra);
            let added = extra as u32;
            let pivot = insert_at as u32;
            for cell in &mut self.cells {
                if cell.ty == CELL_STRING && cell.str_offset >= pivot {
                    cell.str_offset = cell.str_offset.saturating_add(added);
                }
            }
        } else {
            self.utf8.resize(self.utf8.len() + extra, 0);
        }
        self.utf8[insert_at..insert_at + extra].copy_from_slice(bytes);
        self.intern_end += extra;
        (insert_at as u32, extra as u32)
    }

    fn view(&self) -> PreparedBatch<'_> {
        PreparedBatch {
            source_rows: &self.source_rows,
            cells: &self.cells,
            column_count: self.column_count,
            utf8: &self.utf8,
        }
    }
}

enum Loaded {
    Empty,
    Map(Mmap),
}

impl Loaded {
    fn bytes(&self) -> &[u8] {
        match self {
            Loaded::Empty => b"",
            Loaded::Map(map) => map,
        }
    }
}

/// Scans one UTF-8 CSV file. `on_batch` returns 0 to continue, 1 to stop, and any
/// other code to abort because the caller captured a failure.
pub fn scan_path(
    path: &Path,
    options: ScanOptions<'_>,
    mut on_batch: impl FnMut(&PreparedBatch<'_>) -> i32,
) -> Result<ScanSummary, ScanError> {
    validate(&options)?;
    if cancelled(options.cancel) {
        return Ok(ScanSummary {
            outcome: Outcome::Cancelled,
            timings: Timings::default(),
        });
    }

    let opened = Instant::now();
    let loaded = load(path)?;
    let data = loaded.bytes();
    let open = opened.elapsed();
    let started = Instant::now();
    let (outcome, mut timings) = scan_data(data, &options, &mut on_batch)?;
    timings.open = open;
    timings.scan = started.elapsed();
    Ok(ScanSummary { outcome, timings })
}

fn validate(options: &ScanOptions<'_>) -> Result<(), ScanError> {
    if options.max_rows == 0 || options.max_bytes == 0 {
        return Err(ScanError::new(
            ERROR_INVALID_SETTINGS,
            "batch limits must be positive",
        ));
    }
    if options.columns.is_empty() {
        return Err(ScanError::new(
            ERROR_INVALID_SETTINGS,
            "at least one column is required",
        ));
    }
    if options.columns.len() > MAX_COLUMNS {
        return Err(ScanError::new(ERROR_INVALID_SETTINGS, "too many columns"));
    }
    if options.delimiter == 0
        || options.quote == 0
        || options.delimiter == options.quote
        || options.delimiter == b'\n'
        || options.delimiter == b'\r'
        || options.quote == b'\n'
        || options.quote == b'\r'
    {
        return Err(ScanError::new(
            ERROR_INVALID_SETTINGS,
            "delimiter and quote must be distinct and must not be CR, LF, or NUL",
        ));
    }
    Ok(())
}

fn load(path: &Path) -> Result<Loaded, ScanError> {
    let file = File::open(path).map_err(|error| {
        ScanError::new(ERROR_IO, format!("could not open {}: {error}", path.display()))
    })?;
    let meta = file.metadata().map_err(|error| {
        ScanError::new(ERROR_IO, format!("could not stat {}: {error}", path.display()))
    })?;
    if meta.len() == 0 {
        return Ok(Loaded::Empty);
    }
    if meta.len() > u32::MAX as u64 {
        return Err(ScanError::new(
            ERROR_UNSUPPORTED,
            "files larger than 4 GiB are not supported",
        ));
    }
    // The file is a trusted local input. The map is read-only and dropped with the scan.
    let map = unsafe { Mmap::map(&file) }.map_err(|error| {
        ScanError::new(ERROR_IO, format!("could not map {}: {error}", path.display()))
    })?;
    Ok(Loaded::Map(map))
}

fn scan_data(
    mut data: &[u8],
    options: &ScanOptions<'_>,
    on_batch: &mut impl FnMut(&PreparedBatch<'_>) -> i32,
) -> Result<(Outcome, Timings), ScanError> {
    if data.starts_with(&[0xEF, 0xBB, 0xBF]) {
        data = &data[3..];
    }
    let mut timings = Timings::default();
    if data.is_empty() {
        return if options.has_header {
            Err(ScanError::at(
                ERROR_HEADER_NOT_FOUND,
                "header row is missing",
                0,
                0,
            ))
        } else if options.columns.iter().any(|name| parse_ordinal(name).is_none()) {
            Err(ScanError::new(
                ERROR_INVALID_SETTINGS,
                "without a header, columns are zero-based ordinals",
            ))
        } else {
            Ok((Outcome::Completed, timings))
        };
    }

    let mut index = 0usize;
    let mut line = 1u32;
    let mut fields = Vec::with_capacity(64);
    let mut scratch = Vec::new();

    let plan = if options.has_header {
        let header = read_record(
            data,
            index,
            line,
            options.delimiter,
            options.quote,
            MAX_COLUMNS,
            &mut fields,
            &mut scratch,
        )?;
        index = header.next;
        line = header.next_line;
        let names = field_strings(data, &scratch, &fields, header.start_line)?;
        build_plan(&names, options)?
    } else {
        build_ordinal_plan(options)?
    };

    let mut batch = BatchBuf::new(plan.output.len(), options.max_rows);
    while index < data.len() {
        if cancelled(options.cancel) {
            if !batch.is_empty() {
                let code = emit(&mut batch, &mut timings, on_batch)?;
                if code {
                    return Ok((Outcome::EarlyExit, timings));
                }
            }
            return Ok((Outcome::Cancelled, timings));
        }
        let record = read_record(
            data,
            index,
            line,
            options.delimiter,
            options.quote,
            plan.keep.max(1),
            &mut fields,
            &mut scratch,
        )?;
        index = record.next;
        line = record.next_line;
        timings.input_rows += 1;
        if consider_row(
            data,
            &scratch,
            &fields,
            &plan,
            record.start_line,
            options,
            &mut batch,
            &mut timings,
            on_batch,
        )? {
            return Ok((Outcome::EarlyExit, timings));
        }
    }
    if !batch.is_empty() {
        let stopped = emit(&mut batch, &mut timings, on_batch)?;
        if stopped {
            return Ok((Outcome::EarlyExit, timings));
        }
    }
    if cancelled(options.cancel) {
        return Ok((Outcome::Cancelled, timings));
    }
    Ok((Outcome::Completed, timings))
}

fn consider_row(
    data: &[u8],
    scratch: &[u8],
    fields: &[FieldLoc],
    plan: &Plan,
    source_row: u32,
    options: &ScanOptions<'_>,
    batch: &mut BatchBuf,
    timings: &mut Timings,
    on_batch: &mut impl FnMut(&PreparedBatch<'_>) -> i32,
) -> Result<bool, ScanError> {
    if let Some(filter_at) = plan.filter {
        if !filter_accepts(data, scratch, fields, filter_at, source_row, options)? {
            return Ok(false);
        }
    }

    let mut string_bytes = 0u64;
    for &physical in &plan.output {
        string_bytes = string_bytes
            .checked_add(projected_text_len(data, scratch, fields, physical)?)
            .ok_or_else(|| ScanError::new(ERROR_INVALID_SETTINGS, "row size overflow"))?;
    }
    let row_bytes = row_payload(plan.output.len(), string_bytes)?;
    if row_bytes > u64::from(options.max_bytes) {
        return Err(ScanError::at(
            ERROR_OVERSIZED_ROW,
            format!(
                "row {source_row} is {row_bytes} bytes and exceeds the {} byte batch limit",
                options.max_bytes
            ),
            source_row,
            0,
        ));
    }
    let next_bytes = batch.bytes.checked_add(row_bytes).ok_or_else(|| {
        ScanError::new(ERROR_INVALID_SETTINGS, "batch size overflow")
    })?;
    let full = !batch.is_empty()
        && (batch.len() as u32 >= options.max_rows || next_bytes > u64::from(options.max_bytes));
    if full && emit(batch, timings, on_batch)? {
        return Ok(true);
    }

    push_row(batch, data, scratch, fields, source_row, &plan.output)?;
    batch.bytes = batch.bytes.checked_add(row_bytes).ok_or_else(|| {
        ScanError::new(ERROR_INVALID_SETTINGS, "batch size overflow")
    })?;
    timings.accepted_rows += 1;
    Ok(false)
}

fn filter_accepts(
    data: &[u8],
    scratch: &[u8],
    fields: &[FieldLoc],
    physical: usize,
    source_row: u32,
    options: &ScanOptions<'_>,
) -> Result<bool, ScanError> {
    let Some(loc) = fields.get(physical).copied() else {
        return Ok(false);
    };
    let bytes = field_bytes(data, scratch, loc);
    if bytes.is_empty() {
        return Ok(false);
    }
    if let Some(value) = parse_i64(bytes) {
        return Ok(value >= options.filter_min);
    }
    if let Some(value) = parse_f64(bytes) {
        return Ok(f64_ge_i64(value, options.filter_min));
    }
    if std::str::from_utf8(bytes).is_err() {
        return Err(ScanError::at(
            ERROR_BAD_UTF8,
            format!("filter value on row {source_row} is not UTF-8"),
            source_row,
            physical as u32 + 1,
        ));
    }
    Err(ScanError::at(
        ERROR_NON_NUMERIC_FILTER,
        format!("non-numeric filter value on row {source_row}"),
        source_row,
        physical as u32 + 1,
    ))
}

fn projected_text_len(
    data: &[u8],
    scratch: &[u8],
    fields: &[FieldLoc],
    physical: usize,
) -> Result<u64, ScanError> {
    let Some(loc) = fields.get(physical).copied() else {
        return Ok(0);
    };
    let bytes = field_bytes(data, scratch, loc);
    if bytes.is_empty() && loc.flags & FLAG_QUOTED == 0 {
        return Ok(0);
    }
    if parse_i64(bytes).is_some() || parse_f64(bytes).is_some() {
        return Ok(0);
    }
    Ok(bytes.len() as u64)
}

fn push_row(
    batch: &mut BatchBuf,
    data: &[u8],
    scratch: &[u8],
    fields: &[FieldLoc],
    source_row: u32,
    output: &[usize],
) -> Result<(), ScanError> {
    batch.source_rows.push(source_row);
    for &physical in output {
        let mut cell = FerrumCell {
            int_value: 0,
            float_value: 0.0,
            str_offset: 0,
            str_len: 0,
            ty: CELL_NULL,
            bool_value: 0,
            reserved0: 0,
            reserved1: 0,
        };
        if let Some(loc) = fields.get(physical).copied() {
            let bytes = field_bytes(data, scratch, loc);
            let quoted = loc.flags & FLAG_QUOTED != 0;
            if bytes.is_empty() && !quoted {
                // Null stays.
            } else if let Some(value) = parse_i64(bytes) {
                cell.ty = CELL_INT;
                cell.int_value = value;
            } else if let Some(value) = parse_f64(bytes) {
                cell.ty = CELL_FLOAT;
                cell.float_value = value;
            } else {
                check_utf8(bytes, source_row, physical)?;
                let (offset, len, intern) = stage_text(batch, bytes)?;
                cell.ty = CELL_STRING;
                cell.str_offset = offset;
                cell.str_len = len;
                if let Some(id) = intern {
                    cell.reserved0 = 1;
                    cell.reserved1 = id;
                }
            }
        }
        batch.cells.push(cell);
    }
    Ok(())
}

fn stage_text(batch: &mut BatchBuf, bytes: &[u8]) -> Result<(u32, u32, Option<u32>), ScanError> {
    if let Some(key) = pack_short(bytes) {
        if let Some(&(offset, len, id)) = batch.intern.get(&key) {
            return Ok((offset, len, Some(id)));
        }
        if batch.intern.len() < INTERN_LIMIT {
            let (offset, len) = batch.remember_intern(bytes);
            let id = batch.next_intern;
            batch.next_intern = batch.next_intern.saturating_add(1);
            batch.intern.insert(key, (offset, len, id));
            return Ok((offset, len, Some(id)));
        }
    }
    let (offset, len) = append_text(batch, bytes)?;
    Ok((offset, len, None))
}

fn append_text(batch: &mut BatchBuf, bytes: &[u8]) -> Result<(u32, u32), ScanError> {
    let offset = u32::try_from(batch.utf8.len())
        .map_err(|_| ScanError::new(ERROR_OVERSIZED_ROW, "batch text exceeds 4 GiB"))?;
    let len = u32::try_from(bytes.len())
        .map_err(|_| ScanError::new(ERROR_OVERSIZED_ROW, "a text cell exceeds 4 GiB"))?;
    batch.utf8.extend_from_slice(bytes);
    Ok((offset, len))
}

fn pack_short(bytes: &[u8]) -> Option<u64> {
    if bytes.len() > 4 {
        return None;
    }
    let mut key = bytes.len() as u64;
    for (index, byte) in bytes.iter().enumerate() {
        key |= u64::from(*byte) << (8 * (index + 1));
    }
    Some(key)
}

fn emit(
    batch: &mut BatchBuf,
    timings: &mut Timings,
    on_batch: &mut impl FnMut(&PreparedBatch<'_>) -> i32,
) -> Result<bool, ScanError> {
    if batch.is_empty() {
        return Ok(false);
    }
    timings.batches += 1;
    let code = on_batch(&batch.view());
    batch.clear_rows();
    if code == 1 {
        return Ok(true);
    }
    if code != 0 {
        return Err(ScanError::new(ERROR_CALLBACK, "callback failed"));
    }
    Ok(false)
}

fn row_payload(columns: usize, string_bytes: u64) -> Result<u64, ScanError> {
    let cells = (columns as u64)
        .checked_mul(CELL_BYTES)
        .ok_or_else(|| ScanError::new(ERROR_INVALID_SETTINGS, "row size overflow"))?;
    4u64.checked_add(cells)
        .and_then(|total| total.checked_add(string_bytes))
        .ok_or_else(|| ScanError::new(ERROR_INVALID_SETTINGS, "row size overflow"))
}

fn build_plan(names: &[String], options: &ScanOptions<'_>) -> Result<Plan, ScanError> {
    let mut positions: HashMap<&str, Vec<usize>> = HashMap::new();
    for (index, name) in names.iter().enumerate() {
        if name.is_empty() {
            return Err(ScanError::at(
                ERROR_EMPTY_NAME,
                format!("header column {} is empty", index + 1),
                1,
                index as u32 + 1,
            ));
        }
        positions.entry(name.as_str()).or_default().push(index);
    }
    let mut seen = HashMap::<&str, ()>::new();
    let mut output = Vec::with_capacity(options.columns.len());
    let mut last = 0usize;
    for name in options.columns {
        if name.is_empty() {
            return Err(ScanError::new(ERROR_EMPTY_NAME, "a requested column name is empty"));
        }
        if seen.insert(name, ()).is_some() {
            return Err(ScanError::new(
                ERROR_DUPLICATE_NAME,
                format!("duplicate requested column '{name}'"),
            ));
        }
        let physical = resolve(&positions, name)?;
        last = last.max(physical + 1);
        output.push(physical);
    }
    let filter = match options.filter_column {
        None => None,
        Some(name) => {
            if name.is_empty() {
                return Err(ScanError::new(ERROR_EMPTY_NAME, "the filter column name is empty"));
            }
            let physical = resolve(&positions, name)?;
            last = last.max(physical + 1);
            Some(physical)
        }
    };
    Ok(Plan {
        output,
        filter,
        keep: last,
    })
}

fn resolve(positions: &HashMap<&str, Vec<usize>>, name: &str) -> Result<usize, ScanError> {
    match positions.get(name) {
        None => Err(ScanError::at(
            ERROR_HEADER_NOT_FOUND,
            format!("header not found: {name}"),
            1,
            0,
        )),
        Some(list) if list.len() != 1 => Err(ScanError::at(
            ERROR_AMBIGUOUS_HEADER,
            format!("ambiguous header: {name}"),
            1,
            list[0] as u32 + 1,
        )),
        Some(list) => Ok(list[0]),
    }
}

fn build_ordinal_plan(options: &ScanOptions<'_>) -> Result<Plan, ScanError> {
    let mut seen = HashMap::<usize, ()>::new();
    let mut output = Vec::with_capacity(options.columns.len());
    let mut last = 0usize;
    for name in options.columns {
        let physical = parse_ordinal(name).ok_or_else(|| {
            ScanError::new(
                ERROR_INVALID_SETTINGS,
                format!("without a header, '{name}' is not a zero-based ordinal"),
            )
        })?;
        if physical >= MAX_COLUMNS {
            return Err(ScanError::new(ERROR_INVALID_SETTINGS, "column ordinal is too large"));
        }
        if seen.insert(physical, ()).is_some() {
            return Err(ScanError::new(
                ERROR_DUPLICATE_NAME,
                format!("duplicate requested column '{name}'"),
            ));
        }
        last = last.max(physical + 1);
        output.push(physical);
    }
    let filter = match options.filter_column {
        None => None,
        Some(name) => {
            let physical = parse_ordinal(name).ok_or_else(|| {
                ScanError::new(
                    ERROR_INVALID_SETTINGS,
                    format!("without a header, filter '{name}' is not a zero-based ordinal"),
                )
            })?;
            last = last.max(physical + 1);
            Some(physical)
        }
    };
    Ok(Plan {
        output,
        filter,
        keep: last,
    })
}

fn parse_ordinal(text: &str) -> Option<usize> {
    if text.is_empty() || (text.len() > 1 && text.starts_with('0')) {
        return None;
    }
    text.parse().ok()
}

fn field_strings(
    data: &[u8],
    scratch: &[u8],
    fields: &[FieldLoc],
    row: u32,
) -> Result<Vec<String>, ScanError> {
    let mut names = Vec::with_capacity(fields.len());
    for (index, loc) in fields.iter().copied().enumerate() {
        let bytes = field_bytes(data, scratch, loc);
        check_utf8(bytes, row, index)?;
        let name = std::str::from_utf8(bytes).expect("utf-8 checked");
        names.push(name.to_owned());
    }
    Ok(names)
}

fn field_bytes<'a>(data: &'a [u8], scratch: &'a [u8], loc: FieldLoc) -> &'a [u8] {
    let start = loc.start as usize;
    let end = loc.end as usize;
    if loc.flags & FLAG_SCRATCH != 0 {
        scratch.get(start..end).unwrap_or(&[])
    } else {
        data.get(start..end).unwrap_or(&[])
    }
}

fn check_utf8(bytes: &[u8], row: u32, column: usize) -> Result<(), ScanError> {
    if bytes.iter().any(|byte| *byte >= 0x80) && std::str::from_utf8(bytes).is_err() {
        return Err(ScanError::at(
            ERROR_BAD_UTF8,
            format!("field on row {row} is not UTF-8"),
            row,
            column as u32 + 1,
        ));
    }
    Ok(())
}

fn read_record(
    data: &[u8],
    start: usize,
    line: u32,
    delim: u8,
    quote: u8,
    max_keep: usize,
    out: &mut Vec<FieldLoc>,
    scratch: &mut Vec<u8>,
) -> Result<RecordEnd, ScanError> {
    out.clear();
    scratch.clear();
    match try_fast(data, start, line, delim, quote, max_keep, out) {
        Ok(record) => Ok(record),
        Err(NeedSlow) => {
            out.clear();
            scratch.clear();
            read_quoted(data, start, line, delim, quote, max_keep, out, scratch)
        }
    }
}

struct NeedSlow;

fn try_fast(
    data: &[u8],
    start: usize,
    line: u32,
    delim: u8,
    quote: u8,
    max_keep: usize,
    out: &mut Vec<FieldLoc>,
) -> Result<RecordEnd, NeedSlow> {
    let mut i = start;
    let mut field_start = start;
    let mut kept = 0usize;
    loop {
        if i > data.len() {
            return Err(NeedSlow);
        }
        let special = find_special(data, i, delim, quote);
        if special >= data.len() {
            push_file(out, field_start, data.len(), kept, max_keep);
            return Ok(RecordEnd {
                next: data.len(),
                next_line: line,
                start_line: line,
            });
        }
        let byte = data[special];
        if byte == quote {
            return Err(NeedSlow);
        }
        if byte == delim {
            if kept < max_keep {
                push_file(out, field_start, special, kept, max_keep);
                kept += 1;
            }
            if kept >= max_keep {
                let (next, extra) = skip_rest(data, special, quote).map_err(|_| NeedSlow)?;
                return Ok(RecordEnd {
                    next,
                    next_line: line.saturating_add(extra),
                    start_line: line,
                });
            }
            i = special + 1;
            field_start = i;
            continue;
        }
        if kept < max_keep {
            push_file(out, field_start, special, kept, max_keep);
        }
        let (next, extra) = consume_newline(data, special);
        return Ok(RecordEnd {
            next,
            next_line: line.saturating_add(extra),
            start_line: line,
        });
    }
}

fn push_file(out: &mut Vec<FieldLoc>, start: usize, end: usize, kept: usize, max_keep: usize) {
    if kept >= max_keep {
        return;
    }
    let Ok(start) = u32::try_from(start) else {
        return;
    };
    let Ok(end) = u32::try_from(end) else {
        return;
    };
    out.push(FieldLoc {
        start,
        end,
        flags: 0,
    });
}

fn skip_rest(data: &[u8], mut index: usize, quote: u8) -> Result<(usize, u32), ()> {
    let mut in_quotes = false;
    let mut lines = 0u32;
    while index < data.len() {
        let byte = data[index];
        if in_quotes {
            if byte == quote {
                if index + 1 < data.len() && data[index + 1] == quote {
                    index += 2;
                    continue;
                }
                in_quotes = false;
                index += 1;
                continue;
            }
            if byte == b'\n' || byte == b'\r' {
                index = advance_line(data, index, &mut lines);
                continue;
            }
            index += 1;
            continue;
        }
        if byte == quote {
            in_quotes = true;
            index += 1;
            continue;
        }
        if byte == b'\n' || byte == b'\r' {
            let (next, extra) = consume_newline(data, index);
            return Ok((next, lines.saturating_add(extra)));
        }
        index += 1;
    }
    if in_quotes {
        return Err(());
    }
    Ok((data.len(), lines))
}

fn read_quoted(
    data: &[u8],
    start: usize,
    line: u32,
    delim: u8,
    quote: u8,
    max_keep: usize,
    out: &mut Vec<FieldLoc>,
    scratch: &mut Vec<u8>,
) -> Result<RecordEnd, ScanError> {
    let mut index = start;
    let mut current_line = line;
    let mut kept = 0usize;
    loop {
        if kept >= max_keep {
            let (next, extra) = skip_rest(data, index, quote).map_err(|_| {
                ScanError::at(
                    ERROR_MALFORMED,
                    format!("unclosed quote starting on row {line}"),
                    line,
                    kept as u32,
                )
            })?;
            return Ok(RecordEnd {
                next,
                next_line: current_line.saturating_add(extra),
                start_line: line,
            });
        }
        if index >= data.len() {
            push_file(out, index, index, kept, max_keep);
            return Ok(RecordEnd {
                next: data.len(),
                next_line: current_line,
                start_line: line,
            });
        }
        if data[index] == quote {
            let parsed = read_quoted_field(
                data,
                index,
                current_line,
                delim,
                quote,
                scratch,
                line,
                kept,
            )?;
            out.push(parsed.loc);
            index = parsed.next;
            current_line = parsed.line;
            kept += 1;
            if parsed.record_end {
                return Ok(RecordEnd {
                    next: index,
                    next_line: current_line,
                    start_line: line,
                });
            }
            continue;
        }
        let content = index;
        while index < data.len() {
            let byte = data[index];
            if byte == quote {
                return Err(ScanError::at(
                    ERROR_MALFORMED,
                    format!("quote inside an unquoted field on row {line}"),
                    line,
                    kept as u32 + 1,
                ));
            }
            if byte == delim || byte == b'\n' || byte == b'\r' {
                break;
            }
            index += 1;
        }
        push_file(out, content, index, kept, max_keep);
        kept += 1;
        if index >= data.len() {
            return Ok(RecordEnd {
                next: data.len(),
                next_line: current_line,
                start_line: line,
            });
        }
        if data[index] == delim {
            index += 1;
            continue;
        }
        let (next, extra) = consume_newline(data, index);
        return Ok(RecordEnd {
            next,
            next_line: current_line.saturating_add(extra),
            start_line: line,
        });
    }
}

struct QuotedField {
    loc: FieldLoc,
    next: usize,
    line: u32,
    record_end: bool,
}

fn read_quoted_field(
    data: &[u8],
    mut index: usize,
    mut line: u32,
    delim: u8,
    quote: u8,
    scratch: &mut Vec<u8>,
    record_line: u32,
    column: usize,
) -> Result<QuotedField, ScanError> {
    index += 1;
    let content = index;
    let mut owned = false;
    let owned_at = scratch.len();
    let mut copy_from = index;
    loop {
        if index >= data.len() {
            return Err(ScanError::at(
                ERROR_MALFORMED,
                format!("unclosed quote starting on row {record_line}"),
                record_line,
                column as u32 + 1,
            ));
        }
        if data[index] == quote {
            if index + 1 < data.len() && data[index + 1] == quote {
                if !owned {
                    scratch.extend_from_slice(&data[content..index]);
                    owned = true;
                } else {
                    scratch.extend_from_slice(&data[copy_from..index]);
                }
                scratch.push(quote);
                index += 2;
                copy_from = index;
                continue;
            }
            let loc = if owned {
                scratch.extend_from_slice(&data[copy_from..index]);
                FieldLoc {
                    start: owned_at as u32,
                    end: scratch.len() as u32,
                    flags: FLAG_QUOTED | FLAG_SCRATCH,
                }
            } else {
                FieldLoc {
                    start: content as u32,
                    end: index as u32,
                    flags: FLAG_QUOTED,
                }
            };
            index += 1;
            if index >= data.len() {
                return Ok(QuotedField {
                    loc,
                    next: data.len(),
                    line,
                    record_end: true,
                });
            }
            let byte = data[index];
            if byte == delim {
                return Ok(QuotedField {
                    loc,
                    next: index + 1,
                    line,
                    record_end: false,
                });
            }
            if byte == b'\n' || byte == b'\r' {
                let (next, extra) = consume_newline(data, index);
                return Ok(QuotedField {
                    loc,
                    next,
                    line: line.saturating_add(extra),
                    record_end: true,
                });
            }
            return Err(ScanError::at(
                ERROR_MALFORMED,
                format!("unexpected character after a quoted field on row {record_line}"),
                record_line,
                column as u32 + 1,
            ));
        }
        if data[index] == b'\n' || data[index] == b'\r' {
            index = advance_line(data, index, &mut line);
            continue;
        }
        index += 1;
    }
}

fn advance_line(data: &[u8], index: usize, line: &mut u32) -> usize {
    *line = line.saturating_add(1);
    if data[index] == b'\r' && index + 1 < data.len() && data[index + 1] == b'\n' {
        return index + 2;
    }
    index + 1
}

fn consume_newline(data: &[u8], index: usize) -> (usize, u32) {
    if index >= data.len() {
        return (index, 0);
    }
    if data[index] == b'\r' {
        if index + 1 < data.len() && data[index + 1] == b'\n' {
            return (index + 2, 1);
        }
        return (index + 1, 1);
    }
    if data[index] == b'\n' {
        return (index + 1, 1);
    }
    (index, 0)
}

fn find_special(data: &[u8], start: usize, delim: u8, quote: u8) -> usize {
    if delim == b',' && quote == b'"' {
        return find_special_comma(data, start);
    }
    find_special_generic(data, start, delim, quote)
}

fn find_special_generic(data: &[u8], mut index: usize, delim: u8, quote: u8) -> usize {
    let end = data.len();
    while index < end {
        let byte = data[index];
        if byte == delim || byte == quote || byte == b'\n' || byte == b'\r' {
            return index;
        }
        index += 1;
    }
    end
}

fn find_special_comma(data: &[u8], start: usize) -> usize {
    #[cfg(target_arch = "aarch64")]
    {
        return find_special_comma_neon(data, start);
    }
    #[cfg(not(target_arch = "aarch64"))]
    {
        find_special_comma_scalar(data, start)
    }
}

fn find_special_comma_scalar(data: &[u8], mut index: usize) -> usize {
    let end = data.len();
    let ptr = data.as_ptr();
    unsafe {
        while index + 8 <= end {
            let plain = *ptr.add(index) > b','
                && *ptr.add(index + 1) > b','
                && *ptr.add(index + 2) > b','
                && *ptr.add(index + 3) > b','
                && *ptr.add(index + 4) > b','
                && *ptr.add(index + 5) > b','
                && *ptr.add(index + 6) > b','
                && *ptr.add(index + 7) > b',';
            if !plain {
                break;
            }
            index += 8;
        }
        while index < end {
            let byte = *ptr.add(index);
            if byte == b',' || byte == b'"' || byte == b'\n' || byte == b'\r' {
                return index;
            }
            index += 1;
        }
    }
    end
}

#[cfg(target_arch = "aarch64")]
fn find_special_comma_neon(data: &[u8], mut index: usize) -> usize {
    let end = data.len();
    let ptr = data.as_ptr();
    unsafe {
        while index + 16 <= end {
            if chunk_is_plain_neon(ptr.add(index)) {
                index += 16;
                continue;
            }
            let chunk_end = index + 16;
            while index < chunk_end {
                let byte = *ptr.add(index);
                if byte == b',' || byte == b'"' || byte == b'\n' || byte == b'\r' {
                    return index;
                }
                index += 1;
            }
        }
    }
    find_special_comma_scalar(data, index)
}

#[cfg(target_arch = "aarch64")]
#[target_feature(enable = "neon")]
unsafe fn chunk_is_plain_neon(ptr: *const u8) -> bool {
    use std::arch::aarch64::*;
    let gate = vdupq_n_u8(b',');
    let value = vld1q_u8(ptr);
    let low = vcleq_u8(value, gate);
    vmaxvq_u8(low) == 0
}

fn parse_i64(bytes: &[u8]) -> Option<i64> {
    if bytes.is_empty() {
        return None;
    }
    let (negative, digits) = if bytes[0] == b'-' {
        (true, &bytes[1..])
    } else {
        (false, bytes)
    };
    if digits.is_empty() || digits.len() > 19 {
        return None;
    }
    if digits.len() > 1 && digits[0] == b'0' {
        return None;
    }
    let mut value: u64 = 0;
    for &digit in digits {
        if !digit.is_ascii_digit() {
            return None;
        }
        value = value.checked_mul(10)?.checked_add(u64::from(digit - b'0'))?;
    }
    if negative {
        if value > i64::MAX as u64 + 1 {
            return None;
        }
        if value == i64::MAX as u64 + 1 {
            return Some(i64::MIN);
        }
        Some(-(value as i64))
    } else if value > i64::MAX as u64 {
        None
    } else {
        Some(value as i64)
    }
}

fn parse_f64(bytes: &[u8]) -> Option<f64> {
    let first = *bytes.first()?;
    if first != b'-' && first != b'.' && !first.is_ascii_digit() {
        return None;
    }
    if !bytes
        .iter()
        .any(|byte| *byte == b'.' || *byte == b'e' || *byte == b'E')
    {
        return None;
    }
    if mantissa_has_leading_zero(bytes) {
        return None;
    }
    let text = std::str::from_utf8(bytes).ok()?;
    let value: f64 = text.parse().ok()?;
    if value.is_finite() {
        Some(value)
    } else {
        None
    }
}

/// `00.5` and `01e2` stay text. `0.5` and `0e1` are ordinary zeros.
fn mantissa_has_leading_zero(bytes: &[u8]) -> bool {
    let rest = if bytes[0] == b'-' { &bytes[1..] } else { bytes };
    let significand = rest
        .split(|byte| *byte == b'e' || *byte == b'E')
        .next()
        .unwrap_or(rest);
    let integer = significand
        .split(|byte| *byte == b'.')
        .next()
        .unwrap_or(significand);
    integer.len() > 1 && integer.first() == Some(&b'0')
}

/// `value >= minimum` without rounding `minimum` into an f64.
fn f64_ge_i64(value: f64, minimum: i64) -> bool {
    const EXACT_LIMIT: f64 = 9_007_199_254_740_992.0; // 2^53
    if !value.is_finite() {
        return false;
    }
    if value >= EXACT_LIMIT {
        if value >= 9_223_372_036_854_775_808.0 {
            return true;
        }
        return (value as i64) >= minimum;
    }
    if value <= -EXACT_LIMIT {
        if value < -9_223_372_036_854_775_808.0 {
            return false;
        }
        return (value as i64) >= minimum;
    }
    if minimum > (1i64 << 53) {
        return false;
    }
    if minimum < -(1i64 << 53) {
        return true;
    }
    value >= minimum as f64
}

fn cancelled(flag: Option<&AtomicBool>) -> bool {
    flag.is_some_and(|flag| flag.load(Ordering::Relaxed))
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn comma_finder_matches_the_scalar_scan() {
        let sample = b"P000001,Group-12,IE,10000\n\"quoted\",1\r\nplain";
        let mut index = 0;
        while index < sample.len() {
            let scalar = find_special_comma_scalar(sample, index);
            let actual = find_special_comma(sample, index);
            assert_eq!(actual, scalar, "at {index}");
            if actual >= sample.len() {
                break;
            }
            index = actual + 1;
        }
    }

    #[test]
    fn integers_keep_leading_zeroes_as_text_shape() {
        assert_eq!(parse_i64(b"42"), Some(42));
        assert_eq!(parse_i64(b"-7"), Some(-7));
        assert_eq!(parse_i64(b"0"), Some(0));
        assert_eq!(parse_i64(b"00100"), None);
        assert_eq!(parse_i64(b"P1"), None);
        assert_eq!(parse_i64(b"9223372036854775807"), Some(i64::MAX));
        assert_eq!(parse_i64(b"-9223372036854775808"), Some(i64::MIN));
        assert_eq!(parse_i64(b"9223372036854775808"), None);
    }

    #[test]
    fn floats_keep_extra_leading_zeroes_as_text() {
        assert_eq!(parse_f64(b"0.5"), Some(0.5));
        assert_eq!(parse_f64(b"-0.5"), Some(-0.5));
        assert_eq!(parse_f64(b"1.5"), Some(1.5));
        assert_eq!(parse_f64(b"1e2"), Some(100.0));
        assert_eq!(parse_f64(b"0e1"), Some(0.0));
        assert_eq!(parse_f64(b"00.5"), None);
        assert_eq!(parse_f64(b"-00.5"), None);
        assert_eq!(parse_f64(b"01e2"), None);
    }

    #[test]
    fn float_bound_does_not_round_the_threshold() {
        let threshold = (1i64 << 53) + 1;
        assert!(!f64_ge_i64(9_007_199_254_740_992.0, threshold));
        assert!(f64_ge_i64(9_007_199_254_740_994.0, threshold));
        assert!(f64_ge_i64(1.5, 1));
        assert!(!f64_ge_i64(1.5, 2));
        assert!(f64_ge_i64(-1.5, -2));
        assert!(!f64_ge_i64(-1.5, -1));
        assert!(f64_ge_i64(-0.5, -(1i64 << 53) - 1));
        assert!(!f64_ge_i64(1.5, (1i64 << 53) + 1));
    }
}
