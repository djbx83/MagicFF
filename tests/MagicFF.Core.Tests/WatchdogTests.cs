using System.Diagnostics;
using MagicFF.Core.Jobs;
using Xunit;
using Xunit.Abstractions;

namespace MagicFF.Core.Tests;

/// <summary>
/// Tests that measure time. They run alone, after the others: next to the CPU-heavy live tests,
/// starting a process can take tens of seconds and the measures say nothing.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class TimingCollection
{
    public const string Name = "Timing";
}

/// <summary>Watchdog behaviour against a real ffmpeg (MAGICFF_FFMPEG); returns at once otherwise.</summary>
[Collection(TimingCollection.Name)]
public sealed class WatchdogTests(ITestOutputHelper output)
{
    private static string? Ffmpeg => Environment.GetEnvironmentVariable("MAGICFF_FFMPEG");

    private static readonly string[] Fails = { "-hide_banner", "-i", "Z:\\does\\not\\exist.mkv", "-f", "null", "-" };

    private static readonly string[] ShortOk = { "-hide_banner", "-f", "lavfi", "-i", "testsrc2=duration=0.5", "-f", "null", "-" };

    private readonly List<string> _timeline = [];
    private readonly List<(TimeSpan At, string Line)> _stamps = [];

    private async Task<(SupervisorEvent Result, List<SupervisorEvent> Events)> RunAsync(
        string[] args, WatchdogSettings settings, Func<JobSupervisor, Task>? during = null)
    {
        var supervisor = new JobSupervisor();
        var events = new List<SupervisorEvent>();
        var clock = Stopwatch.StartNew();
        supervisor.StateChanged += e =>
        {
            lock (events)
            {
                events.Add(e);
            }

            lock (_stamps)
            {
                _stamps.Add((clock.Elapsed, e.Message));
                _timeline.Add($"{clock.Elapsed.TotalSeconds:0.0}s {e.State}: {e.Message}");
            }

            output.WriteLine($"{e.State}: {e.Message}");
        };
        supervisor.LogLine += line =>
        {
            if (line.StartsWith("[watchdog]", StringComparison.Ordinal))
            {
                lock (_stamps)
                {
                    _stamps.Add((clock.Elapsed, line));
                    _timeline.Add($"{clock.Elapsed.TotalSeconds:0.0}s {line}");
                }
            }
        };
        var run = supervisor.RunAsync(Ffmpeg!, args, settings);
        if (during is not null)
        {
            await during(supervisor);
        }

        var result = await run.WaitAsync(TimeSpan.FromSeconds(60));
        return (result, events);
    }

