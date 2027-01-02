using System.Text.Json;
using SfModCheck;
using ShipExport.Core;
using ShipExport.Core.Build;
using ShipExport.Core.Cli;

namespace ShipExport.Tests;

/// <summary>From a save to a list, a ship file and pictures.</summary>
public sealed class ShipTests(MadeUpGame game) : Sandbox, IClassFixture<MadeUpGame>
{
    [Fact]
    public void One_ship_in_many_saves_is_one_entry_with_its_layouts()
    {
        Save("Save11_AA.sfs"); Save("Save12_AA.sfs"); Save("Save13_AA.sfs", move: 2); Save("Save14_AA.sfs", id: 0x813); Save("Save2_AA.sfs", version: 140);
        File.WriteAllBytes(At("saves", "cut.sfs"), File.ReadAllBytes(At("saves", "Save11_AA.sfs"))[..900]);
        var all = SaveLibrary.Open([At("saves")]);
        var mine = Assert.Single(all.Ships, s => s.Newest.Mine);
        Assert.Equal(("Star Runner", Pilot, 4, 2, true, 9), (mine.Name, mine.Character, mine.SaveCount, mine.Versions.Count, mine.CanExport, mine.Newest.Parts));
        Assert.Equal("Someone Elses", Assert.Single(all.Ships, s => !s.Newest.Mine).Name);
        Assert.Equal([(true, "Save2_AA.sfs"), (false, "cut.sfs")], all.Skipped.Select(s => (s.Old, Path.GetFileName(s.File))).OrderByDescending(s => s.Old));
    }

    /// <summary>The game has 812 and 813. The ship quest doesn't know 813, and it still has 850 and 860, which were taken away.</summary>
    [Fact]
    public void The_games_own_list_says_which_ships_are_yours()
    {
        var all = SaveLibrary.Open([Save("Save11_AA.sfs", twin: 0x813, quest: [0x812, 0x850, 0x860])]);
        Assert.Empty(all.Skipped);
        Assert.Equal([(0xFF000812, true, true), (0xFF000813, true, false), (0xFF000850, false, false)],
            all.Ships.Select(s => (s.Newest.FormId, s.Newest.Mine, s.Newest.Home)).OrderBy(s => s.FormId));
    }

    [Fact]
    public void Without_the_games_list_every_ship_shows_and_its_file_names_no_designer()
    {
        var save = Save("Save11_AA.sfs", noList: true);
        var all = SaveLibrary.Open([save]);
        Assert.Equal(["Someone Elses", "Star Runner"], all.Ships.Where(s => s.Newest.Mine).Select(s => s.Name).Order());
        Assert.Contains("so every ship in it shows as yours", Assert.Single(all.Skipped).Reason);
        Run("export", save, "--out", At("files"), "--no-names");
        Assert.Equal(["unknown", "unknown"], Directory.GetFiles(At("files")).Select(f => ShipDesign.Load(f).Designer));
    }

    static ShipInSave InSave(string save, uint id, string look, int day) => new(save, new DateTime(2026, 1, day, 0, 0, 0, DateTimeKind.Utc), "A", "1", id, "Frontier", true, false, 5, null, look, [], null);

    [Fact]
    public void Two_ships_of_one_name_in_one_save_stay_two_in_every_save()
    {
        // B has both under their old numbers, one with a new layout; in C one has a new number and in D both have
        var all = SaveLibrary.Group([InSave("A", 1, "x", 1), InSave("A", 2, "y", 1), InSave("B", 1, "x", 2), InSave("B", 2, "y2", 2), InSave("C", 1, "x", 3), InSave("C", 3, "y3", 3), InSave("D", 4, "y3", 4), InSave("D", 5, "x", 4)]);
        Assert.Equal(["y,y2,y3", "x"], all.Select(e => string.Join(",", e.Versions.Select(v => v.Newest.Look).Order())).OrderByDescending(s => s.Length));
        Assert.All(all, e => Assert.True(e.Twin && e.SaveCount == 4));
    }

    [Fact]
    public void One_ship_with_a_new_number_in_each_save_stays_one()
    {
        var one = Assert.Single(SaveLibrary.Group([InSave("A", 1, "x", 1), InSave("B", 2, "y", 2), InSave("C", 3, "z", 3)]));
        Assert.Equal((3, false), (one.SaveCount, one.Twin));
    }

