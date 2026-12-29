using System.Numerics;
using System.Text.Json;
using System.Text.RegularExpressions;
using BuildKit;
using Mutagen.Bethesda;
using Mutagen.Bethesda.Plugins.Exceptions;
using Mutagen.Bethesda.Starfield;
using ShipExport.Core.Drawing;

namespace ShipExport.Core.Build;

/// <summary>A line about a ship: what is wrong and how to fix it. Line is its line in the ship file.</summary>
public sealed record ShipProblem(string Ship, int Line, bool IsWarning, string Message)
{
    public string Text => $"{(IsWarning ? "Warning" : "Mistake")}, {Ship}, line {Line}: {Message}";
}

/// <summary>Where a mod sells its ships: a list of Ship Vendor Framework.</summary>
public sealed record VendorList(string EditorId, string Label);

/// <summary>The one file that calls BuildKit's ship builder.</summary>
internal static partial class Builder
{
    public const string Framework = ShipFile.VendorFramework;
    public const string DefaultVendor = ShipPluginOptions.DefaultVendor;
    /// <summary>What the builder adds to a ship's record name for its other records.</summary>
    static readonly string[] Endings = ["", "_AutopilotAI", "_LBF", "_FLST"];

    /// <summary>The mistakes in a ship file, without a look at the game.</summary>
    public static IReadOnlyList<(int Line, string Message)> Mistakes(ReadOnlySpan<byte> shipFile) =>
        [.. ShipFile.Parse("ship", shipFile).Problems.Where(p => !p.IsWarning).Select(p => (p.Line, p.Message))];

    static T Run<T>(Func<T> work)
    {
        try { return work(); }
        // Mutagen and BuildKit throw these for a plugin or an ID file that contradicts itself.
        catch (Exception e) when (e is ArgumentException or RecordException || e.GetType() == typeof(Exception)) { throw new UserError(e.Message, e); }
    }

    /// <summary>Every model of a ship in its place.</summary>
    /// <exception cref="UserError">A part isn't in the installed game.</exception>
    public static IReadOnlyList<SceneItem> Scene(ShipDesign ship, Game game, bool inside) => Run(() =>
    {
        var (scene, problems) = ShipFile.Parse("ship", ship.Bytes).Scene(game.Records, inside);
        if (scene == null)
        {
            var first = problems.First(p => !p.IsWarning);
            int more = problems.Count(p => !p.IsWarning) - 1;
            throw new UserError($"The ship can't be drawn: {first.Message}{(more > 0 ? $" ({more} more)" : "")}");
        }
        static Vector3 Row(double[,] t, int r) => new((float)t[r, 0], (float)t[r, 1], (float)t[r, 2]);
        return scene.Models.Select(m => new SceneItem(m.Model, m.Record ?? "",
            new((float)m.Place.Position[0], (float)m.Place.Position[1], (float)m.Place.Position[2]), [Row(m.Place.Turn, 0), Row(m.Place.Turn, 1), Row(m.Place.Turn, 2)],
            (float)m.Place.Scale, m.Part, m.Part is { } part ? FirstPaint(ship.Parts[part].Paint) : null)).ToList();
    });

    static Vector3? FirstPaint(float[]?[]? paint) => paint?.FirstOrDefault(c => c != null) is { } c
        ? new(MathF.Round(c[0] * 255), MathF.Round(c[1] * 255), MathF.Round(c[2] * 255)) : null;

    static IReadOnlyList<ShipProblem> Problems(IReadOnlyList<ShipFileReport> reports) =>
        [.. reports.SelectMany(r => r.Problems.Where(p => !IsAboutDecorations(p)).Select(p => new ShipProblem(r.File.Name ?? Path.GetFileName(r.File.FilePath), p.Line, p.IsWarning, p.Message)))];

    // Decorations stay out in this version, and the program says so itself.
    static bool IsAboutDecorations(ShipFileProblem p) => p.IsWarning && p.Message.Contains("without what is placed inside it", StringComparison.Ordinal);

    /// <summary>What every record's EditorID starts with.</summary>
    static string Start(ModProject project) => project.Prefix + "_";

