using System.Diagnostics;
using System.Windows.Threading;
using RbiDictate.App.Audio;
using RbiDictate.App.Input;
using RbiDictate.App.Output;
using RbiDictate.App.UI;
using RbiDictate.Core;
using RbiDictate.Core.Settings;
using RbiDictate.Core.Speech;
using RbiDictate.Core.Storage;

namespace RbiDictate.App;

/// <summary>
/// The dictation state machine. All methods run on the UI thread (keyboard hook callbacks arrive there).
///
///   Idle ──hotkey down──► PushToTalk ──hotkey up (held)──► Processing ──► Idle
///                              │
///                              └─hotkey up (quick tap)──► HandsFree ──hotkey down──► Processing
///   Escape (or another key pressed with the hotkey) cancels a recording.
/// </summary>
internal sealed class DictationController : IDisposable
{
    private enum State { Idle, PushToTalk, HandsFree, Processing }

    private readonly Func<AppSettings> _settings;
    private readonly KeyboardHook _hook;
    private readonly MicRecorder _mic = new();
    private readonly WhisperTranscriber _transcriber;
    private readonly TextPipeline _pipeline;
    private readonly HistoryLog _history = new(AppPaths.HistoryFile);
    private readonly OverlayWindow _overlay;
    private readonly TrayIcon _tray;
    private readonly Dispatcher _dispatcher;
    private readonly DispatcherTimer _maxTimer = new();

    private State _state = State.Idle;
    private DateTime _pressedAt;
    private string? _targetApp;
    private bool _ignoreNextRelease;
    private bool _warnedCleanupProblem;

    public DictationController(
        Func<AppSettings> settings,
        KeyboardHook hook,
        WhisperTranscriber transcriber,
        TextPipeline pipeline,
        OverlayWindow overlay,
        TrayIcon tray)
    {
        _settings = settings;
        _hook = hook;
        _transcriber = transcriber;
        _pipeline = pipeline;
        _overlay = overlay;
        _tray = tray;
        _dispatcher = Dispatcher.CurrentDispatcher;

        _hook.ChordPressed += OnChordPressed;
        _hook.ChordReleased += OnChordReleased;
        _hook.ChordInterrupted += OnChordInterrupted;
        _hook.EscapePressed += OnEscape;

        _mic.LevelChanged += level => _dispatcher.BeginInvoke(() =>
        {
            if (_state is State.PushToTalk or State.HandsFree)
            {
                _overlay.PushLevel(level);
            }
        });
        _mic.Failed += ex => _dispatcher.BeginInvoke(() =>
        {
            Log.Error("Microphone failed", ex);
            Cancel("Microphone disconnected");
        });

        _maxTimer.Tick += (_, _) =>
        {
            _maxTimer.Stop();
            if (_state is State.PushToTalk or State.HandsFree)
            {
                Log.Info("Max recording length reached; finishing.");
                _ = FinishAsync();
            }
        };
    }

    private void OnChordPressed()
    {
        switch (_state)
        {
            case State.Idle:
                StartRecording();
                break;
            case State.HandsFree:
                _ignoreNextRelease = true;
                _ = FinishAsync();
                break;
            case State.Processing:
                _overlay.SetState(OverlayState.Message, "Still working on the last one…");
                break;
        }
    }

    private void OnChordReleased()
    {
        if (_ignoreNextRelease)
        {
            _ignoreNextRelease = false;
            return;
        }

        if (_state != State.PushToTalk)
        {
            return;
        }

        var held = DateTime.UtcNow - _pressedAt;
        if (held.TotalMilliseconds < _settings().TapToToggleMs)
        {
            _state = State.HandsFree;
            _overlay.SetState(OverlayState.HandsFree, $"Hands-free · {_settings().Hotkey} to finish, Esc to cancel");
            return;
        }

        _ = FinishAsync();
    }

    private void OnChordInterrupted()
    {
        // Ctrl+Win+D etc.: the user was using a Windows shortcut, not dictating.
        if (_state == State.PushToTalk)
        {
            Cancel(null);
        }
    }

    private void OnEscape()
    {
        // (While the hotkey is held, Esc also counts as "another key", so the hook won't send a release.)
        if (_state is State.PushToTalk or State.HandsFree)
        {
            Cancel("Cancelled");
        }
    }

