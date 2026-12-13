using System.Text;

namespace Ferrum.Csv;

/// <summary>
/// One projected row. The row and any span it returns are valid only for the current callback.
/// </summary>
public readonly ref struct CsvRow
{
    private readonly ref FerrumBatchView _view;
    private readonly int _index;
    private readonly ScanState _state;

    internal unsafe CsvRow(ref FerrumBatchView view, int index, ScanState state)
    {
        _view = ref view;
        _index = index;
        _state = state;
    }

    /// <summary>One-based line where this record starts. A quoted field can span later lines.</summary>
    public int RowNumber
    {
        get
        {
            unsafe
            {
                return checked((int)_view.SourceRows[_index]);
            }
        }
    }

    public int ColumnCount
    {
        get
        {
            unsafe
            {
                return checked((int)_view.ColumnCount);
            }
        }
    }

    public bool IsNull(int column) => Cell(column).Ty == (byte)CsvCellKind.Null;

    public CsvCellKind Kind(int column) => (CsvCellKind)Cell(column).Ty;

    public ReadOnlySpan<byte> GetUtf8(int column)
    {
        var cell = Cell(column);
        if (cell.Ty != (byte)CsvCellKind.Text)
            throw new InvalidOperationException($"Cell is {(CsvCellKind)cell.Ty}, not text.");
        return Utf8(cell);
    }

    public string GetString(int column)
    {
        var cell = Cell(column);
        if (cell.Ty != (byte)CsvCellKind.Text)
            throw new InvalidOperationException($"Cell is {(CsvCellKind)cell.Ty}, not text.");
        var utf8 = Utf8(cell);
        if (cell.Reserved0 == 1)
            return _state.ShortText.Resolve(cell.Reserved1, utf8);
        if (utf8.IsEmpty)
            return "";
        if (Ascii.IsValid(utf8))
            return DecodeAscii(utf8);
        return Encoding.UTF8.GetString(utf8);
    }

    public long GetInt64(int column)
    {
        var cell = Cell(column);
        if (cell.Ty != (byte)CsvCellKind.Int64)
            throw new InvalidOperationException($"Cell is {(CsvCellKind)cell.Ty}, not an integer.");
        return cell.IntValue;
    }

    public double GetDouble(int column)
    {
        var cell = Cell(column);
        return (CsvCellKind)cell.Ty switch
        {
            CsvCellKind.Float64 => cell.FloatValue,
            CsvCellKind.Int64 => cell.IntValue,
            var kind => throw new InvalidOperationException($"Cell is {kind}, not a number."),
        };
    }

    public CsvCellValue Copy(int column)
    {
        var cell = Cell(column);
        var kind = (CsvCellKind)cell.Ty;
        return kind switch
        {
            CsvCellKind.Null => new CsvCellValue(kind, false, 0, 0, null),
            CsvCellKind.Int64 => new CsvCellValue(kind, false, cell.IntValue, cell.IntValue, null),
            CsvCellKind.Float64 => new CsvCellValue(kind, false, 0, cell.FloatValue, null),
            CsvCellKind.Text => new CsvCellValue(kind, false, 0, 0, GetString(column)),
            _ => throw new InvalidOperationException($"Unknown cell kind {cell.Ty}."),
        };
    }

    private FerrumCell Cell(int column)
    {
        unsafe
        {
            if ((uint)column >= _view.ColumnCount)
                throw new ArgumentOutOfRangeException(nameof(column));
            var index = checked((_index * (int)_view.ColumnCount) + column);
            return _view.Cells[index];
        }
    }

    private ReadOnlySpan<byte> Utf8(FerrumCell cell)
    {
        unsafe
        {
            var end = (ulong)cell.StrOffset + cell.StrLen;
            if (end > _view.Utf8Len)
                throw new CsvException(CsvErrorCode.Malformed, 0, 0, "String offset is outside the batch buffer.");
            if (cell.StrLen == 0)
                return ReadOnlySpan<byte>.Empty;
            return new ReadOnlySpan<byte>(_view.Utf8 + cell.StrOffset, checked((int)cell.StrLen));
        }
    }

    private static unsafe string DecodeAscii(ReadOnlySpan<byte> utf8)
    {
        fixed (byte* pointer = utf8)
        {
            var address = (nint)pointer;
            return string.Create(utf8.Length, address, static (destination, state) =>
            {
                var source = (byte*)state;
                for (var index = 0; index < destination.Length; index++)
                    destination[index] = (char)source[index];
            });
        }
    }
}
