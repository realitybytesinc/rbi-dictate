# rbi-dictate

Private, offline voice dictation for Windows. Hold a hotkey, talk into your headset, and clean, punctuated text appears in whatever app you're using: Outlook, Teams, Word, a browser, VS Code. Speech recognition and AI cleanup both run on your own PC; nothing is sent to the internet.

I built this app and released it publicly.

Installer does these steps:
- installs this little app
- installs Ollama - local AI agent
- give it like 10mins to download the AI model in the background (hold your mouse over the system tray icon to see download status)
- once it's "ready" you'll get a little pop up saying it's ready to go

In your system tray you will see a little microphone icon, and to use it you simply hold down CTRL + WINDOWSKEY any time you want to speak.  It will allow you to talk directly in to any app such as Outlook emails, Teams messages, or if you are coding you can talk directly to Claude Code, etc.

What's awesome is, it uses a local AI model to clean up your speech, remove all the ums and ahs, and stutter words, and pastes the clean text right int to whatever app you are using at the time.  No data "leaves" your PC, so there's no security risks, which literally every other dictation app does!  🙂

## Using it

| Do this | What happens |
|---|---|
| **Hold `Ctrl` + `Win`**, talk, let go | Your words are transcribed, cleaned up and pasted where your cursor is |
| **Tap `Ctrl` + `Win`** quickly | Hands-free mode: talk as long as you like, press `Ctrl` + `Win` again to finish |
| **`Esc`** while recording | Cancel, nothing is inserted |
| Say **"insert my email signature"** | Pastes a saved snippet exactly as written |

A small pill at the bottom of the screen shows when it's listening (red, with a level meter) and working (amber). Right-click the microphone icon in the notification area to pick your microphone, turn AI cleanup on/off, edit settings, or see your history.

The AI cleanup removes "um"s and "uh"s, keeps only your correction when you change your mind mid-sentence ("Tuesday, no wait, Friday" → "Friday"), fixes punctuation, turns spoken lists into real lists, and adjusts tone per app: formal in Outlook and Word, casual in Teams and Slack, untouched in terminals.

## Installing

### For staff
Run **`rbi-dictate-setup.exe`** and click through (no admin rights needed). That's it. The app starts, and on its first run it:

1. Checks the PC's graphics card and picks models to match:
   - NVIDIA with 10 GB+ video memory: large speech model + `qwen3:8b` cleanup (best quality)
   - NVIDIA with 6–10 GB: large speech model (lighter) + `qwen3:4b`
   - No NVIDIA GPU: small speech model + `qwen3:1.7b`, both on the CPU
2. Installs the local AI engine ([Ollama](https://ollama.com)) if it isn't already there. It downloads the official installer and only runs it if Windows confirms it's signed by Ollama.
3. Downloads the speech and AI models (roughly 1–7 GB depending on the PC, one time), showing progress on the tray icon's tooltip.
4. Shows a "ready" notification. Then hold `Ctrl` + `Win` and talk.

### For IT (deploying to many PCs)
- Get `rbi-dictate-setup.exe` from this repo's [Releases](../../releases) (push a tag like `v0.3.0` to make one) or the newest successful [build](../../actions/workflows/build.yml) run's artifacts. The repo is private, so host the installer somewhere staff can reach (file share, SharePoint, or your RMM's file store).
- Silent install, run **as the signed-in user** (it installs per user, so running it as SYSTEM would install for the wrong account):
  ```
  rbi-dictate-setup.exe /VERYSILENT /SUPPRESSMSGBOXES
  ```
  Add `/MERGETASKS="!startup"` to skip starting with Windows. Silent uninstall: `"%LOCALAPPDATA%\Programs\rbi-dictate\unins000.exe" /VERYSILENT`.
- **Company defaults:** `installer/company-defaults.json` holds the starting dictionary, misheard-word fixes, snippets and per-app styles for every new user. Edit it and the next build ships it. It's only applied when someone's settings are first created; after that, their own `settings.json` wins.
- Re-running a newer installer upgrades in place and keeps everyone's settings and downloaded models.
- PCs need internet access on first run (ollama.com, huggingface.co, and Ollama's model registry) to download the engine and models. After that everything runs offline.
- The app and installer are code-signed with the Reality Bytes Incorporated certificate (Azure Artifact Signing; see [docs/SIGNING.md](docs/SIGNING.md)).

Optional, for the fastest speech on NVIDIA PCs: install the [CUDA 13 toolkit](https://developer.nvidia.com/cuda-downloads). Without it the app still uses the GPU through Vulkan.

## Settings

Right-click the tray icon → **Edit settings…** opens `%APPDATA%\rbi-dictate\settings.json`. Save it, then choose **Reload settings**. Highlights:

| Setting | Default | Notes |
|---|---|---|
| `hotkey` | `Ctrl+Win` | e.g. `Ctrl+Alt+Space`, `F9`, `RAlt` |
| `microphone` | *(Windows default)* | Part of the device name, e.g. `Jabra`. Easier from the tray menu |
| `inputGain` | `1.0` | Raise to `2.0`–`3.0` if you speak quietly |
| `whisper.model` | picked for the PC | `ggml-small.en.bin` for PCs without a good GPU |
| `cleanup.model` | picked for the PC | Any Ollama model; `qwen3:14b` for better rewrites, `llama3.2:3b` for low-end PCs |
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
