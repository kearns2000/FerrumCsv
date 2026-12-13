using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.Json;
using Ferrum.Csv.Comparisons;

if (args.Contains("--child"))
    return Child(args);
if (args.Contains("--bdn"))
    return RunBenchmarkDotNet();
if (args.Contains("--release"))
    return Release(args);
return Smoke(args);

static int Smoke(string[] args)
{
    var rows = ReadInt(args, "--rows", 1_000);
    var path = Path.Combine(Path.GetTempPath(), $"ferrum-smoke-{rows}.csv");
    Console.WriteLine($"Writing {rows} rows to {path}");
    PolicyCsv.Write(path, rows);
    var filtered = PolicyExpectations.Compute(rows, PolicyExpectations.FilterThreshold);
    var unfiltered = PolicyExpectations.Compute(rows, null);
    foreach (var filteredMode in new[] { false, true })
    {
        var totals = filteredMode ? filtered : unfiltered;
        ulong? expected = null;
        foreach (var reader in ReaderNames(includeSlow: true))
        {
            var sample = Scan(path, reader, filteredMode, 1024);
            if (sample.Accepted != totals.Rows)
                throw new InvalidOperationException($"{reader} {(filteredMode ? "filtered" : "unfiltered")} rows {sample.Accepted} != {totals.Rows}");
            expected ??= sample.Checksum;
            if (sample.Checksum != expected)
                throw new InvalidOperationException($"{reader} checksum {sample.Checksum} != {expected}");
            Console.WriteLine($"{reader} {(filteredMode ? "filtered" : "unfiltered")}: rows {sample.Accepted}, checksum {sample.Checksum}, us {sample.ElapsedUs}");
        }
    }

    Console.WriteLine("baseline smoke ok");
    return 0;
}

static int Release(string[] args)
{
    var rows = ReadInt(args, "--rows", 100_000);
    var launches = ReadInt(args, "--launches", 3);
    var directory = Path.Combine(RepoRoot(), "artifacts", "benchmarks");
    Directory.CreateDirectory(directory);
    var path = Path.Combine(directory, $"policies-{rows}.csv");
    Console.WriteLine($"Writing {rows} rows to {path}");
    PolicyCsv.Write(path, rows);
    var readers = ReaderNames(includeSlow: args.Contains("--scout")).ToArray();
    var cases = new List<(string Reader, bool Filtered, int Batch)>();
    foreach (var filtered in new[] { false, true })
    {
        foreach (var reader in readers)
            cases.Add((reader, filtered, 1024));
        cases.Add(("Ferrum", filtered, 128));
        cases.Add(("Ferrum", filtered, 4096));
    }

    var all = new List<ChildResult>();
    for (var launch = 1; launch <= launches; launch++)
    {
        Console.WriteLine($"Launch {launch}/{launches}");
        foreach (var item in cases)
        {
            if (item.Batch != 1024 && launch > 1)
                continue;
            var result = RunChild(path, item.Reader, item.Filtered, item.Batch);
            all.Add(result with { Launch = launch });
            Console.WriteLine($"  {item.Reader} {(item.Filtered ? "filtered" : "unfiltered")} batch {item.Batch}: warm {result.WarmUs} us, cold {result.ColdUs} us, peak {result.PeakBytes}, checksum {result.Checksum}");
        }
    }

    foreach (var group in all.Where(result => result.Batch == 1024).GroupBy(result => result.Filtered))
    {
        var checksums = group.Select(result => result.Checksum).Distinct().ToArray();
        if (checksums.Length != 1)
            throw new InvalidOperationException($"Checksums differ for filtered={group.Key}: {string.Join(", ", checksums)}");
        var counts = group.Select(result => result.Accepted).Distinct().ToArray();
        if (counts.Length != 1)
            throw new InvalidOperationException($"Accepted rows differ for filtered={group.Key}: {string.Join(", ", counts)}");
    }

    var stamp = DateTimeOffset.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
    var jsonlPath = Path.Combine(directory, $"policies-{rows}-{stamp}.jsonl");
    var lines = all.Select(result => JsonSerializer.Serialize(result));
    File.WriteAllLines(jsonlPath, lines);
    var document = new ResultDocument(DateTimeOffset.Now, rows, launches, Versions(), readers, all);
    var markdown = Render(document, jsonlPath);
    var perRun = Path.Combine(RepoRoot(), "docs", $"benchmarks-{rows}.md");
    Directory.CreateDirectory(Path.GetDirectoryName(perRun)!);
    File.WriteAllText(perRun, markdown);
    Console.WriteLine(markdown);
    Console.WriteLine($"Raw results: {jsonlPath}");
    return 0;
}

