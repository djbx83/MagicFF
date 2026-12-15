using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace MagicFF.App.Services;

/// <summary>Every choice of the Job screen, by value, so it can be saved and recalled.</summary>
public sealed record JobPreset
{
    public int Version { get; init; } = 1;

    public string SourceKind { get; init; } = "file";

    public string Input { get; init; } = string.Empty;

    public string Duration { get; init; } = string.Empty;

    public bool ReadAtNativeRate { get; init; }

    /// <summary>Indexes of the source tracks to take; null = the suggested ones.</summary>
    public List<int>? Streams { get; init; }

    public string VideoGenerator { get; init; } = string.Empty;

    public Dictionary<string, string> VideoGeneratorOptions { get; init; } = [];

    public string AudioGenerator { get; init; } = string.Empty;

    public Dictionary<string, string> AudioGeneratorOptions { get; init; } = [];

    public string GeneratorSize { get; init; } = string.Empty;

    public string GeneratorRate { get; init; } = string.Empty;

    public string Caption { get; init; } = string.Empty;

    public bool ShowTimecode { get; init; }

    public bool ShowClock { get; init; }

    public string CaptureMode { get; init; } = string.Empty;

    public string CaptureMonitor { get; init; } = string.Empty;

    /// <summary>Window title (handles change at every start of the application).</summary>
    public string CaptureWindowTitle { get; init; } = string.Empty;

    public string CaptureRate { get; init; } = string.Empty;

    public bool CaptureCursor { get; init; } = true;

    public string CaptureAudio { get; init; } = string.Empty;

    public string DestinationKind { get; init; } = string.Empty;

    public string Format { get; init; } = string.Empty;

    public Dictionary<string, string> FormatOptions { get; init; } = [];

    public string Target { get; init; } = string.Empty;

    public string VideoMode { get; init; } = string.Empty;

    public string VideoEncoder { get; init; } = string.Empty;

    public Dictionary<string, string> VideoOptions { get; init; } = [];

    public string PixelFormat { get; init; } = string.Empty;

    public string Resolution { get; init; } = string.Empty;

    public string CustomWidth { get; init; } = string.Empty;

    public string CustomHeight { get; init; } = string.Empty;

    public string Fit { get; init; } = string.Empty;

    public string FrameRate { get; init; } = string.Empty;

    public string CustomFrameRate { get; init; } = string.Empty;

    public bool Deinterlace { get; init; }

    public string VideoBitrate { get; init; } = string.Empty;

    public string AudioMode { get; init; } = string.Empty;

    public string AudioEncoder { get; init; } = string.Empty;

    public Dictionary<string, string> AudioOptions { get; init; } = [];

    public string SampleRate { get; init; } = string.Empty;

    public string Channels { get; init; } = string.Empty;

    public string AudioBitrate { get; init; } = string.Empty;

    public string RestartPolicy { get; init; } = string.Empty;

    public string RestartDelay { get; init; } = string.Empty;

    public string MaxRestarts { get; init; } = string.Empty;

    public string StallSeconds { get; init; } = string.Empty;

    /// <summary>Normal or AboveNormal; empty in presets saved before it existed (the destination decides).</summary>
    public string Priority { get; init; } = string.Empty;

    /// <summary>A small picture of the output on the dashboard (small JPEGs written by the same ffmpeg, read once a second).</summary>
    public bool ShowPreview { get; init; } = true;
}

/// <summary>A worker as saved between sessions.</summary>
public sealed record WorkerState
{
    public string Name { get; init; } = string.Empty;

    public bool AutoStart { get; init; }

    public JobPreset Job { get; init; } = new();
}

/// <summary>The list of workers, in %LOCALAPPDATA%/MagicFF/workers.json.</summary>
public sealed class WorkerStore
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public WorkerStore(string? path = null)
    {
        Path = path ?? System.IO.Path.Combine(AppPaths.DataDirectory, "workers.json");
    }

    public string Path { get; }

    public IReadOnlyList<WorkerState> Load()
    {
        try
        {
            return File.Exists(Path) ? JsonSerializer.Deserialize<List<WorkerState>>(File.ReadAllText(Path), Json) ?? [] : [];
        }
        catch (Exception ex) when (ex is JsonException or IOException)
        {
            return [];
        }
    }

    public void Save(IEnumerable<WorkerState> workers)
    {
        System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);
        var temp = Path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(workers.ToList(), Json));
        File.Move(temp, Path, overwrite: true);
    }
}

/// <summary>Presets as JSON files in %LOCALAPPDATA%/MagicFF/presets (one file per preset).</summary>
public sealed class PresetStore
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public PresetStore(string? directory = null)
    {
        Directory = directory ?? Path.Combine(AppPaths.DataDirectory, "presets");
    }

    public string Directory { get; }

    public IReadOnlyList<string> List() =>
        System.IO.Directory.Exists(Directory)
            ? System.IO.Directory.EnumerateFiles(Directory, "*.json")
                .Select(f => ReadName(f))
                .OfType<string>()
                .Order(StringComparer.CurrentCultureIgnoreCase)
                .ToArray()
            : [];

    public JobPreset? Load(string name)
    {
        var path = PathFor(name);
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<PresetFile>(File.ReadAllText(path), Json)?.Preset;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public void Save(string name, JobPreset preset)
    {
        System.IO.Directory.CreateDirectory(Directory);
        var path = PathFor(name);
        var temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(new PresetFile { Name = name, Preset = preset }, Json));
        File.Move(temp, path, overwrite: true);
    }

    public void Delete(string name)
    {
        var path = PathFor(name);
        if (File.Exists(path))
        {
            File.Delete(path);
        }
    }

    private string PathFor(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var safe = new string(name.Trim().Select(c => invalid.Contains(c) ? '_' : c).ToArray());
        return Path.Combine(Directory, safe + ".json");
    }

    private static string? ReadName(string path)
    {
        try
        {
            return JsonSerializer.Deserialize<PresetFile>(File.ReadAllText(path), Json)?.Name;
        }
        catch (Exception ex) when (ex is JsonException or IOException)
        {
            return null;
        }
    }

    private sealed record PresetFile
    {
        public string Name { get; init; } = string.Empty;

        public JobPreset Preset { get; init; } = new();
    }
}
