import type {
  AppSettingsDto, ClipboardItemDto, ColorConversionsDto, HistoryQueryDto, HistoryStatsDto,
  HostPushEvent, ImageEditRequestDto, MultiPasteMode, OcrEngineStatusDto, ProcessedImagePreviewDto,
  RecentFileEntryDto, RpcRequest, RpcResponse, SnippetFolderDto, SnippetItemDto, TemplatePlaceholderDto,
} from './types'

type Id = { id: string }
type Ok = { ok: boolean }
type Empty = Record<string, never>
type Toggle = { enabled: boolean }
type TextAction = { text: string; saveToHistory?: boolean }
type Source = { itemId?: string; sourceDataUrl?: string; request: ImageEditRequestDto }
export type ColorInput = Partial<Pick<ColorConversionsDto, 'hex' | 'r' | 'g' | 'b' | 'a' | 'h' | 's' | 'l'>>
type FolderEdit = Pick<SnippetFolderDto, 'name' | 'parentId'> & Partial<Pick<SnippetFolderDto, 'id' | 'sortOrder'>>
type SnippetEdit = Pick<SnippetItemDto, 'folderId' | 'title' | 'contentType' | 'textContent' | 'imagePath' | 'shortcutAlias'> & Partial<Id>

export interface Methods {
  'history.query': [HistoryQueryDto, ClipboardItemDto[]]
  'history.get': [Id, ClipboardItemDto | null]
  'history.pin': [Id & { isPinned: boolean }, Ok]
  'history.delete': [{ ids: string[] }, { deleted: number }]
  'history.updateText': [Id & { text: string }, ClipboardItemDto | null]
  'history.paste': [Id, Ok]
  'history.pasteText': [TextAction, Ok]
  'history.copyText': [TextAction, Ok]
  'history.pasteMultiple': [{ ids: string[]; mode: MultiPasteMode; separator?: string }, Ok]
  'history.setTempMode': [Toggle, Toggle]
  'history.stats': [Empty, HistoryStatsDto & { databasePath: string }]
  'history.prune': [Empty, { deleted: number; stats: HistoryStatsDto }]
  'image.processPreview': [Source, ProcessedImagePreviewDto]
  'image.commitEdit': [Source & { pasteImmediately: boolean }, ClipboardItemDto]
  'image.saveToFile': [Source, { savedPath: string | null }]
  'color.convert': [ColorInput, ColorConversionsDto]
  'snippets.listFolders': [Empty, SnippetFolderDto[]]
  'snippets.upsertFolder': [FolderEdit, SnippetFolderDto]
  'snippets.deleteFolder': [Id, Ok]
  'snippets.list': [{ folderId?: string | null; searchText?: string | null }, SnippetItemDto[]]
  'snippets.upsert': [SnippetEdit, SnippetItemDto]
  'snippets.delete': [Id, Ok]
  'snippets.pickImage': [Empty, { imagePath: string; imageUrl: string } | null]
  'snippets.extractPlaceholders': [{ template: string }, TemplatePlaceholderDto[]]
  'snippets.renderTemplate': [{ template: string; values: Record<string, string> }, { rendered: string }]
  'snippets.paste': [Id & { renderedText?: string }, Ok]
  'snippets.exportJson': [{ targetPath?: string }, { savedPath: string | null; count: number }]
  'snippets.importJson': [{ sourcePath?: string; replaceExisting?: boolean }, { imported: number }]
  'recentFiles.list': [{ maxCount?: number; searchFilter?: string | null }, RecentFileEntryDto[]]
  'recentFiles.paste': [{ fullPaths: string[] }, Ok]
  'recentFiles.startDrag': [{ fullPaths: string[] }, Ok]
  'overlay.screenOcr': [Empty, { text: string; item?: ClipboardItemDto } | null]
  'overlay.eyedropper': [Empty, ColorConversionsDto | null]
  'ocr.status': [Empty, OcrEngineStatusDto]
  'ocr.prepareOnnx': [Empty, OcrEngineStatusDto]
  'settings.get': [Empty, AppSettingsDto]
  'settings.save': [AppSettingsDto, AppSettingsDto]
  'settings.pickFolder': [{ title?: string }, { path: string | null }]
  'system.openUrl': [{ url: string }, Ok]
  'window.resize': [{ width: number; height: number }, Ok]
  'window.hide': [Empty, Ok]
}

export type Tab = 'history' | 'snippets' | 'files'
interface Payloads {
  'panel:show': { fromHoldSession: boolean; isTemporaryMode: boolean; initialTab?: Tab; openModal?: 'settings' | 'snippets' | null }
  'panel:holdStep': { delta: number }
  'panel:holdCommit': Empty
  'panel:holdCancel': Empty
  'panel:openInstantEdit': { item: ClipboardItemDto }
  'panel:openView': { view: 'settings' | 'snippets' | 'history' }
  'history:updated': { item: ClipboardItemDto }
  'tempMode:changed': Toggle
  'recentFiles:changed': Empty
  'settings:changed': AppSettingsDto
}
export type Push = { [K in HostPushEvent['event']]: { event: K; payload: Payloads[K] } }[HostPushEvent['event']]
export type Backend = { [K in keyof Methods]: (p: Methods[K][0]) => Methods[K][1] | Promise<Methods[K][1]> }

interface WebView {
  postMessage(message: string): void
  addEventListener(name: 'message', callback: (event: MessageEvent<RpcResponse | HostPushEvent>) => void): void
}
const webview = (window as Window & { chrome?: { webview?: WebView } }).chrome?.webview
const params = new URLSearchParams(location.search)
export const demo = !webview || params.get('demo') === '1'
export const demoView = demo ? params.get('demoView') : null
const listeners = new Set<(push: Push) => void>()
const queued: Push[] = []
function emit(push: Push) {
  if (!listeners.size) queued.push(push)
  else listeners.forEach(listener => listener(push))
}

const pending = new Map<string, (response: RpcResponse) => void>()
if (!demo) webview!.addEventListener('message', ({ data }) => {
  if (!data || typeof data !== 'object') return
  if ('event' in data) emit(data as Push)
  else pending.get(data.id)?.(data)
})
const backend = demo ? import('./demo').then(({ createDemo }) => createDemo(emit)) : null
let serial = 0

async function call<K extends keyof Methods>(method: K, params: Methods[K][0]): Promise<Methods[K][1]> {
  if (backend) {
    const handler: Backend[K] = (await backend)[method]
    return structuredClone(await handler(params))
  }
  const request: RpcRequest = { id: String(++serial), method, params }
  return new Promise((resolve, reject) => {
    const finish = (response: RpcResponse) => {
      clearTimeout(timeout)
      pending.delete(request.id)
      if (response.ok) resolve(response.result as Methods[K][1])
      else reject(new Error(response.error || method + ' に失敗しました'))
    }
    const timeout = window.setTimeout(() => finish({ id: request.id, ok: false, error: method + ' がタイムアウトしました' }), 180_000)
    pending.set(request.id, finish)
    try {
      webview!.postMessage(JSON.stringify(request))
    } catch (reason) {
      finish({ id: request.id, ok: false, error: String(reason) })
    }
  })
}

export const bridge = {
  call,
  subscribe(listener: (push: Push) => void) {
    listeners.add(listener)
    queued.splice(0).forEach(listener)
    return () => { listeners.delete(listener) }
  },
  resizeWindow: (width: number, height: number) => call('window.resize', { width, height }),
  processImagePreview: (input: Source) => call('image.processPreview', input),
}