    [Fact]
    public void Two_ships_of_one_name_are_listed_exported_and_found_by_any_of_their_numbers()
    {
        var save = Save("Save11_AA.sfs", twin: 0x813);
        Save("Save12_AA.sfs", id: 0x814, twin: 0x815, move: 3);
        var (_, text, _) = Run("list", save);
        Assert.Equal(2, text.Split("Star Runner").Length - 1);
        Assert.Equal(ExitCodes.Ok, Run("export", save, "--out", At("out"), "--no-names").Code);
        Assert.Equal(["Star Runner (2).ship.json", "Star Runner.ship.json"], Directory.GetFiles(At("out")).Select(Path.GetFileName).Order(StringComparer.Ordinal));
        foreach (var id in new[] { "FF000812", "FF000813", "FF000814", "FF000815" }) Assert.Equal(ExitCodes.Ok, Run("show", At("saves"), "--ship", id, "--data", game.Data).Code);
        // two ship files with one name are two ships too
        var files = Run("list", At("out"));
        Assert.Contains("2 ship(s) from 0 save(s) and 2 ship file(s)", files.Err);
        Assert.Contains("in Star Runner (2).ship.json", Run("show", At("out"), "--data", game.Data).Err);
    }

    [Fact]
    public void Exit_code_5_reads_the_same_in_the_help_the_list_and_AGENTS()
    {
        Assert.Contains($"| 5 | {ExitCodes.StartFailedText} |", File.ReadAllText(Path.Combine(Repo.Root, "AGENTS.md")));
        Assert.Contains($"5 {ExitCodes.StartFailedText}", Run("--help").Out);
        Assert.Contains(ExitCodes.StartFailedText, Run("commands", "--json").Out);
    }

    [Fact]
    public void The_log_hides_the_home_folder_with_either_slash()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        foreach (var path in new[] { home.Replace('\\', '/') + "/a", home.Replace("\\", "\\\\") + "b", home + "2/c", "end " + home + "." }) Log.Info("at " + path);
        Log.Dispose();
        var text = File.ReadAllText(At("run.log"));
        Assert.Contains("at ~/a", text);
        Assert.Contains("at end ~.", text);
        Assert.DoesNotContain(home.Replace('\\', '/') + "/", text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(home + "2/c", text);   // another account's folder isn't this one's
    }

    [Fact]
    public void List_counts_what_it_prints_and_says_what_it_skipped()
    {
        Save("Save11_AA.sfs"); Save("Save2_AA.sfs", version: 140);
        var (code, text, err) = Run("list", At("saves"));
        Assert.Equal(ExitCodes.Attention, code);
        Assert.Contains("Star Runner", Assert.Single(text.Trim().Split('\n')));
        Assert.Contains("older game version", err);
        Assert.Contains("RESULT: INCOMPLETE, 1 ship(s) from 2 save(s) and 0 ship file(s), 1 can be exported; 1 file(s) skipped; 1 ship(s) of others not listed", err);
        using var json = JsonDocument.Parse(Run("list", At("saves"), "--others", "--json").Out);
        Assert.Equal(2, json.RootElement.GetProperty("ships").GetArrayLength());
    }

    [Fact]
    public void Export_writes_a_ship_file_without_private_names_and_replaces_nothing()
    {
        var save = Save("Save12_Quill.sfs");
        var (code, text, _) = Run("export", save, "--out", At("out"), "--data", game.Data);
        Assert.Equal(ExitCodes.Ok, code);
        var file = At("out", "Star Runner.ship.json");
        Assert.Equal(file, text.Trim());
        var ship = ShipDesign.Load(file);
        Assert.Equal((9, "Star Runner"), (ship.Parts.Count, ship.Name));
        Assert.Equal([7, null, null], ship.WeaponGroups);
        Assert.NotNull(ship.Parts[0].Paint);
        NothingPrivateIn(At("out"));
        var before = File.ReadAllBytes(file);
        var again = Run("export", save, "--out", At("out"), "--no-names");
        Assert.Equal(ExitCodes.Failed, again.Code);
        Assert.Contains("already there", again.Err);
        Assert.Equal(before, File.ReadAllBytes(file));
        Assert.Single(Directory.GetFiles(At("out")));
    }

