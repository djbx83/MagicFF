using System;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MagicFF.App.Services;
using MagicFF.Core.Introspection;
using MagicFF.Core.Model;

namespace MagicFF.App.ViewModels;

public partial class MainViewModel : ViewModelBase
{
    private readonly FfmpegLocator _locator;
    private readonly SchemaService _schemaService;
    private readonly AppSettingsStore _settingsStore;
    private FfmpegSchema? _schema;
    private CancellationTokenSource? _detailCts;

    public MainViewModel()
        : this(new ProcessRunner(), new SchemaCache(), new AppSettingsStore())
    {
    }

    public MainViewModel(ProcessRunner runner, SchemaCache cache, AppSettingsStore settingsStore)
    {
        _locator = new FfmpegLocator(runner);
        _schemaService = new SchemaService(runner, cache);
        _settingsStore = settingsStore;
        _runner = runner;
        Dashboard = new DashboardViewModel(this);
        var theme = settingsStore.Load().Theme;
        SettingsViewModel.Apply(theme);
        Settings = new SettingsViewModel(this, theme);
        CurrentPage = Dashboard;

        // Running times and totals.
        _clock = new Avalonia.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _clock.Tick += (_, _) =>
        {
            foreach (var worker in Workers)
            {
                worker.Tick();
            }

            UpdateWorkersSummary();
        };
        _clock.Start();
    }

    private readonly ProcessRunner _runner;
    private readonly WorkerStore _workerStore = new();
    private readonly Avalonia.Threading.DispatcherTimer _clock;
    private bool _workersRestored;

    public DashboardViewModel Dashboard { get; }

    public SettingsViewModel Settings { get; }

    /// <summary>What the main area shows: the dashboard, the new-worker wizard, a worker, or the settings.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDashboardPage), nameof(IsSettingsPage), nameof(IsWizardPage))]
    public partial object CurrentPage { get; set; }

    public bool IsDashboardPage => CurrentPage is DashboardViewModel;

    public bool IsSettingsPage => CurrentPage is SettingsViewModel;

    /// <summary>Changes the stored settings, keeping the fields the change does not touch.</summary>
    public void SaveSettings(System.Func<AppSettings, AppSettings> change) =>
        _settingsStore.Save(change(_settingsStore.Load()));

    public bool IsWizardPage => CurrentPage is WizardViewModel;

