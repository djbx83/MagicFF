using System.Diagnostics;
using MagicFF.Core.Jobs;
using Xunit;
using Xunit.Abstractions;

namespace MagicFF.Core.Tests;

public sealed class CommandBuilderTests
{
    [Fact]
    public void HlsToNdi_ProducesTheVerifiedCommand()
    {
        var job = new JobSpec
        {
            Input = "https://example.com/live/playlist.m3u8",
            DestinationKind = DestinationKind.Device,
            Target = "MagicFF HLS",
            Format = "libndi_newtek",
            PixelFormat = "uyvy422",
            VideoMode = StreamMode.Auto,
            AudioMode = StreamMode.Auto,
        };

        Assert.Null(CommandBuilder.Validate(job));
        Assert.Equal(
            new[]
            {
                "-hide_banner", "-y", "-i", "https://example.com/live/playlist.m3u8",
                "-pix_fmt", "uyvy422", "-f", "libndi_newtek", "MagicFF HLS",
            },
            CommandBuilder.Build(job));
    }

    [Fact]
    public void Encode_AddsEncoderAndStreamScopedOptions()
    {
        var job = new JobSpec
        {
            Input = "in.mov",
            ReadAtNativeRate = true,
            DestinationKind = DestinationKind.Network,
            Target = "srt://10.0.0.1:9000",
            Format = "mpegts",
            FormatOptions = new Dictionary<string, string> { ["mpegts_service_id"] = "7" },
            VideoMode = StreamMode.Encode,
            VideoEncoder = "libx264",
            VideoOptions = new Dictionary<string, string> { ["preset"] = "veryfast", ["tune"] = " " },
            PixelFormat = "yuv420p",
            AudioMode = StreamMode.Copy,
        };

        Assert.Equal(
            new[]
            {
                "-hide_banner", "-y", "-re", "-i", "in.mov",
                "-c:v", "libx264", "-preset:v", "veryfast", "-pix_fmt", "yuv420p",
                "-c:a", "copy", "-f", "mpegts", "-mpegts_service_id", "7", "srt://10.0.0.1:9000",
            },
            CommandBuilder.Build(job));
    }

    [Fact]
    public void CopyAndDisabled_NoPixelFormat()
    {
        var job = new JobSpec
        {
            Input = "in.ts",
            Target = "out.mp4",
            VideoMode = StreamMode.Copy,
            PixelFormat = "yuv420p",
            AudioMode = StreamMode.Disabled,
        };

        Assert.Equal(new[] { "-hide_banner", "-y", "-i", "in.ts", "-c:v", "copy", "-an", "out.mp4" }, CommandBuilder.Build(job));
    }

    [Fact]
    public void OutputSettings_BecomeFiltersAndOptions()
    {
        var job = new JobSpec
        {
            Input = "in.ts",
            DestinationKind = DestinationKind.Device,
            Target = "NDI",
            Format = "libndi_newtek",
            PixelFormat = "uyvy422",
            Width = 1280,
            Height = 720,
            Fit = FitMode.Fit,
            FrameRate = "50",
            DeinterlaceFilter = "bwdif",
            SampleRate = 48000,
            Channels = 2,
        };

        Assert.Equal(
            new[]
            {
                "-hide_banner", "-y", "-i", "in.ts",
                "-vf", "bwdif,scale=1280:720:force_original_aspect_ratio=decrease:force_divisible_by=2,pad=1280:720:(ow-iw)/2:(oh-ih)/2:black,setsar=1,fps=50",
                "-pix_fmt", "uyvy422", "-ar", "48000", "-ac", "2", "-f", "libndi_newtek", "NDI",
            },
            CommandBuilder.Build(job));
    }

    [Theory]
    [InlineData(1920, 1080, FitMode.Fill, "scale=1920:1080:force_original_aspect_ratio=increase,crop=1920:1080,setsar=1")]
    [InlineData(1920, 1080, FitMode.Stretch, "scale=1920:1080,setsar=1")]
    [InlineData(1280, null, FitMode.Fit, "scale=1280:-2")]
    [InlineData(null, 720, FitMode.Fit, "scale=-2:720")]
    [InlineData(null, null, FitMode.Fit, "")]
    public void VideoFilters_Resize(int? width, int? height, FitMode fit, string expected) =>
        Assert.Equal(expected, CommandBuilder.VideoFilters(new JobSpec { Width = width, Height = height, Fit = fit }));

