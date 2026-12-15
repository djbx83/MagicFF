using System.Globalization;
using System.Text;

namespace MagicFF.Core.Jobs;

/// <summary>Turns a <see cref="JobSpec"/> into an ffmpeg argument list (no shell, no quoting).</summary>
public static class CommandBuilder
{
    /// <summary>Returns a user-facing problem with the job, or null when it can run.</summary>
    public static string? Validate(JobSpec job)
    {
        if (string.IsNullOrWhiteSpace(job.Input))
        {
            return "Choose a source.";
        }

        if (string.IsNullOrWhiteSpace(job.Target))
        {
            return job.DestinationKind switch
            {
                DestinationKind.File => "Choose the output file.",
                DestinationKind.Network => "Enter the destination URL.",
                _ => "Enter the output name.",
            };
        }

        if (job.DestinationKind != DestinationKind.File && string.IsNullOrEmpty(job.Format))
        {
            return "Choose the output format: ffmpeg cannot guess it for this destination.";
        }

        if (job.VideoMode == StreamMode.Encode && string.IsNullOrEmpty(job.VideoEncoder))
        {
            return "Choose a video encoder.";
        }

        if (job.AudioMode == StreamMode.Encode && string.IsNullOrEmpty(job.AudioEncoder))
        {
            return "Choose an audio encoder.";
        }

        if (job.Duration is { } duration && !System.Text.RegularExpressions.Regex.IsMatch(
                duration.Trim(), @"^(\d+(\.\d+)?|(\d+:)?\d{1,2}:\d{1,2}(\.\d+)?)$"))
        {
            return "Duration: seconds (e.g. 30) or [hours:]minutes:seconds (e.g. 01:30, 1:00:00).";
        }

        if (job.Streams is { Count: 0 })
        {
            return "Select at least one stream of the source.";
        }

        if (job.Width is <= 0 || job.Height is <= 0)
        {
            return "Width and height must be positive numbers.";
        }

        if (job.Width is { } w && job.Height is { } h && job.Fit != FitMode.Stretch && (w % 2 != 0 || h % 2 != 0))
        {
            return "Use even width and height: most encoders reject odd sizes.";
        }

        if (job.VideoMode == StreamMode.Disabled && job.AudioMode == StreamMode.Disabled)
        {
            return "Video and audio are both disabled: nothing to output.";
        }

        return null;
    }

    public static IReadOnlyList<string> Build(JobSpec job)
    {
        var args = new List<string> { "-hide_banner", "-y" };

        AddInput(args, job.Input, job.InputFormat, job.ReadAtNativeRate, job.InputOptions);
        if (!string.IsNullOrWhiteSpace(job.AudioInput))
        {
            AddInput(args, job.AudioInput, job.AudioInputFormat, job.ReadAtNativeRate, job.AudioInputOptions);
        }

        var maps = job.Streams?.Select(i => "0:" + i.ToString(CultureInfo.InvariantCulture)) ?? job.Maps ?? [];
        foreach (var map in maps)
        {
            args.Add("-map");
            args.Add(map);
        }

        AddStream(args, 'v', job.VideoMode, job.VideoEncoder, job.VideoOptions);
        if (job.VideoMode is StreamMode.Auto or StreamMode.Encode)
        {
            var filters = VideoFilters(job);
            if (filters.Length > 0)
            {
                args.Add("-vf");
                args.Add(filters);
            }

            AddValue(args, "-b:v", job.VideoBitrate);
            AddValue(args, "-pix_fmt", job.PixelFormat);
        }

        AddStream(args, 'a', job.AudioMode, job.AudioEncoder, job.AudioOptions);
        if (job.AudioMode is StreamMode.Auto or StreamMode.Encode)
        {
            AddValue(args, "-ar", job.SampleRate?.ToString(CultureInfo.InvariantCulture));
            AddValue(args, "-ac", job.Channels?.ToString(CultureInfo.InvariantCulture));
            AddValue(args, "-b:a", job.AudioBitrate);
        }

        if (job.CopySubtitles)
        {
            args.Add("-c:s");
            args.Add("copy");
        }

        if (!string.IsNullOrEmpty(job.Format))
        {
            args.Add("-f");
            args.Add(job.Format);
        }

        AddOptions(args, job.FormatOptions, specifier: null);
        AddValue(args, "-t", job.Duration);
        args.Add(job.Target.Trim());

        if (job.Preview is { } preview)
        {
            AddPreview(args, preview, job.Duration);
        }

        return args;
    }

