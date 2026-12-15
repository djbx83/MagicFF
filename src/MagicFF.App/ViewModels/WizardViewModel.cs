using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using Avalonia;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace MagicFF.App.ViewModels;

/// <summary>One step of the new-worker wizard.</summary>
public sealed partial class WizardStep(int number, string title) : ObservableObject
{
    public int Number { get; } = number;

    public string Title { get; } = title;

    [ObservableProperty]
    public partial bool IsCurrent { get; set; }

    [ObservableProperty]
    public partial bool IsDone { get; set; }
}

/// <summary>A big choice on the first steps of the wizard: what to take, where it goes.</summary>
public sealed record WizardTile(ChoiceItem Kind, Geometry? Icon)
{
    public static WizardTile For(ChoiceItem kind)
    {
        var key = kind.Value switch
        {
            "capture" => "Icon.Screen",
            "generator" => "Icon.Bars",
            "Network" => "Icon.Network",
            "Device" => "Icon.Live",
            _ => "Icon.File",
        };
        Geometry? icon = Application.Current?.TryGetResource(key, null, out var found) == true ? found as Geometry : null;
        return new WizardTile(kind, icon);
    }
}

/// <summary>
/// Creating a worker step by step: source, destination, picture and sound, name and watchdog.
/// The settings go into a draft worker that joins the list only when created.
/// </summary>
public sealed partial class WizardViewModel : ViewModelBase
{
    private readonly Action<WizardViewModel> _create;
    private readonly Action _cancel;

    public WizardViewModel(JobViewModel draft, Action<WizardViewModel> create, Action cancel)
    {
        Draft = draft;
        _create = create;
        _cancel = cancel;
        Steps =
        [
            new(1, "Source"),
            new(2, "Destination"),
            new(3, "Picture & sound"),
            new(4, "Name & reliability"),
        ];
        draft.PropertyChanged += OnDraftChanged;
        DestinationTiles = [.. draft.DestinationKinds.Select(WizardTile.For)];
        Go(0);
    }

    /// <summary>What can be taken: depends on the ffmpeg build (screen capture is not in every one).</summary>
    public IReadOnlyList<WizardTile> SourceTiles => [.. Draft.SourceKinds.Select(WizardTile.For)];

    public IReadOnlyList<WizardTile> DestinationTiles { get; }

    /// <summary>The first step shows only the big choices until one is made.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Blocker), nameof(HasBlocker))]
    [NotifyCanExecuteChangedFor(nameof(NextCommand))]
    public partial bool SourceChosen { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Blocker), nameof(HasBlocker))]
    [NotifyCanExecuteChangedFor(nameof(NextCommand))]
    public partial bool DestinationChosen { get; set; }

    [RelayCommand]
    private void ChooseSource(WizardTile tile)
    {
        Draft.SelectedSourceKind = tile.Kind;
        SourceChosen = true;
    }

    [RelayCommand]
    private void ChooseDestination(WizardTile tile)
    {
        Draft.SelectedDestinationKind = tile.Kind;
        DestinationChosen = true;
    }

    /// <summary>Back to the big choices.</summary>
    [RelayCommand]
    private void ChangeSource() => SourceChosen = false;

    [RelayCommand]
    private void ChangeDestination() => DestinationChosen = false;

    public JobViewModel Draft { get; }

    public IReadOnlyList<WizardStep> Steps { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSourceStep), nameof(IsOutputStep), nameof(IsStreamsStep), nameof(IsFinalStep),
        nameof(CanGoBack), nameof(StepTitle), nameof(StepHint), nameof(Blocker), nameof(HasBlocker))]
    [NotifyCanExecuteChangedFor(nameof(NextCommand), nameof(BackCommand), nameof(CreateCommand))]
    public partial int Step { get; set; }

    /// <summary>Start the worker as soon as it is created.</summary>
    [ObservableProperty]
    public partial bool StartNow { get; set; } = true;

    public bool IsSourceStep => Step == 0;

    public bool IsOutputStep => Step == 1;

    public bool IsStreamsStep => Step == 2;

    public bool IsFinalStep => Step == 3;

    public bool CanGoBack => Step > 0;

    public string StepTitle => Step switch
    {
        0 => "What do you want to take?",
        1 => "Where does it go?",
        2 => "Picture and sound",
        _ => "Name it and keep it running",
    };

    public string StepHint => Step switch
    {
        0 => "A file or a stream address, your screen or a window, or a test signal. You can also start from a saved preset.",
        1 => "A file, a network stream (SRT, RTMP, UDP…) or a live output such as NDI.",
        2 => "Leave Automatic if you are not sure: ffmpeg picks what the destination expects.",
        _ => "The watchdog restarts ffmpeg when it crashes or hangs.",
    };

    /// <summary>What stops the current step from going on, in words; empty when it can.</summary>
    public string Blocker => Step switch
    {
        0 when !SourceChosen => "Choose what to take.",
        1 when !DestinationChosen => "Choose where it goes.",
        0 when !Draft.SourceReady => Draft.IsFileSource ? "Enter a file or an address to continue." : Draft.Problem,
        1 when !Draft.OutputReady => "Enter where the output goes to continue.",
        3 when Draft.HasProblem => Draft.Problem,
        _ => string.Empty,
    };

    public bool HasBlocker => Blocker.Length > 0;

    private void OnDraftChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(JobViewModel.SourceKinds))
        {
            OnPropertyChanged(nameof(SourceTiles));
        }

        // A preset says both what to take and where it goes.
        if (e.PropertyName == nameof(JobViewModel.SelectedPreset) && Draft.SelectedPreset is not null)
        {
            SourceChosen = true;
            DestinationChosen = true;
        }

        if (e.PropertyName is nameof(JobViewModel.SourceReady) or nameof(JobViewModel.OutputReady)
            or nameof(JobViewModel.Problem) or nameof(JobViewModel.IsFileSource))
        {
            OnPropertyChanged(nameof(Blocker));
            OnPropertyChanged(nameof(HasBlocker));
            NextCommand.NotifyCanExecuteChanged();
            CreateCommand.NotifyCanExecuteChanged();
        }
    }

    private void Go(int step)
    {
        Step = step;
        foreach (var s in Steps)
        {
            s.IsCurrent = s.Number - 1 == step;
            s.IsDone = s.Number - 1 < step;
        }
    }

    private bool CanNext() => Step < Steps.Count - 1 && !HasBlocker;

    [RelayCommand(CanExecute = nameof(CanNext))]
    private void Next() => Go(Step + 1);

    [RelayCommand(CanExecute = nameof(CanGoBack))]
    private void Back() => Go(Step - 1);

    /// <summary>Jump to a step already reached.</summary>
    [RelayCommand]
    private void GoTo(WizardStep step)
    {
        if (step.Number - 1 < Step)
        {
            Go(step.Number - 1);
        }
    }

    private bool CanCreate() => IsFinalStep && !Draft.HasProblem;

    [RelayCommand(CanExecute = nameof(CanCreate))]
    private void Create()
    {
        Draft.PropertyChanged -= OnDraftChanged;
        _create(this);
    }

    [RelayCommand]
    private void Cancel()
    {
        Draft.PropertyChanged -= OnDraftChanged;
        Draft.Detach();
        _cancel();
    }
}
