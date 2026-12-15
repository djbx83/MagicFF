namespace MagicFF.Core.Jobs;

/// <summary>When the watchdog starts ffmpeg again.</summary>
public enum RestartPolicy
{
    /// <summary>Never: one run.</summary>
    Off,

    /// <summary>After a crash, an error exit or a hang; a normal end (e.g. end of a file) is final.</summary>
    OnFailure,

    /// <summary>Whenever ffmpeg stops without being asked to (24/7 outputs).</summary>
    Always,
}

public sealed record WatchdogSettings
{
    public RestartPolicy Policy { get; init; } = RestartPolicy.Off;

    public TimeSpan RestartDelay { get; init; } = TimeSpan.FromSeconds(3);

    /// <summary>0 = unlimited.</summary>
    public int MaxRestarts { get; init; }

    /// <summary>Kill and restart when no frame / time advances for this long; null disables the check.</summary>
    public TimeSpan? StallTimeout { get; init; } = TimeSpan.FromSeconds(20);
}

public enum SupervisorState
{
    Running,
    Restarting,
    Stopped,
    Finished,
    Failed,
}

/// <summary>A change of state, with a line for the user.</summary>
public sealed record SupervisorEvent(SupervisorState State, string Message, int Restarts, int? ExitCode);

/// <summary>
/// Runs one ffmpeg job and, depending on <see cref="WatchdogSettings"/>, starts it again when it crashes,
/// exits with an error, hangs (no progress) or simply ends.
/// </summary>
public sealed class JobSupervisor
{
    private readonly CancellationTokenSource _stop = new();
    private JobRunner? _runner;
    private volatile bool _stopRequested;

    public event Action<JobProgress>? Progress;

    public event Action<string>? LogLine;

    public event Action<SupervisorEvent>? StateChanged;

    public bool ShowWindow { get; init; }

    /// <summary>Scheduling priority of every ffmpeg this supervisor starts.</summary>
    public System.Diagnostics.ProcessPriorityClass Priority { get; private set; } = System.Diagnostics.ProcessPriorityClass.Normal;

    /// <summary>Changes the priority of the running ffmpeg now, and of the ones started after a restart.</summary>
    public void ChangePriority(System.Diagnostics.ProcessPriorityClass priority)
    {
        Priority = priority;
        _runner?.ChangePriority(priority);
    }

    public int Restarts { get; private set; }

    /// <summary>Runs until ffmpeg ends for good, the watchdog gives up, or <see cref="StopAsync"/> is called.</summary>
    public async Task<SupervisorEvent> RunAsync(string ffmpegPath, IReadOnlyList<string> arguments, WatchdogSettings settings)
    {
        while (true)
        {
            if (_stopRequested)
            {
                return Report(SupervisorState.Stopped, "Stopped.", null);
            }

            var runner = new JobRunner { ShowWindow = ShowWindow };
            runner.ChangePriority(Priority);
            var lastAdvance = DateTime.UtcNow;
            TimeSpan? lastTime = null;
            long? lastFrame = null;
            var stalled = false;
            runner.Progress += p =>
            {
                if (p.OutTime != lastTime || p.Frame != lastFrame)
                {
                    lastTime = p.OutTime;
                    lastFrame = p.Frame;
                    lastAdvance = DateTime.UtcNow;
                }

                Progress?.Invoke(p);
            };
            runner.LogLine += line => LogLine?.Invoke(line);
            _runner = runner;

            Report(SupervisorState.Running, Restarts == 0 ? "Running" : $"Running (restart #{Restarts})", null);
            using var watchCts = new CancellationTokenSource();
            var watch = settings.StallTimeout is { } stall
                ? WatchAsync(runner, stall, () => lastAdvance, () => lastAdvance = DateTime.UtcNow, () => stalled = true, watchCts.Token)
                : Task.CompletedTask;

            int exitCode;
            try
            {
                exitCode = await runner.RunAsync(ffmpegPath, arguments).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
            {
                // ffmpeg could not even start: retrying would fail the same way.
                return Report(SupervisorState.Failed, "Could not start ffmpeg: " + ex.Message, null);
            }
            finally
            {
                await watchCts.CancelAsync().ConfigureAwait(false);
                await watch.ConfigureAwait(false);
                _runner = null;
            }

            if (_stopRequested)
            {
                return Report(SupervisorState.Stopped, "Stopped.", exitCode);
            }

            var failed = stalled || exitCode != 0;
            var why = stalled
                ? $"ffmpeg stopped making progress for {settings.StallTimeout!.Value.TotalSeconds:0} s"
                : exitCode != 0 ? $"ffmpeg ended with an error (exit code {exitCode})" : "ffmpeg finished";

            var restart = settings.Policy == RestartPolicy.Always || (settings.Policy == RestartPolicy.OnFailure && failed);
            if (!restart)
            {
                return Report(failed ? SupervisorState.Failed : SupervisorState.Finished, failed ? why + "." : "Finished.", exitCode);
            }

            if (settings.MaxRestarts > 0 && Restarts >= settings.MaxRestarts)
            {
                return Report(SupervisorState.Failed, $"{why}; the watchdog gave up after {Restarts} restart(s).", exitCode);
            }

            Restarts++;
            Report(SupervisorState.Restarting, $"{why}: restarting in {settings.RestartDelay.TotalSeconds:0.#} s (restart #{Restarts}).", exitCode);
            try
            {
                await Task.Delay(settings.RestartDelay, _stop.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return Report(SupervisorState.Stopped, "Stopped.", exitCode);
            }
        }
    }

    /// <summary>Stops ffmpeg cleanly and cancels any pending restart.</summary>
    public async Task StopAsync()
    {
        _stopRequested = true;
        await _stop.CancelAsync().ConfigureAwait(false);
        if (_runner is { } runner)
        {
            await runner.StopAsync().ConfigureAwait(false);
        }
    }

    private SupervisorEvent Report(SupervisorState state, string message, int? exitCode)
    {
        var e = new SupervisorEvent(state, message, Restarts, exitCode);
        StateChanged?.Invoke(e);
        return e;
    }

    /// <summary>
    /// Kills ffmpeg when it makes no progress for <paramref name="stall"/>. The time counts from the moment ffmpeg
    /// is actually running (starting a process can take seconds on a busy machine), and a kill that does not take
    /// is tried again, until ffmpeg ends.
    /// </summary>
    private async Task WatchAsync(
        JobRunner runner, TimeSpan stall, Func<DateTime> lastAdvance, Action resetAdvance, Action onStall, CancellationToken token)
    {
        var seenRunning = false;
        var killed = false;
        try
        {
            while (!token.IsCancellationRequested)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(500), token).ConfigureAwait(false);
                if (!runner.IsRunning)
                {
                    continue; // not started yet, or already ending
                }

                if (!seenRunning)
                {
                    seenRunning = true;
                    resetAdvance();
                    continue;
                }

                if (_stopRequested || DateTime.UtcNow - lastAdvance() <= stall)
                {
                    continue;
                }

                if (!killed)
                {
                    onStall();
                    LogLine?.Invoke($"[watchdog] no progress for {stall.TotalSeconds:0} s: killing ffmpeg");
                }

                killed |= runner.Kill();
            }
        }
        catch (OperationCanceledException)
        {
            // ffmpeg ended.
        }
    }
}
