using System.ComponentModel;
using System.Globalization;
using ShipExport.Core;
using SfModCheck;

namespace ShipExport.App;

// What the lists show. Text from a save or a plugin has its control characters shown as codes.

/// <summary>A ship in the list. It keeps its check and the layout that was picked for it.</summary>
internal sealed class ShipRow(ShipEntry entry) : INotifyPropertyChanged
{
    public ShipEntry Entry { get; } = entry;
    public bool CanExport => Entry.CanExport;
    /// <summary>Two ships of one name have their numbers in the save after it.</summary>
    public string Name { get; } = SafeText.OneLine((entry.Name.Length > 0 ? entry.Name : "(no name)") + (entry.Twin && !entry.Newest.IsFile ? $" ({entry.Newest.FormId:X8})" : ""));
    public string Character { get; } = SafeText.OneLine(entry.Newest.IsFile ? entry.Twin ? Path.GetFileName(entry.Newest.File) : "ship file" : entry.Newest.Mine ? entry.Character : $"{entry.Character} (not owned)");
    public string Saved => Date(Chosen)[..10];
    public string Parts => CanExport ? Chosen.Parts.ToString(CultureInfo.InvariantCulture) : "no part list";
    public string Tip => Entry.Newest.Problem ?? $"Last saved {Date(Chosen)}. {Entry.SaveCount} save(s), {Entry.Versions.Count} layout(s). Needs {string.Join(", ", Chosen.Plugins)}.";

    /// <summary>Which of the ship's layouts counts: 0 is the newest.</summary>
    public int Layout { get; private set; }
    public ShipInSave Chosen => Entry.Versions[Layout].Newest;

    public void Pick(int layout)
    {
        Layout = layout;
        foreach (var p in new[] { nameof(Saved), nameof(Parts), nameof(Tip) }) PropertyChanged?.Invoke(this, new(p));
    }

    public bool Checked
    {
        get;
        set
        {
            if (field == value) return;
            field = value;
            PropertyChanged?.Invoke(this, new(nameof(Checked)));
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public static string Date(ShipInSave s) => s.Saved.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
}

internal sealed record HeadingLine(string Text);
/// <param name="Look">something is missing, so the line has a mark</param>
internal sealed record FactLine(string Label, string Value, bool Look = false);
internal sealed record NoteLine(string Text);
/// <summary>A part in the Parts tab. A click on it highlights it on the ship.</summary>
internal sealed record PartLine(PartKind Kind)
{
    public int Count => Kind.Count;
    public string Name { get; } = SafeText.OneLine(Kind.Name);
    public string Plugin { get; } = SafeText.OneLine(Kind.Plugin);
}
