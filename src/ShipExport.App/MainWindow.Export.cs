using System.Diagnostics;
using Avalonia.Platform.Storage;
using ShipExport.Core;
using ShipExport.Core.Build;
using ShipExport.Core.Drawing;
using SfModCheck;

namespace ShipExport.App;

// The Export, Mod, Settings and Help menus.
internal sealed partial class MainWindow
{
    /// <summary>The open mod window, or null.</summary>
    internal ModWindow? ModOpen { get; private set; }

    private List<ShipRow> CheckedRows => [.. _rows.Where(r => r.Checked)];

    private void SetUpExport()
    {
        ExportShips.Click += async (_, _) =>
        {
            if (CheckedRows.Count == 0) { ShowMessage("Check the ships that you want to export first.", []); return; }
            if (await PickFolder("Pick a folder for the ship files") is { } folder) await ExportShipsAsync(folder);
        };
        ExportPictures.Click += async (_, _) => await ExportPicturesAsync(Pictures, "Pick a ship first. Its renders can be saved when they are drawn.");
        ExportDecks.Click += async (_, _) => await ExportPicturesAsync(Decks, "Pick a ship and open its Deck plans tab first. The plans can be saved when they are drawn.");
        ExportPart.Click += async (_, _) => await ExportPicturesAsync(PartPictures, "Pick a ship and click a part in its Parts tab first. The pictures can be saved when they are drawn.");
        ExportMovie.Click += async (_, _) =>
        {
            if (_design == null) { ShowMessage("Pick a ship first.", []); return; }
            if (await PickFolder("Pick a folder for the movie") is { } folder) await SaveMovieAsync(folder);
        };
        ExportDetails.Click += async (_, _) =>
        {
            if (_design == null) { ShowMessage("Pick a ship first.", []); return; }
            if (await PickFolder("Pick a folder for the text file") is { } folder) await SaveDetailsAsync(folder);
        };
        NewMod.Click += async (_, _) => await NewModAsync();
        AddToMod.Click += async (_, _) =>
        {
            if (CheckedRows.Count == 0) { ShowMessage("Check the ships that you want to add first.", []); return; }
            if (await PickProject() is { } file) await OpenProjectAsync(file, add: true);
        };
        OpenProject.Click += async (_, _) => { if (await PickProject() is { } file) await OpenProjectAsync(file, add: false); };
        PickData.Click += async (_, _) => { if (await PickFolder("Pick the game's Data folder (it holds Starfield.esm)") is { } folder) await UseDataAsync(folder); };
        PickExplorer.Click += async (_, _) => await PickExplorerAsync();
    }

    private async Task<string?> PickProject() => (await PickFiles("Open a ship mod project", "Ship mod projects", ["*" + ModProject.Extension], many: false)).FirstOrDefault();

    /// <summary>Reads the checked ships whole, with the parts' names.</summary>
    private Task<List<ShipDesign>> ReadCheckedAsync(CancellationToken cancel)
    {
        var chosen = CheckedRows.Select(r => r.Chosen).ToList();
        return WithGameAsync(game =>
        {
            var ships = new List<ShipDesign>();
            foreach (var c in chosen)
            {
                cancel.ThrowIfCancellationRequested();
                ships.Add(ShipDesign.Open(c, game));
            }
            return ships;
        }, cancel);
    }

    internal Task ExportShipsAsync(string folder) => WorkAsync("Writing ship files...", async cancel =>
    {
        var ships = await ReadCheckedAsync(cancel);
        var files = OutputFile.WriteShips(ships, folder);
        _session.Log.Info($"Wrote {files.Count} ship files.");
        ShowMessage($"Wrote {files.Count} ship file(s) to {Path.GetDirectoryName(files[0])}.", [.. files.Select(f => Path.GetFileName(f)!)]);
    });

    private async Task ExportPicturesAsync(PicturePane pane, string notYet)
    {
        if (pane.Set is not { Pictures.Count: > 0 } || _design == null) { ShowMessage(notYet, []); return; }
        if (await PickFolder("Pick a folder for the pictures") is { } folder) await SavePicturesAsync(pane, folder);
    }

    internal Task SavePicturesAsync(PicturePane pane, string folder) => WorkAsync("Writing pictures...", cancel =>
    {
        var files = ShipPictures.Save(pane.Set!, _design!, folder, pane == PartPictures ? _part!.Name : null);
        ShowMessage($"Wrote {files.Count} picture(s) to {Path.GetDirectoryName(files[0])}.", [.. files.Select(f => Path.GetFileName(f)!)]);
        return Task.CompletedTask;
    });

