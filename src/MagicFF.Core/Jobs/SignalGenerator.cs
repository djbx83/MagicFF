using System.Text;

namespace MagicFF.Core.Jobs;

/// <summary>Text drawn over a generated test picture (needs the drawtext filter).</summary>
public sealed record TextOverlay
{
    /// <summary>Caption shown at the top, drawn literally (no % expansion).</summary>
    public string Caption { get; init; } = string.Empty;

    /// <summary>Running timecode at the bottom (HH:MM:SS:FF).</summary>
    public bool Timecode { get; init; }

    /// <summary>Wall clock (local time) in the top-left corner.</summary>
    public bool Clock { get; init; }

    /// <summary>Frame rate for the timecode; must match the picture rate.</summary>
    public string Rate { get; init; } = "25";

    /// <summary>A font file for drawtext; null lets fontconfig pick its default font.</summary>
    public string? FontFile { get; init; } = DefaultFontFile();

    /// <summary>A common sans font on Windows, where fontconfig usually has no configuration.</summary>
    public static string? DefaultFontFile()
    {
        if (!OperatingSystem.IsWindows())
        {
            return null;
        }

        var fonts = Environment.GetFolderPath(Environment.SpecialFolder.Fonts);
        return new[] { "arial.ttf", "segoeui.ttf", "verdana.ttf" }
            .Select(f => Path.Combine(fonts, f))
            .FirstOrDefault(File.Exists)?.Replace('\\', '/');
    }

    public bool IsEmpty => Caption.Trim().Length == 0 && !Timecode && !Clock;
}

/// <summary>
/// Builds lavfi graphs for test signals from the source filters of the build (smptebars, testsrc2, sine...).
/// Values are escaped for both filtergraph levels, so any text can be passed.
/// </summary>
public static class SignalGenerator
{
    /// <summary>"name=k=v:k=v[,drawtext=...]" for "-f lavfi -i".</summary>
    public static string Graph(string filter, IReadOnlyDictionary<string, string> options, TextOverlay? overlay = null)
    {
        var graph = new StringBuilder(Filter(filter, options));
        if (overlay is { IsEmpty: false })
        {
            foreach (var drawtext in Overlays(overlay))
            {
                graph.Append(',').Append(drawtext);
            }
        }

        return graph.ToString();
    }

    /// <summary>One filter with its options, escaped for the filtergraph parser.</summary>
    public static string Filter(string name, IEnumerable<KeyValuePair<string, string>> options)
    {
        var args = options
            .Where(o => !string.IsNullOrWhiteSpace(o.Value))
            .Select(o => $"{o.Key}={EscapeGraph(EscapeOption(o.Value.Trim()))}")
            .ToArray();
        return args.Length == 0 ? name : $"{name}={string.Join(':', args)}";
    }

    /// <summary>First level: the option parser splits on ':' and honours \ and '.</summary>
    public static string EscapeOption(string value) => Escape(value, "\\':");

    /// <summary>Second level: the graph parser splits on , ; [ ] and honours \ and '.</summary>
    public static string EscapeGraph(string value) => Escape(value, "\\'[],;");

    private static string Escape(string value, string special)
    {
        var builder = new StringBuilder(value.Length + 8);
        foreach (var c in value)
        {
            if (special.Contains(c))
            {
                builder.Append('\\');
            }

            builder.Append(c);
        }

        return builder.ToString();
    }

    private static IEnumerable<string> Overlays(TextOverlay overlay)
    {
        var box = new Dictionary<string, string>
        {
            ["fontcolor"] = "white",
            ["box"] = "1",
            ["boxcolor"] = "black@0.6",
            ["boxborderw"] = "12",
            ["fontsize"] = "h/14",
        };
        if (overlay.FontFile is not null)
        {
            box["fontfile"] = overlay.FontFile;
        }

        if (overlay.Caption.Trim().Length > 0)
        {
            // Shrink long captions so they fit the width (about 0.6 em per character).
            var caption = overlay.Caption.Trim();
            yield return Filter("drawtext", new Dictionary<string, string>(box)
            {
                ["expansion"] = "none",
                ["text"] = caption,
                ["fontsize"] = $"min(h/12,w*1.5/{Math.Max(caption.Length, 1)})",
                ["x"] = "(w-text_w)/2",
                ["y"] = "h*0.15",
            });
        }

        if (overlay.Timecode)
        {
            yield return Filter("drawtext", new Dictionary<string, string>(box)
            {
                ["timecode"] = "00:00:00:00",
                ["timecode_rate"] = overlay.Rate,
                ["x"] = "(w-text_w)/2",
                ["y"] = "h*0.80",
            });
        }

        if (overlay.Clock)
        {
            yield return Filter("drawtext", new Dictionary<string, string>(box)
            {
                ["text"] = @"%{localtime:%H\:%M\:%S}", // the expansion splits its arguments on ':' too
                ["fontsize"] = "h/20",
                ["x"] = "w*0.03",
                ["y"] = "h*0.03",
            });
        }
    }
}
