using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Styling;

namespace ShipExport.App;

/// <summary>The colors of one part of the window: its buttons, its boxes and the strips above its lists.</summary>
/// <param name="Button">a button, and Line the edge of it and of a box</param>
/// <param name="Box">the inside of a text box or check box</param>
/// <param name="Strip">what a heading or a line of controls stands on</param>
/// <param name="On">a button that is switched on or under the pointer, and Bright its edge and the line under the open tab</param>
internal sealed record Tint(string Button, string Line, string Box, string Strip, string On, string Bright);

/// <summary>Colors by area: the ship list blue, the shown ship green, the small pictures purple. Color is never
/// the only sign of anything. The values are the ones of SF Content Explorer. App.axaml has the colors that every part shares.</summary>
internal static class Tints
{
    /// <summary>Each tint for the dark and for the light window. Blue is for dialogs and the mod window too.</summary>
    internal static readonly IReadOnlyDictionary<string, (Tint Dark, Tint Light)> All = new Dictionary<string, (Tint, Tint)>
    {
        ["Green"] = (new("#243D36", "#4C7A68", "#1B2B2C", "#212E33", "#35574C", "#6FA08D"),
                     new("#D3E8DF", "#5E9480", "#F5FBF8", "#E1EFE9", "#B8D9CB", "#3C7862")),
        ["Purple"] = (new("#372F4A", "#73628F", "#262438", "#282A3D", "#4A3F63", "#9C86C4"),
                      new("#E1D9F0", "#8B78B0", "#FAF8FE", "#EBE6F5", "#CFC2E8", "#6A4FA0")),
        ["Blue"] = (new("#27405A", "#4C719A", "#1D2A3B", "#22304A", "#365A7E", "#6FA3D6"),
                    new("#D2E2F3", "#5F8BB8", "#F6FAFE", "#DFE9F6", "#B3CFEC", "#2F6DA8")),
    };

    /// <summary>Gives a part of the window its tint. The theme's own controls in it follow, because they look these names up.</summary>
    internal static void Give(Control part, string tint) => Give(part.Resources, tint);

    internal static void Give(IResourceDictionary resources, string tint)
    {
        var (dark, light) = All[tint];
        var both = new ResourceDictionary();
        both.ThemeDictionaries[ThemeVariant.Dark] = Brushes(dark);
        both.ThemeDictionaries[ThemeVariant.Light] = Brushes(light);
        resources.MergedDictionaries.Add(both);
    }

    private static ResourceDictionary Brushes(Tint t)
    {
        var brushes = new ResourceDictionary();
        void Set(string color, params string[] names)
        {
            foreach (var name in names) brushes[name] = new SolidColorBrush(Color.Parse(color));
        }
        Set(t.Strip, "Strip");
        Set(t.On, "Selected");   // brighter than the strip above the first row
        Set(t.Line, "CheckBoxCheckBackgroundStrokeUnchecked", "ButtonBorderBrush", "ComboBoxBorderBrush", "TextControlBorderBrush");
        Set(t.Bright, "CheckBoxCheckBackgroundStrokeUncheckedPointerOver", "TabItemHeaderSelectedPipeFill", "ButtonBorderBrushPointerOver", "ButtonBorderBrushPressed",
            "ComboBoxBorderBrushPointerOver", "ComboBoxBorderBrushPressed", "TextControlBorderBrushPointerOver", "TextControlBorderBrushFocused");
        Set(t.Box, "CheckBoxCheckBackgroundFillUnchecked", "CheckBoxCheckBackgroundFillUncheckedPointerOver", "TextControlBackground", "TextControlBackgroundPointerOver", "TextControlBackgroundFocused");
        Set(t.Button, "ButtonBackground", "ComboBoxBackground");
        Set(t.On, "ButtonBackgroundPointerOver", "ButtonBackgroundPressed",
            "ComboBoxBackgroundPointerOver", "ComboBoxBackgroundPressed");
        return brushes;
    }
}