    /// <summary>Writes what the Details and Parts tabs show as one text file.</summary>
    internal Task SaveDetailsAsync(string folder) => WorkAsync("Writing the text file...", cancel =>
    {
        var file = ShipText.Save(_design!, _facts!, folder);
        ShowMessage($"Wrote {Path.GetFileName(file)} to {Path.GetDirectoryName(file)}.", []);
        return Task.CompletedTask;
    });

    private Task? _saving;   // a movie that is being written

    internal Task SaveMovieAsync(string folder) => WorkAsync("Reading the ship for the movie...", async cancel =>
    {
        var progress = Reporter<int>(done => Report($"Drawing the movie: {done} of {ShipMovie.Frames}", (double)done / ShipMovie.Frames));
        var movie = await ReadMovieAsync(cancel);
        var saving = Task.Run(() => movie.Save(folder, progress, cancel), cancel);
        _saving = saving;
        var file = await saving;
        ShowMessage($"Wrote {Path.GetFileName(file)} to {Path.GetDirectoryName(file)}.", movie.Notes);
    });

    /// <summary>Starts a mod from the checked ships.</summary>
    internal async Task NewModAsync()
    {
        if (CheckedRows.Count == 0) { ShowMessage("Check the ships that the mod should have first.", []); return; }
        var project = new ModProject { Author = _session.Settings.Author, Prefix = _session.Settings.Prefix };
        await ShowModAsync(project, add: true);
    }

    internal async Task OpenProjectAsync(string file, bool add)
    {
        ModProject project;
        try { project = ModProject.Load(file); }
        catch (Exception e) { ShowError(e); return; }
        await ShowModAsync(project, add);
    }

    private async Task ShowModAsync(ModProject project, bool add)
    {
        List<ModShipRow> rows = [];
        IReadOnlyList<VendorList> vendors = [];
        await WorkAsync("Reading the ships...", async cancel =>
        {
            foreach (var s in project.Ships) rows.Add(ModShipRow.There(project, s));
            if (add)
            {
                foreach (var design in await ReadCheckedAsync(cancel)) rows.Add(ModShipRow.New(design));
            }
            vendors = await WithGameAsync(ModPackage.Vendors, cancel);
            await Task.Yield();
            _ready = true;
        });
        if (!_ready || _closed) return;
        _ready = false;
        ModOpen = new ModWindow(this, _session, project, rows, vendors);
        ModOpen.Closed += (_, _) => ModOpen = null;
        await ModOpen.ShowDialog(this);
    }
    private bool _ready;   // the ships were read, so the mod window can open

    private Task UseDataAsync(string folder) => WorkAsync("Opening the game...", async cancel =>
    {
        await _gate.WaitAsync(cancel);
        try
        {
            var game = await Task.Run(() => GameOpener(folder), cancel);
            _game?.Dispose();
            _game = game;
            _session.Settings.DataFolder = game.DataDir;
        }
        finally { _gate.Release(); }
        _session.Store.Save(_session.Settings);
        ShowMessage($"The game's Data folder is {_session.Settings.DataFolder}.", []);
        if (Ships.SelectedItem is ShipRow row) Showing = ShowShipAsync(row);
    });

    private async Task<string?> PickExplorerAsync()
    {
        var name = OperatingSystem.IsWindows() ? "sf-content-explorer.exe" : "sf-content-explorer";
        var file = (await PickFiles($"Pick SF Content Explorer's program ({name})", "SF Content Explorer", [name], many: false)).FirstOrDefault();
        if (file == null) return null;
        _session.Settings.ContentExplorer = file;
        _session.Store.Save(_session.Settings);
        return file;
    }

    /// <summary>Opens a plugin in SF Content Explorer. The first time, the user picks where that program is.</summary>
    /// <returns>what went wrong, or null</returns>
    internal async Task<string?> OpenInExplorerAsync(string plugin)
    {
        var program = File.Exists(_session.Settings.ContentExplorer) ? _session.Settings.ContentExplorer : await PickExplorerAsync();
        if (program == null) return null;
        try
        {
            string? data = null;
            await WithGameAsync(g => data = g.DataDir, CancellationToken.None);
            Process.Start(new ProcessStartInfo(program, ["--plugin", plugin, "--data", data!]) { UseShellExecute = false })?.Dispose();
            return null;
        }
        catch (Exception e) { return Explain(e); }
    }

    /// <summary>Shows a folder in the system's file manager.</summary>
    internal async Task ShowFolderAsync(string folder) => await Launcher.LaunchDirectoryInfoAsync(new DirectoryInfo(folder));
}
