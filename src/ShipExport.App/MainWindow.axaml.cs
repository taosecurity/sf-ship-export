using System.Globalization;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using ShipExport.Core;
using ShipExport.Core.Build;
using ShipExport.Core.Drawing;
using SfModCheck;

namespace ShipExport.App;

// Opening saves and the list of ships. The shown ship is in MainWindow.Ship.cs, exports and mods in MainWindow.Export.cs, the
// theme, fonts and widths in MainWindow.Look.cs.
internal sealed partial class MainWindow : Window
{
    private readonly AppSession _session;
    private readonly PictureCache _pictures;
    private CancellationTokenSource? _working;
    private Game? _game;
    private List<ShipRow> _rows = [];
    private SaveLibrary? _library;
    private bool _closed;

    /// <summary>How the game is opened; a test puts a made-up one here.</summary>
    internal Func<string?, Game> GameOpener { get; set; } = data => new Game(data);
    internal IReadOnlyList<ShipRow> Rows => _rows;
    /// <summary>The newest filtering, preview and work, for the tests to wait for.</summary>
    internal Task Showing { get; private set; } = Task.CompletedTask;

    public MainWindow(AppSession session)
    {
        _session = session;
        _pictures = new(Path.Combine(session.Store.CacheDir, "pictures"), e => session.Log.Warning($"The ship's pictures weren't kept or read, so they are drawn again: {e.Message}"));
        InitializeComponent();
        Title = ProductInfo.Name;
        var settings = session.Settings;
        if (settings.WindowWidth > 0) Width = settings.WindowWidth;
        if (settings.WindowHeight > 0) Height = settings.WindowHeight;
        if (settings.WindowMaximized) WindowState = WindowState.Maximized;

        OpenMine.Click += async (_, _) => await OpenMySavesAsync();
        OpenFiles.Click += OnOpenFiles;
        OpenFolder.Click += async (_, _) => { if (await PickFolder("Open a folder of saves or ship files") is { } f) await OpenAsync([f]); };
        Exit.Click += (_, _) => Leave();
        AddHandler(KeyDownEvent, (_, e) =>
        {
            Action? action = (e.KeyModifiers, e.Key) switch { (KeyModifiers.None, Key.F1) => ShowHelp, (KeyModifiers.Control, Key.Q) => Leave, _ => null };
            if (action == null) return;
            e.Handled = true;
            action();
        }, RoutingStrategies.Tunnel);
        CancelButton.Click += (_, _) => { _working?.Cancel(); BusyText.Text = "Cancelling..."; };
        CloseMessage.Click += (_, _) => Messages.IsVisible = false;
        FilterBox.TextChanged += (_, _) => ShowRows();
        ShowBox.SelectionChanged += (_, _) => ShowRows();
        SortBox.SelectionChanged += (_, _) => ShowRows();
        CheckAll.Click += (_, _) => { foreach (var r in Listed().Where(r => r.CanExport)) r.Checked = true; };
        CheckNone.Click += (_, _) => { foreach (var r in _rows) r.Checked = false; };
        ListHeading.ShowTitles("Ship", "Character", "Saved", "Parts");
        SetUpLook();
        SetUpShip();
        SetUpExport();
        SetUpHelp();
    }

    private async Task OpenMySavesAsync()
    {
        var folders = SaveLibrary.UsualFolders();
        if (folders.Count == 0) ShowMessage("The game's save folder wasn't found. Use File, Open a folder of saves or ship files.", []);
        else await OpenAsync(folders);
    }

    private async void OnOpenFiles(object? sender, RoutedEventArgs e)
    {
        var files = await PickFiles("Open saves or ship files", "Saves and ship files", ["*.sfs", "*" + ShipDesign.Extension], many: true);
        if (files.Count > 0) await OpenAsync(files);
    }

