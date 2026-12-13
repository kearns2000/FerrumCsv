using BenchmarkDotNet.Attributes;
using Ferrum.Csv.Comparisons;

namespace Ferrum.Csv.Benchmarks;

[MemoryDiagnoser]
public class ScanBenchmarks
{
    private string _path = "";

    [GlobalSetup]
    public void Setup()
    {
        _path = Path.Combine(Path.GetTempPath(), "ferrum-csv-bdn.csv");
        PolicyCsv.Write(_path, 20_000);
    }

    [Benchmark(Baseline = true)]
    public long FerrumScan() => ConsumeFerrum(filtered: false);

    [Benchmark]
    public long Sep() => Consume("Sep", filtered: false);

    private long ConsumeFerrum(bool filtered)
    {
        long count = 0;
        global::Ferrum.Csv.Csv.Scan(_path, ["PolicyId", "Region", "PremiumCents"], batch =>
        {
            foreach (var row in batch)
            {
                _ = row.GetString(0);
                _ = row.GetString(1);
                _ = row.GetInt64(2);
                count++;
            }
        });
        return filtered ? count : count;
    }

    private static long Consume(string name, bool filtered)
    {
        var reader = CsvReaders.Release.Single(item => item.Name == name);
        long count = 0;
        reader.Scan(
            Path.Combine(Path.GetTempPath(), "ferrum-csv-bdn.csv"),
            ["PolicyId", "Region", "PremiumCents"],
            [false, false, true],
            filtered ? "PremiumCents" : null,
            filtered ? PolicyExpectations.FilterThreshold : null,
            (_, _) => count++);
        return count;
    }
}
