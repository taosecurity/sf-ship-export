using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;
using Avalonia.Styling;
using ShipExport.Core.Settings;

namespace ShipExport.App;

// Theme, fonts, row spacing, and the widths of columns and panes. Settings holds them; a drag is read back when the
// window closes.
internal sealed partial class MainWindow
{
    private readonly ColumnSet _listColumns = new();

    /// <summary>The open "Fonts and spacing" window, or null.</summary>
    internal LookWindow? LookOpen { get; private set; }

    private void SetUpLook()
    {
        ColumnGrid.SetColumns(LeftPane, _listColumns);
        Tints.Give(LeftPane, "Blue");
        Tints.Give(ShipPane, "Green");
        DarkTheme.IsChecked = _session.Settings.DarkMode;
        DarkTheme.PropertyChanged += (_, e) =>
        {
            if (e.Property != MenuItem.IsCheckedProperty) return;
            _session.Settings.DarkMode = DarkTheme.IsChecked;
            ShowTheme();
            _session.Store.Save(_session.Settings);
        };
        FontsAndSpacing.Click += (_, _) => OpenLook();
        ShowTheme();
        ShowFonts();
        ShowWidths();
    }

    private void OpenLook()
    {
        if (LookOpen is { } open)
        {
            open.Activate();
            return;
        }
        var look = LookOpen = new LookWindow(_session.Settings, RequestedThemeVariant);
        look.Changed += ShowFonts;
        look.Reset += () =>
        {
            _session.Settings.ResetLook();
            ShowFonts();
            ShowWidths();
        };
        look.Closed += (_, _) =>
        {
            LookOpen = null;
            _session.Store.Save(_session.Settings);
        };
        look.Show(this);
    }

    private void ShowTheme()
    {
        RequestedThemeVariant = _session.Settings.DarkMode ? ThemeVariant.Dark : ThemeVariant.Light;
        foreach (var open in OwnedWindows) open.RequestedThemeVariant = RequestedThemeVariant;
    }

    private void ShowFonts()
    {
        var s = _session.Settings;
        Resources["RowPadding"] = new Thickness(8, s.RowSpacing / 2);
        foreach (var part in new Control[] { ListHeading, Ships }) SetFont(part, s.ListFont);
        foreach (var part in new Control[] { Details, Parts }) SetFont(part, s.DetailFont);
    }

    // A font that isn't installed shows as the pane's own default.
    private static void SetFont(Control part, PaneFont font)
    {
        if (font.Family.Length == 0) part.ClearValue(TextElement.FontFamilyProperty);
        else TextElement.SetFontFamily(part, new FontFamily(font.Family));
        TextElement.SetFontSize(part, font.Size);
    }

    private void ShowWidths()
    {
        var s = _session.Settings;
        _listColumns.Set(s.ListColumns.Select(w => new GridLength(w, GridUnitType.Star)));
        Panes.ColumnDefinitions[0].Width = new(s.LeftPaneShare, GridUnitType.Star);
        Panes.ColumnDefinitions[2].Width = new(1 - s.LeftPaneShare, GridUnitType.Star);
    }

    private void KeepWidths()
    {
        var s = _session.Settings;
        s.ListColumns = [.. _listColumns.Widths.Select(w => w.Value)];
        var (left, right) = (Panes.ColumnDefinitions[0].Width.Value, Panes.ColumnDefinitions[2].Width.Value);
        s.LeftPaneShare = left / (left + right);
    }
}