static int Child(string[] args)
{
    var path = Required(args, "--path");
    var reader = Required(args, "--reader");
    var filtered = Required(args, "--filter") == "true";
    var batch = ReadInt(args, "--batch", 1024);
    var cold = Scan(path, reader, filtered, batch);
    var before = GC.GetTotalAllocatedBytes(precise: true);
    var warm = Scan(path, reader, filtered, batch);
    var allocated = GC.GetTotalAllocatedBytes(precise: true) - before;
    var peak = ResidentPeakBytes();
    var result = new ChildResult(reader, filtered, batch, cold.ElapsedUs, warm.ElapsedUs, warm.FirstUs, warm.Accepted, warm.Checksum, allocated, peak);
    Console.WriteLine(JsonSerializer.Serialize(result));
    return 0;
}

static int RunBenchmarkDotNet()
{
    var summary = BenchmarkDotNet.Running.BenchmarkRunner.Run<Ferrum.Csv.Benchmarks.ScanBenchmarks>();
    return summary.Reports.Any(report => !report.Success) ? 1 : 0;
}

static ChildResult RunChild(string path, string reader, bool filtered, int batch)
{
    var start = new ProcessStartInfo(Environment.ProcessPath!)
    {
        RedirectStandardOutput = true,
        RedirectStandardError = true,
        UseShellExecute = false,
    };
    start.ArgumentList.Add("--child");
    start.ArgumentList.Add("--path");
    start.ArgumentList.Add(path);
    start.ArgumentList.Add("--reader");
    start.ArgumentList.Add(reader);
    start.ArgumentList.Add("--filter");
    start.ArgumentList.Add(filtered ? "true" : "false");
    start.ArgumentList.Add("--batch");
    start.ArgumentList.Add(batch.ToString(CultureInfo.InvariantCulture));
    using var process = Process.Start(start) ?? throw new InvalidOperationException("Could not start a measurement process.");
    var output = process.StandardOutput.ReadToEnd();
    var error = process.StandardError.ReadToEnd();
    process.WaitForExit();
    if (process.ExitCode != 0)
        throw new InvalidOperationException($"Measurement process failed ({process.ExitCode}): {error}\n{output}");
    var line = output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Last();
    return JsonSerializer.Deserialize<ChildResult>(line) ?? throw new InvalidOperationException("Child result was empty.");
}

static Pass Scan(string path, string reader, bool filtered, int batch)
{
    var sw = Stopwatch.StartNew();
    long firstTicks = -1;
    long accepted = 0;
    var hash = ScanChecksum.Offset;
    void Consume(string policy, string region, long premium)
    {
        if (accepted == 0)
            firstTicks = sw.ElapsedTicks;
        hash = ScanChecksum.MixRow(hash, policy, region, premium);
        accepted++;
    }

    if (reader == "Ferrum")
    {
        var settings = new Ferrum.Csv.CsvScanSettings { MaxRows = batch, MaxBytes = 1024 * 1024 };
        if (filtered)
        {
            Ferrum.Csv.Csv.Scan(path, ["PolicyId", "Region", "PremiumCents"], Ferrum.Csv.CsvFilter.AtLeast("PremiumCents", PolicyExpectations.FilterThreshold), settings, batchView =>
            {
                foreach (var row in batchView)
                    Consume(row.GetString(0), row.GetString(1), row.GetInt64(2));
            });
        }
        else
        {
            Ferrum.Csv.Csv.Scan(path, ["PolicyId", "Region", "PremiumCents"], settings, batchView =>
            {
                foreach (var row in batchView)
                    Consume(row.GetString(0), row.GetString(1), row.GetInt64(2));
            });
        }
    }
    else
    {
        var adapter = FindReader(reader);
        adapter.Scan(
            path,
            ["PolicyId", "Region", "PremiumCents"],
            [false, false, true],
            filtered ? "PremiumCents" : null,
            filtered ? PolicyExpectations.FilterThreshold : null,
            (_, fields) => Consume(fields[0].Text!, fields[1].Text!, fields[2].Integer));
    }

    sw.Stop();
    var elapsedUs = sw.ElapsedTicks * 1_000_000 / Stopwatch.Frequency;
    var firstUs = firstTicks < 0 ? elapsedUs : firstTicks * 1_000_000 / Stopwatch.Frequency;
    return new Pass(elapsedUs, firstUs, accepted, hash);
}

static ICsvReader FindReader(string name)
{
    foreach (var reader in CsvReaders.Release)
    {
        if (reader.Name == name)
            return reader;
    }

    var four = CsvReaders.FourLambdaOrNull();
    if (four is not null && four.Name == name)
        return four;
    throw new InvalidOperationException($"Unknown reader {name}.");
}

