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

        if (FileVersion(json) < AppSettings.CurrentVersion)
        {
            Upgrade(settings, FileVersion(json));
            Save(settings);
        }

        // JSON deserialization replaces the dictionary, losing the case-insensitive comparer.
        var styles = new Dictionary<string, DictationStyle>(StringComparer.OrdinalIgnoreCase);
        foreach (var (app, style) in settings.AppStyles)
        {
            styles[app.Trim().Replace(".exe", "", StringComparison.OrdinalIgnoreCase)] = style;
        }
        settings.AppStyles = styles;
        return settings;
    }

    private static int FileVersion(string json)
    {
        using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
        foreach (var property in doc.RootElement.EnumerateObject())
        {
            if (property.Name.Equals(nameof(AppSettings.SettingsVersion), StringComparison.OrdinalIgnoreCase) &&
                property.Value.TryGetInt32(out var version))
            {
                return version;
            }
        }
        return 1;
    }

    /// <summary>Moves settings that still hold an old default to the new default. Values the user changed are kept.</summary>
    internal static void Upgrade(AppSettings settings, int fromVersion)
    {
        if (fromVersion < 2)
        {
            var c = settings.Cleanup;
            if (c.OllamaUrl.Trim().TrimEnd('/') == "http://localhost:11434") c.OllamaUrl = "http://127.0.0.1:11434";
            if (c.KeepAlive == "60m") c.KeepAlive = "12h";
        }
        settings.SettingsVersion = AppSettings.CurrentVersion;
    }

    public void Save(AppSettings settings)
    {
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);
        File.WriteAllText(Path, JsonSerializer.Serialize(settings, JsonOptions));
    }
}
