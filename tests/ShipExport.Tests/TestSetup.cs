using System.Runtime.CompilerServices;
using SfModCheck;
using ShipExport.Core;
using ShipExport.Core.Cli;
using ShipExport.Core.Logging;
using ShipExport.Core.Platform;

// sf-mod-check's code keeps static lookup tables, so tests run one at a time.
[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace ShipExport.Tests;

/// <summary>A test's own temp folder, with made-up saves. sf-mod-check's caches point into it, never at the user's own.</summary>
public class Sandbox : IDisposable
{
    /// <summary>The character's name in every made-up save. It must stay out of every output.</summary>
    public const string Pilot = "Quill Farrow";

    public string Dir { get; } = Directory.CreateTempSubdirectory("sse-test-").FullName;
    public Logger Log { get; }
    public AppPaths Paths { get; }

    public Sandbox()
    {
        LearnedCache.Root = Path.Combine(Dir, "caches");
        Log = new(Path.Combine(Dir, "run.log"), console: null);
        Paths = new(Path.Combine(Dir, "cfg"), Path.DirectorySeparatorChar);
    }

    public string At(params string[] parts) => Path.Combine([Dir, .. parts]);

    /// <summary>Writes a save with the ship of MadeUpGame under a name, and one ship that isn't the player's.</summary>
    /// <param name="file">the save's name, in the game's style with the character in it</param>
    /// <param name="move">moves one part, which makes another layout</param>
    /// <param name="twin">the number of a second ship of the player's with this name and fewer parts</param>
    /// <param name="quest">the ships in the ship quest's list, when it differs from the game's own list</param>
    /// <param name="noList">leaves out the game's own list</param>
    public string Save(string file, string ship = "Star Runner", float move = 0, byte version = 153, uint id = 0x812, uint? twin = null, uint[]? quest = null, bool noList = false)
    {
        uint[] owned = twin is { } second ? [id, second] : [id];
        const uint none = uint.MaxValue;
        uint[] kinds = [MadeUpGame.Cockpit, MadeUpGame.Reactor, MadeUpGame.Engine, MadeUpGame.Gear, MadeUpGame.Bay, MadeUpGame.GravDrive, MadeUpGame.Docker, MadeUpGame.Weapon, MadeUpGame.Hull];
        var parts = kinds.Select((k, i) => MadeUpSave.Part(k, (0, 8f * i + (i == 1 ? move : 0), 0), paint: i == 0)).ToArray();
        var save = new FakeSave
        {
            Player = Pilot, SaveVersion = version, Groups = [(8, 1), (0, 2)],
            Records = [MadeUpSave.Quest([(16, 2, id), .. (quest ?? owned).Select(q => (18u, 2u, q))]), .. owned.Select(o => MadeUpSave.CreatedShip(o, 0x900)), MadeUpSave.CreatedShip(0x850, 0x900)],
            ShipCells = noList ? null : MadeUpSave.Owned(owned),
            ShipLists = MadeUpSave.Lists([MadeUpSave.Ship(id, ship, [7, none, none], parts), .. twin is { } u ? [MadeUpSave.Ship(u, ship, [7, none, none], parts[..8])] : Array.Empty<byte[]>(), MadeUpSave.Ship(0x850, "Someone Elses", [none, none, none], parts[..2])]),
        };
        var path = At("saves", file);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, MadeUpSave.Pack(save.Build()));
        return path;
    }

    /// <summary>Runs a command as Program does.</summary>
    public (int Code, string Out, string Err) Run(params string[] args)
    {
        var (o, e) = (new StringWriter(), new StringWriter());
        int code = new Commands(o, e, Log, Paths).Run(args);
        return (code, o.ToString(), e.ToString());
    }

    /// <summary>The folder's text files and plugins, and the log, must not name the character, the save or the Windows account.</summary>
    public void NothingPrivateIn(string folder)
    {
        // The account's name is looked for as it is written: GitHub's Linux account is "runner", and a made-up ship is "Star Runner".
        (string Word, StringComparison How)[] secrets = [(Pilot, StringComparison.OrdinalIgnoreCase), ("Quill", StringComparison.OrdinalIgnoreCase),
            ("Save12_", StringComparison.OrdinalIgnoreCase), (Environment.UserName.Length > 3 ? Environment.UserName : Pilot, StringComparison.Ordinal)];
        foreach (var file in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Where(f => !f.EndsWith(".zip")))
        {
            var bytes = ReadShared(file);
            foreach (var text in new[] { System.Text.Encoding.UTF8.GetString(bytes), System.Text.Encoding.Unicode.GetString(bytes) })
                foreach (var (s, how) in secrets) Assert.False(text.Contains(s, how), $"{Path.GetFileName(file)} has \"{s}\"");
        }
    }

    static byte[] ReadShared(string file)
    {
        using var f = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var all = new byte[f.Length];
        f.ReadExactly(all);
        return all;
    }

    public virtual void Dispose()
    {
        Log.Dispose();
        Directory.Delete(Dir, true);
        GC.SuppressFinalize(this);
    }
}

