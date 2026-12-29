using System.ComponentModel;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using ShipExport.Core;
using ShipExport.Core.Build;
using SfModCheck;

namespace ShipExport.App;

/// <summary>A ship in the mod window: one that the project has, or a new one.</summary>
internal sealed class ModShipRow
{
    public required string Name { get; set; }
    /// <summary>The project's own entry, or null for a new ship.</summary>
    public ModShip? Entry { get; init; }
    public ShipDesign? Design { get; init; }
    public string Designer { get; set; } = "";
    public bool Permission { get; set; }
    /// <summary>Why the project's ship file can't be used, or null.</summary>
    public string? Problem { get; init; }

    public static ModShipRow There(ModProject project, ModShip ship) => new()
    {
        Name = project.NameIn(ship, out var why) ?? ship.File[..^ShipDesign.Extension.Length], Entry = ship, Designer = ship.Designer, Permission = ship.Permission, Problem = why,
    };

    public static ModShipRow New(ShipDesign design) => new() { Name = design.Name, Design = design, Designer = design.Designer ?? "" };
}

/// <summary>Names a mod, says who designed its ships, and builds it.</summary>
internal sealed class ModWindow : Window
{
    private readonly MainWindow _owner;
    private readonly AppSession _session;
    private readonly ModProject _project;
    private readonly List<ModShipRow> _ships;
    private readonly StackPanel _shipList = new() { Spacing = 4 };
    private CancellationTokenSource? _building;

    internal RadioButton[] For { get; } = [new() { Content = "For me", GroupName = "for" }, new() { Content = "Nexus Mods", GroupName = "for" }, new() { Content = "Creations", GroupName = "for" }];
    internal TextBox ModName { get; } = new();
    internal TextBox Author { get; } = new();
    internal TextBox Version { get; } = new();
    internal TextBox Plugin { get; } = new() { PlaceholderText = "MyShips.esm" };
    internal TextBox Prefix { get; } = new() { PlaceholderText = "for example your initials and the mod's" };
    internal TextBox Description { get; } = new() { AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 60, MaxHeight = 120 };
    internal ComboBox Vendor { get; } = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
    internal TextBox Folder { get; } = new();
    internal Button Browse { get; } = new() { Content = "Browse..." };
    internal Button Save { get; } = new() { Content = "_Save project" };
    internal Button Build { get; } = new() { Content = "_Build mod" };
    internal Button ShowFiles { get; } = new() { Content = "Show the _files", IsVisible = false };
    internal Button Explore { get; } = new() { Content = "Open in Content _Explorer", IsVisible = false };
    internal TextBlock Result { get; } = new() { TextWrapping = TextWrapping.Wrap, FontWeight = FontWeight.SemiBold };
    internal ListBox Lines { get; } = new() { MaxHeight = 160, IsVisible = false };
    internal PackageResult? Built { get; private set; }
    /// <summary>The newest save or build, for the tests to wait for.</summary>
    internal Task Doing { get; private set; } = Task.CompletedTask;
    /// <summary>Asks the user something; a test answers here.</summary>
    internal Func<string, string, string, Task<bool>> Ask { get; set; }
    /// <summary>Asks what to do with unsaved changes: 0 saves them, 1 drops them, and null keeps the window open.</summary>
    internal Func<Task<int?>> AskToClose { get; set; }
    /// <summary>What the window showed when it was last saved, or when it opened.</summary>
    private string _saved = "";
    private bool _asking, _closeNow;

