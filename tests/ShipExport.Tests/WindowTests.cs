using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using ShipExport.App;
using ShipExport.Core;
using ShipExport.Core.Build;
using ShipExport.Core.Settings;

[assembly: AvaloniaTestApplication(typeof(ShipExport.Tests.HeadlessApp))]

namespace ShipExport.Tests;

/// <summary>Headless Avalonia with real Skia rendering.</summary>
public static class HeadlessApp
{
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App.App>().UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
}

public sealed class WindowTests(MadeUpGame game) : Sandbox, IClassFixture<MadeUpGame>
{
    MainWindow Window()
    {
        var store = new SettingsStore(Paths, Log);
        var w = new MainWindow(new AppSession([], Log, store, store.Load())) { GameOpener = _ => new Game(game.Data) };
        w.Show();
        Dispatcher.UIThread.RunJobs();
        return w;
    }

    static T Find<T>(Window w, string name) where T : Control => ControlExtensions.FindControl<T>(w, name)!;
    static string Message(MainWindow w) => Find<TextBlock>(w, "MessageText").Text ?? "";

    static async Task Until(Func<bool> done, int tries = 1000)
    {
        for (int i = 0; i < tries && !done(); i++) { Dispatcher.UIThread.RunJobs(); await Task.Delay(10); }
    }

    static async Task Wait(Task t)
    {
        await Until(() => t.IsCompleted, 3000);
        Assert.True(t.IsCompleted, "it took too long");
        await t;
        Dispatcher.UIThread.RunJobs();
    }

    [AvaloniaFact]
    public async Task When_no_ship_can_be_exported_the_message_names_the_key_that_opens_the_reason()
    {
        var save = new FakeSave
        {
            Player = Pilot, SaveVersion = 153, Groups = [(8, 1), (0, 1)],
            Records = [MadeUpSave.Quest((16, 2, 0x812), (18, 2, 0x812)), MadeUpSave.CreatedShip(0x812, 0x900)], ShipLists = MadeUpSave.Lists(), ShipCells = MadeUpSave.Owned(0x812),
        };
        Directory.CreateDirectory(At("saves"));
        File.WriteAllBytes(At("saves", "Save11_AA.sfs"), MadeUpSave.Pack(save.Build()));
        var w = Window();
        await Wait(w.OpenAsync([At("saves")]));
        Assert.Equal([false], w.Rows.Select(r => r.CanExport));
        Assert.Equal("None of these ships can be exported. Press F1 to see which ships work.", Message(w));
        Assert.StartsWith("0 of 1 ship(s) listed, 0 checked. 1 of your ships can't be exported: choose All my ships to see it. Read 1 save(s)", Find<TextBlock>(w, "Status").Text);
        Find<ComboBox>(w, "ShowBox").SelectedIndex = 1;
        Dispatcher.UIThread.RunJobs();
        Assert.StartsWith("1 of 1 ship(s) listed, 0 checked. Read 1 save(s)", Find<TextBlock>(w, "Status").Text);
        Find<ListBox>(w, "Ships").SelectedIndex = 0;
        Dispatcher.UIThread.RunJobs();
        await Wait(w.Showing);
        Readable(w, "a selected ship that can't be exported", 5);
        w.KeyPress(Avalonia.Input.Key.F1, Avalonia.Input.RawInputModifiers.None, Avalonia.Input.PhysicalKey.F1, null);
        Assert.Contains("Which ships work", w.TextOpen!.Words.Inlines!.Text);
        w.Close();
    }

    [AvaloniaFact]
    public async Task Opens_saves_shows_a_ship_and_exports_the_checked_one()
    {
        Save("Save11_AA.sfs"); Save("Save12_AA.sfs", ship: "Second"); Save("Save2_AA.sfs", version: 140);
        var w = Window();
        try
        {
            await Wait(w.OpenAsync([At("saves")]));
            Assert.Equal(3, w.Rows.Count);
            var list = Find<ListBox>(w, "Ships");
            Assert.Equal(2, list.ItemCount);     // ships of others are left out at the start
            Find<TextBox>(w, "FilterBox").Text = "second";
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(1, list.ItemCount);
            list.SelectedItem = w.Rows.First(r => r.Name == "Second");
            Dispatcher.UIThread.RunJobs();
            await Wait(w.Showing);
            Assert.Equal(8, Find<PicturePane>(w, "Pictures").Count);
            Assert.NotNull(w.CaptureRenderedFrame());
            w.Rows.First(r => r.Name == "Second").Checked = true;
            await Wait(w.ExportShipsAsync(At("out")));
            Assert.Equal(["Second.ship.json"], Directory.GetFiles(At("out")).Select(Path.GetFileName));
            NothingPrivateIn(At("out"));
            await Wait(w.SaveDetailsAsync(At("text")));
            var text = File.ReadAllText(Assert.Single(Directory.GetFiles(At("text"), "*-details.txt")));
            foreach (var line in Find<ListBox>(w, "Details").Items.Concat(Find<ListBox>(w, "Parts").Items))
                foreach (var shown in line switch { HeadingLine h => [h.Text == "Notes" ? "Note: " : h.Text], FactLine f => [f.Value.Replace(" (not installed)", "")], NoteLine n => [n.Text], PartLine p => [$"{p.Count} x {p.Name}  ({p.Plugin})"], _ => Array.Empty<string>() })
                    Assert.Contains(shown, text);
            Assert.EndsWith(string.Join(Environment.NewLine, ProductInfo.MadeWith) + Environment.NewLine, text);
            NothingPrivateIn(At("text"));
        }
        finally { w.Close(); }
    }

