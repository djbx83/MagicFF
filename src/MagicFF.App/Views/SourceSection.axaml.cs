using System;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using MagicFF.App.ViewModels;

namespace MagicFF.App.Views;

public partial class SourceSection : UserControl
{
    public SourceSection()
    {
        InitializeComponent();
    }

    private async void OnBrowseInputClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not JobViewModel vm || TopLevel.GetTopLevel(this) is not { } top)
        {
            return;
        }

        try
        {
            var files = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Choose the source file",
                AllowMultiple = false,
            });
            if (files.Count > 0 && files[0].TryGetLocalPath() is { } path)
            {
                vm.Input = path;
            }
        }
        catch (Exception ex)
        {
            vm.SourceInfo = "Error: " + ex.Message;
        }
    }
}
