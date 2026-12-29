using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Media;
using Avalonia.Styling;

namespace ShipExport.App;

/// <summary>A small window with a text that can be selected and copied, and links to click. Its height follows the text.
/// Escape and OK close it.</summary>
internal sealed class TextWindow : Window
{
    internal LinkedText Words { get; }
    internal Button Ok { get; } = new() { Content = "OK", IsDefault = true, Padding = new(28, 4), HorizontalAlignment = HorizontalAlignment.Right };

    /// <param name="open">what a click on a link does with its address</param>
    public TextWindow(string title, string text, ThemeVariant? theme, Action<string> open)
    {
        Title = title;
        RequestedThemeVariant = theme;
        Width = 600;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Words = new(text, open) { FontSize = 13.5, LineHeight = 20, TextWrapping = TextWrapping.Wrap };
        Ok.Click += (_, _) => Close();
        KeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
        DockPanel.SetDock(Ok, Dock.Bottom); // on a low screen the text scrolls, and OK stays in sight
        Content = new DockPanel { Margin = new(20, 18), Children = { Ok, new ScrollViewer { Content = Words, Margin = new(0, 0, 0, 16) } } };
    }
}

/// <summary>A text in one piece, so that a selection can go over all of it. A line that is a web address is a link.</summary>
internal sealed class LinkedText : SelectableTextBlock
{
    private readonly List<(int Start, string Address)> _links = [];
    private readonly Action<string> _open;
    private string? _pressed;

    protected override Type StyleKeyOverride => typeof(SelectableTextBlock);

    public LinkedText(string text, Action<string> open)
    {
        _open = open;
        Inlines = [];
        int at = 0;
        foreach (var line in text.ReplaceLineEndings("\n").Split('\n'))
        {
            if (at > 0) Inlines.Add(new Run("\n"));
            var run = new Run(line);
            if (line.StartsWith("https://", StringComparison.Ordinal))
            {
                _links.Add((at, line));
                run[!TextElement.ForegroundProperty] = new DynamicResourceExtension("Link");
            }
            if (line.Length > 0) Inlines.Add(run);
            at += line.Length + 1;
        }
    }

    /// <summary>The address under a point of this control, or null.</summary>
    private string? LinkAt(Point point) =>
        _links.FirstOrDefault(l => TextLayout.HitTestTextRange(l.Start, l.Address.Length).Any(r => r.Contains(point))).Address;

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        Cursor = new(LinkAt(e.GetPosition(this)) != null ? StandardCursorType.Hand : StandardCursorType.Ibeam);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        _pressed = e.GetCurrentPoint(this).Properties.IsLeftButtonPressed ? LinkAt(e.GetPosition(this)) : null;
        base.OnPointerPressed(e);
    }

    // A drag over an address selects it, and doesn't open it.
    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (_pressed is { } link && SelectionStart == SelectionEnd && LinkAt(e.GetPosition(this)) == link) _open(link);
        _pressed = null;
    }
}
