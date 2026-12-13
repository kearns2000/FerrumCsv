namespace Ferrum.Csv.Comparisons;

public static class CsvReaders
{
    /// <summary>Readers that are correct on the policies fixtures and run on osx-arm64.</summary>
    public static IReadOnlyList<ICsvReader> Release { get; } =
    [
        new SepCsvReader(parseQuotes: true),
        new SepCsvReader(parseQuotes: false),
        new SylvanCsvReader(),
        new CsvHelperReader(),
        new NRecoCsvReader(),
    ];

    public static ICsvReader? FourLambdaOrNull() =>
        System.Runtime.Intrinsics.X86.Avx2.IsSupported ? new FourLambdaCsvReader() : null;
}