static class Repo
{
    /// <summary>The repo's folder, from this file's own path.</summary>
    public static readonly string Root = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(ThisFile())!, "..", ".."));

    static string ThisFile([CallerFilePath] string path = "") => path;
}

/// <summary>The parts of a made-up save that hold ships, in the layout of sf-save-reader's FORMAT.md.</summary>
static class MadeUpSave
{
    const uint ShipQuest = 0x174A2;

    public static byte[] Part(uint form, (float X, float Y, float Z) at, bool paint = false)
    {
        var w = new Writer().Id(1, form).F32(at.X).F32(at.Y).F32(at.Z).F32(0).F32(0).F32(0).U32(paint ? 1u : 0).U32(3);
        for (int i = 0; i < 9; i++) w.F32(paint && i < 3 ? (i + 2) / 10f : 0);
        return w.ToArray();
    }

    public static byte[] Ship(uint id, string name, uint[] groups, byte[][] parts)
    {
        var w = new Writer().Id(2, id).U16(0).Id(1, 0x900).Id(2, 0xB00).U32(3).U32(groups[0]).U32(groups[1]).U32(groups[2]).U32((uint)parts.Length);
        foreach (var p in parts) w.Bytes(p);
        return w.Str32(name).U32(uint.MaxValue).ToArray();
    }

    /// <summary>An empty template list, then the ships.</summary>
    public static byte[] Lists(params byte[][] ships)
    {
        var w = new Writer().U32(0).U32((uint)ships.Length);
        foreach (var s in ships) w.Bytes(s);
        return w.ToArray();
    }

    /// <summary>The game's own list of the player's ships, the first one as the home ship: 27 empty lists, then the list of owners with
    /// the player in it.</summary>
    public static byte[] Owned(params uint[] ships)
    {
        var w = new Writer().Bytes(new byte[27 * 4]).U32(1).Id(1, 0x14).U16(0).Id(2, ships[0]).U32((uint)ships.Length);
        foreach (var s in ships) w.Id(2, s);
        return w.Id(0, 0).U32(0).ToArray();
    }

    /// <summary>The quest with a second list of the player's ships: alias 16 is the home ship, and 18 holds the ships.</summary>
    public static byte[] Quest(params (uint Id, uint Kind, uint Payload)[] aliases)
    {
        var data = new Writer().U8(0).U16(0).U32((uint)aliases.Length);
        foreach (var a in aliases) data.U32(a.Id).U8(0);
        data.U32(0).U8(0);
        var w = new Writer().U8(0x02 | 0x08 | 0x20).Ref(1, ShipQuest).U32(0x10000000).Vsval((uint)aliases.Length + 1).Vsval((uint)data.Length).Ref(1, ShipQuest);
        foreach (var a in aliases) w.Ref(a.Kind, a.Payload);
        return w.Bytes(data.ToArray()).ToArray();
    }

    public static byte[] CreatedShip(uint id, uint template) =>
        new Writer().U8(0x0A).Ref(2, id).U32(0x80000001).Vsval(3).Ref(1, 0x800).Ref(1, template).Ref(2, id).ToArray();

    /// <summary>The save file around the body, with one stored chunk.</summary>
    public static byte[] Pack(byte[] inner)
    {
        var file = new Writer().Ascii("BCPS").U32(1).U64(0x48).U64(0).U64(0x100).U64((ulong)inner.Length).U64(0).U32(0x40000).U32(0).U32(16).U32(0).U32(0).Ascii("ZIP ").U32((uint)inner.Length);
        file.Bytes(new byte[0x100 - file.Length]).Bytes(inner);
        return file.Bytes(new byte[(16 - file.Length % 16) % 16]).ToArray();
    }
}
