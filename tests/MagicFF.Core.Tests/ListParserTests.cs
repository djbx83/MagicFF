using MagicFF.Core.Introspection.Parsers;
using MagicFF.Core.Model;

namespace MagicFF.Core.Tests;

public class ListParserTests
{
    [Theory]
    [InlineData("encoders.txt", ComponentKind.Encoder)]
    [InlineData("decoders.txt", ComponentKind.Decoder)]
    [InlineData("muxers.txt", ComponentKind.Muxer)]
    [InlineData("demuxers.txt", ComponentKind.Demuxer)]
    [InlineData("filters.txt", ComponentKind.Filter)]
    public void LegendLists_ParseEveryRow_WithoutLogEntries(string file, ComponentKind kind)
    {
        var log = new List<string>();
        var components = LegendListParser.Parse(Fixture.Read(file), kind, log);

        Assert.Empty(log);
        Assert.True(components.Count > 50, $"only {components.Count} rows");
        Assert.All(components, c => Assert.False(string.IsNullOrWhiteSpace(c.Name)));
        Assert.All(components, c => Assert.Equal(kind, c.Kind));
    }

    [Fact]
    public void Encoders_FlagsComeFromLegend()
    {
        var encoders = LegendListParser.Parse(Fixture.Read("encoders.txt"), ComponentKind.Encoder, new List<string>());

        var x264 = Assert.Single(encoders, c => c.Name == "libx264");
        Assert.Contains("Video", x264.Flags);
        Assert.DoesNotContain("Audio", x264.Flags);
        Assert.Contains("H.264", x264.Description, StringComparison.Ordinal);

        var aac = Assert.Single(encoders, c => c.Name == "aac");
        Assert.Contains("Audio", aac.Flags);

        var svt = Assert.Single(encoders, c => c.Name == "libsvtav1");
        Assert.DoesNotContain("Supports direct rendering method 1", svt.Flags);
    }

    [Fact]
    public void Demuxers_AliasesAndDeviceFlag()
    {
        var demuxers = LegendListParser.Parse(Fixture.Read("demuxers.txt"), ComponentKind.Demuxer, new List<string>());

        var mov = Assert.Single(demuxers, c => c.Name == "mov");
        Assert.Equal(new[] { "mp4", "m4a", "3gp", "3g2", "mj2" }, mov.Aliases);
        Assert.Equal("QuickTime / MOV", mov.Description);
        Assert.DoesNotContain("Is a device", mov.Flags);

        var dshow = Assert.Single(demuxers, c => c.Name == "dshow");
        Assert.Contains("Is a device", dshow.Flags);
        Assert.Contains("Demuxing supported", dshow.Flags);
    }

    [Fact]
    public void Muxers_SpacesAsAbsentFlags()
    {
        var muxers = LegendListParser.Parse(Fixture.Read("muxers.txt"), ComponentKind.Muxer, new List<string>());

        var g2 = Assert.Single(muxers, c => c.Name == "3g2");
        Assert.Equal(new[] { "Muxing supported" }, g2.Flags);
    }

    [Fact]
    public void Filters_IoFieldAndShorterFlagBlock()
    {
        var filters = LegendListParser.Parse(Fixture.Read("filters.txt"), ComponentKind.Filter, new List<string>());

        var aap = Assert.Single(filters, c => c.Name == "aap");
        Assert.Equal("AA->A", aap.FilterIo);
        Assert.Contains("Timeline support", aap.Flags);
        Assert.Contains("Slice threading", aap.Flags);

        var src = Assert.Single(filters, c => c.Name == "aevalsrc");
        Assert.Equal("|->A", src.FilterIo);
        Assert.Empty(src.Flags);

        var scale = Assert.Single(filters, c => c.Name == "scale");
        Assert.Equal("V->V", scale.FilterIo);
    }

