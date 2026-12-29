using System.Text.Json;

namespace ShipExport.Core.Drawing;

/// <summary>Keeps drawn pictures, because drawing takes some seconds. The folder can be deleted at any time.</summary>
/// <param name="failed">is told why pictures couldn't be kept or read; without them they are drawn again</param>
public sealed class PictureCache(string folder, Action<Exception>? failed = null)
{
    /// <summary>A ship's pictures take up to 4 MB.</summary>
    const int Most = 100;
    const string About = "about.json";
    sealed record Info(string Size, IReadOnlyList<string> Notes, IReadOnlyList<string> Names);

    public PictureSet? Read(string key)
    {
        var from = Path.Combine(folder, key);
        try
        {
            if (!File.Exists(Path.Combine(from, About))) return null;
            var info = JsonSerializer.Deserialize<Info>(File.ReadAllText(Path.Combine(from, About)))!;
            var set = new PictureSet([.. info.Names.Select(n => new NamedPicture(n, File.ReadAllBytes(Path.Combine(from, n + ".png")), File.ReadAllBytes(Path.Combine(from, n + "-white.png"))))], info.Size, info.Notes);
            Directory.SetLastWriteTimeUtc(from, DateTime.UtcNow);   // the ones not looked at for longest go first
            return set;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            failed?.Invoke(e);
            return null;   // they are drawn again
        }
    }

    /// <summary>Keeps the pictures. A full disk or a folder that can't be written only means that they are drawn again.</summary>
    public void Write(string key, PictureSet set)
    {
        var part = Path.Combine(folder, key + ".part");
        try
        {
            if (Directory.Exists(part)) Directory.Delete(part, true);
            Directory.CreateDirectory(part);
            foreach (var p in set.Pictures)
            {
                File.WriteAllBytes(Path.Combine(part, p.Name + ".png"), p.Png);
                File.WriteAllBytes(Path.Combine(part, p.Name + "-white.png"), p.White);
            }
            File.WriteAllText(Path.Combine(part, About), JsonSerializer.Serialize(new Info(set.Size, set.Notes, [.. set.Pictures.Select(p => p.Name)])));
            if (Directory.Exists(Path.Combine(folder, key))) Directory.Delete(Path.Combine(folder, key), true);   // it couldn't be read
            Directory.Move(part, Path.Combine(folder, key));
            foreach (var old in new DirectoryInfo(folder).GetDirectories().OrderByDescending(d => d.LastWriteTimeUtc).Skip(Most)) old.Delete(true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { failed?.Invoke(e); }
    }
}