    /// <summary>The ships in the project's ID file that the project has no more: by the name in the ship file that is still
    /// there, or else by the record's name.</summary>
    public static IReadOnlyList<string> Gone(ModProject project)
    {
        var path = LockPath(project);
        if (!File.Exists(path)) return [];
        var ships = project.ShipFiles().Select(ShipFile.Load).ToList();
        if (ships.Any(s => s.Problems.Any(p => !p.IsWarning))) return [];   // the build names the mistake and writes nothing
        var ids = ships.Select(s => s.EditorId(Start(project))).ToHashSet(StringComparer.OrdinalIgnoreCase);
        try
        {
            var gone = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(path))!.Keys
                .Where(k => !k.StartsWith(IdLock.Retired, StringComparison.Ordinal) && !Endings.Any(e => k.EndsWith(e, StringComparison.OrdinalIgnoreCase) && ids.Contains(k[..^e.Length]))).ToList();
            if (gone.Count == 0) return [];
            var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var file in project.FilesThere().Select(ShipFile.Load))
                if (file.EditorId(Start(project)) is { } id && file.Name is { } name) names.TryAdd(id, name);
            string Named(string record) => Endings.Where(e => record.EndsWith(e, StringComparison.OrdinalIgnoreCase)).Select(e => names.GetValueOrDefault(record[..^e.Length])).FirstOrDefault(n => n != null)
                ?? (record.Split('_') is { Length: > 1 } p ? p[1] : record);
            return [.. gone.Select(Named).Distinct()];
        }
        catch (JsonException e) { throw new UserError($"{path} is damaged ({e.Message}). It keeps the record numbers of your mod, so put back your last good copy.", e); }
    }

    /// <summary>The file with the plugin's record numbers. The next build needs it.</summary>
    public static string LockPath(ModProject project) => Path.Combine(project.ShipFolder, Path.GetFileNameWithoutExtension(project.Plugin) + ".ids.lock.json");

    /// <summary>Makes the plugin in a folder. It also writes the project's ID file (<see cref="LockPath"/>), so put that back when what follows fails.</summary>
    /// <param name="removeShips">The mod may lose ships that the ID file still has.</param>
    /// <returns>the plugin's path, or null when a ship has a mistake; the masters it needs; and every mistake and warning</returns>
    public static (string? Plugin, IReadOnlyList<string> Masters, IReadOnlyList<ShipProblem> Problems) Build(ModProject project, Game game, string folder, bool removeShips = false) => Run<(string?, IReadOnlyList<string>, IReadOnlyList<ShipProblem>)>(() =>
    {
        if (!game.Has(Framework)) throw new UserError($"{Framework} isn't in the game's Data folder. Install Ship Vendor Framework: its vendors sell the ships.");
        var built = ShipFile.Build([.. project.ShipFiles().Select(ShipFile.Load)], game.Records, new(project.Plugin, Start(project))
        {
            Vendor = project.Vendor, Author = project.Author, Description = $"{project.Name} {project.Version}. Needs Ship Vendor Framework.",
            LockPath = LockPath(project), ForgetRemoved = removeShips,
        });
        var problems = Problems(built.Reports);
        if (built.Mod is not { } mod) return (null, [], problems);
        // sf-mod-check's own checks run on the finished package, the gap check among them.
        var path = PluginWriter.Write(mod, folder, game.Records, new() { GapCheck = false });
        return (path, GameData.HeaderMasters(path), problems);
    });

    [GeneratedRegex(@"\ASVF_ShipVendorList_Location_(.+)_(Always|Unique)\z", RegexOptions.IgnoreCase)]
    private static partial Regex LocationList();

    /// <summary>The places of the installed Ship Vendor Framework that sell ships; none when it isn't installed.</summary>
    public static IReadOnlyList<VendorList> Vendors(Game game) => !game.Has(Framework) ? [] : Run(() =>
        game.Records.Open(Framework).FormLists.Select(l => l.EditorID).OfType<string>().Select(id => (Id: id, Match: LocationList().Match(id))).Where(l => l.Match.Success)
            .Select(l => new VendorList(l.Id, $"{Place(l.Match.Groups[1].Value)}: {(l.Match.Groups[2].Value.Equals("Unique", StringComparison.OrdinalIgnoreCase) ? "each ship is sold once" : "always for sale")}"))
            .OrderBy(l => l.Label, StringComparer.OrdinalIgnoreCase).ToList());

    /// <summary>"The Den" for DenThe, "New Atlantis" for NewAtlantis.</summary>
    internal static string Place(string id)
    {
        if (id.EndsWith("The", StringComparison.Ordinal) && id.Length > 3) id = "The" + id[..^3];
        return Words().Replace(id, " ");
    }

    [GeneratedRegex("(?<=[a-z])(?=[A-Z])|(?<=[A-Z])(?=[A-Z][a-z])")]
    private static partial Regex Words();
}
