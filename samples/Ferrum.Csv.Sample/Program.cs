using Ferrum.Csv;

if (args.Length != 1)
{
    Console.Error.WriteLine("usage: Ferrum.Csv.Sample <policies.csv>");
    return 2;
}

long count = 0;
long totalCents = 0;

Csv.Scan(
    path: args[0],
    columns: ["PolicyId", "Region", "PremiumCents"],
    filter: CsvFilter.AtLeast("PremiumCents", 100_000),
    onBatch: batch =>
    {
        foreach (var row in batch)
        {
            count++;
            totalCents += row.GetInt64(2);
        }
    });

Console.WriteLine($"{count} policies, {totalCents} cents");
return 0;
