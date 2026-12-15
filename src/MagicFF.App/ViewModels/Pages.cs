namespace MagicFF.App.ViewModels;

/// <summary>The start page: every worker with its live figures.</summary>
public sealed class DashboardViewModel(MainViewModel main) : ViewModelBase
{
    public MainViewModel Main { get; } = main;
}

/// <summary>The page that lists everything the loaded ffmpeg build contains.</summary>
public sealed class ExplorerPageViewModel(MainViewModel main) : ViewModelBase
{
    public MainViewModel Main { get; } = main;
}
