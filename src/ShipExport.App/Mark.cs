using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Markup.Xaml.MarkupExtensions;

namespace ShipExport.App;

/// <summary>A colored mark before a line that says the same in words, so that nobody has to tell colors apart.</summary>
internal sealed class Mark : TextBlock
{
    protected override Type StyleKeyOverride => typeof(TextBlock);

    public Mark() : this(false) { }

    /// <param name="error">an error, or else something that is lost or has to be chosen</param>
    public Mark(bool error)
    {
        Margin = new(0, 0, 6, 0);
        Set(error);
    }

    public void Set(bool error)
    {
        Text = error ? "\u2715" : "\u25B2";
        this[!ForegroundProperty] = new DynamicResourceExtension(error ? "Rose" : "Amber");
        AutomationProperties.SetName(this, error ? "Error" : "Attention");
    }
}
