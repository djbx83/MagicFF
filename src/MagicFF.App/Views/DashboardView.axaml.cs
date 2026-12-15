using Avalonia.Controls;
using Avalonia.Input;
using MagicFF.App.ViewModels;

namespace MagicFF.App.Views;

public partial class DashboardView : UserControl
{
    public DashboardView()
    {
        InitializeComponent();
    }

    /// <summary>A click on a card (not on its buttons) opens that worker.</summary>
    private void OnCardPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.Handled || sender is not Control { DataContext: JobViewModel worker } || DataContext is not DashboardViewModel dashboard)
        {
            return;
        }

        dashboard.Main.OpenWorkerCommand.Execute(worker);
    }
}
