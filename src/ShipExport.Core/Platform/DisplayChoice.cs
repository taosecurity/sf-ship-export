namespace ShipExport.Core.Platform;

/// <summary>Linux only: whether the window tries native Wayland (with X11 as Avalonia's fallback) or goes straight to
/// X11. Under WSL it is X11, because WSLg didn't answer a native Wayland start in BejView's tests.</summary>
public sealed record DisplayChoice(bool Wayland, string Reason)
{
    public const string ForceX11Variable = "SF_SHIP_EXPORT_X11";
    public const string ForceWaylandVariable = "SF_SHIP_EXPORT_WAYLAND";

    public static bool IsWslNow() => OperatingSystem.IsLinux() &&
        (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("WSL_DISTRO_NAME")) ||
         !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("WSL_INTEROP")) ||
         File.Exists("/proc/sys/fs/binfmt_misc/WSLInterop"));

    public static DisplayChoice Decide(Func<string, string?> env, bool isWsl)
    {
        if (IsOn(env(ForceX11Variable)))
            return new(false, $"{ForceX11Variable} is set, so using X11.");
        if (string.IsNullOrEmpty(env("WAYLAND_DISPLAY")))
            return new(false, "WAYLAND_DISPLAY isn't set, so using X11.");
        if (isWsl && !IsOn(env(ForceWaylandVariable)))
            return new(false, $"Under WSL, so using X11 through WSLg (set {ForceWaylandVariable}=1 to try Wayland).");
        return new(true, "Trying native Wayland first; X11 is the fallback.");
    }

    private static bool IsOn(string? v) => v?.Trim().ToLowerInvariant() is "1" or "true" or "yes" or "on";
}
