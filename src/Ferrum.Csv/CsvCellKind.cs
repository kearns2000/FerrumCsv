namespace Ferrum.Csv;

public enum CsvCellKind : byte
{
    Null = 0,
    Boolean = 1,
    Int64 = 2,
    Float64 = 3,
    Text = 4,
}
