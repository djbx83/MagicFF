using System.Text.Json;
using MagicFF.App.Services;
using MagicFF.App.ViewModels;
using MagicFF.Core.Introspection;

namespace MagicFF.App.Tests;

/// <summary>
/// A preset applied to a worker must read back unchanged. Needs a real ffmpeg: set MAGICFF_FFMPEG.
/// </summary>
public class PresetRoundTripTests
{
    private static readonly string? Ffmpeg = Environment.GetEnvironmentVariable("MAGICFF_FFMPEG");

    public static TheoryData<string> Presets => ["generator-ndi", "file-srt-x264", "capture-file"];

    [Theory]
    [MemberData(nameof(Presets))]
    public async Task Apply_then_read_back_gives_the_same_preset(string which)
    {
        if (string.IsNullOrEmpty(Ffmpeg))
        {
            return;
        }

        var runner = new ProcessRunner();
        var schema = await new SchemaService(runner, new SchemaCache()).OpenAsync(Ffmpeg);
        var worker = new JobViewModel(runner);
        worker.SetSchema(schema);
        await Task.Delay(1500); // initial option editors

        var expected = Make(which);
        worker.Apply(expected);

        // Option editors load asynchronously: give them time.
        var deadline = DateTime.UtcNow.AddSeconds(15);
        List<string> differences;
        do
        {
            await Task.Delay(250);
            // An empty window title in a preset keeps whatever window the worker already chose.
            differences = Differences(expected, worker.ToPreset() with { CaptureWindowTitle = expected.CaptureWindowTitle });
        }
        while (differences.Count > 0 && DateTime.UtcNow < deadline);

        Assert.True(differences.Count == 0, string.Join(Environment.NewLine, differences));
    }

