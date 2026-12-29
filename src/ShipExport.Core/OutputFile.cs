using System.Text;
using SfsReader;

namespace ShipExport.Core;

/// <summary>The one place where files are written. Nothing is written into the game's Data folder, over an input, or over a
/// file that is there already unless the caller says so, and a stopped write leaves no half file.</summary>
public static class OutputFile
{
    /// <summary>Checks an output folder and makes it.</summary>
    /// <exception cref="UserError">Files must not be written there.</exception>
    public static string Folder(string path)
    {
        if (OutPath.FolderProblem(path) is { } why) throw new UserError($"Nothing can be written to {path}: {why}. Pick another folder.");
        var full = Path.GetFullPath(OutPath.Folder(path));
        for (string? up = full; up != null; up = Path.GetDirectoryName(up))
            if (SfsReader.GameData.HasFile(up, Game.MainPlugin))
                throw new UserError($"{full} is in the game's Data folder, and this program never writes there. Pick another folder.");
        Directory.CreateDirectory(full);
        return full;
    }

    /// <summary>Writes a file whole or not at all.</summary>
    public static void Write(string path, ReadOnlySpan<byte> bytes, bool replace)
    {
        if (!replace && File.Exists(path)) throw new UserError($"{path} is already there, and it isn't replaced. Pick another folder, or move the file.");
        var temp = Beside(path);
        try
        {
            using (var f = new FileStream(temp, FileMode.CreateNew, FileAccess.Write)) f.Write(bytes);
            File.Move(temp, path, overwrite: replace);
        }
        finally { File.Delete(temp); }
    }

    /// <summary>A new name in the file's folder, to write to first. Nobody can know it before, so nobody can put a link there that
    /// leads to another file, and no file of the user's has it.</summary>
    static string Beside(string path) => Path.Combine(Path.GetDirectoryName(path)!, Path.GetFileNameWithoutExtension(Path.GetRandomFileName()) + ".part" + Path.GetExtension(path));

    public static void Write(string path, string text, bool replace) => Write(path, Encoding.UTF8.GetBytes(text), replace);

    /// <summary>Writes these ships as ship files into a folder.</summary>
    /// <returns>the files, in the same order</returns>
    public static IReadOnlyList<string> WriteShips(IReadOnlyList<ShipDesign> ships, string folder) =>
        WriteNew(folder, [.. ShipFile.FileNames(ships.Select(s => s.Name)).Zip(ships, (name, s) => (name, s.Bytes))], "ship file");

    /// <summary>Lets something else write one new file into a folder, whole or not at all.</summary>
    /// <param name="what">what it is, for the message</param>
    /// <param name="write">gets the path to write to, which has the file's own ending</param>
    /// <returns>the file</returns>
    internal static string WriteNew(string folder, string name, string what, Action<string> write)
    {
        var path = Path.Combine(Folder(folder), name);
        if (File.Exists(path)) throw new UserError($"{path} is already there, and no {what} is replaced. Pick another folder, or move the file.");
        var temp = Beside(path);
        try
        {
            write(temp);
            File.Move(temp, path);
        }
        finally { File.Delete(temp); }
        return path;
    }

    /// <summary>Writes new files into a folder. All names are checked before the first one is written.</summary>
    /// <param name="what">what one of them is, for the message</param>
    internal static IReadOnlyList<string> WriteNew(string folder, IReadOnlyList<(string Name, byte[] Bytes)> files, string what)
    {
        folder = Folder(folder);
        var paths = files.Select(f => Path.Combine(folder, f.Name)).ToList();
        if (paths.FirstOrDefault(File.Exists) is { } there) throw new UserError($"{there} is already there, and no {what} is replaced. Nothing was written. Pick another folder, or move the file.");
        for (int i = 0; i < files.Count; i++) Write(paths[i], files[i].Bytes, replace: false);
        return paths;
    }
}
