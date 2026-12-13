namespace MagicFF.Core.Model;

/// <summary>One entry of an ffmpeg listing (-encoders, -filters, -pix_fmts, ...).</summary>
public sealed record Component
{
    public required ComponentKind Kind { get; init; }

    /// <summary>Primary name (the first one when the listing shows "name,alias,...").</summary>
    public required string Name { get; init; }

    public IReadOnlyList<string> Aliases { get; init; } = [];

    public string Description { get; init; } = string.Empty;

    /// <summary>Meanings of the set flags, taken from the legend printed by ffmpeg (e.g. "Video").</summary>
    public IReadOnlyList<string> Flags { get; init; } = [];

    /// <summary>Filters only: the inputs/outputs field, e.g. "A->A", "AA->A", "|->V".</summary>
    public string? FilterIo { get; init; }

    /// <summary>Extra columns of tabular listings (e.g. BITS_PER_PIXEL for pixel formats).</summary>
    public IReadOnlyDictionary<string, string> Attributes { get; init; } = new Dictionary<string, string>();
}