    [Fact]
    public void The_log_hides_the_character_the_save_and_the_home_folder()
    {
        Save("Save12_Quill.sfs"); File.WriteAllText(At("saves", "Save12_bad.sfs"), "no save");
        Run("list", At("saves"));
        Log.Info($"{Pilot} flew {Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)}{Path.DirectorySeparatorChar}x");
        Log.Dispose();
        var text = File.ReadAllText(At("run.log"));
        Assert.Contains("(character) flew ~", text);
        Assert.Contains("(save).sfs", text);
        Assert.DoesNotContain("Quill", text);
        Assert.DoesNotContain("Save12_", text);
    }

    [Theory]
    [InlineData("Save12_BAA2FBFE_5175696C6C_NewAtlantis - Copy.sfs")]
    [InlineData("Quill Farrow and friends (2).sfs")]
    public void The_log_hides_all_of_a_saves_name_with_spaces(string name)
    {
        Directory.CreateDirectory(At("saves"));
        File.WriteAllText(At("saves", name), "no save");
        Run("list", At("saves"));
        Log.Warning($"{name}: it can't be read");
        Log.Dispose();
        var text = File.ReadAllText(At("run.log"));
        Assert.Contains("(save).sfs: it can't be read", text);
        Assert.All(new[] { "Quill", "BAA2FBFE", "5175696C6C", "Atlantis", "friends" }, s => Assert.DoesNotContain(s, text));
    }

    /// <summary>An old console: in code page 437 an arrow becomes the byte that starts a control code.</summary>
    sealed class OldConsole : StringWriter
    {
        public override System.Text.Encoding Encoding => System.Text.CodePagesEncodingProvider.Instance.GetEncoding(437)!;
        public byte[] Bytes => Encoding.GetBytes(ToString());
    }

    [Fact]
    public void A_ships_name_sends_no_control_code_to_an_old_console()
    {
        var save = Save("Save11_AA.sfs", ship: "A\u2190[31mB \u202E");
        foreach (string[] args in new[] { new[] { "list", save }, ["list", save, "--json"], ["show", save, "--data", game.Data], ["show", save, "--data", game.Data, "--json"] })
        {
            var o = new OldConsole();
            Assert.Equal(ExitCodes.Ok, new Commands(o, TextWriter.Null, Log, Paths).Run(args));
            Assert.DoesNotContain((byte)0x1B, o.Bytes);
            Assert.Contains("\\u2190[31mB \\u202e", o.ToString());
        }
        var e = new OldConsole();   // an error names what was asked for
        Assert.Equal(ExitCodes.Failed, new Commands(TextWriter.Null, e, Log, Paths).Run(["show", save, "--ship", "A\u2190[31mC"]));
        Assert.DoesNotContain((byte)0x1B, e.Bytes);
        Assert.Contains("\\u2190[31mC", e.ToString());
        using var json = JsonDocument.Parse(Run("show", save, "--data", game.Data, "--json").Out);
        Assert.Equal("A\u2190[31mB \u202E", json.RootElement.GetProperty("name").GetString());
    }

    [Fact]
    public void A_refusal_repeats_a_path_as_it_was_typed()
    {
        Assert.Contains(@"no use for ..\Other. Run", Run("build", "MyMod", @"..\Other").Err);
        Assert.Contains("no use for ... Run", Run("build", "MyMod", "..").Err);
    }

    [Fact]
    public void A_missing_Linux_library_is_named_with_its_package()
    {
        var e = new TypeInitializationException("SkiaSharp.SKImageInfo", new DllNotFoundException("Unable to load shared library: libfontconfig.so.1: cannot open shared object file: No such file or directory"));
        Assert.Contains("sudo apt install libfontconfig1 ", ShipExport.Core.Platform.MissingLibrary.Explain(e));
        Assert.Null(ShipExport.Core.Platform.MissingLibrary.Explain(new InvalidOperationException("no library")));
    }

    [Theory]
    [InlineData("list")]
    [InlineData("show")]
    [InlineData("draw")]
    public void Every_command_that_reads_saves_can_be_stopped(string command)
    {
        var save = Save("Save11_AA.sfs");
        var e = new StringWriter();
        string[] args = command == "draw" ? [command, save, "--out", At("out"), "--data", game.Data] : [command, save];
        Assert.Equal(ExitCodes.Failed, new Commands(TextWriter.Null, e, Log, Paths).Run(args, new CancellationToken(true)));
        Assert.Contains("stopped by you", e.ToString());
    }

