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

        if (job.VideoMode == StreamMode.Disabled && job.AudioMode == StreamMode.Disabled)
        {
            return "Video and audio are both disabled: nothing to output.";
        }

        return null;
    }

    public static IReadOnlyList<string> Build(JobSpec job)
    {
        var args = new List<string> { "-hide_banner", "-y" };

        if (job.ReadAtNativeRate)
        {
            args.Add("-re");
        }

        args.Add("-i");
        args.Add(job.Input.Trim());

        AddStream(args, 'v', job.VideoMode, job.VideoEncoder, job.VideoOptions);
        if (job.VideoMode != StreamMode.Disabled && job.VideoMode != StreamMode.Copy && !string.IsNullOrEmpty(job.PixelFormat))
        {
            args.Add("-pix_fmt");
            args.Add(job.PixelFormat);
        }

        AddStream(args, 'a', job.AudioMode, job.AudioEncoder, job.AudioOptions);

        if (!string.IsNullOrEmpty(job.Format))
        {
            args.Add("-f");
            args.Add(job.Format);
        }

        AddOptions(args, job.FormatOptions, specifier: null);
        args.Add(job.Target.Trim());
        return args;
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
