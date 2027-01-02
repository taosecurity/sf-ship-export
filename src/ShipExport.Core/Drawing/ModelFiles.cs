using System.Buffers.Binary;
using System.Numerics;
using System.Text;
using System.Text.RegularExpressions;
using SfModCheck;

namespace ShipExport.Core.Drawing;

/// <summary>The triangles of one model, three corners each, in the model's own space.</summary>
internal sealed record ModelShape(Vector3[] Solid, Vector3[] Glass);

/// <summary>Finds and reads the game's models (.nif with its .mesh files): loose files first, then the archives of mods, then
/// the game's own. A port of model_render.py in our sf-pex-tools; tests keep the pictures equal.</summary>
internal sealed partial class ModelFiles : IDisposable
{
    /// <summary>The largest model file read; the game's own largest ship model is under 20 MB.</summary>
    const long MaxFile = 64 << 20;
    /// <summary>In meters. A ship is far smaller, so a point past this is damage.</summary>
    public const float MaxPosition = 10_000;

    readonly Dictionary<string, string> loose = new(StringComparer.Ordinal);
    readonly Dictionary<string, (FileStream File, Ba2Command.Index Index, Ba2Command.Item Item)> packed = new(StringComparer.Ordinal);
    readonly List<FileStream> open = [];
    readonly Dictionary<string, ModelShape?> shapes = new(StringComparer.Ordinal);
    readonly Dictionary<string, (Vector3[] Points, ushort[] Corners)> meshes = new(StringComparer.Ordinal);

    /// <summary>The archives that couldn't be read, and why.</summary>
    public List<string> Skipped { get; } = [];

