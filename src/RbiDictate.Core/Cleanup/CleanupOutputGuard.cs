using System.Text.RegularExpressions;
using RbiDictate.Core.Text;

namespace RbiDictate.Core.Cleanup;

/// <summary>
/// Strips wrapper noise from the model's reply and rejects replies that clearly aren't a cleanup
/// (the model answered the question, wrote an essay, or returned almost nothing).
/// </summary>
public static partial class CleanupOutputGuard
{
    [GeneratedRegex(@"<think>.*?</think>", RegexOptions.Singleline | RegexOptions.IgnoreCase)]
    private static partial Regex ThinkBlock();

    [GeneratedRegex(@"</?transcript>", RegexOptions.IgnoreCase)]
    private static partial Regex TranscriptTags();

    [GeneratedRegex(@"^(here('| i)s|sure[,!.]|cleaned( text| transcript)?:|output:)[^\n]*\n+", RegexOptions.IgnoreCase)]
    private static partial Regex Preamble();

    public static string Sanitize(string reply)
    {
        var text = ThinkBlock().Replace(reply, "");
        // A reply that opened <think> but never closed it is all reasoning.
        var openThink = text.IndexOf("<think>", StringComparison.OrdinalIgnoreCase);
        if (openThink >= 0)
        {
            text = text[..openThink];
        }

        text = TranscriptTags().Replace(text, "");
        text = text.Trim();
        text = Preamble().Replace(text, "").Trim();

        if (text.Length >= 2 && IsQuote(text[0]) && IsQuote(text[^1]) && text.Count(IsQuote) == 2)
        {
            text = text[1..^1].Trim();
        }

        return text;
    }

    /// <summary>True if <paramref name="cleaned"/> is a plausible cleanup of <paramref name="raw"/>.</summary>
    public static bool IsPlausible(string raw, string cleaned)
    {
        if (string.IsNullOrWhiteSpace(cleaned))
        {
            return false;
        }

        var rawWords = TextUtil.CountWords(raw);
        var cleanWords = TextUtil.CountWords(cleaned);

        // Cleanup only removes or reformats; a big growth means the model answered or embellished.
        if (cleanWords > rawWords * 1.4 + 8)
        {
            return false;
        }

        // Losing most of a long utterance means it summarized or refused.
        if (rawWords >= 12 && cleanWords < rawWords * 0.35)
        {
            return false;
        }

        return true;
    }

    private static bool IsQuote(char c) => c is '"' or '“' or '”';
}
