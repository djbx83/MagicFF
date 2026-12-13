using System;
using System.IO;
using System.Text.Json;

namespace FfGui.App.Services;

public sealed record AppSettings
{
    public string? FfmpegPath { get; init; }
}

/// <summary>Per-user settings stored as JSON under LocalApplicationData/FfGui.</summary>
public sealed class AppSettingsStore
{
    private readonly string _file;

    public AppSettingsStore(string? file = null)
    {
        _file = file ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FfGui", "settings.json");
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
