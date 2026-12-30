using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace ShipExport.Core.Build;

/// <summary>Who a mod is for, which decides what is checked and written beside the plugin.</summary>
public enum ModTarget { Personal, Nexus, Creations }

/// <summary>A ship of a mod.</summary>
// The properties have "set": with "init", the JSON reader puts null in the ones that the file leaves out.
public sealed record ModShip
{
    /// <summary>The designer of a ship that the player doesn't own, until the user says who it was.</summary>
    public const string Unknown = "unknown";
    /// <summary>The ship file's name in the project's "ships" folder.</summary>
    public string File { get; set; } = "";
    /// <summary>Who designed the ship. Empty: the mod's author did.</summary>
    public string Designer { get; set; } = "";
    /// <summary>The designer allowed the author to publish it.</summary>
    public bool Permission { get; set; }
}

/// <summary>A ship mod that can be built again: its ships, its names and, beside the ship files, its record numbers. An update keeps
/// those numbers, or players would lose the ships that they bought. It is a folder with one .shipmod.json file.</summary>
public sealed partial class ModProject
{
    public const string Extension = ".shipmod.json";

    public int ShipMod { get; set; } = 1;
    public string Name { get; set; } = "";
    public string Version { get; set; } = "1.0.0";
    public string Author { get; set; } = "";
    public string Description { get; set; } = "";
    public string Plugin { get; set; } = "";
    /// <summary>What every record's name in the plugin starts with, so that a modder can tell whose it is.</summary>
    public string Prefix { get; set; } = "";
    public string Vendor { get; set; } = Builder.DefaultVendor;
    [JsonConverter(typeof(TargetWord))]
    public ModTarget For { get; set; }
    public List<ModShip> Ships { get; set; } = [];

    /// <summary>The project's folder; empty until it is saved or loaded.</summary>
    [JsonIgnore] public string Folder { get; private set; } = "";
    [JsonIgnore] public string ShipFolder => Path.Combine(Folder, "ships");
    [JsonIgnore] public string FilePath => Path.Combine(Folder, Path.GetFileNameWithoutExtension(Plugin) + Extension);
    /// <summary>Whether a build has given the records their numbers. Plugin name and prefix are settled then.</summary>
    [JsonIgnore] public bool WasBuilt => Folder != "" && File.Exists(Builder.LockPath(this));

    internal IReadOnlyList<string> ShipFiles() => [.. Ships.Select(s => Path.Combine(ShipFolder, s.File))];

    /// <summary>Only one of the three words: no number, and no two of them.</summary>
    sealed class TargetWord : JsonConverter<ModTarget>
    {
        public override ModTarget Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
        {
            var word = reader.TokenType == JsonTokenType.String ? reader.GetString() : null;
            foreach (var target in Enum.GetValues<ModTarget>()) if (target.ToString().Equals(word, StringComparison.OrdinalIgnoreCase)) return target;
            throw new JsonException();
        }
        public override void Write(Utf8JsonWriter writer, ModTarget value, JsonSerializerOptions options) => writer.WriteStringValue(value.ToString());
    }

    const int LongestStem = 60;

    /// <summary>What is wrong with a plugin's name, one line for each rule it breaks.</summary>
    static IEnumerable<string> PluginProblems(string plugin)
    {
        if (!plugin.EndsWith(".esm", StringComparison.OrdinalIgnoreCase) || plugin.Length == 4) { yield return "The plugin's name ends in .esm, such as MyShips.esm."; yield break; }
        var stem = plugin[..^4];
        if (stem.Contains(' ')) yield return "The plugin's name can't have spaces.";
        if (stem.Any(c => c != ' ' && !IsPlain(c))) yield return "The plugin's name can have only the letters A to Z, digits, - and _ before .esm.";
        else if (!char.IsAsciiLetter(stem[0])) yield return "The plugin's name starts with a letter from A to Z, such as MyShips.esm.";
        if (stem.Length > LongestStem) yield return $"The plugin's name has {stem.Length} letters before .esm, and {LongestStem} is the most.";
        if (stem.StartsWith("BlueprintShips-", StringComparison.OrdinalIgnoreCase) || EndsOfficial(stem) || Game.IsOfficial(plugin))
            yield return "Starfield takes this plugin name for an official one and won't load it. Pick a name that isn't an official plugin's, doesn't end in Starfield, Constellation, OldMars or ShatteredSpace, and doesn't start with BlueprintShips-.";
    }
    static bool IsPlain(char c) => char.IsAsciiLetterOrDigit(c) || c is '-' or '_';
    static bool EndsOfficial(string stem) => OfficialNames.Any(o => stem.EndsWith(o, StringComparison.OrdinalIgnoreCase));

