using System.Globalization;
using SfsReader;

namespace ShipExport.Core;

public sealed record Fact(string Heading, string Label, string Value);

/// <summary>One line of the statistics on a picture.</summary>
/// <param name="Label">null: the line has none, or goes on from the one above</param>
/// <param name="End">what stands at the right edge</param>
public sealed record StatLine(string? Label, string Value, string End = "");

/// <summary>The statistics that stand on a picture, in the groups they stand in.</summary>
public sealed record StatBlock(IReadOnlyList<StatLine> Ship, IReadOnlyList<StatLine> Systems, IReadOnlyList<StatLine> Weapons, IReadOnlyList<StatLine> Equipment)
{
    public IEnumerable<StatLine> All => [.. Ship, .. Systems, .. Weapons, .. Equipment];
}

/// <summary>A plugin that a ship's parts come from.</summary>
public sealed record NeededPlugin(string Name, bool Official, bool Installed);

/// <summary>A ship's statistics from the game's records, as the ship builder shows them without the bonuses of skills and crew.</summary>
public sealed class ShipFacts
{
    /// <summary>The ship's class (A, B, C or M), or null when no part has one.</summary>
    public string? Class { get; }
    public IReadOnlyList<Fact> Facts { get; }
    /// <summary>The parts that the game's files don't have. The statistics leave them out.</summary>
    public int PartsNotFound { get; }
    public IReadOnlyList<NeededPlugin> Needs { get; }
    public IReadOnlyList<string> Notes { get; }
    /// <summary>The short form for the pictures and the movie.</summary>
    public StatBlock Stats { get; }
    /// <summary>The ship's parts, one line for each name and plugin, by name.</summary>
    public IReadOnlyList<PartKind> Parts { get; }

    /// <summary>What the program can't work out, so nobody takes a missing number for zero.</summary>
    public const string NotKnown = "Not known: price and missile damage.";

    static readonly (string Heading, string[] Keys)[] Shown =
    [
        ("Core", ["hull", "mass", "reactorPower", "repairRate"]),
        ("Defense", ["shieldHealth", "scanJammer"]),
        ("Capacity", ["totalCargo", "fuel", "passengerSlots", "crew"]),
        ("Movement", ["topSpeed", "boostSpeed", "engineThrust", "maneuveringThrust", "gravJumpThrust"]),
    ];

