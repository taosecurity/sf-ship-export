using System.Globalization;
using Avalonia.Controls;
using ShipExport.Core;
using ShipExport.Core.Drawing;
using SfModCheck;

namespace ShipExport.App;

// The ship that is picked in the list: its details at once, its pictures as they are drawn, its deck plans when their tab is open.
internal sealed partial class MainWindow
{
    private CancellationTokenSource _shipCancel = new();
    private ShipDesign? _design;
    private ShipFacts? _facts;
    private bool _showingLayouts;

    private void SetUpShip()
    {
        foreach (var pane in new[] { Pictures, Decks }) pane.Explain = Explain;
        Pictures.Movie = ReadMovieAsync;
        Pictures.Clear(Start);
        Decks.Clear(Start);
        Details.ItemsSource = Parts.ItemsSource = new object[] { new NoteLine(Start) };
        Ships.SelectionChanged += (_, _) => PickShip(Ships.SelectedItem as ShipRow);
        // a click on a ship's box shows the ship too, as one on its name does
        Ships.AddHandler(Button.ClickEvent, (_, e) => { if (e.Source is CheckBox { DataContext: ShipRow row }) Ships.SelectedItem = row; });
        Layouts.SelectionChanged += (_, _) =>
        {
            if (_showingLayouts || Ships.SelectedItem is not ShipRow row || Layouts.SelectedIndex < 0 || Layouts.SelectedIndex == row.Layout) return;
            row.Pick(Layouts.SelectedIndex);
            Showing = ShowShipAsync(row);
        };
        Tabs.SelectionChanged += (_, e) =>
        {
            if (e.Source == Tabs && DeckTab.IsSelected && _design != null && Decks.Set == null) Showing = ShowDecksAsync(_design, _facts!, _shipCancel.Token);
        };
    }

    private const string Start = "File, Open my saves, lists the ships in the game's save folder. Click a ship there to see it, and check the ones that you want to export.";

    /// <summary>Reads the models of the shown ship, for its movie.</summary>
    private Task<ShipMovie> ReadMovieAsync(CancellationToken cancel)
    {
        var (design, facts) = (_design!, _facts!);
        return WithGameAsync(game => ShipMovie.Of(design, game, facts, cancel), cancel);
    }

    private const string PickOne = "Click a ship in the list to see it.";
    private ShipRow? _shown;

    private void PickShip(ShipRow? row)
    {
        if (row == _shown) return;
        _shown = row;
        _showingLayouts = true;
        Layouts.ItemsSource = row?.Entry.Versions.Select((v, i) => string.Create(CultureInfo.InvariantCulture,
            $"{(i == 0 ? "Newest layout" : $"Older layout {i}")}: {v.Newest.Parts} parts, last seen {ShipRow.Date(v.Newest)}, in {v.Saves.Count} save(s)")).ToList();
        Layouts.SelectedIndex = row?.Layout ?? -1;
        Layouts.IsVisible = row?.Entry.Versions.Count > 1;
        _showingLayouts = false;
        Showing = ShowShipAsync(row);
    }

