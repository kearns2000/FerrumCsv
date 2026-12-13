namespace Ferrum.Csv;

/// <summary>Dialect for one scan. v1 reads UTF-8 only.</summary>
public readonly record struct CsvScanOptions
{
    public char Delimiter { get; init; }

    public char Quote { get; init; }

    /// <summary>
    /// When true, the first record is a header and <c>columns</c> are header names.
    /// When false, <c>columns</c> are zero-based ordinals such as <c>"0"</c>.
    /// </summary>
    public bool HasHeader { get; init; }

    public static CsvScanOptions Default { get; } = new()
    {
        Delimiter = ',',
        Quote = '"',
        HasHeader = true,
    };
}
