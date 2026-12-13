using System.Text.RegularExpressions;
using MagicFF.Core.Model;

namespace MagicFF.Core.Introspection.Parsers;

/// <summary>
/// Parser for <c>ffmpeg -h &lt;topic&gt;=&lt;name&gt;</c>. Tolerant: unrecognized lines go to
/// <see cref="ComponentDetail.ParseLog"/> and never throw.
/// </summary>
public static partial class AvOptionParser
{
    // A flag block: letters and dots, any length >= 4, with at least two consecutive dots.
    private const string FlagsPattern = @"(?<flags>(?=[A-Za-z.]*\.\.)[A-Za-z.]{4,})";

    public static ComponentDetail Parse(string text, ComponentKind kind, string name)
    {
        var source = $"-h {kind.HelpTopic() ?? kind.ToString()}={name}";
        var lines = ParserText.SplitLines(text);
        var log = new List<string>();
        var description = new List<string>();
        var notes = new List<string>();
        var capabilityKeys = new List<string>();
        var capabilities = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        var options = new List<OptionBuilder>();

        string? title = null;
        string? longName = null;
        string? section = null;
        OptionBuilder? current = null;
        string? openKey = null;
        var openKeyIndent = -1;

        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i];
            if (string.IsNullOrWhiteSpace(line))
            {
                openKey = null;
                continue;
            }

            if (ParserText.IsTrailer(line))
            {
                continue;
            }

            var indent = ParserText.Indent(line);
            if (indent == 0 && SectionRegex().Match(line) is { Success: true } sectionMatch)
            {
                section = sectionMatch.Groups["section"].Value.Trim();
                current = null;
                openKey = null;
                continue;
            }

            if (section is null)
            {
                if (indent == 0)
                {
                    if (title is null)
                    {
                        title = line.Trim();
                        var titleMatch = TitleRegex().Match(title);
                        if (titleMatch.Success && titleMatch.Groups["long"].Success)
                        {
                            longName = titleMatch.Groups["long"].Value;
                        }
                    }
                    else
                    {
                        // Free text such as the timeline-support notice of a filter without options.
                        notes.Add(line.Trim());
                    }

                    continue;
                }

                if (openKey is not null && indent > openKeyIndent)
                {
                    capabilities[openKey].Add(line.Trim());
                    continue;
                }

                if (CapabilityRegex().Match(line) is { Success: true } cap)
                {
                    var key = cap.Groups["key"].Value.Trim();
                    var value = cap.Groups["value"].Value;
                    if (!capabilities.TryGetValue(key, out var values))
                    {
                        values = [];
                        capabilities[key] = values;
                        capabilityKeys.Add(key);
                    }

                    values.AddRange(SplitValues(value));
                    openKey = value.Trim().Length == 0 ? key : null;
                    openKeyIndent = indent;
                    continue;
                }

                openKey = null;
                description.Add(line.Trim());
                continue;
            }

            if (indent == 0)
            {
                notes.Add(line.Trim());
                current = null;
                continue;
            }

            var optionMatch = OptionRegex().Match(line);
            if (optionMatch.Success && (optionMatch.Groups["dash"].Length > 0 || optionMatch.Groups["type"].Success))
            {
                current = OptionBuilder.From(section, optionMatch);
                options.Add(current);
                continue;
            }

            var constantMatch = ConstantRegex().Match(line);
            if (constantMatch.Success && current is not null)
            {
                current.Constants.Add(new OptionConstant
                {
                    Name = constantMatch.Groups["name"].Value,
                    Value = constantMatch.Groups["value"].Success ? constantMatch.Groups["value"].Value : null,
                    Flags = ParserText.FlagLetters(constantMatch.Groups["flags"].Value),
                    Description = constantMatch.Groups["desc"].Value.Trim(),
                });
                continue;
            }

