using System.Text;

namespace Ferrum.Csv.Comparisons;

public static class PolicyCsv
{
    public static void Write(string path, int rows)
    {
        using var stream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.Read, 1 << 20);
        using var writer = new StreamWriter(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false), 1 << 20);
        var headers = PolicyExpectations.Headers();
        for (var index = 0; index < headers.Length; index++)
        {
            if (index > 0)
                writer.Write(',');
            writer.Write(headers[index]);
        }

        writer.Write('\n');
        var line = new StringBuilder(512);
        for (var n = 1; n <= rows; n++)
        {
            line.Clear();
            for (var column = 1; column <= PolicyExpectations.StandardColumns; column++)
            {
                if (column > 1)
                    line.Append(',');
                AppendCell(line, n, column);
            }

            writer.Write(line);
            writer.Write('\n');
        }
    }

    private static void AppendCell(StringBuilder line, int n, int column)
    {
        if (column == PolicyExpectations.PolicyColumn)
            line.Append("P").Append(n.ToString("D6"));
        else if (column == PolicyExpectations.RegionColumn)
            line.Append(PolicyExpectations.Region(n));
        else if (column == PolicyExpectations.PremiumColumn)
            line.Append(PolicyExpectations.PremiumCents(n));
        else if (column % 2 == 0)
            line.Append(PolicyExpectations.EvenNumber(n, column));
        else
            line.Append(PolicyExpectations.GroupText(n, column));
    }
}
