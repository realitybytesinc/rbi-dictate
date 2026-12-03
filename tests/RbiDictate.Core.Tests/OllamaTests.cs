using System.Net;
using System.Text;
using RbiDictate.Core.Cleanup;
using RbiDictate.Core.Settings;

namespace RbiDictate.Core.Tests;

public class OllamaTests
{
    private sealed class ScriptedHandler(params Func<HttpRequestMessage, HttpResponseMessage>[] responses) : HttpMessageHandler
    {
        public List<string> Bodies { get; } = [];
        private int _next;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Bodies.Add(request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct));
            return responses[Math.Min(_next++, responses.Length - 1)](request);
        }
    }

    private sealed class ManualClock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 1, 1, 9, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private static HttpResponseMessage Json(HttpStatusCode code, string json) =>
        new(code) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    [Theory]
    [InlineData("http://localhost:11434", "http://127.0.0.1:11434/api/chat")]
    [InlineData("http://localhost:11434/", "http://127.0.0.1:11434/api/chat")]
    [InlineData("http://127.0.0.1:11434", "http://127.0.0.1:11434/api/chat")]
    [InlineData("http://gpu-box:11434", "http://gpu-box:11434/api/chat")]
    public void UrlAvoidsLocalhostIpv6Delay(string configured, string expected) =>
        Assert.Equal(expected, OllamaCleaner.Url(new CleanupSettings { OllamaUrl = configured }, "/api/chat"));

    [Fact]
    public async Task SurfacesOllamaErrorMessage()
    {
        var handler = new ScriptedHandler(_ => Json(HttpStatusCode.NotFound, """{"error":"model \"qwen3:8b\" not found, try pulling it first"}"""));
        using var ollama = new OllamaCleaner(handler);
        var ex = await Assert.ThrowsAsync<OllamaException>(() => ollama.CompleteAsync(new CleanupSettings(), [new("user", "hi")], CancellationToken.None));
        Assert.Contains("not found, try pulling it first", ex.Message);
    }

    [Fact]
    public async Task RetriesWithoutThinkWhenRejected()
    {
        var handler = new ScriptedHandler(
            _ => Json(HttpStatusCode.BadRequest, """{"error":"\"llama3.2\" does not support thinking"}"""),
            _ => Json(HttpStatusCode.OK, """{"message":{"content":"Hi."}}"""));
        using var ollama = new OllamaCleaner(handler);
        var reply = await ollama.CompleteAsync(new CleanupSettings { Model = "llama3.2" }, [new("user", "hi")], CancellationToken.None);

        Assert.Equal("Hi.", reply);
        Assert.Contains("\"think\":false", handler.Bodies[0]);
        Assert.DoesNotContain("think", handler.Bodies[1]);
    }

    [Fact]
    public async Task SkipsOllamaBrieflyAfterConnectionFailure()
    {
        var clock = new ManualClock();
        var calls = 0;
        var handler = new ScriptedHandler(_ => { calls++; throw new HttpRequestException("No connection could be made"); });
        using var ollama = new OllamaCleaner(handler, clock);
        var settings = new CleanupSettings();

        await Assert.ThrowsAsync<HttpRequestException>(() => ollama.CompleteAsync(settings, [new("user", "a")], CancellationToken.None));
        // Within the retry window: fails instantly without touching the network.
        await Assert.ThrowsAsync<OllamaException>(() => ollama.CompleteAsync(settings, [new("user", "b")], CancellationToken.None));
        Assert.Equal(1, calls);

        clock.Now += OllamaCleaner.RetryAfter + TimeSpan.FromSeconds(1);
        await Assert.ThrowsAsync<HttpRequestException>(() => ollama.CompleteAsync(settings, [new("user", "c")], CancellationToken.None));
        Assert.Equal(2, calls);
    }

    [Fact]
    public async Task PipelineFallsBackFastWhenOllamaIsDown()
    {
        var handler = new ScriptedHandler(_ => throw new HttpRequestException("No connection could be made"));
        using var ollama = new OllamaCleaner(handler);
        var pipeline = new TextPipeline(ollama);

        var first = await pipeline.ProcessAsync("this sentence is long enough to clean", false, null, new AppSettings());
        var second = await pipeline.ProcessAsync("and so is this second one here", false, null, new AppSettings());

        Assert.Equal(TextSource.CleanupFallback, first.Source);
        Assert.Equal(TextSource.CleanupFallback, second.Source);
        Assert.Contains("retrying in", second.Note);
        Assert.Single(handler.Bodies);
    }

    [Fact]
    public void UpgradesOldDefaultsButKeepsUserChoices()
    {
        var dir = Path.Combine(Path.GetTempPath(), "rbi-dictate-tests-" + Guid.NewGuid());
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "settings.json");
        try
        {
            File.WriteAllText(path, """
                { "microphone": "Jabra",
                  "cleanup": { "ollamaUrl": "http://localhost:11434", "keepAlive": "60m", "model": "qwen3:14b" } }
                """);
            var settings = new SettingsStore(path).Load();
            Assert.Equal("http://127.0.0.1:11434", settings.Cleanup.OllamaUrl);
            Assert.Equal("12h", settings.Cleanup.KeepAlive);
            Assert.Equal("qwen3:14b", settings.Cleanup.Model);
            Assert.Equal("Jabra", settings.Microphone);
            Assert.Contains($"\"SettingsVersion\": {AppSettings.CurrentVersion}", File.ReadAllText(path));

            // Already-upgraded files aren't touched again.
            File.WriteAllText(path, """{ "settingsVersion": 3, "cleanup": { "keepAlive": "60m" } }""");
            Assert.Equal("60m", new SettingsStore(path).Load().Cleanup.KeepAlive);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }
}
