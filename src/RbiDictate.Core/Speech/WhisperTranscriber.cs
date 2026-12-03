using System.Runtime.InteropServices;
using RbiDictate.Core.Settings;
using Whisper.net;
using Whisper.net.Ggml;
using Whisper.net.LibraryLoader;

namespace RbiDictate.Core.Speech;

/// <summary>
/// Local speech-to-text with whisper.cpp (via Whisper.net). The model stays loaded for the life of the app.
/// GPU order: CUDA → Vulkan → CPU, whichever loads first.
/// </summary>
public sealed class WhisperTranscriber : IDisposable
{
    public const int SampleRate = 16000;

    private readonly SemaphoreSlim _lock = new(1, 1);
    private WhisperFactory? _factory;
    private WhisperSettings? _settings;

    /// <summary>Which runtime actually loaded (Cuda, Vulkan, Cpu...), for the tray tooltip and logs.</summary>
    public string RuntimeName => _factory is null ? "not loaded" : RuntimeOptions.LoadedLibrary?.ToString() ?? "unknown";

    public bool IsLoaded => _factory is not null;

    /// <summary>True when whisper.cpp fell back to the CPU, which is several times slower for the large model.</summary>
    public bool IsOnCpu => RuntimeOptions.LoadedLibrary == RuntimeLibrary.Cpu;

    /// <summary>Known downloadable models, by file name.</summary>
    private static readonly Dictionary<string, (GgmlType Type, QuantizationType Quant)> KnownModels = new(StringComparer.OrdinalIgnoreCase)
    {
        ["ggml-large-v3-turbo-q8_0.bin"] = (GgmlType.LargeV3Turbo, QuantizationType.Q8_0),
        ["ggml-large-v3-turbo-q5_0.bin"] = (GgmlType.LargeV3Turbo, QuantizationType.Q5_0),
        ["ggml-large-v3-turbo.bin"] = (GgmlType.LargeV3Turbo, QuantizationType.NoQuantization),
        ["ggml-medium.en.bin"] = (GgmlType.MediumEn, QuantizationType.NoQuantization),
        ["ggml-small.en.bin"] = (GgmlType.SmallEn, QuantizationType.NoQuantization),
        ["ggml-base.en.bin"] = (GgmlType.BaseEn, QuantizationType.NoQuantization),
        ["ggml-small.bin"] = (GgmlType.Small, QuantizationType.NoQuantization),
    };

