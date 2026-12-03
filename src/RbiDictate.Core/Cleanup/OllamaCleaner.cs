using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using RbiDictate.Core.Settings;

namespace RbiDictate.Core.Cleanup;

/// <summary>Talks to a local Ollama server (http://localhost:11434). Nothing leaves the machine.</summary>
public sealed class OllamaCleaner : IChatModel, IDisposable
{
    private readonly HttpClient _http;

    public OllamaCleaner(HttpMessageHandler? handler = null)
    {
        _http = handler is null ? new HttpClient() : new HttpClient(handler);
        _http.Timeout = Timeout.InfiniteTimeSpan; // per-call timeouts via CancellationToken
    }

    public sealed record Status(bool ServerReachable, bool ModelInstalled, string? Error);

    /// <summary>Checks the server is running and the model has been pulled.</summary>
    public async Task<Status> CheckAsync(CleanupSettings settings, CancellationToken ct = default)
    {
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(3));
            var tags = await _http.GetFromJsonAsync<TagsResponse>(Url(settings, "/api/tags"), cts.Token).ConfigureAwait(false);
            var wanted = NormalizeTag(settings.Model);
            var installed = tags?.Models?.Any(m => NormalizeTag(m.Name) == wanted) ?? false;
            return new Status(true, installed, null);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            return new Status(false, false, ex.Message);
        }
    }

    /// <summary>Loads the model into GPU memory so the first real dictation is fast.</summary>
    public async Task WarmUpAsync(CleanupSettings settings, CancellationToken ct = default)
    {
        var request = new ChatRequest
        {
            Model = settings.Model,
            Messages = [new("user", "<transcript>hello</transcript>")],
            KeepAlive = settings.KeepAlive,
            Options = new() { Temperature = 0, NumPredict = 1 },
        };
        using var response = await _http.PostAsJsonAsync(Url(settings, "/api/chat"), request, ct).ConfigureAwait(false);
    }

    /// <summary>Returns the model's reply text (unsanitized).</summary>
    public async Task<string> CompleteAsync(CleanupSettings settings, IReadOnlyList<ChatMessage> messages, CancellationToken ct)
    {
        var request = new ChatRequest
        {
            Model = settings.Model,
            Messages = messages.Select(m => new ChatMessage(m.Role, m.Content)).ToList(),
            KeepAlive = settings.KeepAlive,
            Options = new() { Temperature = settings.Temperature },
        };

        using var response = await _http.PostAsJsonAsync(Url(settings, "/api/chat"), request, ct).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadFromJsonAsync<ChatResponse>(ct).ConfigureAwait(false);
        return body?.Message?.Content ?? "";
    }

    public void Dispose() => _http.Dispose();

    private static string Url(CleanupSettings s, string path) => s.OllamaUrl.TrimEnd('/') + path;

    // "qwen3:8b" and "qwen3:8b" match; "llama3.2" means "llama3.2:latest".
    internal static string NormalizeTag(string name) =>
        (name.Contains(':') ? name : name + ":latest").ToLowerInvariant();

    internal sealed class ChatRequest
    {
        [JsonPropertyName("model")] public string Model { get; set; } = "";
        [JsonPropertyName("messages")] public List<ChatMessage> Messages { get; set; } = [];
        [JsonPropertyName("stream")] public bool Stream { get; set; }
        // Qwen3 and other "thinking" models: skip the reasoning step, we want speed.
        [JsonPropertyName("think")] public bool Think { get; set; }
        [JsonPropertyName("keep_alive")] public string KeepAlive { get; set; } = "60m";
        [JsonPropertyName("options")] public ModelOptions Options { get; set; } = new();
    }

    internal sealed class ModelOptions
    {
        [JsonPropertyName("temperature")] public float Temperature { get; set; }
        [JsonPropertyName("num_predict"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public int? NumPredict { get; set; }
    }

    internal sealed class ChatResponse
    {
        [JsonPropertyName("message")] public ChatMessageDto? Message { get; set; }
    }

    internal sealed class ChatMessageDto
    {
        [JsonPropertyName("content")] public string? Content { get; set; }
    }

    internal sealed class TagsResponse
    {
        [JsonPropertyName("models")] public List<TagModel>? Models { get; set; }
    }

    internal sealed class TagModel
    {
        [JsonPropertyName("name")] public string Name { get; set; } = "";
    }
}
