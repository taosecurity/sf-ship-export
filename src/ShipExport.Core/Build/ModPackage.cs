using System.Globalization;
using System.IO.Compression;
using System.Text;
using SfModCheck;

namespace ShipExport.Core.Build;

/// <summary>What a build made.</summary>
/// <param name="Ok">the package is there and the checks found nothing that breaks it</param>
/// <param name="Zip">the mod, ready for a mod manager; null when nothing was written</param>
/// <param name="Checks">what sf-mod-check says about the finished package</param>
public sealed record PackageResult(bool Ok, string? Zip, string? Plugin, IReadOnlyList<string> Files, IReadOnlyList<string> Needs, IReadOnlyList<ShipProblem> Problems, IReadOnlyList<string> Checks, string Summary);

/// <summary>Builds a ship mod: the plugin, a zip for mod managers, a README, and for Creations the text and steps for the upload.</summary>
public static class ModPackage
{
    /// <param name="outFolder">where the files go; null: builds\version in the project's folder</param>
    /// <param name="removeShips">Build without the ships that the last build had and the project doesn't. Players who own one lose it.</param>
    /// <exception cref="UserError">The project isn't ready, or something it needs is missing.</exception>
    public static PackageResult Build(ModProject project, Game game, string? outFolder = null, bool removeShips = false, Action<string>? step = null, CancellationToken cancel = default)
    {
        OutputFile.Folder(project.Folder);   // the record numbers go there, and it may be in the game's Data folder
        if (project.Problems() is { Count: > 0 } wrong) throw new UserError(string.Join(" ", wrong));
        if (!removeShips && project.RemovedShips() is { Count: > 0 } gone)
            throw new UserError($"The last build had ships that aren't in the project now: {string.Join(", ", gone)}. Players who own one would lose it in an update. " +
                                "Put the ship back, or use --remove-ships to build without it.");
        var (numbers, builds) = (Builder.LockPath(project), Path.Combine(project.Folder, "builds"));
        var before = File.Exists(numbers) ? File.ReadAllBytes(numbers) : null;
        var earlier = Directory.Exists(builds) && Directory.EnumerateFiles(builds, project.Plugin, SearchOption.AllDirectories).Any() ? builds : Path.Combine(outFolder ?? builds, project.Plugin);
        if (before == null && (earlier == builds || File.Exists(earlier)))
            throw new UserError($"{numbers} is missing, and this mod was built before. The file keeps the record numbers, and with other numbers players lose their ships. " +
                                $"Put it back from a copy. If nobody has the mod yet, delete {earlier} to start new.");

        var folder = OutputFile.Folder(outFolder ?? Path.Combine(builds, project.Version));
        var stem = Path.GetFileNameWithoutExtension(project.Plugin);
        var zip = Path.Combine(folder, $"{stem}-{project.Version}.zip");
        var readme = Path.Combine(folder, $"README-{stem}.txt");
        var creations = Path.Combine(folder, $"CREATIONS-{stem}.txt");
        var plugin = Path.Combine(folder, project.Plugin);
        // The files of an earlier build of this version go first, so that a failed build can't pass for a good one.
        foreach (var old in new[] { zip, readme, creations, plugin }) File.Delete(old);

        step?.Invoke("Building the plugin");
        var temp = Directory.CreateTempSubdirectory("ship-export-").FullName;
        bool written = false;
        try
        {
            File.Delete(numbers + ".tmp");   // BuildKit writes there first, and a link that came with the project would lead to another file
            var (built, masters, problems) = Builder.Build(project, game, temp, removeShips);
            cancel.ThrowIfCancellationRequested();
            int mistakes = problems.Count(p => !p.IsWarning), warnings = problems.Count - mistakes;
            if (built == null) return new(false, null, null, [], [], problems, [], $"Nothing was written: {Count(mistakes, "mistake")} in the ships.");

            var needs = masters.Where(m => !m.Equals(Game.MainPlugin, StringComparison.OrdinalIgnoreCase)).ToList();
            var ships = project.ShipFiles().Select(ShipDesign.Load).ToList();
            var text = Readme(project, ships, needs, Builder.Vendors(game).FirstOrDefault(v => v.EditorId.Equals(project.Vendor, StringComparison.OrdinalIgnoreCase))?.Label ?? project.Vendor);
            var tempZip = Path.Combine(temp, Path.GetFileName(zip));
            using (var z = ZipFile.Open(tempZip, ZipArchiveMode.Create))
            {
                z.CreateEntryFromFile(built, project.Plugin);
                using var w = new StreamWriter(z.CreateEntry(Path.GetFileName(readme)).Open(), new UTF8Encoding(false));
                w.Write(text);
            }
            var others = needs.Where(n => !Game.IsOfficial(n) && !n.Equals(Builder.Framework, StringComparison.OrdinalIgnoreCase)).ToList();
            step?.Invoke("Checking the mod");
            var (code, lines) = Checked(tempZip, game, project.For, others);
            cancel.ThrowIfCancellationRequested();

            OutputFile.Write(plugin, File.ReadAllBytes(built), replace: true);
            OutputFile.Write(zip, File.ReadAllBytes(tempZip), replace: true);
            OutputFile.Write(readme, text, replace: true);
            var files = new List<string> { zip, plugin, readme };
            if (project.For == ModTarget.Creations)
            {
                OutputFile.Write(creations, CreationsText(project, ships, needs), replace: true);
                files.Add(creations);
            }
            written = true;
            var notes = new List<string>(lines);
            if (others.Count > 0) notes.Insert(0, $"The ships have parts of other mods, so players need these too: {string.Join(", ", others)}."
                                                  + (project.For == ModTarget.Creations ? " This program can't look them up: each one must be on Creations for every platform you publish to." : ""));
            return new(code == 0, zip, plugin, files, needs, problems, notes, code switch
            {
                0 => $"Built {Path.GetFileName(zip)} with {Count(ships.Count, "ship")}. {Count(warnings, "warning")}. sf-mod-check found no errors.",
                1 => $"Built {Path.GetFileName(zip)}, but sf-mod-check found problems. Look at them before you use the mod.",
                _ => $"Built {Path.GetFileName(zip)}, but it couldn't be checked. Look at the reason before you use the mod.",
            });
        }
        finally
        {
            // A build that didn't finish leaves the record numbers as they were.
            if (!written && before != null) OutputFile.Write(numbers, before, replace: true);
            else if (!written) File.Delete(numbers);
            Directory.Delete(temp, true);
        }
    }