    [Fact]
    public void Copy_IgnoresPictureSettings()
    {
        var job = new JobSpec
        {
            Input = "a", Target = "b.mp4", VideoMode = StreamMode.Copy, AudioMode = StreamMode.Copy,
            Width = 1280, Height = 720, FrameRate = "25", VideoBitrate = "6M", SampleRate = 48000, AudioBitrate = "192k",
        };
        Assert.Equal(new[] { "-hide_banner", "-y", "-i", "a", "-c:v", "copy", "-c:a", "copy", "b.mp4" }, CommandBuilder.Build(job));
    }

    [Fact]
    public void SelectedStreams_BecomeMaps_SubtitlesCopied()
    {
        var job = new JobSpec
        {
            Input = "in.mkv", Target = "out.mkv", Streams = new[] { 1, 3, 4 }, CopySubtitles = true,
        };
        Assert.Equal(
            new[] { "-hide_banner", "-y", "-i", "in.mkv", "-map", "0:1", "-map", "0:3", "-map", "0:4", "-c:s", "copy", "out.mkv" },
            CommandBuilder.Build(job));
    }

    [Fact]
    public void NoStreamSelected_IsRejected() =>
        Assert.NotNull(CommandBuilder.Validate(new JobSpec { Input = "a", Target = "b", Streams = Array.Empty<int>() }));

    [Fact]
    public void OddSizeWithFit_IsRejected() =>
        Assert.NotNull(CommandBuilder.Validate(new JobSpec { Input = "a", Target = "b", Width = 1281, Height = 720 }));

    [Theory]
    [InlineData("", "out.mp4", DestinationKind.File, null, StreamMode.Auto, "source")]
    [InlineData("in", "", DestinationKind.Network, "flv", StreamMode.Auto, "URL")]
    [InlineData("in", "rtmp://x/y", DestinationKind.Network, null, StreamMode.Auto, "format")]
    [InlineData("in", "out.mp4", DestinationKind.File, null, StreamMode.Encode, "video encoder")]
    public void Validate_ExplainsWhatIsMissing(
        string input, string target, DestinationKind kind, string? format, StreamMode video, string expected)
    {
        var job = new JobSpec { Input = input, Target = target, DestinationKind = kind, Format = format, VideoMode = video };
        Assert.Contains(expected, CommandBuilder.Validate(job), StringComparison.Ordinal);
    }

    [Fact]
    public void BothStreamsDisabled_IsRejected()
    {
        var job = new JobSpec { Input = "a", Target = "b", VideoMode = StreamMode.Disabled, AudioMode = StreamMode.Disabled };
        Assert.NotNull(CommandBuilder.Validate(job));
    }

    [Fact]
    public void DisplayString_QuotesForPowerShell()
    {
        var text = CommandBuilder.ToDisplayString(@"C:\ff mpeg\ffmpeg.exe", new[] { "-i", "it's.mp4", "out.mp4" });
        Assert.Equal(@"& 'C:\ff mpeg\ffmpeg.exe' -i 'it''s.mp4' out.mp4", text);
    }
}

public sealed class DestinationDefaultsTests
{
    private static readonly HashSet<string> Muxers = new(new[] { "flv", "mpegts", "rtp_mpegts" });

    [Theory]
    [InlineData("rtmp://server/live/key", "flv")]
    [InlineData("RTMPS://server/live/key", "flv")]
    [InlineData("srt://10.0.0.1:9000?mode=caller", "mpegts")]
    [InlineData("udp://239.0.0.1:1234", "mpegts")]
    [InlineData("rtp://239.0.0.1:5004", "rtp_mpegts")]
    [InlineData("icecast://host/mount", null)] // mp3 muxer missing from this build
    [InlineData("C:\\out.mp4", null)]
    [InlineData("http://host/x", null)]
    public void SuggestFormat_OnlyWhenTheBuildHasIt(string target, string? expected) =>
        Assert.Equal(expected, DestinationDefaults.SuggestFormat(target, Muxers));

