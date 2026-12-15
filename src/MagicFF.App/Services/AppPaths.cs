using System;
using System.IO;

namespace MagicFF.App.Services;

/// <summary>Where MagicFF keeps its files: %LOCALAPPDATA%/MagicFF, or MAGICFF_DATA_DIR when set (tests).</summary>
public static class AppPaths
{
    public static string DataDirectory =>
        Environment.GetEnvironmentVariable("MAGICFF_DATA_DIR") is { Length: > 0 } custom
            ? custom
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MagicFF");
}
