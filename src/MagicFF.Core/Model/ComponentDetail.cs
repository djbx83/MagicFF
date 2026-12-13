namespace MagicFF.Core.Model;

/// <summary>Parsed result of <c>ffmpeg -h &lt;topic&gt;=&lt;name&gt;</c>.</summary>
public sealed record ComponentDetail
{
    public required ComponentKind Kind { get; init; }

    public required string Name { get; init; }

    /// <summary>First header line, e.g. "Encoder libx264 [libx264 H.264 / AVC ...]:" (null when absent).</summary>
    public string? Title { get; init; }

    /// <summary>The bracketed long name of the title, when present.</summary>
    public string? LongName { get; init; }

    /// <summary>Free-text header lines that are not capabilities (e.g. a filter description).</summary>
    public string Description { get; init; } = string.Empty;

    public Capabilities Capabilities { get; init; } = new();

    public IReadOnlyList<Option> Options { get; init; } = [];

    /// <summary>Unindented free text found after the options (e.g. timeline support notice).</summary>
    public IReadOnlyList<string> Notes { get; init; } = [];

    /// <summary>Lines the parser did not recognise.</summary>
    public IReadOnlyList<string> ParseLog { get; init; } = [];
}
