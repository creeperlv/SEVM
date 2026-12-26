// Writes src/tools/SevmCore/Text/UnicodeData.cs from the tables of the .NET that runs it:
//   dotnet run scripts/unicode-table.cs > src/tools/SevmCore/Text/UnicodeData.cs
#:property TargetFramework=net10.0
using System.Globalization;
using System.Text;

const int Last = 0x10FFFF, Base = 45;
static char Digit(int v) => (char)(v + 35 < 92 ? v + 35 : v + 36); // no quote and no backslash
static void Number(StringBuilder b, int v)
{
    for (; v >= Base; v /= Base)
        b.Append(Digit(v % Base + Base));
    b.Append(Digit(v));
}

var categories = new StringBuilder();
int ranges = 0;
for (int i = 0, start = 0; i <= Last + 1; i++)
{
    if (i <= Last && CharUnicodeInfo.GetUnicodeCategory(i) == CharUnicodeInfo.GetUnicodeCategory(start))
        continue;
    categories.Append(Digit((int)CharUnicodeInfo.GetUnicodeCategory(start)));
    Number(categories, i - start);
    ranges++;
    start = i;
}

// Runs of characters with the same distance to the other case: start after the last run, step, count, distance.
var cases = new StringBuilder();
int runs = 0, end = 0;
foreach (bool upper in new[] { false, true })
{
    end = 0;
    int Map(int c) => c is >= 0xD800 and < 0xE000 ? c : upper ? Rune.ToUpperInvariant(new Rune(c)).Value : Rune.ToLowerInvariant(new Rune(c)).Value;
    for (int c = 0; c <= Last; c++)
    {
        int d = Map(c) - c;
        if (d == 0)
            continue;
        int step = c + 1 <= Last && Map(c + 1) - (c + 1) == d ? 1 : 2, count = 1;
        while (c + step * count <= Last && Map(c + step * count) - (c + step * count) == d && (step == 1 || Map(c + step * count - 1) == c + step * count - 1))
            count++;
        Number(cases, c - end);
        Number(cases, step - 1);
        Number(cases, count);
        Number(cases, d < 0 ? -d * 2 + 1 : d * 2);
        c += step * (count - 1);
        end = c;
        runs++;
    }
    Number(cases, Last * 2); // the end of this direction
}

static string Lines(string s)
{
    var b = new StringBuilder();
    for (int i = 0; i < s.Length; i += 150)
        b.Append(i == 0 ? "" : " +\n").Append("            \"").Append(s.AsSpan(i, Math.Min(150, s.Length - i))).Append('"');
    return b.ToString();
}

Console.Out.NewLine = "\n";
Console.Write($$"""
    namespace System.Globalization
    {
        /// <summary>Made by scripts/unicode-table.cs from the tables of .NET {{Environment.Version.Major}}. Do not edit.</summary>
        internal static class UnicodeData
        {
            internal const int Ranges = {{ranges}}, Runs = {{runs}};

            /* For each range of characters: the category, and the length. */
            internal const string Categories =
    {{Lines(categories.ToString())}};

            /* To lower case, then to upper case. For each run: the distance from the last one, the step - 1, the number, and the change. */
            internal const string Cases =
    {{Lines(cases.ToString())}};
        }
    }

    """);
