using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using ShipExport.Core.Build;
using SfsReader;

namespace ShipExport.Core;

/// <summary>One part of a ship. Paint has three entries (null: the part's own color), or is null when none is set.</summary>
public sealed record DesignPart(int Id, string Plugin, uint LocalId, string? Name, float[] Position, float[] Rotation, float[]?[]? Paint);

/// <summary>One ship as a ship file holds it. A ship from a save is turned into a ship file first, so that everything after
/// that (details, pictures, mods) works the same for both. It never holds a character's or a save's name.</summary>
public sealed class ShipDesign
{
    public const string Extension = ShipFile.Extension;
    /// <summary>A ship file is about 12 KB for 50 parts.</summary>
    const long MaxFile = 32 << 20;

    /// <summary>The ship file.</summary>
    public byte[] Bytes { get; }
    public string Name { get; }
    /// <summary>Who designed the ship, when the file says so.</summary>
    public string? Designer { get; }
    public string? GameVersion { get; }
    public IReadOnlyList<int?> WeaponGroups { get; }
    public IReadOnlyList<DesignPart> Parts { get; }
    /// <summary>The objects inside, and how many of them were placed in decorating mode.</summary>
    public int Decorations { get; }
    public int PlacedDecorations { get; }
    /// <summary>The plugins that the parts and the objects inside come from.</summary>
    public IReadOnlyList<string> Plugins { get; }
    /// <summary>The plugins that the parts alone come from: a mod without decorations needs only these.</summary>
    public IReadOnlyList<string> PartPlugins => [.. Parts.Select(p => p.Plugin).Distinct(StringComparer.OrdinalIgnoreCase)];
    /// <summary>The save's plugins in load order, or null for a ship file.</summary>
    public IReadOnlyList<(string Name, string Kind)>? LoadOrder { get; init; }
    /// <summary>What the save doesn't tell about this ship.</summary>
    public IReadOnlyList<string> Notes { get; init; } = [];

