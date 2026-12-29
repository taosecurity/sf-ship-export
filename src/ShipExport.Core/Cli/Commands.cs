using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using ShipExport.Core.Build;
using ShipExport.Core.Drawing;
using ShipExport.Core.Logging;
using ShipExport.Core.Platform;
using SfModCheck;

namespace ShipExport.Core.Cli;

/// <summary>The commands. Each one is declared once, as a CommandSpec, and both the help and the PMT command list come from that.
/// Results go to the output; notes and errors go to the error output.</summary>
public sealed class Commands(TextWriter output, TextWriter error, Logger log, AppPaths paths)
{
    static readonly CommandExit[] Exits =
    [
        new(ExitCodes.Ok, ExitResult.Ok, "Done."), new(ExitCodes.Attention, ExitResult.Attention, "Done, but some files or ships were left out, or a check found problems."),
        new(ExitCodes.Failed, ExitResult.Failed, "It could not run."), new(ExitCodes.StartFailed, ExitResult.Failed, ExitCodes.StartFailedText),
    ];
    static readonly Param Source = new("source", "A save (.sfs), a ship file (.ship.json) or a folder of them.", Accepts.File, Accepts.Folder) { Required = true, Repeatable = true };
    static readonly Param One = new("source", "A save (.sfs), a ship file (.ship.json) or a folder of them. The newest version of the ship counts.", Accepts.File, Accepts.Folder) { Required = true, Repeatable = true };
    static readonly Param Ship = new("--ship", "The ship's name, or its form ID as list shows it. Not needed when there is only one.", Accepts.Text) { What = "a ship's name or form ID", Example = "\"Star Runner\"" };
    static readonly Param Data = new("--data", "The game's Data folder. Without it, the program looks in the usual places.", Accepts.DataFolder) { What = "the Data folder", Example = "\"C:\\Games\\Starfield\\Data\"" };
    static readonly Param Json = new("--json", "Print one JSON object and nothing else.", Accepts.Switch);
    static readonly Param Out = new("--out", "The folder to write to. It is made when it isn't there.", Accepts.Folder) { Required = true, Output = true, What = "a folder", Example = "MyShips" };

