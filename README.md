# rbi-dictate

Private, offline voice dictation for Windows. Hold a hotkey, talk into your headset, and clean, punctuated text appears in whatever app you're using: Outlook, Teams, Word, a browser, VS Code. Speech recognition and AI cleanup both run on your own PC; nothing is sent to the internet.

## Using it

| Do this | What happens |
|---|---|
| **Hold `Ctrl` + `Win`**, talk, let go | Your words are transcribed, cleaned up and pasted where your cursor is |
| **Tap `Ctrl` + `Win`** quickly | Hands-free mode: talk as long as you like, press `Ctrl` + `Win` again to finish |
| **`Esc`** while recording | Cancel, nothing is inserted |
| Say **"insert my email signature"** | Pastes a saved snippet exactly as written |

A small pill at the bottom of the screen shows when it's listening (red, with a level meter) and working (amber). Right-click the microphone icon in the notification area to pick your microphone, turn AI cleanup on/off, edit settings, or see your history.

The AI cleanup removes "um"s and "uh"s, keeps only your correction when you change your mind mid-sentence ("Tuesday, no wait, Friday" → "Friday"), fixes punctuation, turns spoken lists into real lists, and adjusts tone per app: formal in Outlook and Word, casual in Teams and Slack, untouched in terminals.

## Setup (one time)

1. **Download the app.** Get the latest `rbi-dictate-win-x64` build from this repo's [Actions](../../actions/workflows/build.yml) tab (pick the newest green run → *Artifacts*), or from [Releases](../../releases) once a version is tagged. Unzip it anywhere, e.g. `C:\Tools\rbi-dictate`.
2. **Install Ollama** (runs the cleanup AI locally) from <https://ollama.com/download>, then in a terminal:
   ```
   ollama pull qwen3:8b
   ```
3. **Run `rbi-dictate.exe`.** On first launch it downloads the speech model (about 870 MB, one time) to `%LOCALAPPDATA%\rbi-dictate\models`. The tray tooltip shows progress, and you'll get a "ready" notification.
4. **Optional, for maximum speed:** install the [NVIDIA CUDA Toolkit 13](https://developer.nvidia.com/cuda-downloads). Without it the app uses your NVIDIA GPU through Vulkan instead, which is still fast. The log shows which one loaded (`runtime=Cuda` or `runtime=Vulkan`).
5. **Optional, start with Windows:** press `Win` + `R`, type `shell:startup`, and put a shortcut to `rbi-dictate.exe` in that folder.

Windows SmartScreen may warn about an unrecognised app the first time because the build isn't code-signed; choose *More info → Run anyway*.

## Settings

Right-click the tray icon → **Edit settings…** opens `%APPDATA%\rbi-dictate\settings.json`. Save it, then choose **Reload settings**. Highlights:

| Setting | Default | Notes |
|---|---|---|
| `hotkey` | `Ctrl+Win` | e.g. `Ctrl+Alt+Space`, `F9`, `RAlt` |
| `microphone` | *(Windows default)* | Part of the device name, e.g. `Jabra`. Easier from the tray menu |
| `inputGain` | `1.0` | Raise to `2.0`–`3.0` if you speak quietly |
| `whisper.model` | `ggml-large-v3-turbo-q8_0.bin` | `ggml-small.en.bin` for PCs without a good GPU |
| `cleanup.model` | `qwen3:8b` | Any Ollama model; `qwen3:14b` for better rewrites, `llama3.2:3b` for low-end PCs |
| `dictionary` | | Names and jargon to always spell right |
| `replacements` | | `"misheard": "Correct"` pairs |
| `snippets` | | `"trigger phrase": "text to insert"` |
| `appStyles` | Outlook/Word formal, Teams/Slack casual, terminals raw | Process name → `Formal`, `Casual`, `Neutral` or `Raw` |
| `insertMode` | `Paste` | `Type` for apps that block pasting |
| `historyEnabled` | `true` | Local log of dictations in `%APPDATA%\rbi-dictate\history.jsonl` |

## Privacy

- Audio is held in memory only while you're dictating and is never written to disk.
- Speech-to-text (whisper.cpp) and cleanup (Ollama) both run locally. The only network access is the one-time speech-model download from Hugging Face.
- Dictated text is pasted with flags that keep it out of Windows clipboard history and cloud clipboard, and your previous clipboard contents are restored.
- The log file records timings and errors, never what you said. History is optional and stays on your PC.

## Known limitations

- It can't type into apps running as Administrator unless rbi-dictate is also run as Administrator (a Windows security rule).
- Some apps ignore pasted text; set `insertMode` to `Type` for those.

## Developing

Requires the .NET 8 SDK on Windows.

```
dotnet test
dotnet run --project src/RbiDictate.App
```

| Project | What it is |
|---|---|
| `src/RbiDictate.Core` | Cross-platform logic: Whisper transcription, cleanup prompt and Ollama client, snippets, dictionary, settings, hotkey parsing |
| `src/RbiDictate.App` | Windows app: keyboard hook, microphone, overlay, tray icon, text insertion |
| `tests/RbiDictate.Core.Tests` | Unit tests for the core logic |

See [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md) for the design and [docs/FEATURES.md](docs/FEATURES.md) for the roadmap.