    /// <summary>Where ships can be sold; none without Ship Vendor Framework.</summary>
    public static IReadOnlyList<VendorList> Vendors(Game game) => Builder.Vendors(game);

    static string Count(int n, string what) => $"{n} {what}{(n == 1 ? "" : "s")}";

    static readonly Lock OneCheck = new();

    /// <summary>Runs sf-mod-check's release check inside this program. It prints, so its text is caught here.</summary>
    /// <param name="others">the mods whose parts the ships have. The result tells the user to look them up on Creations, so the check doesn't.</param>
    static (int Code, IReadOnlyList<string> Lines) Checked(string zip, Game game, ModTarget target, IReadOnlyList<string> others)
    {
        lock (OneCheck)
        {
            var (output, error) = (Console.Out, Console.Error);
            using var text = new StringWriter(CultureInfo.InvariantCulture);
            try
            {
                Console.SetOut(text);
                Console.SetError(TextWriter.Null);
                string[] args = [zip, "--data", game.DataDir, .. target == ModTarget.Creations ? ["--profile", "creations", .. others.Prepend(Builder.Framework).SelectMany(m => new[] { "--creations-master", m })] : Array.Empty<string>(), "--quiet"];
                int code = ReleaseCommand.Run(args, "", "");
                return (code, [.. text.ToString().Split('\n').Select(l => l.TrimEnd('\r').Replace(Path.GetDirectoryName(zip) + Path.DirectorySeparatorChar, ""))
                    // its notes are about checks that weren't needed and options of its own
                    .Where(l => l.Trim().Length > 0 && !l.TrimStart().StartsWith("NOTE ", StringComparison.Ordinal))]);
            }
            finally
            {
                Console.SetOut(output);
                Console.SetError(error);
            }
        }
    }