    /// <summary>Jobs that can run side by side, each with its own ffmpeg process and settings.</summary>
    public ObservableCollection<JobViewModel> Workers { get; } = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RemoveWorkerCommand), nameof(DuplicateWorkerCommand))]
    public partial JobViewModel? SelectedWorker { get; set; }

    partial void OnSelectedWorkerChanged(JobViewModel? value)
    {
        if (value is not null)
        {
            CurrentPage = value;
        }
    }

    [ObservableProperty]
    public partial string WorkersSummary { get; set; } = string.Empty;

    [ObservableProperty]
    public partial int RunningCount { get; set; }

    /// <summary>Workers failed or waiting to restart.</summary>
    [ObservableProperty]
    public partial int ProblemCount { get; set; }

    [ObservableProperty]
    public partial int TotalRestarts { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNoWorkers))]
    public partial int WorkerCount { get; set; }

    public bool HasNoWorkers => WorkerCount == 0;

    private void AddWorkerCore(JobViewModel worker)
    {
        if (_schema is not null && !worker.HasSchema)
        {
            worker.SetSchema(_schema);
        }

        worker.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(JobViewModel.IsRunning) or nameof(JobViewModel.State) or nameof(JobViewModel.RestartCount))
            {
                UpdateWorkersSummary();
            }
        };
        Workers.Add(worker);
        UpdateWorkersSummary();
    }

    private void UpdateWorkersSummary()
    {
        WorkerCount = Workers.Count;
        RunningCount = Workers.Count(w => w.IsRunning);
        ProblemCount = Workers.Count(w => w.State is "Failed" or "Restarting");
        TotalRestarts = Workers.Sum(w => w.RestartCount);
        WorkersSummary = Workers.Count == 0 ? "none yet" : $"{RunningCount} of {Workers.Count} running";
    }

    private string NextWorkerName()
    {
        var n = Workers.Count + 1;
        while (Workers.Any(w => w.Name == $"Worker {n}"))
        {
            n++;
        }

        return $"Worker {n}";
    }

    [RelayCommand]
    private void ShowDashboard()
    {
        SelectedWorker = null;
        CurrentPage = Dashboard;
    }

    [RelayCommand]
    private void ShowSettings()
    {
        SelectedWorker = null;
        CurrentPage = Settings;
    }

    [RelayCommand]
    private void OpenWorker(JobViewModel worker) => SelectedWorker = worker;

    /// <summary>Opens the wizard with a new, empty worker.</summary>
    [RelayCommand]
    private void AddWorker()
    {
        var draft = new JobViewModel(_runner) { Name = NextWorkerName() };
        if (_schema is not null)
        {
            draft.SetSchema(_schema);
        }

        SelectedWorker = null;
        CurrentPage = new WizardViewModel(draft, OnWizardFinished, ShowDashboard);
    }

    private void OnWizardFinished(WizardViewModel wizard)
    {
        var worker = wizard.Draft;
        AddWorkerCore(worker);
        SaveWorkers();
        ShowDashboard();
        if (wizard.StartNow && worker.StartCommand.CanExecute(null))
        {
            _ = worker.StartCommand.ExecuteAsync(null);
        }
    }

    private bool HasSelection() => SelectedWorker is not null;

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private void DuplicateWorker()
    {
        if (SelectedWorker is not { } source)
        {
            return;
        }

        var copy = new JobViewModel(_runner) { Name = source.Name + " (copy)" };
        AddWorkerCore(copy);
        copy.Apply(source.ToPreset());
        copy.AutoStart = source.AutoStart;
        SelectedWorker = copy;
        SaveWorkers();
    }

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private async Task RemoveWorkerAsync()
    {
        if (SelectedWorker is not { } worker)
        {
            return;
        }

        if (worker.IsRunning)
        {
            await worker.StopCommand.ExecuteAsync(null);
        }

        worker.Detach();
        Workers.Remove(worker);
        ShowDashboard();
        UpdateWorkersSummary();
        SaveWorkers();
    }

    /// <summary>Starts every idle worker; each one then runs on its own (the command does not wait for them).</summary>
    [RelayCommand]
    private void StartAll()
    {
        foreach (var worker in Workers.Where(w => w.StartCommand.CanExecute(null)).ToArray())
        {
            _ = worker.StartCommand.ExecuteAsync(null);
        }

        SaveWorkers();
    }

    [RelayCommand]
    public async Task StopAllAsync()
    {
        var stops = Workers.Where(w => w.IsRunning).Select(w => w.StopCommand.ExecuteAsync(null)).ToArray();
        await Task.WhenAll(stops);
    }

    /// <summary>Saves the workers (settings, names, auto-start) for the next session.</summary>
    public void SaveWorkers()
    {
        try
        {
            _workerStore.Save(Workers.Select(w => new WorkerState { Name = w.Name, AutoStart = w.AutoStart, Job = w.ToPreset() }));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Status = "Could not save the workers: " + ex.Message;
        }
    }

    /// <summary>First successful load: bring back the workers of the last session and start the auto-start ones.</summary>
    private void RestoreWorkers()
    {
        if (_workersRestored)
        {
            return;
        }

        _workersRestored = true;
        var saved = _workerStore.Load();
        if (saved.Count == 0)
        {
            return;
        }

        foreach (var old in Workers.ToArray())
        {
            old.Detach();
            Workers.Remove(old);
        }

        foreach (var state in saved)
        {
            var worker = new JobViewModel(_runner) { Name = state.Name.Length > 0 ? state.Name : NextWorkerName() };
            AddWorkerCore(worker);
            worker.Apply(state.Job);
            worker.AutoStart = state.AutoStart;
        }

        _ = StartAutoWorkersAsync();
    }

    private async Task StartAutoWorkersAsync()
    {
        // Option editors load asynchronously after a preset is applied: give them a moment.
        await Task.Delay(1500);
        foreach (var worker in Workers.Where(w => w.AutoStart && w.StartCommand.CanExecute(null)))
        {
            _ = worker.StartCommand.ExecuteAsync(null);
        }
    }

    public ObservableCollection<ComponentGroupViewModel> Groups { get; } = [];

    [ObservableProperty]
    public partial string FfmpegPath { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string Status { get; set; } = "Select an ffmpeg executable.";

    [ObservableProperty]
    public partial string VersionText { get; set; } = "No ffmpeg loaded";

    [ObservableProperty]
    public partial string BuildconfText { get; set; } = string.Empty;

    /// <summary>Short build label for the header, e.g. "ffmpeg N-129943-ge31778ac9c-20261212".</summary>
    [ObservableProperty]
    public partial string FfmpegShort { get; set; } = "ffmpeg not loaded";

    [ObservableProperty]
    public partial string FilterText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial object? SelectedNode { get; set; }

    [ObservableProperty]
    public partial ComponentDetailViewModel? Detail { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(LoadCommand))]
    public partial bool IsBusy { get; set; }

    /// <summary>Startup: configured path, then PATH, then the application folder.</summary>
    public async Task InitializeAsync()
    {
        var settings = _settingsStore.Load();
        IsBusy = true;
        Status = "Looking for ffmpeg…";
        LocatedTool? located;
        try
        {
            located = await _locator.LocateAsync("ffmpeg", settings.FfmpegPath);
        }
        catch (Exception ex)
        {
            Status = "Error while looking for ffmpeg: " + ex.Message;
            return;
        }
        finally
        {
            IsBusy = false;
        }

        if (located is null)
        {
            Status = "ffmpeg not found (configured path, PATH, application folder). Choose it with Browse…";
            return;
        }

        FfmpegPath = located.Path;
        await LoadAsync();
    }

    private bool CanLoad() => !IsBusy;

    [RelayCommand(CanExecute = nameof(CanLoad))]
    private async Task LoadAsync()
    {
        var path = FfmpegPath.Trim().Trim('"');
        if (path.Length == 0)
        {
            Status = "Enter or browse the path of an ffmpeg executable.";
            return;
        }

        IsBusy = true;
        Status = "Validating ffmpeg…";
        try
        {
            var located = await _locator.ValidateAsync("ffmpeg", path, LocatorSource.Configured);
            if (located is null)
            {
                Status = $"Not a working ffmpeg executable: {path}";
                return;
            }

            Status = "Reading the build (first time for this binary can take a few seconds)…";
            var stopwatch = Stopwatch.StartNew();
            var schema = await Task.Run(() => _schemaService.OpenAsync(located.Path));
            stopwatch.Stop();

            _schema = schema;
            ShowSchema(schema);
            foreach (var worker in Workers)
            {
                worker.SetSchema(schema);
            }

            RestoreWorkers();
            SaveSettings(s => s with { FfmpegPath = located.Path });
            Status = $"{schema.Catalog.Components.Count} components " +
                     (schema.FromCache ? "loaded from cache" : "probed") +
                     $" in {stopwatch.ElapsedMilliseconds} ms" +
                     (schema.Catalog.ParseLog.Count > 0 ? $" · {schema.Catalog.ParseLog.Count} unrecognized line(s)" : string.Empty);
        }
        catch (Exception ex)
        {
            Status = "Error: " + ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void ShowSchema(FfmpegSchema schema)
    {
        var catalog = schema.Catalog;
        VersionText = $"{catalog.Version.FirstLine}   —   {schema.FfmpegPath}";
        FfmpegShort = $"ffmpeg {catalog.Version.Version}";
        BuildconfText = string.Join(
            Environment.NewLine,
            new[] { "built with " + catalog.Version.BuiltWith, string.Empty }
                .Concat(catalog.Version.Libraries.Select(l => $"{l.Key,-15} {l.Value}"))
                .Concat([string.Empty, "configuration:"])
                .Concat(catalog.Buildconf.Select(l => "  " + l))
                .Concat(catalog.ParseLog.Count > 0 ? [string.Empty, "Unrecognized lines:", .. catalog.ParseLog] : []));

        SelectedNode = null;
        Detail = null;
        Groups.Clear();
        foreach (var group in catalog.Components.GroupBy(c => c.Kind).OrderBy(g => g.Key))
        {
            var vm = new ComponentGroupViewModel(group.Key, group);
            vm.ApplyFilter(FilterText);
            Groups.Add(vm);
        }
    }

    partial void OnFilterTextChanged(string value)
    {
        foreach (var group in Groups)
        {
            group.ApplyFilter(value);
        }
    }

    partial void OnSelectedNodeChanged(object? value)
    {
        if (value is ComponentNodeViewModel node)
        {
            _ = ShowDetailAsync(node.Component);
        }
    }

    private async Task ShowDetailAsync(Component component)
    {
        if (_detailCts is not null)
        {
            await _detailCts.CancelAsync();
            _detailCts.Dispose();
        }

        var cts = new CancellationTokenSource();
        _detailCts = cts;

        if (_schema is null || component.Kind.HelpTopic() is null)
        {
            Detail = ComponentDetailViewModel.ForListEntry(component);
            return;
        }

        Detail = ComponentDetailViewModel.Loading(component);
        try
        {
            var schema = _schema;
            var detail = await Task.Run(() => schema.GetDetailAsync(component, cts.Token));
            if (!cts.IsCancellationRequested)
            {
                Detail = ComponentDetailViewModel.FromDetail(component, detail);
            }
        }
        catch (OperationCanceledException)
        {
            // Another component was selected meanwhile.
        }
        catch (Exception ex)
        {
            if (!cts.IsCancellationRequested)
            {
                Detail = ComponentDetailViewModel.Failed(component, ex.Message);
            }
        }
    }
}
