using System.Text.Json;
using System.Text.Json.Serialization;

namespace RbiDictate.Core.Settings;

/// <summary>
/// Loads and saves settings.json. A missing file is created from the company defaults file
/// (company-defaults.json next to the app, if present) or built-in defaults, so users can edit it.
/// </summary>
public sealed class SettingsStore(string path, string? companyDefaultsPath = null)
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
            var defaults = LoadCompanyDefaults() ?? new AppSettings();
            defaults.SettingsVersion = AppSettings.CurrentVersion;
            defaults.AppStyles = CaseInsensitive(defaults.AppStyles);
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

        settings.AppStyles = CaseInsensitive(settings.AppStyles);
        return settings;
    }

    private AppSettings? LoadCompanyDefaults()
    {
        if (companyDefaultsPath is null || !File.Exists(companyDefaultsPath))
        {
            return null;
        }
        // A broken company file shouldn't stop the app; fall back to built-in defaults.
        try
        {
            return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(companyDefaultsPath), JsonOptions);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    // JSON deserialization replaces the dictionary, losing the case-insensitive comparer.
    private static Dictionary<string, DictationStyle> CaseInsensitive(Dictionary<string, DictationStyle> appStyles)
    {
        var styles = new Dictionary<string, DictationStyle>(StringComparer.OrdinalIgnoreCase);
        foreach (var (app, style) in appStyles)
        {
            styles[app.Trim().Replace(".exe", "", StringComparison.OrdinalIgnoreCase)] = style;
        }
        return styles;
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
        if (fromVersion < 3)
        {
            // Existing installs already have models chosen by hand; don't re-pick them.
            settings.AutoSetupDone = true;
        }
        settings.SettingsVersion = AppSettings.CurrentVersion;
    }

    public void Save(AppSettings settings)
    {
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);
        File.WriteAllText(Path, JsonSerializer.Serialize(settings, JsonOptions));
    }
}
