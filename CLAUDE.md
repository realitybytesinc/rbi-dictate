# rbi-dictate — project notes for Claude

## Standing rules
- **New projects:** every brand-new project gets a GitHub repo (under `realitybytesinc`) *before* any coding starts. Create/attach the repo first, push the scaffold, then write code.
- Everything runs **locally**: no audio or text leaves the machine. Never add a cloud API dependency without asking.
- Don't commit model files (`*.gguf`, `*.bin`, `*.onnx`, `models/`).

## What this is
A Windows tray app for system-wide voice dictation (in the spirit of Wispr Flow):
hold a hotkey → speak into a headset → local speech-to-text → local LLM cleanup → text is typed into whatever app has focus.

See `docs/ARCHITECTURE.md` and `docs/FEATURES.md`.

## Layout
- `src/RbiDictate.Core` (net8.0): all testable logic — keep Windows APIs out of it.
- `src/RbiDictate.App` (net8.0-windows, WPF + WinForms tray): keyboard hook, NAudio mic, overlay, clipboard/SendInput insertion.
- `tests/RbiDictate.Core.Tests` (xUnit).

## Build & test
- `dotnet test` runs anywhere. The App project builds on Linux via `EnableWindowsTargeting` but needs Microsoft's official .NET SDK (distro source-built SDKs lack the WindowsDesktop SDK).
- CI: `.github/workflows/build.yml` on windows-latest; artifacts = self-contained win-x64 build. Push a `v*` tag to create a Release with the zip.

## Conventions
- Never log dictated text; history.jsonl is the only place it's stored (and it's optional).
- Cleanup must never add content: changes to the prompt need a matching test in `PipelineTests`/`TextTests`, and `CleanupOutputGuard` falls back to the raw transcript.
