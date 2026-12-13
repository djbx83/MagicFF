using System;
using System.Collections.Generic;
using System.Linq;
using MagicFF.Core.Model;

namespace MagicFF.App.ViewModels;

public sealed record CapabilityRow(string Key, string Value);

public sealed class ConstantRow
{
    public ConstantRow(OptionConstant constant)
    {
        Name = constant.Name;
        Value = constant.Value ?? string.Empty;
        Flags = new string(constant.Flags.ToArray());
        Description = constant.Description;
    }

    public string Name { get; }

    public string Value { get; }

    public string Flags { get; }

    public string Description { get; }
}

public sealed class OptionRow
{
    public OptionRow(Option option)
    {
        Name = option.Name;
        Type = (option.RawType ?? string.Empty)
               + (option.IsArray ? "[]" : string.Empty)
               + (option.Type == OptionType.Unknown ? " (?)" : string.Empty);
        Flags = new string(option.Flags.ToArray());
        Range = option.Min is null && option.Max is null ? string.Empty : $"{option.Min} … {option.Max}";
        Default = option.Default ?? string.Empty;
        Description = option.Description;
        Constants = option.Constants.Select(c => new ConstantRow(c)).ToArray();
    }

    public string Name { get; }

    public string Type { get; }

    public string Flags { get; }

    public string Range { get; }

    public string Default { get; }

    public string Description { get; }

    public IReadOnlyList<ConstantRow> Constants { get; }

    public bool HasConstants => Constants.Count > 0;
}

public sealed record OptionSection(string Name, IReadOnlyList<OptionRow> Rows)
{
    public string Header => $"{Name} AVOptions ({Rows.Count})";
}

/// <summary>Everything shown on the right side for the selected component.</summary>
public sealed class ComponentDetailViewModel
{
    private ComponentDetailViewModel(Component component)
    {
        Title = component.Name;
        Subtitle = component.Kind.DisplayName();
        Description = component.Description;
    }

    public string Title { get; private init; }

    public string Subtitle { get; private init; }

    public string Description { get; private init; }

    public string? Message { get; private init; }

    public IReadOnlyList<CapabilityRow> Capabilities { get; private init; } = [];

    public IReadOnlyList<OptionSection> Sections { get; private init; } = [];

    public IReadOnlyList<string> Notes { get; private init; } = [];

    public bool HasDescription => Description.Length > 0;

    public bool HasMessage => !string.IsNullOrEmpty(Message);

    public bool HasCapabilities => Capabilities.Count > 0;

    public bool HasSections => Sections.Count > 0;

    public bool HasNotes => Notes.Count > 0;

    public static ComponentDetailViewModel ForListEntry(Component component, string? message = null) =>
        new(component) { Capabilities = ListRows(component), Message = message };

    public static ComponentDetailViewModel Loading(Component component) =>
        ForListEntry(component, "Loading options…");

    public static ComponentDetailViewModel Failed(Component component, string error) =>
        ForListEntry(component, "Error: " + error);

    public static ComponentDetailViewModel FromDetail(Component component, ComponentDetail detail)
    {
        var rows = ListRows(component).ToList();
        rows.AddRange(detail.Capabilities.Entries.Select(e => new CapabilityRow(e.Key, string.Join(' ', e.Value))));

        var description = string.Join(
            Environment.NewLine,
            new[] { detail.LongName ?? component.Description, detail.Description }.Where(s => !string.IsNullOrWhiteSpace(s)).Distinct());

        var sections = detail.Options
            .GroupBy(o => o.Section)
            .Select(g => new OptionSection(g.Key, g.Select(o => new OptionRow(o)).ToArray()))
            .ToArray();

        var notes = detail.Notes.Concat(detail.ParseLog.Select(l => "Parser: " + l)).ToArray();
        return new ComponentDetailViewModel(component)
        {
            Description = description,
            Capabilities = rows,
            Sections = sections,
            Notes = notes,
            Message = sections.Length == 0 ? "This component has no options." : null,
        };
    }

    private static List<CapabilityRow> ListRows(Component component)
    {
        var rows = new List<CapabilityRow>();
        if (component.Aliases.Count > 0)
        {
            rows.Add(new CapabilityRow("Aliases", string.Join(", ", component.Aliases)));
        }

        if (component.Flags.Count > 0)
        {
            rows.Add(new CapabilityRow("Flags", string.Join(", ", component.Flags)));
        }

        if (component.FilterIo is not null)
        {
            rows.Add(new CapabilityRow("Inputs -> outputs", component.FilterIo));
        }

        rows.AddRange(component.Attributes.Select(a => new CapabilityRow(a.Key, a.Value)));
        return rows;
    }
}