    /// <summary>Reads these saves, ship files and folders, and lists their ships in place of the ones there.</summary>
    internal Task OpenAsync(IReadOnlyList<string> paths) => WorkAsync("Reading saves...", async cancel =>
    {
        var progress = Reporter<LibraryProgress>(p => Report($"Reading {p.Done:N0} of {p.Total:N0}", (double)p.Done / Math.Max(1, p.Total)));
        var library = await Task.Run(() => SaveLibrary.Open(paths, progress, cancel), cancel);
        _session.Log.Hide(library.Ships.Select(s => s.Character));
        _session.Log.Info($"Opened {library.Saves} saves and {library.ShipFiles} ship files: {library.Ships.Count} ships, {library.Skipped.Count} files skipped.");
        foreach (var s in library.Skipped.Where(s => !s.Old)) _session.Log.Warning($"{s.File}: {s.Reason}");
        foreach (var r in _rows) r.PropertyChanged -= OnRowChanged;
        _library = library;
        _rows = [.. library.Ships.Select(s => new ShipRow(s))];
        foreach (var r in _rows) r.PropertyChanged += OnRowChanged;
        ShowRows();
        Ships.SelectedItem ??= Listed().FirstOrDefault();   // so that the right side isn't empty
        ShowSkipped(library);
    });

    private void ShowSkipped(SaveLibrary library)
    {
        int old = library.OldSaves;
        var others = library.Skipped.Where(s => !s.Old).ToList();
        if (library.Saves + library.ShipFiles == 0) ShowMessage("There are no saves (.sfs) and no ship files (.ship.json) there.", []);
        else if (others.Count > 0) ShowMessage($"{others.Count} file(s) couldn't be read.", [.. others.Select(s => SafeText.OneLine($"{Path.GetFileName(s.File)}: {s.Reason}")), .. old > 0 ? new[] { OldSaves(old) } : []]);
        else if (old > 0 && old == library.Saves) ShowMessage(OldSaves(old), []);
        else if (!_rows.Any(r => r.CanExport)) ShowMessage("None of these ships can be exported. Press F1 to see which ships work.", []);
    }

    private static string OldSaves(int n) => $"{n:N0} {SaveLibrary.OldSavesText}";