    /// <summary>
    /// A real file with one video and two audio tracks: the preset takes video + the second audio and turns
    /// real-time pacing off, although the analysis of the file would suggest it on for a network output.
    /// </summary>
    [Fact]
    public async Task File_preset_keeps_tracks_and_pacing_after_the_analysis()
    {
        if (string.IsNullOrEmpty(Ffmpeg))
        {
            return;
        }

        var file = Path.Combine(Path.GetTempPath(), $"magicff-preset-{Guid.NewGuid():N}.mkv");
        var make = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Ffmpeg)
        {
            ArgumentList =
            {
                "-hide_banner", "-y", "-f", "lavfi", "-i", "testsrc2=size=320x240:rate=25:duration=3",
                "-f", "lavfi", "-i", "sine=frequency=440:duration=3", "-f", "lavfi", "-i", "sine=frequency=880:duration=3",
                "-map", "0", "-map", "1", "-map", "2", "-c:v", "mpeg4", "-c:a", "pcm_s16le", file,
            },
            RedirectStandardError = true,
            UseShellExecute = false,
        })!;
        await make.StandardError.ReadToEndAsync();
        await make.WaitForExitAsync();
        Assert.Equal(0, make.ExitCode);

        try
        {
            var runner = new ProcessRunner();
            var schema = await new SchemaService(runner, new SchemaCache()).OpenAsync(Ffmpeg);
            var worker = new JobViewModel(runner);
            worker.SetSchema(schema);
            await Task.Delay(1000);

            var expected = Base() with
            {
                Input = file,
                Streams = [0, 2],
                ReadAtNativeRate = false,
                DestinationKind = "Network",
                Format = "mpegts",
                Target = "udp://127.0.0.1:1234",
            };
            worker.Apply(expected);

            var deadline = DateTime.UtcNow.AddSeconds(15);
            while (worker.SourceStreams.Count == 0 && DateTime.UtcNow < deadline)
            {
                await Task.Delay(200);
            }

            await Task.Delay(500);
            Assert.Equal(3, worker.SourceStreams.Count);
            var differences = Differences(expected, worker.ToPreset() with { CaptureWindowTitle = expected.CaptureWindowTitle });
            Assert.True(differences.Count == 0, string.Join(Environment.NewLine, differences));
        }
        finally
        {
            File.Delete(file);
        }
    }

    [Fact]
    public async Task Preset_saved_before_the_priority_takes_it_from_the_destination()
    {
        if (string.IsNullOrEmpty(Ffmpeg))
        {
            return;
        }

        var runner = new ProcessRunner();
        var schema = await new SchemaService(runner, new SchemaCache()).OpenAsync(Ffmpeg);
        var worker = new JobViewModel(runner);
        worker.SetSchema(schema);

        worker.Apply(Make("generator-ndi") with { Priority = string.Empty });
        Assert.Equal("AboveNormal", worker.SelectedPriority.Value);
        worker.Apply(Make("capture-file") with { Priority = string.Empty });
        Assert.Equal("Normal", worker.SelectedPriority.Value);
    }

    private static List<string> Differences(JobPreset expected, JobPreset actual)
    {
        var want = JsonSerializer.SerializeToElement(expected);
        var got = JsonSerializer.SerializeToElement(actual);
        return want.EnumerateObject()
            .Select(p => (p.Name, Want: p.Value.GetRawText(), Got: got.GetProperty(p.Name).GetRawText()))
            .Where(d => d.Want != d.Got)
            .Select(d => $"{d.Name}: expected {d.Want}, got {d.Got}")
            .ToList();
    }

    private static JobPreset Make(string which) => which switch
    {
        // As saved by the user: bars + tone to NDI, watchdog Always.
        "generator-ndi" => Base() with
        {
            SourceKind = "generator",
            ReadAtNativeRate = true,
            VideoGenerator = "smptehdbars",
            AudioGenerator = "sine",
            AudioGeneratorOptions = new() { ["frequency"] = "1000", ["sample_rate"] = "48000" },
            GeneratorSize = "1920x1080",
            GeneratorRate = "60",
            Caption = "STUDIO 1",
            ShowClock = true,
            DestinationKind = "Device",
            Format = "libndi_newtek",
            Target = "test2",
            PixelFormat = "uyvy422",
            RestartPolicy = "Always",
            MaxRestarts = "5",
            StallSeconds = "10",
            Priority = "AboveNormal",
        },
        "file-srt-x264" => Base() with
        {
            SourceKind = "file",
            Input = @"C:\does\not\exist.mkv",
            ReadAtNativeRate = true,
            DestinationKind = "Network",
            Format = "mpegts",
            Target = "srt://127.0.0.1:9000",
            VideoMode = "Encode",
            VideoEncoder = "libx264",
            VideoOptions = new() { ["preset"] = "veryfast", ["tune"] = "zerolatency" },
            PixelFormat = "yuv420p",
            Resolution = "1280x720",
            Fit = "Fill",
            FrameRate = "25",
            VideoBitrate = "4M",
            Deinterlace = true,
            AudioMode = "Encode",
            AudioEncoder = "aac",
            SampleRate = "48000",
            Channels = "2",
            AudioBitrate = "192k",
            RestartPolicy = "OnFailure",
            Priority = "Normal", // a network output, but the preset says Normal: the preset wins
        },
        _ => Base() with
        {
            SourceKind = "capture",
            CaptureMode = "screen",
            CaptureMonitor = "0",
            CaptureRate = "30",
            CaptureCursor = false,
            DestinationKind = "File",
            Target = @"C:\temp\screen.mkv",
            Duration = "60",
            Priority = "AboveNormal", // a file, but the preset asks for a head start
        },
    };

    // Values every worker starts with, so the comparison only checks what the preset sets.
    private static JobPreset Base() => new()
    {
        SourceKind = "file",
        VideoGenerator = "smptehdbars",
        AudioGenerator = "sine",
        GeneratorSize = "1920x1080",
        GeneratorRate = "25",
        CaptureMode = "screen",
        CaptureMonitor = "0",
        CaptureRate = "30",
        DestinationKind = "File",
        VideoMode = "Auto",
        Fit = "Fit",
        AudioMode = "Auto",
        RestartPolicy = "Off",
        RestartDelay = "3",
        StallSeconds = "20",
        Priority = "Normal",
    };
}
