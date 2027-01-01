using System.Reflection;

namespace ShipExport.Core;

/// <summary>The product's names and version, in one place for code (Directory.Build.props holds them for the build).</summary>
public static class ProductInfo
{
    public const string Name = "SF Ship Export";

    /// <summary>The command, the program's file name and its settings folder.</summary>
    public const string Command = "sf-ship-export";

    /// <summary>The two lines at the bottom of every picture, deck plan and movie.</summary>
    public static readonly string[] MadeWith = [$"Made with {Name} by Richard Bejtlich (taosecurity)", "https://github.com/taosecurity/sf-ship-export"];

    /// <summary>The version from Directory.Build.props, without the +commit suffix the SDK adds.</summary>
    public static string Version { get; } =
        typeof(ProductInfo).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? "0.0.0";
}
