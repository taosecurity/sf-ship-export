using System.Runtime.InteropServices;
using System.Text;
using Avalonia;
using ShipExport.Core;
using ShipExport.Core.Cli;
using ShipExport.Core.Logging;
using ShipExport.Core.Platform;
using ShipExport.Core.Settings;
using SfModCheck;

namespace ShipExport.App;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        bool prints = CommandWords.Prints(args);
        // A windowed program; it borrows the terminal that started it when there is something to print.
        if (prints) NativeConsole.AttachIfNeeded();
        var paths = AppPaths.ForCurrentOs();
        LearnedCache.Root = Path.Combine(paths.CacheDir, "sf-mod-check");
        using var log = Logger.ForRun(paths.LogDir, DateTime.Now, Console.Error);
        log.Info($"{ProductInfo.Name} {ProductInfo.Version} starting ({RuntimeInformation.OSDescription}, {RuntimeInformation.ProcessArchitecture}, .NET {Environment.Version}), "
                 + (prints ? $"command {args[0]}." : $"window, {args.Length} file(s) or folder(s) named."));
        AppDomain.CurrentDomain.UnhandledException += (_, e) => log.Error($"Unexpected error: {e.ExceptionObject}");
        TaskScheduler.UnobservedTaskException += (_, e) => { log.Error("Unexpected background error", e.Exception); e.SetObserved(); };

        // Clean text, also after the console has put it into its own code page.
        TextWriter terminal = new SfsReader.SafeText.Writer(Console.IsErrorRedirected ? Utf8(Console.OpenStandardError()) : Console.Error);
        // What the libraries print goes to the log only; results have writers of their own.
        var output = Console.IsOutputRedirected ? Utf8(Console.OpenStandardOutput()) : Console.Out;
        Console.SetOut(new LoggedConsole(log.Debug));
        Console.SetError(new LoggedConsole(log.Warning));

        if (prints)
        {
            using var stop = new CancellationTokenSource();
            Console.CancelKeyPress += (_, e) => { e.Cancel = true; stop.Cancel(); };
            try { return new Commands(output, terminal, log, paths).Run(args, stop.Token); }
            catch (Exception ex) when (MissingLibrary.Explain(ex) is string missing)
            {
                log.Error(missing);
                terminal.WriteLine(missing);
                return ExitCodes.StartFailed;
            }
            catch (Exception ex)
            {
                log.Error("Stopped with an unexpected error", ex);
                terminal.WriteLine(SafeText.OneLine($"{ProductInfo.Command}: unexpected error: {ex.Message}. Details are in {log.FilePath}."));
                return ExitCodes.Failed;
            }
        }

        var store = new SettingsStore(paths, log);
        AppSession.Current = new AppSession(NamedFrom(args, AppContext.BaseDirectory), log, store, store.Load());
        try
        {
            int code = (UseWayland(log) ? BuildAvaloniaApp().UseWaylandWithFallback().With(new WaylandPlatformOptions { AppId = ProductInfo.Command }) : BuildAvaloniaApp())
                .StartWithClassicDesktopLifetime(args);
            log.Info($"Exiting with code {code}.");
            return code;
        }
        catch (Exception ex) when (MissingLibrary.Explain(ex) is string missing)
        {
            log.Error(missing);
            terminal.WriteLine(missing);
            return ExitCodes.StartFailed;
        }
        catch (Exception ex)
        {
            log.Error($"{ProductInfo.Name} stopped with an unexpected error", ex);
            terminal.WriteLine(SafeText.OneLine($"{ProductInfo.Name} stopped with an unexpected error: {ex.Message}. Details are in {log.FilePath}."));
            return ExitCodes.Failed;
        }
    }

    /// <summary>The full paths of the named files and folders. Then leaves the current folder for the program's own: on Linux, .NET
    /// looks for xdg-open, which opens links and folders, in the current folder first, and that can be a stranger's.</summary>
    internal static List<string> NamedFrom(string[] args, string programFolder)
    {
        List<string> named = [.. args.Select(Path.GetFullPath)];
        Environment.CurrentDirectory = programFolder;
        return named;
    }

    private static StreamWriter Utf8(Stream stream) => new(stream, new UTF8Encoding(false)) { AutoFlush = true };

    private static bool UseWayland(Logger log)
    {
        if (!OperatingSystem.IsLinux()) return false;
        var choice = DisplayChoice.Decide(Environment.GetEnvironmentVariable, DisplayChoice.IsWslNow());
        log.Info($"Display: {choice.Reason}");
        return choice.Wayland;
    }

    // Also used by the Avalonia previewer.
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>().UsePlatformDetect().LogToTrace();
}
