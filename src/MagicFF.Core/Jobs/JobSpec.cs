namespace MagicFF.Core.Jobs;

/// <summary>What to do with a stream type.</summary>
public enum StreamMode
{
    /// <summary>Let ffmpeg pick (the destination format's default codec).</summary>
    Auto,

    /// <summary>Pass the compressed stream through unchanged (-c copy).</summary>
    Copy,

    /// <summary>Re-encode with a chosen encoder.</summary>
    Encode,

    /// <summary>Drop the stream (-vn / -an).</summary>
    Disabled,
}

public enum DestinationKind
{
    File,
    Network,
    Device,
}

/// <summary>A complete description of one ffmpeg run, independent from the UI.</summary>
public sealed record JobSpec
{
    public string Input { get; init; } = string.Empty;

    /// <summary>-re: read the input at its native frame rate (needed when sending a file live).</summary>
    public bool ReadAtNativeRate { get; init; }

    public DestinationKind DestinationKind { get; init; }

    /// <summary>File path, network URL, or device target name (e.g. the NDI source name).</summary>
    public string Target { get; init; } = string.Empty;

    /// <summary>Muxer name for -f; null lets ffmpeg guess it from the target.</summary>
    public string? Format { get; init; }

    public IReadOnlyDictionary<string, string> FormatOptions { get; init; } = new Dictionary<string, string>();

    public StreamMode VideoMode { get; init; }

    public string? VideoEncoder { get; init; }

    public string? PixelFormat { get; init; }

    public IReadOnlyDictionary<string, string> VideoOptions { get; init; } = new Dictionary<string, string>();

    public StreamMode AudioMode { get; init; }

    public string? AudioEncoder { get; init; }

    public IReadOnlyDictionary<string, string> AudioOptions { get; init; } = new Dictionary<string, string>();
}