    /// <summary>
    /// The preview output: its own -map and -vf, the same duration as the main output (or it would never end).
    /// It must not lag: ffmpeg's scheduler holds every output back to about 100 ms ahead of the slowest one, and
    /// with -re the main output cannot win the lost time back. One picture a second cut a 60 fps NDI output to
    /// ~36 fps; at 10 a second or more the main output keeps its rate (measured, see the commit message).
    /// </summary>
    private static void AddPreview(List<string> args, PreviewOutput preview, string? duration)
    {
        args.AddRange(["-map", preview.Map, "-an", "-sn", "-dn"]);
        args.AddRange(["-vf", $"fps={preview.Rate.ToString(CultureInfo.InvariantCulture)},scale={preview.Width.ToString(CultureInfo.InvariantCulture)}:-2"]);
        args.AddRange(["-q:v", "6"]);
        AddValue(args, "-t", duration);
        args.AddRange(["-update", "1", "-atomic_writing", "1", "-f", "image2", preview.Path]);
    }

    /// <summary>A copy-pasteable PowerShell rendering of the command.</summary>
    public static string ToDisplayString(string ffmpegPath, IReadOnlyList<string> args)
    {
        var builder = new StringBuilder();
        builder.Append("& ").Append(Quote(ffmpegPath));
        foreach (var arg in args)
        {
            builder.Append(' ').Append(Quote(arg));
        }

        return builder.ToString();
    }

    /// <summary>The -vf chain: deinterlace, resize (fit/fill/stretch), frame rate.</summary>
    public static string VideoFilters(JobSpec job)
    {
        var chain = new List<string>();
        if (!string.IsNullOrEmpty(job.DeinterlaceFilter))
        {
            chain.Add(job.DeinterlaceFilter);
        }

        if (job.Width is { } w && job.Height is { } h)
        {
            switch (job.Fit)
            {
                case FitMode.Fit:
                    chain.Add($"scale={w}:{h}:force_original_aspect_ratio=decrease:force_divisible_by=2");
                    chain.Add($"pad={w}:{h}:(ow-iw)/2:(oh-ih)/2:black");
                    break;
                case FitMode.Fill:
                    chain.Add($"scale={w}:{h}:force_original_aspect_ratio=increase");
                    chain.Add($"crop={w}:{h}");
                    break;
                default:
                    chain.Add($"scale={w}:{h}");
                    break;
            }

            chain.Add("setsar=1");
        }
        else if (job.Width is { } onlyW)
        {
            chain.Add($"scale={onlyW}:-2");
        }
        else if (job.Height is { } onlyH)
        {
            chain.Add($"scale=-2:{onlyH}");
        }

        if (!string.IsNullOrWhiteSpace(job.FrameRate))
        {
            chain.Add($"fps={job.FrameRate.Trim()}");
        }

        return string.Join(',', chain);
    }

    private static void AddInput(List<string> args, string input, string? format, bool nativeRate, IReadOnlyList<string> options)
    {
        if (nativeRate)
        {
            args.Add("-re");
        }

        AddValue(args, "-f", format);
        args.AddRange(options);
        args.Add("-i");
        args.Add(input.Trim());
    }

    private static void AddValue(List<string> args, string name, string? value)
    {
        if (!string.IsNullOrWhiteSpace(value))
        {
            args.Add(name);
            args.Add(value.Trim());
        }
    }

    private static void AddStream(
        List<string> args, char type, StreamMode mode, string? encoder, IReadOnlyDictionary<string, string> options)
    {
        switch (mode)
        {
            case StreamMode.Disabled:
                args.Add(type == 'v' ? "-vn" : "-an");
                break;
            case StreamMode.Copy:
                args.Add($"-c:{type}");
                args.Add("copy");
                break;
            case StreamMode.Encode when !string.IsNullOrEmpty(encoder):
                args.Add($"-c:{type}");
                args.Add(encoder);
                AddOptions(args, options, type);
                break;
        }
    }

    private static void AddOptions(List<string> args, IReadOnlyDictionary<string, string> options, char? specifier)
    {
        foreach (var (name, value) in options)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                continue;
            }

            args.Add(specifier is null ? $"-{name}" : $"-{name}:{specifier}");
            args.Add(value.Trim());
        }
    }

    private static string Quote(string value) =>
        value.Length > 0 && value.All(c => char.IsLetterOrDigit(c) || "-_.:/\\=+,".Contains(c))
            ? value
            : "'" + value.Replace("'", "''", StringComparison.Ordinal) + "'";
}
