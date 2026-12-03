namespace RbiDictate.Core;

/// <summary>Where rbi-dictate keeps its files.</summary>
public static class AppPaths
{
    /// <summary>%APPDATA%\rbi-dictate — settings and history (small, user data).</summary>
    public static string ConfigDir { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "rbi-dictate");

    /// <summary>%LOCALAPPDATA%\rbi-dictate — models and logs (large / machine-specific).</summary>
    public static string LocalDir { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "rbi-dictate");

    public static string SettingsFile => Path.Combine(ConfigDir, "settings.json");
    public static string HistoryFile => Path.Combine(ConfigDir, "history.jsonl");
    public static string ModelsDir => Path.Combine(LocalDir, "models");
    /// <summary>Optional company-wide starting settings shipped by the installer, next to rbi-dictate.exe.</summary>
    public static string CompanyDefaultsFile => Path.Combine(AppContext.BaseDirectory, "company-defaults.json");

    public static string LogFile => Path.Combine(LocalDir, "logs", "rbi-dictate.log");
}
