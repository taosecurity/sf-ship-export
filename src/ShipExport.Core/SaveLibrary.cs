using System.Collections.Concurrent;
using SfsReader;

namespace ShipExport.Core;

/// <summary>One ship in one save, or a ship file.</summary>
/// <param name="File">The save or the ship file.</param>
/// <param name="Name">The player's name for the ship; empty when the save has none.</param>
/// <param name="Mine">Whether the player owns it.</param>
/// <param name="Problem">Why it can't be exported, or null.</param>
/// <param name="Look">The same for ships with the same parts, places and paint; empty without a part list.</param>
/// <param name="Made">For a ship without a part list: the record it was made from.</param>
public sealed record ShipInSave(string File, DateTime Saved, string Character, string GameVersion, uint FormId, string Name, bool Mine, bool Home,
                                int Parts, string? Problem, string Look, IReadOnlyList<string> Plugins, (string Plugin, uint LocalId)? Made)
{
    public bool IsFile => FormId == 0;
    public bool HasPartList => Look.Length > 0;
    /// <summary>The save's list of the player's ships can't be read, so <see cref="Mine"/> is only a guess.</summary>
    public bool OwnerUnknown { get; init; }
}

/// <summary>A save or ship file that gave no ships, and why. Old: only its save version is too old.</summary>
public sealed record SkippedFile(string File, string Reason, bool Old);

/// <summary>One layout of a ship, with the saves that have it, newest first.</summary>
public sealed record ShipVersion(IReadOnlyList<ShipInSave> Saves)
{
    public ShipInSave Newest => Saves[0];
}

/// <summary>One line of the ship list: a ship by its character and name, with its layouts, newest first.</summary>
/// <param name="Twin">another entry of this character, or another ship file, has the same name</param>
public sealed record ShipEntry(IReadOnlyList<ShipVersion> Versions, bool Twin = false)
{
    public ShipInSave Newest => Versions[0].Newest;
    public string Name => Newest.Name;
    public string Character => Newest.Character;
    public bool CanExport => Newest.Problem == null;
    public int SaveCount => Versions.Sum(v => v.Saves.Count);
}

public sealed record LibraryProgress(int Done, int Total);

/// <summary>The ships of some saves, folders of saves and ship files. Everything is only read.</summary>
public sealed record SaveLibrary(IReadOnlyList<ShipEntry> Ships, IReadOnlyList<SkippedFile> Skipped, int Saves, int ShipFiles)
{
    public const string NoPartList = "The save has no part list for this ship. A ship gets one when you change it in the ship builder.";
    /// <summary>Follows the number of <see cref="OldSaves"/>.</summary>
    public const string OldSavesText = "save(s) are from an older game version, so no ships can be read from them. Load one in the current game, save again, and open the new save.";
    public int OldSaves => Skipped.Count(s => s.Old);
    /// <summary>A save unpacks to 10 to 150 MB, so only a few are open at once.</summary>
    static int AtOnce => Math.Clamp(Environment.ProcessorCount / 2, 1, 4);

