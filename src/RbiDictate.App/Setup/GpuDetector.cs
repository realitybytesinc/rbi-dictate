using System.Diagnostics;
using System.IO;
using RbiDictate.Core.Setup;

namespace RbiDictate.App.Setup;

internal static class GpuDetector
{
    /// <summary>Asks the NVIDIA driver (nvidia-smi ships with it) for the GPU name and memory. Null if there's no NVIDIA GPU.</summary>
    public static async Task<GpuInfo?> DetectNvidiaAsync()
    {
        var exe = Path.Combine(Environment.SystemDirectory, "nvidia-smi.exe");
        if (!File.Exists(exe))
        {
            exe = "nvidia-smi.exe"; // older drivers put it on PATH instead
        }

        try
        {
            using var process = Process.Start(new ProcessStartInfo(exe, "--query-gpu=name,memory.total --format=csv,noheader,nounits")
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            });
            if (process is null)
            {
                return null;
            }

            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            var output = await process.StandardOutput.ReadToEndAsync(cts.Token);
            await process.WaitForExitAsync(cts.Token);
            return process.ExitCode == 0 ? ModelProfile.ParseNvidiaSmi(output) : null;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or OperationCanceledException or InvalidOperationException)
        {
            return null; // not installed / hung
        }
    }
}
