using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace ShipExport.App;

/// <summary>The column widths a heading and the lines under it share.</summary>
internal sealed class ColumnSet(params GridLength[] widths)
{
    /// <summary>The narrowest a column can be dragged to.</summary>
    public const double Narrowest = 30;

    private GridLength[] _widths = widths;

    public event Action? Changed;

    /// <summary>How many headings and lines follow the set.</summary>
    internal int Followers => Changed?.GetInvocationList().Length ?? 0;

    public IReadOnlyList<GridLength> Widths => _widths;

    public void Set(IEnumerable<GridLength> widths)
    {
        var to = widths.ToArray();
        if (_widths.SequenceEqual(to)) return;
        _widths = to;
        Changed?.Invoke();
    }

    /// <summary>Drops columns from the end, or adds ones that share the room that is left.</summary>
    public void Resize(int count)
    {
        Level();
        Set(Enumerable.Range(0, count).Select(i => i < _widths.Length ? _widths[i] : GridLength.Star));
    }

    private double? _undragged; // the star weights on the screen together, before an edge was dragged

    /// <summary>Takes the widths that dragging an edge gave, where the columns on the screen have their pixels as star weights.</summary>
    public void Drag(IEnumerable<GridLength> widths)
    {
        _undragged ??= Stars();
        Set(widths);
    }

    private double Stars() => _widths.Where((w, i) => w.IsStar && Shows(i)).Sum(w => w.Value);

    /// <summary>After a drag, makes the star weights on the screen as big together as they were, so that a column that
    /// comes in beside them gets a fair share.</summary>
    private void Level()
    {
        if (_undragged is not { } was) return;
        _undragged = null;
        var now = Stars();
        if (now > 0) Set(_widths.Select((w, i) => w.IsStar && Shows(i) ? new(w.Value * was / now, GridUnitType.Star) : w));
    }

    private (int First, int Last) _shown = (1, int.MaxValue);

    /// <summary>Whether a column has a place on the screen. The first one always has.</summary>
    public bool Shows(int column) => column == 0 || (column >= _shown.First && column <= _shown.Last);

    /// <summary>Hides the columns before first and after last, but never column 0. A hidden one keeps its width here.</summary>
    public void ShowOnly(int first, int last)
    {
        if (_shown == (first, last)) return;
        Level();
        _shown = (first, last);
        Changed?.Invoke();
    }
}

/// <summary>A line whose columns follow the ColumnSet of the pane it is in.</summary>
internal class ColumnGrid : Grid
{
    /// <summary>Set once on a pane. A line that leaves the pane loses it, so the set never holds on to old lines.</summary>
    public static readonly AttachedProperty<ColumnSet?> ColumnsProperty =
        AvaloniaProperty.RegisterAttached<ColumnGrid, Control, ColumnSet?>("Columns", inherits: true);

    public static void SetColumns(Control pane, ColumnSet? columns) => pane.SetValue(ColumnsProperty, columns);
    public static ColumnSet? GetColumns(Control pane) => pane.GetValue(ColumnsProperty);

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != ColumnsProperty) return;
        var (old, now) = change.GetOldAndNewValue<ColumnSet?>();
        if (old != null) old.Changed -= Follow;
        if (now == null) return;
        now.Changed += Follow;
        Follow();
    }

    protected virtual void Follow()
    {
        var set = GetColumns(this)!;
        var widths = set.Widths;
        if (ColumnDefinitions.Count != widths.Count)
        {
            var columns = new ColumnDefinitions();
            columns.AddRange(widths.Select(_ => new ColumnDefinition()));
            ColumnDefinitions = columns;
        }
        for (int i = 0; i < widths.Count; i++)
        {
            ColumnDefinitions[i].MinWidth = set.Shows(i) ? ColumnSet.Narrowest : 0;
            ColumnDefinitions[i].Width = set.Shows(i) ? widths[i] : new(0);
        }
        ShowCells(set);
    }

    private protected virtual void ShowCells(ColumnSet set)
    {
        foreach (var cell in Children) cell.IsVisible = set.Shows(GetColumn(cell));
    }
}

/// <summary>The titles above the lines, with an edge to drag after each column but the last.</summary>
internal sealed class ColumnHeading : ColumnGrid
{
    private bool _following;

    public void ShowTitles(params IReadOnlyList<string> titles) => ShowTitles(titles, []);

    /// <summary>Titles with notes in plain type under them. A title that doesn't fit is whole in the tooltip.</summary>
    public void ShowTitles(IReadOnlyList<string> titles, IReadOnlyList<string> notes)
    {
        Children.Clear();
        for (int i = 0; i < titles.Count; i++)
        {
            Control text = new TextBlock
            {
                Text = titles[i], FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new(0, 0, 8, 0),
            };
            if (i < notes.Count && notes[i].Length > 0)
            {
                text = new StackPanel { Children = { text, new TextBlock { Text = notes[i], TextWrapping = TextWrapping.Wrap, Margin = new(0, 0, 8, 0) } } };
                ToolTip.SetTip(text, $"{titles[i]}\n{notes[i]}");
            }
            SetColumn(text, i);
            Children.Add(text);
            if (i == titles.Count - 1) break;
            var edge = new GridSplitter
            {
                ResizeDirection = GridResizeDirection.Columns, ResizeBehavior = GridResizeBehavior.CurrentAndNext,
                HorizontalAlignment = HorizontalAlignment.Right, MinWidth = 0, Width = 5, Margin = new(0, 0, 2, 0),
            };
            SetColumn(edge, i);
            Children.Add(edge);
        }
        if (GetColumns(this) is { } set) ShowCells(set);
    }

    // an edge moves the room between two columns, so both must show
    private protected override void ShowCells(ColumnSet set)
    {
        base.ShowCells(set);
        foreach (var edge in Children.OfType<GridSplitter>()) edge.IsVisible = set.Shows(GetColumn(edge)) && set.Shows(GetColumn(edge) + 1);
    }

    protected override void Follow()
    {
        var before = ColumnDefinitions;
        _following = true; // half-changed widths must not go back to the set
        base.Follow();
        _following = false;
        if (before == ColumnDefinitions) return;
        foreach (var column in ColumnDefinitions)
            column.PropertyChanged += (_, e) =>
            {
                if (e.Property == ColumnDefinition.WidthProperty && !_following && GetColumns(this) is { } set)
                    set.Drag(ColumnDefinitions.Select((c, i) => set.Shows(i) ? c.Width : set.Widths[i]));
            };
    }
}
