using System.Runtime.InteropServices;
using Ferrum.Csv.Comparisons;

namespace Ferrum.Csv.Tests;

public class NativeScanTests
{
    [Fact]
    public void Abi_layout_matches_the_native_library()
    {
        var native = Csv.ReadAbiLayout();
        Assert.Equal(1u, native.AbiVersion);
        Assert.Equal(32u, native.CellSize);
        Assert.Equal(8u, native.CellAlign);
        Assert.Equal(112u, native.RequestSize);
        Assert.Equal(40u, native.BatchSize);
        Assert.Equal((uint)IntPtr.Size, native.PointerSize);
        unsafe
        {
            Assert.Equal(native.CellSize, (uint)sizeof(FerrumCell));
            Assert.Equal(native.BatchSize, (uint)sizeof(FerrumBatchView));
            Assert.Equal(native.RequestSize, (uint)sizeof(FerrumScanRequest));
        }

        Assert.Equal(88, Marshal.OffsetOf<FerrumScanRequest>(nameof(FerrumScanRequest.Callback)).ToInt32());
        Assert.Equal(104, Marshal.OffsetOf<FerrumScanRequest>(nameof(FerrumScanRequest.Cancel)).ToInt32());
        Assert.Equal(24, Marshal.OffsetOf<FerrumScanRequest>(nameof(FerrumScanRequest.Delimiter)).ToInt32());
    }

    [Fact]
    public void Projects_reordered_columns_quotes_and_types()
    {
        var path = Write("basic", "Name,Note,Amount\na,\"b,c\",10\n\"quote \"\"x\"\"\",,\n");
        var seen = new List<(int Row, string Name, string? Note, long? Amount)>();
        Csv.Scan(path, ["Amount", "Name", "Note"], batch =>
        {
            foreach (var row in batch)
            {
                seen.Add((
                    row.RowNumber,
                    row.GetString(1),
                    row.IsNull(2) ? null : row.GetString(2),
                    row.IsNull(0) ? null : row.GetInt64(0)));
            }
        });
        Assert.Equal([(2, "a", "b,c", (long?)10), (3, "quote \"x\"", null, null)], seen);
    }

    [Fact]
    public void Embedded_newline_crlf_and_leading_zeroes()
    {
        var path = Write("edges", "Id,Text,Whole,Fraction\r\n00100,\"line\r\nbreak\",42,1.5\r\n");
        Csv.Scan(path, ["Id", "Text", "Whole", "Fraction"], batch =>
        {
            var row = batch[0];
            Assert.Equal(2, row.RowNumber);
            Assert.Equal("00100", row.GetString(0));
            Assert.Equal(CsvCellKind.Text, row.Kind(0));
            Assert.Equal("line\r\nbreak", row.GetString(1));
            Assert.Equal("line\r\nbreak", System.Text.Encoding.UTF8.GetString(row.GetUtf8(1)));
            Assert.Equal(42, row.GetInt64(2));
            Assert.Equal(1.5, row.GetDouble(3));
            var rejectedInt = false;
            var rejectedText = false;
            try
            {
                row.GetInt64(0);
            }
            catch (InvalidOperationException)
            {
                rejectedInt = true;
            }

            try
            {
                row.GetString(2);
            }
            catch (InvalidOperationException)
            {
                rejectedText = true;
            }

            Assert.True(rejectedInt);
            Assert.True(rejectedText);
            var copy = row.Copy(0);
            Assert.Equal("00100", copy.GetString());
        });
    }

