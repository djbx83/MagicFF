using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Avalonia;
using CommunityToolkit.Mvvm.ComponentModel;
using MagicFF.Core.Jobs;

namespace MagicFF.App.ViewModels;

/// <summary>Live figures of the running ffmpeg, for the dashboard and the worker page.</summary>
public sealed partial class JobViewModel
{
    private const int HistoryLength = 120; // ffmpeg reports about twice a second: one minute
    private const double SparkWidth = 240;
    private const double SparkHeight = 36;
    private readonly Queue<double> _fpsHistory = new();
    private readonly Queue<(DateTime At, long Frame, TimeSpan? OutTime)> _frameSamples = new();
    private DateTime _lastProgressAt;
    private DateTime? _runningSince;
    private string _runningCommand = string.Empty;

    /// <summary>Frames per second over the last second: a freeze shows at once (ffmpeg's own figure is an average since the start).</summary>
    [ObservableProperty]
    public partial string MetricFps { get; set; } = "—";

    /// <summary>ffmpeg's average since the start of this run.</summary>
    [ObservableProperty]
    public partial string MetricFpsAverage { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string MetricSpeed { get; set; } = "—";

    [ObservableProperty]
    public partial string MetricBitrate { get; set; } = "—";

    [ObservableProperty]
    public partial string MetricTime { get; set; } = "—";

    [ObservableProperty]
    public partial string MetricFrames { get; set; } = "—";

    /// <summary>"duplicated / dropped" frames since the start of this run.</summary>
    [ObservableProperty]
    public partial string MetricDrops { get; set; } = "—";

    [ObservableProperty]
    public partial bool HasDrops { get; set; }

    [ObservableProperty]
    public partial string Uptime { get; set; } = "—";

    /// <summary>The run message, unless it only repeats the state ("Running").</summary>
    public string StatusDetail => string.Equals(RunStatus.Trim().TrimEnd('.'), State, StringComparison.OrdinalIgnoreCase) ? string.Empty : RunStatus;

    partial void OnRunStatusChanged(string value) => OnPropertyChanged(nameof(StatusDetail));

    partial void OnStateChanged(string value) => OnPropertyChanged(nameof(StatusDetail));

    /// <summary>The fps of the last minute, as points of a small line chart.</summary>
    [ObservableProperty]
    public partial IList<Point> FpsPoints { get; set; } = [];

    [ObservableProperty]
    public partial string FpsRange { get; set; } = string.Empty;

    /// <summary>Settings changed while running: they apply at the next (re)start.</summary>
    [ObservableProperty]
    public partial bool HasPendingChanges { get; set; }

    // One line per section, shown on the folded sections of the worker page.
    [ObservableProperty]
    public partial string SourceSummary { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string OutputSummary { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string VideoSummary { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string AudioSummary { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string WatchdogSummary { get; set; } = string.Empty;

    /// <summary>The source is filled in enough to go on (wizard).</summary>
    [ObservableProperty]
    public partial bool SourceReady { get; set; }

    /// <summary>The destination is filled in enough to go on (wizard).</summary>
    [ObservableProperty]
    public partial bool OutputReady { get; set; }

    /// <summary>Called every second by the main window: running time.</summary>
    public void Tick()
    {
        Uptime = _runningSince is { } since && IsRunning ? FormatSpan(DateTime.UtcNow - since) : "—";

        // ffmpeg reports twice a second while it works: silence for two seconds means nothing is coming out.
        if (IsRunning && _frameSamples.Count > 0 && (DateTime.UtcNow - _lastProgressAt).TotalSeconds > 2)
        {
            MetricFps = "0";
            MetricSpeed = "0.00x";
            AddToHistory(0);
        }

        RefreshPreview();
    }

    private void OnRunStarted()
    {
        _runningCommand = CommandPreview;
        HasPendingChanges = false;
        ResetMetrics();
        PreparePreview();
    }

    private void OnRunEnded()
    {
        _runningSince = null;
        HasPendingChanges = false;
        MetricFps = MetricSpeed = MetricBitrate = "—";
        MetricFpsAverage = string.Empty;
        _frameSamples.Clear();
        FpsPoints = [];
        FpsRange = string.Empty;
        ClearPreview();
        Tick();
    }

    private void OnStateRunning()
    {
        // A restart starts a new ffmpeg: its counters begin again.
        _runningSince ??= DateTime.UtcNow;
        _fpsHistory.Clear();
        _frameSamples.Clear();
    }

    private void ResetMetrics()
    {
        _fpsHistory.Clear();
        _frameSamples.Clear();
        MetricFpsAverage = string.Empty;
        _runningSince = null;
        MetricFps = MetricSpeed = MetricBitrate = MetricTime = MetricFrames = MetricDrops = "—";
        HasDrops = false;
        FpsPoints = [];
        FpsRange = string.Empty;
    }

    private void UpdateMetrics(JobProgress p)
    {
        _lastProgressAt = DateTime.UtcNow;
        double? recentSpeed = null;
        if (p.Frame is { } frames && RecentRates(frames, p.OutTime) is var (fps, speed))
        {
            MetricFps = fps.ToString("0.#", CultureInfo.InvariantCulture);
            AddToHistory(fps);
            recentSpeed = speed;
        }

        // ffmpeg reports 0 until it has a rate to show.
        MetricFpsAverage = p.Fps is { } average && average > 0
            ? "avg " + average.ToString("0.#", CultureInfo.InvariantCulture)
            : string.Empty;

        // Like the fps, the speed over the last second; ffmpeg's own figure is an average since the start.
        MetricSpeed = recentSpeed is { } recent
            ? recent.ToString(recent >= 10 ? "0.#" : "0.00", CultureInfo.InvariantCulture) + "x"
            : p.Speed is { Length: > 0 } speedText && speedText != "N/A" ? speedText.Trim() : "—";
        MetricBitrate = p.Bitrate is { Length: > 0 } rate && rate != "N/A" ? rate.Replace("kbits/s", " kbit/s", StringComparison.Ordinal).Trim() : "—";
        MetricTime = p.OutTime is { } t ? FormatSpan(t) : "—";
        MetricFrames = p.Frame is { } frame ? frame.ToString("N0", CultureInfo.CurrentCulture) : "—";
        var dup = p.DuplicatedFrames ?? 0;
        var drop = p.DroppedFrames ?? 0;
        MetricDrops = $"{dup.ToString("N0", CultureInfo.CurrentCulture)} / {drop.ToString("N0", CultureInfo.CurrentCulture)}";
        HasDrops = dup > 0 || drop > 0;
    }

    /// <summary>
    /// Frames per second and speed (seconds of output per second) over the last second or so, from the frame numbers
    /// and output times of the reports and the time they arrived. Null until there is a second of reports, or before
    /// the first frame (ffmpeg is still opening its input); the speed is null when ffmpeg gives no output time.
    /// </summary>
    private (double Fps, double? Speed)? RecentRates(long frame, TimeSpan? outTime)
    {
        var now = DateTime.UtcNow;
        if (_frameSamples.Count > 0 && frame < _frameSamples.Last().Frame)
        {
            _frameSamples.Clear(); // a new ffmpeg (restart) counts from zero
        }

        if (frame == 0)
        {
            return null;
        }

        _frameSamples.Enqueue((now, frame, outTime));

        // Keep the newest report that is at least a second old, and everything after it.
        while (_frameSamples.Count > 1 && (now - _frameSamples.ElementAt(1).At).TotalSeconds >= 1)
        {
            _frameSamples.Dequeue();
        }

        var (at, first, firstTime) = _frameSamples.Peek();
        var span = (now - at).TotalSeconds;
        if (span < 0.9)
        {
            return null;
        }

        double? speed = outTime is { } t && firstTime is { } t0 ? Math.Max(0, (t - t0).TotalSeconds / span) : null;
        return (Math.Max(0, (frame - first) / span), speed);
    }

    private void AddToHistory(double fps)
    {
        _fpsHistory.Enqueue(fps);
        while (_fpsHistory.Count > HistoryLength)
        {
            _fpsHistory.Dequeue();
        }

        UpdateSparkline();
    }

    private void UpdateSparkline()
    {
        var values = _fpsHistory.ToArray();
        if (values.Length < 2)
        {
            FpsPoints = [];
            return;
        }

        var max = values.Max();
        var min = values.Min();
        var top = Math.Max(max * 1.05, 1);
        var step = SparkWidth / (HistoryLength - 1);
        var offset = (HistoryLength - values.Length) * step; // newest at the right edge
        FpsPoints = values
            .Select((v, i) => new Point(offset + i * step, SparkHeight - v / top * SparkHeight))
            .ToList();
        FpsRange = $"{min.ToString("0.#", CultureInfo.InvariantCulture)}–{max.ToString("0.#", CultureInfo.InvariantCulture)} fps, last minute";
    }

    private void UpdatePendingChanges() =>
        HasPendingChanges = IsRunning && _runningCommand.Length > 0 && CommandPreview != _runningCommand;

    private static string FormatSpan(TimeSpan t) =>
        t.TotalHours >= 24 ? $"{(int)t.TotalDays}d {t.Hours}h {t.Minutes:00}m"
        : t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}"
        : $"{t.Minutes:00}:{t.Seconds:00}";
}
