namespace ShipExport.Core.Cli;

// This file and ProductInfo.cs are also compiled into the terminal helper (ShipExport.Launcher), so they use nothing else
// from Core.

/// <summary>Process exit codes.</summary>
public static class ExitCodes
{
    public const int Ok = 0;
    /// <summary>Done in part, or the result has problems that need a look.</summary>
    public const int Attention = 1;
    /// <summary>Wrong use, something that can't be read or written, or an unexpected error.</summary>
    public const int Failed = 2;
    /// <summary>The terminal helper couldn't start the program, or on Linux a system library is missing.</summary>
    public const int StartFailed = 5;
    /// <summary>As AGENTS.md says it; a test compares them.</summary>
    public const string StartFailedText = "the helper couldn't start the program, or on Linux a system library is missing";
}

/// <summary>Which command lines print to the terminal. All others open the window, with the files and folders they name.</summary>
public static class CommandWords
{
    public static readonly IReadOnlyList<string> All = ["list", "show", "export", "draw", "movie", "build", "commands", "paths", "help", "--help", "-h", "version", "--version"];
    /// <summary>An unknown option prints an error, so it is for the terminal too.</summary>
    public static bool Prints(IReadOnlyList<string> args) => args.Count > 0 && (All.Contains(args[0]) || args[0].StartsWith('-'));
}