    [Fact]
    public void SuggestPixelFormat_ForNdi() =>
        Assert.Equal("uyvy422", DestinationDefaults.SuggestPixelFormat("libndi_newtek"));
}

public sealed class ProgressParserTests
{
    [Fact]
    public void ReportsOnEachProgressLine()
    {
        var parser = new ProgressParser();
        var lines = new[]
        {
            "frame=250", "fps=49.87", "stream_0_0_q=-1.0", "bitrate=N/A", "total_size=N/A",
            "out_time_us=10000000", "out_time_ms=10000000", "out_time=00:00:10.000000", "dup_frames=0",
            "drop_frames=0", "speed=1.99x", "progress=continue",
        };
        JobProgress? report = null;
        foreach (var line in lines)
        {
            report = parser.Feed(line) ?? report;
        }

        Assert.NotNull(report);
        Assert.Equal(250, report.Frame);
        Assert.Equal(49.87, report.Fps);
        Assert.Equal(TimeSpan.FromSeconds(10), report.OutTime);
        Assert.Equal("1.99x", report.Speed);
        Assert.Equal(0, report.DuplicatedFrames);
        Assert.Equal(0, report.DroppedFrames);
        Assert.False(report.Ended);

        var end = parser.Feed("out_time_us=N/A") ?? parser.Feed("progress=end");
        Assert.NotNull(end);
        Assert.True(end.Ended);
        Assert.Null(end.OutTime);
        Assert.Null(end.Frame);
    }

    [Fact]
    public void IgnoresGarbage() => Assert.Null(new ProgressParser().Feed("no equals sign"));
}

public sealed class MediaProberTests
{
    [Fact]
    public void Parse_RealFfprobeOutput()
    {
        var info = MediaProber.Parse(Fixture.Read("ffprobe_sample.json"));

        Assert.Equal("mov,mp4,m4a,3gp,3g2,mj2", info.FormatName);
        Assert.Equal(TimeSpan.FromSeconds(3), info.Duration);
        Assert.True(info.HasVideo);
        Assert.True(info.HasAudio);
        Assert.Equal(2, info.Streams.Count);
        Assert.StartsWith("#0 video: h264, 640x360, yuv420p, 25 fps", info.Streams[0].Summary, StringComparison.Ordinal);
        Assert.StartsWith("#1 audio: aac, 48000 Hz, stereo", info.Streams[1].Summary, StringComparison.Ordinal);
        Assert.EndsWith("[ita]", info.Streams[1].Summary, StringComparison.Ordinal);
    }

    [Fact]
    public void Parse_MultiTrackMkv_FieldsAndSuggestion()
    {
        var info = MediaProber.Parse(Fixture.Read("ffprobe_multi.json"));

        Assert.Equal(new[] { "video", "video", "audio", "audio", "subtitle" }, info.Streams.Select(s => s.Type));
        Assert.Equal(1280, info.Streams[1].Width);
        Assert.Equal(2, info.Streams[3].Channels);
        Assert.Equal("eng", info.Streams[3].Language);
        Assert.Equal("English commentary", info.Streams[3].Title);
        Assert.True(info.Streams[3].IsDefault);
        Assert.False(info.Streams[2].IsDefault);
        Assert.Equal("ita", info.Streams[4].Language);

        // Largest picture, and the audio flagged as default.
        Assert.Equal(new[] { 1, 3 }, info.SuggestedStreams().Select(s => s.Index));
    }

    [Fact]
    public void Parse_LiveStreamHasNoDuration()
    {
        var info = MediaProber.Parse("""{"streams":[{"index":0,"codec_type":"video","codec_name":"h264"}],"format":{"format_name":"hls","duration":"N/A"}}""");
        Assert.Null(info.Duration);
        Assert.Equal("#0 video: h264", info.Streams[0].Summary);
    }
}

/// <summary>Runs real jobs when MAGICFF_FFMPEG points to ffmpeg; otherwise returns immediately.</summary>
public sealed class LiveJobRunnerTests(ITestOutputHelper output)
{
    private static string? FfmpegPath => Environment.GetEnvironmentVariable("MAGICFF_FFMPEG");

