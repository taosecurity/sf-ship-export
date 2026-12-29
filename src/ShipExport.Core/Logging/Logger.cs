using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

using SfModCheck;

namespace ShipExport.Core.Logging;

public enum LogLevel { Debug, Info, Warning, Error }

/// <summary>
/// A small thread-safe logger. Each message is one line: control characters from a file or plugin name show as codes. A log is
/// something people send to others, so the names of save files, characters and the user's own folder are hidden.
/// </summary>
public sealed partial class Logger : IDisposable
{
    private readonly object _lock = new();
    private StreamWriter? _file;

    public string? FilePath { get; }

    private HashSet<string> _hidden = [];

    /// <summary>Keeps these names (of characters) out of the log from now on.</summary>
    public void Hide(IEnumerable<string> names)
    {
        lock (_lock) _hidden = [.. _hidden, .. names.Where(n => n.Trim().Length > 0)];
    }

    // The game's save names hold the character's name, as letters or as numbers. A copy's name can have spaces, so words of the
    // message before a name without a folder are hidden with it.
    [GeneratedRegex(@"[^\\/:*?""<>|\r\n]*\.sfs\b", RegexOptions.IgnoreCase)]
    private static partial Regex SaveName();
    /// <summary>The user's own folder, with either slash and also with the doubled ones of JSON; null when there is none.</summary>
    private static readonly Regex? Home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) is { Length: > 3 } home
        ? new(string.Join(@"[\\/]+", home.Split('\\', '/').Select(Regex.Escape)) + @"(?![\w-]|\.\w)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant) : null;

    private string Private(string message)
    {
        message = SaveName().Replace(message, "(save).sfs");
        if (Home != null) message = Home.Replace(message, "~");
        foreach (var name in _hidden)
            message = Regex.Replace(message, $@"(?<!\w){Regex.Escape(name)}(?!\w)", "(character)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        return message;
    }

    private const string Time = "yyyy-MM-dd HH:mm:ss.fff";
    /// <summary>One for each LogLevel, in its order and all of one length.</summary>
    private static readonly string[] Labels = ["DEBUG", "INFO ", "WARN ", "ERROR"];

    /// <param name="console">told when the log file can't be written</param>
    public Logger(string? filePath, TextWriter? console)
    {
        FilePath = filePath;
        if (filePath != null) OpenFile(filePath, console);
    }

    /// <summary>The log of one run: a new file in the folder, named for the time the run started. A second run in the same
    /// second gets a number after it.</summary>
    public static Logger ForRun(string folder, DateTime start, TextWriter? console)
    {
        var name = Path.Combine(folder, $"{ProductInfo.Command}-{start.ToString("yyyy-MM-dd_HHmmss", CultureInfo.InvariantCulture)}");
        var file = name + ".log";
        try
        {
            Directory.CreateDirectory(folder);
            for (int n = 2; ; n++)
                try
                {
                    new FileStream(file, FileMode.CreateNew).Dispose();
                    break;
                }
                catch (IOException) when (File.Exists(file)) { file = string.Create(CultureInfo.InvariantCulture, $"{name}-{n}.log"); }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } // opening it below says what is wrong
        return new(file, console);
    }

    public void Debug(string message) => Write(LogLevel.Debug, message);
    public void Info(string message) => Write(LogLevel.Info, message);
    public void Warning(string message) => Write(LogLevel.Warning, message);
    public void Error(string message) => Write(LogLevel.Error, message);

    public void Error(string message, Exception ex)
    {
        Write(LogLevel.Error, $"{message} ({ex.GetType().Name}: {ex.Message})");
        foreach (string line in ex.ToString().Split('\n'))
            Write(LogLevel.Debug, line.TrimEnd('\r'));
    }

    private void Write(LogLevel level, string message)
    {
        lock (_lock)
        {
            string line = $"{DateTime.Now.ToString(Time, CultureInfo.InvariantCulture)} {Labels[(int)level]} {SafeText.OneLine(Private(message))}";
            try { _file?.WriteLine(line); }
            catch (IOException) { /* a full disk must not stop the program */ }
        }
    }

    public void Dispose()
    {
        lock (_lock)
        {
            _file?.Dispose();
            _file = null;
        }
    }

    private void OpenFile(string path, TextWriter? console)
    {
        try
        {
            string full = Path.GetFullPath(path);
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            var stream = new FileStream(full, FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
            _file = new StreamWriter(stream, new UTF8Encoding(false)) { AutoFlush = true };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            console?.WriteLine(SafeText.OneLine($"{ProductInfo.Command}: can't write the log file {path} ({ex.Message}). The program goes on without a log."));
        }
    }
}
