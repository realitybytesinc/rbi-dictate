using RbiDictate.Core.Cleanup;
using RbiDictate.Core.Speech;
using RbiDictate.Core.Text;

namespace RbiDictate.Core.Tests;

public class TextTests
{
    [Theory]
    [InlineData("Insert my  Email Signature!", "insert my email signature")]
    [InlineData("  Don't stop. ", "dont stop")]
    [InlineData("...", "")]
    public void Normalize(string input, string expected) => Assert.Equal(expected, TextUtil.Normalize(input));

    [Theory]
    [InlineData("My email signature.")]
    [InlineData("insert my email signature")]
    [InlineData("Paste, my email signature!")]
    public void SnippetMatchesWholeUtterance(string spoken)
    {
        var snippets = new Dictionary<string, string> { ["my email signature"] = "SIG" };
        Assert.Equal("SIG", SnippetMatcher.Match(spoken, snippets));
    }

    [Fact]
    public void SnippetDoesNotMatchInsideSentence()
    {
        var snippets = new Dictionary<string, string> { ["my email signature"] = "SIG" };
        Assert.Null(SnippetMatcher.Match("I updated my email signature yesterday", snippets));
    }

    [Theory]
    [InlineData("[BLANK_AUDIO]", false, "")]
    [InlineData("Thank you.", true, "")]
    [InlineData("Thank you.", false, "Thank you.")]
    [InlineData("Hello (music playing) there", false, "Hello there")]
    [InlineData(" Send it today. ", false, "Send it today.")]
    public void TranscriptFilterRemovesJunk(string raw, bool quiet, string expected) =>
        Assert.Equal(expected, TranscriptFilter.Clean(raw, quiet));

    [Fact]
    public void WordFixerAppliesReplacementsThenDictionaryCasing()
    {
        var text = WordFixer.Apply(
            "reality bites uses atlaspsa and atlas psa daily",
            new Dictionary<string, string> { ["reality bites"] = "Reality Bytes", ["atlas psa"] = "AtlasPSA" },
            ["AtlasPSA"]);
        Assert.Equal("Reality Bytes uses AtlasPSA and AtlasPSA daily", text);
    }

    [Fact]
    public void WordFixerRespectsWordBoundaries()
    {
        var text = WordFixer.Apply("the cat sat on the category", new Dictionary<string, string> { ["cat"] = "dog" }, []);
        Assert.Equal("the dog sat on the category", text);
    }

    [Theory]
    [InlineData("<think>\nhmm\n</think>\n\nHello there.", "Hello there.")]
    [InlineData("\"Hello there.\"", "Hello there.")]
    [InlineData("Here is the cleaned text:\nHello there.", "Hello there.")]
    [InlineData("<transcript>Hello there.</transcript>", "Hello there.")]
    [InlineData("He said \"hi\" to me.", "He said \"hi\" to me.")]
    public void SanitizeStripsWrappers(string reply, string expected) =>
        Assert.Equal(expected, CleanupOutputGuard.Sanitize(reply));

    [Fact]
    public void PlausibilityRejectsAnswersAndSummaries()
    {
        var raw = "um can you tell me what the capital of France is";
        Assert.True(CleanupOutputGuard.IsPlausible(raw, "Can you tell me what the capital of France is?"));
        Assert.False(CleanupOutputGuard.IsPlausible(raw,
            "The capital of France is Paris. It is known for the Eiffel Tower, the Louvre, and its cafés, and has been the capital for centuries."));

        var longRaw = string.Join(' ', Enumerable.Repeat("we need to review the quarterly numbers before the meeting", 3));
        Assert.False(CleanupOutputGuard.IsPlausible(longRaw, "Review numbers."));
        Assert.False(CleanupOutputGuard.IsPlausible(raw, "   "));
    }

    [Fact]
    public void AudioMathDetectsSilence()
    {
        var silence = new float[16000];
        Assert.True(AudioMath.IsMostlySilent(silence));

        var tone = Enumerable.Range(0, 16000).Select(i => 0.3f * MathF.Sin(i * 0.1f)).ToArray();
        Assert.False(AudioMath.IsMostlySilent(tone));
    }

    [Fact]
    public void Pcm16ConversionAndGain()
    {
        byte[] pcm = [0x00, 0x40, 0x00, 0xC0]; // +16384, -16384
        var samples = AudioMath.Pcm16ToFloat(pcm, gain: 3f);
        Assert.Equal(1f, samples[0]);   // clipped
        Assert.Equal(-1f, samples[1]);  // clipped
        Assert.Equal(0.5f, AudioMath.Pcm16ToFloat(pcm)[0]);
    }

    [Fact]
    public void WhisperPromptFromDictionary()
    {
        Assert.Null(WhisperTranscriber.BuildPrompt([]));
        Assert.Equal("Reality Bytes, AtlasPSA.", WhisperTranscriber.BuildPrompt(["Reality Bytes", " AtlasPSA ", ""]));
    }
}