    [Fact]
    public void Filter_stop_cancel_and_callback_exception()
    {
        var path = Write("flow", "Id,N\na,99\nb,\nc,100\n");
        var ids = new List<string>();
        Csv.Scan(path, ["Id"], CsvFilter.AtLeast("N", 100), batch =>
        {
            foreach (var row in batch)
                ids.Add(row.GetString(0));
        });
        Assert.Equal(["c"], ids);
        var bad = Write("bad-filter", "Id,N\na,1\nb,nope\n");
        var error = Assert.Throws<CsvException>(() => Csv.Scan(bad, ["Id"], CsvFilter.AtLeast("N", 0), _ => { }));
        Assert.Equal(CsvErrorCode.NonNumericFilter, error.Code);
        Assert.Equal(3u, error.Row);

        var counted = 0;
        Csv.Scan(path, ["Id"], new CsvScanSettings { MaxRows = 1, MaxBytes = 1024 * 1024 }, batch =>
        {
            counted += batch.RowCount;
            batch.Stop();
        });
        Assert.Equal(1, counted);

        using var canceled = new CancellationTokenSource();
        canceled.Cancel();
        Assert.Throws<OperationCanceledException>(() =>
            Csv.Scan(path, ["Id"], _ => { }, canceled.Token));

        var boom = Assert.Throws<InvalidOperationException>(() =>
            Csv.Scan(path, ["Id"], _ => throw new InvalidOperationException("boom")));
        Assert.Equal("boom", boom.Message);
    }

    [Fact]
    public void Malformed_quote_bad_utf8_and_missing_header()
    {
        var quote = Write("quote", "A\n\"unterminated\n");
        var malformed = Assert.Throws<CsvException>(() => Csv.Scan(quote, ["A"], _ => { }));
        Assert.Equal(CsvErrorCode.Malformed, malformed.Code);

        var utf8 = Path.Combine(Path.GetTempPath(), $"ferrum-csv-utf8-{Environment.ProcessId}.csv");
        File.WriteAllBytes(utf8, [(byte)'A', (byte)',', (byte)'B', (byte)'\n', 0xFF, (byte)',', (byte)'1', (byte)'\n']);
        var bad = Assert.Throws<CsvException>(() => Csv.Scan(utf8, ["A"], _ => { }));
        Assert.Equal(CsvErrorCode.BadUtf8, bad.Code);

        var missing = Write("missing", "A\n1\n");
        var header = Assert.Throws<CsvException>(() => Csv.Scan(missing, ["B"], _ => { }));
        Assert.Equal(CsvErrorCode.HeaderNotFound, header.Code);

        var dup = Write("dup", "A,A\n1,2\n");
        var ambiguous = Assert.Throws<CsvException>(() => Csv.Scan(dup, ["A"], _ => { }));
        Assert.Equal(CsvErrorCode.AmbiguousHeader, ambiguous.Code);
    }

    [Fact]
    public void Semicolon_options_and_ordinals_without_a_header()
    {
        var path = Write("semi", "A;B\nleft;3\n");
        var seen = "";
        Csv.Scan(path, ["B", "A"], CsvScanOptions.Default with { Delimiter = ';' }, CsvScanSettings.Default, batch =>
        {
            seen = batch[0].GetString(1);
            Assert.Equal(3, batch[0].GetInt64(0));
        });
        Assert.Equal("left", seen);

        var bare = Write("bare", "only,4\n");
        long value = 0;
        Csv.Scan(
            bare,
            ["1", "0"],
            filter: null,
            CsvScanOptions.Default with { HasHeader = false },
            CsvScanSettings.Default,
            batch => value = batch[0].GetInt64(0),
            CancellationToken.None);
        Assert.Equal(4, value);
    }

    [Fact]
    public void Custom_quote_cr_inside_quotes_and_leading_zero_float()
    {
        var quoted = Write("apos", "Name\n'it''s'\n");
        string? text = null;
        Csv.Scan(quoted, ["Name"], CsvScanOptions.Default with { Quote = '\'' }, CsvScanSettings.Default, batch =>
        {
            text = batch[0].GetString(0);
        });
        Assert.Equal("it's", text);

        var cr = Write("cr", "A\r\"x\ry\"\rz\r");
        var rows = new List<(int Line, string Value)>();
        Csv.Scan(cr, ["A"], batch =>
        {
            foreach (var row in batch)
                rows.Add((row.RowNumber, row.GetString(0)));
        });
        Assert.Equal([(2, "x\ry"), (4, "z")], rows);

        var number = Write("zero", "N\n00.5\n0.5\n");
        var kinds = new List<CsvCellKind>();
        Csv.Scan(number, ["N"], batch =>
        {
            foreach (var row in batch)
                kinds.Add(row.Kind(0));
        });
        Assert.Equal([CsvCellKind.Text, CsvCellKind.Float64], kinds);
    }

