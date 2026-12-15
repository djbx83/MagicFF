using System.Reflection;

namespace MagicFF.App.Services;

/// <summary>Name, version and maker of the app, from the assembly (set in Directory.Build.props).</summary>
public static class AppInfo
{
    private static readonly Assembly Self = typeof(AppInfo).Assembly;

    /// <summary>"0.1.0", without the "+commit" that the SDK appends.</summary>
    public static string Version { get; } =
        (Self.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "0.0.0").Split('+')[0];

    public static string Company { get; } = Self.GetCustomAttribute<AssemblyCompanyAttribute>()?.Company ?? string.Empty;

    public static string Copyright { get; } = Self.GetCustomAttribute<AssemblyCopyrightAttribute>()?.Copyright ?? string.Empty;

    /// <summary>The start of the line at the bottom of the sidebar; the company follows as a link.</summary>
    public static string Footer { get; } = $"MagicFF {Version}  ·";

    public const string SourceUrl = "https://github.com/djbx83/MagicFF";

    public const string WebsiteUrl = "https://www.fblab.it";
}
