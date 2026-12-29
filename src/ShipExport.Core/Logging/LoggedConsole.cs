using System.Text;

namespace ShipExport.Core.Logging;

/// <summary>Stands in for the program's standard output or error, so that what the libraries print there is in the log too:
/// sf-mod-check's notes, and the errors that Mutagen catches and prints. In a window started without a terminal it would
/// be lost.</summary>
/// <param name="log">gets each whole line</param>
public sealed class LoggedConsole(Action<string> log) : TextWriter
{
    private readonly StringBuilder _line = new();

    public override Encoding Encoding => Null.Encoding;

    // every other Write ends here, and Console lets one thread in at a time
    public override void Write(char value)
    {
        if (value == '\n')
        {
            var line = _line.ToString().TrimEnd('\r');
            _line.Clear();
            if (line.Length > 0) log(line);
        }
        else _line.Append(value);
    }
}
