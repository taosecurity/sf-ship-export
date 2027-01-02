using System.Text.RegularExpressions;

namespace ShipExport.Core.Drawing;

/// <summary>Tells what stands in a ship from the ship's own walls, floors, pipes and panels, for the deck plans. The game doesn't say
/// which is which, so the model's folder and name decide. Checked on the insides of the 299 habs, cockpits and bridges of Starfield.esm.</summary>
internal static partial class Furniture
{
    /// <summary>The folders in SetDressing that hold what is on a wall, a floor or a ceiling.</summary>
    static readonly HashSet<string> Surface = new(StringComparer.OrdinalIgnoreCase)
    {
        "CableGenKit", "Caution", "DropCloths", "FenceGenKit", "FloodLamps", "FloorMats", "GenCable", "GenericMachineryKit", "GraffitiEmitters", "Greebles", "Lighting", "Lights",
        "MachineKit", "PanelBoxKit", "PipeKit", "Posters", "Signage", "StencilKit", "WarningStripesKit",
    };

    /// <summary>In the other folders, which are those of ships and buildings, the model's name tells.</summary>
    [GeneratedRegex("bed|bench|bunk|cabinet|chair|console|container|controlpanel|couch|counter|crate|desk|flightcomputer|galley|inventory|kitchen|lavatory|locker|mattress|sciencestation|seat|shelf|shelv|shipscreen|storage|table",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Name();

    /// <param name="model">the model's file, as the game's records write it</param>
    public static bool Is(string model)
    {
        var path = model.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries).SkipWhile(f => f.Equals("meshes", StringComparison.OrdinalIgnoreCase)).ToList();
        if (path.Count == 0) return false;
        return path[0].ToUpperInvariant() switch
        {
            "FURNITURE" or "ITEMS" or "WEAPONS" or "LANDSCAPE" => true,
            "SETDRESSING" => path.Count < 3 || !Surface.Contains(path[1]),
            _ => Name().IsMatch(path[^1]),
        };
    }
}
