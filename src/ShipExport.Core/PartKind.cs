using SfsReader;

namespace ShipExport.Core;

/// <summary>The parts of a ship that have one name and come from one plugin. A mirrored part has a record of its own and the same name.</summary>
/// <param name="Indexes">where they are in the ship's list of parts</param>
/// <param name="Lines">the statistics of one of them, without the bonuses of skills and crew</param>
public sealed record PartKind(string Name, string Plugin, IReadOnlySet<int> Indexes, IReadOnlyList<StatLine> Lines)
{
    public int Count => Indexes.Count;

    /// <summary>The keywords of a part's class in Starfield.esm, the same as ShipStats has for the ship's class.</summary>
    static readonly (string Class, uint Keyword)[] Classes = [("A", 0x26FE57), ("B", 0x26FE56), ("C", 0x26FE55), ("M", 0x26FE54)];

    internal static IReadOnlyList<PartKind> Of(ShipDesign design, Game game, GameData reader, ShipStats stats)
    {
        var modules = stats.Modules.ToDictionary(m => m.Part.Id);
        return [.. design.Parts.Select((Part, Index) => (Part, Index))
            .GroupBy(x => (Name: x.Part.Name ?? game.NameOf(x.Part.Plugin, x.Part.LocalId) ?? $"{x.Part.LocalId:X6}", x.Part.Plugin))
            .Select(g => new PartKind(g.Key.Name, g.Key.Plugin, g.Select(x => x.Index).ToHashSet(), Numbers([.. g.Select(x => x.Part)], reader, stats, modules)))
            .OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase)];
    }

    static IReadOnlyList<StatLine> Numbers(IReadOnlyList<DesignPart> parts, GameData reader, ShipStats stats, IReadOnlyDictionary<int, EquipmentModule> modules)
    {
        var records = parts.Select(p => reader.ShipRecordOf(new(p.Plugin, p.LocalId))).OfType<ShipRecord>().Distinct().ToList();
        if (records.Count == 0) return [new(null, "This part isn't in the installed game.")];
        var lines = new List<StatLine>();
        // parts of one name can have different numbers, and then each number is named
        void Add(string label, IEnumerable<string?> values)
        {
            if (values.OfType<string>().Distinct().ToList() is { Count: > 0 } all) lines.Add(new(label, string.Join(" or ", all)));
        }
        Add("class", records.Select(r => Classes.LastOrDefault(c => r.Keywords.Contains(new(Game.MainPlugin, c.Keyword))).Class));
        foreach (var kind in ShipStats.Kinds.Where(k => k.Rule is not (StatRule.Crew or StatRule.TotalCargo)))
            Add(kind.Label, records.Select(r => r.Values.GetValueOrDefault(new(Game.MainPlugin, kind.ActorValue)) is not 0 and var v ? ShipFacts.Number(ShipStats.Shown(v)) : null));
        foreach (var g in stats.Weapons.Where(g => parts.Any(p => g.Parts.Contains(p.Id))).DistinctBy(g => g.Weapon))
        {
            string? Damage(uint type) => g.Numbers?.DamageTypes.GetValueOrDefault(new(Game.MainPlugin, type)) is > 0 and var d ? ShipFacts.Number(d) : null;
            Add("hull damage", [g.Missile ? "not known" : g.Numbers?.Damage is { } hull ? ShipFacts.Number(hull) : null]);
            Add("shield damage", [Damage(ShipStats.ShieldDamage)]);
            Add("EM damage", [Damage(ShipStats.EmDamage)]);
            Add("power", [g.PowerEach is { } power ? ShipFacts.Number(power) : null]);
        }
        Add("effects", parts.Where(p => modules.ContainsKey(p.Id)).Select(p => ShipFacts.Effects(modules[p.Id]).Trim(' ', '(', ')')).Select(e => e.Length > 0 ? e : null));
        return lines;
    }
}
