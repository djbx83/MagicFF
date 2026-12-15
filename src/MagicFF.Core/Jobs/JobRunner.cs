using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace MagicFF.Core.Jobs;

/// <summary>One "-progress" report.</summary>
public sealed record JobProgress
{
    public long? Frame { get; init; }

    public double? Fps { get; init; }

    public TimeSpan? OutTime { get; init; }

    public string Bitrate { get; init; } = string.Empty;

    public string Speed { get; init; } = string.Empty;

    public bool Ended { get; init; }

    /// <summary>Frames repeated to keep the output rate (the input is late).</summary>
    public long? DuplicatedFrames { get; init; }

    /// <summary>Frames dropped to keep the output rate (the input is ahead, or encoding is too slow).</summary>
    public long? DroppedFrames { get; init; }
}

/// <summary>Parses the key=value blocks written by "-progress pipe:1".</summary>
public sealed class ProgressParser
{
    private readonly Dictionary<string, string> _values = new(StringComparer.Ordinal);

    /// <summary>Feeds one line; returns a report when the line closes a block ("progress=...").</summary>
    public JobProgress? Feed(string line)
    {
        var eq = line.IndexOf('=', StringComparison.Ordinal);
        if (eq <= 0)
        {
            return null;
        }

        var key = line[..eq].Trim();
        var value = line[(eq + 1)..].Trim();
        if (key != "progress")
        {
            _values[key] = value;
            return null;
        }

        var report = new JobProgress
        {
            Frame = long.TryParse(Get("frame"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var frame) ? frame : null,
            Fps = double.TryParse(Get("fps"), NumberStyles.Float, CultureInfo.InvariantCulture, out var fps) ? fps : null,
            OutTime = long.TryParse(Get("out_time_us"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var us) && us >= 0
                ? TimeSpan.FromMicroseconds(us)
                : null,
            Bitrate = Get("bitrate"),
            Speed = Get("speed"),
            Ended = value == "end",
            DuplicatedFrames = long.TryParse(Get("dup_frames"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var dup) ? dup : null,
            DroppedFrames = long.TryParse(Get("drop_frames"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var drop) ? drop : null,
        };
        _values.Clear();
        return report;
    }

    private string Get(string key) => _values.TryGetValue(key, out var v) ? v : string.Empty;
}

/// <summary>
/// Runs a long ffmpeg job: progress from "-progress pipe:1", log lines from stderr,
/// graceful stop by sending "q" on stdin, then kill if ffmpeg does not quit.
/// </summary>
public sealed class JobRunner
{
    private static readonly Encoding Utf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
    private Process? _process;

    public event Action<JobProgress>? Progress;

    public event Action<string>? LogLine;

    public bool IsRunning => _process is { HasExited: false };

    /// <summary>Id of the running ffmpeg, or null.</summary>
    public int? ProcessId => _process is { HasExited: false } p ? p.Id : null;

    /// <summary>Give ffmpeg its own console window (needed by console display outputs such as caca).</summary>
    public bool ShowWindow { get; init; }

    /// <summary>Scheduling priority of ffmpeg. Normal by default; never set it to RealTime.</summary>
    public ProcessPriorityClass Priority { get; private set; } = ProcessPriorityClass.Normal;

    /// <summary>Sets the priority for the next start and, if ffmpeg runs, changes it right away.</summary>
    public void ChangePriority(ProcessPriorityClass priority)
    {
        Priority = priority;
        if (_process is { HasExited: false } process && !ProcessTuning.SetPriority(process, priority))
        {
            LogLine?.Invoke($"[priority] The system did not allow priority {priority}.");
        }
    }

    /// <summary>Whether Windows power throttling was turned off for the running ffmpeg.</summary>
    public bool ThrottlingDisabled { get; private set; }

    public async Task<int> RunAsync(string ffmpegPath, IReadOnlyList<string> arguments, CancellationToken cancellationToken = default)
    {
        if (_process is not null)
        {
            throw new InvalidOperationException("A job is already running.");
        }

        var startInfo = new ProcessStartInfo(ffmpegPath)
        {
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Utf8,
            StandardErrorEncoding = Utf8,
            // Display outputs (libcaca on Windows draws into the console of ffmpeg) need a window of their own.
            CreateNoWindow = !ShowWindow,
        };

        // Progress goes to stdout as key=value lines; the periodic stats line is not needed.
        var insertAt = arguments.Count > 0 && arguments[0] == "-hide_banner" ? 1 : 0;
        var full = arguments.ToList();
        full.InsertRange(insertAt, ["-progress", "pipe:1", "-nostats"]);
        foreach (var argument in full)
        {
            startInfo.ArgumentList.Add(argument);
        }

        using var process = new Process { StartInfo = startInfo };
        process.Start();
        ChildProcessGuard.Adopt(process);
        ThrottlingDisabled = ProcessTuning.DisableThrottling(process);
        if (Priority != ProcessPriorityClass.Normal && !ProcessTuning.SetPriority(process, Priority))
        {
            LogLine?.Invoke($"[priority] The system did not allow priority {Priority}: ffmpeg runs at normal priority.");
        }

        _process = process;
        try
        {
            var parser = new ProgressParser();
            var stdout = PumpAsync(process.StandardOutput, line =>
            {
                if (parser.Feed(line) is { } report)
                {
                    Progress?.Invoke(report);
                }
            });
            var stderr = PumpAsync(process.StandardError, line => LogLine?.Invoke(line));

            using (cancellationToken.Register(() => _ = StopAsync()))
            {
                await process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
            }

            await Task.WhenAll(stdout, stderr).ConfigureAwait(false);
            return process.ExitCode;
        }
        finally
        {
            _process = null;
        }
    }

    /// <summary>Ends ffmpeg at once (used when it hangs). False when there is no ffmpeg to end, or it could not be ended.</summary>
    public bool Kill()
    {
        try
        {
            if (_process is { HasExited: false } process)
            {
                process.Kill(); // ffmpeg starts no processes of its own
                return true;
            }
        }
        catch (InvalidOperationException)
        {
            // Exited meanwhile.
        }
        catch (System.ComponentModel.Win32Exception)
        {
            // Being torn down by Windows: the caller tries again.
        }

        return false;
    }

    /// <summary>Asks ffmpeg to finish ("q"), so files are closed properly; kills it after a grace period.</summary>
    public async Task StopAsync(TimeSpan? grace = null)
    {
        var process = _process;
        if (process is null || process.HasExited)
        {
            return;
        }

        try
        {
            await process.StandardInput.WriteAsync("q").ConfigureAwait(false);
            await process.StandardInput.FlushAsync().ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or InvalidOperationException)
        {
            // stdin already closed: fall through to the kill.
        }

        try
        {
            using var cts = new CancellationTokenSource(grace ?? TimeSpan.FromSeconds(5));
            await process.WaitForExitAsync(cts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            try
            {
                process.Kill();
            }
            catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
            {
                // Exited meanwhile.
            }
        }
        catch (InvalidOperationException)
        {
            // Process object already released.
        }
    }

    private static async Task PumpAsync(StreamReader reader, Action<string> onLine)
    {
        while (await reader.ReadLineAsync().ConfigureAwait(false) is { } line)
        {
            onLine(line);
        }
    }
}