    /// <summary>The dashboard preview: a second output that writes one small JPEG per second, ending with the job.</summary>
    [Fact]
    public async Task Preview_WritesAPictureAndEndsWithTheJob()
    {
        if (FfmpegPath is not { } ffmpeg)
        {
            output.WriteLine("MAGICFF_FFMPEG not set: skipped.");
            return;
        }

        var picture = Path.Combine(Path.GetTempPath(), $"magicff-preview-{Guid.NewGuid():N}.jpg");
        try
        {
            // An endless source with a duration: without "-t" on the preview output too, ffmpeg would never end.
            var spec = new JobSpec
            {
                Input = "smptehdbars=size=1280x720:rate=25",
                InputFormat = "lavfi",
                ReadAtNativeRate = true,
                Duration = "3",
                DestinationKind = DestinationKind.Network,
                Format = "mpegts",
                Target = "udp://127.0.0.1:47011?pkt_size=1316",
                VideoMode = StreamMode.Auto,
                AudioMode = StreamMode.Disabled,
                Preview = new PreviewOutput(picture, "0:v:0"),
            };
            Assert.Null(CommandBuilder.Validate(spec));
            var exit = await new JobRunner().RunAsync(ffmpeg, CommandBuilder.Build(spec)).WaitAsync(TimeSpan.FromSeconds(30));

            Assert.Equal(0, exit);
            var bytes = await File.ReadAllBytesAsync(picture);
            Assert.True(bytes.Length > 500);
            Assert.Equal(new byte[] { 0xFF, 0xD8 }, bytes[..2]); // a JPEG
        }
        finally
        {
            File.Delete(picture);
        }
    }

    [Fact]
    public async Task ShortJob_ReportsProgressAndEnds()
    {
        if (FfmpegPath is not { } ffmpeg)
        {
            output.WriteLine("MAGICFF_FFMPEG not set: skipped.");
            return;
        }

        var runner = new JobRunner();
        var reports = new List<JobProgress>();
        runner.Progress += reports.Add;
        var exit = await runner.RunAsync(ffmpeg, new[] { "-hide_banner", "-y", "-f", "lavfi", "-i", "testsrc2=duration=2:rate=25", "-f", "null", "-" });

        Assert.Equal(0, exit);
        Assert.NotEmpty(reports);
        Assert.True(reports[^1].Ended);
        Assert.Equal(50, reports[^1].Frame);
    }

    [Theory]
    [InlineData(FitMode.Fit)]
    [InlineData(FitMode.Fill)]
    [InlineData(FitMode.Stretch)]
    public async Task OutputSettings_ProduceTheRequestedStream(FitMode fit)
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
            // 4:3 interlaced-like source, 2 s, mono 44.1 kHz.
            var source = Path.Combine(dir, "src.mkv");
            var runner = new JobRunner();
            Assert.Equal(0, await runner.RunAsync(ffmpeg, new[]
            {
                "-hide_banner", "-y", "-f", "lavfi", "-i", "testsrc2=size=640x480:rate=25:duration=2",
                "-f", "lavfi", "-i", "sine=sample_rate=44100:duration=2", "-c:v", "ffv1", "-c:a", "flac", "-ac", "1", source,
            }));

            var target = Path.Combine(dir, "out.mkv");
            var job = new JobSpec
            {
                Input = source, Target = target,
                VideoMode = StreamMode.Encode, VideoEncoder = "ffv1", PixelFormat = "yuv420p",
                Width = 1280, Height = 720, Fit = fit, FrameRate = "50", DeinterlaceFilter = "bwdif",
                AudioMode = StreamMode.Encode, AudioEncoder = "flac", SampleRate = 48000, Channels = 2,
            };
            Assert.Null(CommandBuilder.Validate(job));
            var log = new List<string>();
            var job2 = new JobRunner();
            job2.LogLine += log.Add;
            var exit = await job2.RunAsync(ffmpeg, CommandBuilder.Build(job));
            Assert.True(exit == 0, string.Join(Environment.NewLine, log));

