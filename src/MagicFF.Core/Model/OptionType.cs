namespace MagicFF.Core.Model;

/// <summary>AVOption value types. <see cref="Unknown"/> keeps the raw token in <see cref="Option.RawType"/>.</summary>
public enum OptionType
{
    /// <summary>The option line carried no type token.</summary>
    None,
    Unknown,
    Flags,
    Int,
    Int64,
    UInt,
    UInt64,
    Double,
    Float,
    String,
    Rational,
    Binary,
    Dictionary,
    ImageSize,
    PixelFormat,
    SampleFormat,
    VideoRate,
    Duration,
    Color,
    ChannelLayout,
    Boolean,
}

public static class OptionTypes
{
    private static readonly Dictionary<string, OptionType> Map = new(StringComparer.Ordinal)
    {
        ["flags"] = OptionType.Flags,
        ["int"] = OptionType.Int,
        ["int64"] = OptionType.Int64,
        ["uint"] = OptionType.UInt,
        ["uint64"] = OptionType.UInt64,
        ["double"] = OptionType.Double,
        ["float"] = OptionType.Float,
        ["string"] = OptionType.String,
        ["rational"] = OptionType.Rational,
        ["binary"] = OptionType.Binary,
        ["dictionary"] = OptionType.Dictionary,
        ["image_size"] = OptionType.ImageSize,
        ["pix_fmt"] = OptionType.PixelFormat,
        ["sample_fmt"] = OptionType.SampleFormat,
        ["video_rate"] = OptionType.VideoRate,
        ["duration"] = OptionType.Duration,
        ["color"] = OptionType.Color,
        ["channel_layout"] = OptionType.ChannelLayout,
        ["boolean"] = OptionType.Boolean,
        ["bool"] = OptionType.Boolean,
    };

    /// <summary>Maps the token found between angle brackets; null means no token.</summary>
    public static OptionType FromToken(string? rawType) =>
        rawType is null ? OptionType.None
        : Map.TryGetValue(rawType, out var type) ? type
        : OptionType.Unknown;
}
