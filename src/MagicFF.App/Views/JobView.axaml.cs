using System;
using System.Collections.Specialized;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using MagicFF.App.ViewModels;

namespace MagicFF.App.Views;

public partial class JobView : UserControl
{
    private JobViewModel? _subscribed;

    public JobView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => Subscribe(DataContext as JobViewModel);
    }

    private void Subscribe(JobViewModel? vm)
    {
        if (_subscribed is not null)
        {
            _subscribed.Log.CollectionChanged -= OnLogChanged;
        }

        _subscribed = vm;
        if (vm is not null)
        {
            vm.Log.CollectionChanged += OnLogChanged;
        }
    }

    private void OnLogChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.Action != NotifyCollectionChangedAction.Add || _subscribed is not { Log.Count: > 0 } vm)
        {
            return;
        }

        Dispatcher.UIThread.Post(() => LogList.ScrollIntoView(vm.Log.Count - 1), DispatcherPriority.Background);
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