            var ffprobe = Path.Combine(Path.GetDirectoryName(ffmpeg)!, Introspection.FfmpegLocator.ExecutableName("ffprobe"));
            var info = await new MediaProber(new Introspection.ProcessRunner()).ProbeAsync(ffprobe, target);
            output.WriteLine(string.Join(Environment.NewLine, info.Streams.Select(s => s.Summary)));
            Assert.Contains("1280x720, yuv420p, 50 fps", info.Streams.Single(s => s.Type == "video").Summary, StringComparison.Ordinal);
            Assert.Contains("48000 Hz, stereo", info.Streams.Single(s => s.Type == "audio").Summary, StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public async Task StreamSelection_KeepsExactlyTheChosenTracks()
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
            var srt = Path.Combine(dir, "sub.srt");
            await File.WriteAllTextAsync(srt, "1\n00:00:00,000 --> 00:00:01,000\nCiao\n");
            var source = Path.Combine(dir, "multi.mkv");
            Assert.Equal(0, await new JobRunner().RunAsync(ffmpeg, new[]
            {
                "-hide_banner", "-y",
                "-f", "lavfi", "-i", "testsrc2=size=320x240:rate=25:duration=1",
                "-f", "lavfi", "-i", "testsrc=size=640x360:rate=25:duration=1",
                "-f", "lavfi", "-i", "sine=frequency=440:duration=1",
                "-f", "lavfi", "-i", "sine=frequency=880:duration=1",
                "-i", srt,
                "-map", "0", "-map", "1", "-map", "2", "-map", "3", "-map", "4",
                "-c:v", "ffv1", "-c:a", "flac", "-c:s", "srt", "-metadata:s:a:1", "language=eng", source,
            }));

            var ffprobe = Path.Combine(Path.GetDirectoryName(ffmpeg)!, Introspection.FfmpegLocator.ExecutableName("ffprobe"));
            var prober = new MediaProber(new Introspection.ProcessRunner());
            var input = await prober.ProbeAsync(ffprobe, source);
            Assert.Equal(5, input.Streams.Count);

            var target = Path.Combine(dir, "out.mkv");
            var job = new JobSpec
            {
                Input = source, Target = target, Streams = new[] { 1, 3, 4 }, CopySubtitles = true,
                VideoMode = StreamMode.Encode, VideoEncoder = "ffv1", AudioMode = StreamMode.Copy,
            };
            var log = new List<string>();
            var runner = new JobRunner();
            runner.LogLine += log.Add;
            Assert.True(await runner.RunAsync(ffmpeg, CommandBuilder.Build(job)) == 0, string.Join(Environment.NewLine, log));

            var result = await prober.ProbeAsync(ffprobe, target);
            output.WriteLine(string.Join(Environment.NewLine, result.Streams.Select(s => s.Summary)));
            Assert.Equal(new[] { "video", "audio", "subtitle" }, result.Streams.Select(s => s.Type));
            Assert.Equal(640, result.Streams[0].Width);
            Assert.Equal("eng", result.Streams[1].Language);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public async Task Stop_EndsAnEndlessJobGracefully()
    {
        if (FfmpegPath is not { } ffmpeg)
        {
            output.WriteLine("MAGICFF_FFMPEG not set: skipped.");
            return;
        }

        var runner = new JobRunner();
        var firstReport = new TaskCompletionSource();
        runner.Progress += _ => firstReport.TrySetResult();
        var run = runner.RunAsync(ffmpeg, new[] { "-hide_banner", "-re", "-f", "lavfi", "-i", "testsrc2=rate=25", "-f", "null", "-" });

        await firstReport.Task.WaitAsync(TimeSpan.FromSeconds(20));
        var stopwatch = Stopwatch.StartNew();
        await runner.StopAsync();
        var exit = await run.WaitAsync(TimeSpan.FromSeconds(10));

        output.WriteLine($"exit {exit} after {stopwatch.ElapsedMilliseconds} ms");
        Assert.Equal(0, exit); // "q" makes ffmpeg finish normally.
        Assert.False(runner.IsRunning);
    }
}
