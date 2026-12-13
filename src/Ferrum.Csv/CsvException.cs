namespace Ferrum.Csv;

/// <summary>A scan failed before or while reading the file.</summary>
public sealed class CsvException : Exception
{
    public CsvException(CsvErrorCode code, uint row, uint column, string message)
        : base(message)
    {
        Code = code;
        Row = row;
        Column = column;
    }

    public CsvErrorCode Code { get; }

    /// <summary>One-based source row, or zero when the failure is not a field.</summary>
    public uint Row { get; }

    /// <summary>One-based source column, or zero when the failure is not a field.</summary>
    public uint Column { get; }
}

public enum CsvErrorCode
{
    EmptyName = 1,
    DuplicateName = 2,
    HeaderNotFound = 4,
    AmbiguousHeader = 5,
    NonNumericFilter = 6,
    Unsupported = 7,
    OversizedRow = 8,
    InvalidSettings = 9,
    Malformed = 10,
    Io = 11,
    Callback = 12,
    BadUtf8 = 13,
    AbiMismatch = 100,
    Panic = 101,
}
