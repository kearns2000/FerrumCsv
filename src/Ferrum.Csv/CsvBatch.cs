namespace Ferrum.Csv;

/// <summary>A borrowed batch. Valid only until the callback returns.</summary>
public readonly ref struct CsvBatch
{
    private readonly ref FerrumBatchView _view;
    private readonly ScanState _state;

    internal unsafe CsvBatch(ref FerrumBatchView view, ScanState state)
    {
        _view = ref view;
        _state = state;
    }

    public int RowCount
    {
        get
        {
            unsafe
            {
                return checked((int)_view.RowCount);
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

    public CsvRow this[int index]
    {
        get
        {
            if ((uint)index >= (uint)RowCount)
                throw new ArgumentOutOfRangeException(nameof(index));
            unsafe
            {
                return new CsvRow(ref _view, index, _state);
            }
        }
    }

    public void Stop() => _state.StopRequested = true;

    public Enumerator GetEnumerator() => new(this);

    public ref struct Enumerator
    {
        private readonly CsvBatch _batch;
        private int _index;

        internal Enumerator(CsvBatch batch)
        {
            _batch = batch;
            _index = -1;
        }

        public CsvRow Current => _batch[_index];

        public bool MoveNext()
        {
            var next = _index + 1;
            if (next >= _batch.RowCount)
                return false;
            _index = next;
            return true;
        }
    }
}

internal sealed class ScanState(CsvBatchCallback callback)
{
    public CsvBatchCallback Callback { get; } = callback;

    public System.Runtime.ExceptionServices.ExceptionDispatchInfo? Exception { get; set; }

    public bool StopRequested { get; set; }

    public ShortTextCache ShortText { get; } = new();
}

/// <summary>
/// One managed string per short repeated value. The native scanner marks those cells
/// with an intern id so a repeated region does not allocate on every row.
/// </summary>
internal sealed class ShortTextCache
{
    private string?[] _slots = new string?[16];

    public string Resolve(uint index, ReadOnlySpan<byte> utf8)
    {
        if (index < (uint)_slots.Length && _slots[index] is { } hit)
            return hit;
        var text = utf8.IsEmpty ? "" : System.Text.Encoding.UTF8.GetString(utf8);
        if (index >= 10_000)
            return text;
        if (index >= (uint)_slots.Length)
        {
            var grown = new string?[Math.Max((int)index + 1, _slots.Length * 2)];
            Array.Copy(_slots, grown, _slots.Length);
            _slots = grown;
        }

        _slots[index] = text;
        return text;
    }
}