    static IEnumerable<string> Designers(ModProject p) => p.Ships.Select(s => s.Designer.Trim()).Where(d => d != "").Distinct();

    static string Credit(ModShip s) => s.Designer.Trim() == "" ? "" : $", designed by {s.Designer.Trim()}";

    static string Readme(ModProject p, List<ShipDesign> ships, List<string> needs, string vendor)
    {
        var t = new StringBuilder();
        void Line(string s = "") => t.Append(s).Append("\r\n");
        Line($"{p.Name} {p.Version}");
        Line($"by {p.Author}");
        Line();
        if (p.Description.Trim() != "") { Line(p.Description.Trim().ReplaceLineEndings("\r\n")); Line(); }
        Line("SHIPS");
        for (int i = 0; i < ships.Count; i++) Line($"- {ships[i].Name}{Credit(p.Ships[i])}");
        Line();
        Line("WHAT YOU NEED");
        foreach (var n in needs) Line($"- {n}{(n.Equals(Builder.Framework, StringComparison.OrdinalIgnoreCase) ? " (Ship Vendor Framework)" : Game.IsOfficial(n) ? " (comes with the game or one of its official add-ons)" : "")}");
        Line();
        Line("HOW TO GET THE SHIPS");
        Line($"Buy them from the ship vendor. Place: {vendor}.");
        Line("In a game that is already running, it can take up to 7 days of game time until the vendor has them.");
        Line();
        Line("BEFORE YOU REMOVE THIS MOD");
        Line("A ship you bought is part of this mod, so expect to lose it when the mod is gone.");
        Line("Make another ship your home ship, move your cargo and crew out, sell the ship, and save.");
        Line("Keep a save from before you installed the mod.");
        Line();
        Line("CREDITS");
        Line("- Ship Vendor Framework by rux616, whose vendors sell the ships");
        foreach (var s in Designers(p)) Line($"- {s}, ship design");
        Line($"- Made with {ProductInfo.Name} {ProductInfo.Version}");
        return t.ToString();
    }

    static string CreationsText(ModProject p, List<ShipDesign> ships, List<string> needs)
    {
        var t = new StringBuilder();
        void Line(string s = "") => t.Append(s).Append("\r\n");
        Line("DESCRIPTION TO PASTE");
        Line();
        Line(p.Description.Trim() != "" ? p.Description.Trim().ReplaceLineEndings("\r\n") : $"Adds {Count(ships.Count, "ship")} to a ship vendor: {string.Join(", ", ships.Select(s => s.Name))}.");
        Line("Requires Ship Vendor Framework.");
        foreach (var s in Designers(p)) Line($"Ship design by {s}, used with permission.");
        Line();
        Line("REQUIRED CREATIONS TO NAME ON THE PAGE");
        foreach (var n in needs.Where(n => !Game.IsOfficial(n))) Line($"- {n}");
        Line();
        Line("STEPS");
        Line("1. Install the mod from its zip and buy, board and fly every ship once.");
        Line("2. Look up each required Creation. Publish only for the platforms that all of them are on.");
        Line("3. Open the Creation Kit, load the plugin as the active file, and choose File, Upload Plugin and Archive Bethesda.net.");
        Line("4. The mod has no archives, because it holds only records.");
        Line("5. Add your own screenshots from the game.");
        return t.ToString();
    }
}
