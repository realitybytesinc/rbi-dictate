using System.Text.Json.Serialization;

namespace RbiDictate.Core.Settings;

/// <summary>How the cleanup AI should shape the text for a given app.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum DictationStyle
{
    /// <summary>Standard punctuation and capitalization, tone unchanged.</summary>
    Neutral,
    /// <summary>Professional tone for email and documents.</summary>
    Formal,
    /// <summary>Relaxed chat-message tone.</summary>
    Casual,
    /// <summary>No AI cleanup: Whisper output is inserted as-is (terminals, code).</summary>
    Raw,
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum InsertMode
{
    /// <summary>Put text on the clipboard, press Ctrl+V, restore the clipboard. Fast and reliable.</summary>
    Paste,
    /// <summary>Type the text character by character. Slower; for apps that block paste.</summary>
    Type,
}

public sealed class AppSettings
{
    public const int CurrentVersion = 3;

    /// <summary>Settings file format version, used to upgrade old defaults. Don't edit.</summary>
    public int SettingsVersion { get; set; } = CurrentVersion;

    /// <summary>
    /// False until first-run setup has picked models for this PC's hardware and installed what's needed.
    /// Set to true in company-defaults.json to force the models listed there on every PC.
    /// </summary>
    public bool AutoSetupDone { get; set; }

    /// <summary>
    /// Push-to-talk chord. Modifiers: Ctrl, Win, Alt, Shift (either side) or LCtrl/RCtrl/LWin/RWin/LAlt/RAlt/LShift/RShift.
    /// Optionally one other key, e.g. "Ctrl+Win", "Ctrl+Alt+Space", "F9", "RAlt".
    /// Hold to talk; a quick tap (shorter than <see cref="TapToToggleMs"/>) starts hands-free mode, tap again to finish.
    /// </summary>
    public string Hotkey { get; set; } = "Ctrl+Win";

    /// <summary>Presses shorter than this start hands-free mode instead of push-to-talk.</summary>
    public int TapToToggleMs { get; set; } = 300;

    /// <summary>Part of the microphone's name (e.g. "Headset", "Jabra"). Empty = Windows default recording device.</summary>
    public string Microphone { get; set; } = "";

    /// <summary>Multiply microphone input by this before transcription. Raise it (e.g. 2.0) for quiet speech / "whisper mode".</summary>
    public float InputGain { get; set; } = 1.0f;

    public WhisperSettings Whisper { get; set; } = new();

    public CleanupSettings Cleanup { get; set; } = new();

    /// <summary>Words and names to always spell exactly like this (also used to bias recognition).</summary>
    public List<string> Dictionary { get; set; } = ["Reality Bytes"];

    /// <summary>Misheard → correct replacements applied after recognition, whole-word and case-insensitive.</summary>
    public Dictionary<string, string> Replacements { get; set; } = new()
    {
        ["reality bites"] = "Reality Bytes",
    };

    /// <summary>Say the trigger phrase on its own (optionally prefixed with "insert") to paste the text.</summary>
    public Dictionary<string, string> Snippets { get; set; } = new()
    {
        ["my email signature"] = "Best regards,\nYour Name\nReality Bytes",
    };

    /// <summary>Style used when the focused app is not listed in <see cref="AppStyles"/>.</summary>
    public DictationStyle DefaultStyle { get; set; } = DictationStyle.Neutral;

    /// <summary>Process name (without .exe, lower-case) → style.</summary>
    public Dictionary<string, DictationStyle> AppStyles { get; set; } = new(StringComparer.OrdinalIgnoreCase)
    {
        ["outlook"] = DictationStyle.Formal,
        ["olk"] = DictationStyle.Formal,            // new Outlook
        ["winword"] = DictationStyle.Formal,
        ["ms-teams"] = DictationStyle.Casual,
        ["teams"] = DictationStyle.Casual,
        ["slack"] = DictationStyle.Casual,
        ["whatsapp"] = DictationStyle.Casual,
        ["discord"] = DictationStyle.Casual,
        ["windowsterminal"] = DictationStyle.Raw,
        ["cmd"] = DictationStyle.Raw,
        ["powershell"] = DictationStyle.Raw,
        ["pwsh"] = DictationStyle.Raw,
    };

    public InsertMode InsertMode { get; set; } = InsertMode.Paste;

    /// <summary>Add a space after inserted text so back-to-back dictations don't run together.</summary>
    public bool AppendTrailingSpace { get; set; } = true;

    /// <summary>Keep a local log of dictations (raw and cleaned) in history.jsonl.</summary>
    public bool HistoryEnabled { get; set; } = true;

    /// <summary>Ignore recordings shorter than this (accidental taps on the hotkey while in push-to-talk).</summary>
    public int MinRecordingMs { get; set; } = 400;

    /// <summary>Safety cap so a forgotten hands-free session doesn't record forever.</summary>
    public int MaxRecordingSeconds { get; set; } = 300;

    public DictationStyle StyleFor(string? processName)
    {
        if (!string.IsNullOrWhiteSpace(processName) && AppStyles.TryGetValue(processName, out var style))
        {
            return style;
        }
        return DefaultStyle;
    }
}

public sealed class WhisperSettings
{
    /// <summary>
    /// Model file name inside the models folder. Known names are downloaded automatically on first run:
    /// ggml-large-v3-turbo-q8_0.bin (default, GPU), ggml-large-v3-turbo.bin, ggml-small.en.bin, ggml-base.en.bin.
    /// </summary>
    public string Model { get; set; } = "ggml-large-v3-turbo-q8_0.bin";

    /// <summary>Spoken language code ("en", "fr", ...) or "auto" to detect.</summary>
    public string Language { get; set; } = "en";

    /// <summary>Use the GPU (CUDA, then Vulkan) when available, otherwise CPU.</summary>
    public bool UseGpu { get; set; } = true;

    /// <summary>CPU threads when running on CPU. 0 = automatic.</summary>
    public int Threads { get; set; } = 0;
}

public sealed class CleanupSettings
{
    /// <summary>Turn the AI cleanup step on/off. Off = Whisper output only.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>If Ollama isn't installed, download and install it automatically (no admin needed), then download the model.</summary>
    public bool AutoInstall { get; set; } = true;

    /// <summary>Local Ollama server.</summary>
    public string OllamaUrl { get; set; } = "http://127.0.0.1:11434";

    /// <summary>Ollama model tag. Install with: ollama pull qwen3:8b</summary>
    public string Model { get; set; } = "qwen3:8b";

    /// <summary>
    /// How long Ollama keeps the model loaded in GPU memory between dictations (Ollama duration, e.g. "60m", "-1" = forever).
    /// Reloading an unloaded model takes several seconds, so keep it loaded through the working day.
    /// </summary>
    public string KeepAlive { get; set; } = "12h";

    /// <summary>If cleanup takes longer than this, insert the un-cleaned text instead.</summary>
    public int TimeoutSeconds { get; set; } = 12;

    /// <summary>Utterances with fewer words than this skip the AI (Whisper's own punctuation is fine for "Sounds good.").</summary>
    public int MinWords { get; set; } = 4;

    public float Temperature { get; set; } = 0.1f;
}
