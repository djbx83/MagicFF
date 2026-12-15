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
    private readonly ProcessRunner _processRunner;
    private readonly Services.PresetStore _presets = new();
    private FfmpegSchema? _schema;
    private CancellationTokenSource? _probeCts;
    private MediaInfo? _media;
    private TimeSpan? _runDuration;
    private string? _ffprobePath;
    private string _lastErrorLine = string.Empty;
    private IReadOnlyList<ChoiceItem> _allPixelFormats = [];
    private ChoiceItem? _autoFormat;

    public JobViewModel(ProcessRunner processRunner)
    {
        _locator = new FfmpegLocator(processRunner);
        _mediaProber = new MediaProber(processRunner);
        _processRunner = processRunner;
        VideoOptions = new OptionEditorViewModel("Video encoder", Rebuild);
        AudioOptions = new OptionEditorViewModel("Audio encoder", Rebuild);
        FormatOptions = new OptionEditorViewModel("Output format", Rebuild);
        GeneratorVideoOptions = new OptionEditorViewModel("Pattern", Rebuild);
        GeneratorAudioOptions = new OptionEditorViewModel("Signal", Rebuild);
        SelectedSourceKind = SourceKinds[0];
        GeneratorSize = GeneratorSizes.First(r => r.Value == "1920x1080");
        GeneratorRate = GeneratorRates.First(r => r.Value == "25");
        SelectedCaptureMode = CaptureModes[0];
        SelectedRestartPolicy = RestartPolicies[0];
        SelectedPriority = Priorities[0];
        CaptureRate = GeneratorRates.First(r => r.Value == "30");
        SelectedCaptureAudio = CaptureAudioDevices[0];
        ReloadPresetNames();
        SelectedDestinationKind = DestinationKinds[0];
        SelectedVideoMode = StreamModes[0];
        SelectedAudioMode = StreamModes[0];
        SelectedResolution = Resolutions[0];
        SelectedFit = FitModes[0];
        SelectedFrameRate = FrameRates[0];
        SelectedSampleRate = SampleRates[0];
        SelectedChannels = ChannelChoices[0];
        PresetsChanged += OnPresetsChanged;
    }

    private static readonly HashSet<string> SettingProperties = new(StringComparer.Ordinal)
    {
        nameof(SelectedResolution), nameof(CustomWidth), nameof(CustomHeight), nameof(SelectedFit),
        nameof(SelectedFrameRate), nameof(CustomFrameRate), nameof(Deinterlace), nameof(VideoBitrate),
        nameof(SelectedSampleRate), nameof(SelectedChannels), nameof(AudioBitrate),
        nameof(SelectedCaptureMode), nameof(SelectedMonitor), nameof(SelectedWindow), nameof(CaptureRate),
        nameof(CaptureCursor), nameof(SelectedCaptureAudio), nameof(Target), nameof(Input),
        nameof(Duration), nameof(GeneratorSize), nameof(GeneratorRate), nameof(Caption), nameof(ShowTimecode), nameof(ShowClock),
        nameof(SelectedRestartPolicy), nameof(RestartDelay), nameof(MaxRestarts), nameof(StallSeconds), nameof(SelectedPriority), nameof(AutoStart),
        nameof(ShowPreview),
    };

    protected override void OnPropertyChanged(System.ComponentModel.PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.PropertyName is { } name && SettingProperties.Contains(name))
        {
            Rebuild();
        }
    }

    public IReadOnlyList<ChoiceItem> DestinationKinds { get; } =
    [
        new(nameof(DestinationKind.File), "File", "MP4, MKV, MOV, TS…"),
        new(nameof(DestinationKind.Network), "Network stream", "SRT, RTMP, UDP, RTP"),
        new(nameof(DestinationKind.Device), "Live output", "NDI, DeckLink, window"),
    ];

    public IReadOnlyList<ChoiceItem> StreamModes { get; } =
    [
        new(nameof(StreamMode.Auto), "Automatic", "format default"),
        new(nameof(StreamMode.Copy), "Copy", "no re-encoding"),
        new(nameof(StreamMode.Encode), "Re-encode", "choose encoder"),
        new(nameof(StreamMode.Disabled), "Off", "leave it out"),
    ];

    public OptionEditorViewModel VideoOptions { get; }

    public OptionEditorViewModel AudioOptions { get; }

    public OptionEditorViewModel FormatOptions { get; }

    public ObservableCollection<string> Log { get; } = [];

    // ---------- source

    private static readonly ChoiceItem FileSource = new("file", "File or URL", "files, HLS, SRT, RTMP, NDI");
    private static readonly ChoiceItem CaptureSource = new("capture", "Screen or window", "capture a monitor or an app");
    private static readonly ChoiceItem GeneratorSource = new("generator", "Test signal", "bars, patterns, tone");

    /// <summary>Screen capture is offered only when the build can do it (gfxcapture or gdigrab).</summary>
    [ObservableProperty]
    public partial IReadOnlyList<ChoiceItem> SourceKinds { get; set; } = [FileSource, GeneratorSource];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsGenerator), nameof(IsFileSource), nameof(IsCapture), nameof(CanPace))]
    public partial ChoiceItem SelectedSourceKind { get; set; }

    public bool IsGenerator => SelectedSourceKind.Value == GeneratorSource.Value;

    public bool IsCapture => SelectedSourceKind.Value == CaptureSource.Value;

    public bool IsFileSource => SelectedSourceKind.Value == FileSource.Value;

    /// <summary>-re makes no sense for a live capture.</summary>
    public bool CanPace => !IsCapture;

    // ---------- screen / window capture

    private bool _hasGfxCapture;
    private bool _hasGdiGrab;

    public IReadOnlyList<ChoiceItem> CaptureModes { get; } =
    [
        new("screen", "Whole screen", "one monitor"),
        new("window", "One window", "an application"),
    ];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsWindowCapture))]
    public partial ChoiceItem SelectedCaptureMode { get; set; }

    public bool IsWindowCapture => SelectedCaptureMode.Value == "window";

    [ObservableProperty]
    public partial IReadOnlyList<ChoiceItem> Monitors { get; set; } = [];

    [ObservableProperty]
    public partial ChoiceItem? SelectedMonitor { get; set; }

    [ObservableProperty]
    public partial IReadOnlyList<ChoiceItem> Windows { get; set; } = [];

    [ObservableProperty]
    public partial ChoiceItem? SelectedWindow { get; set; }

    [ObservableProperty]
    public partial ChoiceItem CaptureRate { get; set; }

    [ObservableProperty]
    public partial bool CaptureCursor { get; set; } = true;

    [ObservableProperty]
    public partial IReadOnlyList<ChoiceItem> CaptureAudioDevices { get; set; } = [new(string.Empty, "No sound")];

    [ObservableProperty]
    public partial ChoiceItem? SelectedCaptureAudio { get; set; }

    [RelayCommand]
    private void RefreshWindows()
    {
        var current = SelectedWindow?.Label;
        Windows = Services.WindowEnumerator.ListWindows()
            .Select(w => new ChoiceItem(
                w.Handle.ToString(CultureInfo.InvariantCulture), w.Title, w.ProcessName.Length > 0 ? w.ProcessName + ".exe" : string.Empty))
            .ToArray();
        SelectedWindow = Windows.FirstOrDefault(w => w.Label == current) ?? Windows.FirstOrDefault();
        var monitor = SelectedMonitor?.Value;
        Monitors = Services.WindowEnumerator.ListMonitors()
            .Select(m => new ChoiceItem(
                m.Index.ToString(CultureInfo.InvariantCulture),
                $"Screen {m.Index + 1} — {m.Width} × {m.Height}" + (m.IsPrimary ? "  (main)" : string.Empty)))
            .ToArray();
        SelectedMonitor = Monitors.FirstOrDefault(m => m.Value == monitor) ?? Monitors.FirstOrDefault();
    }

    private async Task LoadCaptureDevicesAsync(FfmpegSchema schema, bool hasDshow)
    {
        if (!hasDshow)
        {
            return;
        }

        try
        {
            var devices = await Task.Run(() => ScreenCapture.ListDshowDevicesAsync(_processRunner, schema.FfmpegPath));
            CaptureAudioDevices =
            [
                new ChoiceItem(string.Empty, "No sound"),
                .. devices.Where(d => d.Type == "audio").Select(d => new ChoiceItem(d.Name, d.Name, "DirectShow")),
            ];
            SelectedCaptureAudio = CaptureAudioDevices[0];
        }
        catch (Exception)
        {
            // No device list: capture still works without sound.
        }
    }

    /// <summary>Stop after (seconds or [HH:]MM:SS); empty runs to the end of the source (or forever).</summary>
    [ObservableProperty]
    public partial string Duration { get; set; } = string.Empty;

    // Generator: the build's source filters (|->V and |->A in "ffmpeg -filters").
    private static readonly string[] PreferredVideoGenerators =
        ["smptehdbars", "smptebars", "pal75bars", "pal100bars", "testsrc2", "testsrc", "colorchart", "colorspectrum",
         "color", "rgbtestsrc", "yuvtestsrc", "zoneplate", "gradients", "mandelbrot", "life", "qrencodesrc"];

    private static readonly string[] PreferredAudioGenerators = ["sine", "anoisesrc", "anullsrc", "aevalsrc", "flite"];

    // Size, rate and duration have their own controls; hide them (and their aliases) from the option list.
    private static readonly HashSet<string> GeneratorCommonOptions = new(StringComparer.Ordinal)
        { "size", "s", "rate", "r", "duration", "d" };

    // Starting values for a broadcast-style line-up: 1 kHz tone at 48 kHz.
    private static readonly Dictionary<string, IReadOnlyDictionary<string, string>> GeneratorPresets = new(StringComparer.Ordinal)
    {
        ["sine"] = new Dictionary<string, string> { ["frequency"] = "1000", ["sample_rate"] = "48000" },
        ["anoisesrc"] = new Dictionary<string, string> { ["sample_rate"] = "48000" },
        ["anullsrc"] = new Dictionary<string, string> { ["sample_rate"] = "48000" },
    };

    private HashSet<string> _videoGeneratorOptions = [];

    public OptionEditorViewModel GeneratorVideoOptions { get; }

    public OptionEditorViewModel GeneratorAudioOptions { get; }

    [ObservableProperty]
    public partial IReadOnlyList<ChoiceItem> VideoGenerators { get; set; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasVideoGenerator))]
    public partial ChoiceItem? SelectedVideoGenerator { get; set; }

    public bool HasVideoGenerator => !string.IsNullOrEmpty(SelectedVideoGenerator?.Value);

    [ObservableProperty]
    public partial IReadOnlyList<ChoiceItem> AudioGenerators { get; set; } = [];

    [ObservableProperty]
    public partial ChoiceItem? SelectedAudioGenerator { get; set; }

    public IReadOnlyList<ChoiceItem> GeneratorSizes => Resolutions.Where(r => r.Value.Length > 0 && r.Value != CustomValue).ToArray();

    [ObservableProperty]
    public partial ChoiceItem GeneratorSize { get; set; }

    [ObservableProperty]
    public partial bool GeneratorHasSize { get; set; }

    public IReadOnlyList<ChoiceItem> GeneratorRates => FrameRates.Where(r => r.Value.Length > 0 && r.Value != CustomValue).ToArray();

    [ObservableProperty]
    public partial ChoiceItem GeneratorRate { get; set; }

    [ObservableProperty]
    public partial bool GeneratorHasRate { get; set; }

    [ObservableProperty]
    public partial bool CanDrawText { get; set; }

    [ObservableProperty]
    public partial string Caption { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool ShowTimecode { get; set; }

    [ObservableProperty]
    public partial bool ShowClock { get; set; }

    [ObservableProperty]
    public partial string Input { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool ReadAtNativeRate { get; set; }

    [ObservableProperty]
    public partial string SourceInfo { get; set; } = "Paste a URL (HLS, SRT, RTMP…) or choose a file.";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasStreams))]
    public partial IReadOnlyList<StreamChoiceViewModel> SourceStreams { get; set; } = [];

    public bool HasStreams => SourceStreams.Count > 0;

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

    // Output picture settings (applied through filters available in the build).
    private const string CustomValue = "custom";

    public IReadOnlyList<ChoiceItem> Resolutions { get; } =
    [
        new(string.Empty, "Same as source"),
        new("3840x2160", "3840 × 2160  (4K UHD)"),
        new("2560x1440", "2560 × 1440  (QHD)"),
        new("1920x1080", "1920 × 1080  (Full HD)"),
        new("1280x720", "1280 × 720  (HD)"),
        new("1024x576", "1024 × 576"),
        new("960x540", "960 × 540"),
        new("720x576", "720 × 576  (PAL SD)"),
        new("720x480", "720 × 480  (NTSC SD)"),
        new("640x360", "640 × 360"),
        new("1080x1920", "1080 × 1920  (vertical)"),
        new(CustomValue, "Custom…"),
    ];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsCustomResolution), nameof(IsResized))]
    public partial ChoiceItem SelectedResolution { get; set; }

    public bool IsCustomResolution => SelectedResolution.Value == CustomValue;

    public bool IsResized => SelectedResolution.Value.Length > 0;

    [ObservableProperty]
    public partial string CustomWidth { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string CustomHeight { get; set; } = string.Empty;

    public IReadOnlyList<ChoiceItem> FitModes { get; } =
    [
        new(nameof(FitMode.Fit), "Fit — whole picture, black bars if needed"),
        new(nameof(FitMode.Fill), "Fill — fill the frame, crop the excess"),
        new(nameof(FitMode.Stretch), "Stretch — distort to the exact size"),
    ];

    [ObservableProperty]
    public partial ChoiceItem SelectedFit { get; set; }

    public IReadOnlyList<ChoiceItem> FrameRates { get; } =
    [
        new(string.Empty, "Same as source"),
        new("24000/1001", "23.976"),
        new("24", "24"),
        new("25", "25"),
        new("30000/1001", "29.97"),
        new("30", "30"),
        new("50", "50"),
        new("60000/1001", "59.94"),
        new("60", "60"),
        new(CustomValue, "Custom…"),
    ];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsCustomFrameRate))]
    public partial ChoiceItem SelectedFrameRate { get; set; }

    public bool IsCustomFrameRate => SelectedFrameRate.Value == CustomValue;

    [ObservableProperty]
    public partial string CustomFrameRate { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool Deinterlace { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanDeinterlace))]
    public partial string? DeinterlaceFilter { get; set; }

    public bool CanDeinterlace => DeinterlaceFilter is not null;

    [ObservableProperty]
    public partial string VideoBitrate { get; set; } = string.Empty;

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
    [NotifyPropertyChangedFor(nameof(IsAudioEncode), nameof(IsAudioProcessed))]
    public partial ChoiceItem SelectedAudioMode { get; set; }

    public bool IsAudioEncode => SelectedAudioMode.Value == nameof(StreamMode.Encode);

    /// <summary>Sample rate, channels and bitrate apply only when the audio is (re)encoded.</summary>
    public bool IsAudioProcessed => SelectedAudioMode.Value is nameof(StreamMode.Encode) or nameof(StreamMode.Auto);

    public IReadOnlyList<ChoiceItem> SampleRates { get; } =
    [
        new(string.Empty, "Same as source"),
        new("44100", "44.1 kHz"),
        new("48000", "48 kHz"),
        new("96000", "96 kHz"),
    ];

    [ObservableProperty]
    public partial ChoiceItem SelectedSampleRate { get; set; }

    public IReadOnlyList<ChoiceItem> ChannelChoices { get; } =
    [
        new(string.Empty, "Same as source"),
        new("1", "Mono"),
        new("2", "Stereo"),
        new("6", "5.1"),
        new("8", "7.1"),
    ];

    [ObservableProperty]
    public partial ChoiceItem SelectedChannels { get; set; }

    [ObservableProperty]
    public partial string AudioBitrate { get; set; } = string.Empty;

    [ObservableProperty]
    public partial IReadOnlyList<ChoiceItem> AudioEncoders { get; set; } = [];

    [ObservableProperty]
    public partial ChoiceItem? SelectedAudioEncoder { get; set; }

    // ---------- command and run

    [ObservableProperty]
    public partial string CommandPreview { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool ShowCommand { get; set; }

    [ObservableProperty]
    public partial bool ShowLog { get; set; }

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

    public bool HasSchema => _schema is not null;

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
        var filters = components.Where(c => c.Kind == ComponentKind.Filter).Select(c => c.Name).ToHashSet(StringComparer.Ordinal);
        DeinterlaceFilter = new[] { "bwdif", "yadif" }.FirstOrDefault(filters.Contains);
        CanDrawText = filters.Contains("drawtext");
        var inputDevices = components.Where(c => c.Kind == ComponentKind.Demuxer).Select(c => c.Name).ToHashSet(StringComparer.Ordinal);
        _hasGfxCapture = OperatingSystem.IsWindows() && filters.Contains("gfxcapture");
        _hasGdiGrab = OperatingSystem.IsWindows() && inputDevices.Contains("gdigrab");
        var kind = SelectedSourceKind;
        SourceKinds = _hasGfxCapture || _hasGdiGrab ? [FileSource, CaptureSource, GeneratorSource] : [FileSource, GeneratorSource];
        SelectedSourceKind = SourceKinds.FirstOrDefault(k => k.Value == kind.Value) ?? SourceKinds[0];
        RefreshWindows();
        _ = LoadCaptureDevicesAsync(schema, OperatingSystem.IsWindows() && inputDevices.Contains("dshow"));
        var sources = components.Where(c => c.Kind == ComponentKind.Filter && c.FilterIo is { } io && io.StartsWith("|->", StringComparison.Ordinal))
            .Where(c => c.Name is not ("buffer" or "abuffer"))
            .ToArray();
        VideoGenerators = [new ChoiceItem(string.Empty, "None — audio only"), .. GeneratorChoices(sources.Where(c => c.FilterIo == "|->V"), PreferredVideoGenerators)];
        AudioGenerators = [new ChoiceItem(string.Empty, "None — no audio"), .. GeneratorChoices(sources.Where(c => c.FilterIo == "|->A"), PreferredAudioGenerators)];
        SelectedVideoGenerator = VideoGenerators.Skip(1).FirstOrDefault() ?? VideoGenerators[0];
        SelectedAudioGenerator = AudioGenerators.Skip(1).FirstOrDefault() ?? AudioGenerators[0];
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
        if (!_applyingPreset)
        {
            // A new source by hand: the preset's track choice no longer applies.
            _pendingStreams = null;
            _pendingNativeRate = null;
        }

        Rebuild();
        ScheduleProbe();
    }

    partial void OnReadAtNativeRateChanged(bool value) => Rebuild();

    partial void OnSelectedSourceKindChanged(ChoiceItem value)
    {
        if (IsCapture)
        {
            RefreshWindows();
        }

        UpdateNativeRateSuggestion();
        Rebuild();
    }

    partial void OnSelectedVideoGeneratorChanged(ChoiceItem? value) =>
        _ = LoadGeneratorAsync(value?.Value, GeneratorVideoOptions, isVideo: true);

    partial void OnSelectedAudioGeneratorChanged(ChoiceItem? value) =>
        _ = LoadGeneratorAsync(value?.Value, GeneratorAudioOptions, isVideo: false);

    /// <summary>
    /// Scheduling priority of ffmpeg. Measured: a 1080p60 live job next to three CPU-heavy encoders kept 59.9 fps at
    /// Above normal (worst second 56.9), while at Normal it stuttered (worst seconds 0 to 54 fps in 3 runs of 5).
    /// </summary>
    public IReadOnlyList<ChoiceItem> Priorities { get; } =
    [
        new(nameof(System.Diagnostics.ProcessPriorityClass.Normal), "Normal", "like any other program"),
        new(nameof(System.Diagnostics.ProcessPriorityClass.AboveNormal), "Above normal", "ahead of other programs: for live outputs"),
    ];

    [ObservableProperty]
    public partial ChoiceItem SelectedPriority { get; set; }

    /// <summary>A running ffmpeg changes priority at once: no restart needed.</summary>
    partial void OnSelectedPriorityChanged(ChoiceItem value) => _supervisor?.ChangePriority(PriorityClass);

    private System.Diagnostics.ProcessPriorityClass PriorityClass =>
        Enum.TryParse<System.Diagnostics.ProcessPriorityClass>(SelectedPriority?.Value, out var p) && p is System.Diagnostics.ProcessPriorityClass.Normal or System.Diagnostics.ProcessPriorityClass.AboveNormal
            ? p
            : System.Diagnostics.ProcessPriorityClass.Normal;

    partial void OnSelectedDestinationKindChanged(ChoiceItem value)
    {
        // Live outputs run ahead of other programs; a preset that says otherwise is applied after this.
        if (!_applyingPreset)
        {
            SelectedPriority = Priorities[Kind == DestinationKind.File ? 0 : 1];
        }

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

    // ---------- helpers

    // The most used components first; everything else the build has follows alphabetically.
    private static readonly string[] CommonFirst =
    [
        // video encoders
        "libx264", "h264_nvenc", "h264_qsv", "h264_amf", "libx265", "hevc_nvenc", "hevc_qsv", "hevc_amf",
        "libsvtav1", "av1_nvenc", "libaom-av1", "prores_ks", "dnxhd", "mpeg2video", "ffv1", "mjpeg", "rawvideo",
        // audio encoders
        "aac", "libfdk_aac", "libopus", "libmp3lame", "ac3", "eac3", "pcm_s16le", "pcm_s24le", "flac", "mp2",
        // formats
        "mp4", "matroska", "mov", "mpegts", "flv", "webm", "mxf", "hls", "rtp_mpegts", "rtsp", "wav", "mp3", "image2",
        "libndi_newtek", "decklink",
    ];

    private static IReadOnlyList<ChoiceItem> Choices(IEnumerable<Component> components) =>
        components
            .OrderBy(c => Array.IndexOf(CommonFirst, c.Name) is var i && i >= 0 ? i : int.MaxValue)
            .ThenBy(c => c.Name, StringComparer.OrdinalIgnoreCase)
            .Select(c => new ChoiceItem(c.Name, c.Name, c.Description))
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
        if (SelectedDestinationKind is null)
        {
            return; // still constructing
        }

        // Sending a file (finite duration) live must be paced at real time; live sources pace themselves.
        // Generators run as fast as the CPU allows unless paced too.
        ReadAtNativeRate = !IsCapture && Kind != DestinationKind.File && (IsGenerator || _media?.Duration is not null);
    }

    private JobSpec? BuildSpec()
    {
        if (_schema is null)
        {
            return null;
        }

        var videoMode = Enum.Parse<StreamMode>(SelectedVideoMode.Value);
        var audioMode = Enum.Parse<StreamMode>(SelectedAudioMode.Value);
        var size = OutputSize();
        IReadOnlyList<int>? streams = null;
        var copySubtitles = false;
        if (SourceStreams.Count > 0)
        {
            var chosen = SourceStreams.Where(s => s.IsSelected).Select(s => s.Stream).ToArray();
            streams = chosen.Select(s => s.Index).ToArray();
            copySubtitles = chosen.Any(s => s.Type == "subtitle");
            if (chosen.Length > 0 && !chosen.Any(s => s.Type == "video"))
            {
                videoMode = StreamMode.Disabled; // nothing to encode: keep -vf and friends out
            }

            if (chosen.Length > 0 && !chosen.Any(s => s.Type == "audio"))
            {
                audioMode = StreamMode.Disabled;
            }
        }
        string input = Input.Trim().Trim('"');
        string? inputFormat = null, audioInput = null, audioInputFormat = null;
        IReadOnlyList<string>? maps = null;
        IReadOnlyList<string> inputOptions = [];
        if (IsCapture)
        {
            streams = null;
            copySubtitles = false;
            long? hwnd = IsWindowCapture && long.TryParse(SelectedWindow?.Value, out var h) ? h : null;
            int? monitor = !IsWindowCapture && int.TryParse(SelectedMonitor?.Value, out var m) ? m : null;
            if (_hasGfxCapture)
            {
                input = ScreenCapture.GfxCaptureGraph(hwnd, monitor, CaptureRate.Value, CaptureCursor);
                inputFormat = "lavfi";
            }
            else
            {
                var grab = ScreenCapture.GdiGrab(IsWindowCapture ? SelectedWindow?.Label : null, CaptureRate.Value, CaptureCursor);
                input = grab.Input;
                inputFormat = "gdigrab";
                inputOptions = grab.InputOptions;
            }

            if (IsWindowCapture && SelectedWindow is null)
            {
                input = string.Empty;
            }

            if (SelectedCaptureAudio?.Value is { Length: > 0 } device)
            {
                audioInput = "audio=" + device;
                audioInputFormat = "dshow";
                maps = ["0:v", "1:a"];
            }
            else
            {
                audioMode = StreamMode.Disabled;
            }
        }
        else if (IsGenerator)
        {
            streams = null;
            copySubtitles = false;
            var video = VideoGeneratorGraph();
            var audio = string.IsNullOrEmpty(SelectedAudioGenerator?.Value)
                ? null
                : SignalGenerator.Filter(SelectedAudioGenerator.Value, GeneratorAudioOptions.GetValues());
            videoMode = video is null ? StreamMode.Disabled : videoMode;
            audioMode = audio is null ? StreamMode.Disabled : audioMode;
            input = video ?? audio ?? string.Empty;
            inputFormat = "lavfi";
            if (video is not null && audio is not null)
            {
                audioInput = audio;
                audioInputFormat = "lavfi";
                maps = ["0:v", "1:a"];
            }
        }

        // The dashboard preview needs a video stream that surely exists: an output without streams fails the job.
        string? previewMap = IsCapture ? "0:v:0"
            : IsGenerator ? (HasVideoGenerator ? "0:v:0" : null)
            : SourceStreams.FirstOrDefault(s => s.IsSelected && s.Stream.Type == "video") is { } shown ? "0:" + shown.Stream.Index.ToString(CultureInfo.InvariantCulture)
            : null;

        return new JobSpec
        {
            Preview = ShowPreview && previewMap is not null ? new PreviewOutput(PreviewPath, previewMap) : null,
            Streams = streams,
            CopySubtitles = copySubtitles,
            Input = input,
            InputFormat = inputFormat,
            AudioInput = audioInput,
            AudioInputFormat = audioInputFormat,
            InputOptions = inputOptions,
            Maps = maps,
            Duration = NullIfEmpty(Duration.Trim()),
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
            Width = size.Width,
            Height = size.Height,
            Fit = Enum.Parse<FitMode>(SelectedFit.Value),
            FrameRate = IsCustomFrameRate ? CustomFrameRate.Trim() : NullIfEmpty(SelectedFrameRate.Value),
            DeinterlaceFilter = Deinterlace ? DeinterlaceFilter : null,
            VideoBitrate = NullIfEmpty(VideoBitrate.Trim()),
            SampleRate = int.TryParse(SelectedSampleRate.Value, out var ar) ? ar : null,
            Channels = int.TryParse(SelectedChannels.Value, out var ac) ? ac : null,
            AudioBitrate = NullIfEmpty(AudioBitrate.Trim()),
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

        Problem = SettingsProblem() ?? CommandBuilder.Validate(spec) ?? string.Empty;
        UpdateSummary(spec);
        CommandPreview = CommandBuilder.ToDisplayString(_schema.FfmpegPath, CommandBuilder.Build(spec));
        UpdatePendingChanges();
    }

    private static string? NullIfEmpty(string value) => value.Length == 0 ? null : value;

    private (int? Width, int? Height) OutputSize()
    {
        if (IsCustomResolution)
        {
            return (ParseSize(CustomWidth), ParseSize(CustomHeight));
        }

        var parts = SelectedResolution.Value.Split('x');
        return parts.Length == 2 && int.TryParse(parts[0], out var w) && int.TryParse(parts[1], out var h) ? (w, h) : (null, null);
    }

    private static int? ParseSize(string text) =>
        int.TryParse(text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) ? value : null;

    private string? SettingsProblem()
    {
        if (IsCapture && IsWindowCapture && SelectedWindow is null)
        {
            return "Choose the window to capture (press Refresh if it is not in the list).";
        }

        if (IsGenerator && !HasVideoGenerator && string.IsNullOrEmpty(SelectedAudioGenerator?.Value))
        {
            return "Choose a picture and/or a sound to generate.";
        }

        if (IsCustomResolution)
        {
            foreach (var (text, what) in new[] { (CustomWidth, "width"), (CustomHeight, "height") })
            {
                if (text.Trim().Length > 0 && ParseSize(text) is null)
                {
                    return $"The {what} must be a whole number of pixels.";
                }
            }

            if (CustomWidth.Trim().Length == 0 && CustomHeight.Trim().Length == 0)
            {
                return "Enter the width and/or the height (leave one empty to keep the proportions).";
            }
        }

        if (IsCustomFrameRate && !System.Text.RegularExpressions.Regex.IsMatch(CustomFrameRate.Trim(), @"^\d+(\.\d+)?(/\d+)?$"))
        {
            return "Frame rate: a number like 25, 29.97 or 30000/1001.";
        }

        return null;
    }

    private string? VideoGeneratorGraph()
    {
        if (SelectedVideoGenerator?.Value is not { Length: > 0 } name)
        {
            return null;
        }

        var options = new Dictionary<string, string>(StringComparer.Ordinal);
        if (GeneratorHasSize)
        {
            options["size"] = GeneratorSize.Value;
        }

        if (GeneratorHasRate)
        {
            options["rate"] = GeneratorRate.Value;
        }

        foreach (var (key, value) in GeneratorVideoOptions.GetValues())
        {
            options[key] = value;
        }

        var overlay = CanDrawText
            ? new TextOverlay
            {
                Caption = Caption,
                Timecode = ShowTimecode,
                Clock = ShowClock,
                Rate = GeneratorHasRate ? GeneratorRate.Value : "25",
            }
            : null;
        return SignalGenerator.Graph(name, options, overlay);
    }

    private static IEnumerable<ChoiceItem> GeneratorChoices(IEnumerable<Component> filters, string[] preferred) =>
        filters
            .OrderBy(c => Array.IndexOf(preferred, c.Name) is var i && i >= 0 ? i : int.MaxValue)
            .ThenBy(c => c.Name, StringComparer.Ordinal)
            .Select(c => new ChoiceItem(c.Name, c.Name, c.Description));

    private async Task LoadGeneratorAsync(string? name, OptionEditorViewModel editor, bool isVideo)
    {
        if (isVideo)
        {
            GeneratorHasSize = GeneratorHasRate = false;
            _videoGeneratorOptions = [];
        }

        if (string.IsNullOrEmpty(name) || _schema is null)
        {
            editor.Clear();
            Rebuild();
            return;
        }

        editor.Clear("Loading options…");
        try
        {
            var schema = _schema;
            var component = schema.Catalog.Components.First(c => c.Kind == ComponentKind.Filter && c.Name == name);
            var detail = await Task.Run(() => schema.GetDetailAsync(component));
            var current = isVideo ? SelectedVideoGenerator?.Value : SelectedAudioGenerator?.Value;
            if (current != name)
            {
                return; // Selection changed meanwhile.
            }

            if (isVideo)
            {
                _videoGeneratorOptions = detail.Options.Select(o => o.Name).ToHashSet(StringComparer.Ordinal);
                GeneratorHasSize = _videoGeneratorOptions.Contains("size");
                GeneratorHasRate = _videoGeneratorOptions.Contains("rate");
            }

            editor.Load(
                name,
                detail,
                outputOnly: false,
                presets: GeneratorPresets.GetValueOrDefault(name),
                hidden: GeneratorCommonOptions);
        }
        catch (Exception ex)
        {
            editor.Clear("Could not read the options: " + ex.Message);
        }

        Rebuild();
    }

    private TimeSpan? PlannedDuration()
    {
        var text = Duration.Trim();
        if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds))
        {
            return TimeSpan.FromSeconds(seconds);
        }

        var parts = text.Split(':');
        if (parts.Length is 2 or 3 && parts.All(p => double.TryParse(p, NumberStyles.Float, CultureInfo.InvariantCulture, out _)))
        {
            var total = parts.Aggregate(0.0, (acc, p) => acc * 60 + double.Parse(p, CultureInfo.InvariantCulture));
            return TimeSpan.FromSeconds(total);
        }

        return IsGenerator ? null : _media?.Duration;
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
        if (IsGenerator)
        {
            return;
        }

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
            var chosen = _pendingStreams ?? media.SuggestedStreams().Select(s => s.Index).ToHashSet();
            _pendingStreams = null;
            SourceStreams = media.Streams
                .Select(s => new StreamChoiceViewModel(s, chosen.Contains(s.Index), Rebuild))
                .ToArray();
            Rebuild();
            if (_pendingNativeRate is { } nativeRate)
            {
                ReadAtNativeRate = nativeRate;
                _pendingNativeRate = null;
            }
            else
            {
                UpdateNativeRateSuggestion();
            }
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
                SourceStreams = [];
                Rebuild();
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
        UpdateMetrics(p);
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

        if (p.DuplicatedFrames is > 0 || p.DroppedFrames is > 0)
        {
            parts.Add($"duplicated {p.DuplicatedFrames ?? 0} · dropped {p.DroppedFrames ?? 0}");
        }

        ProgressText = string.Join("  ·  ", parts);
        if (_runDuration is { TotalSeconds: > 0 } duration && p.OutTime is { } done)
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
