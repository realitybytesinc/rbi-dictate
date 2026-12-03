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
        _store = new SettingsStore(AppPaths.SettingsFile);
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

    private async Task InitializeModelsAsync()
    {
        await LoadWhisperAsync();
        await CheckOllamaAsync();
    }

    private async Task LoadWhisperAsync()
    {
        var whisper = _settings.Whisper;
        try
        {
            _tray!.SetStatus("Loading speech model…");
            var progress = new Progress<double>(p => _tray.SetStatus($"Downloading speech model… {p:P0}"));
            var path = await WhisperTranscriber.EnsureModelAsync(AppPaths.ModelsDir, whisper.Model, progress, CancellationToken.None);

            _tray.SetStatus("Loading speech model…");
            await Task.Run(() => _transcriber!.Load(path, whisper));

            // Warm-up: the first inference compiles GPU kernels; do it now rather than on the user's first dictation.
            await Task.Run(() => _transcriber!.TranscribeAsync(new float[WhisperTranscriber.SampleRate], null));

            Log.Info($"Whisper model {whisper.Model} loaded on {_transcriber!.RuntimeName}");
            _tray.SetStatus($"Ready ({_transcriber.RuntimeName}) — hold {_settings.Hotkey} to dictate");
            if (_transcriber.IsOnCpu && whisper.UseGpu)
            {
                _tray.Notify("Speech is running on the CPU (slow)",
                    "The GPU couldn't be used, so transcription will be slow. Update your NVIDIA driver, or install the CUDA 13 toolkit, then restart rbi-dictate. See the log for details.",
                    ToolTipIcon.Warning);
            }
            else
            {
                _tray.Notify("rbi-dictate is ready", $"Hold {_settings.Hotkey} and talk. Tap it for hands-free. Esc cancels.");
            }
        }
        catch (Exception ex)
        {
            Log.Error("Speech model failed to load", ex);
            _tray!.SetStatus("Speech model failed to load — see log");
            _tray.Notify("Speech model problem", ex.Message, ToolTipIcon.Error);
        }
    }

    /// <summary>
    /// Checks Ollama at startup. Ollama often starts after rbi-dictate when Windows signs in, so keep trying
    /// quietly for two minutes before warning.
    /// </summary>
    private async Task CheckOllamaAsync()
    {
        var cleanup = _settings.Cleanup;
        if (!cleanup.Enabled)
        {
            return;
        }

        OllamaCleaner.Status status = await _ollama!.CheckAsync(cleanup);
        for (var attempt = 0; !status.ServerReachable && attempt < 12; attempt++)
        {
            await Task.Delay(TimeSpan.FromSeconds(10));
            status = await _ollama.CheckAsync(cleanup);
        }

        var problem = DescribeProblem(status, cleanup);
        if (problem is not null)
        {
            Log.Info("Ollama check: " + problem);
            _tray!.Notify("AI cleanup isn't available", problem + " Until then you'll get plain transcripts. Right-click the tray icon → Test AI cleanup to re-check.", ToolTipIcon.Warning);
            return;
        }

        try
        {
            await _ollama.WarmUpAsync(cleanup);
            Log.Info($"Ollama model {cleanup.Model} warmed up");
        }
        catch (Exception ex)
        {
            Log.Error("Ollama warm-up failed", ex);
        }
    }

    private static string? DescribeProblem(OllamaCleaner.Status status, CleanupSettings cleanup)
    {
        if (!status.ServerReachable)
        {
            return $"Can't reach Ollama at {cleanup.OllamaUrl} ({status.Error}). Is Ollama installed and running (llama icon in the tray)?";
        }
        if (!status.ModelInstalled)
        {
            var installed = status.InstalledModels.Count == 0 ? "none" : string.Join(", ", status.InstalledModels);
            return $"The model '{cleanup.Model}' isn't installed (installed: {installed}). Run: ollama pull {cleanup.Model}";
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
            _tray!.SetStatus($"Ready — hold {_settings.Hotkey} to dictate");
        }

        await CheckOllamaAsync();
        _overlay?.SetState(OverlayState.Message, "Settings reloaded");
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
