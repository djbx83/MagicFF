using System;
using System.Collections.ObjectModel;
using System.Diagnostics;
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
        Job = new JobViewModel(runner);
    }

    /// <summary>The task-oriented screen (source → destination → start).</summary>
    public JobViewModel Job { get; }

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
            Job.SetSchema(schema);
            _settingsStore.Save(new AppSettings { FfmpegPath = located.Path });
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
