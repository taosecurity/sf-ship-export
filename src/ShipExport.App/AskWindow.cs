using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;

namespace ShipExport.App;

/// <summary>Asks before something is done. ShowDialog of int? gives the place of the picked button, or null for Cancel.
/// Enter and Escape are Cancel.</summary>
internal sealed class AskWindow : Window
{
    public AskWindow(string title, string text, ThemeVariant? theme, params string[] choices)
    {
        Title = title;
        RequestedThemeVariant = theme;
        SizeToContent = SizeToContent.WidthAndHeight;
        CanResize = false;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        for (int i = 0; i < choices.Length; i++)
        {
            int at = i;
            var button = new Button { Content = choices[i] };
            button.Click += (_, _) => Close((int?)at);
            buttons.Children.Add(button);
        }
        var no = new Button { Content = "Cancel", IsDefault = true };
        no.Click += (_, _) => Close(null);
        buttons.Children.Add(no);
        KeyDown += (_, e) => { if (e.Key == Key.Escape) Close(null); };
        Content = new StackPanel
        {
            Margin = new(16), Spacing = 16, MaxWidth = 560,
            Children =
            {
                new ScrollViewer { MaxHeight = 400, Content = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap } },
                buttons,
            },
        };
    }
}
