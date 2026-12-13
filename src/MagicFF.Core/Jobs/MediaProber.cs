using System.Globalization;
using System.Text.Json;
using MagicFF.Core.Introspection;

namespace MagicFF.Core.Jobs;

public sealed record MediaStream
{
    public int Index { get; init; }

    public string Type { get; init; } = string.Empty;

    public string Codec { get; init; } = string.Empty;

    public string Summary { get; init; } = string.Empty;
}

public sealed record MediaInfo
{
    public string FormatName { get; init; } = string.Empty;

    public string FormatLongName { get; init; } = string.Empty;

    /// <summary>Null for live sources (no known duration).</summary>
    public TimeSpan? Duration { get; init; }

    public IReadOnlyList<MediaStream> Streams { get; init; } = [];

    public bool HasVideo => Streams.Any(s => s.Type == "video");

    public bool HasAudio => Streams.Any(s => s.Type == "audio");
}

/// <summary>Runs ffprobe (JSON output) on a source.</summary>
public sealed class MediaProber
{
    private readonly ProcessRunner _runner;

    public MediaProber(ProcessRunner runner)
    {
        _runner = runner;
    }

    public async Task<MediaInfo> ProbeAsync(string ffprobePath, string input, CancellationToken cancellationToken = default)
    {
        var result = await _runner.RunAsync(
            ffprobePath,
            ["-hide_banner", "-v", "error", "-show_format", "-show_streams", "-of", "json", input],
            TimeSpan.FromSeconds(45),
            cancellationToken).ConfigureAwait(false);
        if (result.ExitCode != 0 || result.StandardOutput.Trim().Length == 0)
        {
            var error = result.StandardError.Trim();
            throw new InvalidOperationException(error.Length > 0 ? error : $"ffprobe exited with code {result.ExitCode}.");
        }

        return Parse(result.StandardOutput);
    }

    public static MediaInfo Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var streams = new List<MediaStream>();
        if (root.TryGetProperty("streams", out var list) && list.ValueKind == JsonValueKind.Array)
        {
            foreach (var s in list.EnumerateArray())
            {
                streams.Add(ParseStream(s));
            }
        }

        string formatName = string.Empty, longName = string.Empty;
        TimeSpan? duration = null;
        if (root.TryGetProperty("format", out var format))
        {
            formatName = Str(format, "format_name");
            longName = Str(format, "format_long_name");
            if (double.TryParse(Str(format, "duration"), NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds) && seconds > 0)
            {
                duration = TimeSpan.FromSeconds(seconds);
            }
        }

        return new MediaInfo { FormatName = formatName, FormatLongName = longName, Duration = duration, Streams = streams };
    }

    private static MediaStream ParseStream(JsonElement s)
    {
        var type = Str(s, "codec_type");
        var codec = Str(s, "codec_name");
        var parts = new List<string> { codec };
        if (type == "video")
        {
            var width = Str(s, "width");
            if (width.Length > 0)
            {
                parts.Add($"{width}x{Str(s, "height")}");
            }

            parts.Add(Str(s, "pix_fmt"));
            var fps = Rate(Str(s, "avg_frame_rate")) ?? Rate(Str(s, "r_frame_rate"));
            if (fps is not null)
            {
                parts.Add($"{fps.Value.ToString("0.##", CultureInfo.InvariantCulture)} fps");
            }
        }
        else if (type == "audio")
        {
            var rate = Str(s, "sample_rate");
            if (rate.Length > 0)
            {
                parts.Add($"{rate} Hz");
            }

            parts.Add(Str(s, "channel_layout") is { Length: > 0 } layout ? layout : $"{Str(s, "channels")} ch");
        }

        if (long.TryParse(Str(s, "bit_rate"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var bitRate) && bitRate > 0)
        {
            parts.Add($"{bitRate / 1000} kb/s");
        }

        if (s.TryGetProperty("tags", out var tags) && Str(tags, "language") is { Length: > 0 } language)
        {
            parts.Add($"[{language}]");
        }

        var index = s.TryGetProperty("index", out var i) && i.TryGetInt32(out var n) ? n : 0;
        return new MediaStream
        {
            Index = index,
            Type = type,
            Codec = codec,
            Summary = $"#{index} {type}: " + string.Join(", ", parts.Where(p => p.Length > 0)),
        };
    }

    private static double? Rate(string text)
    {
        var slash = text.IndexOf('/', StringComparison.Ordinal);
        if (slash <= 0
            || !double.TryParse(text[..slash], NumberStyles.Float, CultureInfo.InvariantCulture, out var num)
            || !double.TryParse(text[(slash + 1)..], NumberStyles.Float, CultureInfo.InvariantCulture, out var den)
            || den == 0 || num == 0)
        {
            return null;
        }

        return num / den;
    }

    private static string Str(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value)
            ? value.ValueKind == JsonValueKind.String ? value.GetString() ?? string.Empty : value.ToString()
            : string.Empty;
}
