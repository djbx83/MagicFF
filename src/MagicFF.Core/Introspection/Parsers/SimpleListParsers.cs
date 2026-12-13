using System.Text.RegularExpressions;
using MagicFF.Core.Model;

namespace MagicFF.Core.Introspection.Parsers;

/// <summary>Parser for "Title:" followed by one name per line (-bsfs, -hwaccels).</summary>
public static class NameListParser
{
    public static IReadOnlyList<Component> Parse(string text, ComponentKind kind, ICollection<string> log)
    {
        var source = $"-{kind} list";
        var lines = ParserText.SplitLines(text);
        var result = new List<Component>();
        var titleSeen = false;
        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i];
            if (string.IsNullOrWhiteSpace(line) || ParserText.IsTrailer(line))
            {
                continue;
            }

            if (!titleSeen && line.TrimEnd().EndsWith(':'))
            {
                titleSeen = true;
                continue;
            }

            var tokens = ParserText.Tokens(line);
            if (tokens.Length != 1)
            {
                log.Add(ParserText.Unrecognized(source, i, line));
                continue;
            }

            result.Add(new Component { Kind = kind, Name = tokens[0] });
        }

        return result;
    }
}

/// <summary>Parser for -protocols: "Input:" and "Output:" sections of names.</summary>
public static class ProtocolsParser
{
    public static IReadOnlyList<Component> Parse(string text, ICollection<string> log)
    {
        const string source = "-protocols";
        var lines = ParserText.SplitLines(text);
        var order = new List<string>();
        var directions = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        string? section = null;

        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i];
            if (string.IsNullOrWhiteSpace(line) || ParserText.IsTrailer(line))
            {
                continue;
            }

            var trimmed = line.Trim();
            if (ParserText.Indent(line) == 0 && trimmed.EndsWith(':'))
            {
                var title = trimmed[..^1];
                section = title is "Input" or "Output" ? title : null;
                continue;
            }

            if (section is null || ParserText.Tokens(trimmed).Length != 1)
            {
                log.Add(ParserText.Unrecognized(source, i, line));
                continue;
            }

            if (!directions.TryGetValue(trimmed, out var list))
            {
                list = [];
                directions[trimmed] = list;
                order.Add(trimmed);
            }

            if (!list.Contains(section))
            {
                list.Add(section);
            }
        }

        return order
            .Select(name => new Component { Kind = ComponentKind.Protocol, Name = name, Flags = directions[name] })
            .ToArray();
    }
}

/// <summary>Parser for -pix_fmts: legend, header row, dashed separator, whitespace-separated columns.</summary>
public static partial class PixelFormatsParser
{
    public static IReadOnlyList<Component> Parse(string text, ICollection<string> log)
    {
        const string source = "-pix_fmts";
        var lines = ParserText.SplitLines(text);
        var columns = new List<LegendColumn>();
        string[] header = [];
        var dataStarted = false;
        var result = new List<Component>();

        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i];
            if (string.IsNullOrWhiteSpace(line) || ParserText.IsTrailer(line))
            {
                continue;
            }

            if (!dataStarted)
            {
                if (SeparatorRegex().IsMatch(line))
                {
                    dataStarted = true;
                    continue;
                }

                var legend = LegendRegex().Match(line);
                if (legend.Success)
                {
                    var mask = legend.Groups["mask"].Value;
                    var set = Enumerable.Range(0, mask.Length).Where(p => mask[p] != '.').ToList();
                    if (set.Count == 1)
                    {
                        columns.Add(new LegendColumn(set[0], mask[set[0]], legend.Groups["meaning"].Value.Trim()));
                        continue;
                    }
                }

                if (line.TrimEnd().EndsWith(':'))
                {
                    continue;
                }

                var tokens = ParserText.Tokens(line);
                if (tokens.Length >= 2 && tokens.All(t => t.ToUpperInvariant() == t))
                {
                    header = tokens;
                    continue;
                }

                log.Add(ParserText.Unrecognized(source, i, line));
                continue;
            }

            var cells = ParserText.Tokens(line);
            if (cells.Length < 2)
            {
                log.Add(ParserText.Unrecognized(source, i, line));
                continue;
            }

            var flagsField = cells[0];
            var attributes = new Dictionary<string, string>(StringComparer.Ordinal);
            for (var c = 2; c < cells.Length; c++)
            {
                var key = c < header.Length ? header[c] : $"COLUMN_{c + 1}";
                attributes[key] = cells[c];
            }

            result.Add(new Component
            {
                Kind = ComponentKind.PixelFormat,
                Name = cells[1],
                Flags = columns
                    .Where(col => col.Position < flagsField.Length && flagsField[col.Position] == col.Letter)
                    .Select(col => col.Meaning)
                    .ToArray(),
                Attributes = attributes,
            });
        }

        return result;
    }

    [GeneratedRegex(@"^(?<mask>\S+) = (?<meaning>.+)$")]
    private static partial Regex LegendRegex();

    [GeneratedRegex(@"^\s*-{3,}\s*$")]
    private static partial Regex SeparatorRegex();
}

/// <summary>Parser for -sample_fmts: a header row ("name depth") and whitespace-separated rows.</summary>
public static class SampleFormatsParser
{
    public static IReadOnlyList<Component> Parse(string text, ICollection<string> log)
    {
        const string source = "-sample_fmts";
        var lines = ParserText.SplitLines(text);
        string[]? header = null;
        var result = new List<Component>();

        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i];
            if (string.IsNullOrWhiteSpace(line) || ParserText.IsTrailer(line))
            {
                continue;
            }

            var cells = ParserText.Tokens(line);
            if (header is null)
            {
                header = cells;
                continue;
            }

            if (cells.Length == 0)
            {
                log.Add(ParserText.Unrecognized(source, i, line));
                continue;
            }

            var attributes = new Dictionary<string, string>(StringComparer.Ordinal);
            for (var c = 1; c < cells.Length; c++)
            {
                attributes[c < header.Length ? header[c] : $"column{c + 1}"] = cells[c];
            }

            result.Add(new Component { Kind = ComponentKind.SampleFormat, Name = cells[0], Attributes = attributes });
        }

        return result;
    }
}