    [Fact]
    public void Show_names_the_class_the_needs_and_what_is_not_known()
    {
        var (code, text, _) = Run("show", Save("Save11_AA.sfs"), "--data", game.Data);
        Assert.Equal(ExitCodes.Ok, code);
        Assert.Contains("Starfield.esm", text);
        Assert.Contains(ShipFacts.NotKnown, text);
        Assert.Matches("Cargo +0, 0 of it shielded", text);
        Assert.Matches("Jump range +too heavy", text);   // the made-up parts have no mass, which the game's formula takes for too heavy
        Assert.Matches("Mobility +[0-9]+ of 100, low \\(below 60 is low for class B\\)", text);
        Assert.Matches("Landing gear +(not )?enough: rating 1, ", text);
        using var json = JsonDocument.Parse(Run("show", At("saves"), "--data", game.Data, "--json").Out);
        Assert.Equal("B", json.RootElement.GetProperty("class").GetString());
    }

    [Fact]
    public void Show_gives_the_hull_shield_and_EM_damage_of_a_weapon()
    {
        File.WriteAllText(At("a.ship.json"), MadeUpGame.Ship);
        Assert.Contains("hull damage 1, shield damage 1, EM damage 58", Run("show", At("a.ship.json"), "--data", game.Data).Out);
    }

    /// <summary>From issue 1: a mod's habs can add grav jump thrust, and another mod has tags in the names of its parts.</summary>
    [Fact]
    public void A_hab_with_thrust_is_no_grav_drive_and_variants_of_one_gun_are_one_line()
    {
        // The hab comes before the drive. One gun has its name from a ship file of an older version, and the other from the plugin.
        var text = MadeUpGame.Ship.Replace("000903:Starfield.esm", "00090A:Starfield.esm")
            .Replace("\"part\": \"000907:Starfield.esm\"", "\"part\": \"000907:Starfield.esm\", \"name\": \"<ID=00006E0D>Made-Up Gun\"").Replace("000908:Starfield.esm", "00090B:Starfield.esm");
        var ship = ShipDesign.Read(System.Text.Encoding.UTF8.GetBytes(text), "test");
        using var g = new Game(game.Data);
        var facts = new ShipFacts(ship, g);
        Assert.Equal(["Part905"], facts.Stats.Systems.Where(l => l.Label == "Grav drive").Select(l => l.Value));
        Assert.DoesNotContain(facts.Stats.Systems, l => l.Value == "Part90A" || l.End == "can't jump");
        Assert.DoesNotContain("2 grav drives", facts.Facts.Single(f => f.Label == "Jump range").Value);
        Assert.Equal(["2 x Made-Up Gun"], facts.Stats.Weapons.Select(l => l.Value));
        Assert.Equal(2, facts.Parts.Single(p => p.Name == "Made-Up Gun").Count);
    }

    [Fact]
    public void A_hab_with_power_thrust_and_shield_health_is_no_reactor_engine_or_shield()
    {
        var text = MadeUpGame.Ship.Replace("000903:Starfield.esm", "00090D:Starfield.esm").Replace("000908:Starfield.esm", "00090C:Starfield.esm")
            .Replace("000901:Starfield.esm", "00090E:Starfield.esm").Replace("000902:Starfield.esm", "00090F:Starfield.esm");
        using var g = new Game(game.Data);
        var facts = new ShipFacts(ShipDesign.Read(System.Text.Encoding.UTF8.GetBytes(text), "test"), g);
        string[] Of(string label) => [.. facts.Stats.Systems.Where(l => l.Label == label).Select(l => l.Value)];
        Assert.Equal(["Part90E"], Of("Reactor"));
        Assert.Equal(["Part90F"], Of("Engines"));
        Assert.Equal(["Part90C"], Of("Shield"));
        Assert.DoesNotContain(facts.Stats.Systems, l => l.Value == "Part90D");
        Assert.Equal("B", facts.Class);
    }

