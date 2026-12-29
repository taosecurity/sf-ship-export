using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using ShipExport.Core.Drawing;

namespace ShipExport.App;

/// <summary>One large picture with the others small below it, and a line that says what is going on. After the pictures there can
/// be the movie of the turning ship, which plays when it is picked.</summary>
internal sealed class PicturePane : DockPanel
{
    /// <param name="Png">null: the movie</param>
    private sealed record Shown(string Name, Bitmap Small, byte[]? Png);

    /// <summary>The movie's height in the window. Its pictures are kept as JPEG files, about 20 MB together.</summary>
    private const int MovieHigh = 540;

    private readonly Image _large = new() { Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly };
    private readonly Border _page;
    private readonly ListBox _small = new() { SelectionMode = SelectionMode.Single };
    private readonly List<Shown> _all = [];
    private readonly List<byte[]> _frames = [];
    private CancellationTokenSource? _playing;
    private string _line = "";
    private readonly TextBlock _count = new() { HorizontalAlignment = HorizontalAlignment.Center };
    private readonly ProgressBar _bar = new() { Maximum = ShipMovie.Frames };

    /// <summary>Lies on the still ship until the whole movie is drawn. The other pictures and ships can still be picked.</summary>
    internal Border Rendering { get; } = new()
    {
        IsVisible = false, Width = 280, Padding = new(16, 12), BorderThickness = new(1), CornerRadius = new(4),
        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
    };

    internal TextBlock Line { get; } = new() { TextWrapping = TextWrapping.Wrap, Margin = new(8, 2) };
    /// <summary>What is there to save, or null while it is being drawn.</summary>
    internal PictureSet? Set { get; private set; }
    internal int Count => _all.Count(s => s.Png != null);
    /// <summary>Reads the shown ship for its movie. Without it there is no movie.</summary>
    internal Func<CancellationToken, Task<ShipMovie>>? Movie { get; set; }
    /// <summary>Says what went wrong, and logs it.</summary>
    internal Func<Exception, string> Explain { get; set; } = e => e.Message;
    /// <summary>The movie's pictures that are drawn, and the drawing, for the tests.</summary>
    internal int Frames => _frames.Count;
    internal Task Drawing { get; private set; } = Task.CompletedTask;

    public PicturePane()
    {
        SetDock(Line, Dock.Top);
        SetDock(_small, Dock.Bottom);
        Tints.Give(_small, "Purple");
        _small[!BackgroundProperty] = new DynamicResourceExtension("Strip");
        _small.ItemsPanel = new FuncTemplate<Panel?>(() => new StackPanel { Orientation = Orientation.Horizontal });
        ScrollViewer.SetHorizontalScrollBarVisibility(_small, Avalonia.Controls.Primitives.ScrollBarVisibility.Auto);
        _small.ItemTemplate = new FuncDataTemplate<Shown>((s, _) => s == null ? null : new StackPanel
        {
            [AutomationProperties.NameProperty] = s.Name,
            Children = { new Image { Source = s.Small, Height = 64 }, new TextBlock { Text = s.Png == null ? "\u25B6 " + s.Name : s.Name, HorizontalAlignment = HorizontalAlignment.Center } },
        });
        _small.SelectionChanged += (_, _) => Pick(_small.SelectedItem as Shown);
        AutomationProperties.SetName(_bar, "Rendering the movie");
        Rendering[!Border.BackgroundProperty] = new DynamicResourceExtension("Strip");
        Rendering[!Border.BorderBrushProperty] = new DynamicResourceExtension("Lines");
        Rendering.Child = new StackPanel
        {
            Spacing = 8,
            Children = { new TextBlock { Text = "Rendering the movie", FontWeight = FontWeight.SemiBold, HorizontalAlignment = HorizontalAlignment.Center }, _bar, _count },
        };
        Children.AddRange([Line, _small, _page = new Border { Background = Brushes.Black, Margin = new(8, 4), Child = new Panel { Children = { _large, Rendering } } }]);
        Clear("");
    }

    private void Pick(Shown? s)
    {
        Stop();
        Line.Text = _line;
        if (s is { Png: null }) Drawing = PlayAsync();
        else Show(s?.Png);
    }

    private void Show(byte[]? file)
    {
        var old = _large.Source as Bitmap;
        _large.Source = file == null ? null : new Bitmap(new MemoryStream(file));
        old?.Dispose();
    }

    private void Stop()
    {
        _playing?.Cancel();
        _playing = null;
        Rendering.IsVisible = false;
    }

    /// <summary>Plays the movie again and again. The first time it is drawn before that, behind a box that says how far it is.</summary>
    private async Task PlayAsync()
    {
        var mine = _playing = new();
        var cancel = mine.Token;
        int next = 0;
        void Play()
        {
            Rendering.IsVisible = false;
            Line.Text = "Export, The shown ship's movie, saves it in full size.";
            var clock = new DispatcherTimer(TimeSpan.FromSeconds(1.0 / ShipMovie.Rate), DispatcherPriority.Render, (_, _) =>
            {
                if (!cancel.IsCancellationRequested) Show(_frames[next++ % ShipMovie.Frames]);
            });
            cancel.Register(clock.Stop);
            clock.Start();
        }
        if (_frames.Count == ShipMovie.Frames) { Play(); return; }
        _frames.Clear();
        Show(Set?.Pictures[0].Png);
        (_bar.Value, _count.Text, Rendering.IsVisible) = (0, "Reading the ship...", true);
        try
        {
            var movie = await Movie!(cancel);
            await Task.Run(() =>
            {
                foreach (var frame in movie.Preview(MovieHigh, cancel))
                    Dispatcher.UIThread.Post(() =>
                    {
                        if (cancel.IsCancellationRequested) return;
                        _frames.Add(frame);
                        (_bar.Value, _count.Text) = (_frames.Count, $"{_frames.Count} of {ShipMovie.Frames}");
                        if (_frames.Count == ShipMovie.Frames) Play();
                    });
            }, cancel);
        }
        catch (OperationCanceledException) { }   // another picture or ship was picked
        catch (Exception e)
        {
            var text = Explain(e);
            if (cancel.IsCancellationRequested) return;
            Stop();
            Line.Text = text;
        }
    }

    /// <summary>Takes the pictures away and says why there are none.</summary>
    public void Clear(string why)
    {
        Stop();
        _frames.Clear();
        Set = null;
        _small.ItemsSource = null;
        Show(null);
        foreach (var s in _all) s.Small.Dispose();
        _all.Clear();
        _small.IsVisible = _page.IsVisible = false;
        Line.Text = _line = why;
    }

    public void Add(NamedPicture picture) => Add(picture.Name, picture.Png, picture.Png);

    private void Add(string name, byte[] small, byte[]? png)
    {
        _all.Add(new(name, Bitmap.DecodeToHeight(new MemoryStream(small), 128), png));
        var at = Math.Max(0, _small.SelectedIndex);
        _small.ItemsSource = _all.ToList();
        _small.IsVisible = _page.IsVisible = true;
        _small.SelectedIndex = at;
    }

    /// <summary>All pictures are there.</summary>
    public void Finish(PictureSet set, string line)
    {
        foreach (var p in set.Pictures.Skip(_all.Count)) Add(p);
        if (Movie != null && set.Pictures.Count > 0) Add("movie", set.Pictures[0].Png, null);
        Set = set;
        Line.Text = _line = line;
    }

    /// <summary>Stops the movie and its drawing; the window is closing.</summary>
    public void End() => Stop();

    /// <summary>Picks a picture by its name.</summary>
    internal void Pick(string name) => _small.SelectedItem = _all.First(s => s.Name == name);
}
