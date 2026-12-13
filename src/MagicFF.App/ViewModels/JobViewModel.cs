using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MagicFF.Core.Introspection;
using MagicFF.Core.Jobs;
using MagicFF.Core.Model;

namespace MagicFF.App.ViewModels;

/// <summary>The main screen: source → destination → video/audio → start.</summary>
public sealed partial class JobViewModel : ViewModelBase
{
    private const int MaxLogLines = 2000;
    private readonly FfmpegLocator _locator;
    private readonly MediaProber _mediaProber;
    private FfmpegSchema? _schema;
    private JobRunner? _runner;
    private CancellationTokenSource? _probeCts;
    private MediaInfo? _media;
    private string? _ffprobePath;
    private bool _stopRequested;
    private string _lastErrorLine = string.Empty;
    private IReadOnlyList<ChoiceItem> _allPixelFormats = [];
    private ChoiceItem? _autoFormat;

    public JobViewModel(ProcessRunner processRunner)
    {
        _locator = new FfmpegLocator(processRunner);
        _mediaProber = new MediaProber(processRunner);
        VideoOptions = new OptionEditorViewModel("Video encoder", Rebuild);
        AudioOptions = new OptionEditorViewModel("Audio encoder", Rebuild);
        FormatOptions = new OptionEditorViewModel("Output format", Rebuild);
        SelectedDestinationKind = DestinationKinds[0];
        SelectedVideoMode = StreamModes[0];
        SelectedAudioMode = StreamModes[0];
    }

    public IReadOnlyList<ChoiceItem> DestinationKinds { get; } =
    [
        new(nameof(DestinationKind.File), "File"),
        new(nameof(DestinationKind.Network), "Network stream (SRT, RTMP, UDP, RTP…)"),
        new(nameof(DestinationKind.Device), "Live output device (NDI, DeckLink…)"),
    ];

    public IReadOnlyList<ChoiceItem> StreamModes { get; } =
    [
        new(nameof(StreamMode.Auto), "Automatic (format default)"),
        new(nameof(StreamMode.Copy), "Copy, no re-encoding"),
        new(nameof(StreamMode.Encode), "Re-encode with…"),
        new(nameof(StreamMode.Disabled), "Remove"),
    ];

    public OptionEditorViewModel VideoOptions { get; }

    public OptionEditorViewModel AudioOptions { get; }

    public OptionEditorViewModel FormatOptions { get; }

    public ObservableCollection<string> Log { get; } = [];

    // ---------- source

