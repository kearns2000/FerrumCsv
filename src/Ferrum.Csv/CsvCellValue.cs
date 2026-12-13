namespace Ferrum.Csv;

/// <summary>An owned copy of one field. It stays valid after the scan moves on.</summary>
public readonly struct CsvCellValue
{
    public CsvCellKind Kind { get; }

    public bool Boolean { get; }

    public long Int64 { get; }

    public double Float64 { get; }

    public string? Text { get; }

    public bool IsNull => Kind == CsvCellKind.Null;

    internal CsvCellValue(CsvCellKind kind, bool boolean, long int64, double float64, string? text)
    {
        Kind = kind;
        Boolean = boolean;
        Int64 = int64;
        Float64 = float64;
        Text = text;
    }

    public string GetString() =>
        Kind == CsvCellKind.Text ? Text! : throw new InvalidOperationException($"Cell is {Kind}, not text.");

    public long GetInt64() =>
        Kind == CsvCellKind.Int64 ? Int64 : throw new InvalidOperationException($"Cell is {Kind}, not an integer.");

    public double GetDouble() => Kind switch
    {
        CsvCellKind.Float64 => Float64,
        CsvCellKind.Int64 => Int64,
        _ => throw new InvalidOperationException($"Cell is {Kind}, not a number."),
    };
}