    /// <summary>A plugin name for a mod of this name that <see cref="FieldProblems"/> has nothing against; empty when the name has
    /// no letter or digit for one.</summary>
    public static string SuggestedPlugin(string modName)
    {
        var plain = string.Concat(modName.Where(char.IsAsciiLetterOrDigit));
        if (plain.Length == 0) return "";
        if (!char.IsAsciiLetter(plain[0])) plain = "Mod" + plain;
        if (plain.Length > LongestStem - 5) plain = plain[..(LongestStem - 5)];
        return plain + (EndsOfficial(plain) || Game.IsOfficial(plain + ".esm") ? "Ships" : "") + ".esm";
    }

    [GeneratedRegex(@"\A[A-Za-z][A-Za-z0-9]{1,11}\z")]
    private static partial Regex PrefixName();
    [GeneratedRegex(@"\A[0-9]{1,5}(\.[0-9]{1,5}){1,3}\z")]
    private static partial Regex VersionNumber();

    /// <summary>What must be put right before a build, in plain words; empty when nothing is wrong.</summary>
    public IReadOnlyList<string> Problems() => [.. FieldProblems(), .. ShipProblems()];

    /// <summary>What is wrong with the mod's own fields. With these right, the project can be saved.</summary>
    public IReadOnlyList<string> FieldProblems()
    {
        var found = new List<string>();
        void Unless(bool ok, string problem) { if (!ok) found.Add(problem); }
        Unless(Name.Trim().Length is > 0 and <= 60 && !Name.Any(char.IsControl), "Give the mod a name of up to 60 characters.");
        Unless(VersionNumber().IsMatch(Version), "Give the version as numbers with dots, such as 1.0.0.");
        Unless(Author.Trim().Length is > 0 and <= 60 && !Author.Any(char.IsControl), "Give the author's name, up to 60 characters.");
        foreach (var (what, text) in new[] { ("mod's", Name), ("author's", Author) })
            Unless(NotInAPlugin(text) == "", $"A plugin can't hold these letters of the {what} name: {NotInAPlugin(text)}. Use only Western European letters, such as A to Z and \u00C9.");
        found.AddRange(PluginProblems(Plugin));
        Unless(PrefixName().IsMatch(Prefix), "Give the record prefix as 2 to 12 letters and digits that start with a letter, such as your initials and the mod's.");
        return found;
    }

    static readonly Encoding Western = CodePagesEncodingProvider.Instance.GetEncoding(1252, new EncoderReplacementFallback(""), DecoderFallback.ReplacementFallback)!;
    /// <summary>The letters that would be other ones in a plugin, whose texts are in Windows-1252.</summary>
    static string NotInAPlugin(string text) => string.Join(" ", text.EnumerateRunes().Where(r => Western.GetByteCount(r.ToString()) == 0).Distinct());