    [ObservableProperty]
    public partial string Input { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool ReadAtNativeRate { get; set; }

    [ObservableProperty]
    public partial string SourceInfo { get; set; } = "Paste a URL (HLS, SRT, RTMP…) or choose a file.";

    [ObservableProperty]
    public partial IReadOnlyList<string> SourceStreams { get; set; } = [];

    [ObservableProperty]
    public partial bool IsProbing { get; set; }

    // ---------- destination

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsFileDestination))]
    public partial ChoiceItem SelectedDestinationKind { get; set; }

    public bool IsFileDestination => Kind == DestinationKind.File;

    [ObservableProperty]
    public partial string Target { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string TargetLabel { get; set; } = "Output file";

    [ObservableProperty]
    public partial string TargetPlaceholder { get; set; } = string.Empty;

    [ObservableProperty]
    public partial IReadOnlyList<ChoiceItem> Formats { get; set; } = [];

    [ObservableProperty]
    public partial ChoiceItem? SelectedFormat { get; set; }

    // ---------- video

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsVideoEncode), nameof(CanPickPixelFormat))]
    public partial ChoiceItem SelectedVideoMode { get; set; }

    public bool IsVideoEncode => SelectedVideoMode.Value == nameof(StreamMode.Encode);

    public bool CanPickPixelFormat => SelectedVideoMode.Value is nameof(StreamMode.Encode) or nameof(StreamMode.Auto);

    [ObservableProperty]
    public partial IReadOnlyList<ChoiceItem> VideoEncoders { get; set; } = [];

    [ObservableProperty]
    public partial ChoiceItem? SelectedVideoEncoder { get; set; }

    [ObservableProperty]
    public partial IReadOnlyList<ChoiceItem> PixelFormats { get; set; } = [];

    [ObservableProperty]
    public partial ChoiceItem? SelectedPixelFormat { get; set; }

    // ---------- audio

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAudioEncode))]
    public partial ChoiceItem SelectedAudioMode { get; set; }

    public bool IsAudioEncode => SelectedAudioMode.Value == nameof(StreamMode.Encode);

    [ObservableProperty]
    public partial IReadOnlyList<ChoiceItem> AudioEncoders { get; set; } = [];

    [ObservableProperty]
    public partial ChoiceItem? SelectedAudioEncoder { get; set; }

    // ---------- command and run

    [ObservableProperty]
    public partial string CommandPreview { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasProblem))]
    [NotifyCanExecuteChangedFor(nameof(StartCommand))]
    public partial string Problem { get; set; } = "Load an ffmpeg build first.";

    public bool HasProblem => Problem.Length > 0;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(StartCommand), nameof(StopCommand))]
    public partial bool IsRunning { get; set; }

    [ObservableProperty]
    public partial string ProgressText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial double ProgressPercent { get; set; }

    [ObservableProperty]
    public partial bool HasKnownDuration { get; set; }

    [ObservableProperty]
    public partial string RunStatus { get; set; } = string.Empty;

    private DestinationKind Kind => Enum.Parse<DestinationKind>(SelectedDestinationKind.Value);

    /// <summary>Called when a (new) ffmpeg build is loaded.</summary>
    public void SetSchema(FfmpegSchema schema)
    {
        _schema = schema;
        _ffprobePath = null;
        var components = schema.Catalog.Components;

        VideoEncoders = Choices(components.Where(c => c.Kind == ComponentKind.Encoder && c.Flags.Contains("Video")));
        AudioEncoders = Choices(components.Where(c => c.Kind == ComponentKind.Encoder && c.Flags.Contains("Audio")));
        _allPixelFormats =
        [
            new ChoiceItem(string.Empty, "Automatic"),
            .. components
                .Where(c => c.Kind == ComponentKind.PixelFormat && c.Flags.Any(f => f.Contains("Output", StringComparison.Ordinal)))
                .OrderBy(c => c.Name, StringComparer.Ordinal)
                .Select(c => new ChoiceItem(c.Name, c.Name)),
        ];
        PixelFormats = _allPixelFormats;
        SelectedPixelFormat = PixelFormats[0];
        SelectedVideoEncoder = null;
        SelectedAudioEncoder = null;
        RefreshFormats();
        Rebuild();
        if (Input.Trim().Length > 0)
        {
            _ = ProbeAsync();
        }
    }

    // ---------- reactions

    partial void OnInputChanged(string value)
    {
        Rebuild();
        ScheduleProbe();
    }

    partial void OnReadAtNativeRateChanged(bool value) => Rebuild();

    partial void OnSelectedDestinationKindChanged(ChoiceItem value)
    {
        RefreshFormats();
        UpdateNativeRateSuggestion();
        Rebuild();
    }

    partial void OnTargetChanged(string value)
    {
        if (Kind == DestinationKind.Network && SelectedFormat == _autoFormat && _schema is not null)
        {
            var muxers = _schema.Catalog.Components.Where(c => c.Kind == ComponentKind.Muxer).Select(c => c.Name).ToHashSet();
            var suggestion = DestinationDefaults.SuggestFormat(value.Trim(), muxers);
            if (suggestion is not null)
            {
                SelectedFormat = Formats.FirstOrDefault(f => f.Value == suggestion) ?? SelectedFormat;
            }
        }

        Rebuild();
    }

    partial void OnSelectedFormatChanged(ChoiceItem? value)
    {
        var muxer = string.IsNullOrEmpty(value?.Value) ? null : value!.Value;
        if (Kind == DestinationKind.Device)
        {
            TargetPlaceholder = DestinationDefaults.TargetHint(muxer);
            var pixFmt = DestinationDefaults.SuggestPixelFormat(muxer);
            if (pixFmt is not null && string.IsNullOrEmpty(SelectedPixelFormat?.Value))
            {
                SelectedPixelFormat = PixelFormats.FirstOrDefault(p => p.Value == pixFmt) ?? SelectedPixelFormat;
            }
        }

        if (muxer is null)
        {
            FormatOptions.Clear();
        }
        else
        {
            _ = LoadOptionsAsync(ComponentKind.Muxer, muxer, FormatOptions);
        }

        Rebuild();
    }

    partial void OnSelectedVideoModeChanged(ChoiceItem value) => Rebuild();

    partial void OnSelectedAudioModeChanged(ChoiceItem value) => Rebuild();

    partial void OnSelectedPixelFormatChanged(ChoiceItem? value) => Rebuild();

    partial void OnSelectedVideoEncoderChanged(ChoiceItem? value)
    {
        if (value is null)
        {
            VideoOptions.Clear();
            PixelFormats = _allPixelFormats;
        }
        else
        {
            _ = LoadOptionsAsync(ComponentKind.Encoder, value.Value, VideoOptions);
        }

        Rebuild();
    }

    partial void OnSelectedAudioEncoderChanged(ChoiceItem? value)
    {
        if (value is null)
        {
            AudioOptions.Clear();
        }
        else
        {
            _ = LoadOptionsAsync(ComponentKind.Encoder, value.Value, AudioOptions);
        }

        Rebuild();
    }

    // ---------- commands

    [RelayCommand]
    private Task ProbeAsync() => ProbeCoreAsync(delay: TimeSpan.Zero);

    private bool CanStart() => !IsRunning && !HasProblem;

    [RelayCommand(CanExecute = nameof(CanStart))]
    private async Task StartAsync()
    {
        if (_schema is null || BuildSpec() is not { } spec || CommandBuilder.Validate(spec) is not null)
        {
            return;
        }

        var args = CommandBuilder.Build(spec);
        var runner = new JobRunner();
        runner.Progress += p => Dispatcher.UIThread.Post(() => ShowProgress(p));
        runner.LogLine += line => Dispatcher.UIThread.Post(() => AppendLog(line));
        _runner = runner;
        _stopRequested = false;
        _lastErrorLine = string.Empty;
        Log.Clear();
        AppendLog(CommandPreview);
        ProgressText = "Starting…";
        ProgressPercent = 0;
        HasKnownDuration = _media?.Duration is not null;
        RunStatus = "Running";
        IsRunning = true;
        try
        {
            var ffmpeg = _schema.FfmpegPath;
            var exitCode = await Task.Run(() => runner.RunAsync(ffmpeg, args));
            RunStatus = _stopRequested ? "Stopped."
                : exitCode == 0 ? "Finished."
                : $"ffmpeg stopped with an error (exit code {exitCode}). {_lastErrorLine}";
        }
        catch (Exception ex)
        {
            RunStatus = "Could not start ffmpeg: " + ex.Message;
        }
        finally
        {
            IsRunning = false;
            _runner = null;
        }
    }

    private bool CanStop() => IsRunning;

    [RelayCommand(CanExecute = nameof(CanStop))]
    private async Task StopAsync()
    {
        if (_runner is { } runner)
        {
            _stopRequested = true;
            RunStatus = "Stopping…";
            await runner.StopAsync();
        }
    }

    // ---------- helpers

    private static IReadOnlyList<ChoiceItem> Choices(IEnumerable<Component> components) =>
        components
            .OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase)
            .Select(c => new ChoiceItem(c.Name, c.Description.Length > 0 ? $"{c.Name} — {c.Description}" : c.Name))
            .ToArray();

    private void RefreshFormats()
    {
        if (_schema is null)
        {
            return;
        }

        var muxers = _schema.Catalog.Components.Where(c => c.Kind == ComponentKind.Muxer).ToArray();
        var devices = muxers.Where(c => c.Flags.Contains("Is a device")).ToArray();
        var kind = Kind;
        switch (kind)
        {
            case DestinationKind.File:
                _autoFormat = new ChoiceItem(string.Empty, "Automatic (from the file extension)");
                Formats = [_autoFormat, .. Choices(muxers.Except(devices))];
                TargetLabel = "Output file";
                TargetPlaceholder = "e.g. C:\\Video\\output.mp4";
                break;
            case DestinationKind.Network:
                _autoFormat = new ChoiceItem(string.Empty, "Choose (suggested from the URL)");
                Formats = [_autoFormat, .. Choices(muxers.Except(devices))];
                TargetLabel = "Destination URL";
                TargetPlaceholder = "e.g. srt://192.168.1.10:9000  rtmp://server/live/key  udp://239.0.0.1:1234";
                break;
            default:
                _autoFormat = null;
                Formats = Choices(devices);
                TargetLabel = "Output name";
                break;
        }

        SelectedFormat = kind == DestinationKind.Device
            ? Formats.FirstOrDefault(f => f.Value == "libndi_newtek") ?? Formats.FirstOrDefault()
            : _autoFormat;
        if (kind == DestinationKind.Network)
        {
            OnTargetChanged(Target);
        }
    }

    private void UpdateNativeRateSuggestion()
    {
        // Sending a file (finite duration) live must be paced at real time; live sources pace themselves.
        ReadAtNativeRate = Kind != DestinationKind.File && _media?.Duration is not null;
    }

    private JobSpec? BuildSpec()
    {
        if (_schema is null)
        {
            return null;
        }

        var videoMode = Enum.Parse<StreamMode>(SelectedVideoMode.Value);
        var audioMode = Enum.Parse<StreamMode>(SelectedAudioMode.Value);
        return new JobSpec
        {
            Input = Input.Trim().Trim('"'),
            ReadAtNativeRate = ReadAtNativeRate,
            DestinationKind = Kind,
            Target = Target.Trim().Trim('"'),
            Format = string.IsNullOrEmpty(SelectedFormat?.Value) ? null : SelectedFormat.Value,
            FormatOptions = FormatOptions.GetValues(),
            VideoMode = videoMode,
            VideoEncoder = SelectedVideoEncoder?.Value,
            PixelFormat = string.IsNullOrEmpty(SelectedPixelFormat?.Value) ? null : SelectedPixelFormat.Value,
            VideoOptions = videoMode == StreamMode.Encode ? VideoOptions.GetValues() : new Dictionary<string, string>(),
            AudioMode = audioMode,
            AudioEncoder = SelectedAudioEncoder?.Value,
            AudioOptions = audioMode == StreamMode.Encode ? AudioOptions.GetValues() : new Dictionary<string, string>(),
        };
    }

    private void Rebuild()
    {
        if (BuildSpec() is not { } spec || _schema is null)
        {
            Problem = "Load an ffmpeg build first.";
            CommandPreview = string.Empty;
            return;
        }

        Problem = CommandBuilder.Validate(spec) ?? string.Empty;
        CommandPreview = CommandBuilder.ToDisplayString(_schema.FfmpegPath, CommandBuilder.Build(spec));
    }

    private async Task LoadOptionsAsync(ComponentKind kind, string name, OptionEditorViewModel editor)
    {
        if (_schema is null)
        {
            return;
        }

        editor.Clear("Loading options…");
        try
        {
            var schema = _schema;
            var component = schema.Catalog.Components.First(c => c.Kind == kind && c.Name == name);
            var detail = await Task.Run(() => schema.GetDetailAsync(component));
            if (editor == VideoOptions && SelectedVideoEncoder?.Value != name
                || editor == AudioOptions && SelectedAudioEncoder?.Value != name
                || editor == FormatOptions && SelectedFormat?.Value != name)
            {
                return; // Selection changed meanwhile.
            }

            editor.Load(name, detail);
            if (editor == VideoOptions)
            {
                RestrictPixelFormats(detail.Capabilities.Get("Supported pixel formats"));
            }
        }
        catch (Exception ex)
        {
            editor.Clear("Could not read the options: " + ex.Message);
        }
    }

    private void RestrictPixelFormats(IReadOnlyList<string> supported)
    {
        var current = SelectedPixelFormat?.Value;
        PixelFormats = supported.Count == 0
            ? _allPixelFormats
            : [_allPixelFormats[0], .. supported.Distinct().Select(p => new ChoiceItem(p, p))];
        SelectedPixelFormat = PixelFormats.FirstOrDefault(p => p.Value == current) ?? PixelFormats[0];
    }

    private void ScheduleProbe()
    {
        _probeCts?.Cancel();
        if (Input.Trim().Length > 0)
        {
            _ = ProbeCoreAsync(TimeSpan.FromMilliseconds(900));
        }
    }

    private async Task ProbeCoreAsync(TimeSpan delay)
    {
        _probeCts?.Cancel();
        var cts = new CancellationTokenSource();
        _probeCts = cts;
        var input = Input.Trim().Trim('"');
        if (input.Length == 0 || _schema is null)
        {
            return;
        }

        try
        {
            if (delay > TimeSpan.Zero)
            {
                await Task.Delay(delay, cts.Token);
            }

            IsProbing = true;
            SourceInfo = "Analysing the source…";
            SourceStreams = [];
            _ffprobePath ??= await FindFfprobeAsync(_schema.FfmpegPath);
            if (_ffprobePath is null)
            {
                SourceInfo = "ffprobe not found next to ffmpeg: the source cannot be analysed (you can still start).";
                return;
            }

            var probePath = _ffprobePath;
            var media = await Task.Run(() => _mediaProber.ProbeAsync(probePath, input, cts.Token), cts.Token);
            if (cts.IsCancellationRequested)
            {
                return;
            }

            _media = media;
            SourceInfo = $"{media.FormatLongName} ({media.FormatName}) · " +
                         (media.Duration is { } d ? $"duration {d:hh\\:mm\\:ss}" : "live / unknown duration");
            SourceStreams = media.Streams.Select(s => s.Summary).ToArray();
            UpdateNativeRateSuggestion();
        }
        catch (OperationCanceledException)
        {
            // Superseded by a newer input.
        }
        catch (Exception ex)
        {
            if (!cts.IsCancellationRequested)
            {
                _media = null;
                SourceInfo = "Cannot read the source: " + FirstLine(ex.Message);
            }
        }
        finally
        {
            if (_probeCts == cts)
            {
                IsProbing = false;
            }
        }
    }

    private async Task<string?> FindFfprobeAsync(string ffmpegPath)
    {
        var sibling = Path.Combine(Path.GetDirectoryName(ffmpegPath) ?? string.Empty, FfmpegLocator.ExecutableName("ffprobe"));
        var located = await _locator.ValidateAsync("ffprobe", sibling, LocatorSource.Configured)
                      ?? await _locator.LocateAsync("ffprobe", null);
        return located?.Path;
    }

    private void ShowProgress(JobProgress p)
    {
        var parts = new List<string>();
        if (p.OutTime is { } t)
        {
            parts.Add(t.ToString(@"hh\:mm\:ss\.f", CultureInfo.InvariantCulture));
        }

        if (p.Fps is { } fps)
        {
            parts.Add($"{fps.ToString("0.#", CultureInfo.InvariantCulture)} fps");
        }

        if (p.Speed.Length > 0 && p.Speed != "N/A")
        {
            parts.Add($"speed {p.Speed}");
        }

        if (p.Bitrate.Length > 0 && p.Bitrate != "N/A")
        {
            parts.Add(p.Bitrate);
        }

        if (p.Frame is { } frame)
        {
            parts.Add($"frame {frame}");
        }

        ProgressText = string.Join("  ·  ", parts);
        if (_media?.Duration is { TotalSeconds: > 0 } duration && p.OutTime is { } done)
        {
            ProgressPercent = Math.Clamp(done.TotalSeconds / duration.TotalSeconds * 100, 0, 100);
        }
    }

    private void AppendLog(string line)
    {
        if (line.Contains("error", StringComparison.OrdinalIgnoreCase) || line.Contains("failed", StringComparison.OrdinalIgnoreCase)
            || line.Contains("Invalid", StringComparison.Ordinal))
        {
            _lastErrorLine = line.Trim();
        }

        Log.Add(line);
        while (Log.Count > MaxLogLines)
        {
            Log.RemoveAt(0);
        }
    }

    private static string FirstLine(string text) =>
        text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault() ?? text;
}