    private void StartRecording()
    {
        if (!_transcriber.IsLoaded)
        {
            _overlay.SetState(OverlayState.Message, "Speech model is still loading…");
            return;
        }

        var settings = _settings();
        _targetApp = ForegroundApp.ProcessName();

        try
        {
            _mic.Start(MicRecorder.FindDevice(settings.Microphone));
        }
        catch (Exception ex)
        {
            Log.Error("Could not start microphone", ex);
            _overlay.SetState(OverlayState.Message, "Couldn't open the microphone");
            return;
        }

        _pressedAt = DateTime.UtcNow;
        _ignoreNextRelease = false;
        _state = State.PushToTalk;
        _overlay.SetState(OverlayState.Listening);
        _tray.SetRecording(true);

        _maxTimer.Interval = TimeSpan.FromSeconds(Math.Max(10, settings.MaxRecordingSeconds));
        _maxTimer.Start();
    }

    private void Cancel(string? message)
    {
        _maxTimer.Stop();
        _mic.Cancel();
        _state = State.Idle;
        _tray.SetRecording(false);
        if (message is null)
        {
            _overlay.SetState(OverlayState.Hidden);
        }
        else
        {
            _overlay.SetState(OverlayState.Message, message);
        }
    }

    private async Task FinishAsync()
    {
        _maxTimer.Stop();
        _state = State.Processing;
        _tray.SetRecording(false);
        _tray.SetBusy(true);

        var settings = _settings();
        var total = Stopwatch.StartNew();

        try
        {
            var pcm = await _mic.StopAsync();
            var audioMs = pcm.Length / 2 * 1000L / WhisperTranscriber.SampleRate;
            if (audioMs < settings.MinRecordingMs)
            {
                _overlay.SetState(OverlayState.Hidden);
                return;
            }

            _overlay.SetState(OverlayState.Working, "Transcribing…");
            var samples = AudioMath.Pcm16ToFloat(pcm, settings.InputGain);
            var quiet = AudioMath.IsMostlySilent(samples);
            var prompt = WhisperTranscriber.BuildPrompt(settings.Dictionary);

            var sttWatch = Stopwatch.StartNew();
            var raw = await Task.Run(() => _transcriber.TranscribeAsync(samples, prompt));
            var sttMs = sttWatch.ElapsedMilliseconds;

            var style = settings.StyleFor(_targetApp);
            if (settings.Cleanup.Enabled && style != DictationStyle.Raw)
            {
                _overlay.SetState(OverlayState.Working, "Cleaning up…");
            }

            var result = await Task.Run(() => _pipeline.ProcessAsync(raw, quiet, _targetApp, settings));

            Log.Info($"app={_targetApp ?? "?"} style={result.Style} source={result.Source} audio={audioMs}ms " +
                     $"stt={sttMs}ms cleanup={result.CleanupMs}ms total={total.ElapsedMilliseconds}ms runtime={_transcriber.RuntimeName}" +
                     (result.Note is null ? "" : $" note=\"{result.Note}\""));

            _tray.SetStatus($"Last: speech {sttMs / 1000.0:0.0}s · cleanup {(result.CleanupMs > 0 ? $"{result.CleanupMs / 1000.0:0.0}s" : "skipped")} · total {total.ElapsedMilliseconds / 1000.0:0.0}s ({_transcriber.RuntimeName})");

            if (result.Source == TextSource.Empty)
            {
                _overlay.SetState(OverlayState.Message, "Didn't catch that");
                return;
            }

            if (result.Source == TextSource.CleanupFallback && !_warnedCleanupProblem)
            {
                _warnedCleanupProblem = true;
                _tray.Notify("AI cleanup skipped", (result.Note ?? "Cleanup failed") + ". Inserted the plain transcript. Tray menu → Test AI cleanup for details.",
                    System.Windows.Forms.ToolTipIcon.Warning);
            }

            var text = result.Text;
            if (settings.AppendTrailingSpace && !text.EndsWith('\n') && !text.EndsWith(' '))
            {
                text += " ";
            }

            _overlay.SetState(OverlayState.Hidden);
            await TextInserter.InsertAsync(text, settings.InsertMode);

            if (settings.HistoryEnabled)
            {
                _history.Append(new HistoryEntry(DateTimeOffset.Now, _targetApp, result.Style.ToString(), result.Source.ToString(),
                    raw, result.Text, audioMs, sttMs, result.CleanupMs));
            }
        }
        catch (Exception ex)
        {
            Log.Error("Dictation failed", ex);
            _overlay.SetState(OverlayState.Message, "Something went wrong — see log");
        }
        finally
        {
            _state = State.Idle;
            _tray.SetBusy(false);
        }
    }

    public void Dispose()
    {
        _maxTimer.Stop();
        _mic.Dispose();
    }
}
