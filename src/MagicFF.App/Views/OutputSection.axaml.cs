using System;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using MagicFF.App.ViewModels;

namespace MagicFF.App.Views;

public partial class OutputSection : UserControl
{
    public OutputSection()
    {
        InitializeComponent();
    }

    private async void OnBrowseTargetClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not JobViewModel vm || TopLevel.GetTopLevel(this) is not { } top)
        {
            return;
        }

        try
        {
            var file = await top.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Save the output as",
                SuggestedFileName = "output.mp4",
            });
            if (file?.TryGetLocalPath() is { } path)
            {
                vm.Target = path;
            }
        }
        catch (Exception ex)
        {
            vm.RunStatus = "Error: " + ex.Message;
        }
    }
}
