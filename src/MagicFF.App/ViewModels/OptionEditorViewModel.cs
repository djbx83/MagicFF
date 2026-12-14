using System;
using System.Collections.Generic;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using MagicFF.Core.Model;

namespace MagicFF.App.ViewModels;

/// <summary>An item of a combo box or segmented selector: the value, the text shown and an optional hint line.</summary>
public sealed record ChoiceItem(string Value, string Label, string Hint = "")
{
    public bool HasHint => Hint.Length > 0;

    public override string ToString() => Label;
}

/// <summary>One editable AVOption. An empty value means "leave ffmpeg's default".</summary>
public sealed partial class OptionFieldViewModel : ObservableObject
{
    private readonly Action _changed;

    public OptionFieldViewModel(Option option, Action changed)
    {
        Option = option;
        _changed = changed;
        var defaultLabel = option.Default is null ? "default" : $"default: {option.Default}";

        if (option.Type == OptionType.Boolean)
        {
            Choices = [new ChoiceItem(string.Empty, $"({defaultLabel})"), new ChoiceItem("1", "yes"), new ChoiceItem("0", "no")];
        }
        else if (option.Constants.Count > 0 && option.Type != OptionType.Flags)
        {
            Choices =
            [
                new ChoiceItem(string.Empty, $"({defaultLabel})"),
                .. option.Constants.Select(c => new ChoiceItem(
                    c.Name, c.Description.Length > 0 ? $"{c.Name} — {c.Description}" : c.Name)),
            ];
        }
        else
        {
            Choices = [];
        }

        SelectedChoice = Choices.Count > 0 ? Choices[0] : null;
        Placeholder = option.Default is null ? string.Empty : $"default: {option.Default}";

        var hints = new List<string>();
        if (option.Min is not null || option.Max is not null)
        {
            hints.Add($"range {option.Min} … {option.Max}");
        }

        if (option.Type == OptionType.Flags && option.Constants.Count > 0)
        {
            hints.Add("flags: " + string.Join(" ", option.Constants.Select(c => "+" + c.Name)));
        }

        if (option.RawType is not null)
        {
            hints.Add(option.RawType + (option.IsArray ? "[]" : string.Empty));
        }

        Hint = string.Join(" · ", hints);
    }

    public Option Option { get; }

    public string Name => Option.Name;

    public string Description => Option.Description;

    public string Hint { get; }

    public string Placeholder { get; }

    public IReadOnlyList<ChoiceItem> Choices { get; }

    public bool IsChoice => Choices.Count > 0;

    public bool IsText => !IsChoice;

    [ObservableProperty]
    public partial ChoiceItem? SelectedChoice { get; set; }

    [ObservableProperty]
    public partial string Text { get; set; } = string.Empty;

    public string Value => IsChoice ? SelectedChoice?.Value ?? string.Empty : Text.Trim();

    public bool IsSet => Value.Length > 0;

    /// <summary>Pre-fills a value (a choice when it matches one, else the text).</summary>
    public void SetValue(string value)
    {
        if (IsChoice)
        {
            SelectedChoice = Choices.FirstOrDefault(c => c.Value == value) ?? SelectedChoice;
        }
        else
        {
            Text = value;
        }
    }

    partial void OnSelectedChoiceChanged(ChoiceItem? value) => _changed();

    partial void OnTextChanged(string value) => _changed();
}

/// <summary>Editor generated from the AVOptions of one component (encoder, muxer...).</summary>
public sealed partial class OptionEditorViewModel : ObservableObject
{
    private readonly Action _changed;
    private IReadOnlyList<OptionFieldViewModel> _all = [];

    public OptionEditorViewModel(string what, Action changed)
    {
        What = what;
        _changed = changed;
        Header = $"{what} options";
    }

    public string What { get; }

    [ObservableProperty]
    public partial string Header { get; set; }

    [ObservableProperty]
    public partial IReadOnlyList<OptionFieldViewModel> Fields { get; set; } = [];

    [ObservableProperty]
    public partial string FilterText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsAvailable { get; set; }