    ShipDesign(byte[] bytes, JsonElement root)
    {
        Bytes = bytes;
        string? Text(JsonElement e, string field) => e.TryGetProperty(field, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        static float[] Numbers(JsonElement e) => [.. e.EnumerateArray().Select(n => n.GetSingle())];
        Name = Text(root, "name")!;
        Designer = Text(root, "designer") is { } d && !string.IsNullOrWhiteSpace(d) ? d : null;
        GameVersion = Text(root, "gameVersion");
        WeaponGroups = [.. root.GetProperty("weaponGroups").EnumerateArray().Select(g => g.ValueKind == JsonValueKind.Null ? (int?)null : g.GetInt32())];
        Parts = [.. root.GetProperty("parts").EnumerateArray().Select(p =>
        {
            var (id, plugin) = Key(p.GetProperty("part").GetString()!);
            float[]?[]? paint = p.TryGetProperty("paint", out var c) && c.ValueKind == JsonValueKind.Array ? [.. c.EnumerateArray().Select(Color)] : null;
            // a ship file of 0.1.4 or older can hold names with the tag that the game leaves out
            return new DesignPart(p.GetProperty("id").GetInt32(), plugin, id, Text(p, "name") is { } name ? GameData.WithoutTag(name) : null, Numbers(p.GetProperty("position")), Numbers(p.GetProperty("rotation")), paint);
        })];
        var inside = root.GetProperty("decorations").EnumerateArray().ToList();
        (Decorations, PlacedDecorations) = (inside.Count, inside.Count(o => o.GetProperty("placed").GetBoolean()));
        Plugins = [.. PartPlugins.Concat(inside.Select(o => Key(o.GetProperty("item").GetString()!).Plugin)).Distinct(StringComparer.OrdinalIgnoreCase)];
    }

    static (uint Id, string Plugin) Key(string key)
    {
        int colon = key.IndexOf(':');
        return (uint.Parse(key.AsSpan(0, colon), NumberStyles.HexNumber, CultureInfo.InvariantCulture), key[(colon + 1)..]);
    }

    static float[]? Color(JsonElement c)
    {
        if (c.ValueKind == JsonValueKind.Array) return [.. c.EnumerateArray().Select(n => n.GetSingle())];
        if (c.ValueKind != JsonValueKind.String) return null;
        uint rgb = uint.Parse(c.GetString().AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture);   // "#RRGGBB", typed by a person
        return [(rgb >> 16 & 255) / 255f, (rgb >> 8 & 255) / 255f, (rgb & 255) / 255f];
    }

    /// <summary>Reads a ship file. <paramref name="label"/> names it in a message.</summary>
    /// <exception cref="UserError">The file has mistakes; the message lists the first ones with their lines.</exception>
    public static ShipDesign Read(byte[] bytes, string label, IReadOnlyList<(string, string)>? loadOrder = null, IReadOnlyList<string>? notes = null)
    {
        var mistakes = Builder.Mistakes(bytes);
        if (mistakes.Count > 0)
            throw new UserError($"{label} can't be used as a ship file: {string.Join(" ", mistakes.Take(3).Select(m => $"Line {m.Line}: {m.Message}"))}"
                                + (mistakes.Count > 3 ? $" ({mistakes.Count - 3} more)" : ""));
        ReadOnlyMemory<byte> json = bytes.AsSpan().StartsWith(Encoding.UTF8.Preamble) ? bytes.AsMemory(3) : bytes;
        using var doc = JsonDocument.Parse(json, new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
        return new(bytes, doc.RootElement) { LoadOrder = loadOrder, Notes = notes ?? [] };
    }

    public static ShipDesign Load(string path)
    {
        if (new FileInfo(path) is { Exists: true, Length: > MaxFile }) throw new UserError($"{Path.GetFileName(path)} is larger than {MaxFile >> 20} MB, so it isn't a ship file.");
        return Read(File.ReadAllBytes(path), Path.GetFileName(path));
    }

    /// <summary>Reads a listed ship whole, from its ship file or its save.</summary>
    /// <param name="names">as for <see cref="FromSave"/></param>
    public static ShipDesign Open(ShipInSave ship, Game? names = null) => ship.IsFile ? Load(ship.File) : FromSave(ship, names);

    /// <summary>Reads one ship from its save again and makes its ship file.</summary>
    /// <param name="names">Gives the parts their names in the game; null leaves them out, which is faster.</param>
    public static ShipDesign FromSave(ShipInSave ship, Game? names = null)
    {
        var (container, save) = SaveFile.Open(ship.File);
        var body = SaveBody.Parse(container.Inner, save);
        var custom = CustomShips.Read(container.Inner, save, body);
        if (custom.Find(ship.FormId) is not { } found) throw new UserError("The save has no part list for this ship any more. Open the save again.");
        if (ShipFile.Problem(found) is { } why) throw new UserError($"This ship can't be exported: {why}.");
        var notes = new List<string>();
        var undecoded = new List<string>();
        List<ShipObject> inside = [];
        if (custom.Cells.TryGetValue(ship.FormId, out var cell))
        {
            var all = ShipObject.In(container.Inner, body, new HashSet<uint> { cell.FormId }, undecoded)[cell.FormId].ToList();
            inside = ShipFile.Decorations(all);
            if (undecoded.Count > 0) notes.Add($"{undecoded.Count} object(s) inside can't be read, so they are left out.");
            if (all.Count(o => !o.Removed) - inside.Count is > 0 and var unnamed) notes.Add($"{unnamed} more object(s) are inside, but the save doesn't say what they are.");
        }
        else notes.Add("The save doesn't say what is inside this ship.");
        var name = names?.NamesOf(found.Parts.Select(p => p.Form).Concat(inside.Select(o => o.Base!.Value)));
        var text = ShipFile.Text(found, inside, save.CurrentGameVersion, $"{ProductInfo.Command} {ProductInfo.Version}", name);
        var design = Read(Encoding.UTF8.GetBytes(text), $"\"{found.Name}\"", [.. save.Plugins.Select(p => (p.Name, p.Kind))], notes);
        return ship.Mine && !ship.OwnerUnknown ? design : design.With("designer", ModShip.Unknown);   // so that a mod made from its file asks for permission too
    }

    /// <summary>The same ship with another text in one of the file's own fields ("name" or "designer"). The rest of the file
    /// stays as it is, byte for byte.</summary>
    public ShipDesign With(string field, string? value)
    {
        var reader = new Utf8JsonReader(Bytes, new JsonReaderOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
        var text = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(value, Plain));
        while (reader.Read())
        {
            if (reader.CurrentDepth != 1 || reader.TokenType != JsonTokenType.PropertyName || !reader.ValueTextEquals(field)) continue;
            reader.Read();
            return Read([.. Bytes.AsSpan(0, (int)reader.TokenStartIndex), .. text, .. Bytes.AsSpan((int)reader.BytesConsumed)], $"\"{Name}\"", LoadOrder, Notes);
        }
        int open = Array.IndexOf(Bytes, (byte)'{') + 1;   // a ship file may leave "designer" out
        return Read([.. Bytes.AsSpan(0, open), .. Encoding.UTF8.GetBytes($"\n  \"{field}\": "), .. text, (byte)',', .. Bytes.AsSpan(open)], $"\"{Name}\"", LoadOrder, Notes);
    }

    static readonly JsonSerializerOptions Plain = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>The ship as sf-save-reader describes one, for its statistics.</summary>
    internal CustomShip ToCustomShip()
    {
        FormRef Form(DesignPart p, int i) => new() { FormId = (uint)i + 1, Plugin = p.Plugin, LocalId = p.LocalId };
        return new(default, default, WeaponGroups, [.. Parts.Select((p, i) => new ShipPart(p.Id, Form(p, i), p.Position, p.Rotation, 0, []))], Name);
    }

    /// <summary>The same text for every ship that looks the same: parts, places and paint.</summary>
    public string LookKey { get => field ??= Look(Parts.Select(p => (p.Plugin, p.LocalId, (IReadOnlyList<float>)p.Position, (IReadOnlyList<float>)p.Rotation, (IReadOnlyList<float[]?>?)p.Paint)), WeaponGroups); }

    /// <summary>Places count from the first part, because the game can put the same ship a little higher or lower.</summary>
    internal static string Look(IEnumerable<(string Plugin, uint LocalId, IReadOnlyList<float> Position, IReadOnlyList<float> Rotation, IReadOnlyList<float[]?>? Paint)> parts, IReadOnlyList<int?> groups)
    {
        var text = new StringBuilder();
        IReadOnlyList<float>? first = null;
        static string Short(double v, int digits) => (Math.Round(v, digits) + 0.0).ToString($"F{digits}", CultureInfo.InvariantCulture);
        foreach (var (plugin, id, position, rotation, paint) in parts)
        {
            first ??= position;
            text.Append(CultureInfo.InvariantCulture, $"{plugin.ToLowerInvariant()}:{id:X}|");
            for (int i = 0; i < 3; i++) text.Append(Short(position[i] - first[i], 2)).Append('|').Append(Short(rotation[i], 2)).Append('|');
            foreach (var c in paint ?? []) text.Append(c == null ? "-" : string.Join(',', c.Select(v => Short(v, 3)))).Append('|');
            text.Append('\n');
        }
        foreach (var g in groups) text.Append(g?.ToString(CultureInfo.InvariantCulture) ?? "-").Append('|');
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString())))[..32];
    }
}
