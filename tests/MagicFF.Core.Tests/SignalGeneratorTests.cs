using MagicFF.Core.Introspection;
using MagicFF.Core.Jobs;
using Xunit;
using Xunit.Abstractions;

namespace MagicFF.Core.Tests;

public sealed class SignalGeneratorTests
{
    [Fact]
    public void Filter_PlainOptions()
    {
        var options = new Dictionary<string, string> { ["size"] = "1920x1080", ["rate"] = "25", ["sar"] = " " };
        Assert.Equal("smptehdbars=size=1920x1080:rate=25", SignalGenerator.Filter("smptehdbars", options));
        Assert.Equal("testsrc2", SignalGenerator.Filter("testsrc2", new Dictionary<string, string>()));
    }

    [Fact]
    public void Filter_EscapesBothLevels()
    {
        var text = SignalGenerator.Filter("drawtext", new Dictionary<string, string> { ["text"] = "a:b,c'd[e]\\" });
        // option level: \ ' : get a backslash; graph level: \ ' [ ] , ; get another one.
        Assert.Equal(@"drawtext=text=a\\:b\,c\\\'d\[e\]\\\\", text);
    }

    [Fact]
    public void Graph_AddsOverlays()
    {
        var graph = SignalGenerator.Graph(
            "smptebars",
            new Dictionary<string, string> { ["size"] = "1280x720" },
            new TextOverlay { Caption = "Studio 1", Timecode = true, Rate = "50" });
        Assert.StartsWith("smptebars=size=1280x720,drawtext=", graph, StringComparison.Ordinal);
        Assert.Contains("text=Studio 1", graph, StringComparison.Ordinal);
        Assert.Contains(@"timecode=00\\:00\\:00\\:00:timecode_rate=50", graph, StringComparison.Ordinal);
        Assert.Equal(2, graph.Split("drawtext=").Length - 1);
    }

    [Fact]
    public void GeneratedJob_TwoLavfiInputsAndMaps()
    {
        var job = new JobSpec
        {
            Input = "smptehdbars=size=1920x1080:rate=25", InputFormat = "lavfi",
            AudioInput = "sine=frequency=1000", AudioInputFormat = "lavfi",
            Maps = new[] { "0:v", "1:a" }, ReadAtNativeRate = true, Duration = "10",
            DestinationKind = DestinationKind.Device, Format = "libndi_newtek", Target = "Bars", PixelFormat = "uyvy422",
        };

        Assert.Null(CommandBuilder.Validate(job));
        Assert.Equal(
            new[]
            {
                "-hide_banner", "-y",
                "-re", "-f", "lavfi", "-i", "smptehdbars=size=1920x1080:rate=25",
                "-re", "-f", "lavfi", "-i", "sine=frequency=1000",
                "-map", "0:v", "-map", "1:a", "-pix_fmt", "uyvy422", "-f", "libndi_newtek", "-t", "10", "Bars",
            },
            CommandBuilder.Build(job));
    }

    [Theory]
    [InlineData("30", true)]
    [InlineData("2.5", true)]
    [InlineData("01:30", true)]
    [InlineData("1:00:00", true)]
    [InlineData("ten", false)]
    [InlineData("1:2:3:4", false)]
    public void Duration_Validation(string duration, bool valid) =>
        Assert.Equal(valid, CommandBuilder.Validate(new JobSpec { Input = "a", Target = "b", Duration = duration }) is null);
}

/// <summary>Generates real test signals when MAGICFF_FFMPEG points to ffmpeg.</summary>
public sealed class LiveSignalGeneratorTests(ITestOutputHelper output)
{
    private static string? FfmpegPath => Environment.GetEnvironmentVariable("MAGICFF_FFMPEG");

