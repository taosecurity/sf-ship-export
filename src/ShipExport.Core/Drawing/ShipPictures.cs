using System.Globalization;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using ShipExport.Core.Build;

namespace ShipExport.Core.Drawing;

/// <summary>A picture of a ship, ready to save.</summary>
/// <param name="Name">"bow", "sheet", "deck1" and so on, which also names its file.</param>
/// <param name="Png">on black, for the screen</param>
/// <param name="White">the same on white, for a printer</param>
public sealed record NamedPicture(string Name, byte[] Png, byte[] White);

/// <summary>What was drawn, with the ship's size in meters and the notes to show with it.</summary>
public sealed record PictureSet(IReadOnlyList<NamedPicture> Pictures, string Size, IReadOnlyList<string> Notes);

/// <summary>Draws a ship's outside views, a sheet with all of them, and its deck plans.</summary>
public static class ShipPictures
{
    /// <summary>Raise it when the drawing changes, so that kept pictures are drawn again.</summary>
    const int DrawingVersion = 7;
    public const int DefaultSize = 1024, MinSize = 128, MaxSize = 4096;
    public const string Drawn = "Drawn from the game's models: shapes and main paint color, without textures and decals.";
    static readonly string[] DeckNotes = ["Doors, ladders and passages between habs aren't shown.", "The game chooses them."];
    static readonly string[][] SheetRows = [["port", "starboard"], ["top", "tilted", "bottom"], ["bow", "stern"]];

    /// <summary>Writes pictures as ship-view.png, and on white as ship-view-white.png, into a folder.</summary>
    /// <param name="part">the highlighted part, whose name comes after the ship's</param>
    /// <returns>the files: first all on black, then all on white</returns>
    public static IReadOnlyList<string> Save(PictureSet set, ShipDesign ship, string folder, string? part = null)
    {
        var stem = Stem(ship.Name) + (part == null ? "" : "-" + Stem(part));
        return OutputFile.WriteNew(folder, [.. set.Pictures.Select(p => ($"{stem}-{p.Name}.png", p.Png)), .. set.Pictures.Select(p => ($"{stem}-{p.Name}-white.png", p.White))], "picture");
    }

    /// <summary>A ship's name as the start of a file's name.</summary>
    internal static string Stem(string ship) => SfsReader.ShipFile.FileNames([ship])[0][..^ShipDesign.Extension.Length];

    /// <summary>Draws a page on both papers at once.</summary>
    internal static NamedPicture OnBoth(string name, Func<Paper, byte[]> page)
    {
        var white = Task.Run(() => page(Paper.White));
        return new(name, page(Paper.Black), white.GetAwaiter().GetResult());
    }

    /// <param name="progress">each view as soon as it is drawn</param>
    public static PictureSet Outside(ShipDesign ship, Game game, ShipFacts facts, int size = DefaultSize, IProgress<NamedPicture>? progress = null, CancellationToken cancel = default)
    {
        var model = ShipModel.Of(Builder.Scene(ship, game, inside: false), game.Models, plan: false, cancel);
        double scale = model.ScaleFor(size);
        string measured = Measured(model);
        var views = new Dictionary<string, Picture>();
        var pictures = new List<NamedPicture>();
        // the tilted view first: it is the one that shows at once
        foreach (var view in ShipView.All.OrderByDescending(v => v.Name == "tilted"))
        {
            cancel.ThrowIfCancellationRequested();
            views[view.Name] = PicturePage.Crop(model, view, model.Draw(view, scale, size), scale);
            pictures.Add(OnBoth(view.Name, paper => PicturePage.Single(views[view.Name], view, ship.Name, measured, facts.Stats, scale, size, paper)));
            progress?.Report(pictures[^1]);
        }
        var rows = SheetRows.Select(r => (IReadOnlyList<(string, Picture)>)[.. r.Select(v => ("", views[v]))]).ToList();
        pictures.Add(OnBoth("sheet", paper => PicturePage.Sheet(rows, ship.Name, measured, [Drawn], facts.Stats, scale, size, paper)));
        progress?.Report(pictures[^1]);
        return new(pictures, measured, Notes(model));
    }

