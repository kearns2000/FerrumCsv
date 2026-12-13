using System.Globalization;
using Sylvan.Data.Csv;

namespace Ferrum.Csv.Comparisons;

public sealed class SylvanCsvReader : ICsvReader
{
    public string Name => "Sylvan.Data.Csv";

    public void Scan(
        string path,
        IReadOnlyList<string> columns,
        IReadOnlyList<bool> asInteger,
        string? filterColumn,
        long? atLeast,
        RowHandler onRow)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16, FileOptions.SequentialScan);
        using var text = new StreamReader(stream);
        using var csv = CsvDataReader.Create(text, new CsvDataReaderOptions { HasHeaders = true });
        var headers = new string?[csv.FieldCount];
        for (var index = 0; index < headers.Length; index++)
            headers[index] = csv.GetName(index);
        var mapped = ColumnSelection.Map(headers, columns, filterColumn, out var filterIndex);
        var fields = new FieldValue[columns.Count];
        while (csv.Read())
        {
            var sourceRow = checked((int)csv.RowNumber);
            if (atLeast is { } minimum && filterIndex >= 0 && !Accepts(csv, filterIndex, minimum, filterColumn!, sourceRow))
                continue;
            for (var index = 0; index < mapped.Length; index++)
                fields[index] = Read(csv, mapped[index], asInteger[index], columns[index], sourceRow);
            onRow(sourceRow, fields);
        }
    }

    private static bool Accepts(CsvDataReader csv, int index, long minimum, string name, int row)
    {
        if (csv.IsDBNull(index))
            return false;
        try
        {
            return csv.GetInt64(index) >= minimum;
        }
        catch (FormatException)
        {
            var text = csv.GetString(index);
            if (text.Length == 0)
                return false;
            throw new BaselineReadException($"Non-numeric filter value in {name} on row {row}.");
        }
    }

    private static FieldValue Read(CsvDataReader csv, int index, bool asInteger, string name, int row)
    {
        if (csv.IsDBNull(index))
            return FieldValue.Null;
        if (!asInteger)
            return FieldValue.FromText(csv.GetString(index));
        try
        {
            return FieldValue.FromInt(csv.GetInt64(index));
        }
        catch (FormatException)
        {
            var text = csv.GetString(index);
            if (text.Length == 0)
                return FieldValue.Null;
            throw new BaselineReadException($"Non-numeric value in {name} on row {row}.");
        }
    }
}