    [Fact]
    public async Task BarsWithTextAndTone_Render()
    {
        if (FfmpegPath is not { } ffmpeg)
        {
            output.WriteLine("MAGICFF_FFMPEG not set: skipped.");
            return;
        }

        var dir = Path.Combine(Path.GetTempPath(), "MagicFF.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var video = SignalGenerator.Graph(
                "smptehdbars",
                new Dictionary<string, string> { ["size"] = "1280x720", ["rate"] = "25" },
                new TextOverlay { Caption = "MagicFF – test, signal: 1 'quoted' [x]; 100%", Timecode = true, Clock = true, Rate = "25" });
            var audio = SignalGenerator.Filter("sine", new Dictionary<string, string> { ["frequency"] = "1000", ["sample_rate"] = "48000" });
            var target = Path.Combine(dir, "bars.mkv");
            var job = new JobSpec
            {
                Input = video, InputFormat = "lavfi", AudioInput = audio, AudioInputFormat = "lavfi",
                Maps = new[] { "0:v", "1:a" }, Duration = "2", Target = target,
                VideoMode = StreamMode.Encode, VideoEncoder = "ffv1", AudioMode = StreamMode.Encode, AudioEncoder = "flac",
            };
            Assert.Null(CommandBuilder.Validate(job));

            var log = new List<string>();
            var runner = new JobRunner();
            runner.LogLine += log.Add;
            var exit = await runner.RunAsync(ffmpeg, CommandBuilder.Build(job));
            output.WriteLine(string.Join(Environment.NewLine, log.Where(l => l.Contains("rror", StringComparison.Ordinal) || l.Contains("ont", StringComparison.Ordinal))));
            Assert.True(exit == 0, string.Join(Environment.NewLine, log));

            var ffprobe = Path.Combine(Path.GetDirectoryName(ffmpeg)!, FfmpegLocator.ExecutableName("ffprobe"));
            var info = await new MediaProber(new ProcessRunner()).ProbeAsync(ffprobe, target);
            output.WriteLine(string.Join(Environment.NewLine, info.Streams.Select(s => s.Summary)));
            Assert.Equal(new[] { "video", "audio" }, info.Streams.Select(s => s.Type));
            Assert.Equal(1280, info.Streams[0].Width);
            Assert.Contains("48000 Hz", info.Streams[1].Summary, StringComparison.Ordinal);
            Assert.InRange(info.Duration!.Value.TotalSeconds, 1.9, 2.2);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }
}

public sealed class ScreenCaptureTests
{
    [Fact]
    public void ParseDshowDevices_RealListing()
    {
        var devices = ScreenCapture.ParseDshowDevices(Fixture.Read("dshow_devices.txt"));

        Assert.Contains(devices, d => d.Type == "video" && d.Name == "Integrated Camera");
        var mic = Assert.Single(devices, d => d.Name.StartsWith("Microphone Array", StringComparison.Ordinal));
        Assert.Equal("audio", mic.Type);
        Assert.StartsWith("@device_cm_", mic.AlternativeName, StringComparison.Ordinal);
        Assert.Equal(5, devices.Count(d => d.Type == "audio"));
    }

    [Fact]
    public void GfxCapture_WindowAndMonitor()
    {
        Assert.Equal(
            "gfxcapture=hwnd=133602:max_framerate=30:capture_cursor=1,hwdownload,format=bgra",
            ScreenCapture.GfxCaptureGraph(133602, null, "30", cursor: true));
        Assert.Equal(
            "gfxcapture=monitor_idx=1:max_framerate=60:capture_cursor=0,hwdownload,format=bgra",
            ScreenCapture.GfxCaptureGraph(null, 1, "60", cursor: false));
    }

    [Fact]
    public void CaptureJob_WithMicrophone()
    {
        var job = new JobSpec
        {
            Input = "gfxcapture=monitor_idx=0:max_framerate=30:capture_cursor=1,hwdownload,format=bgra", InputFormat = "lavfi",
            AudioInput = "audio=Microphone Array", AudioInputFormat = "dshow", AudioInputOptions = new[] { "-audio_buffer_size", "50" },
            Maps = new[] { "0:v", "1:a" }, Target = "out.mkv",
        };
        Assert.Equal(
            new[]
            {
                "-hide_banner", "-y",
                "-f", "lavfi", "-i", "gfxcapture=monitor_idx=0:max_framerate=30:capture_cursor=1,hwdownload,format=bgra",
                "-f", "dshow", "-audio_buffer_size", "50", "-i", "audio=Microphone Array",
                "-map", "0:v", "-map", "1:a", "out.mkv",
            },
            CommandBuilder.Build(job));
    }
}
