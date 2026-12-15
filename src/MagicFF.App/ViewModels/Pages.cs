using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Styling;
using CommunityToolkit.Mvvm.ComponentModel;

namespace MagicFF.App.ViewModels;

/// <summary>The start page: every worker with its live figures.</summary>
public sealed class DashboardViewModel(MainViewModel main) : ViewModelBase
{
    public MainViewModel Main { get; } = main;
}

/// <summary>Settings: the ffmpeg build, the look of the app, and what the build contains.</summary>
public sealed partial class SettingsViewModel : ViewModelBase
{
    public SettingsViewModel(MainViewModel main, string theme)
    {
        Main = main;
        SelectedTheme = Themes.Contains(theme) ? theme : "Dark";
    }

    public MainViewModel Main { get; }

    public IReadOnlyList<string> Themes { get; } = ["Dark", "Light", "System"];

    [ObservableProperty]
    public partial string SelectedTheme { get; set; }

    partial void OnSelectedThemeChanged(string value)
    {
        Apply(value);
        Main.SaveSettings(s => s with { Theme = value });
    }

    /// <summary>Applies a theme name to the whole application.</summary>
    public static void Apply(string theme)
    {
        if (Application.Current is { } app)
        {
            app.RequestedThemeVariant = theme switch
            {
                "Light" => ThemeVariant.Light,
                "System" => ThemeVariant.Default,
                _ => ThemeVariant.Dark,
            };
        }
    }
}
