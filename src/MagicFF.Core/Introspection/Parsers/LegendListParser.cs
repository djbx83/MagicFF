using System.Text.RegularExpressions;
using MagicFF.Core.Model;

namespace MagicFF.Core.Introspection.Parsers;

/// <summary>A flag column described by a legend line such as " ..S... = Slice-level multithreading".</summary>
internal sealed record LegendColumn(int Position, char Letter, string Meaning);

/// <summary>
/// Parser for the listings that print a legend and a dashed separator:
/// -encoders, -decoders, -muxers, -demuxers, -filters.
/// Column positions are derived from the legend, never hard-coded: the flag field is located
/// on each row by trying the widths and start columns the legend allows.
/// </summary>
public static partial class LegendListParser
{
    public static IReadOnlyList<Component> Parse(string text, ComponentKind kind, ICollection<string> log)
    {
        var source = $"-{kind} list";
        var lines = ParserText.SplitLines(text);
        var columns = new List<LegendColumn>();
        var maskStart = -1;
        var maskLength = 0;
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
                    if (mask.Length == 1)
                    {
                        // Symbol legend (e.g. "A = Audio input/output" for the filters I/O field).
                        continue;
                    }

                    var set = Enumerable.Range(0, mask.Length).Where(p => mask[p] != '.').ToList();
                    if (set.Count != 1)
                    {
                        log.Add(ParserText.Unrecognized(source, i, line));
                        continue;
                    }

                    columns.Add(new LegendColumn(set[0], mask[set[0]], legend.Groups["meaning"].Value.Trim()));
                    var indent = legend.Groups["indent"].Value.Length;
                    maskStart = maskStart < 0 ? indent : Math.Min(maskStart, indent);
                    maskLength = Math.Max(maskLength, mask.Length);
                    continue;
                }

                if (line.TrimEnd().EndsWith(':'))
                {
                    continue; // Title such as "Encoders:" or "Formats:".
                }

                log.Add(ParserText.Unrecognized(source, i, line));
                continue;
            }

            var component = columns.Count == 0
                ? ParseRowWithoutLegend(line, kind)
                : ParseRow(line, kind, columns, maskStart, maskLength);
            if (component is null)
            {
                log.Add(ParserText.Unrecognized(source, i, line));
            }
            else
            {
                result.Add(component);
            }
        }

        if (!dataStarted)
        {
            log.Add($"{source}: no separator line found");
        }
        else if (columns.Count == 0)
        {
            log.Add($"{source}: no legend found; flags not decoded");
        }

        return result;
    }

    private static Component? ParseRow(
        string line, ComponentKind kind, List<LegendColumn> columns, int maskStart, int maskLength)
    {
        for (var start = maskStart; start >= 0; start--)
        {
            for (var width = maskLength; width >= 1; width--)
            {
                if (!IsFlagField(line, start, width, columns))
                {
                    continue;
                }

                var field = line.Substring(start, width);
                var flags = columns
                    .Where(c => c.Position < field.Length && field[c.Position] == c.Letter)
                    .Select(c => c.Meaning)
                    .ToArray();
                return BuildComponent(line[(start + width)..], kind, flags);
            }
        }

        return null;
    }

    private static bool IsFlagField(string line, int start, int width, List<LegendColumn> columns)
    {
        var end = start + width;
        if (end >= line.Length || line[end] != ' ' || line[end..].Trim().Length == 0)
        {
            return false;
        }

        for (var p = 0; p < start; p++)
        {
            if (line[p] != ' ')
            {
                return false;
            }
        }

        for (var p = 0; p < width; p++)
        {
            var c = line[start + p];
            if (c == '.' || c == ' ')
            {
                continue;
            }

            if (!columns.Any(col => col.Position == p && col.Letter == c))
            {
                return false;
            }
        }

        return true;
    }

    private static Component? ParseRowWithoutLegend(string line, ComponentKind kind) =>
        line.Trim().Length == 0 ? null : BuildComponent(line, kind, []);

    private static Component? BuildComponent(string rest, ComponentKind kind, IReadOnlyList<string> flags)
    {
        rest = rest.Trim();
        if (rest.Length == 0)
        {
            return null;
        }

        var nameEnd = rest.IndexOfAny([' ', '\t']);
        var nameField = nameEnd < 0 ? rest : rest[..nameEnd];
        var remainder = nameEnd < 0 ? string.Empty : rest[nameEnd..].TrimStart();

        string? io = null;
        var ioEnd = remainder.IndexOfAny([' ', '\t']);
        var firstToken = ioEnd < 0 ? remainder : remainder[..ioEnd];
        if (IoRegex().IsMatch(firstToken))
        {
            io = firstToken;
            remainder = ioEnd < 0 ? string.Empty : remainder[ioEnd..].TrimStart();
        }

        var names = nameField.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (names.Length == 0)
        {
            return null;
        }

        return new Component
        {
            Kind = kind,
            Name = names[0],
            Aliases = names.Skip(1).ToArray(),
            Description = remainder.Trim(),
            Flags = flags,
            FilterIo = io,
        };
    }

    [GeneratedRegex(@"^(?<indent>\s*)(?<mask>\S+) = (?<meaning>.+)$")]
    private static partial Regex LegendRegex();

    [GeneratedRegex(@"^\s*-{3,}\s*$")]
    private static partial Regex SeparatorRegex();

    [GeneratedRegex(@"^[A-Za-z|]*->[A-Za-z|]*$")]
    private static partial Regex IoRegex();
}
