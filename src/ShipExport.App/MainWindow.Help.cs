using Avalonia.Controls;
using Avalonia.Platform.Storage;
using ShipExport.Core;
using ShipExport.Core.Platform;
using SfModCheck;

namespace ShipExport.App;

// The Help menu, with the lines of SF Content Explorer's. Each text has a window of its own in the middle, which OK or Escape
// closes.
internal sealed partial class MainWindow
{
    /// <summary>The open Help, Credits or About window, or null.</summary>
    internal TextWindow? TextOpen { get; private set; }

    /// <summary>Opens a web page in the browser, or a file or folder in the program the system has for it. False when it has
    /// none. A test puts its own here.</summary>
    internal Func<string, Task<bool>> Launch { get; set; } = _ => Task.FromResult(false);

    /// <summary>The page that Read Me opens. A test puts its own here.</summary>
    internal string ReadMe { get; set; } = AppPaths.ReadMe(Path.GetDirectoryName(Environment.ProcessPath) ?? "", OperatingSystem.IsWindows(),
        Environment.GetEnvironmentVariable);

    private string SettingsFolder => Path.GetDirectoryName(_session.Store.FilePath)!;

    // In all three texts an empty line parts the paragraphs, and an address in a line of its own is a link.
    private const string Help = """
        Open your saves in the File menu, and click a ship in the list to see it. Check ships to export them, or to build a mod that sells them to you in the game.

        Which saves work
        Saves from game version 1.16.236 on. Load an older save in the current game and save again. Steam saves work on Windows, and on Linux with Proton. The Game Pass version keeps its saves in another format, and saves on an Xbox can't be reached.

        Which ships work
        Ships that you changed in the ship builder. Most other ships have no part list in the save. Change something in the ship builder, save, and open the new save.

        Mod Organizer 2
        Start this program from Mod Organizer 2, so that it sees your mods' ship parts.

        What a built mod needs
        It needs Ship Vendor Framework, a mod by rux616 whose vendors sell your ships. It also needs every mod that a ship has parts from. The Details tab lists them under Needs.

        Updating a built mod
        Keep your project folder. It holds the record numbers, and without them players lose the ships that they bought. Objects that you placed inside a ship aren't in the mod.

        Read Me in this menu has the rest.
        """;

    internal static string About(string settings, string logs) => $"""
        {ProductInfo.Name} {ProductInfo.Version}

        See the ships in your Starfield saves, export pictures and movies of them, and build a mod that sells them to you in the game. It never changes a save or the game.

        Developed by Richard Bejtlich. Programmed by Claude Opus 5.6 and Claude Fable 5.2.

        Copyright (C) 2026 Richard Bejtlich. GPL-3.0 license, with no warranty.

        Watch Richard Presents Starfield Essentials at YouTube:
        https://www.youtube.com/@RichardBejtlich

        Settings:
        {settings}

        Logs, one for each run:
        {logs}
        """;

    internal const string Credits = """
        Thank you to Bethesda Game Studios for making Starfield.

        The code that reads ships from saves and writes them is our own work. We proved how a save stores a ship by studying the game itself and our own saves.

        This program could not exist without Richard's Public Modding Tools. They check, build, and test Starfield mods, and anyone can use them.
        https://taosecurity.github.io/#tools

        Thank you to rux616 for Ship Vendor Framework, the mod whose vendors sell the ships in the game.
        https://www.nexusmods.com/starfield/mods/10057

        Thank you to Noggog and the Mutagen project for Mutagen, the library that reads and writes Starfield's plugins.
        https://github.com/Mutagen-Modding/Mutagen

        Thank you to insomnious for StarfieldSaveTool, which documented the outer layer of a save.
        https://github.com/Nexus-Mods/StarfieldSaveTool

        Thank you to the Avalonia project for the toolkit that draws this window on Windows and Linux.
        https://avaloniaui.net

        Thank you to Anthropic for Claude, which programmed this tool.

        Thank you to the authors of every other library in this program. The NOTICE file that comes with the program names them all and gives their licenses.

        This is an unofficial tool. Bethesda didn't make or approve it.
        """;

    private Task<bool> LaunchIt(string what) =>
        what.StartsWith("https://", StringComparison.Ordinal) ? Launcher.LaunchUriAsync(new(what))
        : Directory.Exists(what) ? Launcher.LaunchDirectoryInfoAsync(new(what))
        : File.Exists(what) ? Launcher.LaunchFileInfoAsync(new(what))
        : Task.FromResult(false);

    private void SetUpHelp()
    {
        Launch = LaunchIt;
        OpenHelp.Click += (_, _) => ShowHelp();
        OpenReadMe.Click += async (_, _) => await OpenOutside(ReadMe, File.Exists(ReadMe) ? null
            : "README.html isn't in the program's folder. It is in the download, so unpack the whole download into one folder.");
        OpenLogFile.Click += async (_, _) => await OpenOutside(_session.Log.FilePath, File.Exists(_session.Log.FilePath) ? null : "This run has no log file.");
        OpenSettingsFolder.Click += async (_, _) => await OpenOutside(SettingsFolder);
        OpenCredits.Click += (_, _) => ShowText("Credits", Credits);
        OpenAbout.Click += (_, _) => ShowText($"About {ProductInfo.Name}", About(_session.Store.FilePath, Path.GetDirectoryName(_session.Log.FilePath) ?? "none"));
    }

    private void ShowHelp() => ShowText("Help", Help);

    /// <summary>Opens a page, file or folder outside the program, only after a click. Says so when that can't be done.</summary>
    /// <param name="missing">why there is nothing to open, or null</param>
    private async Task OpenOutside(string? what, string? missing = null)
    {
        bool opened = false;
        try
        {
            if (what == SettingsFolder) Directory.CreateDirectory(what);   // a first run makes it only when it saves
            opened = missing == null && await Launch(what!);
        }
        catch (Exception e) { _session.Log.Error($"Opening {what} failed", e); }
        _session.Log.Info(opened ? $"Opened {what} outside the program." : $"Couldn't open {what ?? "the log file, because this run has none"}.");
        if (!opened) ShowMessage(missing ?? SafeText.OneLine($"The system couldn't open {what}. Open it yourself."), []);
    }

    private void ShowText(string title, string text)
    {
        TextOpen?.Close();
        var window = TextOpen = new TextWindow(title, text, RequestedThemeVariant, async link => await OpenOutside(link));
        window.Closed += (_, _) => { if (TextOpen == window) TextOpen = null; };
        if (Screens.ScreenFromWindow(this) is { } screen) window.MaxHeight = screen.WorkingArea.Height / screen.Scaling - 40;   // 40 for the title bar
        window.Show(this);
    }
}
