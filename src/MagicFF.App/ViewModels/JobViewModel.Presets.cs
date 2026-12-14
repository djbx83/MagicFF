using System;
using System.Collections.Generic;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MagicFF.App.Services;

namespace MagicFF.App.ViewModels;

/// <summary>Saving and recalling every choice of the Job screen.</summary>
public sealed partial class JobViewModel
{
    private bool _applyingPreset;

    /// <summary>Stop listening to shared events when the worker is removed.</summary>
    public void Detach() => PresetsChanged -= OnPresetsChanged;

    [ObservableProperty]
    public partial IReadOnlyList<string> PresetNames { get; set; } = [];

    /// <summary>Choosing a preset applies it.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(DeletePresetCommand))]
    public partial string? SelectedPreset { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SavePresetCommand))]
    public partial string NewPresetName { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string PresetMessage { get; set; } = string.Empty;

    partial void OnSelectedPresetChanged(string? value)
    {
        if (value is null || _applyingPreset)
        {
            return;
        }

        if (_presets.Load(value) is { } preset)
        {
            Apply(preset);
            NewPresetName = value;
            PresetMessage = $"Preset “{value}” loaded.";
        }
        else
        {
            PresetMessage = $"Preset “{value}” cannot be read.";
        }
    }

    private bool CanSavePreset() => NewPresetName.Trim().Length > 0;

    [RelayCommand(CanExecute = nameof(CanSavePreset))]
    private void SavePreset()
    {
        var name = NewPresetName.Trim();
        try
        {
            _presets.Save(name, ToPreset());
            ReloadPresetNames(select: name);
            PresetsChanged?.Invoke();
            PresetMessage = $"Preset “{name}” saved.";
        }
        catch (Exception ex)
        {
            PresetMessage = "Cannot save the preset: " + ex.Message;
        }
    }

    private bool CanDeletePreset() => SelectedPreset is not null;

    [RelayCommand(CanExecute = nameof(CanDeletePreset))]
    private void DeletePreset()
    {
        if (SelectedPreset is not { } name)
        {
            return;
        }

        _presets.Delete(name);
        ReloadPresetNames();
        PresetsChanged?.Invoke();
        PresetMessage = $"Preset “{name}” deleted.";
    }

    /// <summary>Raised when any worker saves or deletes a preset, so every worker lists the same names.</summary>
    private static event Action? PresetsChanged;

    private void OnPresetsChanged() => ReloadPresetNames(select: SelectedPreset);

    private void ReloadPresetNames(string? select = null)
    {
        _applyingPreset = true;
        PresetNames = _presets.List();
        SelectedPreset = select is not null && PresetNames.Contains(select) ? select : null;
        _applyingPreset = false;
    }

    public JobPreset ToPreset() => new()
    {
        SourceKind = SelectedSourceKind.Value,
        Input = Input,
        Duration = Duration,
        ReadAtNativeRate = ReadAtNativeRate,
        VideoGenerator = SelectedVideoGenerator?.Value ?? string.Empty,
        VideoGeneratorOptions = new(GeneratorVideoOptions.GetValues()),
        AudioGenerator = SelectedAudioGenerator?.Value ?? string.Empty,
        AudioGeneratorOptions = new(GeneratorAudioOptions.GetValues()),
        GeneratorSize = GeneratorSize.Value,
        GeneratorRate = GeneratorRate.Value,
        Caption = Caption,
        ShowTimecode = ShowTimecode,
        ShowClock = ShowClock,
        CaptureMode = SelectedCaptureMode.Value,
        CaptureMonitor = SelectedMonitor?.Value ?? string.Empty,
        CaptureWindowTitle = SelectedWindow?.Label ?? string.Empty,
        CaptureRate = CaptureRate.Value,
        CaptureCursor = CaptureCursor,
        CaptureAudio = SelectedCaptureAudio?.Value ?? string.Empty,
        DestinationKind = SelectedDestinationKind.Value,
        Format = SelectedFormat?.Value ?? string.Empty,
        FormatOptions = new(FormatOptions.GetValues()),
        Target = Target,
        VideoMode = SelectedVideoMode.Value,
        VideoEncoder = SelectedVideoEncoder?.Value ?? string.Empty,
        VideoOptions = new(VideoOptions.GetValues()),
        PixelFormat = SelectedPixelFormat?.Value ?? string.Empty,
        Resolution = SelectedResolution.Value,
        CustomWidth = CustomWidth,
        CustomHeight = CustomHeight,
        Fit = SelectedFit.Value,
        FrameRate = SelectedFrameRate.Value,
        CustomFrameRate = CustomFrameRate,
        Deinterlace = Deinterlace,
        VideoBitrate = VideoBitrate,
        AudioMode = SelectedAudioMode.Value,
        AudioEncoder = SelectedAudioEncoder?.Value ?? string.Empty,
        AudioOptions = new(AudioOptions.GetValues()),
        SampleRate = SelectedSampleRate.Value,
        Channels = SelectedChannels.Value,
        AudioBitrate = AudioBitrate,
        RestartPolicy = SelectedRestartPolicy.Value,
        RestartDelay = RestartDelay,
        MaxRestarts = MaxRestarts,
        StallSeconds = StallSeconds,
    };

    /// <summary>
    /// Applies a preset. Option values are handed to the editors before the component is selected,
    /// because the editors (re)load asynchronously; anything this build lacks is left as it is.
    /// </summary>
    public void Apply(JobPreset p)
    {
        _applyingPreset = true;
        try
        {
            SelectedSourceKind = Pick(SourceKinds, p.SourceKind) ?? SelectedSourceKind;
            Input = p.Input;
            Duration = p.Duration;

            GeneratorVideoOptions.SetPending(p.VideoGenerator, p.VideoGeneratorOptions);
            SelectedVideoGenerator = Pick(VideoGenerators, p.VideoGenerator) ?? SelectedVideoGenerator;
            GeneratorAudioOptions.SetPending(p.AudioGenerator, p.AudioGeneratorOptions);
            SelectedAudioGenerator = Pick(AudioGenerators, p.AudioGenerator) ?? SelectedAudioGenerator;
            GeneratorSize = Pick(GeneratorSizes, p.GeneratorSize) ?? GeneratorSize;
            GeneratorRate = Pick(GeneratorRates, p.GeneratorRate) ?? GeneratorRate;
            Caption = p.Caption;
            ShowTimecode = p.ShowTimecode;
            ShowClock = p.ShowClock;

            SelectedCaptureMode = Pick(CaptureModes, p.CaptureMode) ?? SelectedCaptureMode;
            RefreshWindows();
            SelectedMonitor = Pick(Monitors, p.CaptureMonitor) ?? SelectedMonitor;
            SelectedWindow = Windows.FirstOrDefault(w => w.Label == p.CaptureWindowTitle) ?? SelectedWindow;
            CaptureRate = Pick(GeneratorRates, p.CaptureRate) ?? CaptureRate;
            CaptureCursor = p.CaptureCursor;
            SelectedCaptureAudio = Pick(CaptureAudioDevices, p.CaptureAudio) ?? SelectedCaptureAudio;

            SelectedDestinationKind = Pick(DestinationKinds, p.DestinationKind) ?? SelectedDestinationKind;
            FormatOptions.SetPending(p.Format, p.FormatOptions);
            SelectedFormat = Pick(Formats, p.Format) ?? SelectedFormat;
            Target = p.Target;

            SelectedVideoMode = Pick(StreamModes, p.VideoMode) ?? SelectedVideoMode;
            VideoOptions.SetPending(p.VideoEncoder, p.VideoOptions);
            SelectedVideoEncoder = p.VideoEncoder.Length > 0 ? Pick(VideoEncoders, p.VideoEncoder) ?? SelectedVideoEncoder : null;
            SelectedPixelFormat = Pick(PixelFormats, p.PixelFormat) ?? SelectedPixelFormat;
            SelectedResolution = Pick(Resolutions, p.Resolution) ?? SelectedResolution;
            CustomWidth = p.CustomWidth;
            CustomHeight = p.CustomHeight;
            SelectedFit = Pick(FitModes, p.Fit) ?? SelectedFit;
            SelectedFrameRate = Pick(FrameRates, p.FrameRate) ?? SelectedFrameRate;
            CustomFrameRate = p.CustomFrameRate;
            Deinterlace = p.Deinterlace && CanDeinterlace;
            VideoBitrate = p.VideoBitrate;

            SelectedAudioMode = Pick(StreamModes, p.AudioMode) ?? SelectedAudioMode;
            AudioOptions.SetPending(p.AudioEncoder, p.AudioOptions);
            SelectedAudioEncoder = p.AudioEncoder.Length > 0 ? Pick(AudioEncoders, p.AudioEncoder) ?? SelectedAudioEncoder : null;
            SelectedSampleRate = Pick(SampleRates, p.SampleRate) ?? SelectedSampleRate;
            SelectedChannels = Pick(ChannelChoices, p.Channels) ?? SelectedChannels;
            AudioBitrate = p.AudioBitrate;

            SelectedRestartPolicy = Pick(RestartPolicies, p.RestartPolicy) ?? SelectedRestartPolicy;
            RestartDelay = p.RestartDelay.Length > 0 ? p.RestartDelay : RestartDelay;
            MaxRestarts = p.MaxRestarts;
            StallSeconds = p.StallSeconds.Length > 0 ? p.StallSeconds : StallSeconds;

            // Last: changing source or destination re-suggests it.
            ReadAtNativeRate = p.ReadAtNativeRate;
        }
        finally
        {
            _applyingPreset = false;
        }

        Rebuild();
    }

    private static ChoiceItem? Pick(IEnumerable<ChoiceItem> items, string value) =>
        items.FirstOrDefault(i => i.Value == value);
}
