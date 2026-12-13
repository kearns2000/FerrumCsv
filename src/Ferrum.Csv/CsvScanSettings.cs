namespace Ferrum.Csv;

/// <summary>
/// Batch limits. The scanner flushes when the next accepted row would exceed either limit.
/// </summary>
public readonly record struct CsvScanSettings
{
    public CsvScanSettings()
    {
        MaxRows = 1024;
        MaxBytes = 1024 * 1024;
    }

    public int MaxRows { get; init; }

    public int MaxBytes { get; init; }

    public static CsvScanSettings Default => new();
}
