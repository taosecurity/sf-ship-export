using ShipExport.Core.Drawing;
using SfModCheck;
using SfsReader;

namespace ShipExport.Core;

/// <summary>The installed game, opened as it is needed and kept open. Nothing in it is ever written. Its readers aren't
/// made for several threads, so use one Game for one thing at a time.</summary>
public sealed class Game : IDisposable
{
    public const string MainPlugin = "Starfield.esm";
    public string DataDir { get; }

    /// <summary>Where the game also loads plugins from (My Games\Starfield\Data), or null.</summary>
    readonly string? documents;
    BuildKit.GameData? records;
    SfsReader.GameData? names;
    ModelFiles? models;

    /// <param name="dataDir">The Data folder, or null to look for it.</param>
    /// <exception cref="UserError">There is no game there.</exception>
    public Game(string? dataDir = null)
    {
        DataDir = dataDir ?? SfsReader.DataFolder.Find()
            ?? throw new UserError("The game's Data folder wasn't found. Name it: the folder that holds Starfield.esm.");
        if (!SfsReader.GameData.HasFile(DataDir, MainPlugin)) throw new UserError($"{DataDir} isn't the game's Data folder: it has no {MainPlugin}.");
        DataDir = Path.GetFullPath(DataDir);
        documents = SfsReader.DataFolder.InDocuments(DataDir);
    }

    internal BuildKit.GameData Records => records ??= new(DataDir, documents == null ? [] : [documents]);
    internal ModelFiles Models => models ??= new(documents == null ? [DataDir] : [documents, DataDir]);
    SfsReader.GameData Names => names ??= Reader(null);

    internal SfsReader.GameData Reader(IReadOnlyList<(string, string)>? loadOrder) => new(DataDir, "en", documents) { LoadOrder = loadOrder };

    /// <summary>Whether the plugin's file is there.</summary>
    public bool Has(string plugin) => BuildKit.GameData.IsPlainPluginName(plugin) && Records.Locate(plugin) != null;

    /// <summary>A plugin that comes with the game or its official expansions.</summary>
    public static bool IsOfficial(string plugin) => Checker.IsOfficial(plugin);

    /// <summary>Looks up these forms' names in the game, and gives a function that knows them.</summary>
    internal Func<FormRef, string?> NamesOf(IEnumerable<FormRef> forms)
    {
        Names.LoadMany(forms);
        return f => Names.Get(f)?.Name is { Length: > 0 } n ? n : null;
    }

    /// <summary>What a record is called in the game, else its EditorID, else null.</summary>
    public string? NameOf(string plugin, uint localId) =>
        Names.Get(plugin, localId) is { } r ? r.Name is { Length: > 0 } n ? n : r.EditorId is { Length: > 0 } e ? e : null : null;

    public void Dispose()
    {
        models?.Dispose();
        records?.Dispose();
    }
}
