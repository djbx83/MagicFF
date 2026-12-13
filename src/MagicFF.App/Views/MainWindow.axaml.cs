using System;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using MagicFF.App.ViewModels;

namespace MagicFF.App.Views;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
    }

    private async void OnBrowseClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel vm)
        {
            return;
        }

        try
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Select the ffmpeg executable",
                AllowMultiple = false,
            });
            var path = files.Count > 0 ? files[0].TryGetLocalPath() : null;
            if (path is null)
            {
                return;
            }

            vm.FfmpegPath = path;
            if (vm.LoadCommand.CanExecute(null))
            {
                await vm.LoadCommand.ExecuteAsync(null);
            }
        }
        catch (Exception ex)
        {
            vm.Status = "Error: " + ex.Message;
        }
    }
}
