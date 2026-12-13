namespace Ferrum.Csv.Comparisons;

/// <summary>
/// FourLambda's UTF-8 reader is built around AVX2. It is scouted only on hosts that have it.
/// </summary>
public sealed class FourLambdaCsvReader : ICsvReader
{
    public string Name => "FourLambda.Csv";

    public void Scan(
        string path,
        IReadOnlyList<string> columns,
        IReadOnlyList<bool> asInteger,
        string? filterColumn,
        long? atLeast,
        RowHandler onRow)
    {
        if (!System.Runtime.Intrinsics.X86.Avx2.IsSupported)
            throw new BaselineReadException("FourLambda.Csv UTF-8 reader requires AVX2.");

        using var stream = File.OpenRead(path);
        using var reader = new global::FourLambda.Csv.CsvReaderUtf8(stream, true, 1 << 20, 256, ',');
        var headers = reader.Headers ?? throw new BaselineReadException("FourLambda.Csv did not read a header.");
        var mapped = new int[columns.Count];
        for (var index = 0; index < columns.Count; index++)
            mapped[index] = Lookup(headers, columns[index]);
        var filterIndex = filterColumn is null ? -1 : Lookup(headers, filterColumn);
        var fields = new FieldValue[columns.Count];
        var sourceRow = 1;
        while (reader.ReadNext())
        {
            sourceRow++;
            if (atLeast is { } minimum && filterIndex >= 0)
            {
                var raw = reader.GetString(filterIndex) ?? "";
                if (raw.Length == 0)
                    continue;
                if (!SepCsvReader.TryLong(raw, out var value))
                    throw new BaselineReadException($"Non-numeric filter value in {filterColumn} on row {sourceRow}.");
                if (value < minimum)
                    continue;
            }

            for (var index = 0; index < mapped.Length; index++)
            {
                if (asInteger[index])
                {
                    try
                    {
                        fields[index] = FieldValue.FromInt(reader.GetInt64(mapped[index]));
                    }
                    catch (FormatException)
                    {
                        var raw = reader.GetString(mapped[index]) ?? "";
                        fields[index] = raw.Length == 0
                            ? FieldValue.Null
                            : throw new BaselineReadException($"Non-numeric value in {columns[index]} on row {sourceRow}.");
                    }
                }
                else
                {
                    fields[index] = FieldValue.FromText(reader.GetString(mapped[index]) ?? "");
                }
            }

            onRow(sourceRow, fields);
        }
    }

    private static int Lookup(IReadOnlyDictionary<string, int> headers, string name)
    {
        if (!headers.TryGetValue(name, out var index))
            throw new BaselineReadException($"Header not found: {name}");
        return index;
    }
}
