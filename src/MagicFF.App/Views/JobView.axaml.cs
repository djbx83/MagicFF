using System.Collections.Specialized;
using Avalonia.Controls;
using Avalonia.Threading;
using MagicFF.App.ViewModels;

namespace MagicFF.App.Views;

/// <summary>The page of one worker. One instance per worker (see <see cref="PageTemplate"/>), never shared.</summary>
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
}
