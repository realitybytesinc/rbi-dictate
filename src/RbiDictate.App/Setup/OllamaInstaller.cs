using System.Diagnostics;
using System.IO;
using System.Net.Http;
using Microsoft.Win32;

namespace RbiDictate.App.Setup;

/// <summary>
/// Finds, starts, and (if missing) installs Ollama for the current user. Ollama's installer is per-user and
/// needs no admin rights. The download is only run if Windows confirms it's validly signed by Ollama.
/// </summary>
internal static class OllamaInstaller
{
    private const string DownloadUrl = "https://ollama.com/download/OllamaSetup.exe";
    private const string Publisher = "Ollama";

    /// <summary>Folder containing ollama.exe, or null if Ollama isn't installed.</summary>
    public static string? FindInstallDir()
    {
        var candidates = new List<string?>();

        // The installer's uninstall entry knows where it put things.
        foreach (var root in new[] { Registry.CurrentUser, Registry.LocalMachine })
        {
            using var uninstall = root.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall");
            if (uninstall is null)
            {
                continue;
            }
            foreach (var name in uninstall.GetSubKeyNames())
            {
                using var key = uninstall.OpenSubKey(name);
                if (key?.GetValue("DisplayName") is string display && display.StartsWith("Ollama", StringComparison.OrdinalIgnoreCase))
                {
                    candidates.Add(key.GetValue("InstallLocation") as string);
                }
            }
        }

        candidates.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Ollama"));
        candidates.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Ollama"));

        return candidates
            .Where(dir => !string.IsNullOrWhiteSpace(dir))
            .Select(dir => dir!.Trim().Trim('"'))
            .FirstOrDefault(dir => File.Exists(Path.Combine(dir, "ollama.exe")));
    }

    /// <summary>Starts Ollama in the background (its tray app if present, otherwise the bare server).</summary>
    public static void Start(string installDir)
    {
        var trayApp = Path.Combine(installDir, "ollama app.exe");
        var startInfo = File.Exists(trayApp)
            ? new ProcessStartInfo(trayApp) { UseShellExecute = true, WorkingDirectory = installDir }
            : new ProcessStartInfo(Path.Combine(installDir, "ollama.exe"), "serve")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                WorkingDirectory = installDir,
            };
        Process.Start(startInfo)?.Dispose();
    }

    /// <summary>Downloads the official installer, checks its signature, and runs it silently.</summary>
    public static async Task InstallAsync(IProgress<double>? progress, CancellationToken ct = default)
    {
        var dir = Path.Combine(Path.GetTempPath(), "rbi-dictate-setup");
        Directory.CreateDirectory(dir);
        var installer = Path.Combine(dir, "OllamaSetup.exe");

        using (var http = new HttpClient { Timeout = TimeSpan.FromMinutes(30) })
        using (var response = await http.GetAsync(DownloadUrl, HttpCompletionOption.ResponseHeadersRead, ct))
        {
            response.EnsureSuccessStatusCode();
            var length = response.Content.Headers.ContentLength;
            await using var source = await response.Content.ReadAsStreamAsync(ct);
            await using var target = File.Create(installer);
            var buffer = new byte[1 << 20];
            long done = 0;
            int read;
            while ((read = await source.ReadAsync(buffer, ct)) > 0)
            {
                await target.WriteAsync(buffer.AsMemory(0, read), ct);
                done += read;
                if (length is > 0)
                {
                    progress?.Report((double)done / length.Value);
                }
            }
        }

        try
        {
            if (!AuthenticodeCheck.IsSignedBy(installer, Publisher))
            {
                throw new InvalidOperationException("The downloaded Ollama installer isn't validly signed by Ollama, so it wasn't run.");
            }

            using var process = Process.Start(new ProcessStartInfo(installer, "/SP- /VERYSILENT /SUPPRESSMSGBOXES /NORESTART")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
            }) ?? throw new InvalidOperationException("Couldn't start the Ollama installer.");

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromMinutes(15));
            await process.WaitForExitAsync(timeout.Token);
            if (process.ExitCode != 0)
            {
                throw new InvalidOperationException($"The Ollama installer failed (exit code {process.ExitCode}).");
            }
        }
        finally
        {
            try { File.Delete(installer); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }
}
