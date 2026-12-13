using System.ComponentModel;
using MagicFF.Core.Introspection.Parsers;
using MagicFF.Core.Model;

namespace MagicFF.Core.Introspection;

public enum LocatorSource
{
    Configured,
    Path,
    AppDirectory,
}

public sealed record LocatedTool(string Path, VersionInfo Version, LocatorSource Source);

/// <summary>
/// Finds ffmpeg/ffprobe: user-configured path, then PATH, then the application folder.
/// A candidate is accepted only if "-version" prints "&lt;tool&gt; version ...".
/// </summary>
public sealed class FfmpegLocator
{
    private readonly ProcessRunner _runner;
    private readonly TimeSpan _timeout;

    public FfmpegLocator(ProcessRunner runner, TimeSpan? timeout = null)
    {
        _runner = runner;
        _timeout = timeout ?? TimeSpan.FromSeconds(15);
    }

    public static string ExecutableName(string toolName) =>
        OperatingSystem.IsWindows() ? toolName + ".exe" : toolName;

    /// <summary>Candidate paths in priority order (no validation, duplicates removed).</summary>
    public static IReadOnlyList<(string Path, LocatorSource Source)> GetCandidates(
        string toolName, string? configuredPath, string? pathVariable, string appDirectory)
    {
        var exe = ExecutableName(toolName);
        var result = new List<(string, LocatorSource)>();
        var seen = new HashSet<string>(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);

        void Add(string candidate, LocatorSource source)
        {
            if (candidate.Length > 0 && seen.Add(System.IO.Path.GetFullPath(candidate)))
            {
                result.Add((candidate, source));
            }
        }

        if (!string.IsNullOrWhiteSpace(configuredPath))
        {
            var configured = configuredPath.Trim().Trim('"');
            Add(Directory.Exists(configured) ? System.IO.Path.Combine(configured, exe) : configured, LocatorSource.Configured);
        }

        foreach (var dir in (pathVariable ?? string.Empty).Split(System.IO.Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            var clean = dir.Trim().Trim('"');
            if (clean.Length > 0)
            {
                Add(System.IO.Path.Combine(clean, exe), LocatorSource.Path);
            }
        }

        Add(System.IO.Path.Combine(appDirectory, exe), LocatorSource.AppDirectory);
        return result;
    }

    public async Task<LocatedTool?> LocateAsync(string toolName, string? configuredPath, CancellationToken cancellationToken = default)
    {
        var candidates = GetCandidates(
            toolName, configuredPath, Environment.GetEnvironmentVariable("PATH"), AppContext.BaseDirectory);
        foreach (var (path, source) in candidates)
        {
            var located = await ValidateAsync(toolName, path, source, cancellationToken).ConfigureAwait(false);
            if (located is not null)
            {
                return located;
            }
        }

        return null;
    }

    /// <summary>Runs "-version" on <paramref name="path"/>; null when it is not a working <paramref name="toolName"/>.</summary>
    public async Task<LocatedTool?> ValidateAsync(
        string toolName, string path, LocatorSource source, CancellationToken cancellationToken = default)
    {
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            var result = await _runner.RunAsync(path, ["-hide_banner", "-version"], _timeout, cancellationToken)
                .ConfigureAwait(false);
            var version = VersionParser.Parse(result.StandardOutput.Length > 0 ? result.StandardOutput : result.StandardError);
            return result.ExitCode == 0 && string.Equals(version.Program, toolName, StringComparison.Ordinal)
                ? new LocatedTool(System.IO.Path.GetFullPath(path), version, source)
                : null;
        }
        catch (Exception ex) when (ex is Win32Exception or TimeoutException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