    public ShipFacts(ShipDesign design, Game game)
    {
        var reader = game.Reader(design.LoadOrder);
        var ship = design.ToCustomShip();
        game.NamesOf(ship.Parts.Where((_, i) => design.Parts[i].Name == null).Select(p => p.Form));   // all at once: one by one, each reads the plugin again
        var stats = new ShipStats(ship, reader);
        Class = stats.Class;
        PartsNotFound = stats.NotFound.Count;
        Needs = [.. design.PartPlugins.Select(p => new NeededPlugin(p, Game.IsOfficial(p), game.Has(p))).OrderByDescending(p => p.Official).ThenBy(p => p.Name, StringComparer.OrdinalIgnoreCase)];

        var facts = new List<Fact> { new("Ship", "Class", Class ?? "none"), new("Ship", "Parts", Number(design.Parts.Count)) };
        var values = stats.All().ToDictionary(v => v.Kind.Key);
        foreach (var (heading, keys) in Shown)
        {
            if (heading == "Movement") facts.AddRange([new(heading, "Jump range", Jump(stats)), new(heading, "Mobility", Mobility(stats)), new(heading, "Landing gear", Landing(stats))]);
            foreach (var key in keys)
            {
                var v = values[key];
                facts.Add(key == "totalCargo" ? new(heading, "Cargo", $"{Number(v.Value)}, {Number(stats.Whole(ShipStats.ShieldedCargo))} of it shielded")
                    : new(heading, char.ToUpperInvariant(v.Kind.Label[0]) + v.Kind.Label[1..], Number(v.Value)));
            }
        }
        foreach (var g in stats.Weapons)
        {
            string name = g.Weapon is { } w ? game.NameOf(w.Plugin, w.LocalId) ?? w.ToString() : "unknown weapon";
            var about = new List<string> { $"{g.Parts.Count} x {name}" };
            if (g.Numbers?.Damage is { } hull) about.Add($"hull damage {Number(hull)}");
            if (g.Numbers?.DamageTypes.TryGetValue(new(Game.MainPlugin, ShipStats.ShieldDamage), out uint shield) == true) about.Add($"shield damage {Number(shield)}");
            if (g.Numbers?.DamageTypes.TryGetValue(new(Game.MainPlugin, ShipStats.EmDamage), out uint em) == true && em > 0) about.Add($"EM damage {Number(em)}");
            if (g.PowerTotal is { } power) about.Add($"power {Number(power)}");
            facts.Add(new("Weapons", $"Group {g.Number}", string.Join(", ", about)));
        }
        string ModuleName(EquipmentModule m) => game.NameOf(m.Part.Form.Plugin, m.Part.Form.LocalId) ?? $"{m.Part.Form.LocalId:X6}:{m.Part.Form.Plugin}";
        var modules = stats.Modules.Select(m => ModuleName(m) + Effects(m)).Distinct().Order(StringComparer.OrdinalIgnoreCase).ToList();
        if (modules.Count > 0) facts.Add(new("Ship", "Equipment modules", string.Join(", ", modules)));
        facts.Add(new("Inside", "Objects", design.Decorations == 0 ? "none known" : $"{design.Decorations}, {design.PlacedDecorations} placed in decorating mode"));
        Facts = [.. facts.Where(f => f.Heading == "Ship"), .. facts.Where(f => f.Heading != "Ship")];

        Stats = Block(design, game, reader, stats, values);
        Parts = PartKind.Of(design, game, reader, stats);

        var notes = new List<string>(design.Notes);
        if (PartsNotFound > 0) notes.Insert(0, $"{PartsNotFound} of the parts aren't in the installed game, so the statistics leave them out and the ship can't be built here.");
        if (stats.Changed.Count + stats.ChangedSettings.Count > 0) notes.Add($"A mod changes {stats.Changed.Count + stats.ChangedSettings.Count} record(s) behind these numbers. The numbers are the changed ones.");
        if (stats.Unusable.Count > 0) notes.Add($"A number in {string.Join(", ", stats.Unusable)} can't be used, so the statistics can be off.");
        foreach (var m in stats.NotUnderstood.Select(x => ModuleName(x.Module)).Distinct()) notes.Add($"{m} has an effect that isn't in these numbers.");
        notes.Add("The numbers don't include bonuses from skills and crew, or your power settings. They include the effects of equipment modules. " + NotKnown);
        Notes = notes;
    }

    /// <summary>The longest name and the most lines of a group in the statistics. The game's own are far below; a ship file can say anything.</summary>
    const int LongestName = 100, MostLines = 30;
    internal static string Short(string name) => name.Length <= LongestName ? name : name[..(char.IsHighSurrogate(name[LongestName - 1]) ? LongestName - 1 : LongestName)] + "...";
    static List<StatLine> Few(IReadOnlyList<StatLine> lines) => lines.Count <= MostLines ? [.. lines] : [.. lines.Take(MostLines - 1), new(null, $"and {lines.Count - MostLines + 1} more")];

