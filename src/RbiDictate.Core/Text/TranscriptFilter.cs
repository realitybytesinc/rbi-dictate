using System.Text.RegularExpressions;

namespace RbiDictate.Core.Text;

/// <summary>
/// Cleans Whisper's raw output: removes non-speech tags like [BLANK_AUDIO] or (music), and
/// drops the well-known phrases Whisper invents when it is fed silence or noise.
/// </summary>
public static partial class TranscriptFilter
{
    // Phrases Whisper is known to hallucinate on near-silent audio (from YouTube subtitle training data).
    private static readonly HashSet<string> SilenceHallucinations = new(StringComparer.Ordinal)
    {
        "thank you",
        "thanks for watching",
        "thank you for watching",
        "thank you so much for watching",
        "please subscribe",
        "subscribe to my channel",
        "bye",
        "you",
        "i",
        "so",
        "okay",
        "the end",
    };

    [GeneratedRegex(@"\[[^\]]*\]|\((?:[^)]*(?:music|silence|blank|applause|laugh|noise|inaudible|sigh|cough)[^)]*)\)|\*[^*]*\*", RegexOptions.IgnoreCase)]
    private static partial Regex NonSpeechTags();

    /// <param name="raw">Whisper output.</param>
    /// <param name="audioWasQuiet">True when the recording barely rose above the noise floor.</param>
    /// <returns>Cleaned transcript, or empty string when there was no real speech.</returns>
    public static string Clean(string raw, bool audioWasQuiet)
    {
        var text = NonSpeechTags().Replace(raw, " ");
        text = TextUtil.MultiSpace().Replace(text, " ").Trim();

        if (text.Length == 0)
        {
            return "";
        }

        var normalized = TextUtil.Normalize(text);
        if (normalized.Length == 0)
        {
            return "";
        }

        if (audioWasQuiet && SilenceHallucinations.Contains(normalized))
        {
            return "";
        }

        return text;
    }
}