    static readonly CommandSpec List = new("list", "List the ships in saves and ship files.")
    {
        Help = "One line for each ship of a character, newest first. It reads no game file and changes nothing.",
        Arguments = [Source], Options = [new("--others", "Also list ships that the player doesn't own.", Accepts.Switch), Json],
        Returns = [new(OutputKind.Text, "stdout"), new(OutputKind.Json, "stdout") { With = ["--json"] }], ExitCodes = Exits,
    };
    static readonly CommandSpec Show = new("show", "Show one ship's statistics, needed plugins and parts.")
    {
        Arguments = [One], Options = [Ship, Data, Json], Returns = [new(OutputKind.Text, "stdout"), new(OutputKind.Json, "stdout") { With = ["--json"] }], ExitCodes = Exits,
    };
    static readonly CommandSpec Export = new("export", "Write ships as ship files.")
    {
        Help = "Writes one .ship.json file for each ship. Without --ship, every ship that the player owns and that can be exported. No file is replaced.",
        Arguments = [Source], Writes = WriteKind.Folder, WritesTo = "--out",
        Options = [Out, Ship with { Repeatable = true, Help = "Only this ship: its name, or its form ID as list shows it." },
                   new("--designer", "Who designed the ships, as a credit in the files.", Accepts.Text) { What = "a name", Example = "\"Sam Coe\"" },
                   new("--no-names", "Leave out the parts' names, so the game isn't needed.", Accepts.Switch), Data],
        Returns = [new(OutputKind.Files, "--out")], ExitCodes = Exits,
    };
    static readonly CommandSpec DrawSpec = new("draw", "Draw a ship from seven sides, with a sheet, as PNG files.")
    {
        Help = "Each picture has the ship's name and a scale, and the seven views and the sheet have its statistics. Each one is saved twice: on black, and on white for a printer.",
        Arguments = [One], Writes = WriteKind.Folder, WritesTo = "--out",
        Options = [Out, Ship, new("--decks", "Draw deck plans in place of the outside views.", Accepts.Switch),
                   new("--size", $"The size of one view in pixels, {ShipPictures.MinSize} to {ShipPictures.MaxSize}. The statistics come below it.", Accepts.Integer) { Default = "1024", Minimum = ShipPictures.MinSize, Maximum = ShipPictures.MaxSize, What = "a number", Example = "1024" }, Data],
        Returns = [new(OutputKind.Files, "--out")], ExitCodes = Exits,
    };
    static readonly CommandSpec MovieSpec = new("movie", "Make a movie of the turning ship, as an MP4 file.")
    {
        Help = "20 seconds of 1920 by 1080 pixels, without sound: once around the ship and once over it. On Windows it uses Windows' own encoder, and on Linux the installed ffmpeg.",
        Arguments = [One], Writes = WriteKind.Folder, WritesTo = "--out", Options = [Out, Ship, Data], Returns = [new(OutputKind.Files, "--out")], ExitCodes = Exits,
    };
    static readonly CommandSpec BuildSpec = new("build", "Build a mod from a ship mod project.")
    {
        Help = "Makes the plugin, a zip for mod managers and a README, and checks them. The project is made in the window, or by hand (see AGENTS.md).",
        Arguments = [new("project", $"The project's folder, or its {ModProject.Extension} file.", Accepts.Folder, Accepts.File) { Required = true }], Writes = WriteKind.Folder, WritesTo = "the project's builds folder",
        Options = [Out with { Required = false, Help = "The folder to write to. Without it, builds\\<version> in the project." },
                   new("--remove-ships", "Build without the ships that you took out of the project since the last build. Players who own one lose it. The other ships keep their record numbers.", Accepts.Switch), Data],
        Returns = [new(OutputKind.Files, "--out")], ExitCodes = Exits,
    };
    static readonly CommandSpec ListCommands = new("commands", "List this program's commands.")
    {
        Options = [Json with { Help = "Print them in the PMT command list v1 format, for a program that builds menus." }],
        Returns = [new(OutputKind.Text, "stdout"), new(OutputKind.Json, "stdout") { With = ["--json"] }], ExitCodes = [Exits[0], Exits[2]],
    };
    internal static readonly CommandSpec[] All = [List, Show, Export, DrawSpec, MovieSpec, BuildSpec, ListCommands];

    static readonly JsonSerializerOptions Indented = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    void Print(string line = "") => safe.WriteLine(line);
    readonly SfsReader.SafeText.Writer safe = new(output), safeError = new(error);

    /// <summary>JSON with the signs escaped that could change how a terminal shows it, and in an old code page every sign that
    /// isn't ASCII: some become control codes there.</summary>
    void PrintJson(string json) => output.WriteLine(string.Concat(json.Select(c =>
        c > 0x7E && (SfsReader.SafeText.IsRaw(c) || char.IsSurrogate(c) || output.Encoding.CodePage is not (65001 or 1200)) ? $"\\u{(int)c:x4}" : c.ToString())));
    void Note(string line)
    {
        safeError.WriteLine(line);
        log.Info(line);
    }

    /// <summary>Runs a command line that <see cref="CommandWords.Prints"/>.</summary>
    /// <returns>the exit code</returns>
    public int Run(string[] args, CancellationToken cancel = default)
    {
        try
        {
            return args[0] switch
            {
                "help" or "--help" or "-h" => Help(),
                "version" or "--version" => Said($"{ProductInfo.Command} {ProductInfo.Version}"),
                "paths" => Said($"Settings: {paths.SettingsFile}\nLogs:     {paths.LogDir}\nPictures: {paths.CacheDir} (can be deleted at any time)"),
                "list" => RunList(args[1..], cancel), "show" => RunShow(args[1..], cancel), "export" => RunExport(args[1..], cancel),
                "draw" => RunDraw(args[1..], cancel), "movie" => RunMovie(args[1..], cancel), "build" => RunBuild(args[1..], cancel), "commands" => RunCommands(args[1..]),
                _ => throw new UserError($"There is no command or option {args[0]}. Run {ProductInfo.Command} --help to see them."),
            };
        }
        catch (OperationCanceledException) { return Fail("stopped by you"); }
        catch (Exception e) when (UserError.IsExpected(e))
        {
            log.Error(e.Message, e);
            return Fail(e.Message);
        }
    }

