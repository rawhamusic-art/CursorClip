# CursorClip Architecture & Module Contracts

## 1. Tech Stack Decision

- **Runtime & UI**: **.NET 8 (`net8.0-windows10.0.19041.0`) + WPF + Prewarmed WebView2 (Windows 11 Acrylic)** hosting a **React 19 + Tailwind CSS v4 + WebGL2 Liquid Glass** UI (`src/CursorClip.Ui`), with `UseWindowsForms=true` for system tray `NotifyIcon` / virtual screen bounds, Win32 P/Invoke, UI Automation (`AutomationElement`), and WinRT projection.
- **Database**: **SQLite + SQLCipher (`Microsoft.Data.Sqlite.Core` + `SQLitePCLRaw.bundle_e_sqlcipher`)** with **FTS5 `trigram`** full-text index (native Japanese/English substring search at 100k+ rows) and **Windows DPAPI** (`ProtectedData`) for encryption key protection.
- **Image Processing**: **SkiaSharp** for fast offscreen image decoding, annotation rendering (freehand pen, arrow, text, highlight, mosaic, blur, crop), resizing, and PNG / JPEG / WebP encoding with quality control, paired with 0ms local HTML5 Canvas preview in the UI.
- **Local OCR (Switchable)**:
  - **Windows.Media.Ocr** (WinRT built-in offline OCR with 2x–3x upscaling, padding, dark-mode auto-inversion, and Japanese spacing normalization).
  - **RapidOcrNet + Microsoft.ML.OnnxRuntime (PP-OCRv6 Small)** — optional high-accuracy multilingual/Japanese offline ONNX engine with SHA-256 verified on-demand model download.
- **Tests**: **xUnit** (`CursorClip.Core.Tests`, `CursorClip.Storage.Tests`, `CursorClip.Platform.Tests`) + Playwright WebGL2 smoke tests (`src/CursorClip.Ui/tests/smoke.cjs`).

### Why .NET 8 WPF?
- Sub-50ms cursor-anchored popup show latency with low resident memory (~40 MB).
- Direct first-class access to Win32 (`AddClipboardFormatListener`, `WH_KEYBOARD_LL`, `SendInput`, `MonitorFromPoint`, `GetDpiForMonitor`, `BitBlt`), WinRT (`Windows.Media.Ocr`), and Windows DPAPI without native C++ bridge glue.
- Native `VirtualizingStackPanel` handles 100,000+ history entries smoothly.
- Fast incremental `dotnet build` / `dotnet test` across isolated git worktrees.

---

## 2. Solution Layout

```
CursorClip.sln
├── scripts/
│   └── dotnet.ps1                    # Invokes %USERPROFILE%\.dotnet\dotnet.exe
├── src/
│   ├── CursorClip.Core/              # net8.0: Domain models, contracts, pure services
│   ├── CursorClip.Storage/           # net8.0-windows: SQLCipher + FTS5, DPAPI key store, blobs, repos
│   ├── CursorClip.Platform/          # net8.0-windows10.0.19041.0: Win32 clipboard/hooks/paste/placement, OCR, capture, SkiaSharp image ops, URL metadata, recent files, autostart
│   └── CursorClip.App/               # net8.0-windows10.0.19041.0 WPF app: main popup, editors, overlays, snippets, settings, tray
└── tests/
    ├── CursorClip.Core.Tests/
    ├── CursorClip.Storage.Tests/
    └── CursorClip.Platform.Tests/
```

---

## 3. Data & Security Design

### Local Storage Layout (`%LOCALAPPDATA%\CursorClip\`)
- `key.dpapi` — 32-byte random DB key encrypted with `ProtectedData.Protect(..., DataProtectionScope.CurrentUser)`. Bound to the current Windows user profile and machine (cannot be decrypted on another PC or account); if missing while `history.db` exists, startup halts without overwriting existing data.
- `history.db` — SQLCipher-encrypted SQLite database (WAL mode, schema versioned via `PRAGMA user_version = 1`; newer unknown schema versions are rejected without modification).
- `blobs/` — Stored clipboard & snippet image files (`<guid>.png` / `.webp` / `.jpg`, plus thumbnails `<guid>_thumb.png`).
- `favicons/` — Cached website favicons for URL cards.
- `ocr-models/v6/` — Optional SHA-256 verified PP-OCRv6 Small ONNX models for offline high-accuracy OCR.
- `settings.json` — User settings (`AppSettings`), written with fsync-backed atomic replacement; corrupt files are preserved as `settings.json.corrupt.<timestamp>.bak` before falling back to defaults.
- `backups/pre-update-<timestamp>/` — Automatic point-in-time backups of `history.db`, `key.dpapi`, and `settings.json` created by `scripts/install.ps1` before updating (with automatic rollback on failure).

