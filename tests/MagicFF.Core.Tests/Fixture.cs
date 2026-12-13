namespace MagicFF.Core.Tests;

/// <summary>Access to the ffmpeg output captured in Fixtures/ (see tools/capture-fixtures.ps1).</summary>
internal static class Fixture
{
    public static string Directory => Path.Combine(AppContext.BaseDirectory, "Fixtures");

    public static string Read(string fileName) => File.ReadAllText(Path.Combine(Directory, fileName));

    public static IEnumerable<string> HelpFiles() =>
        System.IO.Directory.EnumerateFiles(Directory, "help_*.txt").Select(Path.GetFileName).OfType<string>();
}
