using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using RbiDictate.Core.Settings;

namespace RbiDictate.Core.Cleanup;

public sealed class OllamaException(string message) : Exception(message);

/// <summary>Talks to a local Ollama server (http://127.0.0.1:11434). Nothing leaves the machine.</summary>
public sealed class OllamaCleaner : IChatModel, IDisposable
{
    private readonly HttpClient _http;
    private readonly TimeProvider _clock;
    private DateTimeOffset _skipUntil = DateTimeOffset.MinValue;

    /// <summary>After a failed connection, skip Ollama for this long so dictation isn't held up by repeated timeouts.</summary>
    public static readonly TimeSpan RetryAfter = TimeSpan.FromSeconds(30);

    public OllamaCleaner(HttpMessageHandler? handler = null, TimeProvider? clock = null)
    {
        _clock = clock ?? TimeProvider.System;
        _http = handler is null ? new HttpClient() : new HttpClient(handler);
        _http.Timeout = Timeout.InfiniteTimeSpan; // per-call timeouts via CancellationToken
    }

    public sealed record Status(bool ServerReachable, bool ModelInstalled, string? Error, IReadOnlyList<string> InstalledModels);

    /// <summary>Checks the server is running and the model has been pulled.</summary>
    public async Task<Status> CheckAsync(CleanupSettings settings, CancellationToken ct = default)
    {
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(5));
            var tags = await _http.GetFromJsonAsync<TagsResponse>(Url(settings, "/api/tags"), cts.Token).ConfigureAwait(false);
            _skipUntil = DateTimeOffset.MinValue;
            var names = tags?.Models?.Select(m => m.Name).ToList() ?? [];
            var wanted = NormalizeTag(settings.Model);
            var installed = names.Any(n => NormalizeTag(n) == wanted);
            return new Status(true, installed, null, names);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            return new Status(false, false, ex is TaskCanceledException ? "no answer within 5 seconds" : ex.Message, []);
        }
    }

    /// <summary>
    /// Downloads a model into Ollama (like <c>ollama pull</c>), reporting overall progress 0..1.
    /// Ollama streams one JSON object per line; each layer reports its own total/completed bytes.
    /// </summary>
    public async Task PullAsync(CleanupSettings settings, string model, IProgress<double>? progress, CancellationToken ct = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, Url(settings, "/api/pull"))
        {
            Content = JsonContent.Create(new { model, stream = true }),
        };
        using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            throw new OllamaException($"Downloading {model} failed: Ollama returned {(int)response.StatusCode}");
        }

        var layers = new Dictionary<string, (long Total, long Done)>();
        await using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        using var reader = new StreamReader(stream);
        string? line;
        var succeeded = false;
        while ((line = await reader.ReadLineAsync(ct).ConfigureAwait(false)) is not null)
        {
            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }
            var update = JsonSerializer.Deserialize<PullUpdate>(line);
            if (update is null)
            {
                continue;
            }
            if (!string.IsNullOrEmpty(update.Error))
            {
                throw new OllamaException($"Downloading {model} failed: {update.Error}");
            }
            if (update.Digest is { } digest && update.Total > 0)
            {
                layers[digest] = (update.Total, update.Completed);
                var total = layers.Values.Sum(l => l.Total);
                progress?.Report(total == 0 ? 0 : Math.Min(1, (double)layers.Values.Sum(l => l.Done) / total));
            }
            if (update.Status == "success")
            {
                succeeded = true;
            }
        }

        if (!succeeded)
        {
            throw new OllamaException($"Downloading {model} stopped before it finished");
        }
        progress?.Report(1);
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
        await PostChatAsync(settings, request, ct).ConfigureAwait(false);
    }

    /// <summary>Returns the model's reply text (unsanitized).</summary>
    public async Task<string> CompleteAsync(CleanupSettings settings, IReadOnlyList<ChatMessage> messages, CancellationToken ct)
    {
        var now = _clock.GetUtcNow();
        if (now < _skipUntil)
        {
            throw new OllamaException($"Ollama wasn't reachable a moment ago; retrying in {(int)(_skipUntil - now).TotalSeconds + 1} s");
        }

        var request = new ChatRequest
        {
            Model = settings.Model,
            Messages = messages.Select(m => new ChatMessage(m.Role, m.Content)).ToList(),
            KeepAlive = settings.KeepAlive,
            // Cleaned text is never longer than what was said; cap output so a runaway reply can't stall dictation.
            Options = new() { Temperature = settings.Temperature, NumPredict = Math.Max(64, (messages.Count > 0 ? messages[^1].Content.Length : 0) + 32) },
        };

        try
        {
            return await PostChatAsync(settings, request, ct).ConfigureAwait(false);
        }
        catch (HttpRequestException)
        {
            // Connection refused / reset: Ollama isn't running. Don't make the next dictations wait for it.
            _skipUntil = _clock.GetUtcNow() + RetryAfter;
            throw;
        }
        catch (OllamaException ex) when (ex.Message.Contains("think", StringComparison.OrdinalIgnoreCase))
        {
            // Some models/Ollama versions reject the "think" option; ask again without it.
            request.Think = null;
            return await PostChatAsync(settings, request, ct).ConfigureAwait(false);
        }
    }

    private async Task<string> PostChatAsync(CleanupSettings settings, ChatRequest request, CancellationToken ct)
    {
        using var response = await _http.PostAsJsonAsync(Url(settings, "/api/chat"), request, ct).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            var text = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            string? error = null;
            try
            {
                error = JsonDocument.Parse(text).RootElement.GetProperty("error").GetString();
            }
            catch (Exception)
            {
                // Not Ollama's JSON error shape; fall back to the status code.
            }
            throw new OllamaException($"Ollama returned {(int)response.StatusCode}: {error ?? response.ReasonPhrase}");
        }
        var body = await response.Content.ReadFromJsonAsync<ChatResponse>(ct).ConfigureAwait(false);
        return body?.Message?.Content ?? "";
    }

    public void Dispose() => _http.Dispose();

    // "localhost" makes Windows try IPv6 (::1) first; Ollama listens on IPv4 only, and the refused attempt
    // can cost ~2 s per connection on Windows. Go straight to 127.0.0.1.
    internal static string Url(CleanupSettings s, string path)
    {
        var baseUrl = s.OllamaUrl.Trim().TrimEnd('/');
        if (Uri.TryCreate(baseUrl, UriKind.Absolute, out var uri) && uri.IsLoopback && uri.Host == "localhost")
        {
            baseUrl = new UriBuilder(uri) { Host = "127.0.0.1" }.Uri.ToString().TrimEnd('/');
        }
        return baseUrl + path;
    }

    // "qwen3:8b" and "qwen3:8b" match; "llama3.2" means "llama3.2:latest".
    internal static string NormalizeTag(string name) =>
        (name.Contains(':') ? name : name + ":latest").ToLowerInvariant();

    internal sealed class ChatRequest
    {
        [JsonPropertyName("model")] public string Model { get; set; } = "";
        [JsonPropertyName("messages")] public List<ChatMessage> Messages { get; set; } = [];
        [JsonPropertyName("stream")] public bool Stream { get; set; }
        // Qwen3 and other "thinking" models: skip the reasoning step, we want speed.
        [JsonPropertyName("think"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public bool? Think { get; set; } = false;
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

    internal sealed class PullUpdate
    {
        [JsonPropertyName("status")] public string? Status { get; set; }
        [JsonPropertyName("digest")] public string? Digest { get; set; }
        [JsonPropertyName("total")] public long Total { get; set; }
        [JsonPropertyName("completed")] public long Completed { get; set; }
        [JsonPropertyName("error")] public string? Error { get; set; }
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