    int Fail(string why)
    {
        safeError.WriteLine($"{ProductInfo.Command}: {why}");
        return ExitCodes.Failed;
    }

    int Said(string text)
    {
        foreach (var line in text.Split('\n')) Print(line);
        return ExitCodes.Ok;
    }

    int Result(bool clean, string text)
    {
        Note($"RESULT: {(clean ? "OK" : "INCOMPLETE")}, {text}");
        return clean ? ExitCodes.Ok : ExitCodes.Attention;
    }

    /// <summary>Reads a command's options. Null: its help was printed.</summary>
    Options? Read(CommandSpec spec, string[] args)
    {
        var o = new Options();
        var reader = new OptionReader(spec);
        foreach (var p in spec.Options)
            if (p.IsSwitch) reader.Switch(p.Name, () => o.On.Add(p.Name));
            else reader.Value(p.Name, v => { if (!o.Values.TryGetValue(p.Name, out var all)) o.Values[p.Name] = all = []; if (all.Count > 0 && !p.Repeatable) return new($"{p.Name} is there twice. Give it once."); all.Add(v); return null; });
        reader.Argument(v => { if (spec.Arguments.Length == 0 || (o.Sources.Count > 0 && !spec.Arguments[0].Repeatable)) return new($"{spec.Name} has no use for {v}."); o.Sources.Add(v); return null; });
        if (reader.Read(args, out var help) is { } problem) throw new UserError($"{problem.Message}{(problem.Message.EndsWith('.') ? "" : ".")} Run {ProductInfo.Command} {spec.Name} --help to see how it works.");
        if (help) { foreach (var line in Usage(spec)) Print(line); return null; }
        if (spec.Arguments.Length > 0 && o.Sources.Count == 0) throw new UserError($"{spec.Name} needs a {spec.Arguments[0].Name}: {spec.Arguments[0].Help}");
        if (spec.Options.FirstOrDefault(p => p.Required && !o.Values.ContainsKey(p.Name)) is { } missing) throw new UserError($"{spec.Name} needs {missing.Name}, as in {missing.Name} {missing.Example}. {missing.Help}");
        return o;
    }

    sealed class Options
    {
        public List<string> Sources { get; } = [];
        public HashSet<string> On { get; } = [];
        public Dictionary<string, List<string>> Values { get; } = [];
        public string? this[string name] => Values.GetValueOrDefault(name)?[0];
    }

    static IEnumerable<string> Usage(CommandSpec c)
    {
        var words = c.Arguments.Select(a => $"<{a.Name}>{(a.Repeatable ? "..." : "")}").Concat(c.Options.Select(o => { var t = o.IsSwitch ? o.Name : $"{o.Name} <{o.What.Split(' ')[^1]}>"; return o.Required ? t : $"[{t}]{(o.Repeatable ? "..." : "")}"; }));
        yield return $"{ProductInfo.Command} {c.Name} {string.Join(' ', words)}";
        yield return $"  {c.Summary}{(c.Help == null ? "" : " " + c.Help)}";
        foreach (var p in c.Arguments.Concat(c.Options)) yield return $"    {p.Name,-18} {p.Help}";
    }

    int Help()
    {
        Print($"{ProductInfo.Name} {ProductInfo.Version}: turns ships in Starfield saves into ship files, pictures and mods.");
        Print("It never changes a save or the game, and it uses no network.");
        Print();
        Print($"{ProductInfo.Command} [<save, ship file or folder>...]");
        Print("  Opens the window, with these files if there are any.");
        foreach (var c in All)
        {
            Print();
            foreach (var line in Usage(c)) Print(line);
        }
        Print();
        Print($"{ProductInfo.Command} paths | --version | --help");
        Print();
        Print("Exit codes: 0 done; 1 done, but something was left out or a check found problems; 2 it could not run; 5 " + ExitCodes.StartFailedText);
        return ExitCodes.Ok;
    }

