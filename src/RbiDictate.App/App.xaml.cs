using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Forms;
using RbiDictate.App.Input;
using RbiDictate.App.UI;
using RbiDictate.Core;
using RbiDictate.Core.Cleanup;
using RbiDictate.Core.Settings;
using RbiDictate.Core.Speech;
using Application = System.Windows.Application;

namespace RbiDictate.App;

public partial class App : Application
{
    private Mutex? _singleInstance;
    private SettingsStore _store = null!;
    private AppSettings _settings = new();
    private TrayIcon? _tray;
    private OverlayWindow? _overlay;
    private KeyboardHook? _hook;
    private WhisperTranscriber? _transcriber;
    private OllamaCleaner? _ollama;
    private DictationController? _controller;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _singleInstance = new Mutex(initiallyOwned: true, @"Local\rbi-dictate", out var isFirst);
        if (!isFirst)
        {
            System.Windows.MessageBox.Show("rbi-dictate is already running — look for the microphone in the notification area.", "rbi-dictate");
            Shutdown();
            return;
        }

        DispatcherUnhandledException += (_, args) =>
        {
            Log.Error("Unhandled UI exception", args.Exception);
            args.Handled = true;
        };
        AppDomain.CurrentDomain.UnhandledException += (_, args) => Log.Error("Unhandled exception", args.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, args) => { Log.Error("Unobserved task exception", args.Exception); args.SetObserved(); };

        Log.Info("Starting rbi-dictate");

        _tray = new TrayIcon();
        _store = new SettingsStore(AppPaths.SettingsFile, AppPaths.CompanyDefaultsFile);
        LoadSettings(initial: true);

        _overlay = new OverlayWindow();
        _transcriber = new WhisperTranscriber();
        _ollama = new OllamaCleaner();

        var chord = ParseHotkey();
        try
        {
            _hook = new KeyboardHook(chord);
        }
        catch (Exception ex)
        {
            Log.Error("Keyboard hook failed", ex);
            System.Windows.MessageBox.Show("Couldn't register the dictation hotkey: " + ex.Message, "rbi-dictate");
            Shutdown();
            return;
        }

        _controller = new DictationController(() => _settings, _hook, _transcriber, new TextPipeline(_ollama), _overlay, _tray);

        _tray.CurrentMicrophone = () => _settings.Microphone;
        _tray.CleanupEnabled = () => _settings.Cleanup.Enabled;
        _tray.MicrophoneSelected += name =>
        {
            _settings.Microphone = name;
            SaveSettings();
            _overlay.SetState(OverlayState.Message, string.IsNullOrEmpty(name) ? "Using the Windows default mic" : "Mic: " + name);
        };
        _tray.CleanupToggled += enabled =>
        {
            _settings.Cleanup.Enabled = enabled;
            SaveSettings();
        };
        _tray.ReloadRequested += () => _ = ReloadAsync();
        _tray.TestCleanupRequested += () => _ = TestCleanupAsync();
        _tray.ExitRequested += Shutdown;

