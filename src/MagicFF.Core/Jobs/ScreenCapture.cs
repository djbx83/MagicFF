using System.Globalization;
using System.Text.RegularExpressions;
using MagicFF.Core.Introspection;

namespace MagicFF.Core.Jobs;

/// <summary>A DirectShow capture device listed by "ffmpeg -list_devices true -f dshow -i dummy".</summary>
public sealed record CaptureDevice(string Name, string Type, string AlternativeName);

/// <summary>Builds screen / window capture inputs from what the build offers (gfxcapture, else gdigrab).</summary>
public static partial class ScreenCapture
{
    /// <summary>
    /// Windows Graphics Capture source: one window (by handle) or one monitor (by index).
    /// Frames live on the GPU, so they are downloaded to system memory as BGRA.
    /// </summary>
    public static string GfxCaptureGraph(long? windowHandle, int? monitorIndex, string frameRate, bool cursor)
    {
        var options = new Dictionary<string, string>();
        if (windowHandle is { } hwnd)
        {
            options["hwnd"] = hwnd.ToString(CultureInfo.InvariantCulture);
        }
        else
        {
            options["monitor_idx"] = (monitorIndex ?? 0).ToString(CultureInfo.InvariantCulture);
        }

        options["max_framerate"] = frameRate;
        options["capture_cursor"] = cursor ? "1" : "0";
        return SignalGenerator.Filter("gfxcapture", options) + ",hwdownload,format=bgra";
    }

    /// <summary>gdigrab input ("-f gdigrab ... -i desktop" or "title=..."): older, CPU-based fallback.</summary>
    public static (IReadOnlyList<string> InputOptions, string Input) GdiGrab(string? windowTitle, string frameRate, bool cursor) =>
        (new[] { "-framerate", frameRate, "-draw_mouse", cursor ? "1" : "0" },
         windowTitle is null ? "desktop" : "title=" + windowTitle);

    /// <summary>Parses the dshow device list (it is printed on stderr, as log lines).</summary>
    public static IReadOnlyList<CaptureDevice> ParseDshowDevices(string output)
    {
        var devices = new List<CaptureDevice>();
        foreach (var raw in output.Split('\n'))
        {
            var line = LogPrefix().Replace(raw.TrimEnd('\r'), string.Empty);
            if (DeviceLine().Match(line) is { Success: true } device)
            {
                devices.Add(new CaptureDevice(device.Groups["name"].Value, device.Groups["type"].Value, string.Empty));
            }
            else if (AlternativeLine().Match(line) is { Success: true } alt && devices.Count > 0)
            {
                devices[^1] = devices[^1] with { AlternativeName = alt.Groups["alt"].Value };
            }
        }

        return devices;
    }

    /// <summary>Runs the dshow listing (ffmpeg exits with an error after listing: that is expected).</summary>
    public static async Task<IReadOnlyList<CaptureDevice>> ListDshowDevicesAsync(
        ProcessRunner runner, string ffmpegPath, CancellationToken cancellationToken = default)
    {
        var result = await runner.RunAsync(
            ffmpegPath,
            ["-hide_banner", "-list_devices", "true", "-f", "dshow", "-i", "dummy"],
            TimeSpan.FromSeconds(20),
            cancellationToken).ConfigureAwait(false);
        return ParseDshowDevices(result.StandardError + "\n" + result.StandardOutput);
    }

    [GeneratedRegex(@"^\[[^\]]+@ [0-9a-fA-Fx]+\]\s?")]
    private static partial Regex LogPrefix();

    [GeneratedRegex("^\"(?<name>.+)\" \\((?<type>[a-z]+)\\)\\s*$")]
    private static partial Regex DeviceLine();

    [GeneratedRegex("^\\s+Alternative name \"(?<alt>.+)\"\\s*$")]
    private static partial Regex AlternativeLine();
}
