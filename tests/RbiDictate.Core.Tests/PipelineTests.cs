using System.Net;
using System.Text;
using System.Text.Json;
using RbiDictate.Core.Cleanup;
using RbiDictate.Core.Settings;

namespace RbiDictate.Core.Tests;

public class PipelineTests
{
    private sealed class FakeModel(Func<IReadOnlyList<ChatMessage>, string> reply, TimeSpan? delay = null) : IChatModel
    {
        public int Calls { get; private set; }
        public IReadOnlyList<ChatMessage>? LastMessages { get; private set; }

        public async Task<string> CompleteAsync(CleanupSettings settings, IReadOnlyList<ChatMessage> messages, CancellationToken ct)
        {
            Calls++;
            LastMessages = messages;
            if (delay is { } d)
            {
                await Task.Delay(d, ct);
            }
            return reply(messages);
        }
    }

    private static AppSettings Settings() => new()
    {
        Dictionary = ["AtlasPSA"],
        Replacements = new() { ["atlas psa"] = "AtlasPSA" },
        Snippets = new() { ["my signature"] = "— J" },
    };

    [Fact]
    public async Task CleansLongUtteranceWithStyleForApp()
    {
        var model = new FakeModel(_ => "Let's ship AtlasPSA on Friday.");
        var result = await new TextPipeline(model).ProcessAsync("um lets ship atlas psa on uh friday", false, "OUTLOOK", Settings());

        Assert.Equal(TextSource.Cleaned, result.Source);
        Assert.Equal(DictationStyle.Formal, result.Style);
        Assert.Equal("Let's ship AtlasPSA on Friday.", result.Text);
        Assert.Contains("Professional tone", model.LastMessages![0].Content);
        Assert.Contains("AtlasPSA", model.LastMessages[0].Content);
        Assert.Equal("<transcript>um lets ship AtlasPSA on uh friday</transcript>", model.LastMessages[^1].Content);
    }

    [Fact]
    public async Task SnippetBypassesModel()
    {
        var model = new FakeModel(_ => throw new InvalidOperationException());
        var result = await new TextPipeline(model).ProcessAsync("Insert my signature.", false, "notepad", Settings());
        Assert.Equal(TextSource.Snippet, result.Source);
        Assert.Equal("— J", result.Text);
        Assert.Equal(0, model.Calls);
    }

    [Theory]
    [InlineData("windowsterminal", "git status and then push it")]   // Raw style
    [InlineData("notepad", "Sounds good.")]                           // too short
    public async Task SkipsModelForRawStyleOrShortText(string app, string spoken)
    {
        var model = new FakeModel(_ => "nope");
        var result = await new TextPipeline(model).ProcessAsync(spoken, false, app, Settings());
        Assert.Equal(TextSource.Transcript, result.Source);
        Assert.Equal(spoken, result.Text);
        Assert.Equal(0, model.Calls);
    }

    [Fact]
    public async Task FallsBackOnTimeout()
    {
        var settings = Settings();
        settings.Cleanup.TimeoutSeconds = 1;
        var model = new FakeModel(_ => "late", TimeSpan.FromSeconds(5));
        var result = await new TextPipeline(model).ProcessAsync("this is a sentence that is long enough", false, null, settings);
        Assert.Equal(TextSource.CleanupFallback, result.Source);
        Assert.Equal("this is a sentence that is long enough", result.Text);
    }

    [Fact]
    public async Task FallsBackWhenModelAnswersInsteadOfCleaning()
    {
        var model = new FakeModel(_ => "Great question! Here are ten detailed reasons why you should consider migrating your entire infrastructure to the cloud this year.");
        var result = await new TextPipeline(model).ProcessAsync("why should we move to the cloud", false, null, Settings());
        Assert.Equal(TextSource.CleanupFallback, result.Source);
        Assert.Equal("why should we move to the cloud", result.Text);
    }

    [Fact]
    public async Task EmptyWhenSilenceHallucination()
    {
        var result = await new TextPipeline(new FakeModel(_ => "x")).ProcessAsync("Thanks for watching!", true, null, Settings());
        Assert.Equal(TextSource.Empty, result.Source);
    }

    private sealed class RecordingHandler(string responseJson) : HttpMessageHandler
    {
        public string? RequestBody { get; private set; }
        public Uri? RequestUri { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            RequestUri = request.RequestUri;
            RequestBody = request.Content is null ? null : await request.Content.ReadAsStringAsync(ct);
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(responseJson, Encoding.UTF8, "application/json") };
        }
    }

    [Fact]
    public async Task OllamaRequestShape()
    {
        var handler = new RecordingHandler("""{"message":{"role":"assistant","content":"Hi."}}""");
        using var ollama = new OllamaCleaner(handler);
        var reply = await ollama.CompleteAsync(new CleanupSettings(), [new("user", "hi")], CancellationToken.None);

        Assert.Equal("Hi.", reply);
        Assert.Equal("http://localhost:11434/api/chat", handler.RequestUri!.ToString());
        using var doc = JsonDocument.Parse(handler.RequestBody!);
        Assert.Equal("qwen3:8b", doc.RootElement.GetProperty("model").GetString());
        Assert.False(doc.RootElement.GetProperty("stream").GetBoolean());
        Assert.False(doc.RootElement.GetProperty("think").GetBoolean());
        Assert.Equal("user", doc.RootElement.GetProperty("messages")[0].GetProperty("role").GetString());
        Assert.Equal("hi", doc.RootElement.GetProperty("messages")[0].GetProperty("content").GetString());
    }

    [Fact]
    public async Task OllamaStatusDetectsInstalledModel()
    {
        var handler = new RecordingHandler("""{"models":[{"name":"qwen3:8b"},{"name":"llama3.2:latest"}]}""");
        using var ollama = new OllamaCleaner(handler);
        var status = await ollama.CheckAsync(new CleanupSettings { Model = "llama3.2" });
        Assert.True(status.ServerReachable);
        Assert.True(status.ModelInstalled);
    }

    [Fact]
    public void SettingsRoundTripWithCommentsAndCaseInsensitiveApps()
    {
        var dir = Path.Combine(Path.GetTempPath(), "rbi-dictate-tests-" + Guid.NewGuid());
        var path = Path.Combine(dir, "settings.json");
        try
        {
            var store = new SettingsStore(path);
            var created = store.Load(); // creates defaults
            Assert.True(File.Exists(path));
            Assert.Equal("Ctrl+Win", created.Hotkey);

            File.WriteAllText(path, """
                {
                  // my settings
                  "hotkey": "F9",
                  "appStyles": { "Code.exe": "Raw" },
                  "defaultStyle": "Casual",
                }
                """);
            var loaded = store.Load();
            Assert.Equal("F9", loaded.Hotkey);
            Assert.Equal(DictationStyle.Raw, loaded.StyleFor("code"));
            Assert.Equal(DictationStyle.Casual, loaded.StyleFor("notepad"));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }
}
