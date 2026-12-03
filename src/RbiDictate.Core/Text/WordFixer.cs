namespace RbiDictate.Core.Text;

/// <summary>Applies the user's replacements and dictionary spellings to text.</summary>
public static class WordFixer
{
    public static string Apply(string text, IReadOnlyDictionary<string, string> replacements, IEnumerable<string> dictionary)
    {
        // Longest first so "reality bites inc" wins over "reality bites".
        foreach (var (find, replace) in replacements.OrderByDescending(r => r.Key.Length))
        {
            text = TextUtil.ReplaceWholeWords(text, find, replace);
        }

        // Dictionary terms fix casing: "atlaspsa" → "AtlasPSA".
        foreach (var term in dictionary.Where(t => !string.IsNullOrWhiteSpace(t)).OrderByDescending(t => t.Length))
        {
            text = TextUtil.ReplaceWholeWords(text, term, term.Trim());
        }

        return text;
    }
}