    public ModWindow(MainWindow owner, AppSession session, ModProject project, List<ModShipRow> ships, IReadOnlyList<VendorList> vendors)
    {
        (_owner, _session, _project, _ships) = (owner, session, project, ships);
        Title = project.Folder.Length == 0 ? "New ship mod" : $"Ship mod: {SafeText.OneLine(project.Name)}";
        RequestedThemeVariant = owner.RequestedThemeVariant;
        (Width, Height, MinWidth, MinHeight) = (760, 760, 480, 360);
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        Ask = async (title, text, yes) => await new AskWindow(title, text, RequestedThemeVariant, yes).ShowDialog<int?>(this) == 0;
        AskToClose = () => new AskWindow("Unsaved changes", "The mod project has changes that aren't saved.", RequestedThemeVariant, "Save", "Close without saving").ShowDialog<int?>(this);
        Build.Classes.Add("accent");

        For[(int)project.For].IsChecked = true;
        (ModName.Text, Author.Text, Version.Text, Plugin.Text, Prefix.Text, Description.Text) = (project.Name, project.Author, project.Version, project.Plugin, project.Prefix, project.Description);
        var places = vendors.ToList();
        if (!places.Any(v => v.EditorId.Equals(project.Vendor, StringComparison.OrdinalIgnoreCase))) places.Insert(0, new(project.Vendor, project.Vendor));
        Vendor.ItemsSource = places;
        Vendor.DisplayMemberBinding = new Avalonia.Data.ReflectionBinding(nameof(VendorList.Label));
        Vendor.SelectedIndex = places.FindIndex(v => v.EditorId.Equals(project.Vendor, StringComparison.OrdinalIgnoreCase));
        // Records keep their names and numbers from the first build on, or players would lose their ships.
        Plugin.IsEnabled = Prefix.IsEnabled = !project.WasBuilt;
        Folder.Text = project.Folder;
        Folder.IsEnabled = project.Folder.Length == 0;
        if (project.Folder.Length == 0)
        {
            // until the user types something else, the plugin and the folder follow the mod's name
            string lastPlugin = "", lastFolder = "";
            ModName.TextChanged += (_, _) =>
            {
                var plain = string.Concat((ModName.Text ?? "").Where(char.IsAsciiLetterOrDigit));
                if ((Plugin.Text ?? "") == lastPlugin) Plugin.Text = lastPlugin = ModProject.SuggestedPlugin(ModName.Text ?? "");
                if ((Folder.Text ?? "") == lastFolder) Folder.Text = lastFolder = plain.Length == 0 ? "" : Path.Combine(ProjectsFolder(), plain);
            };
        }

        Browse.IsEnabled = Folder.IsEnabled;
        Browse.Click += async (_, _) =>
        {
            var picked = await StorageProvider.OpenFolderPickerAsync(new() { Title = "Pick a new, empty folder for the project" });
            if (picked.Select(f => f.TryGetLocalPath()).FirstOrDefault() is { } f) Folder.Text = f;
        };
        var folder = new DockPanel { Children = { Browse, Folder } };
        DockPanel.SetDock(Browse, Dock.Right);
        Browse.Margin = new(8, 0, 0, 0);

        var fields = new Grid { ColumnDefinitions = new("Auto,*"), ColumnSpacing = 8, RowSpacing = 6 };
        void Row(string label, Control field, string? tip = null)
        {
            fields.RowDefinitions.Add(new(GridLength.Auto));
            var text = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetRow(text, fields.RowDefinitions.Count - 1);
            Grid.SetRow(field, fields.RowDefinitions.Count - 1);
            Grid.SetColumn(field, 1);
            AutomationProperties.SetName(field, label);
            if (tip != null) ToolTip.SetTip(field, tip);
            fields.Children.AddRange([text, field]);
        }
        var who = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 16 };
        who.Children.AddRange(For);
        Row("The mod is for", who);
        Row("Mod name", ModName);
        Row("Author", Author);
        Row("Version", Version, "Raise it for each update.");
        Row("Plugin", Plugin, "The mod's .esm file. It can't change after the first build.");
        Row("Record prefix", Prefix, "Every record's name in the plugin starts with it, so that modders can tell whose it is. It can't change after the first build.");
        Row("Sold at", Vendor, "A ship vendor of Ship Vendor Framework, which the mod needs.");
        Row("Description", Description);
        Row("Project folder", folder, "Keep this folder. An update needs it.");