    static StatBlock Block(ShipDesign design, Game game, GameData reader, ShipStats stats, Dictionary<string, StatValue> values)
    {
        string Whole(string key) => Math.Round(values[key].Value).ToString("N0", CultureInfo.InvariantCulture);
        string NameOf(DesignPart p) => Short(p.Name ?? game.NameOf(p.Plugin, p.LocalId) ?? $"{p.LocalId:X6}:{p.Plugin}");
        // one line for each kind of part; the number at the end is the ship's, so it stands on the first line only
        static List<StatLine> Lines(string? label, IEnumerable<string> names, string end, bool one = false) =>
            [.. names.GroupBy(n => n).Select((g, i) => new StatLine(i == 0 ? label : null, g.Count() == 1 && !one ? g.Key : $"{g.Count()} x {g.Key}", i == 0 ? end : ""))];
        var modules = stats.Modules.Select(m => m.Part.Id).ToHashSet();
        List<StatLine> System(string label, string end, uint? category, params string[] keys)
        {
            // The game tells a reactor by its category in the ship builder's menu, and so on: a mod's hab can add to the number too.
            var inMenu = category is { } c ? stats.PartsIn(c).Select(p => p.Id).ToHashSet() : [];
            if (inMenu.Count > 0) return Lines(label, design.Parts.Where(p => inMenu.Contains(p.Id)).Select(NameOf), end);
            // without one from the menu, a part is the reactor when its own record has reactor power; a module that only adds to a number isn't one
            var kinds = ShipStats.Kinds.Where(k => keys.Contains(k.Key)).Select(k => new FormKey(Game.MainPlugin, k.ActorValue)).ToList();
            var its = design.Parts.Where(p => !modules.Contains(p.Id) && reader.ShipRecordOf(new(p.Plugin, p.LocalId)) is { } r && kinds.Any(k => r.Values.GetValueOrDefault(k) > 0)).ToList();
            return its.Count == 0 ? [new(label, "none")] : Lines(label, its.Select(NameOf), end);
        }
        string jump = stats.Jump switch { null => "", { GravDrives: > 1 } => "can't jump", { TooHeavy: true } => "too heavy to jump", { } j => $"{j.LightYears} light years" };
        string shielded = Number(stats.Whole(ShipStats.ShieldedCargo));
        var byId = design.Parts.ToDictionary(p => p.Id);
        IEnumerable<StatLine> Weapon(WeaponGroup g)
        {
            uint Of(uint type) => g.Numbers?.DamageTypes.GetValueOrDefault(new(Game.MainPlugin, type)) ?? 0;
            var (hull, shield, em) = (g.Numbers?.Damage ?? 0, Of(ShipStats.ShieldDamage), Of(ShipStats.EmDamage));
            // an EM weapon does 1 to hull and shield, which only hides what it is for
            string end = g.Missile ? "missile" : g.Numbers == null ? "" : em > hull ? $"EM {Number(em)}" : $"hull {Number(hull)}  shield {Number(shield)}";
            return Lines(null, g.Parts.Where(byId.ContainsKey).Select(id => NameOf(byId[id])), end, one: true);
        }
        var weapons = stats.Weapons.SelectMany(Weapon).ToList();
        return new(
            [
                new("Class", stats.Class ?? "none"), new("Hull", Whole("hull")), new("Mass", Whole("mass")), new("Cargo", Whole("totalCargo") + (shielded == "0" ? "" : $", {shielded} shielded")),
                new("Crew", Whole("crew")), new("Passengers", Whole("passengerSlots")), new("Fuel", Whole("fuel")),
            ],
            Few([
                .. System("Reactor", $"{Whole("reactorPower")} power", ShipStats.ReactorCategory, "reactorPower"), .. System("Engines", $"speed {Whole("topSpeed")}", ShipStats.EngineCategory, "engineThrust", "engineMaxPower"),
                .. System("Grav drive", jump, ShipStats.GravDriveCategory, "gravJumpThrust"), .. System("Shield", Whole("shieldHealth"), ShipStats.ShieldCategory, "shieldHealth"), .. System("Jammer", "", null, "scanJammer"),
                new("Mobility", stats.Mobility is { } m ? $"{m.Value} of 100" : "not known"),
            ]),
            weapons.Count > 0 ? Few(weapons) : [new(null, "none")],
            Few([.. stats.Modules.Select(m => NameOf(byId[m.Part.Id])).Distinct().Order(StringComparer.OrdinalIgnoreCase).Select(n => new StatLine(null, n))]));
    }

    static string Jump(ShipStats s) => s.Jump switch
    {
        null => $"not known: {s.Missing["jumpRange"]}",
        { GravDrives: 0 } => "none, because the ship has no grav drive",
        { GravDrives: > 1 } j => $"none, because the ship has {j.GravDrives} grav drives",
        { TooHeavy: true } => "too heavy to jump without skills",
        { } j => $"{j.LightYears} light years" + (j.LightYears == j.InShipBuilder ? "" : $" ({j.InShipBuilder} in the game's ship builder, which leaves out what modules do to the mass)"),
    };

    static string Mobility(ShipStats s) => s.Mobility is not { } m ? $"not known: {s.Missing["mobility"]}"
        : $"{m.Value} of 100" + (m.LowBelow is { } low ? $"{(m.Low ? ", low" : "")} (below {low} is low for class {s.Class})" : "");

    static string Landing(ShipStats s) => s.Landing is not { } l ? $"not known: {s.Missing["landing"]}"
        : $"{(l.Enough ? "enough" : "not enough")}: rating {Number(l.Rating)}, {Number(l.Needed)} needed";

    /// <summary>What a module does to the numbers shown, such as " (mass -20%)".</summary>
    internal static string Effects(EquipmentModule m) => m.Effects.Where(e => e.Use == EffectUse.Counted).ToList() is not { Count: > 0 } counted ? ""
        : $" ({string.Join(", ", counted.Select(e => $"{e.Statistic!.Label} {(e.Change > 0 ? "+" : "")}{Number(e.Percent ? e.Change * 100 : e.Change)}{(e.Percent ? "%" : "")}"))})";

    internal static string Number(double v) => v.ToString("#,0.##", CultureInfo.InvariantCulture);
}