    List<string> ShipProblems()
    {
        var found = new List<string>();
        if (Ships.Count == 0) found.Add("Add at least one ship.");
        foreach (var s in Ships)
        {
            if (!IsShipFileName(s.File)) found.Add($"\"{s.File}\" isn't a ship file's name.");
            else if (Folder != "" && !File.Exists(Path.Combine(ShipFolder, s.File))) found.Add($"{s.File} isn't in {ShipFolder}. Put it back, or take the ship out of the mod.");
            if (For != ModTarget.Personal && (s.Designer.Trim().Equals(ModShip.Unknown, StringComparison.OrdinalIgnoreCase)
                                              || s.Designer.Trim() == "" && Folder != "" && IsShipFileName(s.File) && DesignerIn(s) == ModShip.Unknown))
                found.Add($"{s.File}: the save didn't show this ship as the player's, so somebody else may have designed it. Name the designer, and publish it only with their permission. If it was you, give your own name and permission.");
            else if (For != ModTarget.Personal && s.Designer.Trim() != "" && !s.Permission)
                found.Add($"{s.File}: {s.Designer.Trim()} designed this ship. Publish it only with their permission, and say in the project that you have it.");
        }
        return found;
    }

    /// <summary>The name in the ship's own file, or null with the reason when the file can't be read.</summary>
    public string? NameIn(ModShip ship, out string? why)
    {
        why = null;
        var file = Path.Combine(ShipFolder, ship.File);
        if (!File.Exists(file)) { why = $"{ship.File} isn't in {ShipFolder}. Put it back, or remove the ship."; return null; }
        try { return ShipDesign.Load(file).Name; }
        catch (Exception e) when (UserError.IsExpected(e)) { why = e.Message; return null; }
    }

    /// <summary>The designer in the ship's own file, or null when the file can't be read; the build names its mistakes.</summary>
    string? DesignerIn(ModShip ship)
    {
        try { return ShipDesign.Load(Path.Combine(ShipFolder, ship.File)).Designer; }
        catch (Exception e) when (UserError.IsExpected(e)) { return null; }
    }

    /// <summary>The ships of the last build that aren't in the project now. An update without them takes them from players.</summary>
    public IReadOnlyList<string> RemovedShips() => Builder.Gone(this);

    /// <summary>The ship files in the project's folder that can be read, also those of ships that were taken out.</summary>
    internal IEnumerable<string> FilesThere() => Directory.Exists(ShipFolder) ? Directory.EnumerateFiles(ShipFolder, "*" + ShipDesign.Extension).Order(StringComparer.Ordinal) : [];

    static readonly string[] OfficialNames = ["Starfield", "Constellation", "OldMars", "ShatteredSpace"];

    /// <summary>Whether a name names one file in the project's own folder and nothing else.</summary>
    static bool IsShipFileName(string name) => name.EndsWith(ShipDesign.Extension, StringComparison.OrdinalIgnoreCase) && name.Length > ShipDesign.Extension.Length
        && name.IndexOfAny(['/', '\\', ':']) < 0 && !name.Any(char.IsControl);

    [JsonSourceGenerationOptions(WriteIndented = true, PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true)]
    [JsonSerializable(typeof(ModProject))]
    sealed partial class Json : JsonSerializerContext;

    /// <summary>Opens a project by its .shipmod.json file or its folder.</summary>
    public static ModProject Load(string path)
    {
        if (Directory.Exists(path))
        {
            var files = Directory.GetFiles(path, "*" + Extension);
            path = files.Length == 1 ? files[0] : throw new UserError($"{path} holds {(files.Length == 0 ? "no" : "more than one")} {Extension} file. Name the file itself.");
        }
        if (!File.Exists(path)) throw new UserError($"There is no file {path}. Check the name.");
        ModProject? project;
        try { project = JsonSerializer.Deserialize(File.ReadAllText(path), Json.Default.ModProject); }
        catch (JsonException e) when (e.Path == "$.for") { throw new UserError($"{Path.GetFileName(path)} has something else than \"Personal\", \"Nexus\" or \"Creations\" after \"for\". Write one of these three words.", e); }
        catch (JsonException e) { throw new UserError($"{Path.GetFileName(path)} can't be read as a ship mod: {e.Message}", e); }
        if (project is not { ShipMod: 1 }) throw new UserError($"{Path.GetFileName(path)} has \"shipMod\": {project?.ShipMod}, and this version of {ProductInfo.Name} knows 1. A newer version may open it.");
        if (project.Ships is null || project.Ships.Any(s => s?.File is null || s.Designer is null) || new[] { project.Name, project.Version, project.Author, project.Description, project.Plugin, project.Prefix, project.Vendor }.Contains(null))
            throw new UserError($"{Path.GetFileName(path)} has null where a text or a list belongs. Write \"\" for an empty text.");
        // before anything opens one: a path in a project from somebody else could lead to other folders or computers
        if (project.Ships.FirstOrDefault(s => !IsShipFileName(s.File)) is { } wrong)
            throw new UserError($"{Path.GetFileName(path)} names the ship file \"{wrong.File}\". It can name only files in its own \"ships\" folder, such as Star Runner{ShipDesign.Extension}.");
        project.Folder = Path.GetDirectoryName(Path.GetFullPath(path))!;
        project.savedAs = Path.GetFullPath(path);
        return project;
    }