    private void OnRowChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ShipRow.Checked)) ShowStatus();
    }

    private IEnumerable<ShipRow> Listed()
    {
        var words = FilterBox.Text?.Trim() ?? "";
        var shown = _rows.Where(r => ShowBox.SelectedIndex switch { 0 => r.Entry.Newest.Mine && r.CanExport, 1 => r.Entry.Newest.Mine, _ => true })
            .Where(r => r.Name.Contains(words, StringComparison.OrdinalIgnoreCase) || r.Character.Contains(words, StringComparison.OrdinalIgnoreCase));
        return SortBox.SelectedIndex switch
        {
            1 => shown.OrderBy(r => r.Name, StringComparer.OrdinalIgnoreCase),
            2 => shown.OrderBy(r => r.Character, StringComparer.OrdinalIgnoreCase),
            3 => shown.OrderByDescending(r => r.Chosen.Parts),
            _ => shown,   // the library's own order: what can be exported first, then the newest
        };
    }

    private void ShowRows()
    {
        var picked = Ships.SelectedItem;
        var listed = Listed().ToList();
        Ships.ItemsSource = listed;
        Ships.SelectedItem = picked is ShipRow r && listed.Contains(r) ? r : null;
        ShowStatus();
    }

    private void ShowStatus()
    {
        if (_library is not { } l) return;
        int listed = (Ships.ItemsSource as List<ShipRow>)?.Count ?? 0, marked = _rows.Count(r => r.Checked), old = l.OldSaves;
        int hidden = ShowBox.SelectedIndex == 0 ? _rows.Count(r => r.Entry.Newest.Mine && !r.CanExport) : 0;
        Status.Text = string.Create(CultureInfo.InvariantCulture, $"{listed:N0} of {_rows.Count:N0} ship(s) listed, {marked:N0} checked. ")
                      + (hidden > 0 ? string.Create(CultureInfo.InvariantCulture, $"{hidden:N0} of your ships {(hidden == 1 ? "has" : "have")} no part list: choose All my ships to see {(hidden == 1 ? "it" : "them")}. ") : "")
                      + string.Create(CultureInfo.InvariantCulture, $"Read {l.Saves - old:N0} save(s) and {l.ShipFiles:N0} ship file(s)")
                      + (old > 0 ? string.Create(CultureInfo.InvariantCulture, $"; {old:N0} save(s) are from an older game version.") : ".");
    }

    // ---- work in the background ----

    private void Report(string text, double? done)
    {
        BusyText.Text = text;
        BusyBar.IsIndeterminate = done == null;
        if (done is { } d) BusyBar.Value = d;
    }

    /// <summary>Progress that stops showing when the window's work has ended.</summary>
    private Progress<T> Reporter<T>(Action<T> show)
    {
        var mine = _working;
        return new(v => { if (_working == mine && mine is { IsCancellationRequested: false }) show(v); });
    }

    /// <summary>Runs one piece of work with the busy bar, Cancel and the messages. Does nothing while another one runs.</summary>
    internal async Task WorkAsync(string start, Func<CancellationToken, Task> work)
    {
        if (_working != null) return;
        var cancel = _working = new CancellationTokenSource();
        Messages.IsVisible = false;
        Report(start, null);
        Busy.IsVisible = true;
        AllowMenus(false);
        try { await work(cancel.Token); }
        catch (OperationCanceledException) { ShowMessage("Cancelled.", []); }
        catch (Exception e) { ShowError(e); }
        finally
        {
            _working = null;
            cancel.Dispose();
            Busy.IsVisible = false;
            AllowMenus(true);
        }
    }

    /// <summary>What can't start while a piece of work runs. Exit always can.</summary>
    private void AllowMenus(bool on)
    {
        foreach (var entry in FileMenu.Items.OfType<MenuItem>()) if (entry != Exit) entry.IsEnabled = on;
        ExportMenu.IsEnabled = ModMenu.IsEnabled = SettingsMenu.IsEnabled = on;
    }

    private void ShowError(Exception e) => ShowMessage(Explain(e), [], problem: true);

    /// <summary>Logs an error and says it in one line.</summary>
    internal string Explain(Exception e)
    {
        _session.Log.Error(UserError.IsExpected(e) ? "Stopped" : "Unexpected error", e);
        return SafeText.OneLine(UserError.IsExpected(e) ? e.Message : $"Unexpected error: {e.Message} The details are in {_session.Log.FilePath}.");
    }

    internal void ShowMessage(string text, IReadOnlyList<string> lines, bool problem = false)
    {
        MessageText.Text = text;
        MessageMark.IsVisible = problem;
        CloseMessage.Classes.Set("problem", problem);
        MessageLines.ItemsSource = lines;
        MessageLines.IsVisible = lines.Count > 0;
        Messages.IsVisible = true;
    }

    /// <summary>The game, opened when it is first needed. Call it with nothing else using the game.</summary>
    private Game OpenGame() => _game ??= GameOpener(_session.Settings.DataFolder is { Length: > 0 } d ? d : null);

    /// <summary>Runs a job that reads the game, away from the window. Two such jobs never run at once.</summary>
    internal async Task<T> WithGameAsync<T>(Func<Game, T> job, CancellationToken cancel)
    {
        await _gate.WaitAsync(cancel);
        try { return await Task.Run(() => job(OpenGame()), cancel); }
        finally { _gate.Release(); }
    }
    private readonly SemaphoreSlim _gate = new(1, 1);

    private async Task<List<string>> PickFiles(string title, string kind, string[] patterns, bool many)
    {
        var files = await StorageProvider.OpenFilePickerAsync(new() { Title = title, AllowMultiple = many, FileTypeFilter = [new FilePickerFileType(kind) { Patterns = patterns }] });
        return files.Select(f => f.TryGetLocalPath()).OfType<string>().ToList();
    }

    private async Task<string?> PickFolder(string title) =>
        (await StorageProvider.OpenFolderPickerAsync(new() { Title = title })).Select(f => f.TryGetLocalPath()).FirstOrDefault();

    /// <summary>Exit in the File menu, and Ctrl+Q: the same as the window's X.</summary>
    private void Leave()
    {
        _session.Log.Info("Exit was chosen.");
        Close();
    }

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        var settings = _session.Settings;
        settings.WindowMaximized = WindowState == WindowState.Maximized;
        if (WindowState == WindowState.Normal) // a maximized or minimized size isn't the one to come back to
            (settings.WindowWidth, settings.WindowHeight) = (ClientSize.Width, ClientSize.Height);
        KeepWidths();
        _session.Store.Save(settings);
        base.OnClosing(e);
    }

    protected override void OnClosed(EventArgs e)
    {
        _closed = true;
        _working?.Cancel();
        _shipCancel.Cancel();
        Pictures.End();
        // a movie grows in a file of its own, which has to go again before the program ends
        try { _saving?.Wait(TimeSpan.FromSeconds(10)); } catch (AggregateException) { }   // it was cancelled, or it failed
        // any other job ends by itself; the program doesn't wait for it, because it writes only whole files
        if (_gate.Wait(0)) _game?.Dispose();
        base.OnClosed(e);
    }
}
