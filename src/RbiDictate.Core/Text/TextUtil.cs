using System.Text;
using System.Text.RegularExpressions;

namespace RbiDictate.Core.Text;

public static partial class TextUtil
{
    /// <summary>Lower-case, drop punctuation, collapse whitespace. "Insert my  Signature!" → "insert my signature".</summary>
    public static string Normalize(string text)
    {
        var sb = new StringBuilder(text.Length);
        var lastWasSpace = true;
        foreach (var ch in text.ToLowerInvariant())
        {
            if (char.IsLetterOrDigit(ch) || ch == '\'')
            {
                if (ch != '\'')
                {
                    sb.Append(ch);
                }
                lastWasSpace = false;
            }
            else if (!lastWasSpace)
            {
                sb.Append(' ');
                lastWasSpace = true;
            }
        }
        return sb.ToString().Trim();
    }

    public static int CountWords(string text) =>
        text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length;

    /// <summary>Replace whole-word/phrase matches, case-insensitively.</summary>
    public static string ReplaceWholeWords(string text, string find, string replacement)
    {
        if (string.IsNullOrWhiteSpace(find))
        {
            return text;
        }
        var pattern = $@"(?<![\w]){Regex.Escape(find.Trim())}(?![\w])";
        return Regex.Replace(text, pattern, _ => replacement, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }

    [GeneratedRegex(@"[ \t]{2,}")]
    internal static partial Regex MultiSpace();
}
