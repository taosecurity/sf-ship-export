using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;

namespace ShipExport.App;

internal sealed partial class App : Application
{
    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
        Tints.Give(Resources, "Blue");
    }

    public override void OnFrameworkInitializationCompleted()
    {
        var session = AppSession.Current;
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var window = new MainWindow(session);
            session.Log.Info($"Display: the window uses {window.PlatformImpl?.GetType().FullName ?? "an unknown backend"}.");
            desktop.MainWindow = window;
            window.Opened += async (_, _) => { if (session.Sources.Count > 0) await window.OpenAsync(session.Sources); };
            desktop.ShutdownMode = ShutdownMode.OnMainWindowClose;
        }
        base.OnFrameworkInitializationCompleted();
    }
}