    int RunCommands(string[] args)
    {
        if (Read(ListCommands, args) is not { } o) return ExitCodes.Ok;
        if (!o.On.Contains("--json")) return Said(string.Join('\n', All.Select(c => $"{c.Name,-10} {c.Summary}")));
        var list = JsonNode.Parse(CommandsCommand.Json(All, ProductInfo.Version))!;
        list["tool"] = ProductInfo.Command;
        PrintJson(list.ToJsonString(Indented));
        return ExitCodes.Ok;
    }

    SaveLibrary Open(IReadOnlyList<string> sources, CancellationToken cancel = default)
    {
        var library = SaveLibrary.Open(sources, null, cancel);
        log.Hide(library.Ships.Select(s => s.Character));
        log.Info($"Read {library.Saves} saves and {library.ShipFiles} ship files: {library.Ships.Count} ships, {library.Skipped.Count} skipped.");
        if (library.OldSaves is > 0 and var old) Note($"{old} {SaveLibrary.OldSavesText}");
        foreach (var s in library.Skipped.Where(s => !s.Old)) Note($"{Path.GetFileName(s.File)}: {s.Reason}");
        return library;
    }

    static string Id(ShipInSave s) => s.IsFile ? "file" : s.FormId.ToString("X8", CultureInfo.InvariantCulture);
    static string NameOf(ShipEntry e) => e.Name.Length > 0 ? e.Name : e.Newest.Made is { } m ? $"(no name; made from {m.LocalId:X6}:{m.Plugin})" : "(no name)";

    int RunList(string[] args, CancellationToken cancel)
    {
        if (Read(List, args) is not { } o) return ExitCodes.Ok;
        var library = Open(o.Sources, cancel);
        var ships = library.Ships.Where(s => s.Newest.Mine || o.On.Contains("--others")).ToList();
        if (o.On.Contains("--json"))
            PrintJson(JsonSerializer.Serialize(new
            {
                schemaVersion = 1, tool = $"{ProductInfo.Command} {ProductInfo.Version}", saves = library.Saves, shipFiles = library.ShipFiles,
                ships = ships.Select(s => new
                {
                    name = s.Name, character = s.Character, formId = Id(s.Newest), file = s.Newest.File, saved = s.Newest.Saved, gameVersion = s.Newest.GameVersion, owned = s.Newest.Mine, homeShip = s.Newest.Home,
                    parts = s.Newest.Parts, canExport = s.CanExport, reason = s.Newest.Problem, plugins = s.Newest.Plugins, saves = s.SaveCount,
                    versions = s.Versions.Select(v => new { saved = v.Newest.Saved, file = v.Newest.File, formId = Id(v.Newest), parts = v.Newest.Parts, saves = v.Saves.Count }),
                }),
                skipped = library.Skipped.Select(s => new { file = s.File, reason = s.Reason }),
            }, Indented));
        else
            foreach (var s in ships)
                Print($"{Id(s.Newest)}  {NameOf(s)}{(s.Character.Length > 0 ? $"  ({s.Character})" : "")}  {(s.CanExport ? $"{s.Newest.Parts} parts" : s.Newest.Problem)}"
                      + $"  {s.Newest.Saved.ToLocalTime():yyyy-MM-dd HH:mm}  {(s.Newest.IsFile ? Path.GetFileName(s.Newest.File) : $"{s.SaveCount} save(s), {s.Versions.Count} layout(s)")}{(s.Newest.Mine ? "" : "  not yours")}");
        int hidden = library.Ships.Count - ships.Count;
        return Result(library.Skipped.Count == 0, $"{ships.Count} ship(s) from {library.Saves} save(s) and {library.ShipFiles} ship file(s), {ships.Count(s => s.CanExport)} can be exported"
            + (library.Skipped.Count > 0 ? $"; {library.Skipped.Count} file(s) skipped" : "") + (hidden > 0 ? $"; {hidden} ship(s) of others not listed (--others)" : ""));
    }