    [AvaloniaFact]
    public async Task A_click_on_a_part_highlights_it_and_its_pictures_can_be_saved()
    {
        Save("Save11_AA.sfs"); Save("Save12_AA.sfs", ship: "Second");
        var w = Window();
        try
        {
            await Wait(w.OpenAsync([At("saves")]));
            await Wait(w.Showing);
            var pane = Find<PicturePane>(w, "PartPictures");
            Click(Find<MenuItem>(w, "ExportPart"));
            Assert.Contains("click a part", Message(w));
            Find<TabControl>(w, "Tabs").SelectedItem = Find<TabItem>(w, "PartTab");
            Dispatcher.UIThread.RunJobs();
            Assert.StartsWith("Click a part", pane.Line.Text);
            var parts = Find<ListBox>(w, "Parts");
            w.UpdateLayout();
            var rows = parts.GetVisualDescendants().OfType<ListBoxItem>().ToList();
            MouseClick(w, rows[0]);
            MouseClick(w, rows[1]);   // before the first one is drawn
            await Wait(w.Showing);
            Assert.Equal(7, pane.Count);
            Assert.Equal(7, pane.Set!.Pictures.Count);
            await Wait(w.SavePicturesAsync(pane, At("out")));
            var files = Directory.GetFiles(At("out")).Select(Path.GetFileName).ToList();
            Assert.Equal(14, files.Count);
            Assert.All(files, f => Assert.Contains($"-{((PartLine)rows[1].DataContext!).Name}-", f));
            NothingPrivateIn(At("out"));
            // another ship has other parts
            Find<ListBox>(w, "Ships").SelectedItem = w.Rows.First(r => r.Name != Find<TextBlock>(w, "ShipTitle").Text && r.CanExport && r.Entry.Newest.Mine);
            Dispatcher.UIThread.RunJobs();
            await Wait(w.Showing);
            Assert.Null(pane.Set);
            Assert.Equal(0, pane.Count);
            Assert.StartsWith("Click a part", pane.Line.Text);
        }
        finally { w.Close(); }
    }

