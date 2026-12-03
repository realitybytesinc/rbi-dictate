# rbi-dictate — project notes for Claude

## Standing rules
- **New projects:** every brand-new project gets a GitHub repo (under `realitybytesinc`) *before* any coding starts. Create/attach the repo first, push the scaffold, then write code.
- Everything runs **locally**: no audio or text leaves the machine. Never add a cloud API dependency without asking.
- Don't commit model files (`*.gguf`, `*.bin`, `*.onnx`, `models/`).

## What this is
A Windows tray app for system-wide voice dictation (in the spirit of Wispr Flow):
hold a hotkey → speak into a headset → local speech-to-text → local LLM cleanup → text is typed into whatever app has focus.

See `docs/ARCHITECTURE.md` and `docs/FEATURES.md`.
