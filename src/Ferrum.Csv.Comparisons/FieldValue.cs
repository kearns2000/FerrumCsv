namespace Ferrum.Csv.Comparisons;

public readonly record struct FieldValue(bool IsNull, string? Text, long Integer, bool IsInteger)
{
    public static FieldValue Null { get; } = new(true, null, 0, false);

    public static FieldValue FromText(string? text) =>
        text is null ? Null : new(false, text, 0, false);

    public static FieldValue FromInt(long value) => new(false, null, value, true);
}

public delegate void RowHandler(int sourceRow, ReadOnlySpan<FieldValue> fields);

public interface ICsvReader
{
    string Name { get; }

    /// <summary>
    /// <paramref name="asInteger"/> is parallel to <paramref name="columns"/>.
    /// True means that projected field is consumed as an integer, matching <c>GetInt64</c>.
    /// </summary>
    void Scan(
        string path,
        IReadOnlyList<string> columns,
        IReadOnlyList<bool> asInteger,
        string? filterColumn,
        long? atLeast,
        RowHandler onRow);
}
