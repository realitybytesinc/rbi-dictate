# Feature plan (Wispr Flow parity, all local)

| # | Feature | What it does | Phase | Status |
|---|---|---|---|---|
| 1 | Push-to-talk | Hold hotkey (default Ctrl+Win), speak, release → text inserted at cursor | MVP | ✅ v0.1 |
| 2 | Hands-free mode | Double-tap hotkey to start, tap again to stop (long dictation) | MVP | ✅ v0.1 |
| 3 | Works in any app | Inserts into the focused text field of any Windows app | MVP | ✅ v0.1 |
| 4 | Auto punctuation & capitalization | Inferred from speech; spoken marks ("comma", "new paragraph") honored | MVP | ✅ v0.1 |
| 5 | Filler removal | Drops "um", "uh", "you know", false starts | MVP | ✅ v0.1 |
| 6 | Backtrack / self-correction | "Tuesday — no, wait, Friday" → "Friday" | MVP | ✅ v0.1 |
| 7 | Overlay pill | Small on-screen indicator with live mic level, processing state | MVP | ✅ v0.1 |
| 8 | Mic selection | Choose headset; remembers device; handles unplug/replug | MVP | ✅ v0.1 |
| 9 | Personal dictionary | Names, acronyms, jargon; auto-learns when you fix a word | v1 | 🟡 manual list + replacements (no auto-learn yet) |
| 10 | Snippets | Spoken cue ("insert my calendar link") → saved text block | v1 | ✅ v0.1 |
| 11 | Styles per app | Formal in Outlook/Word, casual in Teams/Slack, raw in terminals | v1 | ✅ v0.1 |
| 12 | Lists & formatting | "First… second…" → numbered list; bullets | v1 | ✅ v0.1 (via AI prompt) |
| 13 | Command Mode | Select text, hold command hotkey, say "make this friendlier" → rewritten | v1 | ⬜ |
| 14 | History | Searchable log of past dictations (raw + cleaned), copy/re-insert | v1 | 🟡 history.jsonl (no search UI yet) |
| 15 | Whisper mode | Gain/AGC + VAD tuning so quiet speech works | v1 | 🟡 inputGain setting |
| 16 | Context-aware spelling | Uses nearby text / app name to bias names and terms | v2 | ⬜ |
| 17 | Developer mode | Preserves camelCase/snake_case, file names, CLI commands in IDEs | v2 | 🟡 Raw style for terminals |
| 18 | Multilingual | Whisper multilingual models, auto-detect language | v2 | 🟡 set whisper.language ("auto" to detect) |
| 19 | Stats | Words dictated, WPM, top apps (local only) | v2 | ⬜ |
| 20 | Shared dictionary/snippets | Export/import JSON or sync folder for a team | v2 | ⬜ |

| 21 | One-click installer | Per-user setup.exe; first run picks models by GPU, installs Ollama, downloads models; silent mode for RMM | v1 | ✅ v0.3 |
| 22 | Company defaults | Shared dictionary/snippets/styles shipped with the installer | v1 | ✅ v0.3 |

Deliberately out of scope (cloud features of the original): account sync, meeting notetaker, mobile apps.
