using System.IO.Compression;
using Mutagen.Bethesda;
using Mutagen.Bethesda.Starfield;
using ShipExport.Core;
using ShipExport.Core.Build;
using ShipExport.Core.Cli;

namespace ShipExport.Tests;

/// <summary>Building a mod, and building it again as an update.</summary>
public sealed class ModTests(MadeUpGame game) : Sandbox, IClassFixture<MadeUpGame>
{
    static ShipDesign Ship(string name) => ShipDesign.Read(System.Text.Encoding.UTF8.GetBytes(MadeUpGame.Ship), "test").With("name", name);

    ModProject Project(string prefix = "QF", ModTarget target = ModTarget.Personal, params string[] ships)
    {
        var p = new ModProject { Name = "Farrow Ships", Author = "Tester", Plugin = "FarrowShips.esm", Prefix = prefix, For = target };
        p.Create(At("mod"), [.. (ships.Length > 0 ? ships : ["Star Runner"]).Select(s => (Ship(s), "", false))]);
        return p;
    }

    PackageResult Build(ModProject p, string? folder = null, bool removeShips = false)
    {
        using var g = new Game(game.Data);
        return ModPackage.Build(p, g, folder, removeShips);
    }

    Dictionary<string, uint> Numbers(string plugin)
    {
        var copy = Path.Combine(Directory.CreateDirectory(At("unmarked")).FullName, Path.GetFileName(plugin));
        File.WriteAllBytes(copy, Unmarked(File.ReadAllBytes(plugin)).Plain);
        using var data = new BuildKit.GameData(game.Data, [Path.GetDirectoryName(copy)!]);
        var mod = data.Open(Path.GetFileName(plugin));
        author = mod.ModHeader.Author;
        return mod.EnumerateMajorRecords().Where(r => r.EditorID != null && r.FormKey.ModKey == mod.ModKey).ToDictionary(r => r.EditorID!, r => r.FormKey.ID);
    }
    string? author;

    /// <summary>The plugin without the mark on its ships, which Mutagen 0.55.0 can't read, and how many ships had it.</summary>
    static (byte[] Plain, int Ships) Unmarked(byte[] file)
    {
        byte[] mark = [.. "BFCB"u8, 18, 0, .. "BGSCustomShipForm\0"u8, .. "BFCE"u8, 0, 0];
        var (made, ships) = (new List<byte>(), 0);
        int Size(int at) => BitConverter.ToInt32(file, at + 4);
        bool Is(int at, string name) => System.Text.Encoding.ASCII.GetString(file, at, 4) == name;
        for (int at = 0; at < file.Length;)
        {
            int end = at + Size(at) + (Is(at, "GRUP") ? 0 : 24);
            if (!Is(at, "GRUP") || !Is(at + 8, "GBFM")) made.AddRange(file[at..end]);
            else
            {
                int start = made.Count;
                made.AddRange(file[at..(at + 24)]);
                for (int rec = at + 24, next; rec < end; rec = next)
                {
                    next = rec + 24 + Size(rec);
                    var body = file.AsSpan(rec + 24, next - rec - 24);
                    int where = body.IndexOf(mark);
                    Assert.True(where > 0 && body[(where + 1)..].IndexOf(mark) < 0, "a ship needs one mark");
                    made.AddRange([.. file[rec..(rec + 4)], .. BitConverter.GetBytes(body.Length - mark.Length), .. file[(rec + 8)..(rec + 24)], .. body[..where], .. body[(where + mark.Length)..]]);
                    ships++;
                }
                var size = BitConverter.GetBytes(made.Count - start);
                for (int i = 0; i < 4; i++) made[start + 4 + i] = size[i];
            }
            at = end;
        }
        return ([.. made], ships);
    }

    [Theory]
    [InlineData("QF")]
    [InlineData("BejQF")]
    public void Every_ship_has_the_mark(string prefix)
    {
        using var g = new Game(game.Data);
        var (plugin, _, _) = Builder.Build(Project(prefix, ships: ["Star Runner", "Old Barge"]), g, At("out"));
        Assert.Equal(2, Unmarked(File.ReadAllBytes(plugin!)).Ships);
    }

