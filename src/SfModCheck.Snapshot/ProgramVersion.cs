using System.Reflection;

namespace SfModCheck;

/// <summary>Stands for the class of this name in sf-mod-check's Program.cs, which this library leaves out (its command
/// line). The copied files take only the version of Mutagen from it.</summary>
public static class ProgramVersion
{
    /// <summary>The loaded Mutagen.Bethesda.Starfield package's version, without the "+commit" part.</summary>
    public static string Mutagen { get; } = typeof(global::Mutagen.Bethesda.Starfield.StarfieldMod).Assembly
        .GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion.Split('+')[0];
}
