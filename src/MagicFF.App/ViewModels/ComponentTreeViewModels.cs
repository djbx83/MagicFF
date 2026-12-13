using System;
using System.Collections.Generic;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using MagicFF.Core.Model;

namespace MagicFF.App.ViewModels;

/// <summary>A top-level tree node: all components of one kind.</summary>
public sealed partial class ComponentGroupViewModel : ObservableObject
{
    private readonly IReadOnlyList<ComponentNodeViewModel> _all;

    public ComponentGroupViewModel(ComponentKind kind, IEnumerable<Component> components)
    {
        Kind = kind;
        _all = components
            .OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase)
            .Select(c => new ComponentNodeViewModel(c))
            .ToArray();
        Items = _all;
        Header = $"{kind.DisplayName()} ({_all.Count})";
    }

    public ComponentKind Kind { get; }

    [ObservableProperty]
    public partial IReadOnlyList<ComponentNodeViewModel> Items { get; set; }

    [ObservableProperty]
    public partial string Header { get; set; }

    public void ApplyFilter(string text)
    {
        var filter = text.Trim();
        Items = filter.Length == 0 ? _all : _all.Where(n => n.Matches(filter)).ToArray();
        Header = filter.Length == 0
            ? $"{Kind.DisplayName()} ({_all.Count})"
            : $"{Kind.DisplayName()} ({Items.Count}/{_all.Count})";
    }
}

/// <summary>A leaf tree node: one component.</summary>
public sealed class ComponentNodeViewModel
{
    public ComponentNodeViewModel(Component component)
    {
        Component = component;
    }

    public Component Component { get; }

    public string Name => Component.Name;

    public string Description => Component.Description;

    public bool Matches(string filter) =>
        Component.Name.Contains(filter, StringComparison.OrdinalIgnoreCase)
        || Component.Description.Contains(filter, StringComparison.OrdinalIgnoreCase)
        || Component.Aliases.Any(a => a.Contains(filter, StringComparison.OrdinalIgnoreCase));
}