    [Fact]
    public void A_build_has_the_prefix_the_zip_and_the_readme()
    {
        var done = Build(Project());
        Assert.True(done.Ok, done.Summary + string.Join("\n", done.Checks));
        var names = Numbers(done.Plugin!).Keys;
        Assert.NotEmpty(names);
        Assert.All(names, n => Assert.StartsWith("QF_", n));
        using var zip = ZipFile.OpenRead(done.Zip!);
        Assert.Equal(["FarrowShips.esm", "README-FarrowShips.txt"], zip.Entries.Select(e => e.Name));
        var readme = File.ReadAllText(done.Files.Single(f => f.EndsWith(".txt")));
        Assert.Contains("- Star Runner", readme);
        Assert.Contains("Ship Vendor Framework", readme);
        Assert.Contains("BEFORE YOU REMOVE THIS MOD", readme);
        Assert.Equal("Tester", author);
        using var inZip = new MemoryStream();
        using (var s = zip.GetEntry("FarrowShips.esm")!.Open()) s.CopyTo(inZip);
        Assert.Equal(File.ReadAllBytes(done.Plugin!), inZip.ToArray());
        Assert.Equal(1, Unmarked(inZip.ToArray()).Ships);
    }

    [Fact]
    public void An_update_keeps_the_numbers_and_the_same_project_gives_the_same_bytes()
    {
        var p = Project();
        var first = Build(p);
        var numbers = Numbers(first.Plugin!);
        Assert.Equal(File.ReadAllBytes(first.Plugin!), File.ReadAllBytes(Build(p, At("again")).Plugin!));
        p = ModProject.Load(At("mod"));
        p.Add([(Ship("Another One"), "", false)]);
        p.Version = "1.1.0";
        var second = Numbers(Build(p).Plugin!);
        Assert.All(numbers, n => Assert.Equal(n.Value, second[n.Key]));
        Assert.True(second.Count > numbers.Count);
    }

    [Fact]
    public void An_update_drops_a_ship_only_when_told_and_nobody_gets_its_numbers()
    {
        var p = Project(ships: ["Star Runner", "Old Barge"]);
        var first = Numbers(Build(p).Plugin!);
        p.Ships.RemoveAll(s => s.File.StartsWith("Old Barge"));
        p.Save();
        Assert.Contains("Barge", Assert.Throws<UserError>(() => Build(p)).Message);
        p.Add([(Ship("Newcomer"), "", false)]);
        Assert.Throws<UserError>(() => Build(p));
        var done = Build(p, removeShips: true);
        Assert.True(done.Ok, done.Summary);
        var second = Numbers(done.Plugin!);
        Assert.All(second.Where(n => n.Key.Contains("StarRunner")), n => Assert.Equal(first[n.Key], n.Value));
        Assert.DoesNotContain(second.Keys, k => k.Contains("Barge"));
        Assert.Empty(second.Where(n => n.Key.Contains("Newcomer")).Select(n => n.Value).Intersect(first.Values));
        Assert.Empty(p.RemovedShips());
        Assert.True(Build(p).Ok);
    }

    [Fact]
    public void A_build_that_stops_leaves_the_record_numbers_alone()
    {
        var p = Project();
        var numbers = At("mod", "ships", "FarrowShips.ids.lock.json");
        PackageResult Stopped()
        {
            using var g = new Game(game.Data);
            using var stop = new CancellationTokenSource();
            return ModPackage.Build(p, g, null, false, s => { if (s == "Checking the mod") stop.Cancel(); }, stop.Token);
        }
        Assert.Throws<OperationCanceledException>(Stopped);
        Assert.False(File.Exists(numbers));
        Build(p);
        var before = File.ReadAllBytes(numbers);
        p.Add([(Ship("Newcomer"), "", false)]);
        Assert.Throws<OperationCanceledException>(Stopped);
        Assert.Equal(before, File.ReadAllBytes(numbers));
    }

    [Fact]
    public void A_mod_that_was_built_is_not_built_without_its_record_numbers()
    {
        var p = Project();
        Build(p);
        File.Delete(At("mod", "ships", "FarrowShips.ids.lock.json"));
        Assert.Contains("is missing", Assert.Throws<UserError>(() => Build(p)).Message);
        Directory.Delete(At("mod", "builds"), true);
        Assert.True(Build(p).Ok);
    }

