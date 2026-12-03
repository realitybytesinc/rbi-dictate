using RbiDictate.Core.Settings;

namespace RbiDictate.Core.Cleanup;

/// <summary>A local chat model used for cleanup. Implemented by <see cref="OllamaCleaner"/>; faked in tests.</summary>
public interface IChatModel
{
    Task<string> CompleteAsync(CleanupSettings settings, IReadOnlyList<ChatMessage> messages, CancellationToken ct);
}
