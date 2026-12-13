using System.Globalization;
using nietras.SeparatedValues;

namespace Ferrum.Csv.Comparisons;

/// <summary>
/// Sep with quote parsing on, or with <c>DisableQuotesParsing</c> for the unquoted policies files.
/// Both are correct on those files. The unquoted setting is the faster honest configuration.
/// </summary>
public sealed class SepCsvReader(bool parseQuotes) : ICsvReader
{
    public string Name { get; } = parseQuotes ? "Sep" : "Sep.Unquoted";

    public void Scan(
        string path,
        IReadOnlyList<string> columns,
        IReadOnlyList<bool> asInteger,
        string? filterColumn,
        long? atLeast,
        RowHandler onRow)
    {
        using var reader = Sep.New(',').Reader(options => options with
        {
            HasHeader = true,
            DisableQuotesParsing = !parseQuotes,
            Unescape = parseQuotes,
            CultureInfo = CultureInfo.InvariantCulture,
        }).FromFile(path);

        var mapped = new int[columns.Count];
        for (var index = 0; index < columns.Count; index++)
            mapped[index] = HeaderIndex(reader, columns[index]);
        var filterIndex = filterColumn is null ? -1 : HeaderIndex(reader, filterColumn);
        var fields = new FieldValue[columns.Count];
        var sourceRow = 1;
        foreach (var row in reader)
        {
            sourceRow++;
            if (atLeast is { } minimum && filterIndex >= 0)
            {
                var filter = row[filterIndex];
                if (filter.Span.IsEmpty)
                    continue;
                if (!TryLong(filter.Span, out var value))
                    throw new BaselineReadException($"Non-numeric filter value in {filterColumn} on row {sourceRow}.");
                if (value < minimum)
                    continue;
            }

            for (var index = 0; index < mapped.Length; index++)
            {
                var col = row[mapped[index]];
                fields[index] = asInteger[index]
                    ? IntegerField(col.Span, columns[index], sourceRow)
                    : FieldValue.FromText(col.Span.IsEmpty ? "" : col.ToString());
            }

            onRow(sourceRow, fields);
        }
    }

    private static int HeaderIndex(SepReader reader, string name)
    {
        var index = reader.Header.IndexOf(name);
        if (index < 0)
            throw new BaselineReadException($"Header not found: {name}");
        return index;
    }

    private static FieldValue IntegerField(ReadOnlySpan<char> span, string name, int row)
    {
        if (span.IsEmpty)
            return FieldValue.Null;
        if (!TryLong(span, out var value))
            throw new BaselineReadException($"Non-numeric value in {name} on row {row}.");
        return FieldValue.FromInt(value);
    }

    internal static bool TryLong(ReadOnlySpan<char> span, out long value)
    {
        if (HasLeadingZero(span))
        {
            value = 0;
            return false;
        }

        return long.TryParse(span, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out value);
    }

    private static bool HasLeadingZero(ReadOnlySpan<char> span)
    {
        if (!span.IsEmpty && span[0] == '-')
            span = span[1..];
        return span.Length > 1 && span[0] == '0';
    }
}
