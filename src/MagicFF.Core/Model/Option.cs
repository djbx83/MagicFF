namespace MagicFF.Core.Model;

/// <summary>An AVOption as printed by <c>ffmpeg -h &lt;topic&gt;=&lt;name&gt;</c>.</summary>
public sealed record Option
{
    /// <summary>The "&lt;section&gt;" of the "&lt;section&gt; AVOptions:" header the option belongs to.</summary>
    public required string Section { get; init; }

    public required string Name { get; init; }

    public OptionType Type { get; init; }

    /// <summary>The type token without brackets, as printed (null when absent); the element type for arrays.</summary>
    public string? RawType { get; init; }

    /// <summary>True for array options, printed as "[&lt;type&gt;]".</summary>
    public bool IsArray { get; init; }

    /// <summary>Set flag letters (distinct, sorted); positions in the printed block are not meaningful.</summary>
    public IReadOnlyList<char> Flags { get; init; } = [];

    public string Description { get; init; } = string.Empty;

    /// <summary>Raw lower bound from "(from X to Y)", e.g. "-1", "INT_MIN", "0.000000".</summary>
    public string? Min { get; init; }

    /// <summary>Raw upper bound from "(from X to Y)", e.g. "INT_MAX", "FLT_MAX".</summary>
    public string? Max { get; init; }

    /// <summary>Raw default from "(default Z)", quotes included when ffmpeg prints them.</summary>
    public string? Default { get; init; }

    public IReadOnlyList<OptionConstant> Constants { get; init; } = [];

    public bool HasFlag(char flag) => Flags.Contains(flag);
}

/// <summary>A named constant (enum or flags value) listed under an option.</summary>
public sealed record OptionConstant
{
    public required string Name { get; init; }

    /// <summary>Raw value; null for constants printed without one (typical for flags options).</summary>
    public string? Value { get; init; }

    public IReadOnlyList<char> Flags { get; init; } = [];

    public string Description { get; init; } = string.Empty;
}
