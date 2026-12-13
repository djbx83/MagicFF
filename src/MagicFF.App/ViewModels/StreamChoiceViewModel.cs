using System;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using MagicFF.Core.Jobs;

namespace MagicFF.App.ViewModels;

/// <summary>One stream of the analysed source, with a checkbox to include it in the output.</summary>
public sealed partial class StreamChoiceViewModel : ObservableObject
{
    private readonly Action _changed;

    public StreamChoiceViewModel(MediaStream stream, bool selected, Action changed)
    {
        Stream = stream;
        IsSelected = selected;
        _changed = changed;
    }

    public MediaStream Stream { get; }

    public string TypeLabel => Stream.Type switch
    {
        "video" => "Video",
        "audio" => "Audio",
        "subtitle" => "Subtitles",
        "attachment" => "Attachment",
        "data" => "Data",
        _ => Stream.Type,
    };

    public string Summary => Stream.Summary[(Stream.Summary.IndexOf(':', StringComparison.Ordinal) + 1)..].Trim();

    public string Details =>
        string.Join("  ·  ", new[]
        {
            Stream.Title,
            Stream.IsDefault ? "default track" : string.Empty,
            Stream.Type == "subtitle" ? "copied as is (MKV keeps every kind; MP4 only text)" : string.Empty,
        }.Where(s => s.Length > 0));

    public bool HasDetails => Details.Length > 0;

    public string Number => $"#{Stream.Index}";

    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    partial void OnIsSelectedChanged(bool value) => _changed?.Invoke();
}
