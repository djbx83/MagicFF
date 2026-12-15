using Avalonia;
using Avalonia.Headless;
using MagicFF.App.Tests;

[assembly: AvaloniaTestApplication(typeof(TestApp))]

namespace MagicFF.App.Tests;

/// <summary>The real MagicFF application, rendered in memory (Skia), with its data in a temporary folder.</summary>
public static class TestApp
{
    public static readonly string DataDirectory = Path.Combine(Path.GetTempPath(), "magicff-tests-" + Guid.NewGuid().ToString("N"));

    public static string? Ffmpeg => Environment.GetEnvironmentVariable("MAGICFF_FFMPEG");

    /// <summary>Where screenshots of the views are written (MAGICFF_SHOTS), or null.</summary>
    public static string? Shots => Environment.GetEnvironmentVariable("MAGICFF_SHOTS");

    public static AppBuilder BuildAvaloniaApp()
    {
        Directory.CreateDirectory(DataDirectory);
        Environment.SetEnvironmentVariable("MAGICFF_DATA_DIR", DataDirectory);
        return AppBuilder.Configure<App>()
            .UseSkia()
            .WithInterFont()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
    }
}
