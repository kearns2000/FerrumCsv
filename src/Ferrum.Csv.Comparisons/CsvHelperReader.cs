using System.Globalization;
using CsvHelper;
using CsvHelper.Configuration;

namespace Ferrum.Csv.Comparisons;

public sealed class CsvHelperReader : ICsvReader
{
    public string Name => "CsvHelper";

    public void Scan(
        string path,
        IReadOnlyList<string> columns,
        IReadOnlyList<bool> asInteger,
        string? filterColumn,
        long? atLeast,
        RowHandler onRow)
    {
        using var text = new StreamReader(path);
        var configuration = new CsvConfiguration(CultureInfo.InvariantCulture)
        {
            HasHeaderRecord = true,
            DetectDelimiter = false,
            BadDataFound = null,
        };
        using var csv = new CsvReader(text, configuration);
        if (!csv.Read() || !csv.ReadHeader() || csv.HeaderRecord is null)
            throw new BaselineReadException("CsvHelper did not read a header.");
        var mapped = ColumnSelection.Map(csv.HeaderRecord, columns, filterColumn, out var filterIndex);
        var fields = new FieldValue[columns.Count];
        var sourceRow = 1;
        while (csv.Read())
        {
            sourceRow++;
            if (atLeast is { } minimum && filterIndex >= 0)
            {
                if (!csv.TryGetField<long>(filterIndex, out var value))
                {
                    if (string.IsNullOrEmpty(csv.GetField(filterIndex)))
                        continue;
                    throw new BaselineReadException($"Non-numeric filter value in {filterColumn} on row {sourceRow}.");
                }

                if (value < minimum)
                    continue;
            }

            for (var index = 0; index < mapped.Length; index++)
            {
                if (asInteger[index])
                {
                    if (csv.TryGetField<long>(mapped[index], out var value))
                        fields[index] = FieldValue.FromInt(value);
                    else if (string.IsNullOrEmpty(csv.GetField(mapped[index])))
                        fields[index] = FieldValue.Null;
                    else
                        throw new BaselineReadException($"Non-numeric value in {columns[index]} on row {sourceRow}.");
                }
                else
                {
                    fields[index] = FieldValue.FromText(csv.GetField(mapped[index]) ?? "");
                }
            }

            onRow(sourceRow, fields);
        }
    }
}
