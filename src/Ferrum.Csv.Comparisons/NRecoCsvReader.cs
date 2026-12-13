using System.Globalization;

namespace Ferrum.Csv.Comparisons;

public sealed class NRecoCsvReader : ICsvReader
{
    public string Name => "NReco.Csv";

    public void Scan(
        string path,
        IReadOnlyList<string> columns,
        IReadOnlyList<bool> asInteger,
        string? filterColumn,
        long? atLeast,
        RowHandler onRow)
    {
        using var text = new StreamReader(path);
        var csv = new NReco.Csv.CsvReader(text, ",") { TrimFields = false };
        if (!csv.Read())
            throw new BaselineReadException("NReco.Csv did not read a header.");
        var headers = new string?[csv.FieldsCount];
        for (var index = 0; index < headers.Length; index++)
            headers[index] = csv[index];
        var mapped = ColumnSelection.Map(headers, columns, filterColumn, out var filterIndex);
        var fields = new FieldValue[columns.Count];
        var sourceRow = 1;
        while (csv.Read())
        {
            sourceRow++;
            if (atLeast is { } minimum && filterIndex >= 0)
            {
                var raw = filterIndex < csv.FieldsCount ? csv[filterIndex] ?? "" : "";
                if (raw.Length == 0)
                    continue;
                if (!SepCsvReader.TryLong(raw, out var value))
                    throw new BaselineReadException($"Non-numeric filter value in {filterColumn} on row {sourceRow}.");
                if (value < minimum)
                    continue;
            }

            for (var index = 0; index < mapped.Length; index++)
            {
                var physical = mapped[index];
                var raw = physical < csv.FieldsCount ? csv[physical] ?? "" : "";
                if (asInteger[index])
                {
                    if (raw.Length == 0)
                        fields[index] = FieldValue.Null;
                    else if (!SepCsvReader.TryLong(raw, out var value))
                        throw new BaselineReadException($"Non-numeric value in {columns[index]} on row {sourceRow}.");
                    else
                        fields[index] = FieldValue.FromInt(value);
                }
                else
                {
                    fields[index] = FieldValue.FromText(raw);
                }
            }

            onRow(sourceRow, fields);
        }
    }
}