    private async Task ShowShipAsync(ShipRow? row)
    {
        _shipCancel.Cancel();
        var cancel = (_shipCancel = new()).Token;
        _design = null;
        Details.ItemsSource = Parts.ItemsSource = null;
        ShipSource.IsVisible = row != null;
        ShipTitle.Text = row?.Name ?? PickOne;
        if (row == null) { Pictures.Clear(PickOne); Decks.Clear(PickOne); return; }
        var from = row.Chosen;
        ShipSource.Text = SafeText.OneLine($"{(from.IsFile ? "From" : $"{from.Character}'s ship, from")} {Path.GetFileName(from.File)}, {ShipRow.Date(from)}");
        if (from.Problem is { } why)
        {
            Pictures.Clear(why);
            Decks.Clear(why);
            Details.ItemsSource = new object[] { new NoteLine(why) };
            return;
        }
        Pictures.Clear("Reading the ship...");
        Decks.Clear("Reading the ship...");
        try
        {
            var (design, facts, parts) = await WithGameAsync(game =>
            {
                var d = ShipDesign.Open(from, game);
                cancel.ThrowIfCancellationRequested();
                return (d, new ShipFacts(d, game), PartLines(d, game));
            }, cancel);
            if (_closed || cancel.IsCancellationRequested) return;
            (_design, _facts) = (design, facts);
            ShipTitle.Text = SafeText.OneLine(design.Name + (design.Designer is { } by ? $", designed by {by}" : ""));
            Details.ItemsSource = DetailLines(facts);
            Parts.ItemsSource = parts;
            Decks.Clear("");
            if (DeckTab.IsSelected) await ShowDecksAsync(design, facts, cancel);
            await DrawAsync(Pictures, design, facts, decks: false, cancel);
        }
        catch (OperationCanceledException) { }   // another ship was picked
        catch (Exception e)
        {
            if (_closed || cancel.IsCancellationRequested) return;
            var text = Explain(e);
            Pictures.Clear(text);
            Decks.Clear(text);
            Details.ItemsSource = new object[] { new NoteLine(text) };
        }
    }

    private Task ShowDecksAsync(ShipDesign design, ShipFacts facts, CancellationToken cancel) => DrawAsync(Decks, design, facts, decks: true, cancel);

    private async Task DrawAsync(PicturePane pane, ShipDesign design, ShipFacts facts, bool decks, CancellationToken cancel)
    {
        pane.Clear(decks ? "Drawing the deck plans..." : "Drawing the ship...");
        try
        {
            var progress = new Progress<NamedPicture>(p => { if (!cancel.IsCancellationRequested && pane.Set == null) pane.Add(p); });
            var set = await WithGameAsync(game =>
            {
                var key = ShipPictures.CacheKey(design, game, facts, ShipPictures.DefaultSize, decks);
                if (_pictures.Read(key) is { } kept) return kept;
                var drawn = decks ? ShipPictures.Decks(design, game, cancel: cancel) : ShipPictures.Outside(design, game, facts, progress: progress, cancel: cancel);
                _pictures.Write(key, drawn);
                return drawn;
            }, cancel);
            if (_closed || cancel.IsCancellationRequested) return;
            pane.Finish(set, string.Join(" ", new[] { decks ? "" : set.Size.Replace("   ", ", ") + ".", set.Pictures.Count > 0 ? ShipPictures.Drawn : "" }.Concat(set.Notes).Where(s => s.Length > 1)));
        }
        catch (OperationCanceledException) { }
        catch (Exception e) { if (!_closed && !cancel.IsCancellationRequested) pane.Clear(Explain(e)); }
    }

    private static List<object> DetailLines(ShipFacts facts)
    {
        var lines = new List<object>();
        foreach (var group in facts.Facts.GroupBy(f => f.Heading))
        {
            lines.Add(new HeadingLine(group.Key));
            lines.AddRange(group.Select(f => new FactLine(f.Label, SafeText.OneLine(f.Value))));
        }
        lines.Add(new HeadingLine("Needs"));
        lines.AddRange(facts.Needs.Select(n => new FactLine(n.Official ? "The game" : "A mod", SafeText.OneLine(n.Name) + (n.Installed ? "" : " (not installed)"), !n.Installed)));
        lines.Add(new HeadingLine("Notes"));
        lines.AddRange(facts.Notes.Select(n => new NoteLine(SafeText.OneLine(n))));
        return lines;
    }

    private static List<PartLine> PartLines(ShipDesign design, Game game) =>
        [.. design.Parts.GroupBy(p => (Name: p.Name ?? game.NameOf(p.Plugin, p.LocalId) ?? $"{p.LocalId:X6}", p.Plugin))
            .Select(g => new PartLine(g.Count(), SafeText.OneLine(g.Key.Name), SafeText.OneLine(g.Key.Plugin))).OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase)];
}
