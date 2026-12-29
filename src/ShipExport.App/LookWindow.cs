using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using ShipExport.Core.Settings;

namespace ShipExport.App;

/// <summary>The font of each pane and the row spacing. Each change goes into the settings and shows at once.</summary>
internal sealed class LookWindow : Window
{
    private const string Default = "(default)";

    private readonly AppSettings _settings;
    private readonly List<string> _families;
    private readonly List<(ComboBox Family, NumericUpDown Size, Func<PaneFont> Font)> _panes = [];
    private bool _showing;

    /// <summary>A setting was changed.</summary>
    public event Action? Changed;

    /// <summary>Everything about the look, the widths too, is to go back to the defaults.</summary>
    public event Action? Reset;

    internal IReadOnlyList<(ComboBox Family, NumericUpDown Size, Func<PaneFont> Font)> Panes => _panes;
    internal NumericUpDown Spacing { get; }
    internal Button ResetButton { get; } = new() { Content = "Reset fonts, spacing and widths" };

    public LookWindow(AppSettings settings, ThemeVariant? theme)
    {
        _settings = settings;
        Title = "Fonts and spacing";
        RequestedThemeVariant = theme;
        SizeToContent = SizeToContent.WidthAndHeight;
        CanResize = false;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        _families = FontManager.Current.SystemFonts.Select(f => f.Name).Where(AppSettings.IsFontName)
            .Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToList();
        var grid = new Grid { ColumnDefinitions = new("Auto,260,140"), ColumnSpacing = 8, RowSpacing = 8, Margin = new(16) };
        AddPane(grid, "Ship list", () => _settings.ListFont);
        AddPane(grid, "Details and parts", () => _settings.DetailFont);

        Spacing = Number(AppSettings.MinRowSpacing, AppSettings.MaxRowSpacing);
        Spacing.ValueChanged += (_, _) => Take(() => _settings.RowSpacing = (double)Spacing.Value!, Spacing);
        AddRow(grid, "Space between rows (0 is the most compact)", null, Spacing);

        ResetButton.Click += (_, _) =>
        {
            Reset?.Invoke();
            ShowValues();
        };
        var close = new Button { Content = "Close" };
        close.Click += (_, _) => Close();
        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Children = { ResetButton, close },
        };
        grid.RowDefinitions.Add(new(GridLength.Auto));
        Grid.SetRow(buttons, grid.RowDefinitions.Count - 1);
        Grid.SetColumnSpan(buttons, 3);
        grid.Children.Add(buttons);
        Content = grid;
        KeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
        ShowValues();
    }

    private static NumericUpDown Number(double least, double most) => new()
    {
        Minimum = (decimal)least, Maximum = (decimal)most, Increment = 1, FormatString = "0.##", ClipValueToMinMax = true,
    };

    private void AddPane(Grid grid, string label, Func<PaneFont> font)
    {
        var family = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch };
        var size = Number(PaneFont.MinSize, PaneFont.MaxSize);
        family.SelectionChanged += (_, _) =>
        {
            if (family.SelectedItem is not string name) return;
            Take(() => font().Family = family.SelectedIndex == 0 ? "" : name);
        };
        size.ValueChanged += (_, _) => Take(() => font().Size = (double)size.Value!, size);
        _panes.Add((family, size, font));
        AddRow(grid, label, family, size);
    }

    private static void AddRow(Grid grid, string label, Control? middle, Control last)
    {
        grid.RowDefinitions.Add(new(GridLength.Auto));
        var row = grid.RowDefinitions.Count - 1;
        var text = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center };
        if (middle == null) Grid.SetColumnSpan(text, 2);
        foreach (var (part, column) in new (Control?, int)[] { (text, 0), (middle, 1), (last, 2) })
        {
            if (part == null) continue;
            Grid.SetRow(part, row);
            Grid.SetColumn(part, column);
            grid.Children.Add(part);
        }
    }

    // an emptied number box changes nothing until it holds a number again
    private void Take(Action change, NumericUpDown? from = null)
    {
        if (_showing || from is { Value: null }) return;
        change();
        Changed?.Invoke();
    }

    private void ShowValues()
    {
        _showing = true;
        foreach (var (family, size, font) in _panes)
        {
            var name = font().Family;
            // a font from the settings file that isn't installed stays in the list, so opening this window loses nothing
            var extra = name.Length == 0 || _families.Contains(name, StringComparer.OrdinalIgnoreCase) ? Array.Empty<string>() : [name];
            var choices = new[] { Default }.Concat(extra).Concat(_families).ToList();
            family.ItemsSource = choices;
            family.SelectedIndex = name.Length == 0 ? 0 : choices.FindIndex(1, c => c.Equals(name, StringComparison.OrdinalIgnoreCase));
            size.Value = (decimal)font().Size;
        }
        Spacing.Value = (decimal)_settings.RowSpacing;
        _showing = false;
    }
}
