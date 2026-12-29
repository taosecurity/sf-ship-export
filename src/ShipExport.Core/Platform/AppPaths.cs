namespace ShipExport.Core.Platform;

/// <summary>Where the settings, the logs and the cache are. Either OS's rules can be checked from an environment lookup.</summary>
public sealed class AppPaths(string configDir, char separator, string? cacheDir = null)
{
    /// <summary>%APPDATA%\sf-ship-export on Windows, $XDG_CONFIG_HOME or ~/.config/sf-ship-export on Linux.</summary>
    public string ConfigDir { get; } = configDir;

    /// <summary>%LOCALAPPDATA%\sf-ship-export on Windows, $XDG_CACHE_HOME or ~/.cache/sf-ship-export on Linux.
    /// Everything in it can be deleted: the app makes it again.</summary>
    public string CacheDir { get; } = cacheDir ?? configDir + separator + "cache";

    public string SettingsFile => ConfigDir + separator + "settings.json";
    /// <summary>Each run writes a log of its own here (Logger.ForRun).</summary>
    public string LogDir => ConfigDir + separator + "logs";

    public static AppPaths ForCurrentOs() => OperatingSystem.IsWindows()
        ? ForWindows(Environment.GetEnvironmentVariable)
        : ForLinux(Environment.GetEnvironmentVariable);

    public static AppPaths ForWindows(Func<string, string?> env)
    {
        // Joined by hand so the Windows rules give the same answer when tests run on Linux.
        string Folder(string name, string usual) => (NonEmpty(env(name))
            ?? (NonEmpty(env("USERPROFILE")) ?? @"C:\Users\Default") + @"\AppData\" + usual).TrimEnd('\\') + @"\" + ProductInfo.Command;
        return new AppPaths(Folder("APPDATA", "Roaming"), '\\', Folder("LOCALAPPDATA", "Local"));
    }

    public static AppPaths ForLinux(Func<string, string?> env)
    {
        return new AppPaths(LinuxFolder(env, "XDG_CONFIG_HOME", "/.config"), '/', LinuxFolder(env, "XDG_CACHE_HOME", "/.cache"));
    }

    private static string LinuxFolder(Func<string, string?> env, string name, string usual) =>
        (NonEmpty(env(name)) ?? (NonEmpty(env("HOME")) ?? "/tmp").TrimEnd('/') + usual).TrimEnd('/') + "/" + ProductInfo.Command;

    /// <summary>README.html, which "Read Me" opens. It is in the program's own folder. On Linux install.sh copies only the
    /// program there, and puts the page in $XDG_DATA_HOME or ~/.local/share/sf-ship-export. When neither has it, this is the
    /// path in the program's folder.</summary>
    public static string ReadMe(string programFolder, bool windows, Func<string, string?> env)
    {
        var beside = Path.Combine(programFolder, "README.html");
        if (windows || File.Exists(beside)) return beside;
        var installed = LinuxFolder(env, "XDG_DATA_HOME", "/.local/share") + "/README.html";
        return File.Exists(installed) ? installed : beside;
    }

    private static string? NonEmpty(string? s) => string.IsNullOrWhiteSpace(s) ? null : s;
}
