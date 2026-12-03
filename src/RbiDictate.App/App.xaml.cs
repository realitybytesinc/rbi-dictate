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
            _tray.SetStatus($"Ready — hold {_settings.Hotkey} to dictate");
            _tray.Notify("rbi-dictate is ready", $"Hold {_settings.Hotkey} and talk. Tap it for hands-free. Esc cancels.");
        }
        catch (Exception ex)
        {
            Log.Error("Speech model failed to load", ex);
            _tray!.SetStatus("Speech model failed to load — see log");
            _tray.Notify("Speech model problem", ex.Message, ToolTipIcon.Error);
        }
    }

    private async Task CheckOllamaAsync()
    {
        var cleanup = _settings.Cleanup;
        if (!cleanup.Enabled)
        {
            return;
        }

        var status = await _ollama!.CheckAsync(cleanup);
        if (!status.ServerReachable)
        {
            Log.Info("Ollama not reachable: " + status.Error);
            _tray!.Notify("AI cleanup is off for now",
                "Ollama isn't running, so you'll get plain transcripts. Install it from ollama.com, then run: ollama pull " + cleanup.Model,
                ToolTipIcon.Warning);
            return;
        }

        if (!status.ModelInstalled)
        {
            _tray!.Notify("AI cleanup model missing", $"Open a terminal and run: ollama pull {cleanup.Model}", ToolTipIcon.Warning);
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
