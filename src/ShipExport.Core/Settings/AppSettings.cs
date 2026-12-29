namespace ShipExport.Core.Settings;

/// <summary>The font of one pane: an installed font's name (empty: the usual one) and a size in device-independent pixels.</summary>
public sealed record PaneFont
{
    public const double MinSize = 6, MaxSize = 48;

    public string Family { get; set; } = "";
    public double Size { get; set; } = 12.5;
}

/// <summary>What is remembered between runs, stored as JSON (see <see cref="SettingsStore"/>). It holds no character or ship name.</summary>
public sealed class AppSettings
{
    public const double MinRowSpacing = 0, MaxRowSpacing = 24;

    public bool DarkMode { get; set; } = true;

    /// <summary>Main window size in device-independent pixels (0: the default), and whether it was maximized.</summary>
    public double WindowWidth { get; set; }
    public double WindowHeight { get; set; }
    public bool WindowMaximized { get; set; }

    public PaneFont ListFont { get; set; } = new();
    public PaneFont DetailFont { get; set; } = new();

    /// <summary>The space between two rows, in every list.</summary>
    public double RowSpacing { get; set; } = 2;

    /// <summary>The ship list's columns after the check boxes: how name, character, date and parts share the room.</summary>
    public double[] ListColumns { get; set; } = [3, 2, 2, 1];

    /// <summary>The left pane's share of the window (0 to 1).</summary>
    public double LeftPaneShare { get; set; } = 0.4;

    /// <summary>The game's Data folder, when the user picked one (empty: looked for).</summary>
    public string DataFolder { get; set; } = "";
    /// <summary>SF Content Explorer's program, when the user picked it.</summary>
    public string ContentExplorer { get; set; } = "";
    /// <summary>The author and record prefix of the last mod, for the next one.</summary>
    public string Author { get; set; } = "";
    public string Prefix { get; set; } = "";

    /// <summary>Whether a text can name one font. Avalonia reads the other characters as lists and addresses.</summary>
    public static bool IsFontName(string? name) => !string.IsNullOrWhiteSpace(name) && name.IndexOfAny([',', '#', ':', '/', '\\']) < 0;

    /// <summary>Puts the fonts, the spacing and the widths of columns and panes back to the defaults.</summary>
    public void ResetLook()
    {
        var usual = new AppSettings();
        (ListFont, DetailFont, RowSpacing, ListColumns, LeftPaneShare) = (usual.ListFont, usual.DetailFont, usual.RowSpacing, usual.ListColumns, usual.LeftPaneShare);
    }

    /// <summary>Puts out-of-range values back in range and describes each change, for the log. The file can be edited by
    /// hand, so this runs after every load.</summary>
    public List<string> Normalize()
    {
        var fixes = new List<string>();
        var usual = new AppSettings();

        double Number(string name, double value, double least, double most, double instead)
        {
            if (value >= least && value <= most) return value;
            fixes.Add(FormattableString.Invariant($"{name} {value} is out of range ({least} to {most}); using the default."));
            return instead;
        }

        PaneFont Font(string name, PaneFont? font, PaneFont instead)
        {
            if (font?.Family == null) { fixes.Add($"{name} is null; using the default."); return instead; }
            if (font.Family != "" && !IsFontName(font.Family)) { fixes.Add($"{name}: '{font.Family}' isn't a font's name; using the default."); font.Family = ""; }
            font.Size = Number($"{name} size", font.Size, PaneFont.MinSize, PaneFont.MaxSize, instead.Size);
            return font;
        }

        WindowWidth = Number(nameof(WindowWidth), WindowWidth, 0, 20000, 0);
        WindowHeight = Number(nameof(WindowHeight), WindowHeight, 0, 20000, 0);
        ListFont = Font(nameof(ListFont), ListFont, usual.ListFont);
        DetailFont = Font(nameof(DetailFont), DetailFont, usual.DetailFont);
        RowSpacing = Number(nameof(RowSpacing), RowSpacing, MinRowSpacing, MaxRowSpacing, usual.RowSpacing);
        LeftPaneShare = Number(nameof(LeftPaneShare), LeftPaneShare, 0.01, 0.99, usual.LeftPaneShare);
        if (ListColumns?.Length != usual.ListColumns.Length || ListColumns.Any(w => w is not (> 0 and <= 20000)))
        {
            fixes.Add("ListColumns doesn't hold 4 widths above 0; using the defaults.");
            ListColumns = usual.ListColumns;
        }
        DataFolder ??= "";
        ContentExplorer ??= "";
        Author ??= "";
        Prefix ??= "";
        return fixes;
    }
}