static IEnumerable<string> ReaderNames(bool includeSlow)
{
    yield return "Ferrum";
    foreach (var reader in CsvReaders.Release)
    {
        if (!includeSlow && reader.Name is "CsvHelper" or "NReco.Csv")
            continue;
        yield return reader.Name;
    }

    if (includeSlow && CsvReaders.FourLambdaOrNull() is { } four)
        yield return four.Name;
}

static string Render(ResultDocument document, string jsonlPath)
{
    var primary = document.Results.Where(result => result.Batch == 1024).ToArray();
    var lines = new List<string>
    {
        "# Ferrum.Csv measurements",
        "",
        "Times cover file open through consumption of the policy id, region, and premium, including disposal. Checksums were compared across readers and are not part of the timed section. Fixture generation is excluded. Each launch is a fresh process. Cold is the first scan in that process. Warm is the second. Peak resident memory is `getrusage` `ru_maxrss` (bytes on macOS). Batch limits are 1,024 accepted rows or 1 MiB, except the Ferrum batch-size rows.",
        "",
        $"Raw samples: `{jsonlPath}`.",
        "",
        "## Environment",
        "",
        $"- Recorded: {document.Recorded:yyyy-MM-dd HH:mm:ss zzz}",
        $"- Fixture: policies-{document.Rows}.csv ({document.Rows:N0} data rows, 40 columns)",
        $"- Launches: {document.Launches}",
        $"- OS: {document.Versions.Os}",
        $"- CPU: {document.Versions.Cpu}",
        $"- Runtime: {document.Versions.Runtime}",
        $"- Rust: {document.Versions.Rust}",
        "- Sep 0.19.0 (`Sep` parses quotes; `Sep.Unquoted` sets `DisableQuotesParsing`, which is correct for this unquoted fixture)",
        "- Sylvan.Data.Csv 1.4.4, CsvHelper 33.1.0, NReco.Csv 1.0.3",
        "- FourLambda.Csv 1.1.0 is included only when AVX2 is available. Its UTF-8 reader documents AVX2 and is not part of the osx-arm64 set.",
        "- CsvHelper 33.1.0 and NReco.Csv 1.0.3 were scouted on the 100,000-row file (one launch, 2026-12-13). Unfiltered warm times were about 423 ms and 362 ms, against about 61 ms for Sep with quote parsing disabled. They are correct and are not in the release set because they are not close to the leader. Pass `--scout` to time them again.",
        "",
        "## Primary comparison (batch 1024)",
        "",
        "| Workload | Reader | Cold median us | Warm median us | Warm min..max us | Accepted | Allocated median | Peak RSS median | Input rows/s |",
        "| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |",
    };

    foreach (var filtered in new[] { false, true })
    {
        foreach (var reader in document.Readers)
        {
            var samples = primary.Where(result => result.Reader == reader && result.Filtered == filtered).OrderBy(result => result.WarmUs).ToArray();
            if (samples.Length == 0)
                continue;
            var warm = Median(samples.Select(sample => sample.WarmUs));
            var cold = Median(samples.Select(sample => sample.ColdUs));
            var allocated = Median(samples.Select(sample => sample.Allocated));
            var peak = Median(samples.Select(sample => sample.PeakBytes));
            var rowsPerSecond = warm == 0 ? 0 : document.Rows * 1_000_000d / warm;
            lines.Add($"| {(filtered ? "Filtered" : "Unfiltered")} | {reader} | {cold} | {warm} | {samples[0].WarmUs}..{samples[^1].WarmUs} | {samples[0].Accepted} | {allocated} | {peak} | {rowsPerSecond:N0} |");
        }
    }

    lines.Add("");
    lines.Add("## Every-sample bar");
    lines.Add("");
    lines.Add("A workload passes when every Ferrum warm sample is strictly faster than every correct competitor warm sample at batch 1024.");
    lines.Add("");
    foreach (var filtered in new[] { false, true })
        lines.Add(Verdict(document, filtered));
    lines.Add("");
    return string.Join('\n', lines) + "\n";
}

