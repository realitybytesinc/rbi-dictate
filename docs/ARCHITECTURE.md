# Architecture

```
 Hotkey hook ──► Audio capture (WASAPI 16 kHz mono) ──► VAD trim
                                                          │
                                                          ▼
                                 Whisper (whisper.cpp) + dictionary prompt
                                                          │ raw text
                                                          ▼
                  Snippet match? ──yes──► insert snippet text
                         │no
                         ▼
          Cleanup LLM (style chosen from focused app) ──► Text inserter
                                                          │
                                                          ▼
                                                   History (SQLite)
```

## Pipeline
1. **Hotkey** — low-level keyboard hook (`SetWindowsHookEx(WH_KEYBOARD_LL)`) so hold/release and modifier-only combos work. RegisterHotKey can't do push-to-talk.
2. **Audio** — NAudio `WaveInEvent` at 16 kHz mono 16-bit (Windows resamples). The mic opens only while recording. Planned: optional always-open mode with ~300 ms pre-roll so the first syllable is never clipped.
3. **Silence handling** — v0.1 uses an energy check plus a filter for Whisper's known silence hallucinations ("Thanks for watching!", "you"). Planned: Silero VAD (Whisper.net has built-in support) to trim silence before transcription.
4. **Speech-to-text** — Whisper.net (whisper.cpp). Default `large-v3-turbo` (quantized q5) on GPU; `small.en`/`base.en` on CPU-only machines. Dictionary terms go into Whisper's initial prompt to bias spelling.
5. **Cleanup LLM** — small instruct model (3–8B, Q4 GGUF, e.g. Qwen3 8B, Llama 3.2 3B, Phi-4-mini) via Ollama's local HTTP API (`think: false`, few-shot examples, output guard that falls back to the raw transcript) at first; swap to embedded LLamaSharp later to remove the dependency. Strict system prompt: *fix punctuation, remove fillers, apply self-corrections, format lists — never add content, never answer questions in the text*. Low temperature. Skip the LLM for very short utterances.
6. **Insertion** — save clipboard → set text → `SendInput` Ctrl+V → restore clipboard. Fallback to `SendInput` KEYEVENTF_UNICODE typing for apps that block paste. Handle elevated (admin) windows: the app can't inject into them unless it also runs elevated.
7. **Context** — UI Automation gives the focused process name (for Styles) and, where available, selected/nearby text (for Command Mode and context-aware spelling).

## Latency targets
- Release-to-text under ~1 s for a 10-second utterance on a mid-range GPU.
- Keep both models loaded and warm; run a dummy inference at startup.
- Stream: transcribe chunks while the key is still held so only the tail is left at release.

## Storage (`%APPDATA%\rbi-dictate`)
- `settings.json`, `dictionary.json`, `snippets.json`, `styles.json`
- `history.db` (SQLite), optional, with retention setting
- Models in `%LOCALAPPDATA%\rbi-dictate\models`, downloaded on first run

## Default model profile (primary laptop: NVIDIA GPU, 16 GB VRAM)
| Role | Model | Approx. VRAM |
|---|---|---|
| Speech-to-text | Whisper `large-v3-turbo` (q8_0). CUDA if the CUDA 13 toolkit is installed, otherwise Vulkan (driver only) | ~1.5–2 GB |
| Cleanup LLM | Qwen3 8B Instruct, Q4_K_M (Ollama, CUDA) | ~6 GB |
| Headroom | Other apps, KV cache, Windows | ~8 GB |

- Optional "Quality" profile: 14B-class cleanup model at Q4 (~9–10 GB) for Command Mode rewrites.
- Optional "Light" profile for other PCs: Whisper `small.en` + 3–4B cleanup model (runs on CPU or a 4–6 GB GPU).
- Both models load at app start and stay resident; run one warm-up inference so the first dictation isn't slow.