    [Fact]
    public void Repeated_short_text_is_the_same_instance()
    {
        var path = Write("intern", "R,N\nIE,1\nIE,2\n");
        string? first = null;
        string? second = null;
        Csv.Scan(path, ["R"], batch =>
        {
            first = batch[0].GetString(0);
            second = batch[1].GetString(0);
        });
        Assert.Equal("IE", first);
        Assert.Same(first, second);
    }

    [Fact]
    public void Checksum_matches_sep_and_sylvan_on_a_generated_file()
    {
        var rows = 2_000;
        var path = Path.Combine(Path.GetTempPath(), $"ferrum-csv-parity-{rows}.csv");
        PolicyCsv.Write(path, rows);
        var expected = PolicyExpectations.Compute(rows, PolicyExpectations.FilterThreshold);
        var flags = new[] { false, false, true };
        ulong? checksum = null;
        long? accepted = null;
        void Observe(long count, ulong hash, string name)
        {
            Assert.Equal(expected.Rows, count);
            checksum ??= hash;
            accepted ??= count;
            Assert.Equal(checksum, hash);
            Assert.Equal(accepted, count);
            _ = name;
        }

        Observe(ScanFerrum(path, filtered: true), ChecksumFerrum(path), "Ferrum");
        foreach (var reader in CsvReaders.Release)
        {
            var hash = ScanChecksum.Offset;
            long count = 0;
            reader.Scan(path, ["PolicyId", "Region", "PremiumCents"], flags, "PremiumCents", PolicyExpectations.FilterThreshold, (_, fields) =>
            {
                hash = ScanChecksum.MixRow(hash, fields[0].Text!, fields[1].Text!, fields[2].Integer);
                count++;
            });
            Observe(count, hash, reader.Name);
        }
    }

    private static long ScanFerrum(string path, bool filtered)
    {
        long count = 0;
        if (filtered)
        {
            Csv.Scan(path, ["PolicyId", "Region", "PremiumCents"], CsvFilter.AtLeast("PremiumCents", PolicyExpectations.FilterThreshold), batch =>
            {
                foreach (var row in batch)
                    count++;
            });
        }

        return count;
    }

    private static ulong ChecksumFerrum(string path)
    {
        var hash = ScanChecksum.Offset;
        Csv.Scan(path, ["PolicyId", "Region", "PremiumCents"], CsvFilter.AtLeast("PremiumCents", PolicyExpectations.FilterThreshold), batch =>
        {
            foreach (var row in batch)
                hash = ScanChecksum.MixRow(hash, row.GetString(0), row.GetString(1), row.GetInt64(2));
        });
        return hash;
    }

    [Fact]
    public void Generated_100k_totals_match_the_published_constants()
    {
        var filtered = PolicyExpectations.Compute(100_000, PolicyExpectations.FilterThreshold);
        var all = PolicyExpectations.Compute(100_000, null);
        Assert.Equal(PolicyExpectations.FilteredRows, filtered.Rows);
        Assert.Equal(PolicyExpectations.FilteredSumCents, filtered.SumCents);
        Assert.Equal(PolicyExpectations.UnfilteredRows, all.Rows);
        Assert.Equal(PolicyExpectations.UnfilteredSumCents, all.SumCents);
    }

    private static string Write(string name, string text)
    {
        var path = Path.Combine(Path.GetTempPath(), $"ferrum-csv-{name}-{Environment.ProcessId}.csv");
        File.WriteAllText(path, text);
        return path;
    }
}