    /// <summary>Saves the project into a folder, with these ships as its ship files. A folder that holds something else is refused.</summary>
    /// <param name="ships">the ships to add: each one with who designed it</param>
    public void Create(string folder, IReadOnlyList<(ShipDesign Ship, string Designer, bool Permission)> ships)
    {
        if (Directory.Exists(folder) && Directory.EnumerateFileSystemEntries(folder).Any()) throw new UserError($"{folder} isn't empty. Pick a new folder for the mod.");
        Folder = OutputFile.Folder(folder);
        try { Add(ships); }
        catch (UserError) { Folder = ""; throw; }   // the next try may name another folder
    }

    /// <summary>Adds ships and saves. A ship with the name of one that is there replaces its design, and keeps its record numbers.</summary>
    public void Add(IReadOnlyList<(ShipDesign Ship, string Designer, bool Permission)> ships)
    {
        if (ships.GroupBy(s => s.Ship.Name, StringComparer.OrdinalIgnoreCase).FirstOrDefault(g => g.Count() > 1) is { } twice)
            throw new UserError($"Two of the ships are called \"{twice.Key}\". Give one of them another name.");
        OutputFile.Folder(Folder);   // it may have been moved into the game's Data folder
        // a ship whose file is missing or damaged has no name here, so no new ship takes its place; the build names it
        var there = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var s in Ships) if (NameIn(s, out _) is { } name) there[name] = s.File;
        Directory.CreateDirectory(ShipFolder);
        // The file of a ship that was taken out is still there. It is left alone, and a ship that comes back gets a new file.
        var taken = Directory.EnumerateFiles(ShipFolder, "*" + ShipDesign.Extension).Select(f => Path.GetFileName(f)[..^ShipDesign.Extension.Length]).Order(StringComparer.Ordinal).ToList();
        var names = SfsReader.ShipFile.FileNames([.. taken, .. ships.Select(s => s.Ship.Name)]).Skip(taken.Count).ToList();
        for (int i = 0; i < ships.Count; i++)
        {
            var (ship, designer, permission) = ships[i];
            var file = there.GetValueOrDefault(ship.Name, names[i]);
            OutputFile.Write(Path.Combine(ShipFolder, file), (designer.Trim() == "" && ship.Designer == ModShip.Unknown ? ship : ship.With("designer", designer.Trim() is { Length: > 0 } d ? d : Author)).Bytes, replace: there.ContainsKey(ship.Name));
            Ships.RemoveAll(s => s.File == file);
            Ships.Add(new() { File = file, Designer = designer.Trim(), Permission = permission });
        }
        Save();
    }

    string? savedAs;

    public void Save()
    {
        OutputFile.Write(FilePath, JsonSerializer.Serialize(this, Json.Default.ModProject) + "\n", replace: true);
        // The file goes by the plugin's name, and a folder holds one project.
        if (savedAs != null && !savedAs.Equals(FilePath, StringComparison.OrdinalIgnoreCase)) File.Delete(savedAs);
        savedAs = FilePath;
    }
}
