using System.Diagnostics;
using RbiDictate.Core.Cleanup;
using RbiDictate.Core.Settings;
using RbiDictate.Core.Text;

namespace RbiDictate.Core;

public enum TextSource
{
    /// <summary>Nothing to insert (silence, or Whisper hallucination on silence).</summary>
    Empty,
    Snippet,
    /// <summary>Whisper output with dictionary fixes, no AI (Raw style, short utterance, or AI disabled).</summary>
    Transcript,
    /// <summary>AI-cleaned text.</summary>
    Cleaned,
    /// <summary>AI was tried but failed / timed out / returned something implausible; transcript used instead.</summary>
    CleanupFallback,
}

public sealed record TextResult(string Text, TextSource Source, DictationStyle Style, long CleanupMs, string? Note = null);

/// <summary>
/// Everything that happens to a transcript after speech recognition:
/// filter junk → snippet? → word fixes → AI cleanup (style per app) → final word fixes.
/// </summary>
public sealed class TextPipeline(IChatModel? chatModel)
{
    public async Task<TextResult> ProcessAsync(
        string rawTranscript,
        bool audioWasQuiet,
        string? processName,
        AppSettings settings,
        CancellationToken ct = default)
    {
        var style = settings.StyleFor(processName);

        var transcript = TranscriptFilter.Clean(rawTranscript, audioWasQuiet);
        if (transcript.Length == 0)
        {
            return new TextResult("", TextSource.Empty, style, 0);
        }

        var snippet = SnippetMatcher.Match(transcript, settings.Snippets);
        if (snippet is not null)
        {
            return new TextResult(snippet, TextSource.Snippet, style, 0);
        }

        transcript = WordFixer.Apply(transcript, settings.Replacements, settings.Dictionary);

        var skipAi = chatModel is null
            || !settings.Cleanup.Enabled
            || style == DictationStyle.Raw
            || TextUtil.CountWords(transcript) < settings.Cleanup.MinWords;

        if (skipAi)
        {
            return new TextResult(transcript, TextSource.Transcript, style, 0);
        }

        var sw = Stopwatch.StartNew();
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(Math.Max(1, settings.Cleanup.TimeoutSeconds)));

            var messages = CleanupPrompt.Build(transcript, style, settings.Dictionary);
            var reply = await chatModel!.CompleteAsync(settings.Cleanup, messages, timeout.Token).ConfigureAwait(false);
            var cleaned = CleanupOutputGuard.Sanitize(reply);

            if (!CleanupOutputGuard.IsPlausible(transcript, cleaned))
            {
                return new TextResult(transcript, TextSource.CleanupFallback, style, sw.ElapsedMilliseconds, "AI reply rejected as implausible");
            }

            cleaned = WordFixer.Apply(cleaned, settings.Replacements, settings.Dictionary);
            return new TextResult(cleaned, TextSource.Cleaned, style, sw.ElapsedMilliseconds);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return new TextResult(transcript, TextSource.CleanupFallback, style, sw.ElapsedMilliseconds, "AI cleanup timed out");
        }
        catch (Exception ex) when (ex is HttpRequestException or OllamaException or System.Text.Json.JsonException)
        {
            return new TextResult(transcript, TextSource.CleanupFallback, style, sw.ElapsedMilliseconds, "AI cleanup failed: " + ex.Message);
        }
    }
}
