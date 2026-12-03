using System.Text.Json;
using System.Text.Json.Serialization;

namespace RbiDictate.Core.Settings;

/// <summary>Loads and saves settings.json. A missing file is created with defaults so users can edit it.</summary>
public sealed class SettingsStore(string path)
{
    internal static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public string Path { get; } = path;

    public AppSettings Load()
    {
        if (!File.Exists(Path))
        {
            var defaults = new AppSettings();
            Save(defaults);
            return defaults;
        }

        var json = File.ReadAllText(Path);
        var settings = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions) ?? new AppSettings();

        // JSON deserialization replaces the dictionary, losing the case-insensitive comparer.
        var styles = new Dictionary<string, DictationStyle>(StringComparer.OrdinalIgnoreCase);
        foreach (var (app, style) in settings.AppStyles)
        {
            styles[app.Trim().Replace(".exe", "", StringComparison.OrdinalIgnoreCase)] = style;
        }
        settings.AppStyles = styles;
        return settings;
    }

    public void Save(AppSettings settings)
    {
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);
        File.WriteAllText(Path, JsonSerializer.Serialize(settings, JsonOptions));
    }
}
