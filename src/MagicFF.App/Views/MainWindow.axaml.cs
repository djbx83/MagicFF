using System;
using Avalonia.Controls;
using MagicFF.App.ViewModels;

namespace MagicFF.App.Views;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
    }

    private bool _readyToClose;

    /// <summary>Saves the workers and stops every ffmpeg cleanly before the window goes away.</summary>
    protected override async void OnClosing(WindowClosingEventArgs e)
    {
        if (_readyToClose || DataContext is not MainViewModel vm)
        {
            base.OnClosing(e);
            return;
        }

        e.Cancel = true;
        vm.SaveWorkers();
        try
        {
            await vm.StopAllAsync();
        }
        finally
        {
            _readyToClose = true;
            Close();
        }
    }
}
