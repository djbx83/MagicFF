using System;
using System.IO;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using MagicFF.App.Services;

namespace MagicFF.App.ViewModels;

/// <summary>The small picture of the output shown on the dashboard, written by the worker's own ffmpeg.</summary>
public sealed partial class JobViewModel
{
    private readonly string _previewId = Guid.NewGuid().ToString("N");
    private DateTime _previewStamp;

    /// <summary>Ask ffmpeg for small JPEGs (10 a second, see CommandBuilder.AddPreview); the app shows one a second. Costs some CPU: the video is decoded even when copied.</summary>
    [ObservableProperty]
    public partial bool ShowPreview { get; set; } = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPreviewImage))]
    public partial Bitmap? PreviewImage { get; set; }

    public bool HasPreviewImage => PreviewImage is not null;

    /// <summary>What the empty preview box says.</summary>
    public string PreviewHint =>
        !ShowPreview ? "Preview off"
        : !IsRunning ? "Not running"
        : "Waiting for the first picture…";

    private string PreviewPath => Path.Combine(AppPaths.DataDirectory, "previews", _previewId + ".jpg");

    private void PreparePreview()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(PreviewPath)!);
        TryDelete(PreviewPath);
        _previewStamp = default;
    }

    /// <summary>Reloads the picture when ffmpeg has written a new one.</summary>
    private void RefreshPreview()
    {
        OnPropertyChanged(nameof(PreviewHint));
        if (!IsRunning || !ShowPreview)
        {
            return;
        }

        try
        {
            var stamp = File.GetLastWriteTimeUtc(PreviewPath);
            if (!File.Exists(PreviewPath) || stamp == _previewStamp)
            {
                return;
            }

            // Written atomically by ffmpeg (temporary file + rename): read it whole, never hold it open.
            using var stream = new MemoryStream(File.ReadAllBytes(PreviewPath));
            var old = PreviewImage;
            PreviewImage = new Bitmap(stream);
            old?.Dispose();
            _previewStamp = stamp;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
        {
            // Being replaced right now, or not a whole picture: try again next second.
        }
    }

    private void ClearPreview()
    {
        var old = PreviewImage;
        PreviewImage = null;
        old?.Dispose();
        TryDelete(PreviewPath);
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Still open somewhere: it is overwritten at the next start.
        }
    }
}