    [Fact]
    public async Task OnFailure_RestartsThenGivesUp()
    {
        if (Ffmpeg is null)
        {
            return;
        }

        var (result, events) = await RunAsync(Fails, new WatchdogSettings
        {
            Policy = RestartPolicy.OnFailure, RestartDelay = TimeSpan.FromMilliseconds(200), MaxRestarts = 2,
        });

        Assert.Equal(SupervisorState.Failed, result.State);
        Assert.Equal(2, result.Restarts);
        Assert.Equal(3, events.Count(e => e.State == SupervisorState.Running));
        Assert.Contains("gave up", result.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task OnFailure_NormalEndIsFinal()
    {
        if (Ffmpeg is null)
        {
            return;
        }

        var (result, _) = await RunAsync(ShortOk, new WatchdogSettings { Policy = RestartPolicy.OnFailure });
        Assert.Equal(SupervisorState.Finished, result.State);
        Assert.Equal(0, result.Restarts);
    }

    [Fact]
    public async Task Always_RestartsEvenAfterANormalEnd()
    {
        if (Ffmpeg is null)
        {
            return;
        }

        var (result, events) = await RunAsync(ShortOk, new WatchdogSettings
        {
            Policy = RestartPolicy.Always, RestartDelay = TimeSpan.FromMilliseconds(200), MaxRestarts = 2,
        });
        Assert.Equal(3, events.Count(e => e.State == SupervisorState.Running));
        Assert.Equal(2, result.Restarts);
    }

    [Fact]
    public async Task Stall_IsDetectedAndRestarted()
    {
        if (Ffmpeg is null)
        {
            return;
        }

        // A listening TCP input nobody connects to: ffmpeg is alive but never produces a frame.
        var port = 40000 + Random.Shared.Next(2000);
        var stalls = new[] { "-hide_banner", "-i", $"tcp://127.0.0.1:{port}?listen=1", "-f", "null", "-" };
        var clock = Stopwatch.StartNew();
        var (result, events) = await RunAsync(stalls, new WatchdogSettings
        {
            Policy = RestartPolicy.OnFailure, RestartDelay = TimeSpan.FromMilliseconds(200), MaxRestarts = 1,
            StallTimeout = TimeSpan.FromSeconds(3),
        });

        Assert.Equal(SupervisorState.Failed, result.State);
        Assert.Contains("stopped making progress", result.Message, StringComparison.Ordinal);
        Assert.Equal(2, events.Count(e => e.State == SupervisorState.Running));
        // Starting a process can take many seconds on a busy machine (the first ffmpeg of a test run often does),
        // and the watchdog counts from the real start: measure the restarted run, from its start to its kill.
        var timeline = string.Join(Environment.NewLine, _timeline);
        var restarted = _stamps.First(s => s.Line.Contains("Running (restart #1)", StringComparison.Ordinal)).At;
        var secondKill = _stamps.Last(s => s.Line.StartsWith("[watchdog]", StringComparison.Ordinal)).At;
        Assert.True((secondKill - restarted).TotalSeconds is >= 3 and <= 15, $"took {(secondKill - restarted).TotalSeconds:0.0} s:{Environment.NewLine}{timeline}");
    }

    [Fact]
    public async Task Stop_DuringTheRestartDelay()
    {
        if (Ffmpeg is null)
        {
            return;
        }

        var (result, _) = await RunAsync(Fails, new WatchdogSettings
        {
            Policy = RestartPolicy.OnFailure, RestartDelay = TimeSpan.FromSeconds(30),
        }, async supervisor =>
        {
            await Task.Delay(3000);
            await supervisor.StopAsync();
        });
        Assert.Equal(SupervisorState.Stopped, result.State);
        Assert.Equal(1, result.Restarts);
    }
}

/// <summary>Several jobs side by side (workers): ending one must not wait for another that keeps running.</summary>
[Collection(TimingCollection.Name)]
public sealed class ParallelJobsTests
{
    private static readonly string? Ffmpeg = Environment.GetEnvironmentVariable("MAGICFF_FFMPEG");

    [Fact]
    public async Task Killing_one_job_is_not_held_up_by_another_running_job()
    {
        if (Ffmpeg is null)
        {
            return;
        }

        string[] endless = ["-hide_banner", "-re", "-f", "lavfi", "-i", "testsrc2=rate=25", "-f", "null", "-"];
        var a = new JobRunner();
        var b = new JobRunner();
        var aStarted = new TaskCompletionSource();
        var bStarted = new TaskCompletionSource();
        a.Progress += _ => aStarted.TrySetResult();
        b.Progress += _ => bStarted.TrySetResult();

        // Started at the same moment, as "Start all" does.
        var runA = Task.Run(() => a.RunAsync(Ffmpeg, endless));
        var runB = Task.Run(() => b.RunAsync(Ffmpeg, endless));
        await Task.WhenAll(aStarted.Task, bStarted.Task).WaitAsync(TimeSpan.FromSeconds(20));

        var clock = Stopwatch.StartNew();
        a.Kill();
        await runA.WaitAsync(TimeSpan.FromSeconds(30));
        var aEnded = clock.Elapsed;

        Assert.False(runB.IsCompleted);
        b.Kill();
        await runB.WaitAsync(TimeSpan.FromSeconds(30));

        Assert.True(aEnded < TimeSpan.FromSeconds(3), $"job A took {aEnded.TotalSeconds:0.0} s to end after its kill");
    }
}

public sealed class ChildProcessGuardTests
{
    [Fact]
    public void A_started_process_is_tied_to_this_application()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        using var process = Process.Start(new ProcessStartInfo("ping", ["-n", "5", "127.0.0.1"])
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
        })!;
        try
        {
            Assert.True(ChildProcessGuard.Adopt(process));
        }
        finally
        {
            process.Kill();
        }
    }
}