    [Fact]
    public void Objects_inside_a_ship_are_no_warning()
    {
        var p = new ModProject { Name = "Farrow Ships", Author = "Tester", Plugin = "FarrowShips.esm", Prefix = "QF" };
        var text = MadeUpGame.Ship.Replace("\"decorations\": []", "\"decorations\": [{ \"item\": \"000909:Starfield.esm\", \"position\": [0, 0, 0], \"rotation\": [0, 0, 0], \"scale\": 1, \"placed\": true }]");
        p.Create(At("mod"), [(ShipDesign.Read(System.Text.Encoding.UTF8.GetBytes(text), "test"), "", false)]);
        Assert.Equal(1, p.ShipFiles().Select(ShipDesign.Load).Single().Decorations);
        Assert.Empty(Build(p).Problems);
    }

    [Theory]
    [InlineData("My Ships.esm", "spaces")]
    [InlineData("MyStarfield.esm", "official")]
    [InlineData("MyShatteredSpace.esm", "official")]
    [InlineData("BlueprintShips-Mine.esm", "official")]
    [InlineData("..\\Mine.esm", "letters")]
    [InlineData("Mine.esp", ".esm")]
    [InlineData("2ndFleet.esm", "starts with a letter")]
    [InlineData("A123456789012345678901234567890123456789012345678901234567890.esm", "61 letters")]
    public void A_plugin_name_that_the_game_drops_is_refused(string plugin, string why)
    {
        var p = new ModProject { Name = "x", Author = "x", Plugin = plugin, Prefix = "QF" };
        Assert.Contains(why, Assert.Single(p.FieldProblems()));
    }

    [Theory]
    [InlineData(ModTarget.Personal, false, true)]
    [InlineData(ModTarget.Nexus, false, false)]
    [InlineData(ModTarget.Nexus, true, true)]
    [InlineData(ModTarget.Creations, false, false)]
    [InlineData(ModTarget.Creations, true, true)]
    public void A_ship_of_someone_else_is_published_only_with_permission(ModTarget target, bool permission, bool allowed)
    {
        var p = new ModProject { Name = "Farrow Ships", Author = "Tester", Plugin = "FarrowShips.esm", Prefix = "QF", For = target };
        p.Create(At("mod"), [(Ship("Star Runner"), "Another Person", permission)]);
        if (!allowed) { Assert.Contains("permission", Assert.Throws<UserError>(() => Build(p)).Message); return; }
        var done = Build(p);
        Assert.True(done.Ok, done.Summary + string.Join("\n", done.Checks));
        Assert.Contains("designed by Another Person", File.ReadAllText(done.Files.Single(f => Path.GetFileName(f).StartsWith("README"))));
        Assert.Equal(target == ModTarget.Creations, done.Files.Any(f => Path.GetFileName(f).StartsWith("CREATIONS")));
    }

    [Fact]
    public void A_ship_with_a_mods_part_names_that_mod()
    {
        var p = new ModProject { Name = "Farrow Ships", Author = "Tester", Plugin = "FarrowShips.esm", Prefix = "QF" };
        var text = MadeUpGame.Ship.Replace("000908:Starfield.esm", "000800:MoreParts.esm").Replace("[\"Starfield.esm\"]", "[\"Starfield.esm\", \"MoreParts.esm\"]");
        p.Create(At("mod"), [(ShipDesign.Read(System.Text.Encoding.UTF8.GetBytes(text), "test"), "", false)]);
        var done = Build(p);
        Assert.Contains("MoreParts.esm", done.Needs);
        Assert.Contains(done.Checks, c => c.Contains("MoreParts.esm") && c.Contains("players need these too"));
    }

    [Fact]
    public void A_ship_with_a_missing_part_writes_nothing()
    {
        var p = Project();
        var file = At("mod", "ships", p.Ships[0].File);
        File.WriteAllText(file, File.ReadAllText(file).Replace("000908:Starfield.esm", "000123:Starfield.esm"));
        var done = Build(p);
        Assert.False(done.Ok);
        Assert.Empty(done.Files);
        Assert.Contains(done.Problems, x => !x.IsWarning && x.Message.Contains("000123"));
        Assert.Empty(Directory.GetFiles(At("mod", "builds", "1.0.0")));
    }

    [Fact]
    public void The_build_command_works_from_a_hand_made_project_and_leaks_nothing()
    {
        Run("export", Save("Save12_AA.sfs"), "--out", At("mine", "ships"), "--no-names");
        // the text that AGENTS.md shows
        var text = File.ReadAllText(Path.Combine(Repo.Root, "AGENTS.md"));
        int at = text.IndexOf("```json", StringComparison.Ordinal) + 7;
        File.WriteAllText(At("mine", "MyShips.shipmod.json"), text[at..text.IndexOf("```", at, StringComparison.Ordinal)]);
        var (code, _, err) = Run("build", At("mine"), "--data", game.Data);
        Assert.True(code == ExitCodes.Ok, err);
        Assert.Contains("RESULT: OK", err);
        NothingPrivateIn(At("mine"));
        Log.Dispose();
        Assert.DoesNotContain("Quill", File.ReadAllText(At("run.log")));
    }