    /// <summary>Clicks a control with the mouse, as a user does.</summary>
    static void MouseClick(Window w, Control c)
    {
        w.UpdateLayout();
        var at = c.TranslatePoint(new(Math.Min(10, c.Bounds.Width / 2), c.Bounds.Height / 2), w)!.Value;
        w.MouseMove(at);
        w.MouseDown(at, Avalonia.Input.MouseButton.Left);
        w.MouseUp(at, Avalonia.Input.MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_click_on_a_ships_name_or_on_its_box_shows_that_ship(bool box)
    {
        Save("Save11_AA.sfs"); Save("Save12_AA.sfs", ship: "Second");
        var w = Window();
        try
        {
            await Wait(w.OpenAsync([At("saves")]));
            var list = Find<ListBox>(w, "Ships");
            w.UpdateLayout();
            foreach (var name in new[] { "Second", "Star Runner" })
            {
                var row = list.GetVisualDescendants().OfType<ListBoxItem>().First(i => ((ShipRow)i.DataContext!).Name == name);
                MouseClick(w, box ? row.GetVisualDescendants().OfType<CheckBox>().First() : row.GetVisualDescendants().OfType<TextBlock>().First(t => t.Text == name));
                await Wait(w.Showing);
                Assert.Equal(name, Find<TextBlock>(w, "ShipTitle").Text);
                Assert.Equal(8, Find<PicturePane>(w, "Pictures").Count);
                Assert.NotEmpty(Find<ListBox>(w, "Details").Items);
                Assert.NotEmpty(Find<ListBox>(w, "Parts").Items);
                Assert.Equal(box, w.Rows.First(r => r.Name == name).Checked);
            }
        }
        finally { w.Close(); }
    }

    [AvaloniaFact]
    public async Task The_newest_ship_shows_as_soon_as_saves_are_open()
    {
        var w = Window();
        try
        {
            await Wait(w.OpenAsync([Save("Save11_AA.sfs")]));
            await Wait(w.Showing);
            Assert.Equal("Star Runner", Find<TextBlock>(w, "ShipTitle").Text);
            Assert.Equal(8, Find<PicturePane>(w, "Pictures").Count);
        }
        finally { w.Close(); }
    }

    [AvaloniaFact]
    public async Task Builds_a_mod_from_checked_ships_and_a_new_ship_can_be_renamed()
    {
        Save("Save11_AA.sfs"); Save("Save12_AA.sfs", ship: "Second");
        var w = Window();
        try
        {
            await Wait(w.OpenAsync([At("saves")]));
            foreach (var r in w.Rows.Where(r => r.Entry.Newest.Mine)) r.Checked = true;
            var open = w.NewModAsync();
            for (int i = 0; i < 1000 && w.ModOpen == null; i++) { Dispatcher.UIThread.RunJobs(); await Task.Delay(10); }
            var m = w.ModOpen!;
            m.ModName.Text = "My Ships"; m.Author.Text = "Me"; m.Prefix.Text = "MYS"; m.Folder.Text = At("mod");
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("MyShips.esm", m.Plugin.Text);
            var name = m.GetVisualDescendants().OfType<TextBox>().First(t => t.Text == "Second");
            name.Text = "Third";
            Dispatcher.UIThread.RunJobs();
            m.Build.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Wait(m.Doing);
            Assert.True(m.Built?.Ok == true, m.Result.Text);
            Assert.False(m.Plugin.IsEnabled);   // settled by the first build
            Assert.False(m.Folder.IsEnabled || m.Browse.IsEnabled);   // another folder would only be shown, not used
            Assert.Contains("Third.ship.json", ModProject.Load(At("mod")).Ships.Select(s => s.File));

            // a ship is taken out: the build asks first, and "Cancel" builds nothing
            string? asked = null;
            m.Ask = (_, text, _) => { asked = text; return Task.FromResult(false); };
            m.GetVisualDescendants().OfType<Button>().First(b => Avalonia.Automation.AutomationProperties.GetName(b) == "Remove Third").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            m.Build.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Wait(m.Doing);
            Assert.Contains("Third", asked);
            Assert.Null(m.Built);
            m.Close();
            await Wait(open);
            NothingPrivateIn(At("mod"));
        }
        finally { w.Close(); }
    }

    /// <summary>A mod with Star Runner, designed by somebody who allowed it, and saves with other ships in the window.</summary>
    async Task<(MainWindow, Task, ModWindow)> AddToAMod(params string[] saves)
    {
        var old = SaveLibrary.Open([Save("Save11_AA.sfs")]).Ships.First(s => s.Newest.Mine).Newest;
        new ModProject { Name = "My Ships", Author = "Me", Plugin = "MyShips.esm", Prefix = "MYS", For = ModTarget.Nexus }.Create(At("mod"), [(ShipDesign.Open(old), "Another Person", true)]);
        var w = Window();
        await Wait(w.OpenAsync([.. saves]));
        foreach (var r in w.Rows.Where(r => r.Entry.Newest.Mine)) r.Checked = true;
        var open = w.OpenProjectAsync(At("mod"), add: true);
        for (int i = 0; i < 1000 && w.ModOpen == null && !open.IsCompleted; i++) { Dispatcher.UIThread.RunJobs(); await Task.Delay(10); }
        Assert.True(w.ModOpen != null, Message(w));
        w.ModOpen!.AskToClose = () => Task.FromResult<int?>(1);
        Dispatcher.UIThread.RunJobs();
        return (w, open, w.ModOpen!);
    }

    static void Rename(ModWindow m, string from, string to)
    {
        m.GetVisualDescendants().OfType<TextBox>().First(t => t.Text == from).Text = to;
        Dispatcher.UIThread.RunJobs();
    }

    static List<string> Notes(ModWindow m) => [.. m.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsVisible && t.Text?.Contains("takes the place") == true).Select(t => t.Text!)];

    static void Click(Button b) => b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    static void Click(MenuItem m) => m.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));

    static Button Remove(ModWindow m, string what) => m.GetVisualDescendants().OfType<Button>().First(b => Avalonia.Automation.AutomationProperties.GetName(b) == "Remove " + what);

    /// <summary>The mod's ships as saved: file, designer, permission, and where the second part is, which tells the designs apart.</summary>
    List<(string File, string Designer, bool Permission, float At)> Saved() =>
        [.. ModProject.Load(At("mod")).Ships.Select(s => (s.File[..^10], s.Designer, s.Permission, ShipDesign.Load(At("mod", "ships", s.File)).Parts[1].Position[1]))];

    [AvaloniaTheory]
    [InlineData("Star Runner", 1)]     // the same ship again
    [InlineData("Second Runner", 0)]   // both are kept, and the new one has its own designer
    [InlineData("star runner ", 1)]
    public async Task A_new_design_takes_a_place_only_with_that_name_and_says_so(string name, int notes)
    {
        var (w, open, m) = await AddToAMod(Save("Save12_AA.sfs", move: 2));
        try
        {
            Assert.Contains("the Star Runner that the mod has", Assert.Single(Notes(m)));
            Rename(m, "Star Runner", name);
            Assert.Equal(notes, Notes(m).Count);
            Click(m.Save);
            await Wait(m.Doing);
            Assert.Equal(notes == 1 ? [("Star Runner", "Another Person", true, 10f)] : [("Star Runner", "Another Person", true, 8f), (name, "", false, 10f)], Saved());
            m.Close();
            await Wait(open);
        }
        finally { w.Close(); }
    }

    [AvaloniaFact]
    public async Task Two_new_ships_of_one_name_both_say_whose_place_they_take_and_one_must_get_another()
    {
        File.WriteAllText(At("twin.ship.json"), MadeUpGame.Ship.Replace("Test Runner", "Star Runner"));
        var (w, open, m) = await AddToAMod(Save("Save12_AA.sfs", move: 2), At("twin.ship.json"));
        try
        {
            Assert.Equal(2, Notes(m).Count);
            Click(m.Save);
            await Wait(m.Doing);
            Assert.Contains("Give one of them another name", m.Result.Text);
            Rename(m, "Star Runner", "Second Runner");
            Assert.Single(Notes(m));   // the other one still says so
            m.Close();
            await Wait(open);
            Assert.Equal([("Star Runner", "Another Person", true, 8f)], Saved());
        }
        finally { w.Close(); }
    }

    [AvaloniaFact]
    public async Task A_new_ship_that_gets_the_name_of_the_mods_ship_says_so()
    {
        var (w, open, m) = await AddToAMod(Save("Save12_AA.sfs", ship: "Other", move: 2));
        try
        {
            Assert.Empty(Notes(m));
            Rename(m, "Other", "Star Runner");
            Assert.Contains("designed by Another Person", Assert.Single(Notes(m)));
            Rename(m, "Another Person", "Third Person");   // the designer of the mod's ship
            Assert.Contains("designed by Third Person", Assert.Single(Notes(m)));
            Click(m.Save);
            await Wait(m.Doing);
            Assert.Equal([("Star Runner", "Third Person", true, 10f)], Saved());
            m.Close();
            await Wait(open);
        }
        finally { w.Close(); }
    }

    [AvaloniaTheory]
    [InlineData("", "", "Another Person", true)]                  // as the note says
    [InlineData("unknown", "unknown", "unknown", false)]          // a ship of somebody else still asks
    [InlineData("Sam", "", "Another Person", true)]               // named, ticked and emptied: the hidden tick doesn't count
    [InlineData("Sam", "Sam", "Sam", true)]
    public async Task A_new_design_takes_over_a_designer_only_when_it_has_none(string typed, string then, string designer, bool permission)
    {
        var (w, open, m) = await AddToAMod(Save("Save12_AA.sfs", move: 2));
        try
        {
            var box = m.GetVisualDescendants().OfType<TextBox>().Last(t => Avalonia.Automation.AutomationProperties.GetName(t) == "Designer of Star Runner");
            box.Text = typed;
            Dispatcher.UIThread.RunJobs();
            if (typed == "Sam") m.GetVisualDescendants().OfType<CheckBox>().Last(c => c.IsVisible && c.Content is "I have their permission").IsChecked = true;
            box.Text = then;
            Dispatcher.UIThread.RunJobs();
            Click(m.Save);
            await Wait(m.Doing);
            Assert.Equal([("Star Runner", designer, permission, 10f)], Saved());
            m.Close();
            await Wait(open);
        }
        finally { w.Close(); }
    }

    [AvaloniaFact]
    public async Task A_project_made_by_hand_with_a_ship_of_somebody_else_asks_and_changes_no_file()
    {
        var other = SaveLibrary.Open([Save("Save11_AA.sfs")]).Ships.First(s => !s.Newest.Mine).Newest;
        Directory.CreateDirectory(At("mod", "ships"));
        File.WriteAllBytes(At("mod", "ships", "Theirs.ship.json"), ShipDesign.Open(other).Bytes);
        File.WriteAllText(At("mod", "MyShips.shipmod.json"), """{ "shipMod": 1, "for": "Nexus", "name": "My Ships", "author": "Me", "plugin": "MyShips.esm", "prefix": "MYS", "ships": [{ "file": "Theirs.ship.json", "designer": "" }] }""");
        var before = File.ReadAllBytes(At("mod", "ships", "Theirs.ship.json"));
        var w = Window();
        try
        {
            var open = w.OpenProjectAsync(At("mod"), add: false);
            for (int i = 0; i < 1000 && w.ModOpen == null && !open.IsCompleted; i++) { Dispatcher.UIThread.RunJobs(); await Task.Delay(10); }
            var m = w.ModOpen!;
            Click(m.Build);
            await Wait(m.Doing);
            Assert.Null(m.Built);
            Assert.Contains("not built yet", m.Result.Text);
            Assert.Equal(before, File.ReadAllBytes(At("mod", "ships", "Theirs.ship.json")));
            m.Close();
            await Wait(open);
        }
        finally { w.Close(); }
    }

    [AvaloniaFact]
    public async Task A_second_save_after_one_that_failed_still_replaces_the_ship()
    {
        var (w, open, m) = await AddToAMod(Save("Save12_AA.sfs", move: 2));
        try
        {
            var project = At("mod", "MyShips.shipmod.json");
            var text = File.ReadAllBytes(project);
            File.Delete(project);
            Directory.CreateDirectory(At("mod", "MyShips.shipmod.json", "in the way"));   // so the project file can't be written
            Click(m.Save);
            await Wait(m.Doing);
            Assert.DoesNotContain("Saved in", m.Result.Text);
            Directory.Delete(project, true);
            File.WriteAllBytes(project, text);
            Click(m.Save);
            await Wait(m.Doing);
            Assert.Equal([("Star Runner", "Another Person", true, 10f)], Saved());
            m.Close();
            await Wait(open);
        }
        finally { w.Close(); }
    }

    [AvaloniaTheory]
    [InlineData("new Star Runner", "Star Runner", "Another Person", 8f)]
    [InlineData("Star Runner", "Star Runner (2)", "", 10f)]
    public async Task Remove_takes_out_the_ship_that_it_is_beside(string which, string file, string designer, float at)
    {
        var (w, open, m) = await AddToAMod(Save("Save12_AA.sfs", move: 2));
        try
        {
            Click(Remove(m, which));
            Dispatcher.UIThread.RunJobs();
            Assert.Empty(Notes(m));
            Click(m.Save);
            await Wait(m.Doing);
            Assert.Equal([(file, designer, designer != "", at)], Saved());
            m.Close();
            await Wait(open);
        }
        finally { w.Close(); }
    }

    [AvaloniaFact]
    public async Task Says_why_when_there_is_no_game_and_still_lists_the_ships()
    {
        var w = Window();
        w.GameOpener = _ => throw new UserError("The game's Data folder wasn't found.");
        try
        {
            await Wait(w.OpenAsync([Save("Save11_AA.sfs")]));
            Find<ListBox>(w, "Ships").SelectedIndex = 0;
            Dispatcher.UIThread.RunJobs();
            await Wait(w.Showing);
            var shown = Message(w) + Find<PicturePane>(w, "Pictures").Line.Text;
            Assert.Contains("Data folder wasn't found", shown);
        }
        finally { w.Close(); }
    }

    [AvaloniaFact]
    public void The_theme_and_the_widths_come_back_after_a_restart()
    {
        var w = Window();
        Assert.True(Find<MenuItem>(w, "DarkTheme").IsChecked);   // the default
        Find<MenuItem>(w, "DarkTheme").IsChecked = false;
        w.Close();
        w = Window();
        Assert.False(Find<MenuItem>(w, "DarkTheme").IsChecked);
        w.Close();
    }

    [AvaloniaTheory]
    [InlineData(1920, 1000, 40)]   // a screen of 1920 by 1080 without the taskbar and the title bar, at 100%
    [InlineData(1536, 784, 32)]    // the same screen at 125%
    public async Task The_list_shows_many_ships_at_once(int width, int height, int rows)
    {
        if (!OperatingSystem.IsWindows()) return;   // the numbers are for Windows' own font
        Directory.CreateDirectory(At("many"));
        for (int i = 0; i < 60; i++) File.WriteAllText(At("many", $"{i}.ship.json"), MadeUpGame.Ship.Replace("Test Runner", $"Runner {i}"));
        var w = Window();
        try
        {
            (w.Width, w.Height) = (width, height);
            await Wait(w.OpenAsync([At("many")]));
            await Wait(w.Showing);
            var list = Find<ListBox>(w, "Ships");
            list.ScrollIntoView(0);
            w.UpdateLayout();
            int whole = list.GetVisualDescendants().OfType<ListBoxItem>().Count(r => r.TranslatePoint(new(0, 0), list) is { Y: >= 0 } top && top.Y + r.Bounds.Height <= list.Bounds.Height);
            Assert.True(whole >= rows, $"{whole} rows");
        }
        finally { w.Close(); }
    }

    [AvaloniaFact]
    public async Task The_movie_waits_behind_a_box_until_it_is_drawn()
    {
        var w = Window();
        try
        {
            await Wait(w.OpenAsync([Save("Save11_AA.sfs")]));
            await Wait(w.Showing);
            var pane = Find<PicturePane>(w, "Pictures");
            pane.Pick("movie");
            for (int i = 0; i < 1000 && pane.Frames < 5; i++) { Dispatcher.UIThread.RunJobs(); await Task.Delay(10); }
            Assert.True(pane.Frames >= 5, pane.Line.Text);
            var image = pane.GetVisualDescendants().OfType<Image>().Last(i => i.Source != null && i.FindAncestorOfType<ListBox>() == null);
            string Said() => string.Join(" ", pane.Rendering.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text));
            Assert.True(pane.Rendering.IsVisible);
            Assert.Contains("Rendering the movie", Said());
            Assert.Contains("of 600", Said());
            var still = image.Source;
            int before = pane.Frames;
            await Until(() => pane.Frames >= before + 5);
            Assert.Same(still, image.Source);   // nothing plays yet
            pane.Pick("sheet");
            Assert.False(pane.Rendering.IsVisible);
            await Wait(pane.Drawing);
            Assert.Contains("Drawn from the game's models", pane.Line.Text);
            int then = pane.Frames;
            await Task.Delay(100);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(then, pane.Frames);

            pane.Pick("movie");
            await Wait(pane.Drawing);
            await Until(() => !pane.Rendering.IsVisible);
            Assert.Equal(600, pane.Frames);
            still = image.Source;
            await Until(() => image.Source != still, 200);
            Assert.NotSame(still, image.Source);   // it plays
            pane.Pick("sheet");
            pane.Pick("movie");
            Assert.False(pane.Rendering.IsVisible);   // it is drawn once for each ship
        }
        finally { w.Close(); }
    }

    [AvaloniaFact]
    public async Task Closing_the_window_leaves_no_part_of_a_movie()
    {
        if (!DrawingTests.CanWriteMovies) return;
        var w = Window();
        await Wait(w.OpenAsync([Save("Save11_AA.sfs")]));
        await Wait(w.Showing);
        var saving = w.SaveMovieAsync(At("movie"));
        for (int i = 0; i < 1000 && !(Directory.Exists(At("movie")) && Directory.GetFiles(At("movie")).Length > 0); i++) { Dispatcher.UIThread.RunJobs(); await Task.Delay(5); }
        Assert.NotEmpty(Directory.GetFiles(At("movie")));
        w.Close();
        Assert.Empty(Directory.GetFiles(At("movie")));
        await Wait(saving);
    }

    /// <summary>The gray of quieter text, where the window draws it.</summary>
    [AvaloniaTheory]
    [InlineData(true, "#9C9C9C")]
    [InlineData(false, "#454545")]
    public void Quieter_text_can_be_read_in_both_themes(bool dark, string gray)
    {
        var w = Window();
        w.RequestedThemeVariant = dark ? Avalonia.Styling.ThemeVariant.Dark : Avalonia.Styling.ThemeVariant.Light;
        Dispatcher.UIThread.RunJobs();
        w.UpdateLayout();
        static Avalonia.Media.Color? Of(Avalonia.Media.IBrush? b) => (b as Avalonia.Media.ISolidColorBrush)?.Color;
        var want = Avalonia.Media.Color.Parse(gray);
        var hint = Find<TextBox>(w, "FilterBox").GetVisualDescendants().OfType<TextBlock>().First(t => t.Name == "PART_Placeholder");
        Assert.Equal(1, hint.Opacity);
        Assert.Equal(want, Of(hint.Foreground));
        Assert.Equal(want, Of(Find<TextBlock>(w, "Status").Foreground));
        Assert.Equal(want, Of(Find<TabItem>(w, "DeckTab").Foreground));
        w.Close();
    }

    // ---- colors: every text has at least 4.5 to 1 on what it stands on, and every mark 3 to 1 ----

    static Avalonia.Media.Color Over(Avalonia.Media.Color top, double opacity, Avalonia.Media.Color under)
    {
        double a = top.A / 255.0 * opacity;
        byte Mix(byte t, byte u) => (byte)Math.Round(t * a + u * (1 - a));
        return Avalonia.Media.Color.FromRgb(Mix(top.R, under.R), Mix(top.G, under.G), Mix(top.B, under.B));
    }

    static double Contrast(Avalonia.Media.Color a, Avalonia.Media.Color b)
    {
        static double Part(byte v) => v / 255.0 is var x && x <= 0.03928 ? x / 12.92 : Math.Pow((x + 0.055) / 1.055, 2.4);
        static double Light(Avalonia.Media.Color c) => 0.2126 * Part(c.R) + 0.7152 * Part(c.G) + 0.0722 * Part(c.B);
        return (Math.Max(Light(a), Light(b)) + 0.05) / (Math.Min(Light(a), Light(b)) + 0.05);
    }

    /// <summary>What is painted behind a part, from the window up.</summary>
    static Avalonia.Media.Color Behind(Avalonia.Visual part)
    {
        var back = Avalonia.Media.Colors.Black;
        foreach (var under in part.GetVisualAncestors().Reverse().Append(part))
        {
            var brush = under switch { Border b => b.Background, Panel p => p.Background, Avalonia.Controls.Presenters.ContentPresenter c => c.Background, Avalonia.Controls.Window w => w.Background, TextBlock t => t.Background, _ => null };
            if (brush is Avalonia.Media.ISolidColorBrush solid) back = Over(solid.Color, solid.Opacity, back);
        }
        return back;
    }

    static void Readable(Avalonia.Controls.Window w, string where, int atLeast)
    {
        w.UpdateLayout();
        int found = 0;
        var dim = new List<string>();
        foreach (var t in w.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible && t.IsEffectivelyEnabled))
        {
            var text = t.Inlines is { Count: > 0 } runs ? runs.Text : t.Text;
            if (string.IsNullOrWhiteSpace(text)) continue;
            found++;
            var back = Behind(t);
            foreach (var brush in (t.Inlines?.Select(r => r.Foreground) ?? []).Prepend(t.Foreground).OfType<Avalonia.Media.ISolidColorBrush>().Distinct())
                if (Contrast(Over(brush.Color, brush.Opacity * t.Opacity, back), back) is var c && c < (t is Mark ? 3 : 4.5)) dim.Add($"'{text}' {brush.Color} on {back}: {c:0.00}");
        }
        Assert.True(found >= atLeast, $"{where}: only {found} texts");
        Assert.True(dim.Count == 0, $"{where}: {string.Join("\n", dim)}");
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Every_text_can_be_read_on_its_color(bool dark)
    {
        var w = Window();
        try
        {
            Find<MenuItem>(w, "DarkTheme").IsChecked = dark;
            await Wait(w.OpenAsync([Save("Save11_AA.sfs")]));
            await Wait(w.Showing);
            var tabs = Find<TabControl>(w, "Tabs");
            for (int tab = 0; tab < tabs.ItemCount; tab++)
            {
                tabs.SelectedIndex = tab;
                Dispatcher.UIThread.RunJobs();
                await Wait(w.Showing);
                Readable(w, $"tab {tab}", 20);
                if ((tabs.SelectedContent as Control)?.GetSelfAndVisualDescendants().OfType<ListBox>().FirstOrDefault(l => l.Items.Any(i => i is FactLine or PartLine)) is not { } lines) continue;
                lines.SelectedIndex = lines.Items.Select((l, i) => (l, i)).First(l => l.l is FactLine or PartLine).i;
                Dispatcher.UIThread.RunJobs();
                await Wait(w.Showing);
                Readable(w, $"tab {tab} with a selected line", 20);
            }
            // each area has its own color, and the selected row isn't the color of the strip above it
            Avalonia.Media.Color Strip(Control part) => part.TryFindResource("Strip", w.ActualThemeVariant, out var s) ? ((Avalonia.Media.ISolidColorBrush)s!).Color : default;
            var ships = Find<ListBox>(w, "Ships");
            Assert.Equal(3, new[] { Strip(ships), Strip(tabs), Strip(Find<PicturePane>(w, "Pictures").GetVisualDescendants().OfType<ListBox>().First()) }.Distinct().Count());
            var row = Behind(ships.GetVisualDescendants().OfType<ListBoxItem>().First(i => i.IsSelected).GetVisualDescendants().OfType<TextBlock>().First());
            Assert.True(Contrast(row, Strip(ships)) > 1.25, $"{row} on {Strip(ships)}");
            foreach (var other in new Avalonia.Controls.Window[] { new TextWindow("About", MainWindow.About("settings.json", "logs"), w.RequestedThemeVariant, _ => { }), new TextWindow("Credits", MainWindow.Credits, w.RequestedThemeVariant, _ => { }), new AskWindow("Ask", "Really?", w.RequestedThemeVariant, "Yes") })
            {
                other.Show();
                Dispatcher.UIThread.RunJobs();
                Readable(other, other.Title!, 2);
                other.Close();
            }
        }
        finally { w.Close(); }
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Exit_is_the_last_line_of_File_and_closes_the_window_also_while_work_runs(bool key)
    {
        var w = Window();
        bool closed = false;
        w.Closed += (_, _) => closed = true;
        var lines = Find<MenuItem>(w, "FileMenu").Items.OfType<MenuItem>().ToList();
        Assert.All(lines.SkipLast(1), l => Assert.StartsWith("Open ", (string)l.Header!));
        Assert.Equal("E_xit", lines[^1].Header);
        var hold = new TaskCompletionSource();
        var work = w.WorkAsync("Working", _ => hold.Task);
        Assert.Equal([false, false, false, false, true], lines.Select(l => l.IsEnabled));
        if (key) w.KeyPress(Avalonia.Input.Key.Q, Avalonia.Input.RawInputModifiers.Control, Avalonia.Input.PhysicalKey.Q, "q");
        else Click(lines[^1]);
        Assert.True(closed);
        hold.SetResult();
        await Wait(work);
        Assert.All(lines, l => Assert.True(l.IsEnabled));
    }

    [AvaloniaTheory]
    [InlineData("OpenAbout", "Watch Richard Presents Starfield Essentials")]
    [InlineData("OpenCredits", "Public Modding Tools")]
    [InlineData("OpenHelp", "1.16.236")]
    public void A_help_text_opens_in_a_window_of_its_own_and_closes(string item, string says)
    {
        var w = Window();
        Click(Find<MenuItem>(w, item));
        var open = w.TextOpen!;
        Assert.Equal((true, WindowStartupLocation.CenterOwner), (open.IsVisible, open.WindowStartupLocation));
        Assert.Contains(says, open.Words.Inlines!.Text);
        Assert.False(Find<Control>(w, "Messages").IsVisible);   // not at the top of the main window
        Click(open.Ok);
        Assert.Null(w.TextOpen);
        w.KeyPress(Avalonia.Input.Key.F1, Avalonia.Input.RawInputModifiers.None, Avalonia.Input.PhysicalKey.F1, null);
        Assert.Equal("Help", w.TextOpen!.Title);
        w.Close();
    }

    [AvaloniaFact]
    public void A_click_on_an_address_opens_it_and_a_drag_over_it_does_not()
    {
        var w = Window();
        var opened = new List<string>();
        w.Launch = what => { opened.Add(what); return Task.FromResult(true); };
        Click(Find<MenuItem>(w, "OpenCredits"));
        var open = w.TextOpen!;
        open.UpdateLayout();
        const string address = "https://taosecurity.github.io/#tools";
        var line = open.Words.TextLayout.HitTestTextRange(open.Words.Inlines!.Text!.ReplaceLineEndings("\n").IndexOf(address, StringComparison.Ordinal), address.Length).First();
        Avalonia.Point At(double part) => open.Words.TranslatePoint(new(line.X + part * line.Width, line.Center.Y), open)!.Value;
        void Mouse(double down, double up)
        {
            open.MouseMove(At(down));
            open.MouseDown(At(down), Avalonia.Input.MouseButton.Left);
            open.MouseMove(At(up), Avalonia.Input.RawInputModifiers.LeftMouseButton);
            open.MouseUp(At(up), Avalonia.Input.MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
        }
        Mouse(0.2, 0.8);
        Assert.Empty(opened);
        Mouse(0.5, 0.5);
        Assert.Equal([address], opened);
        Assert.True(open.MaxHeight < w.Screens.Primary!.Bounds.Height);   // OK stays on the screen
        w.Close();
    }

    [Fact]
    public void The_window_leaves_the_folder_it_was_started_in()
    {
        var was = Environment.CurrentDirectory;
        try
        {
            Environment.CurrentDirectory = Dir;
            Assert.Equal([Path.GetFullPath("My.sfs")], Program.NamedFrom(["My.sfs"], AppContext.BaseDirectory));
            Assert.Equal(AppContext.BaseDirectory.TrimEnd('\\', '/'), Environment.CurrentDirectory.TrimEnd('\\', '/'));
        }
        finally { Environment.CurrentDirectory = was; }
    }

    [Fact]
    public void Read_Me_is_beside_the_program_or_on_Linux_where_install_sh_puts_it()
    {
        var program = Directory.CreateDirectory(At("program")).FullName;
        var data = Directory.CreateDirectory(Path.Combine(At("data"), "sf-ship-export")).FullName;
        string? Env(string name) => name == "XDG_DATA_HOME" ? At("data") : null;
        var beside = Path.Combine(program, "README.html");
        string Found(bool windows) => Path.GetFullPath(ShipExport.Core.Platform.AppPaths.ReadMe(program, windows, Env));
        Assert.Equal(beside, Found(windows: false));   // neither is there
        File.WriteAllText(Path.Combine(data, "README.html"), "installed");
        Assert.Equal(Path.Combine(data, "README.html"), Found(windows: false));
        Assert.Equal(beside, Found(windows: true));
        File.WriteAllText(beside, "beside");
        Assert.Equal(beside, Found(windows: false));
    }

    [AvaloniaFact]
    public void The_Help_menu_has_SF_Content_Explorers_lines_and_opens_the_files()
    {
        var w = Window();
        Assert.Equal(["_Help", "_Read Me", "Open the _log file", "Open the _settings folder", "-", "_Credits", "_About SF Ship Export"],
            Find<MenuItem>(w, "HelpMenu").Items.Select(i => i is MenuItem m ? (string)m.Header! : "-"));
        var opened = new List<string>();
        bool works = true;
        w.Launch = what => { opened.Add(what); return Task.FromResult(works); };
        void Choose(string item) => Click(Find<MenuItem>(w, item));
        Assert.Equal(Path.GetDirectoryName(Environment.ProcessPath), Path.GetDirectoryName(w.ReadMe));   // the program's own folder
        w.ReadMe = At("README.html");
        Choose("OpenLogFile");
        Assert.Equal([Log.FilePath!], opened);
        opened.Clear();
        Choose("OpenReadMe");
        Assert.Empty(opened);   // it isn't there
        Assert.StartsWith("README.html isn't in the program's folder.", Message(w));
        Find<Control>(w, "Messages").IsVisible = false;
        File.WriteAllText(w.ReadMe, "made up");
        foreach (var item in new[] { "OpenReadMe", "OpenSettingsFolder" }) Choose(item);
        Assert.Equal([w.ReadMe, Path.GetDirectoryName(new SettingsStore(Paths, Log).FilePath)!], opened);
        Assert.False(Find<Control>(w, "Messages").IsVisible);
        works = false;   // no program for it
        Choose("OpenSettingsFolder");
        Assert.Equal($"The system couldn't open {opened[1]}. Open it yourself.", Message(w));
        w.Close();
    }

    [AvaloniaTheory]
    [InlineData(null, true, "")]
    [InlineData(1, false, "")]
    [InlineData(0, false, "Changed")]
    public async Task A_mod_window_with_changes_asks_before_it_closes(int? answer, bool stays, string description)
    {
        var (w, open, m) = await AddToAMod(Save("Save12_AA.sfs", ship: "Other"));
        try
        {
            int asked = 0;
            m.AskToClose = () => { asked++; return Task.FromResult(answer); };
            m.Description.Text = "Changed";
            m.Close();
            await Wait(m.Doing);
            Assert.Equal((1, stays), (asked, w.ModOpen != null));
            Assert.Equal(description, ModProject.Load(At("mod")).Description);
            m.AskToClose = () => Task.FromResult<int?>(1);
            if (stays) m.Close();
            await Wait(open);
        }
        finally { w.Close(); }
    }

    [AvaloniaFact]
    public async Task A_mod_window_asks_only_when_something_would_be_lost()
    {
        var (w, open, m) = await AddToAMod(Save("Save12_AA.sfs", ship: "Other"));
        try
        {
            int asked = 0;
            m.AskToClose = () => { asked++; return Task.FromResult<int?>(0); };
            var name = m.ModName.Text;
            m.ModName.Text = "";   // can't be saved
            m.Close();
            await Wait(m.Doing);
            Assert.NotNull(w.ModOpen);
            Assert.Contains("Not saved yet", m.Result.Text);
            m.ModName.Text = name;
            Click(m.Save);
            await Wait(m.Doing);
            m.Close();
            await Wait(open);
            Assert.Equal(1, asked);

            // a new ship that was added to a project is a change by itself
            open = w.OpenProjectAsync(At("mod"), add: true);
            for (int i = 0; i < 1000 && w.ModOpen == null; i++) { Dispatcher.UIThread.RunJobs(); await Task.Delay(10); }
            m = w.ModOpen!;
            m.AskToClose = () => { asked++; return Task.FromResult<int?>(1); };
            m.Close();
            await Wait(open);
            Assert.Equal(2, asked);

            // and an opened project that nobody touched isn't
            open = w.OpenProjectAsync(At("mod"), add: false);
            for (int i = 0; i < 1000 && w.ModOpen == null; i++) { Dispatcher.UIThread.RunJobs(); await Task.Delay(10); }
            m = w.ModOpen!;
            m.AskToClose = () => { asked++; return Task.FromResult<int?>(1); };
            m.Close();
            await Wait(open);
            Assert.Equal(2, asked);
        }
        finally { w.Close(); }
    }

    [AvaloniaFact]
    public async Task A_project_whose_ship_file_is_gone_opens_and_says_so()
    {
        var (w, open, m) = await AddToAMod(Save("Save12_AA.sfs", ship: "Other"));
        try
        {
            m.Close();
            await Wait(open);
            File.Delete(At("mod", "ships", "Star Runner.ship.json"));
            open = w.OpenProjectAsync(At("mod"), add: false);
            for (int i = 0; i < 1000 && w.ModOpen == null && !open.IsCompleted; i++) { Dispatcher.UIThread.RunJobs(); await Task.Delay(10); }
            m = w.ModOpen!;
            Dispatcher.UIThread.RunJobs();
            Assert.Contains(m.GetVisualDescendants().OfType<TextBlock>(), t => t.Text?.Contains("Star Runner.ship.json isn't in") == true);
            Assert.Contains(m.GetVisualDescendants().OfType<Mark>(), t => t.Text == "\u2715" && t.IsEffectivelyVisible);
            m.Close();
            await Wait(open);
        }
        finally { w.Close(); }
    }
}
