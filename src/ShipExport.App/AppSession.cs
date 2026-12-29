using ShipExport.Core.Logging;
using ShipExport.Core.Settings;

namespace ShipExport.App;

/// <summary>What one run of the window shares: the files it was started with, the log and the settings.</summary>
internal sealed record AppSession(IReadOnlyList<string> Sources, Logger Log, SettingsStore Store, AppSettings Settings)
{
    /// <summary>Set by Program before Avalonia builds the application.</summary>
    public static AppSession Current { get; set; } = null!;
}