    [Theory]
    [InlineData("2nd Fleet", "Mod2ndFleet.esm")]
    [InlineData("Farrow Ships", "FarrowShips.esm")]
    [InlineData("My Starfield", "MyStarfieldShips.esm")]
    [InlineData("Starfield", "StarfieldShips.esm")]
    [InlineData("A name of sixty letters that goes on and on and on and on 60", null)]
    [InlineData("123456789012345678901234567890123456789012345678901234567890", null)]
    public void A_suggested_plugin_name_is_one_that_the_program_takes(string name, string? plugin)
    {
        var made = ModProject.SuggestedPlugin(name);
        Assert.Empty(new ModProject { Name = name, Author = "x", Plugin = made, Prefix = "QF" }.FieldProblems());
        if (plugin != null) Assert.Equal(plugin, made);
    }

    [Theory]
    [InlineData("99")]
    [InlineData("1")]
    [InlineData("\"99\"")]
    [InlineData("\"Everyone\"")]
    [InlineData("\"Nexus, Creations\"")]
    [InlineData("null")]
    public void A_project_is_for_one_of_three_words(string word)
    {
        Project();
        var file = At("mod", "FarrowShips.shipmod.json");
        File.WriteAllText(file, File.ReadAllText(file).Replace("\"Personal\"", word));
        Assert.Contains("one of these three words", Assert.Throws<UserError>(() => ModProject.Load(file)).Message);
    }

    [Fact]
    public void A_ship_that_is_gone_goes_by_its_own_name()
    {
        var p = Project(ships: ["Star Runner", "White Wolf"]);
        Build(p);
        p.Ships.RemoveAll(s => s.File.StartsWith("White Wolf"));
        Assert.Equal(["White Wolf"], p.RemovedShips());
        File.Delete(At("mod", "ships", "White Wolf.ship.json"));
        Assert.Equal(["WhiteWolf"], p.RemovedShips());
    }

    [Fact]
    public void A_failed_write_leaves_the_record_numbers_whole()
    {
        var p = Project();
        Build(p);
        var numbers = At("mod", "ships", "FarrowShips.ids.lock.json");
        var before = File.ReadAllBytes(numbers);
        p.Add([(Ship("Newcomer"), "", false)]);
        p.Version = "1.1.0";
        bool blocked = false;
        // a folder with the zip's name, made after the plugin is built, so that only the write of the zip fails
        void Block(string step) { if (step == "Checking the mod") { Directory.CreateDirectory(At("mod", "builds", "1.1.0", "FarrowShips-1.1.0.zip")); blocked = true; } }
        using (var g = new Game(game.Data)) Assert.ThrowsAny<Exception>(() => ModPackage.Build(p, g, null, false, Block));
        Assert.True(blocked);
        Assert.Equal(before, File.ReadAllBytes(numbers));
        Assert.Empty(Directory.GetFiles(At("mod"), "*.part*", SearchOption.AllDirectories));
    }

    /// <summary>A project of somebody else's can bring links under the names that a build writes to.</summary>
    [Fact]
    public void A_build_writes_over_no_file_beside_its_own()
    {
        var p = Project();
        Directory.CreateDirectory(At("mod", "builds", "1.0.0"));
        File.WriteAllText(At("mine.txt"), "mine");
        string[] names = ["FarrowShips.esm", "FarrowShips-1.0.0.zip", "README-FarrowShips.txt"];
        foreach (var name in names)
            foreach (var there in (string[])[name + ".part", Path.ChangeExtension(name, ".part" + Path.GetExtension(name))])
                if (OperatingSystem.IsWindows()) File.WriteAllText(At("mod", "builds", "1.0.0", there), "mine");   // a link needs more rights there
                else File.CreateSymbolicLink(At("mod", "builds", "1.0.0", there), At("mine.txt"));
        if (!OperatingSystem.IsWindows()) File.CreateSymbolicLink(At("mod", "ships", "FarrowShips.ids.lock.json.tmp"), At("mine.txt"));
        Assert.True(Build(p).Ok);
        Assert.Equal("mine", File.ReadAllText(At("mine.txt")));
        foreach (var there in Directory.GetFiles(At("mod", "builds", "1.0.0"), "*.part*")) Assert.Equal("mine", File.ReadAllText(there));
        Assert.Equal(6, Directory.GetFiles(At("mod", "builds", "1.0.0"), "*.part*").Length);
        Assert.All(names, n => Assert.True(new FileInfo(At("mod", "builds", "1.0.0", n)).Length > 100));
    }

