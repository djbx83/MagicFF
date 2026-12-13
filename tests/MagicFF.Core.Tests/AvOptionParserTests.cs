using MagicFF.Core.Introspection.Parsers;
using MagicFF.Core.Model;

namespace MagicFF.Core.Tests;

public class AvOptionParserTests
{
    private static ComponentDetail Load(string file, ComponentKind kind, string name) =>
        AvOptionParser.Parse(Fixture.Read(file), kind, name);

    public static TheoryData<string> HelpFiles()
    {
        var data = new TheoryData<string>();
        foreach (var file in Fixture.HelpFiles())
        {
            data.Add(file);
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(HelpFiles))]
    public void EveryCapturedHelp_ParsesWithoutLogEntries(string file)
    {
        var detail = AvOptionParser.Parse(Fixture.Read(file), ComponentKind.Encoder, file);
        Assert.Empty(detail.ParseLog);
    }

    [Fact]
    public void Libx264_HeaderCapabilitiesAndOptions()
    {
        var d = Load("help_encoder_libx264.txt", ComponentKind.Encoder, "libx264");

        Assert.Equal("libx264 H.264 / AVC / MPEG-4 AVC / MPEG-4 part 10", d.LongName);
        Assert.Contains("yuv420p", d.Capabilities.Get("Supported pixel formats"));
        Assert.Equal(new[] { "dr1", "delay", "threads", "reorderedopaque", "reconframe" }, d.Capabilities.Get("General capabilities"));
        Assert.All(d.Options, o => Assert.Equal("libx264", o.Section));

        var crf = d.Options.Single(o => o.Name == "crf");
        Assert.Equal(OptionType.Float, crf.Type);
        Assert.Equal("-1", crf.Min);
        Assert.Equal("FLT_MAX", crf.Max);
        Assert.Equal("-1", crf.Default);
        Assert.Equal(new[] { 'E', 'T', 'V' }, crf.Flags);
        Assert.Equal("Select the quality for constant quality mode", crf.Description);

        var preset = d.Options.Single(o => o.Name == "preset");
        Assert.Equal("\"medium\"", preset.Default);
        Assert.Null(preset.Min);

        var bBias = d.Options.Single(o => o.Name == "b-bias");
        Assert.Equal("INT_MIN", bBias.Min);
        Assert.Equal("INT_MIN", bBias.Default);

        var aq = d.Options.Single(o => o.Name == "aq-mode");
        Assert.Equal(new[] { "none", "variance", "autovariance", "autovariance-biased" }, aq.Constants.Select(c => c.Name));
        Assert.Equal("3", aq.Constants[3].Value);
        Assert.Equal("Auto-variance AQ with bias to dark scenes", aq.Constants[3].Description);
        Assert.Equal(string.Empty, aq.Constants[0].Description);
    }

    [Fact]
    public void Aac_SectionAndSymbolicDefault()
    {
        var d = Load("help_encoder_aac.txt", ComponentKind.Encoder, "aac");

        Assert.Equal(new[] { "fltp" }, d.Capabilities.Get("Supported sample formats"));
        var coder = d.Options.Single(o => o.Name == "aac_coder");
        Assert.Equal("AAC encoder", coder.Section);
        Assert.Equal("nmr", coder.Default);
        Assert.Equal(3, coder.Constants.Count);
    }

    [Fact]
    public void Filter_OptionsWithoutDash_NestedHeaderValues_Notes()
    {
        var amix = Load("help_filter_amix.txt", ComponentKind.Filter, "amix");
        Assert.Equal("Audio mixing.", amix.Description);
        Assert.Equal(new[] { "dynamic (depending on the options)" }, amix.Capabilities.Get("Inputs"));
        Assert.Equal(new[] { "#0: default (audio)" }, amix.Capabilities.Get("Outputs"));
        Assert.Equal(new[] { "inputs", "duration", "dropout_transition", "weights", "normalize" }, amix.Options.Select(o => o.Name));
        Assert.Equal("\"1 1\"", amix.Options.Single(o => o.Name == "weights").Default);
        Assert.Equal(3, amix.Options.Single(o => o.Name == "duration").Constants.Count);

        var overlay = Load("help_filter_overlay.txt", ComponentKind.Filter, "overlay");
        Assert.Equal(new[] { "#0: main (video)", "#1: overlay (video)" }, overlay.Capabilities.Get("Inputs"));
        Assert.Contains(overlay.Notes, n => n.Contains("timeline", StringComparison.Ordinal));
    }

    [Fact]
    public void Scale_FlagsConstantsWithoutValue_AndSecondSection()
    {
        var d = Load("help_filter_scale.txt", ComponentKind.Filter, "scale");

        var sws = d.Options.Single(o => o.Name == "sws_flags");
        Assert.Equal(OptionType.Flags, sws.Type);
        Assert.NotEqual("scale", sws.Section);
        var fast = sws.Constants.Single(c => c.Name == "fast_bilinear");
        Assert.Null(fast.Value);
        Assert.Equal("fast bilinear", fast.Description);
        Assert.True(d.Options.Select(o => o.Section).Distinct().Count() >= 2);
    }

