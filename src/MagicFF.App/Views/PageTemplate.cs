using System.Runtime.CompilerServices;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using MagicFF.App.ViewModels;

namespace MagicFF.App.Views;

/// <summary>
/// Builds the page for the main area. Each worker keeps its own <see cref="JobView"/>: a page shared between
/// workers (what a plain DataTemplate does, swapping only the DataContext) lets lists and boxes write the
/// values of one worker into the next one. This template does not recycle, so that cannot happen.
/// </summary>
public sealed class PageTemplate : IDataTemplate
{
    private readonly ConditionalWeakTable<JobViewModel, JobView> _workerPages = new();
    private DashboardView? _dashboard;
    private ExplorerView? _explorer;

    public bool Match(object? data) =>
        data is JobViewModel or WizardViewModel or DashboardViewModel or ExplorerPageViewModel;

    public Control? Build(object? param) => param switch
    {
        JobViewModel worker => _workerPages.GetValue(worker, w => new JobView { DataContext = w }),
        WizardViewModel wizard => new WizardView { DataContext = wizard },
        DashboardViewModel dashboard => _dashboard ??= new DashboardView { DataContext = dashboard },
        ExplorerPageViewModel explorer => _explorer ??= new ExplorerView { DataContext = explorer.Main, Margin = new Avalonia.Thickness(16) },
        _ => null,
    };
}
