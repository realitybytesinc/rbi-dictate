using System.Text.Json;

namespace RbiDictate.Core.Storage;

public sealed record HistoryEntry(
    DateTimeOffset Time,
    string? App,
    string Style,
    string Source,
    string Raw,
    string Inserted,
    long AudioMs,
    long SpeechMs,
    long CleanupMs);

/// <summary>Append-only local history (one JSON object per line). Never leaves the PC.</summary>
public sealed class HistoryLog(string path)
{
    private readonly object _gate = new();

    public string Path { get; } = path;

    public void Append(HistoryEntry entry)
    {
        var line = JsonSerializer.Serialize(entry);
        lock (_gate)
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);
            File.AppendAllText(Path, line + Environment.NewLine);
        }
    }
}