    [Fact]
    public void A_project_with_a_missing_ship_file_can_take_that_ship_out()
    {
        Project(ships: ["Star Runner", "Old Barge"]);
        File.Delete(At("mod", "ships", "Old Barge.ship.json"));
        var p = ModProject.Load(At("mod"));
        Assert.Null(p.NameIn(p.Ships[1], out var why));
        Assert.Contains("Old Barge.ship.json isn't in", why);
        p.Add([(Ship("Newcomer"), "", false)]);
        Assert.Contains("Old Barge", Assert.Throws<UserError>(() => Build(p)).Message);
        p.Ships.RemoveAll(s => s.File.StartsWith("Old Barge"));
        Assert.True(Build(p).Ok);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("{ \"shipMod\": 2 }")]
    [InlineData("{ \"ships\": null }")]
    [InlineData("{ \"ships\": [null] }")]
    [InlineData("{ \"ships\": [{ \"file\": \"..\\\\x.ship.json\" }] }")]
    [InlineData("no json")]
    public void A_damaged_project_is_refused(string text)
    {
        Directory.CreateDirectory(At("mod"));
        File.WriteAllText(At("mod", "x.shipmod.json"), text);
        Assert.Equal(ExitCodes.Failed, Run("build", At("mod"), "--data", game.Data).Code);
        Assert.False(Directory.Exists(At("mod", "builds")));
    }

    [Theory]
    [InlineData(@"..\other\Star Runner.ship.json")]
    [InlineData("../other/Star Runner.ship.json")]
    [InlineData(@"C:\other\Star Runner.ship.json")]
    [InlineData(@"\\127.0.0.1\none\Star Runner.ship.json")]
    public void A_project_with_a_path_for_a_ship_file_is_not_opened(string file)
    {
        var p = Project();
        p.Ships[0].File = file;
        p.Save();
        Assert.Contains("only files in its own", Assert.Throws<UserError>(() => ModProject.Load(At("mod"))).Message);
    }

    [Fact]
    public void A_ship_that_was_taken_out_can_come_back()
    {
        var p = Project(ships: ["Star Runner", "Old Barge"]);
        var first = Build(p);
        p.Ships.RemoveAll(s => s.File.StartsWith("Old Barge"));
        p.Save();
        p.Add([(Ship("Old Barge"), "", false)]);
        Assert.Equal(["Star Runner.ship.json", "Old Barge (2).ship.json"], p.Ships.Select(s => s.File));
        var second = Build(p);
        Assert.True(second.Ok, second.Summary);
        Assert.Equal(Numbers(first.Plugin!), Numbers(second.Plugin!));
    }

    [Fact]
    public void A_refused_first_save_does_not_settle_the_folder()
    {
        var p = new ModProject { Name = "x", Author = "x", Plugin = "x.esm", Prefix = "QF" };
        Assert.Throws<UserError>(() => p.Create(At("one"), [(Ship("Twin"), "", false), (Ship("Twin"), "", false)]));
        Assert.Equal("", p.Folder);
        p.Create(At("two"), [(Ship("Twin"), "", false)]);
        Assert.Equal(At("two"), p.Folder);
    }

    [Fact]
    public void A_Creations_mod_with_a_mods_part_passes_and_says_to_look_that_mod_up()
    {
        var p = new ModProject { Name = "Farrow Ships", Author = "Tester", Plugin = "FarrowShips.esm", Prefix = "QF", For = ModTarget.Creations };
        var text = MadeUpGame.Ship.Replace("000908:Starfield.esm", "000800:MoreParts.esm").Replace("[\"Starfield.esm\"]", "[\"Starfield.esm\", \"MoreParts.esm\"]");
        p.Create(At("mod"), [(ShipDesign.Read(System.Text.Encoding.UTF8.GetBytes(text), "test"), "", false)]);
        var done = Build(p);
        Assert.True(done.Ok, done.Summary + string.Join("\n", done.Checks));
        Assert.Contains(done.Checks, c => c.Contains("MoreParts.esm") && c.Contains("must be on Creations"));
        Assert.DoesNotContain(done.Checks, c => c.Contains("--creations-master"));
    }

