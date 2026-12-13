namespace Ferrum.Csv;

/// <summary>A numeric lower bound applied in the native scanner before a row is transferred.</summary>
public readonly record struct CsvFilter
{
    private CsvFilter(string column, long minimum)
    {
        ArgumentException.ThrowIfNullOrEmpty(column);
        Column = column;
        Minimum = minimum;
    }

    public string Column { get; }

    public long Minimum { get; }

    public static CsvFilter AtLeast(string column, long minimum) => new(column, minimum);
}
