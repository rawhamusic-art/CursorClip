export type ClipboardContentType = 'Text' | 'Image' | 'Url' | 'Color' | 'Files'
export type PanelPlacementMode = 'MouseCursor' | 'ActiveCaretWithCursorFallback'
export type MultiPasteMode = 'JoinWithNewLine' | 'SequentialPaste'
export type ImageExportFormat = 'Png' | 'Jpeg' | 'Webp'
export type AnnotationToolKind = 'Arrow' | 'Text' | 'Highlight' | 'Mosaic' | 'Blur' | 'Pen'
export type ColorFormatKind = 'Hex' | 'Rgb' | 'Hsl' | 'Oklch'
export type OcrEngineKind = 'WindowsOcr' | 'RapidOcrOnnx'
export type GlassAnimationIntensity = 'Low' | 'Medium' | 'High'

export interface OcrEngineStatusDto {
  activeEngine: OcrEngineKind
  windowsOcrSupported: boolean
  onnxModelsReady: boolean
  onnxModelsDirectory: string
  onnxModelsSizeBytes: number
  lastError?: string | null
}

export interface ClipboardItemDto {
  id: string
  contentType: ClipboardContentType
  textContent: string
  previewText: string
  ocrText: string
  charCount: number
  contentHash: string
  imagePath?: string | null
  thumbnailPath?: string | null
  imageUrl?: string | null
  thumbnailUrl?: string | null
  imageWidth?: number | null
  imageHeight?: number | null
  imageFormat?: string | null
  colorHex?: string | null
  url?: string | null
  urlTitle?: string | null
  urlDescription?: string | null
  urlFaviconUrl?: string | null
  filePaths: string[]
  sourceApp?: string | null
  sourceWindowTitle?: string | null
  isPinned: boolean
  isEphemeral: boolean
  createdAtUtc: string
  lastUsedAtUtc: string
  useCount: number
}

export interface HistoryQueryDto {
  searchText?: string | null
  contentType?: ClipboardContentType | null
  minChars?: number | null
  maxChars?: number | null
  pinnedOnly?: boolean
  limit?: number
  offset?: number
}

export interface HistoryStatsDto {
  totalCount: number
  pinnedCount: number
  imageCount: number
  databaseSizeBytes: number
  isTemporaryModeActive: boolean
  ephemeralCount: number
}

export interface SnippetFolderDto {
  id: string
  parentId?: string | null
  name: string
  sortOrder: number
  createdAtUtc: string
}

export interface SnippetItemDto {
  id: string
  folderId?: string | null
  title: string
  contentType: ClipboardContentType
  textContent: string
  imagePath?: string | null
  imageUrl?: string | null
  shortcutAlias?: string | null
  sortOrder: number
  createdAtUtc: string
  updatedAtUtc: string
}

export interface TemplatePlaceholderDto {
  name: string
  defaultValue?: string | null
  isBuiltIn: boolean
}

export interface RecentFileEntryDto {
  fullPath: string
  fileName: string
  directoryName: string
  sizeBytes: number
  lastWriteTimeUtc: string
  isDirectory: boolean
}

export interface RetentionPolicyDto {
  maxDays: number | null
  maxItems: number | null
  imageMaxDays: number | null
  excludePinnedFromLimits: boolean
}

export interface HotkeyBindingDto {
  modifiers: number
  virtualKeyCode: number
  displayLabel: string
}

export interface AppSettingsDto {
  openPanelHotkey: HotkeyBindingDto
  enableHoldToPaste: boolean
  enableDoubleCopyInstantEdit: boolean
  doubleCopyWindowMs: number
  placementMode: PanelPlacementMode
  multiPasteMode: MultiPasteMode
  multiPasteSeparator: string
  retention: RetentionPolicyDto
  enableBackgroundOcr: boolean
  ocrEngine: OcrEngineKind
  glassAnimationIntensity: GlassAnimationIntensity
  enableUrlMetadataFetch: boolean
  launchAtWindowsStartup: boolean
  excludedProcessNames: string[]
  watchedFolders: string[]
  snippetSyncFolderPath?: string | null
}

export interface ColorConversionsDto {
  r: number
  g: number
  b: number
  a: number
  h: number
  s: number
  l: number
  hex: string
  rgb: string
  hsl: string
  oklch: string
}

export interface ImageAnnotationDto {
  kind: AnnotationToolKind
  startX: number
  startY: number
  endX: number
  endY: number
  points?: Array<{ x: number; y: number }> | null
  colorHex: string
  strokeWidth: number
  text?: string | null
  fontSize: number
  blockSize: number
  blurSigma: number
}

export interface ImageEditRequestDto {
  cropRect?: { x: number; y: number; width: number; height: number } | null
  targetWidth?: number | null
  targetHeight?: number | null
  maintainAspectRatio: boolean
  annotations: ImageAnnotationDto[]
  format: ImageExportFormat
  quality: number
}

export interface ProcessedImagePreviewDto {
  dataUrl: string
  width: number
  height: number
  byteLength: number
  format: ImageExportFormat
}

export interface RpcRequest {
  id: string
  method: string
  params?: unknown
}

export interface RpcResponse<T = unknown> {
  id: string
  ok: boolean
  result?: T
  error?: string
}

export interface HostPushEvent {
  event:
    | 'panel:show'
    | 'panel:holdStep'
    | 'panel:holdCommit'
    | 'panel:holdCancel'
    | 'panel:openInstantEdit'
    | 'panel:openView'
    | 'history:updated'
    | 'tempMode:changed'
    | 'recentFiles:changed'
    | 'settings:changed'
  payload?: unknown
}