static string Verdict(ResultDocument document, bool filtered)
{
    var samples = document.Results.Where(result => result.Batch == 1024 && result.Filtered == filtered).ToArray();
    var ferrum = samples.Where(result => result.Reader == "Ferrum").Select(result => result.WarmUs).ToArray();
    var workload = filtered ? "Filtered" : "Unfiltered";
    if (ferrum.Length == 0)
        return $"{workload}: no Ferrum samples.";
    var slowestFerrum = ferrum.Max();
    var notes = new List<string>();
    var passed = true;
    foreach (var reader in document.Readers.Where(name => name != "Ferrum"))
    {
        var warm = samples.Where(result => result.Reader == reader).Select(result => result.WarmUs).ToArray();
        if (warm.Length == 0)
            continue;
        var fastest = warm.Min();
        var beat = slowestFerrum < fastest;
        passed &= beat;
        notes.Add($"{reader} fastest warm {fastest} us ({(beat ? "beat" : "not beat")})");
    }

    return $"{workload}: Ferrum warm {ferrum.Min()}..{slowestFerrum} us. {(passed ? "Every Ferrum warm sample beat every competitor warm sample." : "The every-sample bar was not met.")} {string.Join("; ", notes)}.";
}

static long Median(IEnumerable<long> values)
{
    var sorted = values.OrderBy(value => value).ToArray();
    if (sorted.Length == 0)
        return 0;
    return sorted[sorted.Length / 2];
}

static VersionInfo Versions()
{
    string rust;
    try
    {
        var start = Process.Start(new ProcessStartInfo("rustc", "--version") { RedirectStandardOutput = true, UseShellExecute = false });
        rust = start?.StandardOutput.ReadToEnd().Trim() ?? "unavailable";
        start?.WaitForExit();
    }
    catch (Exception error)
    {
        rust = error.Message;
    }

    return new VersionInfo(
        $"{Environment.OSVersion} {RuntimeInformation.OSArchitecture}",
        Cpu(),
        Environment.Version.ToString(),
        rust);
}

static string Cpu()
{
    if (!OperatingSystem.IsMacOS())
        return RuntimeInformation.OSArchitecture.ToString();
    try
    {
        var start = Process.Start(new ProcessStartInfo("sysctl", "-n machdep.cpu.brand_string")
        {
            RedirectStandardOutput = true,
            UseShellExecute = false,
        });
        var text = start?.StandardOutput.ReadToEnd().Trim() ?? "";
        start?.WaitForExit();
        return string.IsNullOrWhiteSpace(text) ? RuntimeInformation.OSArchitecture.ToString() : text;
    }
    catch (Exception error)
    {
        return error.Message;
    }
}

static string RepoRoot()
{
    var current = AppContext.BaseDirectory;
    while (!string.IsNullOrEmpty(current))
    {
        if (File.Exists(Path.Combine(current, "Ferrum.Csv.slnx")))
            return current;
        current = Path.GetDirectoryName(current);
    }

    throw new InvalidOperationException("Could not find the repository root.");
}

static int ReadInt(string[] args, string name, int fallback)
{
    var index = Array.IndexOf(args, name);
    return index >= 0 && index + 1 < args.Length ? int.Parse(args[index + 1], CultureInfo.InvariantCulture) : fallback;
}

static long ResidentPeakBytes() => ResidentMemory.PeakBytes();

static string Required(string[] args, string name)
{
    var index = Array.IndexOf(args, name);
    if (index < 0 || index + 1 >= args.Length)
        throw new ArgumentException($"Missing {name}.");
    return args[index + 1];
}

internal readonly record struct Pass(long ElapsedUs, long FirstUs, long Accepted, ulong Checksum);

internal sealed record ChildResult(
    string Reader,
    bool Filtered,
    int Batch,
    long ColdUs,
    long WarmUs,
    long FirstUs,
    long Accepted,
    ulong Checksum,
    long Allocated,
    long PeakBytes,
    int Launch = 0);

internal sealed record ResultDocument(
    DateTimeOffset Recorded,
    int Rows,
    int Launches,
    VersionInfo Versions,
    string[] Readers,
    List<ChildResult> Results);

internal sealed record VersionInfo(string Os, string Cpu, string Runtime, string Rust);

internal static partial class ResidentMemory
{
    internal static long PeakBytes()
    {
        if (OperatingSystem.IsMacOS() || OperatingSystem.IsLinux())
        {
            Span<byte> buffer = stackalloc byte[256];
            var rc = Read(buffer);
            if (rc > 0)
                return OperatingSystem.IsLinux() ? rc * 1024 : rc;
        }

        var process = Process.GetCurrentProcess();
        process.Refresh();
        return Math.Max(process.PeakWorkingSet64, process.WorkingSet64);
    }

    private static unsafe long Read(Span<byte> buffer)
    {
        fixed (byte* pointer = buffer)
        {
            if (getrusage(0, pointer) != 0)
                return 0;
            return Unsafe.ReadUnaligned<nint>(pointer + 32);
        }
    }

    [LibraryImport("libc")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    private static unsafe partial int getrusage(int who, byte* usage);
}
