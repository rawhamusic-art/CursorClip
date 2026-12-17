# CursorClip Liquid Glass UI <-> .NET 8 WebView2 Bridge Contract

## Transport
- Frontend sends JSON string via `window.chrome.webview.postMessage(JSON.stringify({ id, method, params }))`.
- Host replies via `CoreWebView2.PostWebMessageAsJson(json)` with either:
  - RPC response: `{ "id": "...", "ok": true, "result": ... }` or `{ "id": "...", "ok": false, "error": "..." }`
  - Host push event: `{ "event": "...", "payload": ... }`
- Virtual host mappings in WebView2:
  - `https://app.cursorclip.local/` -> `ui-dist/` (Vite build output)
  - `https://blobs.cursorclip.local/` -> `%LOCALAPPDATA%\CursorClip\blobs\` (or active `AppDataPaths.BlobsDir`)
  - `https://favicons.cursorclip.local/` -> `%LOCALAPPDATA%\CursorClip\favicons\` (or active `AppDataPaths.FaviconsDir`)
  - `ClipboardItemDto.imageUrl` / `thumbnailUrl` / `urlFaviconUrl` are resolved by the C# host to `https://blobs.cursorclip.local/<filename>` or `https://favicons.cursorclip.local/<filename>` (or `data:image/png;base64,...` for ephemeral temp images).

## RPC Methods

### History
- `history.query` (`HistoryQueryDto`) -> `ClipboardItemDto[]`
- `history.get` (`{ id: string }`) -> `ClipboardItemDto | null`
- `history.pin` (`{ id: string, isPinned: boolean }`) -> `{ ok: boolean }`
- `history.delete` (`{ ids: string[] }`) -> `{ deleted: number }`
- `history.updateText` (`{ id: string, text: string }`) -> `ClipboardItemDto | null`
- `history.paste` (`{ id: string }`) -> `{ ok: boolean }`
- `history.pasteText` (`{ text: string, saveToHistory?: boolean }`) -> `{ ok: boolean }`
- `history.copyText` (`{ text: string, saveToHistory?: boolean }`) -> `{ ok: boolean }`
- `history.pasteMultiple` (`{ ids: string[], mode: MultiPasteMode, separator?: string }`) -> `{ ok: boolean }`
- `history.setTempMode` (`{ enabled: boolean }`) -> `{ enabled: boolean }`
- `history.stats` (`{}`) -> `HistoryStatsDto & { databasePath: string }`
- `history.prune` (`{}`) -> `{ deleted: number, stats: HistoryStatsDto }`

### Image Editor
- `image.processPreview` (`{ itemId?: string, sourceDataUrl?: string, request: ImageEditRequestDto }`) -> `ProcessedImagePreviewDto`
- `image.commitEdit` (`{ itemId?: string, sourceDataUrl?: string, request: ImageEditRequestDto, pasteImmediately: boolean }`) -> `ClipboardItemDto`
- `image.saveToFile` (`{ itemId?: string, sourceDataUrl?: string, request: ImageEditRequestDto }`) -> `{ savedPath: string | null }`

### Color
- `color.convert` (`{ r?: number, g?: number, b?: number, a?: number, h?: number, s?: number, l?: number, hex?: string }`) -> `ColorConversionsDto`

### Snippets & Templates
- `snippets.listFolders` (`{}`) -> `SnippetFolderDto[]`
- `snippets.upsertFolder` (`{ id?: string, parentId?: string | null, name: string, sortOrder?: number }`) -> `SnippetFolderDto`
- `snippets.deleteFolder` (`{ id: string }`) -> `{ ok: boolean }`
- `snippets.list` (`{ folderId?: string | null, searchText?: string | null }`) -> `SnippetItemDto[]`
- `snippets.upsert` (`{ id?: string, folderId?: string | null, title: string, contentType: ClipboardContentType, textContent: string, imagePath?: string | null, shortcutAlias?: string | null }`) -> `SnippetItemDto`
- `snippets.delete` (`{ id: string }`) -> `{ ok: boolean }`
- `snippets.pickImage` (`{}`) -> `{ imagePath: string, imageUrl: string } | null`
- `snippets.extractPlaceholders` (`{ template: string }`) -> `TemplatePlaceholderDto[]`
- `snippets.renderTemplate` (`{ template: string, values: Record<string, string> }`) -> `{ rendered: string }`
- `snippets.paste` (`{ id: string, renderedText?: string }`) -> `{ ok: boolean }`
- `snippets.exportJson` (`{ targetPath?: string }`) -> `{ savedPath: string | null, count: number }`
- `snippets.importJson` (`{ sourcePath?: string, replaceExisting?: boolean }`) -> `{ imported: number }`

### Recent Files
- `recentFiles.list` (`{ maxCount?: number, searchFilter?: string | null }`) -> `RecentFileEntryDto[]`
- `recentFiles.paste` (`{ fullPaths: string[] }`) -> `{ ok: boolean }`
- `recentFiles.startDrag` (`{ fullPaths: string[] }`) -> `{ ok: boolean }`

### Overlays, OCR & System
- `overlay.screenOcr` (`{}`) -> `{ text: string, item?: ClipboardItemDto } | null`
- `overlay.eyedropper` (`{}`) -> `ColorConversionsDto | null`
- `ocr.status` (`{}`) -> `OcrEngineStatusDto`
- `ocr.prepareOnnx` (`{}`) -> `OcrEngineStatusDto`
- `settings.get` (`{}`) -> `AppSettingsDto`
- `settings.save` (`AppSettingsDto`) -> `AppSettingsDto`
- `settings.pickFolder` (`{ title?: string }`) -> `{ path: string | null }`
- `system.openUrl` (`{ url: string }`) -> `{ ok: boolean }`
- `window.resize` (`{ width: number, height: number }`) -> `{ ok: boolean }`
- `window.hide` (`{}`) -> `{ ok: boolean }`

## Host Push Events (`HostPushEvent`)
- `panel:show` -> `{ fromHoldSession: boolean, isTemporaryMode: boolean, initialTab?: 'history' | 'snippets' | 'files', openModal?: 'settings' | 'snippets' | null }`
- `panel:holdStep` -> `{ delta: number }`
- `panel:holdCommit` -> `{}`
- `panel:holdCancel` -> `{}`
- `panel:openInstantEdit` -> `{ item: ClipboardItemDto }`
- `panel:openView` -> `{ view: 'settings' | 'snippets' | 'history' }`
- `history:updated` -> `{ item: ClipboardItemDto }`
- `tempMode:changed` -> `{ enabled: boolean }`
- `recentFiles:changed` -> `{}`
- `settings:changed` -> `AppSettingsDto`