    [Fact]
    public void Show_lists_the_equipment_modules_of_a_ship()
    {
        File.WriteAllText(At("a.ship.json"), MadeUpGame.Ship);
        File.WriteAllText(At("b.ship.json"), MadeUpGame.Ship.Replace("000908:Starfield.esm", "08AA00:SFBGS00D.esm").Replace("[\"Starfield.esm\"]", "[\"Starfield.esm\", \"SFBGS00D.esm\"]"));
        Assert.DoesNotContain("Equipment modules", Run("show", At("a.ship.json"), "--data", game.Data).Out);
        Assert.Matches("Equipment modules +MadeUpModule", Run("show", At("b.ship.json"), "--data", game.Data).Out);
    }

    [Fact]
    public void Draw_makes_seven_views_and_a_sheet_on_black_and_on_white_and_no_private_names()
    {
        var (code, text, err) = Run("draw", Save("Save12_AA.sfs"), "--out", At("out"), "--size", "160", "--data", game.Data);
        Assert.True(code == ExitCodes.Ok, err);
        Assert.Equal(16, text.Trim().Split('\n').Length);
        Assert.Equal(8, Directory.GetFiles(At("out"), "*-white.png").Length);
        Assert.Contains("16 picture(s)", err);
        Assert.All(Directory.GetFiles(At("out")), f => Assert.Equal([0x89, 0x50, 0x4E, 0x47], File.ReadAllBytes(f)[..4]));
        NothingPrivateIn(At("out"));
        Assert.Contains("isn't the game's Data folder", Run("draw", At("saves"), "--out", At("out2"), "--data", Dir).Err);
        Assert.Contains("not 99999", Run("draw", At("saves"), "--out", At("out2"), "--size", "99999", "--data", game.Data).Err);
    }

    [Theory]
    [InlineData("", "")]
    [InlineData("{", "")]
    [InlineData("null", "")]
    [InlineData("[]", "")]
    [InlineData("\"000901:Starfield.esm\"", "\"000901:..\\\\Starfield.esm\"")]
    [InlineData("[0, 10, 0]", "[0, 1e99, 0]")]
    [InlineData("\"shipFile\": 1", "\"shipFile\": 99")]
    [InlineData("\"id\": 1,", "\"id\": 0,")]
    public void A_damaged_ship_file_is_refused_by_name(string from, string to)
    {
        var path = At("bad.ship.json");
        File.WriteAllText(path, to == "" ? from : MadeUpGame.Ship.Contains(from) ? MadeUpGame.Ship.Replace(from, to) : throw new ArgumentException(from));
        var (code, _, err) = Run("export", path, "--out", At("out"), "--no-names");
        Assert.Equal(ExitCodes.Failed, code);
        Assert.Contains("bad.ship.json", err);
        Assert.False(Directory.Exists(At("out")) && Directory.EnumerateFileSystemEntries(At("out")).Any());
    }

    [Fact]
    public void Every_cut_of_a_save_ends_with_a_reason()
    {
        var whole = File.ReadAllBytes(Save("Save11_AA.sfs"));
        for (int n = 0; n < whole.Length; n += 37)
        {
            File.WriteAllBytes(At("cut.sfs"), whole[..n]);
            var all = SaveLibrary.Open([At("cut.sfs")]);
            Assert.True(all.Skipped.Count == 1 || all.Ships.Count > 0, $"{n} bytes: no ship and no reason");
        }
    }

    [Fact]
    public void Text_from_a_save_cannot_steer_the_terminal()
    {
        var text = Run("list", Save("Save11_AA.sfs", ship: "Star\u001b[31m\rRunner")).Out;
        Assert.DoesNotContain('\u001b', text);
        Assert.DoesNotContain('\r', text.ReplaceLineEndings("\n"));
    }

    [Fact]
    public void Wrong_use_is_refused_with_the_way_out()
    {
        Assert.Contains("needs --out", Run("export", At("x.sfs")).Err);
        Assert.Contains("--help", Run("list", "--no-such-option").Err);
        Assert.Contains("--help", Run("--no-such-option").Err);
        Assert.Contains("needs a source", Run("list").Err);
        Save("Save11_AA.sfs"); Save("Save12_AA.sfs", ship: "Second");
        var two = Run("show", At("saves"), "--data", game.Data);
        Assert.Equal(ExitCodes.Failed, two.Code);
        Assert.Contains("2 ships match", two.Err);
        Assert.Contains("No ship matches", Run("show", At("saves"), "--ship", "Nobody", "--data", game.Data).Err);
        Assert.Equal(ExitCodes.Ok, Run("show", At("saves"), "--ship", "second", "--data", game.Data).Code);
    }
}
