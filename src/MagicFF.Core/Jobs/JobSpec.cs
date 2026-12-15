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

/// <summary>How the picture is adapted when the output size has a different aspect ratio.</summary>
public enum FitMode
{
    /// <summary>Keep the whole picture, add black bars (scale down + pad).</summary>
    Fit,

    /// <summary>Fill the frame, cut the excess (scale up + crop).</summary>
    Fill,

    /// <summary>Distort the picture to the exact size.</summary>
    Stretch,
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

    /// <summary>-f before -i (e.g. "lavfi" for a generated test signal); null lets ffmpeg probe the input.</summary>
    public string? InputFormat { get; init; }

    /// <summary>Optional second input (input #1), e.g. a generated audio signal.</summary>
    public string? AudioInput { get; init; }

    public string? AudioInputFormat { get; init; }

    /// <summary>Extra options placed before the first "-i" (e.g. gdigrab -framerate).</summary>
    public IReadOnlyList<string> InputOptions { get; init; } = [];

    /// <summary>Extra options placed before the second "-i" (e.g. dshow buffer size).</summary>
    public IReadOnlyList<string> AudioInputOptions { get; init; } = [];

    /// <summary>Raw -map specifiers, used when <see cref="Streams"/> is null (e.g. "0:v", "1:a").</summary>
    public IReadOnlyList<string>? Maps { get; init; }

    /// <summary>-t: stop the output after this duration (seconds or [HH:]MM:SS); null runs until the end.</summary>
    public string? Duration { get; init; }

    /// <summary>
    /// Input stream indexes to use (-map 0:N), in order. Null lets ffmpeg choose (one video, one audio).
    /// </summary>
    public IReadOnlyList<int>? Streams { get; init; }

    /// <summary>-c:s copy: pass selected subtitle tracks through unchanged (text↔image conversion is not possible).</summary>
    public bool CopySubtitles { get; init; }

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

    /// <summary>Output width in pixels; null keeps the source size (or follows the height).</summary>
    public int? Width { get; init; }

    /// <summary>Output height in pixels; null keeps the source size (or follows the width).</summary>
    public int? Height { get; init; }

    public FitMode Fit { get; init; }

    /// <summary>Output frame rate for the fps filter ("25", "30000/1001"); null keeps the source rate.</summary>
    public string? FrameRate { get; init; }

    /// <summary>Deinterlacing filter (e.g. bwdif, yadif); null for none.</summary>
    public string? DeinterlaceFilter { get; init; }

    /// <summary>-b:v value, e.g. "6M".</summary>
    public string? VideoBitrate { get; init; }

    public StreamMode AudioMode { get; init; }

    public string? AudioEncoder { get; init; }

    public IReadOnlyDictionary<string, string> AudioOptions { get; init; } = new Dictionary<string, string>();

    /// <summary>-ar value in Hz; null keeps the source rate.</summary>
    public int? SampleRate { get; init; }

    /// <summary>-ac value; null keeps the source channel count.</summary>
    public int? Channels { get; init; }

    /// <summary>-b:a value, e.g. "192k".</summary>
    public string? AudioBitrate { get; init; }

    /// <summary>A small picture of the video, rewritten every second, for the dashboard; null for none.</summary>
    public PreviewOutput? Preview { get; init; }
}

/// <summary>
/// A second output of the same ffmpeg: one small JPEG per second, always the same file (image2 -update 1),
/// written atomically so a reader never sees half a picture.
/// </summary>
/// <param name="Path">The JPEG file.</param>
/// <param name="Map">The video stream to show, e.g. "0:v:0" or "0:3". It must exist: an output without streams fails the job.</param>
/// <param name="Width">Width in pixels; the height follows the picture.</param>
public sealed record PreviewOutput(string Path, string Map, int Width = 320, int Rate = 10);
