namespace RbiDictate.Core.Text;

/// <summary>
/// Matches a whole utterance against snippet triggers. Saying "my email signature" or
/// "insert my email signature" (any punctuation/case) returns that snippet's text.
/// Matching happens before AI cleanup so saved text is never rewritten.
/// </summary>
public static class SnippetMatcher
{
    private static readonly string[] Prefixes = ["insert ", "paste ", "snippet "];

    public static string? Match(string transcript, IReadOnlyDictionary<string, string> snippets)
    {
        if (snippets.Count == 0)
        {
            return null;
        }

        var spoken = TextUtil.Normalize(transcript);
        foreach (var prefix in Prefixes)
        {
            if (spoken.StartsWith(prefix, StringComparison.Ordinal))
            {
                spoken = spoken[prefix.Length..];
                break;
            }
        }

        foreach (var (trigger, text) in snippets)
        {
            if (TextUtil.Normalize(trigger) == spoken)
            {
                return text;
            }
        }
        return null;
    }
}
