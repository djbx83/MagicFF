namespace MagicFF.Core.Model;

/// <summary>Kinds of components an ffmpeg build exposes through its listing options.</summary>
public enum ComponentKind
{
    Encoder,
    Decoder,
    Muxer,
    Demuxer,
    Filter,
    BitstreamFilter,
    Protocol,
    PixelFormat,
    SampleFormat,
    HwAccel,
}

public static class ComponentKindExtensions
{
    /// <summary>
    /// The topic accepted by <c>ffmpeg -h &lt;topic&gt;=&lt;name&gt;</c>, or null when the kind has no per-item help.
    /// </summary>
    public static string? HelpTopic(this ComponentKind kind) => kind switch
    {
        ComponentKind.Encoder => "encoder",
        ComponentKind.Decoder => "decoder",
        ComponentKind.Muxer => "muxer",
        ComponentKind.Demuxer => "demuxer",
        ComponentKind.Filter => "filter",
        ComponentKind.BitstreamFilter => "bsf",
        ComponentKind.Protocol => "protocol",
        _ => null,
    };

    public static string DisplayName(this ComponentKind kind) => kind switch
    {
        ComponentKind.Encoder => "Encoders",
        ComponentKind.Decoder => "Decoders",
        ComponentKind.Muxer => "Muxers",
        ComponentKind.Demuxer => "Demuxers",
        ComponentKind.Filter => "Filters",
        ComponentKind.BitstreamFilter => "Bitstream filters",
        ComponentKind.Protocol => "Protocols",
        ComponentKind.PixelFormat => "Pixel formats",
        ComponentKind.SampleFormat => "Sample formats",
        ComponentKind.HwAccel => "Hardware acceleration methods",
        _ => kind.ToString(),
    };
}
