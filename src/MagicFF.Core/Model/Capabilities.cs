namespace MagicFF.Core.Model;

/// <summary>
/// Header lines of a component help ("General capabilities: ...", "Supported pixel formats: ...",
/// "Inputs:" followed by nested lines). Keys are taken verbatim from ffmpeg output; none are assumed.
/// </summary>
public sealed record Capabilities
{
    public IReadOnlyDictionary<string, IReadOnlyList<string>> Entries { get; init; } =
        new Dictionary<string, IReadOnlyList<string>>();

    public IReadOnlyList<string> Get(string key) =>
        Entries.TryGetValue(key, out var values) ? values : [];
}
