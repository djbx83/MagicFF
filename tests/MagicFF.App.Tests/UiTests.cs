using System.Net;
using System.Net.Sockets;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Avalonia.VisualTree;
using MagicFF.App.Services;
using MagicFF.App.ViewModels;
using MagicFF.App.Views;

namespace MagicFF.App.Tests;

/// <summary>The real main window, driven in memory: the wizard, the worker page, presets and the dashboard.</summary>
public class UiTests
{
    private static async Task<(MainWindow Window, MainViewModel Vm)> OpenAsync()
    {
        // Every test starts without the workers another test saved.
        File.Delete(Path.Combine(TestApp.DataDirectory, "workers.json"));
        var vm = new MainViewModel { FfmpegPath = TestApp.Ffmpeg! };
        var window = new MainWindow { DataContext = vm, Width = 1500, Height = 1000 };
        window.Show();
        await vm.LoadCommand.ExecuteAsync(null);
        await SettleAsync(1000);
        return (window, vm);
    }

    private static async Task SettleAsync(int ms)
    {
        var until = DateTime.UtcNow.AddMilliseconds(ms);
        while (DateTime.UtcNow < until)
        {
            Dispatcher.UIThread.RunJobs();
            await Task.Delay(50);
        }

        Dispatcher.UIThread.RunJobs();
    }

    private static void Shot(Window window, string name)
    {
        if (TestApp.Shots is { } dir)
        {
            Dispatcher.UIThread.RunJobs();
            Directory.CreateDirectory(dir);
            window.CaptureRenderedFrame()?.Save(Path.Combine(dir, name + ".png"));
        }
    }

    /// <summary>Goes through the wizard like a user: step by step, then Create.</summary>
    private static async Task<JobViewModel> CreateWithWizardAsync(
        Window window, MainViewModel vm, string name, Action<JobViewModel> source, Action<JobViewModel> destination, string? shots = null)
    {
        vm.AddWorkerCommand.Execute(null);
        await SettleAsync(500);
        var wizard = Assert.IsType<WizardViewModel>(vm.CurrentPage);

        // First the big tiles, nothing else; Next waits for a choice.
        Assert.False(wizard.NextCommand.CanExecute(null));
        Assert.Equal("Choose what to take.", wizard.Blocker);
        if (shots is not null)
        {
            Shot(window, shots + "-0-tiles");
        }

        ClickTile(window, wizard.SourceTiles[0].Kind.Label);
        await SettleAsync(300);
        Assert.True(wizard.SourceChosen);
        Assert.False(wizard.NextCommand.CanExecute(null) && wizard.Draft.IsFileSource, "a file source needs an address first");

        source(wizard.Draft);
        await SettleAsync(800);
        if (shots is not null)
        {
            Shot(window, shots + "-1-source");
        }

        Assert.True(wizard.NextCommand.CanExecute(null), wizard.Blocker);
        wizard.NextCommand.Execute(null);
        await SettleAsync(300);
        Assert.Equal("Choose where it goes.", wizard.Blocker);
        ClickTile(window, "File");
        await SettleAsync(300);
        Assert.False(wizard.NextCommand.CanExecute(null), "the destination is empty");
        destination(wizard.Draft);
        await SettleAsync(800);
        if (shots is not null)
        {
            Shot(window, shots + "-2-destination");
        }

        Assert.True(wizard.NextCommand.CanExecute(null), wizard.Blocker);
        wizard.NextCommand.Execute(null);
        await SettleAsync(300);
        if (shots is not null)
        {
            Shot(window, shots + "-3-streams");
        }

        wizard.NextCommand.Execute(null);
        await SettleAsync(300);
        wizard.Draft.Name = name;
        wizard.StartNow = false;
        await SettleAsync(300);
        if (shots is not null)
        {
            Shot(window, shots + "-4-final");
        }

        Assert.True(wizard.CreateCommand.CanExecute(null), wizard.Blocker);
        wizard.CreateCommand.Execute(null);
        await SettleAsync(300);
        Assert.IsType<DashboardViewModel>(vm.CurrentPage);
        return vm.Workers.Single(w => w.Name == name);
    }

