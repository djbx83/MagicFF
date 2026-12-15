using System;
using System.IO;
using System.Text.Json;

namespace MagicFF.App.Services;

public sealed record AppSettings
{
    public string? FfmpegPath { get; init; }

    /// <summary>Dark, Light or System.</summary>
    public string Theme { get; init; } = "Dark";
}

/// <summary>Per-user settings stored as JSON under LocalApplicationData/MagicFF.</summary>
public sealed class AppSettingsStore
{
    private readonly string _file;

    public AppSettingsStore(string? file = null)
    {
        _file = file ?? Path.Combine(AppPaths.DataDirectory, "settings.json");
    }

    public AppSettings Load()
    {
        try
        {
            return File.Exists(_file)
                ? JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(_file)) ?? new AppSettings()
                : new AppSettings();
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            return new AppSettings();
        }
    }

    public void Save(AppSettings settings)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
            File.WriteAllText(_file, JsonSerializer.Serialize(settings));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Settings are a convenience; failing to save them must not break the app.
        }
    }
}
