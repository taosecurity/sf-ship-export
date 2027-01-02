using SfsReader;

namespace ShipExport.Core;

/// <summary>A ship's details and parts as text: what the show command prints, and what the window saves as a file.</summary>
public static class ShipText
{
    public static IReadOnlyList<string> Lines(ShipDesign ship, ShipFacts facts)
    {
        var lines = new List<string> { ship.Name + (ship.Designer == null ? "" : $", designed by {ship.Designer}") };
        foreach (var h in facts.Facts.GroupBy(f => f.Heading))
        {
            lines.Add(h.Key);
            lines.AddRange(h.Select(f => $"  {f.Label,-22} {f.Value}"));
        }
        lines.Add("Needs");
        lines.AddRange(facts.Needs.Select(n => $"  {n.Name}{(n.Official ? "" : "  (a mod)")}{(n.Installed ? "" : "  not installed")}"));
        lines.Add("Part list");
        lines.AddRange(facts.Parts.Select(p => $"  {p.Count,3} x {p.Name}  ({p.Plugin})"));
        lines.AddRange(facts.Notes.Select(n => $"Note: {n}"));
        return lines;
    }

    /// <summary>Writes the text as ship-details.txt into a folder. Control characters in names are shown as codes.</summary>
    /// <returns>the file</returns>
    public static string Save(ShipDesign ship, ShipFacts facts, string folder)
    {
        string[] lines = [.. Lines(ship, facts).Select(SafeText.OneLine), "", .. ProductInfo.MadeWith];
        var bytes = System.Text.Encoding.UTF8.GetBytes(string.Concat(lines.Select(l => l + Environment.NewLine)));
        return OutputFile.WriteNew(folder, [(Drawing.ShipPictures.Stem(ship.Name) + "-details.txt", bytes)], "text file")[0];
    }
}
