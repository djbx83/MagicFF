namespace MagicFF.Core.Model;

/// <summary>Parsed output of <c>-version</c>.</summary>
public sealed record VersionInfo
{
    /// <summary>Program name as printed ("ffmpeg", "ffprobe").</summary>
    public string Program { get; init; } = string.Empty;

    /// <summary>Version token, e.g. "N-129943-ge31778ac9c-20261212" or "7.1".</summary>
    public string Version { get; init; } = string.Empty;

    /// <summary>The whole first line; used as part of the cache key.</summary>
    public string FirstLine { get; init; } = string.Empty;

    public string BuiltWith { get; init; } = string.Empty;

    public string Configuration { get; init; } = string.Empty;

    /// <summary>libav* name to the raw version text ("61. 21.102 / 61. 21.102").</summary>
    public IReadOnlyDictionary<string, string> Libraries { get; init; } = new Dictionary<string, string>();
}

/// <summary>Everything read from the listing options of one ffmpeg binary.</summary>
public sealed record ComponentCatalog
{
    public required VersionInfo Version { get; init; }

    /// <summary>Lines of <c>-buildconf</c>, trimmed.</summary>
    public IReadOnlyList<string> Buildconf { get; init; } = [];

    public IReadOnlyList<Component> Components { get; init; } = [];

    public IReadOnlyList<string> ParseLog { get; init; } = [];
}
