using System.Diagnostics;
using MagicFF.Core.Jobs;
using Xunit;
using Xunit.Abstractions;

namespace MagicFF.Core.Tests;

/// <summary>Watchdog behaviour against a real ffmpeg (MAGICFF_FFMPEG); returns at once otherwise.</summary>
public sealed class WatchdogTests(ITestOutputHelper output)
{
    private static string? Ffmpeg => Environment.GetEnvironmentVariable("MAGICFF_FFMPEG");

    private static readonly string[] Fails = { "-hide_banner", "-i", "Z:\\does\\not\\exist.mkv", "-f", "null", "-" };

    private static readonly string[] ShortOk = { "-hide_banner", "-f", "lavfi", "-i", "testsrc2=duration=0.5", "-f", "null", "-" };

    private async Task<(SupervisorEvent Result, List<SupervisorEvent> Events)> RunAsync(
        string[] args, WatchdogSettings settings, Func<JobSupervisor, Task>? during = null)
    {
        var supervisor = new JobSupervisor();
        var events = new List<SupervisorEvent>();
        supervisor.StateChanged += e =>
        {
            lock (events)
            {
                events.Add(e);
            }

            output.WriteLine($"{e.State}: {e.Message}");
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
        Assert.InRange(clock.Elapsed.TotalSeconds, 6, 20);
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
