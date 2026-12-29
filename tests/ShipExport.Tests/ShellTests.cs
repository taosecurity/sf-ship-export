extern alias launcher;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using ShipExport.Core;
using ShipExport.Core.Cli;
using ShipExport.Core.Platform;
using ShipExport.Core.Settings;
using LauncherProgram = launcher::ShipExport.Launcher.Program;

namespace ShipExport.Tests;

/// <summary>The terminal helper, the documents, the copies in vendor and the settings.</summary>
public sealed class ShellTests(MadeUpGame game) : Sandbox, IClassFixture<MadeUpGame>
{
    [Theory]
    [InlineData("sf-ship-export.com", "")]
    [InlineData(@"""D:\My Tools\sf-ship-export.com""  --help", " --help")]
    [InlineData("sf-ship-export\tpaths", " paths")]
    public void The_helper_passes_the_arguments_on_as_typed(string commandLine, string expected) => Assert.Equal(expected, LauncherProgram.ArgumentsPart(commandLine));

    [Theory]
    [InlineData(false)]
    [InlineData(false, "C:\\Saves")]
    [InlineData(true, "list", "C:\\Saves")]
    [InlineData(true, "--version")]
    [InlineData(true, "--no-such-option")]
    public void The_helper_waits_only_when_the_program_prints(bool wait, params string[] args) => Assert.Equal(wait, LauncherProgram.ShouldWait(args));

    [Fact]
    public void The_helper_finds_the_program_beside_it_and_never_starts_itself()
    {
        string exe = At("sf-ship-export.exe"), helper = At("sf-ship-export.com");
        Assert.Equal(exe, LauncherProgram.FindTarget(helper, f => f == exe, f => f));
        Assert.Null(LauncherProgram.FindTarget(helper, f => f == exe, f => f == exe ? helper : f));
    }

    [Theory]
    [InlineData("sf-save-reader")]
    [InlineData("sf-mod-check")]
    public void The_copies_in_vendor_are_as_they_were_taken(string name)
    {
        var folder = Path.Combine(Repo.Root, "vendor", name);
        using var list = JsonDocument.Parse(File.ReadAllText(folder + ".files.json"));
        var listed = list.RootElement.GetProperty("files").EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetString());
        var there = Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(folder, f).Replace('\\', '/'))
            .Where(f => !Regex.IsMatch(f, "(^|/)(bin|obj)/")).ToList();
        Assert.Equal(listed.Keys.Order(StringComparer.Ordinal), there.Order(StringComparer.Ordinal));
        Assert.All(there, f => Assert.Equal((f, listed[f]), (f, Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(Path.Combine(folder, f)))))));
    }

    [Fact]
    public void The_command_list_and_the_words_that_print_agree()
    {
        using var json = JsonDocument.Parse(Run("commands", "--json").Out);
        Assert.Equal("sf-ship-export", json.RootElement.GetProperty("tool").GetString());
        var names = json.RootElement.GetProperty("commands").EnumerateArray().Select(c => c.GetProperty("name").GetString()!).ToList();
        Assert.Equal(names, CommandWords.All.Take(names.Count));
        var help = Run("--help").Out;
        Assert.All(names, n => Assert.Contains($"sf-ship-export {n} ", help));
    }

    /// <summary>Runs each command that the documents show, in a folder with the files they name.</summary>
    [Theory]
    [InlineData("README.md")]
    [InlineData("AGENTS.md")]
    public void Every_documented_command_runs(string document)
    {
        var text = File.ReadAllText(Path.Combine(Repo.Root, document)).ReplaceLineEndings("\n");
        var lines = Regex.Matches(text, @"^(?:> |\.\\)?sf-ship-export ([a-z-]+ ?.*)$", RegexOptions.Multiline).Select(m => m.Groups[1].Value.Trim().Replace("$saves", "Saves")).Distinct().ToList();
        Assert.NotEmpty(lines);
        var save = Save("Save11_AA.sfs");
        var was = Environment.CurrentDirectory;
        try
        {
            foreach (var line in lines.Where(l => DrawingTests.CanWriteMovies || !l.StartsWith("movie ", StringComparison.Ordinal)))
            {
                var work = Directory.CreateDirectory(At("doc", Guid.NewGuid().ToString("N"))).FullName;
                Directory.CreateDirectory(Path.Combine(work, "Saves"));
                File.Copy(save, Path.Combine(work, "MySave.sfs"));
                File.Copy(save, Path.Combine(work, "Saves", "MySave.sfs"));
                Assert.Equal(0, Run("export", save, "--out", Path.Combine(work, "MyMod", "ships"), "--no-names").Code);
                File.Copy(Path.Combine(work, "MyMod", "ships", "Star Runner.ship.json"), Path.Combine(work, "Star Runner.ship.json"));
                File.WriteAllText(Path.Combine(work, "MyMod", "MyShips.shipmod.json"),
                    """{ "shipMod": 1, "name": "My Ships", "author": "Me", "plugin": "MyShips.esm", "prefix": "MYS", "ships": [{ "file": "Star Runner.ship.json" }] }""");
                Environment.CurrentDirectory = work;
                var args = Regex.Matches(line, "\"([^\"]*)\"|(\\S+)").Select(m => m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value).ToList();
                if (args[0] is "show" or "draw" or "movie" or "build" || (args[0] == "export" && !args.Contains("--no-names")))
                    if (!args.Contains("--data")) args.AddRange(["--data", game.Data]); else args[args.IndexOf("--data") + 1] = game.Data;
                var (code, _, err) = Run([.. args]);
                Assert.True(code == 0, $"{line}: exit {code}: {err}");
            }
        }
        finally { Environment.CurrentDirectory = was; }
    }

    /// <summary>Only the time isn't compared: it is shown in the computer's own time zone.</summary>
    [Fact]
    public void The_readme_example_is_what_the_program_prints()
    {
        static string Same(string t) => Regex.Replace(t.ReplaceLineEndings("\n"), @"\d{4}-\d\d-\d\d \d\d:\d\d", "TIME").Trim();
        var text = File.ReadAllText(Path.Combine(Repo.Root, "README.md")).ReplaceLineEndings("\n");
        var block = Regex.Match(text, @"> sf-ship-export list Saves\n(.*?)\n```", RegexOptions.Singleline).Groups[1].Value;
        Save("Save11_AA.sfs"); Save("Save12_AA.sfs", move: 2); Save("Save13_AA.sfs", ship: "Second Wind");
        var (_, said, err) = Run("list", At("saves"));
        Assert.Equal(Same(said + err), Same(block));
    }

    [Theory]
    [InlineData("README.md")]
    [InlineData("AGENTS.md")]
    public void The_documents_name_this_version(string document) =>
        Assert.All(Regex.Matches(File.ReadAllText(Path.Combine(Repo.Root, document)), @"\b0\.\d+\.\d+(-beta\.\d+)?\b").Select(m => m.Value).DefaultIfEmpty(""),
            v => Assert.Equal(ProductInfo.Version, v));

    [Fact]
    public void Settings_survive_a_restart_and_a_damaged_file()
    {
        var store = new SettingsStore(Paths, Log);
        var s = store.Load();
        (s.DarkMode, s.Prefix, s.RowSpacing) = (false, "QF", 5);
        Assert.True(store.Save(s));
        var back = store.Load();
        Assert.Equal((false, "QF", 5.0), (back.DarkMode, back.Prefix, back.RowSpacing));
        File.WriteAllText(store.FilePath, "{ damaged");
        Assert.True(store.Load().DarkMode);   // the default
    }

    [Fact]
    public void Settings_logs_and_pictures_are_in_folders_named_for_the_command()
    {
        Assert.Equal(@"C:\A\sf-ship-export\settings.json", AppPaths.ForWindows(_ => @"C:\A").SettingsFile);
        Assert.Equal("/h/.config/sf-ship-export/logs", AppPaths.ForLinux(n => n == "HOME" ? "/h" : null).LogDir);
        Assert.Equal("/h/.cache/sf-ship-export", AppPaths.ForLinux(n => n == "HOME" ? "/h" : null).CacheDir);
    }

    [Fact]
    public void An_output_folder_never_takes_the_place_of_a_file()
    {
        File.WriteAllText(At("taken"), "mine");
        var (code, _, err) = Run("export", Save("Save11_AA.sfs"), "--out", At("taken"), "--no-names");
        Assert.Equal(ExitCodes.Failed, code);
        Assert.Contains("taken", err);
        Assert.Equal("mine", File.ReadAllText(At("taken")));
        Assert.Equal(ExitCodes.Failed, Run("export", At("saves"), "--out", game.Data, "--no-names").Code);   // never into the game's folder
        Assert.Empty(Directory.GetFiles(game.Data, "*.json"));
    }
}