    [Fact]
    public void Demuxer_Protocol_Bsf()
    {
        var hls = Load("help_demuxer_hls.txt", ComponentKind.Demuxer, "hls");
        Assert.Equal(OptionType.Dictionary, hls.Options.Single(o => o.Name == "seg_format_options").Type);
        Assert.EndsWith("fmp4\"", hls.Options.Single(o => o.Name == "allowed_extensions").Default, StringComparison.Ordinal);

        var http = Load("help_protocol_http.txt", ComponentKind.Protocol, "http");
        Assert.Null(http.Title);
        var size = http.Options.Single(o => o.Name == "request_size");
        Assert.Equal(OptionType.Int64, size.Type);
        Assert.Equal("I64_MAX", size.Max);
        Assert.Equal(new[] { 'D', 'E' }, http.Options.Single(o => o.Name == "http_proxy").Flags);

        var bsf = Load("help_bsf_h264_mp4toannexb.txt", ComponentKind.BitstreamFilter, "h264_mp4toannexb");
        Assert.Equal(new[] { "h264" }, bsf.Capabilities.Get("Supported codecs"));
        Assert.Empty(bsf.Options);

        var mp4 = Load("help_muxer_mp4.txt", ComponentKind.Muxer, "mp4");
        Assert.Equal(new[] { "mp4" }, mp4.Capabilities.Get("Common extensions"));
        Assert.Equal(new[] { "video/mp4" }, mp4.Capabilities.Get("Mime type"));
    }

    [Fact]
    public void ArrayTypes_GluedToFlags()
    {
        var sink = Load("help_filter_buffersink.txt", ComponentKind.Filter, "buffersink");
        var pixFmts = sink.Options.Single(o => o.Name == "pixel_formats");
        Assert.True(pixFmts.IsArray);
        Assert.Equal(OptionType.PixelFormat, pixFmts.Type);
        Assert.Equal("pix_fmt", pixFmts.RawType);
        Assert.Equal(new[] { 'F', 'V' }, pixFmts.Flags);
        Assert.Equal("array of supported pixel formats", pixFmts.Description);

        var asink = Load("help_filter_abuffersink.txt", ComponentKind.Filter, "abuffersink");
        var layouts = asink.Options.Single(o => o.Name == "channel_layouts");
        Assert.True(layouts.IsArray);
        Assert.Equal(OptionType.ChannelLayout, layouts.Type);

        var sideData = Load("help_bsf_side_data.txt", ComponentKind.BitstreamFilter, "side_data");
        var withConstants = sideData.Options.Where(o => o.Constants.Any(c => c.Name == "quality_stats")).ToArray();
        Assert.Equal(2, withConstants.Length);
        Assert.All(withConstants, o => Assert.True(o.Constants.Count > 30));
        Assert.Equal("8", withConstants[1].Constants.Single(c => c.Name == "quality_stats").Value);
        Assert.Equal(new[] { 'A', 'B', 'S', 'V' }, withConstants[1].Constants[0].Flags);
    }

    [Fact]
    public void ConstantNamesWithSpaces()
    {
        const string text = """
            Filter test
            test AVOptions:
               preset            <int>        ..F.A...... Set preset (from -1 to 17) (default custom)
                 custom          -1           ..F.A......
                 deep bass       6            ..F.A...... boost
                 vocal booster   17           ..F.A......
            """;
        var d = AvOptionParser.Parse(text, ComponentKind.Filter, "test");

        Assert.Empty(d.ParseLog);
        var constants = d.Options.Single().Constants;
        Assert.Equal(new[] { "custom", "deep bass", "vocal booster" }, constants.Select(c => c.Name));
        Assert.Equal(new[] { "-1", "6", "17" }, constants.Select(c => c.Value));
        Assert.Equal("boost", constants[1].Description);
    }

    [Fact]
    public void FilterWithoutOptions_TimelineNoticeIsANote()
    {
        var d = Load("help_filter_swapuv.txt", ComponentKind.Filter, "swapuv");

        Assert.Empty(d.Options);
        Assert.Contains(d.Notes, n => n.Contains("timeline", StringComparison.Ordinal));
    }

    [Fact]
    public void UnknownType_VariableFlagWidths_AndGarbage()
    {
        const string text = """
            Encoder test [Test]:
                Weird header: a b
            test AVOptions:
              -six               <int>        E..V.. six-char flags (from 0 to 10) (default 5)
              -eight             <float>      E..V.... eight-char flags (default 0.500000)
              -future            <quantum>    E..V....... a new type
                 one             1            E..V....... first
              -bare                           E..V....... no type at all
            this line is garbage but tolerated
              !!!
            """;
        var d = AvOptionParser.Parse(text, ComponentKind.Encoder, "test");

        Assert.Equal(new[] { "a", "b" }, d.Capabilities.Get("Weird header"));
        Assert.Equal(new[] { "six", "eight", "future", "bare" }, d.Options.Select(o => o.Name));
        Assert.Equal("10", d.Options[0].Max);
        Assert.Equal("5", d.Options[0].Default);
        Assert.Equal("0.500000", d.Options[1].Default);

        var future = d.Options[2];
        Assert.Equal(OptionType.Unknown, future.Type);
        Assert.Equal("quantum", future.RawType);
        Assert.Single(future.Constants);

        Assert.Equal(OptionType.None, d.Options[3].Type);
        Assert.Null(d.Options[3].RawType);

        Assert.Single(d.Notes);
        Assert.Single(d.ParseLog);
    }
}