    [Fact]
    public void LegendParser_AdaptsToOtherColumnLayouts()
    {
        // Hypothetical layout: 8 columns, legend indented by 2, an extra column at position 6.
        const string text = """
            Encoders:
              V....... = Video
              A....... = Audio
              ......Z. = Zero-copy
              .......D = Direct rendering
              --------
             V.....ZD fancy,fancy2         Fancy encoder (codec fancy)
             A....... plain                Plain encoder
            """;
        var log = new List<string>();
        var list = LegendListParser.Parse(text, ComponentKind.Encoder, log);

        Assert.Empty(log);
        Assert.Equal(2, list.Count);
        Assert.Equal(new[] { "Video", "Zero-copy", "Direct rendering" }, list[0].Flags);
        Assert.Equal(new[] { "fancy2" }, list[0].Aliases);
        Assert.Equal(new[] { "Audio" }, list[1].Flags);
    }

    [Fact]
    public void LegendParser_IsTolerant()
    {
        const string text = """
            Encoders:
             V..... = Video
             ------
             ???
             V..... ok   fine
            """;
        var log = new List<string>();
        var list = LegendListParser.Parse(text, ComponentKind.Encoder, log);

        Assert.Single(log);
        Assert.Equal("ok", Assert.Single(list).Name);
    }

    [Fact]
    public void Bsfs_And_Hwaccels()
    {
        var log = new List<string>();
        var bsfs = NameListParser.Parse(Fixture.Read("bsfs.txt"), ComponentKind.BitstreamFilter, log);
        var hw = NameListParser.Parse(Fixture.Read("hwaccels.txt"), ComponentKind.HwAccel, log);

        Assert.Empty(log);
        Assert.Contains(bsfs, c => c.Name == "h264_mp4toannexb");
        Assert.Equal(new[] { "cuda", "vaapi", "dxva2", "qsv", "d3d11va", "opencl", "vulkan", "d3d12va", "amf" }, hw.Select(c => c.Name));
    }

    [Fact]
    public void Protocols_InputAndOutput()
    {
        var log = new List<string>();
        var protocols = ProtocolsParser.Parse(Fixture.Read("protocols.txt"), log);

        Assert.Empty(log);
        Assert.Equal(new[] { "Input", "Output" }, protocols.Single(p => p.Name == "http").Flags);
        Assert.Equal(new[] { "Input" }, protocols.Single(p => p.Name == "bluray").Flags);
        Assert.Equal(new[] { "Output" }, protocols.Single(p => p.Name == "icecast").Flags);
    }

    [Fact]
    public void PixelFormats()
    {
        var log = new List<string>();
        var formats = PixelFormatsParser.Parse(Fixture.Read("pix_fmts.txt"), log);

        Assert.Empty(log);
        var yuv = formats.Single(f => f.Name == "yuv420p");
        Assert.Contains("Supported Input  format for conversion", yuv.Flags);
        Assert.Equal("12", yuv.Attributes["BITS_PER_PIXEL"]);
        Assert.Equal("8-8-8", yuv.Attributes["BIT_DEPTHS"]);
        Assert.Contains("Hardware accelerated format", formats.Single(f => f.Name == "cuda").Flags);
        Assert.Contains("Paletted format", formats.Single(f => f.Name == "pal8").Flags);
    }

    [Fact]
    public void SampleFormats()
    {
        var log = new List<string>();
        var formats = SampleFormatsParser.Parse(Fixture.Read("sample_fmts.txt"), log);

        Assert.Empty(log);
        Assert.Equal(13, formats.Count);
        Assert.Equal("32", formats.Single(f => f.Name == "fltp").Attributes["depth"]);
    }

    [Fact]
    public void Version_And_Buildconf()
    {
        var version = VersionParser.Parse(Fixture.Read("version.txt"));

        Assert.Equal("ffmpeg", version.Program);
        Assert.Equal("N-129943-ge31778ac9c-20261212", version.Version);
        Assert.StartsWith("gcc", version.BuiltWith, StringComparison.Ordinal);
        Assert.Contains("--enable-libx264", version.Configuration, StringComparison.Ordinal);
        Assert.Equal("63. 30.100 / 63. 30.100", version.Libraries["libavcodec"]);
        Assert.Equal(7, version.Libraries.Count);

        var buildconf = BuildconfParser.Parse(Fixture.Read("buildconf.txt"));
        Assert.Contains("--enable-libx264", buildconf);
        Assert.DoesNotContain(buildconf, l => l.StartsWith("Exiting", StringComparison.Ordinal));
    }
}