    /// <summary>Presses the wizard tile with this title, through its button.</summary>
    private static void ClickTile(Window window, string title)
    {
        var tile = window.GetVisualDescendants().OfType<Button>()
            .Where(b => b.Classes.Contains("tile") && b.IsEffectivelyVisible)
            .Single(b => b.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == title));
        Assert.True(tile.Command!.CanExecute(tile.CommandParameter));
        tile.Command.Execute(tile.CommandParameter);
    }

    private static void Bars(JobViewModel d)
    {
        d.SelectedSourceKind = d.SourceKinds.First(k => k.Value == "generator");
        d.GeneratorSize = d.GeneratorSizes.First(s => s.Value == "1280x720");
    }

    [AvaloniaFact]
    public async Task Wizard_creates_a_worker_and_the_dashboard_shows_it()
    {
        if (TestApp.Ffmpeg is null)
        {
            return;
        }

        var (window, vm) = await OpenAsync();
        Shot(window, "0-dashboard-empty");
        Assert.True(vm.HasNoWorkers);

        var worker = await CreateWithWizardAsync(window, vm, "Bars to UDP", Bars,
            d =>
            {
                d.SelectedDestinationKind = d.DestinationKinds.First(k => k.Value == "Network");
                d.Target = "udp://127.0.0.1:47001?pkt_size=1316";
            },
            shots: "1-wizard");
        Assert.Equal("mpegts", worker.SelectedFormat?.Value); // suggested from the address
        Assert.Equal("AboveNormal", worker.SelectedPriority.Value); // a live output runs ahead of other programs
        Assert.Equal(1, vm.WorkerCount);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Dashboard_shows_live_figures_of_a_running_worker()
    {
        if (TestApp.Ffmpeg is null)
        {
            return;
        }

        var (window, vm) = await OpenAsync();
        var worker = await CreateWithWizardAsync(window, vm, "Live bars", Bars,
            d =>
            {
                d.SelectedDestinationKind = d.DestinationKinds.First(k => k.Value == "Network");
                d.Target = "udp://127.0.0.1:47002?pkt_size=1316";
            });
        worker.StartCommand.Execute(null);
        await SettleAsync(5000);
        Assert.Equal("Running", worker.State);
        Assert.NotEqual("—", worker.MetricFps);
        Assert.StartsWith("avg ", worker.MetricFpsAverage, StringComparison.Ordinal);
        Assert.NotEmpty(worker.FpsPoints);
        Assert.Equal(1, vm.RunningCount);

        // The picture of the output, one a second (process start can be slow under load).
        for (var i = 0; i < 30 && !worker.HasPreviewImage; i++)
        {
            await SettleAsync(500);
        }

        Assert.True(worker.HasPreviewImage, worker.PreviewHint);
        await SettleAsync(1200);
        Shot(window, "2-dashboard-running");

        vm.OpenWorkerCommand.Execute(worker);
        await SettleAsync(500);
        Shot(window, "3-worker-running");

        // A change while running is flagged until the restart.
        worker.GeneratorRate = worker.GeneratorRates.First(r => r.Value == "50");
        await SettleAsync(300);
        Assert.True(worker.HasPendingChanges);
        Shot(window, "4-worker-pending-change");

        await vm.StopAllAsync();
        await SettleAsync(500);
        Assert.False(worker.IsRunning);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Choosing_presets_in_the_list_applies_them()
    {
        if (TestApp.Ffmpeg is null)
        {
            return;
        }

        var store = new PresetStore();
        store.Save("ui-capture", new JobPreset
        {
            SourceKind = "capture", CaptureMode = "screen", CaptureMonitor = "0", CaptureRate = "30",
            DestinationKind = "File", Target = @"C:\temp\screen.mkv", VideoMode = "Auto", AudioMode = "Auto",
            RestartPolicy = "Off", Fit = "Fit",
        });
        store.Save("ui-bars", new JobPreset
        {
            SourceKind = "generator", VideoGenerator = "smptehdbars", AudioGenerator = "sine", GeneratorSize = "1280x720",
            GeneratorRate = "50", DestinationKind = "Network", Format = "mpegts", Target = "udp://127.0.0.1:1234",
            VideoMode = "Auto", AudioMode = "Auto", RestartPolicy = "Always", Fit = "Fit", ReadAtNativeRate = true,
        });

        var (window, vm) = await OpenAsync();
        var worker = await CreateWithWizardAsync(window, vm, "Preset target", Bars, d => d.Target = @"C:\temp\x.mp4");
        vm.OpenWorkerCommand.Execute(worker);
        await SettleAsync(500);

        // The presets live in the panel of the presets button.
        var button = window.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "PresetsButton");
        var flyout = Assert.IsType<Flyout>(button.Flyout);
        flyout.ShowAt(button);
        await SettleAsync(500);
        ListBox List() => ((Control)flyout.Content!).GetLogicalDescendants().OfType<ListBox>().Single(l => l.Name == "PresetList");
        Assert.Contains("ui-capture", List().Items.Cast<object>().Select(o => o.ToString()));

        List().SelectedItem = "ui-capture";
        await SettleAsync(1500);
        Shot(window, "5-preset-loaded");
        Assert.Equal("capture", worker.SelectedSourceKind.Value);
        Assert.Equal(@"C:\temp\screen.mkv", worker.Target);
        Assert.Null(List().SelectedItem); // ready to load again

        List().SelectedItem = "ui-bars";
        await SettleAsync(1500);
        Assert.Equal("generator", worker.SelectedSourceKind.Value);
        Assert.Equal("udp://127.0.0.1:1234", worker.Target);
        Assert.Equal("1280x720", worker.GeneratorSize.Value);
        Assert.Equal("Always", worker.SelectedRestartPolicy.Value);

        // The same preset again after a change: loaded again.
        worker.Target = "udp://127.0.0.1:9999";
        List().SelectedItem = "ui-bars";
        await SettleAsync(1000);
        Assert.Equal("udp://127.0.0.1:1234", worker.Target);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Switching_between_workers_does_not_change_their_settings()
    {
        if (TestApp.Ffmpeg is null)
        {
            return;
        }

        var (window, vm) = await OpenAsync();
        var a = await CreateWithWizardAsync(window, vm, "A", Bars, d => d.Target = "A-out");
        var b = await CreateWithWizardAsync(window, vm, "B", d => d.Input = @"C:\nothing\in.mkv", d => d.Target = @"C:\temp\out.mp4");
        a.Apply(new JobPreset
        {
            SourceKind = "generator", VideoGenerator = "smptehdbars", AudioGenerator = "sine", GeneratorSize = "1280x720",
            GeneratorRate = "50", DestinationKind = "Device", Format = "libndi_newtek", Target = "A-out",
            VideoMode = "Auto", AudioMode = "Auto", RestartPolicy = "Always", Fit = "Fit", PixelFormat = "uyvy422",
        });
        b.Apply(new JobPreset
        {
            SourceKind = "file", Input = @"C:\nothing\in.mkv", DestinationKind = "File", Target = @"C:\temp\out.mp4",
            VideoMode = "Encode", VideoEncoder = "libx264", VideoOptions = new() { ["preset"] = "fast" },
            AudioMode = "Copy", RestartPolicy = "OnFailure", Fit = "Fill", Resolution = "1920x1080", FrameRate = "25",
        });
        await SettleAsync(2000);

        var before = (A: Json(a.ToPreset()), B: Json(b.ToPreset()));
        for (var i = 0; i < 3; i++)
        {
            vm.OpenWorkerCommand.Execute(a);
            await SettleAsync(500);
            vm.OpenWorkerCommand.Execute(b);
            await SettleAsync(500);
            vm.ShowDashboardCommand.Execute(null);
            await SettleAsync(300);
        }

        Shot(window, "6-dashboard-two-workers");
        Assert.Equal(before.A, Json(a.ToPreset()));
        Assert.Equal(before.B, Json(b.ToPreset()));
        Assert.Equal("Normal", b.SelectedPriority.Value); // writing a file needs no head start
        window.Close();
    }

    [AvaloniaFact]
    public async Task Settings_page_holds_the_ffmpeg_build_and_the_theme()
    {
        if (TestApp.Ffmpeg is null)
        {
            return;
        }

        var (window, vm) = await OpenAsync();
        vm.ShowSettingsCommand.Execute(null);
        await SettleAsync(500);
        Assert.True(vm.IsSettingsPage);
        Shot(window, "7-settings");

        // The links of the About card and of the sidebar footer (checked, not opened).
        var links = window.GetVisualDescendants().OfType<HyperlinkButton>().Select(h => h.NavigateUri?.ToString()).ToList();
        Assert.Contains("https://www.fblab.it/", links);
        Assert.Contains("https://github.com/djbx83/MagicFF", links);
        Assert.Equal(2, links.Count(l => l == "https://www.fblab.it/"));

        var tabs = window.GetVisualDescendants().OfType<TabControl>().Single();
        Assert.Contains("What this ffmpeg can do", tabs.Items.OfType<TabItem>().Select(t => t.Header as string));
        tabs.SelectedIndex = 1;
        await SettleAsync(500);
        Assert.NotEmpty(vm.Groups);
        Shot(window, "8-settings-components");

        // The theme is stored next to the ffmpeg path, and does not wipe it.
        vm.Settings.SelectedTheme = "Light";
        await SettleAsync(500);
        Shot(window, "9-light-theme");
        var saved = new AppSettingsStore().Load();
        Assert.Equal("Light", saved.Theme);
        Assert.Equal(TestApp.Ffmpeg, saved.FfmpegPath);
        vm.Settings.SelectedTheme = "Dark";
        window.Close();
    }

    [AvaloniaFact]
    public async Task Fps_drops_to_zero_when_the_output_freezes()
    {
        if (TestApp.Ffmpeg is null)
        {
            return;
        }

        // A receiver that reads for a while, then stops: ffmpeg fills the socket buffers and blocks on its writes.
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var (window, vm) = await OpenAsync();
        var worker = await CreateWithWizardAsync(window, vm, "Freezes", Bars,
            d =>
            {
                d.SelectedDestinationKind = d.DestinationKinds.First(k => k.Value == "Network");
                d.Target = $"tcp://127.0.0.1:{port}";
            });
        worker.SelectedFormat = worker.Formats.First(f => f.Value == "mpegts");
        worker.ReadAtNativeRate = false; // as fast as it can: the buffers fill in moments
        worker.VideoBitrate = "20M";
        worker.StartCommand.Execute(null);

        using var client = await listener.AcceptTcpClientAsync().WaitAsync(TimeSpan.FromSeconds(30));
        var stream = client.GetStream();
        var buffer = new byte[1 << 16];
        var readUntil = DateTime.UtcNow.AddSeconds(6);
        while (DateTime.UtcNow < readUntil)
        {
            while (stream.DataAvailable)
            {
                _ = await stream.ReadAsync(buffer);
            }

            await SettleAsync(50);
        }

        var flowing = worker.MetricFps;
        Assert.True(double.TryParse(flowing, System.Globalization.CultureInfo.InvariantCulture, out var fps) && fps > 5, $"fps while flowing: {flowing}");

        // Stop reading, keep the connection open.
        var frozenBy = DateTime.UtcNow.AddSeconds(30);
        while (worker.MetricFps != "0" && DateTime.UtcNow < frozenBy)
        {
            await SettleAsync(250);
        }

        Shot(window, "10-frozen-output");
        Assert.True(worker.IsRunning, worker.State);
        Assert.Equal("0", worker.MetricFps);
        Assert.Equal("0.00x", worker.MetricSpeed);
        Assert.StartsWith("avg ", worker.MetricFpsAverage, StringComparison.Ordinal); // the average alone would not show it

        client.Close(); // ffmpeg's write fails: it can stop
        listener.Stop();
        await vm.StopAllAsync();
        await SettleAsync(500);
        Assert.False(worker.IsRunning);
        window.Close();
    }

    private static string Json(JobPreset p) =>
        System.Text.Json.JsonSerializer.Serialize(p, new System.Text.Json.JsonSerializerOptions { WriteIndented = true });
}
