using System.Globalization;

namespace RbiDictate.Core.Setup;

/// <summary>An NVIDIA GPU as reported by nvidia-smi.</summary>
public sealed record GpuInfo(string Name, int VramMb);

/// <summary>
/// Which models to use on a given PC. Chosen automatically on first run so staff with ordinary
/// office laptops get something fast, and people with big GPUs get the best quality.
/// </summary>
public sealed record ModelProfile(string Name, string WhisperModel, string CleanupModel, bool UseGpu, string Description)
{
    /// <summary>NVIDIA GPU with 10 GB+ video memory (e.g. RTX 4080/5080 laptop, 3080 desktop).</summary>
    public static readonly ModelProfile Large = new("Large", "ggml-large-v3-turbo-q8_0.bin", "qwen3:8b", true,
        "best accuracy and cleanup (needs about 8 GB of video memory)");

    /// <summary>NVIDIA GPU with 6–10 GB.</summary>
    public static readonly ModelProfile Medium = new("Medium", "ggml-large-v3-turbo-q5_0.bin", "qwen3:4b", true,
        "high accuracy with a lighter cleanup model");

    /// <summary>No usable NVIDIA GPU: everything on the CPU, so keep both models small.</summary>
    public static readonly ModelProfile Light = new("Light", "ggml-small.en.bin", "qwen3:1.7b", false,
        "small models that run well without a dedicated graphics card");

    public static ModelProfile For(GpuInfo? gpu) => gpu switch
    {
        { VramMb: >= 10_000 } => Large,
        { VramMb: >= 6_000 } => Medium,
        _ => Light,
    };

    /// <summary>
    /// Parses <c>nvidia-smi --query-gpu=name,memory.total --format=csv,noheader,nounits</c>,
    /// returning the GPU with the most memory, or null if none.
    /// </summary>
    public static GpuInfo? ParseNvidiaSmi(string output)
    {
        GpuInfo? best = null;
        foreach (var line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var comma = line.LastIndexOf(',');
            if (comma <= 0)
            {
                continue;
            }
            var name = line[..comma].Trim();
            if (!int.TryParse(line[(comma + 1)..].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var mb))
            {
                continue;
            }
            if (best is null || mb > best.VramMb)
            {
                best = new GpuInfo(name, mb);
            }
        }
        return best;
    }
}
