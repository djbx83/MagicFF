using System.Diagnostics;
using System.Globalization;
using MagicFF.Core.Jobs;
using Xunit;
using Xunit.Abstractions;

namespace MagicFF.Core.Tests;

/// <summary>
/// Measures how steady a real-time (-re) job is when ffmpeg runs without a window.
/// Slow (about 25 s): runs only when MAGICFF_PACING=1 and MAGICFF_FFMPEG are set.
/// </summary>
public sealed class PacingTests(ITestOutputHelper output)
{
    [Fact]
    public async Task RealTimeJob_WithAndWithoutThrottlingOptOut()
    {
        if (Environment.GetEnvironmentVariable("MAGICFF_FFMPEG") is not { } ffmpeg
            || Environment.GetEnvironmentVariable("MAGICFF_PACING") != "1")
        {
            output.WriteLine("MAGICFF_PACING/MAGICFF_FFMPEG not set: skipped.");
            return;
        }

        foreach (var optOut in new[] { false, true })
        {
            ProcessTuning.Enabled = optOut;
            var samples = await MeasureAsync(ffmpeg);
            ProcessTuning.Enabled = true;
            var ordered = samples.Order().ToArray();
            output.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"opt-out={optOut}: fps per second min {ordered[0]:0.0} median {ordered[ordered.Length / 2]:0.0} max {ordered[^1]:0.0}  [{string.Join(" ", samples.Select(s => s.ToString("0", CultureInfo.InvariantCulture)))}]"));
        }
    }

    private static async Task<List<double>> MeasureAsync(string ffmpeg)
    {
        var runner = new JobRunner();
        var points = new List<(double Seconds, long Frame)>();
        var clock = Stopwatch.StartNew();
        runner.Progress += p =>
        {
            if (p.Frame is { } f)
            {
                lock (points)
                {
                    points.Add((clock.Elapsed.TotalSeconds, f));
                }
            }
        };
        await runner.RunAsync(ffmpeg, new[]
        {
            "-hide_banner", "-re", "-f", "lavfi", "-i", "smptehdbars=size=1920x1080:rate=60",
            "-t", "12", "-pix_fmt", "uyvy422", "-f", "null", "-",
        });

        // Frames delivered in each whole second of wall time (skip the first second: start-up).
        var result = new List<double>();
        for (var second = 1; second < 11; second++)
        {
            var a = points.LastOrDefault(p => p.Seconds <= second);
            var b = points.LastOrDefault(p => p.Seconds <= second + 1);
            if (b.Seconds > a.Seconds)
            {
                result.Add((b.Frame - a.Frame) / (b.Seconds - a.Seconds));
            }
        }

        return result;
    }
}

/// <summary>Shows libcaca in a console window for a few seconds (MAGICFF_CACA=1 and MAGICFF_FFMPEG).</summary>
public sealed class CacaTests(ITestOutputHelper output)
{
    [Fact]
    public async Task Caca_DrawsIntoItsOwnConsoleWindow()
    {
        if (Environment.GetEnvironmentVariable("MAGICFF_FFMPEG") is not { } ffmpeg
            || Environment.GetEnvironmentVariable("MAGICFF_CACA") != "1")
        {
            output.WriteLine("MAGICFF_CACA/MAGICFF_FFMPEG not set: skipped.");
            return;
        }

        var runner = new JobRunner { ShowWindow = true };
        var log = new List<string>();
        runner.LogLine += log.Add;
        var exit = await runner.RunAsync(ffmpeg, new[]
        {
            "-hide_banner", "-re", "-f", "lavfi", "-i", "testsrc2=size=640x360:rate=25", "-t", "8",
            "-pix_fmt", "rgb24", "-f", "caca", "-window_title", "MagicFF caca", "-",
        });
        output.WriteLine(string.Join(Environment.NewLine, log.TakeLast(5)));
        Assert.Equal(0, exit);
    }
}