            log.Add(ParserText.Unrecognized(source, i, line));
        }

        return new ComponentDetail
        {
            Kind = kind,
            Name = name,
            Title = title,
            LongName = longName,
            Description = string.Join(Environment.NewLine, description),
            Capabilities = new Capabilities
            {
                Entries = capabilityKeys.ToDictionary(
                    k => k, k => (IReadOnlyList<string>)capabilities[k].ToArray(), StringComparer.Ordinal),
            },
            Options = options.Select(o => o.Build()).ToArray(),
            Notes = notes,
            ParseLog = log,
        };
    }

    private static IEnumerable<string> SplitValues(string value)
    {
        var trimmed = value.Trim();
        if (trimmed.EndsWith('.'))
        {
            trimmed = trimmed[..^1];
        }

        return trimmed.Split([' ', '\t', ','], StringSplitOptions.RemoveEmptyEntries);
    }

    private sealed class OptionBuilder
    {
        private OptionBuilder(string section, string name, string? rawType, bool isArray, string flags, string description)
        {
            Section = section;
            Name = name;
            RawType = rawType;
            IsArray = isArray;
            FlagBlock = flags;
            RawDescription = description;
        }

        public string Section { get; }

        public string Name { get; }

        public string? RawType { get; }

        public bool IsArray { get; }

        public string FlagBlock { get; }

        public string RawDescription { get; }

        public List<OptionConstant> Constants { get; } = [];

        public static OptionBuilder From(string section, Match m)
        {
            string? rawType = null;
            var isArray = false;
            if (m.Groups["type"].Success)
            {
                var token = m.Groups["type"].Value.Trim();
                var element = TypeElementRegex().Match(token);
                rawType = element.Success ? element.Groups[1].Value : token;
                isArray = token.StartsWith('[');
            }

            return new OptionBuilder(
                section, m.Groups["name"].Value, rawType, isArray, m.Groups["flags"].Value, m.Groups["desc"].Value.Trim());
        }

        public Option Build()
        {
            var description = RawDescription;
            string? defaultValue = null;
            string? min = null;
            string? max = null;

            var def = DefaultRegex().Match(description);
            if (def.Success)
            {
                defaultValue = def.Groups["default"].Value;
                description = def.Groups["text"].Value;
            }

            var range = RangeRegex().Match(description);
            if (range.Success)
            {
                min = range.Groups["min"].Value;
                max = range.Groups["max"].Value;
                description = range.Groups["text"].Value;
            }

            return new Option
            {
                Section = Section,
                Name = Name,
                RawType = RawType,
                Type = OptionTypes.FromToken(RawType),
                IsArray = IsArray,
                Flags = ParserText.FlagLetters(FlagBlock),
                Description = description.Trim(),
                Min = min,
                Max = max,
                Default = defaultValue,
                Constants = Constants.ToArray(),
            };
        }
    }

    [GeneratedRegex(@"^(?<section>\S.*) AVOptions:\s*$")]
    private static partial Regex SectionRegex();

    [GeneratedRegex(@"^(?<kind>Encoder|Decoder|Muxer|Demuxer|Filter|Bit stream filter|Protocol)\s+(?<name>\S+)(?:\s+\[(?<long>.*)\])?:?\s*$")]
    private static partial Regex TitleRegex();

    [GeneratedRegex(@"^\s+(?<key>[A-Z][A-Za-z0-9 /_()-]{0,60}?):(?:\s+(?<value>.*?))?\s*$")]
    private static partial Regex CapabilityRegex();

    // Type token: "<int>", or an array such as "[<pix_fmt> ]" that may be glued to the flag block.
    [GeneratedRegex(@"^\s+(?<dash>-?)(?<name>\S+)\s+(?:(?<type>\[<[^>\s]+>\s*\]|\S*<[^>\s]+>\S*?)\s*)?" + FlagsPattern + @"(?:\s+(?<desc>.*?))?\s*$")]
    private static partial Regex OptionRegex();

    [GeneratedRegex(@"<([^>\s]+)>")]
    private static partial Regex TypeElementRegex();

    // Constant names may contain single spaces (e.g. "deep bass" in afireqsrc); the lazy match prefers
    // the shortest name so "none 0 E..V..." still reads name="none", value="0".
    [GeneratedRegex(@"^\s+(?<name>\S+(?: \S+)*?)\s+(?:(?<value>\S+)\s+)?" + FlagsPattern + @"(?:\s+(?<desc>.*?))?\s*$")]
    private static partial Regex ConstantRegex();

    [GeneratedRegex(@"^(?<text>.*?)\s*\(default (?<default>.*)\)$")]
    private static partial Regex DefaultRegex();

    [GeneratedRegex(@"^(?<text>.*?)\s*\(from (?<min>\S+) to (?<max>\S+)\)$")]
    private static partial Regex RangeRegex();
}