/// <summary>The dashboard preview is a second output of the same ffmpeg: it must not slow the main one down.</summary>
[Collection(TimingCollection.Name)]
public sealed class PreviewPacingTests(ITestOutputHelper output)
{
    private static readonly string? Ffmpeg = Environment.GetEnvironmentVariable("MAGICFF_FFMPEG");

    /// <summary>Picture rate of the preview (set it to 1 to see the fault come back: ~37 fps).</summary>
    private const int PreviewRate = 10;

    [Fact]
    public async Task Preview_keeps_a_real_time_output_at_its_full_rate()
    {
        if (Ffmpeg is null)
        {
            return;
        }

        // With one picture a second, a 60 fps -re output fell to ~36 fps (whole-second freezes).
        var picture = Path.Combine(Path.GetTempPath(), $"magicff-pacing-{Guid.NewGuid():N}.jpg");
        try
        {
            var spec = new JobSpec
            {
                // The "Color bars" worker that showed the fault, with the null muxer in place of NDI.
                Input = "smptehdbars=size=1920x1080:rate=60",
                InputFormat = "lavfi",
                AudioInput = "sine=frequency=1000:sample_rate=48000",
                AudioInputFormat = "lavfi",
                Maps = ["0:v", "1:a"],
                ReadAtNativeRate = true,
                Duration = "8",
                DestinationKind = DestinationKind.Device,
                Format = "null",
                Target = "-",
                VideoMode = StreamMode.Auto,
                PixelFormat = "uyvy422",
                AudioMode = StreamMode.Auto,
                Preview = new PreviewOutput(picture, "0:v:0", Rate: PreviewRate),
            };
            var runner = new JobRunner();
            JobProgress? last = null;
            runner.Progress += p => last = p;
            var exit = await runner.RunAsync(Ffmpeg, CommandBuilder.Build(spec)).WaitAsync(TimeSpan.FromSeconds(60));

            output.WriteLine($"frames {last?.Frame}, average {last?.Fps} fps, speed {last?.Speed}");
            Assert.Equal(0, exit);
            Assert.Equal(480, last?.Frame);
            Assert.True(last?.Fps >= 54, $"the output ran at {last?.Fps} fps instead of 60");
        }
        finally
        {
            File.Delete(picture);
        }
    }
}

public sealed class PriorityTests
{
    private static readonly string? Ffmpeg = Environment.GetEnvironmentVariable("MAGICFF_FFMPEG");

    [Fact]
    public async Task Priority_is_set_at_start_and_can_change_while_running()
    {
        if (Ffmpeg is null)
        {
            return;
        }

        string[] endless = ["-hide_banner", "-re", "-f", "lavfi", "-i", "testsrc2=rate=25", "-f", "null", "-"];
        var runner = new JobRunner();
        runner.ChangePriority(ProcessPriorityClass.AboveNormal);
        var started = new TaskCompletionSource();
        runner.Progress += _ => started.TrySetResult();
        var run = runner.RunAsync(Ffmpeg, endless);
        try
        {
            await started.Task.WaitAsync(TimeSpan.FromSeconds(30));
            using (var ffmpeg = Process.GetProcessById(runner.ProcessId!.Value))
            {
                Assert.Equal(ProcessPriorityClass.AboveNormal, ffmpeg.PriorityClass);
            }

            runner.ChangePriority(ProcessPriorityClass.Normal);
            using (var ffmpeg = Process.GetProcessById(runner.ProcessId!.Value))
            {
                Assert.Equal(ProcessPriorityClass.Normal, ffmpeg.PriorityClass);
            }
        }
        finally
        {
            runner.Kill();
            await run.WaitAsync(TimeSpan.FromSeconds(30));
        }
    }
}