    [ObservableProperty]
    public partial string Message { get; set; } = string.Empty;

    public void Clear(string message = "")
    {
        _all = [];
        Fields = [];
        IsAvailable = false;
        Message = message;
        Header = $"{What} options";
        _changed();
    }

    /// <param name="outputOnly">Keep only output-side options ('E' flag): true for encoders and muxers, false for filters.</param>
    /// <param name="presets">Values to pre-fill, by option name.</param>
    public void Load(
        string componentName,
        ComponentDetail detail,
        bool outputOnly = true,
        IReadOnlyDictionary<string, string>? presets = null,
        IReadOnlySet<string>? hidden = null)
    {
        _loading = true;
        var options = detail.Options
            .Where(o => !outputOnly || o.Flags.Contains('E') || o.Flags.Count == 0)
            .Where(o => hidden is null || !hidden.Contains(o.Name))
            .GroupBy(o => o.Name)
            .Select(g => g.First());
        if (!outputOnly)
        {
            // Filters list short aliases next to the full name (size/s, rate/r): same type and text. Keep the longest name.
            options = options
                .GroupBy(o => (o.RawType, o.Description, Constants: string.Join(',', o.Constants.Select(c => c.Name))))
                .Select(g => g.Key.Description.Length == 0 ? g : g.OrderByDescending(o => o.Name.Length).Take(1))
                .SelectMany(g => g);
        }

        _all = options.Select(o => new OptionFieldViewModel(o, OnFieldChanged)).ToArray();
        if (_pendingComponent == componentName)
        {
            presets = _pending;
            _pendingComponent = null;
            _pending = null;
        }

        foreach (var field in _all)
        {
            if (presets is not null && presets.TryGetValue(field.Name, out var preset))
            {
                field.SetValue(preset);
            }
        }

        _loading = false;
        IsAvailable = _all.Count > 0;
        Message = _all.Count == 0 ? $"{componentName} has no options." : string.Empty;
        ApplyFilter();
        UpdateHeader(componentName);
        _changed();
    }

    /// <summary>
    /// Values to show for <paramref name="componentName"/> (e.g. from a preset): applied now when that component
    /// is loaded, otherwise when it gets loaded. Options not listed go back to their default.
    /// </summary>
    public void SetPending(string? componentName, IReadOnlyDictionary<string, string>? values)
    {
        if (string.IsNullOrEmpty(componentName))
        {
            return;
        }

        values ??= new Dictionary<string, string>();
        if (_componentName == componentName && _all.Count > 0)
        {
            _loading = true;
            foreach (var field in _all)
            {
                field.SetValue(values.TryGetValue(field.Name, out var v) ? v : string.Empty);
            }

            _loading = false;
            OnFieldChanged();
            return;
        }

        _pendingComponent = componentName;
        _pending = values;
    }

    private string? _pendingComponent;
    private IReadOnlyDictionary<string, string>? _pending;

    public IReadOnlyDictionary<string, string> GetValues() =>
        _all.Where(f => f.IsSet).ToDictionary(f => f.Name, f => f.Value, StringComparer.Ordinal);

    partial void OnFilterTextChanged(string value) => ApplyFilter();

    private string _componentName = string.Empty;
    private bool _loading;

    private void OnFieldChanged()
    {
        if (_loading)
        {
            return;
        }

        UpdateHeader(_componentName);
        _changed();
    }

    private void UpdateHeader(string componentName)
    {
        _componentName = componentName;
        var set = _all.Count(f => f.IsSet);
        Header = $"{What} options — {componentName} ({_all.Count} available" + (set > 0 ? $", {set} set)" : ")");
    }

    private void ApplyFilter()
    {
        var filter = FilterText.Trim();
        Fields = filter.Length == 0
            ? _all
            : _all.Where(f => f.Name.Contains(filter, StringComparison.OrdinalIgnoreCase)
                              || f.Description.Contains(filter, StringComparison.OrdinalIgnoreCase)
                              || f.IsSet).ToArray();
    }
}
