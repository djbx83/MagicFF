namespace MagicFF.Core.Jobs;

/// <summary>
/// Sensible starting values the UI pre-selects. They are only suggestions: every one of them stays
/// editable, and a suggestion is used only if the selected build actually has that muxer / format.
/// </summary>
public static class DestinationDefaults
{
    // ffmpeg cannot guess a container from these URL schemes.
    private static readonly Dictionary<string, string> FormatByScheme = new(StringComparer.OrdinalIgnoreCase)
    {
        ["rtmp"] = "flv",
        ["rtmps"] = "flv",
        ["rtmpt"] = "flv",
        ["rtmpe"] = "flv",
        ["srt"] = "mpegts",
        ["udp"] = "mpegts",
        ["rist"] = "mpegts",
        ["tcp"] = "mpegts",
        ["rtp"] = "rtp_mpegts",
        ["icecast"] = "mp3",
    };

    // Device outputs reject the decoder's pixel format; the build does not list what they accept.
    private static readonly Dictionary<string, string> PixelFormatByDevice = new(StringComparer.OrdinalIgnoreCase)
    {
        ["libndi_newtek"] = "uyvy422",
        ["decklink"] = "uyvy422",
    };

    public static string? SuggestFormat(string target, IReadOnlySet<string> availableMuxers)
    {
        var colon = target.IndexOf("://", StringComparison.Ordinal);
        if (colon <= 0)
        {
            return null;
        }

        return FormatByScheme.TryGetValue(target[..colon], out var format) && availableMuxers.Contains(format)
            ? format
            : null;
    }

    public static string? SuggestPixelFormat(string? muxer) =>
        muxer is not null && PixelFormatByDevice.TryGetValue(muxer, out var pixFmt) ? pixFmt : null;

    /// <summary>Placeholder text for the target box of a device muxer.</summary>
    public static string TargetHint(string? muxer) => muxer switch
    {
        "libndi_newtek" => "NDI source name, e.g. MagicFF",
        "decklink" => "DeckLink device name, e.g. DeckLink Mini Monitor",
        _ => "Output name",
    };
}