    public ModelFiles(IReadOnlyList<string> folders)
    {
        foreach (var folder in folders)
        {
            foreach (var top in Directory.EnumerateDirectories(folder).Where(d => Path.GetFileName(d).ToUpperInvariant() is "MESHES" or "GEOMETRIES"))
                foreach (var file in Directory.EnumerateFiles(top, "*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true }))
                    loose.TryAdd(Key(Path.GetRelativePath(folder, file)), file);
        }
        // A mod's archives before the game's. Among them the last by name wins, which is a guess: the load order isn't known here.
        var archives = folders.SelectMany(f => Directory.EnumerateFiles(f)).Where(f => f.EndsWith(".ba2", StringComparison.OrdinalIgnoreCase))
            .OrderBy(a => Path.GetFileName(a).StartsWith("Starfield - ", StringComparison.OrdinalIgnoreCase))
            .ThenByDescending(a => Path.GetFileName(a).ToUpperInvariant(), StringComparer.Ordinal).ToList();
        var read = new (Ba2Command.Index Index, List<(string Key, Ba2Command.Item Item)> Models)?[archives.Count];
        var why = new string?[archives.Count];
        Parallel.For(0, archives.Count, i =>
        {
            try
            {
                if (Ba2Names.Type(archives[i]) == "DX10") return;   // only textures, and the longest lists
                var index = Ba2Command.Read(archives[i]);
                List<(string, Ba2Command.Item)> models = [];
                foreach (var item in index.Items)
                {
                    string key = Key(item.RawName);
                    if (key.StartsWith("MESHES/", StringComparison.Ordinal) || key.StartsWith("GEOMETRIES/", StringComparison.Ordinal)) models.Add((key, item with { RawName = "", Name = "" }));
                }
                read[i] = (index with { Items = [] }, models);   // a list of names is large, so only the models' part of it is kept
            }
            catch (Exception e) when (UserError.IsExpected(e)) { why[i] = $"{Path.GetFileName(archives[i])}: {e.Message}"; }
        });
        Skipped.AddRange(why.OfType<string>());
        for (int i = 0; i < archives.Count; i++)
        {
            if (read[i] is not { Models.Count: > 0 } r) continue;
            var file = new FileStream(archives[i], FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            open.Add(file);
            foreach (var (key, item) in r.Models) packed.TryAdd(key, (file, r.Index, item));
        }
    }

    static string Key(string name) => string.Join('/', name.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries)).ToUpperInvariant();

    byte[]? Find(string key)
    {
        if (loose.TryGetValue(key, out var path))
            return new FileInfo(path).Length <= MaxFile ? File.ReadAllBytes(path) : throw new InvalidDataException($"{path} is larger than {MaxFile >> 20} MB");
        return packed.TryGetValue(key, out var p) ? Ba2Command.EntryBytes(p.File, p.Index, p.Item, MaxFile) : null;
    }

    /// <summary>A model's visible triangles.</summary>
    /// <param name="problem">why there are none: the file is missing or damaged; null when it has just nothing to draw</param>
    public ModelShape? Load(string model, out string? problem)
    {
        problem = null;
        string key = Key(model);
        if (!key.StartsWith("MESHES/", StringComparison.Ordinal)) key = "MESHES/" + key;
        if (shapes.TryGetValue(key, out var known)) { if (known == null) problem = "it can't be read"; return known; }
        try
        {
            shapes[key] = null;
            if (Find(key) is not { } data) { problem = "there is no such file"; return null; }
            return shapes[key] = Read(data, model);
        }
        catch (Exception e) when (e is InvalidDataException or IOException) { problem = e.Message; return null; }
    }

    static InvalidDataException Damaged(string label, string why) => new($"{label} is damaged ({why})");

    /// <summary>Bounds-checked little-endian reads.</summary>
    ref struct Bytes(ReadOnlySpan<byte> data, string label)
    {
        readonly ReadOnlySpan<byte> all = data;
        public int Pos { get; private set; }
        public readonly int Left => all.Length - Pos;

        public ReadOnlySpan<byte> Raw(long n)
        {
            if (n < 0 || n > Left) throw Damaged(label, "it ends too soon, or a count in it is too large");
            var s = all.Slice(Pos, (int)n);
            Pos += (int)n;
            return s;
        }
        public byte U8() => Raw(1)[0];
        public ushort U16() => BinaryPrimitives.ReadUInt16LittleEndian(Raw(2));
        public uint U32() => BinaryPrimitives.ReadUInt32LittleEndian(Raw(4));
        public int I32() => BinaryPrimitives.ReadInt32LittleEndian(Raw(4));
        public float F32() => BinaryPrimitives.ReadSingleLittleEndian(Raw(4)) is var f && float.IsFinite(f) ? f : throw Damaged(label, "a position, rotation or scale isn't a number");
        public string Text(uint n) => Encoding.UTF8.GetString(Raw(n));
        public void Skip(long n) => Raw(n);
        /// <summary>A count of things that take at least this many bytes each.</summary>
        public int Count(uint n, int each) => n <= Left / each ? (int)n : throw Damaged(label, "a count in it is too large");
    }

    static (Vector3[], ushort[]) ReadMesh(ReadOnlySpan<byte> data, string label)
    {
        var r = new Bytes(data, label);
        if (r.U32() is > 2 and var version) throw new InvalidDataException($"{label} has mesh version {version}, which this program doesn't know");
        var corners = new ushort[r.Count(r.U32(), 2)];
        if (corners.Length % 3 != 0) throw Damaged(label, "its corners don't make whole triangles");
        int last = -1;
        for (int i = 0; i < corners.Length; i++) last = Math.Max(last, corners[i] = r.U16());
        double k = r.F32() / 32767.0;
        r.U32();   // weights per vertex
        var points = new Vector3[r.Count(r.U32(), 6)];
        if (last >= points.Length) throw Damaged(label, "a triangle uses a point that isn't there");
        for (int i = 0; i < points.Length; i++)
            points[i] = new((float)((short)r.U16() * k), (float)((short)r.U16() * k), (float)((short)r.U16() * k));
        return (points, corners);
    }

    [GeneratedRegex("(fiber|hour|science|magnifying|eye|sun|spy)[ _]?glass")]
    private static partial Regex NotGlass();

    /// <summary>Whether a surface is see-through, by its material's name.</summary>
    internal static bool IsGlass(string material)
    {
        material = NotGlass().Replace(material.ToLowerInvariant().Replace('/', '\\'), "");
        var file = material[(material.LastIndexOf('\\') + 1)..];
        return (file.Contains("glass") || (material.Contains("glass") && (file.Contains("clear") || file.Contains("transparent")))) && !material.Contains("opaque");
    }

    /// <summary>Reads a .nif: its blocks as a tree from block 0, without hidden ones, editor markers and decals.</summary>
    ModelShape Read(byte[] d, string model)
    {
        int newline = d.AsSpan(0, Math.Min(128, d.Length)).IndexOf((byte)'\n');
        if (newline < 0 || !d.AsSpan().StartsWith("Gamebryo File Format"u8)) throw new InvalidDataException($"{model} isn't a NIF model");
        var r = new Bytes(d.AsSpan(newline + 1), model);
        uint version = r.U32();
        byte endian = r.U8();
        r.U32();
        uint blocks = r.U32(), stream = r.U32();
        if (version != 0x14020007 || endian != 1 || stream < 170) throw new InvalidDataException($"{model} isn't a Starfield model");
        r.Skip(r.U8()); r.U32(); r.Skip(r.U8()); r.Skip(r.U8());
        var types = new string[r.U16()];
        for (int i = 0; i < types.Length; i++) types[i] = r.Text(r.U32());
        var kind = new string[r.Count(blocks, 6)];
        for (int i = 0; i < kind.Length; i++) kind[i] = (r.U16() & 0x7FFF) is var t && t < types.Length ? types[t] : throw Damaged(model, "a block has a type that isn't listed");
        var sizes = new uint[kind.Length];
        for (int i = 0; i < sizes.Length; i++) sizes[i] = r.U32();
        uint stringCount = r.U32();
        r.U32();
        var strings = new string[r.Count(stringCount, 4)];
        for (int i = 0; i < strings.Length; i++) strings[i] = r.Text(r.U32());
        r.Skip(4L * r.U32());
        var starts = new int[kind.Length];
        for (int i = 0; i < starts.Length; i++) { starts[i] = newline + 1 + r.Pos; r.Skip(sizes[i]); }
        string Named(int i) => i >= 0 && i < strings.Length ? strings[i] : "";
        Bytes Block(int i) => new(d.AsSpan(starts[i], (int)sizes[i]), model);

        List<Vector3> solid = [], glass = [];
        var seen = new HashSet<int>();
        var todo = new Stack<(int Block, double[] Turn, double[] Move, double Scale)>();
        if (kind.Length > 0) todo.Push((0, [1, 0, 0, 0, 1, 0, 0, 0, 1], [0, 0, 0], 1));
        while (todo.TryPop(out var parent))
        {
            var (i, turn, move, size) = parent;
            if ((kind[i] != "BSGeometry" && !kind[i].Contains("Node")) || !seen.Add(i)) continue;
            var b = Block(i);
            string name = Named(b.I32());
            b.Skip(4L * b.U32());
            b.I32();
            uint flags = b.U32();
            double[] t = [b.F32(), b.F32(), b.F32()], m = new double[9], rot = new double[9], pos = new double[3];
            for (int j = 0; j < 9; j++) m[j] = b.F32();
            // The game places a model without its root's own turn: of its models with a turned root, 726 fit the size stored in
            // their record only without the turn and 28 only with it. The root's scale does count (NOTES.md, 2027-01-02).
            if (i == 0) m = [1, 0, 0, 0, 1, 0, 0, 0, 1];
            double scale = size * b.F32();
            b.I32();
            if ((flags & 1) != 0 || name.Contains("editormarker", StringComparison.OrdinalIgnoreCase)) continue;
            for (int a = 0; a < 3; a++)
            {
                for (int c = 0; c < 3; c++) rot[3 * a + c] = turn[3 * a] * m[c] + turn[3 * a + 1] * m[3 + c] + turn[3 * a + 2] * m[6 + c];
                pos[a] = move[a] + size * (turn[3 * a] * t[0] + turn[3 * a + 1] * t[1] + turn[3 * a + 2] * t[2]);
            }
            if (kind[i] != "BSGeometry")
            {
                var children = new int[b.Count(b.U32(), 4)];
                for (int c = 0; c < children.Length; c++) children[c] = b.I32();
                if (kind[i] == "NiSwitchNode")
                {
                    b.U16();
                    int active = b.I32();
                    children = active >= 0 && active < children.Length ? [children[active]] : [];
                }
                for (int c = children.Length - 1; c >= 0; c--)
                {
                    if (children[c] >= kind.Length || children[c] < -1) throw Damaged(model, "it names a block that isn't there");
                    if (children[c] >= 0) todo.Push((children[c], rot, pos, scale));
                }
                continue;
            }
            b.Skip(40);   // its sphere and box
            b.I32();
            int shader = b.I32();
            b.I32();
            bool any = false;
            for (int slot = 0; slot < 4 && !any; slot++) if (b.U8() == 1) { b.Skip(12); any = true; }
            if (!any) continue;
            (Vector3[] Points, ushort[] Corners) mesh;
            if ((flags & 512) != 0) mesh = ReadMesh(b.Raw(b.Left), model);
            else
            {
                string key = Key(b.Text(b.U32()));
                if (!key.StartsWith("GEOMETRIES/", StringComparison.Ordinal)) key = "GEOMETRIES/" + key;
                if (!key.EndsWith(".MESH", StringComparison.Ordinal)) key += ".MESH";
                if (!meshes.TryGetValue(key, out mesh)) meshes[key] = mesh = ReadMesh(Find(key) ?? throw new InvalidDataException($"the mesh file {key} of {model} wasn't found"), key);
            }
            string material = shader >= 0 && shader < kind.Length ? Named(Block(shader).I32()) : "";
            if (material.Contains("decal", StringComparison.OrdinalIgnoreCase)) continue;
            var world = Array.ConvertAll(mesh.Points, v => new Vector3(
                (float)(scale * (rot[0] * v.X + rot[1] * v.Y + rot[2] * v.Z) + pos[0]),
                (float)(scale * (rot[3] * v.X + rot[4] * v.Y + rot[5] * v.Z) + pos[1]),
                (float)(scale * (rot[6] * v.X + rot[7] * v.Y + rot[8] * v.Z) + pos[2])));
            foreach (var v in world)
                if (!(Math.Abs(v.X) <= MaxPosition && Math.Abs(v.Y) <= MaxPosition && Math.Abs(v.Z) <= MaxPosition)) throw Damaged(model, "a point is too far away");
            var into = IsGlass(material) ? glass : solid;
            foreach (ushort c in mesh.Corners) into.Add(world[c]);
        }
        return new([.. solid], [.. glass]);
    }

    public void Dispose()
    {
        foreach (var f in open) f.Dispose();
    }
}