    /// <summary>Every save (.sfs) and ship file that these paths name. A folder is searched with the folders in it.</summary>
    /// <exception cref="UserError">A path doesn't exist or is another kind of file.</exception>
    public static IReadOnlyList<string> Files(IEnumerable<string> paths)
    {
        var found = new List<string>();
        foreach (var path in paths)
        {
            if (Directory.Exists(path))
                found.AddRange(Directory.EnumerateFiles(path, "*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true }).Where(f => IsSave(f) || IsShipFile(f)));
            else if (!File.Exists(path)) throw new UserError($"There is no file or folder {path}. Check the name.");
            else if (IsSave(path) || IsShipFile(path)) found.Add(path);
            else throw new UserError($"{path} is neither a save (.sfs) nor a ship file ({ShipDesign.Extension}).");
        }
        return [.. found.Select(Path.GetFullPath).Distinct(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal)];
    }

    static bool IsSave(string f) => f.EndsWith(".sfs", StringComparison.OrdinalIgnoreCase);
    public static bool IsShipFile(string f) => f.EndsWith(ShipDesign.Extension, StringComparison.OrdinalIgnoreCase);

    public static SaveLibrary Open(IEnumerable<string> paths, IProgress<LibraryProgress>? progress = null, CancellationToken cancel = default)
    {
        var files = Files(paths);
        var ships = new ConcurrentBag<ShipInSave>();
        var skipped = new ConcurrentBag<SkippedFile>();
        int done = 0;
        Parallel.ForEach(files, new ParallelOptions { MaxDegreeOfParallelism = AtOnce, CancellationToken = cancel }, file =>
        {
            try
            {
                foreach (var s in IsShipFile(file) ? [ReadShipFile(file)] : ReadSave(file, skipped)) ships.Add(s);
            }
            catch (Exception e) when (UserError.IsExpected(e)) { skipped.Add(new(file, SafeText.OneLine(e.Message), false)); }
            progress?.Report(new(Interlocked.Increment(ref done), files.Count));
        });
        return new(Group(ships), [.. skipped.OrderBy(s => s.File, StringComparer.OrdinalIgnoreCase)], files.Count(IsSave), files.Count(IsShipFile));
    }

    static ShipInSave ReadShipFile(string file)
    {
        var design = ShipDesign.Load(file);
        return new(file, File.GetLastWriteTimeUtc(file), "", design.GameVersion ?? "", 0, design.Name, true, false, design.Parts.Count, null, design.LookKey, design.PartPlugins, null);
    }

    static IEnumerable<ShipInSave> ReadSave(string file, ConcurrentBag<SkippedFile> skipped)
    {
        var (container, save) = SaveFile.Open(file);
        if (!SaveBody.SupportedSaveVersions.Contains(save.SaveVersion))
        {
            skipped.Add(new(file, $"It was saved by game {save.CurrentGameVersion}. Load it in the current game and save again, then open the new save.", true));
            return [];
        }
        var body = SaveBody.Parse(container.Inner, save);
        var custom = CustomShips.Read(container.Inner, save, body);
        IReadOnlyList<OwnedShip>? owned = null;
        // Read also gives ships that the game doesn't list as owned, such as one that only the ship quest still has. They aren't the
        // player's, so problems with the quest's list don't matter here.
        try { owned = [.. OwnedShips.Read(container.Inner, save, body, []).Where(s => s.Owned)]; }
        catch (InvalidDataException e) { skipped.Add(new(file, $"The list of owned ships can't be read ({e.Message}), so every ship in it shows as yours.", false)); }

        ShipInSave Row(uint formId, OwnedShip? mine, CustomShip? ship) => new(file, save.SaveTimeUtc, save.PlayerName, save.CurrentGameVersion, formId, ship?.Name ?? "",
            owned == null || mine != null, mine?.Home == true, ship?.Parts.Count ?? 0,
            ship == null ? NoPartList : ShipFile.Problem(ship) is { } why ? $"It can't be exported: {why}." : null,
            ship == null ? "" : ShipDesign.Look(ship.Parts.Select(p => (p.Form.Plugin, p.Form.LocalId, p.Position, p.Rotation, p.Paint)), ship.WeaponGroups),
            ship == null ? [] : [.. ship.Parts.Select(p => p.Form.Plugin).Distinct(StringComparer.OrdinalIgnoreCase)],
            ship != null ? null : (mine?.Base ?? mine?.Form) is { IsCreated: false, IsNull: false } b ? (b.Plugin, b.LocalId) : null) { OwnerUnknown = owned == null };

        var mineById = (owned ?? []).ToDictionary(s => s.Form.FormId);
        return [.. custom.Ships.Select(s => Row(s.Form.FormId, mineById.GetValueOrDefault(s.Form.FormId), s)),
                .. (owned ?? []).Where(s => custom.Find(s.Form.FormId) == null).Select(s => Row(s.Form.FormId, s, null))];
    }

    /// <summary>One entry for each ship of a character, and one for each ship file. The game gives a ship a new form ID now and
    /// then, so a ship goes by its name; a ship without a part list goes by the record it was made from.</summary>
    internal static IReadOnlyList<ShipEntry> Group(IEnumerable<ShipInSave> ships) =>
        [.. ships.GroupBy(s => (s.Character, s.Name, s.Mine, s.IsFile, s.HasPartList, s.Made))
            .SelectMany(g => Apart([.. g]) is var each && each.Count == 1 ? [Entry(each[0], false)] : each.Select(s => Entry(s, true)))
            .OrderByDescending(e => e.CanExport).ThenByDescending(e => e.Newest.Saved)
            .ThenBy(e => e.Name, StringComparer.OrdinalIgnoreCase).ThenBy(e => e.Newest.FormId).ThenBy(e => e.Newest.File, StringComparer.Ordinal)];

    static ShipEntry Entry(IEnumerable<ShipInSave> ship, bool twin) => new([.. ship.GroupBy(s => s.Look)
        .Select(v => new ShipVersion([.. v.OrderByDescending(s => s.Saved).ThenBy(s => s.File, StringComparer.Ordinal)]))
        .OrderByDescending(v => v.Newest.Saved).ThenBy(v => v.Newest.Look, StringComparer.Ordinal)], twin);

    /// <summary>Takes ships of one name apart. Two in one save are two ships, in every save. Without such a save, they are one
    /// ship, whatever its form IDs. Else a form ID that is new in another save goes to the ship with the same layout, or to the
    /// only one that isn't in that save too; one that could be either stays by itself.</summary>
    static List<List<ShipInSave>> Apart(List<ShipInSave> same)
    {
        if (same[0].IsFile) return [.. same.Select(s => new List<ShipInSave> { s })];
        if (!same.GroupBy(s => s.File).Any(f => f.Count() > 1)) return [same];
        var each = same.GroupBy(s => s.FormId).OrderByDescending(g => g.Max(s => s.Saved)).ThenBy(g => g.Key).Select(g => g.ToList()).ToList();
        static bool Together(List<ShipInSave> a, List<ShipInSave> b) => a.Any(x => b.Any(y => x.File == y.File));
        void Join(Func<List<ShipInSave>, List<List<ShipInSave>>, List<ShipInSave>?> find)
        {
            for (int i = 1; i < each.Count; i++)
            {
                if (find(each[i], [.. each.Where(o => o != each[i] && !Together(o, each[i]))]) is not { } ship) continue;
                ship.AddRange(each[i]);
                each.RemoveAt(i);
                i = 0;   // what was joined can settle another one
            }
        }
        Join((s, others) => others.Find(o => o.Any(x => s.Any(y => x.Look == y.Look))));
        Join((s, others) => others.Count == 1 ? others[0] : null);
        return each;
    }

    /// <summary>The save folders that exist on this computer: the user's own on Windows, and Steam's Proton folder on Linux.</summary>
    public static IReadOnlyList<string> UsualFolders()
    {
        const string inside = "My Games/Starfield/Saves";
        var candidates = new List<string>();
        if (Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments) is { Length: > 0 } documents) candidates.Add(Path.Combine(documents, inside));
        if (Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) is { Length: > 0 } home && !OperatingSystem.IsWindows())
            foreach (var steam in new[] { ".steam/steam", ".local/share/Steam", ".var/app/com.valvesoftware.Steam/.local/share/Steam" })
                candidates.Add(Path.Combine(home, steam, "steamapps/compatdata/1716740/pfx/drive_c/users/steamuser/Documents", inside));
        return [.. candidates.Where(Directory.Exists).Select(d => new DirectoryInfo(d).ResolveLinkTarget(true)?.FullName ?? Path.GetFullPath(d)).Distinct()];
    }
}
