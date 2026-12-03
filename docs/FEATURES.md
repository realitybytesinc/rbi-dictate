# Feature plan (Wispr Flow parity, all local)

| # | Feature | What it does | Phase |
|---|---|---|---|
| 1 | Push-to-talk | Hold hotkey (default Ctrl+Win), speak, release → text inserted at cursor | MVP |
| 2 | Hands-free mode | Double-tap hotkey to start, tap again to stop (long dictation) | MVP |
| 3 | Works in any app | Inserts into the focused text field of any Windows app | MVP |
| 4 | Auto punctuation & capitalization | Inferred from speech; spoken marks ("comma", "new paragraph") honored | MVP |
| 5 | Filler removal | Drops "um", "uh", "you know", false starts | MVP |
| 6 | Backtrack / self-correction | "Tuesday — no, wait, Friday" → "Friday" | MVP |
| 7 | Overlay pill | Small on-screen indicator with live mic level, processing state | MVP |
| 8 | Mic selection | Choose headset; remembers device; handles unplug/replug | MVP |
| 9 | Personal dictionary | Names, acronyms, jargon; auto-learns when you fix a word | v1 |
| 10 | Snippets | Spoken cue ("insert my calendar link") → saved text block | v1 |
| 11 | Styles per app | Formal in Outlook/Word, casual in Teams/Slack, raw in terminals | v1 |
| 12 | Lists & formatting | "First… second…" → numbered list; bullets | v1 |
| 13 | Command Mode | Select text, hold command hotkey, say "make this friendlier" → rewritten | v1 |
| 14 | History | Searchable log of past dictations (raw + cleaned), copy/re-insert | v1 |
| 15 | Whisper mode | Gain/AGC + VAD tuning so quiet speech works | v1 |
| 16 | Context-aware spelling | Uses nearby text / app name to bias names and terms | v2 |
| 17 | Developer mode | Preserves camelCase/snake_case, file names, CLI commands in IDEs | v2 |
| 18 | Multilingual | Whisper multilingual models, auto-detect language | v2 |
| 19 | Stats | Words dictated, WPM, top apps (local only) | v2 |
| 20 | Shared dictionary/snippets | Export/import JSON or sync folder for a team | v2 |

Deliberately out of scope (cloud features of the original): account sync, meeting notetaker, mobile apps.
