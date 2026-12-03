# rbi-dictate

Private, offline voice dictation for Windows. Hold a hotkey, talk into your headset, and clean, punctuated text appears in whatever app you're using — Outlook, Teams, Word, a browser, VS Code. Speech recognition and AI cleanup both run on your own PC.

**Status:** planning. See [docs/FEATURES.md](docs/FEATURES.md) for the feature list and [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md) for the technical plan.

## Planned stack
| Part | Choice |
|---|---|
| App | C# / .NET 8, WPF tray app + floating overlay |
| Audio | NAudio (WASAPI), Silero VAD |
| Speech-to-text | whisper.cpp via Whisper.net (GPU: CUDA/Vulkan; CPU fallback) |
| Cleanup LLM | llama.cpp-compatible model via Ollama (later: embedded LLamaSharp) |
| Text insertion | Clipboard + Ctrl+V with clipboard restore; SendInput fallback |
| App context | Windows UI Automation |