    [Theory]
    [InlineData("Łukasz", "Farrow Ships", "author's name: Ł")]
    [InlineData("Tester", "Корабли", "mod's name: К о")]
    [InlineData("José Müller", "Farrow’s Ships", null)]
    public void A_name_that_a_plugin_cannot_hold_is_refused(string author, string name, string? why)
    {
        var found = new ModProject { Name = name, Author = author, Plugin = "x.esm", Prefix = "QF" }.FieldProblems();
        if (why == null) Assert.Empty(found); else Assert.Contains(why, Assert.Single(found));
    }

    [Fact]
    public void A_ship_of_nobody_known_is_published_only_with_its_designers_name()
    {
        Run("export", Save("Save12_AA.sfs"), "--ship", "Someone Elses", "--out", At("files"), "--no-names");
        Assert.Equal("unknown", ShipDesign.Load(At("files", "Someone Elses.ship.json")).Designer);
        Run("export", Save("Save12_AA.sfs"), "--ship", "Star Runner", "--out", At("files"), "--no-names");
        Assert.Null(ShipDesign.Load(At("files", "Star Runner.ship.json")).Designer);

        var p = new ModProject { Name = "x", Author = "Tester", Plugin = "x.esm", Prefix = "QF", For = ModTarget.Nexus };
        p.Create(At("mod"), [(Ship("Star Runner"), "unknown", true)]);
        Assert.Contains("somebody else", Assert.Single(p.Problems()));
        p.For = ModTarget.Personal;
        var built = Build(p).Files;
        p.For = ModTarget.Nexus;
        p.Ships[0].Designer = "";   // as a project made by hand has it
        p.Save();
        Assert.Contains("somebody else", Assert.Throws<UserError>(() => Build(p)).Message);
        Assert.All(built, f => Assert.True(File.Exists(f), f));   // a refusal leaves the last build
        (p.Ships[0].Designer, p.Ships[0].Permission) = ("Tester", true);   // the user says that it is their own
        Assert.True(Build(p).Ok);
        p.Add([(ShipDesign.Load(At("files", "Someone Elses.ship.json")), "", false)]);
        Assert.Contains("Someone Elses.ship.json: the save didn't show this ship as the player's", Assert.Single(p.Problems()));
        p.For = ModTarget.Personal;
        Assert.Empty(p.Problems());
    }

    [Fact]
    public void A_mod_that_was_built_elsewhere_is_not_built_there_without_its_record_numbers()
    {
        var p = Project();
        Build(p, At("out"));
        File.Delete(At("mod", "ships", "FarrowShips.ids.lock.json"));
        var why = Assert.Throws<UserError>(() => Build(p, At("out"))).Message;
        Assert.Contains("is missing", why);
        Assert.Contains($"delete {At("out", "FarrowShips.esm")} to start new", why);
        Assert.True(File.Exists(At("out", "FarrowShips.esm")));
    }

    [Fact]
    public void A_mistake_in_a_ship_file_is_named_and_not_taken_for_a_removed_ship()
    {
        var p = Project(ships: ["Star Runner", "Old Barge"]);
        Build(p);
        var file = At("mod", "ships", "Old Barge.ship.json");
        File.WriteAllText(file, File.ReadAllText(file).Replace("\"parts\"", "\"partz\""));
        var done = Build(p);
        Assert.False(done.Ok);
        Assert.Empty(done.Files);
        Assert.Contains(done.Problems, x => x.Message.Contains("partz"));
    }

    [Fact]
    public void A_project_that_was_moved_into_the_games_Data_folder_is_not_added_to()
    {
        var p = Project();
        Directory.CreateDirectory(At("Data"));
        File.WriteAllBytes(At("Data", "Starfield.esm"), []);
        Directory.Move(At("mod"), At("Data", "mod"));
        p = ModProject.Load(At("Data", "mod"));
        Assert.Throws<UserError>(() => p.Add([(Ship("Newcomer"), "", false)]));
        Assert.Single(Directory.GetFiles(At("Data", "mod", "ships"), "*.ship.json"));
        Assert.Throws<UserError>(() => Build(p, At("out")));
        Assert.Single(Directory.GetFiles(At("Data", "mod", "ships")));
    }
}