        Save.Click += (_, _) => Doing = SaveAsync();
        Build.Click += (_, _) => Doing = BuildAsync();
        ShowFiles.Click += async (_, _) => { if (Built?.Zip is { } zip) await _owner.ShowFolderAsync(Path.GetDirectoryName(zip)!); };
        Explore.Click += async (_, _) => { if (Built?.Plugin is { } plugin && await _owner.OpenInExplorerAsync(plugin) is { } wrong) Say(wrong); };
        var close = new Button { Content = "Close" };
        close.Click += (_, _) => Close();
        KeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
        Lines.ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<string>((s, _) => new TextBlock { Text = s, TextWrapping = TextWrapping.Wrap });
        Lines.Classes.Add("dense");
        ScrollViewer.SetHorizontalScrollBarVisibility(Lines, Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled);
        foreach (var r in For) r.IsCheckedChanged += (_, _) => ShowShips();
        ShowShips();

        var buttons = new WrapPanel { ItemSpacing = 8, LineSpacing = 4, HorizontalAlignment = HorizontalAlignment.Right, Children = { ShowFiles, Explore, Save, Build, close } };
        var bottom = new StackPanel { Spacing = 8, Margin = new(16, 8, 16, 16), Children = { Result, Lines, buttons } };
        DockPanel.SetDock(bottom, Dock.Bottom);
        Content = new DockPanel
        {
            Children = { bottom, new ScrollViewer { Content = new StackPanel { Margin = new(16, 16, 16, 0), Spacing = 12, Children = { fields, new TextBlock { Text = "Ships", FontWeight = FontWeight.SemiBold }, _shipList } } } },
        };
        // ships that were added to a project aren't in it before a save
        _saved = State(project.Folder.Length == 0 ? _ships : _ships.Where(s => s.Entry != null));
    }

    private static string ProjectsFolder() => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Starfield Ship Mods");

    private ModTarget Target => (ModTarget)Array.FindIndex(For, r => r.IsChecked == true);

    private void ShowShips()
    {
        bool shared = Target != ModTarget.Personal;
        _shipList.Children.Clear();
        Action showPlaces = () => { };   // a note depends on its own row's name and on the designer of the mod's ship
        foreach (var ship in _ships)
        {
            var remove = new Button { Content = "Remove", [AutomationProperties.NameProperty] = $"Remove {(ship.Design != null ? "new " : "")}{ship.Name}" };
            remove.Click += (_, _) =>
            {
                _ships.Remove(ship);
                ShowShips();
            };
            var designer = new TextBox { Text = ship.Designer, PlaceholderText = "you", Width = 200, [AutomationProperties.NameProperty] = $"Designer of {ship.Name}" };
            var allowed = new CheckBox { Content = "I have their permission", IsChecked = ship.Permission, IsVisible = shared && ship.Designer.Trim().Length > 0 };
            designer.TextChanged += (_, _) => { ship.Designer = designer.Text ?? ""; allowed.IsVisible = shared && ship.Designer.Trim().Length > 0; showPlaces(); };
            allowed.IsCheckedChanged += (_, _) => ship.Permission = allowed.IsChecked == true;
            var words = new TextBlock { TextWrapping = TextWrapping.Wrap };
            var mark = new Mark(ship.Problem != null);
            DockPanel.SetDock(mark, Dock.Left);
            var place = new DockPanel { Children = { mark, words } };
            void ShowPlace()
            {
                var there = InPlaceOf(ship);
                place.IsVisible = there != null || ship.Problem != null;
                words.Text = there == null ? SafeText.OneLine(ship.Problem ?? "") : SafeText.OneLine($"This design takes the place of the {there.Name} that the mod has. To keep both ships, type another name for this one."
                    + (there.Designer.Trim() == "" ? "" : $" With no designer named here, it stays \"designed by {there.Designer.Trim()}\"."));
            }
            var line = new WrapPanel
            {
                ItemSpacing = 8, LineSpacing = 4,
                Children =
                {
                    NameOf(ship, () => showPlaces()),
                    new TextBlock { Text = "designed by", VerticalAlignment = VerticalAlignment.Center }, designer, allowed, remove,
                },
            };
            _shipList.Children.Add(line);
            _shipList.Children.Add(place);
            showPlaces += ShowPlace;
        }
        showPlaces();
        if (shared) _shipList.Children.Add(new TextBlock { TextWrapping = TextWrapping.Wrap, Text = "Publish a ship that someone else designed only with their permission. The mod's README names them." });
    }

    /// <summary>The mod's own ship that has a new ship's name now, so that the new one takes its place.</summary>
    private ModShipRow? InPlaceOf(ModShipRow ship) => ship.Design == null ? null
        : _ships.Find(r => r.Design == null && r.Name.Equals(ship.Name.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>A new design as it goes into the project. One that takes a ship's place with an empty designer keeps that ship's
    /// designer and permission.</summary>
    private (ShipDesign Ship, string Designer, bool Permission) ToAdd(ModShipRow ship)
    {
        var design = ship.Design!.Name == ship.Name.Trim() ? ship.Design : ship.Design.With("name", ship.Name.Trim());
        var from = ship.Designer.Trim() == "" && InPlaceOf(ship) is { } there ? there : ship;
        return (design, from.Designer.Trim(), from.Permission);
    }

    /// <summary>A new ship can still get another name; one that players may have keeps it.</summary>
    private static Control NameOf(ModShipRow ship, Action renamed)
    {
        if (ship.Entry != null) return new TextBlock { Text = SafeText.OneLine(ship.Name), Width = 180, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        var box = new TextBox { Text = ship.Name, Width = 180, [AutomationProperties.NameProperty] = "Ship name" };
        box.TextChanged += (_, _) => { ship.Name = box.Text ?? ""; renamed(); };
        return box;
    }

    private void Say(string text, IReadOnlyList<string>? lines = null)
    {
        Result.Text = text;
        Lines.ItemsSource = lines;
        Lines.IsVisible = lines is { Count: > 0 };
    }

    /// <summary>Takes the fields into the project and writes it.</summary>
    /// <returns>whether it is saved</returns>
    private bool TakeAndSave()
    {
        (_project.For, _project.Name, _project.Author, _project.Version) = (Target, (ModName.Text ?? "").Trim(), (Author.Text ?? "").Trim(), (Version.Text ?? "").Trim());
        (_project.Plugin, _project.Prefix, _project.Description) = ((Plugin.Text ?? "").Trim(), (Prefix.Text ?? "").Trim(), Description.Text ?? "");
        if (Vendor.SelectedItem is VendorList v) _project.Vendor = v.EditorId;
        if (_project.FieldProblems() is { Count: > 0 } wrong) { Say("Not saved yet. Put these right first.", wrong); return false; }
        var folder = (Folder.Text ?? "").Trim();
        if (!Path.IsPathFullyQualified(folder)) { Say("Not saved yet. Pick a folder for the project.", null); return false; }

        foreach (var s in _ships.Where(s => s.Entry != null)) (s.Entry!.Designer, s.Entry.Permission) = (s.Designer.Trim(), s.Permission);
        var added = _ships.Where(s => s.Design != null).Select(ToAdd).ToList();
        if (_project.Folder.Length == 0) _project.Create(folder, added);
        else
        {
            _project.Ships.RemoveAll(e => !_ships.Any(s => s.Entry?.File == e.File));
            _project.Add(added);
        }
        // from here on every ship is in the project
        var all = _project.Ships.Select(e => ModShipRow.There(_project, e)).ToList();
        _ships.Clear();
        _ships.AddRange(all);
        ShowShips();
        Folder.IsEnabled = Browse.IsEnabled = false;
        (_session.Settings.Author, _session.Settings.Prefix) = (_project.Author, _project.Prefix);
        _session.Store.Save(_session.Settings);
        _saved = State(_ships);
        return true;
    }

    private Task SaveAsync()
    {
        try { if (TakeAndSave()) Say($"Saved in {_project.Folder}."); }
        catch (Exception e) { Say(_owner.Explain(e)); }
        return Task.CompletedTask;
    }

    private async Task BuildAsync()
    {
        if (_building != null) return;
        var cancel = _building = new CancellationTokenSource();
        Built = null;
        ShowFiles.IsVisible = Explore.IsVisible = false;
        Save.IsEnabled = Build.IsEnabled = false;
        try
        {
            if (!TakeAndSave()) return;
            if (_project.Problems() is { Count: > 0 } wrong) { Say("Saved, but not built yet. Put these right first.", wrong); return; }
            bool removeShips = false;
            if (_project.RemovedShips() is { Count: > 0 } gone)
            {
                Say("Saved, but not built. Add the ship again, or build without it.");
                if (!await Ask("A ship is gone", $"The last build had ships that aren't in the project now: {string.Join(", ", gone)}. Players who own one lose it in an update. The mod's other ships stay as they are.\n\n"
                        + "To keep a ship, cancel and add it again. After this build it would count as a new ship.", "Build without them")) return;
                removeShips = true;
            }
            Say("Building the plugin...");
            var step = new Progress<string>(s => { if (_building == cancel && !cancel.IsCancellationRequested) Say(s + "..."); });
            var done = await _owner.WithGameAsync(game => ModPackage.Build(_project, game, null, removeShips, s => ((IProgress<string>)step).Report(s), cancel.Token), cancel.Token);
            _building = null;   // a late report must not take the place of the result
            Built = done;
            _session.Log.Info($"Build: {(done.Ok ? "OK" : "problems")}, {done.Files.Count} files.");
            Say(done.Summary, [.. done.Problems.Select(p => SafeText.OneLine(p.Text)), .. done.Checks.Select(c => c.Trim()),
                .. done.Files.Select(f => $"Written: {f}"), .. done.Ok ? Next() : []]);
            ShowFiles.IsVisible = Explore.IsVisible = done.Zip != null;
            Plugin.IsEnabled = Prefix.IsEnabled = !_project.WasBuilt;
        }
        catch (OperationCanceledException) { Say("Cancelled."); }
        catch (Exception e) { Say(_owner.Explain(e)); }
        finally
        {
            _building = null;
            cancel.Dispose();
            Save.IsEnabled = Build.IsEnabled = true;
        }
    }

    private string[] Next() => _project.For switch
    {
        ModTarget.Nexus => ["Next: install the zip with your mod manager and buy, board and fly every ship once. Then upload the zip to Nexus Mods and name the requirements that the README lists."],
        ModTarget.Creations => ["Next: install the zip with your mod manager and buy, board and fly every ship once. The CREATIONS text file has the description and the upload steps."],
        _ => ["Next: install the zip with your mod manager, enable the plugin, and buy the ship from its vendor."],
    };

    /// <summary>Everything that a save would write.</summary>
    private string State(IEnumerable<ModShipRow> ships) => string.Join('\n', new object?[]
    {
        Target, ModName.Text, Author.Text, Version.Text, Plugin.Text, Prefix.Text, Description.Text, Vendor.SelectedIndex, Folder.Text,
    }.Concat(ships.SelectMany(s => new object?[] { s.Entry?.File, s.Name, s.Designer, s.Permission })));

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        // Windows isn't kept from shutting down
        if (!_closeNow && e.CloseReason != WindowCloseReason.OSShutdown && State(_ships) != _saved)
        {
            e.Cancel = true;
            if (!_asking) Doing = AskAndCloseAsync();
        }
        else _building?.Cancel();
        base.OnClosing(e);
    }

    private async Task AskAndCloseAsync()
    {
        _asking = true;
        try
        {
            var answer = await AskToClose();
            if (answer == 0) await SaveAsync();
            _closeNow = answer == 1 || (answer == 0 && State(_ships) == _saved);
        }
        finally { _asking = false; }
        if (_closeNow) Close();
    }
}
