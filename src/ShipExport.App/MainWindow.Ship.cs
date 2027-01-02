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
        foreach (var pane in new[] { Pictures, Decks, PartPictures }) pane.Explain = Explain;
        Pictures.Movie = ReadMovieAsync;
        Pictures.Clear(Start);
        Decks.Clear(Start);
        PartPictures.Clear("");
        Parts.SelectionChanged += (_, _) => { if (Parts.SelectedItem is PartLine line && _design != null) Showing = ShowPartAsync(line.Kind); };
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
        (_part, _highlights) = (null, null);
        PartPictures.Clear("");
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
            var (design, facts) = await WithGameAsync(game =>
            {
                var d = ShipDesign.Open(from, game);
                cancel.ThrowIfCancellationRequested();
                return (d, new ShipFacts(d, game));
            }, cancel);
            if (_closed || cancel.IsCancellationRequested) return;
            (_design, _facts) = (design, facts);
            ShipTitle.Text = SafeText.OneLine(design.Name + (design.Designer is { } by ? $", designed by {by}" : ""));
            Details.ItemsSource = DetailLines(facts);
            Parts.ItemsSource = facts.Parts.Select(p => new PartLine(p)).ToList();
            PartPictures.Clear("Click a part to see it in color on the ship, with its statistics.");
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

    private CancellationTokenSource _partCancel = new();
    private PartKind? _part;              // the one whose pictures are in the Parts tab
    private PartPictures? _highlights;    // the shown ship's models, kept because reading them takes longest

    /// <summary>Draws the ship with one part highlighted.</summary>
    private async Task ShowPartAsync(PartKind part)
    {
        _partCancel.Cancel();
        var cancel = (_partCancel = CancellationTokenSource.CreateLinkedTokenSource(_shipCancel.Token)).Token;
        var design = _design!;
        _part = part;
        PartPictures.Clear("Drawing the part...");
        try
        {
            var progress = new Progress<NamedPicture>(p => { if (!cancel.IsCancellationRequested && PartPictures.Set == null) PartPictures.Add(p); });
            var models = _highlights;
            models ??= await WithGameAsync(game => Core.Drawing.PartPictures.Of(design, game, cancel), cancel);
            if (cancel.IsCancellationRequested) return;
            _highlights = models;
            var set = await WithGameAsync(_ => models.Draw(part, progress: progress, cancel: cancel), cancel);
            if (_closed || cancel.IsCancellationRequested) return;
            PartPictures.Finish(set, string.Join(" ", set.Notes));
        }
        catch (OperationCanceledException) { }   // another part or ship was picked
        catch (Exception e) { if (!_closed && !cancel.IsCancellationRequested) PartPictures.Clear(Explain(e)); }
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
}
