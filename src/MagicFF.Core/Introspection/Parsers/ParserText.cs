using System.Text.RegularExpressions;

namespace MagicFF.Core.Introspection.Parsers;

/// <summary>Small text helpers shared by the parsers.</summary>
internal static partial class ParserText
{
    public static string[] SplitLines(string text) =>
        text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Split('\n');

    /// <summary>Lines some builds append to stderr/stdout and that carry no data.</summary>
    public static bool IsTrailer(string line) => TrailerRegex().IsMatch(line);

    public static int Indent(string line)
    {
        var i = 0;
        while (i < line.Length && (line[i] == ' ' || line[i] == '\t'))
        {
            i++;
        }

        return i;
    }

    public static string[] Tokens(string text) =>
        text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);

    public static string Unrecognized(string source, int lineIndex, string line) =>
        $"{source}: line {lineIndex + 1}: unrecognized: '{line.TrimEnd()}'";

    /// <summary>Distinct letters of an AVOption flag block such as "E..V.....T.", sorted.</summary>
    public static IReadOnlyList<char> FlagLetters(string block) =>
        block.Where(c => c != '.').Distinct().Order().ToArray();

    [GeneratedRegex(@"^\s*Exiting with exit code -?\d+\s*$")]
    private static partial Regex TrailerRegex();
}