### Database Schema (`history.db`)
1. `clipboard_items`:
   - `id TEXT PRIMARY KEY` (GUID N format)
   - `content_type INTEGER NOT NULL` (`0=Text, 1=Image, 2=Url, 3=Color, 4=Files`)
   - `text_content TEXT NOT NULL DEFAULT ''`
   - `preview_text TEXT NOT NULL DEFAULT ''`
   - `ocr_text TEXT NOT NULL DEFAULT ''`
   - `char_count INTEGER NOT NULL DEFAULT 0`
   - `content_hash TEXT NOT NULL`
   - `image_path TEXT`
   - `thumbnail_path TEXT`
   - `image_width INTEGER`
   - `image_height INTEGER`
   - `image_format TEXT`
   - `color_hex TEXT`
   - `url TEXT`
   - `url_title TEXT`
   - `url_description TEXT`
   - `url_favicon_path TEXT`
   - `file_paths_json TEXT`
   - `source_app TEXT`
   - `source_window_title TEXT`
   - `is_pinned INTEGER NOT NULL DEFAULT 0`
   - `created_at_utc INTEGER NOT NULL` (Unix ms)
   - `last_used_at_utc INTEGER NOT NULL` (Unix ms)
   - `use_count INTEGER NOT NULL DEFAULT 1`
2. `clipboard_items_fts` (`VIRTUAL TABLE USING fts5(id UNINDEXED, text_content, ocr_text, url_title, url_description, source_app, tokenize='trigram')`):
   - Kept synchronized on insert/update/delete; enables fast Japanese & ASCII substring search.
   - For queries shorter than 3 characters, repository automatically falls back to `LIKE` / `INSTR` scan with index filters.
3. `snippet_folders`:
   - `id TEXT PRIMARY KEY`, `parent_id TEXT`, `name TEXT NOT NULL`, `sort_order INTEGER NOT NULL DEFAULT 0`, `created_at_utc INTEGER NOT NULL`
4. `snippets`:
   - `id TEXT PRIMARY KEY`, `folder_id TEXT`, `title TEXT NOT NULL`, `content_type INTEGER NOT NULL`, `text_content TEXT NOT NULL DEFAULT ''`, `image_path TEXT`, `shortcut_alias TEXT`, `sort_order INTEGER NOT NULL DEFAULT 0`, `created_at_utc INTEGER NOT NULL`, `updated_at_utc INTEGER NOT NULL`

### Temporary History Mode (Screen Sharing)
- When enabled, normal persistent DB items & pins are hidden from UI queries, and background URL metadata/favicon fetching is disabled.
- Captured text items are routed into an in-memory ephemeral list (`IsEphemeral = true`), never written to `history.db`; captured images in temporary mode are written to `%TEMP%\CursorClip_Ephemeral\ephem_<PID>_<32-hex>.<ext>` (with immediate cleanup of duplicate or failed writes) and deleted when Temporary Mode is disabled or the app exits cleanly. On startup, `CleanupOrphanedEphemeralImages` strictly matches `ephem_<PID>_<32-hex>.<image-ext>` and removes only files whose owning CursorClip process is confirmed exited (preserving active instances, unreadable processes, and unrelated files).
- Disabling Temporary Mode clears the ephemeral list and immediately restores the encrypted DB history & pins.

### Privacy & Sensitive Clipboard Exclusion
- Before reading clipboard payload content:
  1. Check `GetForegroundWindow()` -> process name against `AppSettings.ExcludedProcessNames` (defaults: `1password`, `bitwarden`, `keepass`, `keepassxc`, `protonpass`, `dashlane`, `lastpass`, `enpass`, `roboform`, `nordpass`, `keeperpasswordmanager`).
  2. Check sensitive clipboard formats without reading text/image payload data:
     - `ExcludeClipboardContentFromMonitorProcessing` (format presence check)
     - `CanIncludeInClipboardHistory` (reads only the DWORD metadata flag; if `0`, skips capture)
     - `Clipboard Viewer Ignore` (format presence check)
  3. Skip self-originated writes while `SelfWriteGuard` is active.

---

## 4. Key Interactions & Shortcuts

- **Global Hotkey (default `Alt+V`)**: Show panel anchored at cursor/caret so row 1 aligns directly under cursor.
- **One-Hand Hold-to-Paste**: Hold `Alt` (or configured modifier), tap `V` repeatedly to move selection down (`Shift+V` up), release `Alt` -> hide panel, restore foreground focus, send `Ctrl+V`.
- **Double `Ctrl+C`**: Pressing `Ctrl+C` twice within `DoubleCopyWindowMs` (default 450ms) captures the current clipboard content and immediately opens the Text or Image In-Place Editor.
- **Inside Panel**:
  - Type directly to filter (FTS5 text + OCR).
  - `Alt+T` (or `Ctrl+T`) chord -> `I` (Image), `U` (URL), `C` (Color), `F` (Files), `T` (Text), `A` (All).
  - `Space` -> Toggle expanded preview pane (when search box is empty or via `Ctrl+Space`).
  - `P` (or `Alt+P`) -> Toggle pin on selected item.
  - `E` (or `Alt+E`) -> Open in-place editor (Text / Image / Color depending on selected item).
  - `R` (or `Alt+R`) -> Open URL in default browser (for URL items).
  - `S` (or `Alt+S`) -> Launch Screen Capture OCR overlay.
  - `C` (or `Alt+C`) -> Launch Screen Eyedropper overlay.
  - `Shift+Click` / `Ctrl+Click` / `Shift+Up/Down` -> Multi-select, `Enter` pastes selected items sequentially or joined.
  - `Esc` -> Hide panel without pasting.

---

## 5. Build & Test Commands

```powershell
# Build entire solution
.\scripts\dotnet.ps1 build CursorClip.sln

# Run all automated tests
.\scripts\dotnet.ps1 test CursorClip.sln

# Run the WPF app
.\scripts\dotnet.ps1 run --project src\CursorClip.App\CursorClip.App.csproj
```
