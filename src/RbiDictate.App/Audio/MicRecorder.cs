using System.IO;
using NAudio.Wave;
using RbiDictate.Core.Speech;

namespace RbiDictate.App.Audio;

/// <summary>
/// Records the microphone as 16 kHz mono 16-bit PCM (Windows resamples for us), which is what Whisper wants.
/// The mic is only opened while recording, so the Windows "microphone in use" indicator is accurate.
/// </summary>
internal sealed class MicRecorder : IDisposable
{
    private readonly object _gate = new();
    private WaveInEvent? _waveIn;
    private MemoryStream? _buffer;
    private TaskCompletionSource? _stopped;

    /// <summary>Meter level 0..1, raised ~20 times a second while recording (on a background thread).</summary>
    public event Action<float>? LevelChanged;

    /// <summary>Raised if the device fails mid-recording (e.g. headset unplugged).</summary>
    public event Action<Exception>? Failed;

    public bool IsRecording => _waveIn is not null;

    public static IReadOnlyList<string> ListDevices()
    {
        var names = new List<string>();
        for (var i = 0; i < WaveInEvent.DeviceCount; i++)
        {
            names.Add(WaveInEvent.GetCapabilities(i).ProductName);
        }
        return names;
    }

    /// <summary>Finds a device whose name contains <paramref name="nameFragment"/>; -1 (Windows default) if empty or not found.</summary>
    public static int FindDevice(string nameFragment)
    {
        if (string.IsNullOrWhiteSpace(nameFragment))
        {
            return -1;
        }
        var devices = ListDevices();
        for (var i = 0; i < devices.Count; i++)
        {
            // Windows truncates names to 31 characters, so match either way round.
            if (devices[i].Contains(nameFragment, StringComparison.OrdinalIgnoreCase) ||
                nameFragment.Contains(devices[i], StringComparison.OrdinalIgnoreCase))
            {
                return i;
            }
        }
        return -1;
    }

    public void Start(int deviceNumber)
    {
        lock (_gate)
        {
            if (_waveIn is not null)
            {
                return;
            }

            _buffer = new MemoryStream();
            _stopped = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            _waveIn = new WaveInEvent
            {
                DeviceNumber = deviceNumber,
                WaveFormat = new WaveFormat(WhisperTranscriber.SampleRate, 16, 1),
                BufferMilliseconds = 50,
                NumberOfBuffers = 4,
            };
            _waveIn.DataAvailable += OnData;
            _waveIn.RecordingStopped += OnStopped;
            _waveIn.StartRecording();
        }
    }

    /// <summary>Stops recording and returns the captured PCM bytes.</summary>
    public async Task<byte[]> StopAsync()
    {
        WaveInEvent? waveIn;
        Task stopped;
        lock (_gate)
        {
            waveIn = _waveIn;
            if (waveIn is null)
            {
                return [];
            }
            stopped = _stopped!.Task;
            waveIn.StopRecording();
        }

        // Wait for the final buffers to arrive (RecordingStopped), but never hang.
        await Task.WhenAny(stopped, Task.Delay(1000)).ConfigureAwait(false);

        lock (_gate)
        {
            var data = _buffer?.ToArray() ?? [];
            Cleanup();
            return data;
        }
    }

    /// <summary>Stops and throws the audio away (Escape pressed).</summary>
    public void Cancel()
    {
        lock (_gate)
        {
            _waveIn?.StopRecording();
            Cleanup();
        }
    }

    private void OnData(object? sender, WaveInEventArgs e)
    {
        lock (_gate)
        {
            if (sender != _waveIn || _buffer is null)
            {
                return;
            }
            _buffer.Write(e.Buffer, 0, e.BytesRecorded);
        }

        var samples = AudioMath.Pcm16ToFloat(e.Buffer.AsSpan(0, e.BytesRecorded));
        LevelChanged?.Invoke(AudioMath.MeterLevel(AudioMath.Rms(samples)));
    }

    private void OnStopped(object? sender, StoppedEventArgs e)
    {
        _stopped?.TrySetResult();
        if (e.Exception is not null)
        {
            Failed?.Invoke(e.Exception);
        }
    }

    private void Cleanup()
    {
        if (_waveIn is not null)
        {
            _waveIn.DataAvailable -= OnData;
            // Dispose after the stop completes, on a worker thread, so we don't block the caller.
            var w = _waveIn;
            _ = Task.Run(async () =>
            {
                await Task.Delay(200).ConfigureAwait(false);
                w.RecordingStopped -= OnStopped;
                w.Dispose();
            });
        }
        _waveIn = null;
        _buffer?.Dispose();
        _buffer = null;
    }

    public void Dispose() => Cancel();
}
