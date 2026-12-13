using System.Text.RegularExpressions;
using MagicFF.Core.Model;

namespace MagicFF.Core.Introspection.Parsers;

/// <summary>Parser for <c>-version</c> output.</summary>
public static partial class VersionParser
{
    public static VersionInfo Parse(string text)
    {
        var lines = ParserText.SplitLines(text)
            .Where(l => !string.IsNullOrWhiteSpace(l) && !ParserText.IsTrailer(l))
            .ToArray();
        if (lines.Length == 0)
        {
            return new VersionInfo();
        }

        var first = lines[0].Trim();
        var header = FirstLineRegex().Match(first);
        var libraries = new Dictionary<string, string>(StringComparer.Ordinal);
        var builtWith = string.Empty;
        var configuration = string.Empty;

        foreach (var line in lines.Skip(1))
        {
            var trimmed = line.Trim();
            if (trimmed.StartsWith("built with ", StringComparison.Ordinal))
            {
                builtWith = trimmed["built with ".Length..];
            }
            else if (trimmed.StartsWith("configuration:", StringComparison.Ordinal))
            {
                configuration = trimmed["configuration:".Length..].Trim();
            }
            else if (LibraryRegex().Match(trimmed) is { Success: true } lib)
            {
                libraries[lib.Groups["lib"].Value] = lib.Groups["version"].Value;
            }
        }

        return new VersionInfo
        {
            Program = header.Success ? header.Groups["program"].Value : string.Empty,
            Version = header.Success ? header.Groups["version"].Value : string.Empty,
            FirstLine = first,
            BuiltWith = builtWith,
            Configuration = configuration,
            Libraries = libraries,
        };
    }

    [GeneratedRegex(@"^(?<program>\S+) version (?<version>\S+)")]
    private static partial Regex FirstLineRegex();

    [GeneratedRegex(@"^(?<lib>lib[a-z0-9_]+)\s+(?<version>\d.*?)\s*$")]
    private static partial Regex LibraryRegex();
}

/// <summary>Parser for <c>-buildconf</c>: one trimmed line per configure argument line.</summary>
public static class BuildconfParser
{
    public static IReadOnlyList<string> Parse(string text) =>
        ParserText.SplitLines(text)
            .Select(l => l.Trim())
            .Where(l => l.Length > 0 && l != "configuration:" && !ParserText.IsTrailer(l))
            .ToArray();
}