    /// <summary>One plan for each deck, and a page with all of them. Empty when the ship has no floors to draw.</summary>
    public static PictureSet Decks(ShipDesign ship, Game game, int size = DefaultSize, CancellationToken cancel = default)
    {
        var scene = Builder.Scene(ship, game, inside: true);
        var floors = ShipModel.Floors(scene);
        if (floors.Count == 0) return new([], "", ["No deck was found in this ship's parts."]);
        var model = ShipModel.Of(scene, game.Models, plan: true, cancel);
        double scale = model.ScaleFor(size);
        var top = ShipView.Of("top");
        Picture Deck(int i, double s, int pixels) => model.Draw(top, s, pixels, floors[i], i + 1 < floors.Count ? floors[i + 1] - ShipModel.CutBelow : float.PositiveInfinity);
        var plans = new List<(string, Picture)>();
        for (int i = 0; i < floors.Count; i++)
        {
            cancel.ThrowIfCancellationRequested();
            plans.Add(($"deck {i + 1}", PicturePage.Crop(model, top, Deck(i, scale, size), scale)));
        }
        const string how = "Deck 1 is the lowest. Bow up. Furniture and decorations are orange.";
        var pictures = new List<NamedPicture>();
        if (plans.Count > 1) pictures.Add(OnBoth("decks", paper => PicturePage.Sheet([plans], ship.Name, "All decks. " + how, DeckNotes, null, scale, size, paper)));
        for (int i = 0; i < plans.Count; i++)
        {
            cancel.ThrowIfCancellationRequested();
            // a deck on its own page is drawn again, so large that it fills the page
            var (deck, larger) = (PicturePage.Covered(plans[i].Item2), scale);
            double zoom = Math.Min(0.92 * size / Math.Max(deck.Width, deck.Height), (double)MaxSize / size);
            if (zoom > 1)
            {
                larger = scale * zoom;
                deck = PicturePage.Covered(Deck(i, larger, (int)Math.Ceiling(size * zoom)));
            }
            pictures.Add(OnBoth($"deck{i + 1}", paper => PicturePage.Sheet([[("", deck)]], ship.Name, $"Deck {i + 1} of {plans.Count}. {how}", DeckNotes, null, larger, size, paper)));
        }
        return new(pictures, "", Notes(model));   // the model is only the inside, so its size isn't the ship's
    }

    static string Stamp(FileInfo f) => $"{f.Length}-{f.LastWriteTimeUtc.Ticks}";

    internal static string Measured(ShipModel m) => string.Create(CultureInfo.InvariantCulture, $"Length {m.Size.Y:F1} m   width {m.Size.X:F1} m   height {m.Size.Z:F1} m");

    internal static IReadOnlyList<string> Notes(ShipModel m) => m.Missing.Count == 0 ? [] :
        [$"{m.Missing.Count} model(s) can't be drawn, so the pictures have holes: {string.Join("; ", m.Missing.Take(3).Select(x => $"{x.Model}: {x.Why}"))}{(m.Missing.Count > 3 ? "; and more" : "")}"];

    /// <summary>Names the pictures of this ship and this game for a cache: another part, color, statistic, size or game update gives another key.</summary>
    public static string CacheKey(ShipDesign ship, Game game, ShipFacts facts, int size, bool decks)
    {
        var text = new StringBuilder($"{DrawingVersion}|{size}|{decks}|{ship.Name}|{ship.LookKey}|");
        if (!decks) foreach (var line in facts.Stats.All) text.Append($"{line.Label}|{line.Value}|{line.End}|");
        if (decks) text.Append(Convert.ToHexString(SHA256.HashData(ship.Bytes))).Append('|');   // the objects inside show too
        foreach (var plugin in ship.Plugins.Append(Game.MainPlugin).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase))
            if (game.Has(plugin)) text.Append(CultureInfo.InvariantCulture, $"{plugin}:{Stamp(new FileInfo(game.Records.Locate(plugin)!))}|");
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString())))[..32];
    }
}