    /// <summary>Downloads the model if it isn't on disk yet. Reports progress as 0..1 when the size is known.</summary>
    public static async Task<string> EnsureModelAsync(string modelsDir, string modelFile, IProgress<double>? progress, CancellationToken ct)
    {
        var path = Path.Combine(modelsDir, modelFile);
        if (File.Exists(path))
        {
            return path;
        }

        if (!KnownModels.TryGetValue(modelFile, out var model))
        {
            throw new FileNotFoundException(
                $"Whisper model '{modelFile}' was not found in {modelsDir}, and it isn't one that can be downloaded automatically. " +
                $"Known names: {string.Join(", ", KnownModels.Keys)}", path);
        }

        Directory.CreateDirectory(modelsDir);
        var partial = path + ".download";

        await using (var source = await WhisperGgmlDownloader.Default.GetGgmlModelAsync(model.Type, model.Quant, ct).ConfigureAwait(false))
        await using (var target = File.Create(partial))
        {
            var buffer = new byte[1 << 20];
            long total = 0;
            long? length = source.CanSeek ? source.Length : null;
            int read;
            while ((read = await source.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
            {
                await target.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
                total += read;
                // Large-v3-turbo q8 is ~870 MB; estimate when the stream doesn't report a length.
                progress?.Report(length is > 0 ? (double)total / length.Value : Math.Min(0.99, total / 870_000_000d));
            }
        }

        File.Move(partial, path, overwrite: true);
        return path;
    }

    public void Load(string modelPath, WhisperSettings settings)
    {
        RuntimeOptions.RuntimeLibraryOrder = RuntimeOrder(settings.UseGpu);

        _factory?.Dispose();
        _factory = WhisperFactory.FromPath(modelPath, new WhisperFactoryOptions
        {
            UseGpu = settings.UseGpu,
            // Flash attention noticeably speeds up the GPU encoder.
            UseFlashAttention = settings.UseGpu,
        });
        _settings = settings;
    }

    /// <summary>
    /// GPU runtimes to try, best first. The CUDA build needs the CUDA 13 toolkit (cuBLAS); Vulkan only needs the
    /// GPU driver. A runtime whose dependencies are missing can load "successfully" and then quietly run on the CPU,
    /// so check the key DLLs up front and skip runtimes that can't work.
    /// </summary>
    public static List<RuntimeLibrary> RuntimeOrder(bool useGpu)
    {
        var order = new List<RuntimeLibrary>();
        if (useGpu && OperatingSystem.IsWindows())
        {
            if (CanLoad("nvcuda.dll") && CanLoad("cublas64_13.dll"))
            {
                order.Add(RuntimeLibrary.Cuda);
            }
            if (CanLoad("vulkan-1.dll"))
            {
                order.Add(RuntimeLibrary.Vulkan);
            }
        }
        else if (useGpu)
        {
            order.Add(RuntimeLibrary.Cuda);
            order.Add(RuntimeLibrary.Vulkan);
        }
        order.Add(RuntimeLibrary.Cpu);
        return order;
    }

    private static bool CanLoad(string library)
    {
        if (!NativeLibrary.TryLoad(library, out var handle))
        {
            return false;
        }
        NativeLibrary.Free(handle);
        return true;
    }

    /// <summary>Applies language/thread changes without reloading the model.</summary>
    public void Configure(WhisperSettings settings) => _settings = settings;

    /// <param name="samples">16 kHz mono float samples in [-1, 1].</param>
    /// <param name="prompt">Optional text to bias spelling (dictionary terms).</param>
    public async Task<string> TranscribeAsync(float[] samples, string? prompt, CancellationToken ct = default)
    {
        if (_factory is null || _settings is null)
        {
            throw new InvalidOperationException("Speech model is not loaded yet.");
        }

        // whisper.cpp needs at least ~1 s of audio; pad short clips with silence.
        if (samples.Length < SampleRate)
        {
            Array.Resize(ref samples, SampleRate + SampleRate / 10);
        }

        await _lock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var builder = _factory.CreateBuilder()
                .WithNoContext()
                .WithTemperature(0f);

            builder = string.Equals(_settings.Language, "auto", StringComparison.OrdinalIgnoreCase)
                ? builder.WithLanguageDetection()
                : builder.WithLanguage(_settings.Language);

            if (_settings.Threads > 0)
            {
                builder = builder.WithThreads(_settings.Threads);
            }

            if (!string.IsNullOrWhiteSpace(prompt))
            {
                builder = builder.WithPrompt(prompt);
            }

            await using var processor = builder.Build();
            var parts = new List<string>();
            await foreach (var segment in processor.ProcessAsync(samples, ct).ConfigureAwait(false))
            {
                parts.Add(segment.Text.Trim());
            }
            return string.Join(" ", parts.Where(p => p.Length > 0));
        }
        finally
        {
            _lock.Release();
        }
    }

    /// <summary>Builds Whisper's initial prompt from dictionary terms so names are spelled right.</summary>
    public static string? BuildPrompt(IReadOnlyCollection<string> dictionary)
    {
        var terms = dictionary.Where(t => !string.IsNullOrWhiteSpace(t)).Select(t => t.Trim()).ToList();
        // Whisper's prompt window is ~224 tokens; keep it well under that.
        var prompt = string.Join(", ", terms);
        if (prompt.Length > 600)
        {
            prompt = prompt[..600];
        }
        return terms.Count == 0 ? null : prompt + ".";
    }

    public void Dispose()
    {
        _factory?.Dispose();
        _lock.Dispose();
    }
}
