using System.Text.Json;
using System.Text.Json.Serialization;
using ShipExport.Core.Logging;
using ShipExport.Core.Platform;

namespace ShipExport.Core.Settings;

/// <summary>Source-generated JSON (works with trimming and single-file builds).</summary>
[JsonSourceGenerationOptions(WriteIndented = true, ReadCommentHandling = JsonCommentHandling.Skip,
    AllowTrailingCommas = true, PropertyNameCaseInsensitive = true)]
[JsonSerializable(typeof(AppSettings))]
internal sealed partial class SettingsJsonContext : JsonSerializerContext;

/// <summary>Loads and saves <see cref="AppSettings"/>. A bad file never stops the program: it is logged, copied aside,
/// and the defaults are used.</summary>
public sealed class SettingsStore(AppPaths paths, Logger log)
{
    public string FilePath => paths.SettingsFile;
    /// <summary>The cache folder that goes with these settings (AppPaths.CacheDir).</summary>
    public string CacheDir => paths.CacheDir;

    public AppSettings Load()
    {
        string file = paths.SettingsFile;
        var settings = new AppSettings();
        if (File.Exists(file)) settings = ReadFile(file) ?? settings;
        else log.Info($"No settings file at {file}; starting with defaults.");
        foreach (string fix in settings.Normalize())
            log.Warning($"Settings ({file}): {fix}");
        return settings;
    }

    public bool Save(AppSettings settings)
    {
        string file = paths.SettingsFile;
        try
        {
            Directory.CreateDirectory(paths.ConfigDir);
            OutputFile.Write(file, JsonSerializer.Serialize(settings, SettingsJsonContext.Default.AppSettings), replace: true);
            log.Debug($"Settings saved to {file}.");
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log.Error($"Can't save the settings to {file}. Check that the folder can be written to", ex);
            return false;
        }
    }

    private AppSettings? ReadFile(string file)
    {
        try
        {
            var settings = JsonSerializer.Deserialize(File.ReadAllText(file), SettingsJsonContext.Default.AppSettings)
                           ?? throw new JsonException("The file holds 'null'.");
            log.Debug($"Settings read from {file}.");
            return settings;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log.Error($"Can't read the settings file {file}; using the defaults this time", ex);
        }
        catch (JsonException ex)
        {
            string bad = file + ".bad";
            try
            {
                File.Copy(file, bad, overwrite: true);
                log.Warning($"Settings file {file} is damaged ({ex.Message}). Using the defaults; the old file was copied to {bad}.");
            }
            catch (Exception copy) when (copy is IOException or UnauthorizedAccessException)
            {
                log.Warning($"Settings file {file} is damaged ({ex.Message}). Using the defaults; it couldn't be copied to {bad} ({copy.Message}).");
            }
        }
        return null;
    }
}
