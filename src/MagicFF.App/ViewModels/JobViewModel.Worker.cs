using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MagicFF.Core.Jobs;

namespace MagicFF.App.ViewModels;

/// <summary>The job as a "worker": a name, a state, a watchdog, start and stop.</summary>
public sealed partial class JobViewModel
{
    private JobSupervisor? _supervisor;

    [ObservableProperty]
    public partial string Name { get; set; } = "Worker";

    /// <summary>One line describing the job, e.g. "Test signal (smptehdbars) → NDI “Studio”".</summary>
    [ObservableProperty]
    public partial string Summary { get; set; } = string.Empty;

    /// <summary>Idle, Running, Restarting, Stopped, Finished, Failed.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StateBrush))]
    public partial string State { get; set; } = "Idle";

    public Avalonia.Media.IBrush StateBrush => new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.Parse(StateColor));

    private string StateColor => State switch
    {
        "Running" => "#2EA043",
        "Restarting" => "#D29922",
        "Failed" => "#CF222E",
        "Finished" => "#0969DA",
        _ => "#8C959F",
    };

    // ---------- watchdog

    public IReadOnlyList<ChoiceItem> RestartPolicies { get; } =
    [
        new(nameof(RestartPolicy.Off), "Off", "run once"),
        new(nameof(RestartPolicy.OnFailure), "On error", "crash, error, hang"),
        new(nameof(RestartPolicy.Always), "Always", "24/7: also when it ends"),
    ];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsWatchdogOn))]
    public partial ChoiceItem SelectedRestartPolicy { get; set; }

    public bool IsWatchdogOn => SelectedRestartPolicy.Value != nameof(RestartPolicy.Off);

    [ObservableProperty]
    public partial string RestartDelay { get; set; } = "3";

    [ObservableProperty]
    public partial string MaxRestarts { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string StallSeconds { get; set; } = "20";

    /// <summary>Start this worker when MagicFF opens.</summary>
    [ObservableProperty]
    public partial bool AutoStart { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasRestarts))]
    public partial int RestartCount { get; set; }

    public bool HasRestarts => RestartCount > 0;

    private WatchdogSettings Watchdog() => new()
    {
        Policy = Enum.Parse<RestartPolicy>(SelectedRestartPolicy.Value),
        RestartDelay = TimeSpan.FromSeconds(ParseNumber(RestartDelay, 3, 0.2)),
        MaxRestarts = (int)ParseNumber(MaxRestarts, 0, 0),
        StallTimeout = ParseNumber(StallSeconds, 20, 0) is var stall && stall > 0 ? TimeSpan.FromSeconds(Math.Max(stall, 3)) : null,
    };

    private static double ParseNumber(string text, double fallback, double min) =>
        double.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var value) && value >= min ? value : fallback;

    // ---------- run

    private bool CanStart() => !IsRunning && !HasProblem;

    [RelayCommand(CanExecute = nameof(CanStart))]
    private async Task StartAsync()
    {
        if (_schema is null || BuildSpec() is not { } spec || CommandBuilder.Validate(spec) is not null)
        {
            return;
        }

        var args = CommandBuilder.Build(spec);
        var settings = Watchdog();

        // libcaca draws into the console of ffmpeg: give it one. Every other output runs hidden.
        var supervisor = new JobSupervisor { ShowWindow = spec.Format == "caca" };
        supervisor.ChangePriority(PriorityClass);
        supervisor.Progress += p => Dispatcher.UIThread.Post(() => ShowProgress(p));
        supervisor.LogLine += line => Dispatcher.UIThread.Post(() => AppendLog(line));
        supervisor.StateChanged += e => Dispatcher.UIThread.Post(() => OnSupervisorEvent(e));
        _supervisor = supervisor;
        _lastErrorLine = string.Empty;
        Log.Clear();
        AppendLog(CommandPreview);
        ProgressText = "Starting…";
        ProgressPercent = 0;
        RestartCount = 0;
        _runDuration = PlannedDuration();
        HasKnownDuration = _runDuration is not null;
        OnRunStarted();
        IsRunning = true;
        try
        {
            var ffmpeg = _schema.FfmpegPath;
            await Task.Run(() => supervisor.RunAsync(ffmpeg, args, settings));
        }
        catch (Exception ex)
        {
            State = "Failed";
            RunStatus = "Could not start ffmpeg: " + ex.Message;
        }
        finally
        {
            IsRunning = false;
            _supervisor = null;
            OnRunEnded();
        }
    }

    /// <summary>Stop, then start again with the current settings.</summary>
    [RelayCommand(CanExecute = nameof(CanStop))]
    private async Task RestartAsync()
    {
        await StopAsync();
        while (IsRunning)
        {
            await Task.Delay(50);
        }

        if (StartCommand.CanExecute(null))
        {
            _ = StartCommand.ExecuteAsync(null);
        }
    }

    private bool CanStop() => IsRunning;

    [RelayCommand(CanExecute = nameof(CanStop))]
    private async Task StopAsync()
    {
        if (_supervisor is { } supervisor)
        {
            RunStatus = "Stopping…";
            await supervisor.StopAsync();
        }
    }

    private void OnSupervisorEvent(SupervisorEvent e)
    {
        State = e.State.ToString();
        RestartCount = e.Restarts;
        if (e.State == SupervisorState.Running)
        {
            OnStateRunning();
        }

        RunStatus = e.State == SupervisorState.Failed && e.ExitCode is not null && _lastErrorLine.Length > 0
            ? $"{e.Message}  Last error: {_lastErrorLine}"
            : e.Message;
        AppendLog("[MagicFF] " + e.Message);
    }

    private void UpdateSummary(JobSpec? spec)
    {
        string source = SelectedSourceKind.Value switch
        {
            "generator" => "Test signal" + (HasVideoGenerator ? $" {SelectedVideoGenerator!.Value}" : string.Empty)
                           + (SelectedAudioGenerator?.Value is { Length: > 0 } a ? $" + {a}" : string.Empty),
            "capture" => IsWindowCapture ? $"Window “{SelectedWindow?.Label}”" : SelectedMonitor?.Label.Split(" — ")[0] ?? "Screen",
            _ => Input.Trim().Length == 0 ? "(no source)" : ShortName(Input.Trim().Trim('"')),
        };
        var target = Target.Trim().Length == 0 ? "(no destination)" : ShortName(Target.Trim().Trim('"'));
        var format = spec?.Format is { } f ? f switch
        {
            "libndi_newtek" => "NDI",
            "decklink" => "DeckLink",
            _ => f,
        } : null;
        Summary = $"{source}  →  {(format is null ? string.Empty : format + " ")}{target}";

        SourceReady = SelectedSourceKind.Value switch
        {
            "file" => Input.Trim().Length > 0,
            "capture" => !(IsWindowCapture && SelectedWindow is null),
            _ => HasVideoGenerator || !string.IsNullOrEmpty(SelectedAudioGenerator?.Value),
        };
        OutputReady = Target.Trim().Length > 0;

        SourceSummary = SelectedSourceKind.Value switch
        {
            "generator" => string.Join("  ·  ", new[]
            {
                HasVideoGenerator ? $"{SelectedVideoGenerator!.Value} {GeneratorSize.Value} @ {GeneratorRate.Value} fps" : "no picture",
                SelectedAudioGenerator?.Value is { Length: > 0 } tone ? tone : "no sound",
                Caption.Trim().Length > 0 ? $"“{Caption.Trim()}”" : null,
            }.Where(x => x is not null)),
            "capture" => $"{source}  ·  {CaptureRate.Value} fps  ·  {(SelectedCaptureAudio?.Value is { Length: > 0 } ? SelectedCaptureAudio.Label : "no sound")}",
            _ => Input.Trim().Length == 0 ? "No source yet"
                : SourceStreams.Count > 0 ? $"{source}  ·  {SourceStreams.Count(s => s.IsSelected)} of {SourceStreams.Count} tracks"
                : source,
        };
        OutputSummary = $"{SelectedDestinationKind.Label}  ·  {(format ?? "format from the name")}  ·  {target}";
        VideoSummary = StreamSummary(SelectedVideoMode, SelectedVideoEncoder,
            CanPickPixelFormat ? [SelectedResolution.Label, SelectedFrameRate.Label + " fps", VideoBitrate.Trim()] : []);
        AudioSummary = StreamSummary(SelectedAudioMode, SelectedAudioEncoder,
            IsAudioProcessed ? [SelectedSampleRate.Label, SelectedChannels.Label, AudioBitrate.Trim()] : []);
        WatchdogSummary = !IsWatchdogOn
            ? "Off: ffmpeg runs once"
            : $"{SelectedRestartPolicy.Label}: restart after {RestartDelay.Trim()} s"
              + (MaxRestarts.Trim().Length > 0 ? $", at most {MaxRestarts.Trim()} times" : ", no limit")
              + (StallSeconds.Trim() is { Length: > 0 } stall && stall != "0" ? $", hung after {stall} s" : string.Empty);
        WatchdogSummary += (AutoStart ? "  ·  starts with MagicFF" : string.Empty)
            + (PriorityClass == System.Diagnostics.ProcessPriorityClass.AboveNormal ? "  ·  priority above normal" : string.Empty);
    }

    private static string StreamSummary(ChoiceItem mode, ChoiceItem? encoder, IEnumerable<string> details)
    {
        var parts = new List<string> { mode.Value == nameof(StreamMode.Encode) && encoder is not null ? encoder.Value : mode.Label };
        parts.AddRange(details.Where(d => d.Length > 0 && !d.StartsWith("Same as source", StringComparison.Ordinal)));
        return string.Join("  ·  ", parts);
    }

    private static string ShortName(string text)
    {
        if (text.Contains("://", StringComparison.Ordinal))
        {
            return text.Length > 48 ? text[..45] + "…" : text;
        }

        var name = System.IO.Path.GetFileName(text);
        return name.Length > 0 ? name : text;
    }
}