        _ = InitializeModelsAsync();
    }

    private void LoadSettings(bool initial)
    {
        try
        {
            _settings = _store.Load();
        }
        catch (Exception ex) when (ex is JsonException or IOException or NotSupportedException)
        {
            Log.Error("settings.json could not be read", ex);
            _tray?.Notify("Settings problem",
                $"settings.json has an error ({ex.Message}). {(initial ? "Using defaults" : "Keeping previous settings")} until it's fixed.",
                ToolTipIcon.Error);
            if (initial)
            {
                _settings = new AppSettings();
            }
        }
    }

    private void SaveSettings()
    {
        try
        {
            _store.Save(_settings);
        }
        catch (Exception ex)
        {
            Log.Error("Could not save settings", ex);
        }
    }

    private HotkeyChord ParseHotkey()
    {
        try
        {
            return HotkeyChord.Parse(_settings.Hotkey);
        }
        catch (FormatException ex)
        {
            _tray?.Notify("Hotkey problem", ex.Message + " Using Ctrl+Win.", ToolTipIcon.Warning);
            return HotkeyChord.Parse("Ctrl+Win");
        }
    }

    private string _speechStatus = "";
    private string _aiStatus = "";

    private void SetSpeechStatus(string status) { _speechStatus = status; RefreshStatus(); }
    private void SetAiStatus(string status) { _aiStatus = status; RefreshStatus(); }
    private void RefreshStatus() =>
        _tray!.SetStatus(string.Join(" · ", new[] { _speechStatus, _aiStatus }.Where(s => s.Length > 0)));

    /// <summary>
    /// Startup: on first run pick models for this PC's hardware, then (in parallel) get the speech model
    /// downloaded and loaded, and get Ollama installed, running and stocked with the cleanup model.
    /// </summary>
    private async Task InitializeModelsAsync()
    {
        var firstRun = !_settings.AutoSetupDone;
        if (firstRun)
        {
            var profile = await ChooseModelsForHardwareAsync();
            _tray!.Notify("Setting up rbi-dictate",
                $"Downloading the speech and AI models for this PC ({profile.Description}). This can take several minutes; you'll get a notification when it's ready.");
            _overlay!.SetState(OverlayState.Message, "Setting up dictation — this can take a few minutes");
        }

        var speech = LoadWhisperAsync();
        var cleanup = EnsureCleanupAsync();
        await Task.WhenAll(speech, cleanup);
        var speechOk = await speech;
        var cleanupProblem = await cleanup;

        if (!speechOk)
        {
            return; // LoadWhisperAsync already told the user
        }

        if (firstRun)
        {
            _settings.AutoSetupDone = true;
            SaveSettings();
        }

        SetAiStatus("");
        SetSpeechStatus($"Ready ({_transcriber!.RuntimeName}) — hold {_settings.Hotkey} to dictate");

        if (_transcriber.IsOnCpu && _settings.Whisper.UseGpu)
        {
            _tray!.Notify("Speech is running on the CPU (slow)",
                "The GPU couldn't be used, so transcription will be slow. Update the NVIDIA driver, or install the CUDA 13 toolkit, then restart rbi-dictate.",
                ToolTipIcon.Warning);
        }
        else if (cleanupProblem is not null)
        {
            _tray!.Notify("Ready, without AI cleanup",
                $"Hold {_settings.Hotkey} and talk (plain transcripts for now). AI cleanup: {cleanupProblem}",
                ToolTipIcon.Warning);
        }
        else
        {
            _tray!.Notify("rbi-dictate is ready", $"Hold {_settings.Hotkey} and talk. Tap it for hands-free. Esc cancels.");
        }
    }

    private async Task<Core.Setup.ModelProfile> ChooseModelsForHardwareAsync()
    {
        SetSpeechStatus("Checking this PC's graphics card…");
        var gpu = await Setup.GpuDetector.DetectNvidiaAsync();
        var profile = Core.Setup.ModelProfile.For(gpu);

        _settings.Whisper.Model = profile.WhisperModel;
        _settings.Whisper.UseGpu = profile.UseGpu;
        _settings.Cleanup.Model = profile.CleanupModel;
        SaveSettings();

        Log.Info($"First run: GPU={(gpu is null ? "none" : $"{gpu.Name} ({gpu.VramMb} MB)")} → profile {profile.Name} " +
                 $"(whisper {profile.WhisperModel}, cleanup {profile.CleanupModel})");
        return profile;
    }

    /// <returns>True if the speech model is loaded and ready.</returns>
    private async Task<bool> LoadWhisperAsync()
    {
        var whisper = _settings.Whisper;
        try
        {
            SetSpeechStatus("Loading speech model…");
            var progress = new Progress<double>(p => SetSpeechStatus($"Downloading speech model {p:P0}"));
            var path = await WhisperTranscriber.EnsureModelAsync(AppPaths.ModelsDir, whisper.Model, progress, CancellationToken.None);

            SetSpeechStatus("Loading speech model…");
            await Task.Run(() => _transcriber!.Load(path, whisper));

            // Warm-up: the first inference compiles GPU kernels; do it now rather than on the user's first dictation.
            await Task.Run(() => _transcriber!.TranscribeAsync(new float[WhisperTranscriber.SampleRate], null));

            Log.Info($"Whisper model {whisper.Model} loaded on {_transcriber!.RuntimeName}");
            SetSpeechStatus($"Speech ready ({_transcriber.RuntimeName})");
            return true;
        }
        catch (Exception ex)
        {
            Log.Error("Speech model failed to load", ex);
            SetSpeechStatus("Speech model failed to load — see log");
            _tray!.Notify("Speech model problem", ex.Message, ToolTipIcon.Error);
            return false;
        }
    }

    /// <summary>
    /// Makes sure AI cleanup can run: Ollama installed (if allowed), running, with the model downloaded and loaded.
    /// Ollama often starts a little after rbi-dictate at sign-in, so be patient before starting it ourselves.
    /// </summary>
    /// <returns>Null when cleanup is ready, otherwise a short description of the problem.</returns>
    private async Task<string?> EnsureCleanupAsync()
    {
        var cleanup = _settings.Cleanup;
        if (!cleanup.Enabled)
        {
            return null;
        }

        try
        {
            var status = await _ollama!.CheckAsync(cleanup);
            if (!status.ServerReachable)
            {
                var installDir = Setup.OllamaInstaller.FindInstallDir();
                if (installDir is null && cleanup.AutoInstall)
                {
                    SetAiStatus("Installing AI engine…");
                    Log.Info("Ollama not found; installing it");
                    await Setup.OllamaInstaller.InstallAsync(new Progress<double>(p => SetAiStatus($"Downloading AI engine {p:P0}")));
                    installDir = Setup.OllamaInstaller.FindInstallDir();
                    Log.Info("Ollama installed at " + (installDir ?? "(not found after install)"));
                }
                else if (installDir is null)
                {
                    return DescribeProblem(status, cleanup);
                }

                SetAiStatus("Starting AI engine…");
                status = await WaitForOllamaAsync(cleanup, TimeSpan.FromSeconds(20));
                if (!status.ServerReachable && installDir is not null)
                {
                    Log.Info("Starting Ollama from " + installDir);
                    Setup.OllamaInstaller.Start(installDir);
                    status = await WaitForOllamaAsync(cleanup, TimeSpan.FromSeconds(90));
                }
            }

            if (status.ServerReachable && !status.ModelInstalled && cleanup.AutoInstall)
            {
                Log.Info($"Downloading cleanup model {cleanup.Model}");
                await _ollama.PullAsync(cleanup, cleanup.Model, new Progress<double>(p => SetAiStatus($"Downloading AI model {p:P0}")));
                status = await _ollama.CheckAsync(cleanup);
            }

            var problem = DescribeProblem(status, cleanup);
            if (problem is not null)
            {
                Log.Info("Cleanup setup: " + problem);
                SetAiStatus("AI cleanup unavailable");
                return problem;
            }

            SetAiStatus("Loading AI model…");
            await _ollama.WarmUpAsync(cleanup);
            Log.Info($"Ollama model {cleanup.Model} ready");
            SetAiStatus("");
            return null;
        }
        catch (Exception ex)
        {
            Log.Error("AI cleanup setup failed", ex);
            SetAiStatus("AI cleanup unavailable");
            return ex.Message;
        }
    }

    private async Task<OllamaCleaner.Status> WaitForOllamaAsync(CleanupSettings cleanup, TimeSpan howLong)
    {
        var deadline = DateTime.UtcNow + howLong;
        var status = await _ollama!.CheckAsync(cleanup);
        while (!status.ServerReachable && DateTime.UtcNow < deadline)
        {
            await Task.Delay(TimeSpan.FromSeconds(3));
            status = await _ollama.CheckAsync(cleanup);
        }
        return status;
    }

    private static string? DescribeProblem(OllamaCleaner.Status status, CleanupSettings cleanup)
    {
        if (!status.ServerReachable)
        {
            return $"Can't reach the AI engine (Ollama) at {cleanup.OllamaUrl}: {status.Error}. Restart rbi-dictate to set it up again.";
        }
        if (!status.ModelInstalled)
        {
            var installed = status.InstalledModels.Count == 0 ? "none" : string.Join(", ", status.InstalledModels);
            return $"The model '{cleanup.Model}' isn't downloaded (have: {installed}). Restart rbi-dictate to download it, or run: ollama pull {cleanup.Model}";
        }
        return null;
    }

    /// <summary>Tray menu → Test AI cleanup: runs a sample sentence through the real cleanup path and reports exactly what happened.</summary>
    private async Task TestCleanupAsync()
    {
        var cleanup = _settings.Cleanup;
        if (!cleanup.Enabled)
        {
            _tray!.Notify("AI cleanup is switched off", "Turn on \"AI cleanup\" in this menu first.");
            return;
        }

        _tray!.SetStatus("Testing AI cleanup…");
        try
        {
            var status = await _ollama!.CheckAsync(cleanup);
            var problem = DescribeProblem(status, cleanup);
            if (problem is not null)
            {
                Log.Info("Cleanup test: " + problem);
                _tray.Notify("AI cleanup test failed", problem, ToolTipIcon.Error);
                return;
            }

            const string sample = "um so this is uh a quick test of the the dictation no wait of the AI cleanup";
            var pipeline = new TextPipeline(_ollama);
            var testSettings = _settings;
            var result = await Task.Run(() => pipeline.ProcessAsync(sample, false, null, testSettings));
            Log.Info($"Cleanup test: source={result.Source} cleanup={result.CleanupMs}ms note={result.Note}");

            if (result.Source == TextSource.Cleaned)
            {
                _tray.Notify($"AI cleanup works ({result.CleanupMs / 1000.0:0.0} s)", $"\"{result.Text}\"");
            }
            else
            {
                _tray.Notify("AI cleanup test failed", result.Note ?? result.Source.ToString(), ToolTipIcon.Error);
            }
        }
        finally
        {
            _tray.SetStatus(_transcriber!.IsLoaded ? $"Ready — hold {_settings.Hotkey} to dictate" : "Speech model not loaded");
        }
    }

    private async Task ReloadAsync()
    {
        var oldWhisper = _settings.Whisper;
        LoadSettings(initial: false);
        _hook?.SetChord(ParseHotkey());

        var newWhisper = _settings.Whisper;
        if (newWhisper.Model != oldWhisper.Model || newWhisper.UseGpu != oldWhisper.UseGpu || !_transcriber!.IsLoaded)
        {
            await LoadWhisperAsync();
        }
        else
        {
            _transcriber.Configure(newWhisper);
        }

        var problem = await EnsureCleanupAsync();
        SetAiStatus(problem is null ? "" : "AI cleanup unavailable");
        if (_transcriber!.IsLoaded)
        {
            SetSpeechStatus($"Ready ({_transcriber.RuntimeName}) — hold {_settings.Hotkey} to dictate");
        }
        _overlay?.SetState(OverlayState.Message, problem is null ? "Settings reloaded" : "Settings reloaded — AI cleanup unavailable");
    }

    protected override void OnExit(ExitEventArgs e)
    {
        Log.Info("Exiting");
        _controller?.Dispose();
        _hook?.Dispose();
        _tray?.Dispose();
        _transcriber?.Dispose();
        _ollama?.Dispose();
        _singleInstance?.Dispose();
        base.OnExit(e);
    }
}