    /// <summary>The ship that --ship names, or the only one there is.</summary>
    static ShipEntry Pick(SaveLibrary library, string? wanted)
    {
        var found = Matches(library, wanted);
        if (found.Count == 1) return found[0];
        string some = string.Join(", ", found.Take(8).Select(s => $"{NameOf(s)} {(s.Character.Length > 0 ? $"({s.Character}) " : "")}{(s.Newest.IsFile ? $"in {Path.GetFileName(s.Newest.File)}" : Id(s.Newest))}"));
        if (found.Count > 1) throw new UserError($"{found.Count} ships match{(wanted == null ? "" : $" \"{wanted}\"")}: {some}{(found.Count > 8 ? " and more" : "")}. Give only the file that you want, or for a ship in a save, its form ID with --ship.");
        throw new UserError(wanted == null ? "There is no ship that can be exported in these files." : $"No ship matches \"{wanted}\". Run {ProductInfo.Command} list to see them.");
    }

    static List<ShipEntry> Matches(SaveLibrary library, string? wanted)
    {
        if (wanted == null) return [.. library.Ships.Where(s => s.CanExport && s.Newest.Mine)];
        bool Has(ShipInSave s) => !s.IsFile && Id(s).Equals(wanted, StringComparison.OrdinalIgnoreCase);
        var now = library.Ships.Where(s => s.Name.Equals(wanted, StringComparison.OrdinalIgnoreCase) || Has(s.Newest)).ToList();
        return now.Count > 0 ? now : [.. library.Ships.Where(s => s.Versions.Any(v => v.Saves.Any(Has)))];   // a form ID from an older save
    }

    static ShipDesign Design(ShipEntry entry, Game? names)
    {
        if (entry.Newest.Problem is { } why) throw new UserError($"{NameOf(entry)}: {why}");
        return ShipDesign.Open(entry.Newest, names);
    }

    int RunShow(string[] args, CancellationToken cancel)
    {
        if (Read(Show, args) is not { } o) return ExitCodes.Ok;
        var entry = Pick(Open(o.Sources, cancel), o["--ship"]);
        using var game = new Game(o["--data"]);
        var ship = Design(entry, game);
        var facts = new ShipFacts(ship, game);
        var parts = ship.Parts.GroupBy(p => (p.Plugin, p.LocalId)).Select(g => (Key: $"{g.Key.LocalId:X6}:{g.Key.Plugin}", Name: g.First().Name ?? game.NameOf(g.Key.Plugin, g.Key.LocalId), Count: g.Count()))
            .OrderBy(p => p.Name ?? "~", StringComparer.OrdinalIgnoreCase).ToList();
        if (o.On.Contains("--json"))
            PrintJson(JsonSerializer.Serialize(new
            {
                schemaVersion = 1, tool = $"{ProductInfo.Command} {ProductInfo.Version}", name = ship.Name, designer = ship.Designer, @class = facts.Class,
                facts = facts.Facts.Select(f => new { heading = f.Heading, label = f.Label, value = f.Value }), needs = facts.Needs.Select(n => new { plugin = n.Name, official = n.Official, installed = n.Installed }),
                parts = parts.Select(p => new { part = p.Key, name = p.Name, count = p.Count }), notes = facts.Notes,
            }, Indented));
        else
        {
            Print(ship.Name + (ship.Designer == null ? "" : $", designed by {ship.Designer}"));
            foreach (var h in facts.Facts.GroupBy(f => f.Heading))
            {
                Print($"{h.Key}");
                foreach (var f in h) Print($"  {f.Label,-22} {f.Value}");
            }
            Print("Needs");
            foreach (var n in facts.Needs) Print($"  {n.Name}{(n.Official ? "" : "  (a mod)")}{(n.Installed ? "" : "  not installed")}");
            Print("Part list");
            foreach (var p in parts.GroupBy(p => p.Name ?? p.Key)) Print($"  {p.Sum(x => x.Count),3} x {p.Key}");   // a mirrored part has a record of its own and the same name
            foreach (var n in facts.Notes) Print($"Note: {n}");
        }
        return Result(facts.PartsNotFound == 0, $"{ship.Parts.Count} parts" + (facts.PartsNotFound > 0 ? $"; {facts.PartsNotFound} of them aren't in the installed game" : ""));
    }

    int RunExport(string[] args, CancellationToken cancel)
    {
        if (Read(Export, args) is not { } o) return ExitCodes.Ok;
        var library = Open(o.Sources, cancel);
        var chosen = o.Values.TryGetValue("--ship", out var wanted) ? wanted.Select(w => Pick(library, w)).Distinct().ToList() : Matches(library, null);
        if (chosen.Count == 0) throw new UserError("There is no ship that can be exported in these files.");
        using var game = o.On.Contains("--no-names") ? null : new Game(o["--data"]);
        var ships = new List<ShipDesign>();
        foreach (var c in chosen)
        {
            cancel.ThrowIfCancellationRequested();
            var ship = Design(c, game);
            ships.Add(o["--designer"] is { } who ? ship.With("designer", who) : ship);
        }
        foreach (var file in OutputFile.WriteShips(ships, o["--out"]!)) Print(file);
        return Result(library.Skipped.Count == 0, $"{ships.Count} ship file(s) written" + (library.Skipped.Count > 0 ? $"; {library.Skipped.Count} file(s) skipped" : ""));
    }

    int RunDraw(string[] args, CancellationToken cancel)
    {
        if (Read(DrawSpec, args) is not { } o) return ExitCodes.Ok;
        int size = ShipPictures.DefaultSize;
        if (o["--size"] is { } s && (!int.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out size) || size is < ShipPictures.MinSize or > ShipPictures.MaxSize))
            throw new UserError($"--size takes a whole number from {ShipPictures.MinSize} to {ShipPictures.MaxSize}, not {s}.");
        var entry = Pick(Open(o.Sources, cancel), o["--ship"]);
        using var game = new Game(o["--data"]);
        var ship = Design(entry, null);
        var folder = OutputFile.Folder(o["--out"]!);
        var set = o.On.Contains("--decks") ? ShipPictures.Decks(ship, game, size, cancel) : ShipPictures.Outside(ship, game, new(ship, game), size, null, cancel);
        foreach (var n in set.Notes) Note(n);
        var files = ShipPictures.Save(set, ship, folder);
        foreach (var path in files) Print(path);
        return Result(set.Notes.Count == 0, $"{files.Count} picture(s){(set.Size.Length > 0 ? $"; {set.Size}" : "")}");
    }

    int RunMovie(string[] args, CancellationToken cancel)
    {
        if (Read(MovieSpec, args) is not { } o) return ExitCodes.Ok;
        var entry = Pick(Open(o.Sources, cancel), o["--ship"]);
        using var game = new Game(o["--data"]);
        var ship = Design(entry, null);
        var folder = OutputFile.Folder(o["--out"]!);
        Note("Drawing the movie. It takes about a minute.");
        var movie = ShipMovie.Of(ship, game, new(ship, game), cancel);
        foreach (var n in movie.Notes) Note(n);
        Print(movie.Save(folder, null, cancel));
        return Result(movie.Notes.Count == 0, $"a movie of {ShipMovie.Frames / ShipMovie.Rate} seconds");
    }

    int RunBuild(string[] args, CancellationToken cancel)
    {
        if (Read(BuildSpec, args) is not { } o) return ExitCodes.Ok;
        var project = ModProject.Load(o.Sources[0]);
        using var game = new Game(o["--data"]);
        var done = ModPackage.Build(project, game, o["--out"], o.On.Contains("--remove-ships"), Note, cancel);
        foreach (var p in done.Problems) Print(p.Text);
        foreach (var line in done.Checks) Print($"  {line}");
        foreach (var f in done.Files) Print(f);
        Note($"RESULT: {(done.Ok ? "OK" : "FAILED")}, {done.Summary}");
        return done.Ok ? ExitCodes.Ok : ExitCodes.Attention;
    }
}
