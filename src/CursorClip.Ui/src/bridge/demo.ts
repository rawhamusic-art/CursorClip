import type { Backend, Methods, Push } from './hostBridge'
import type { AppSettingsDto, ClipboardItemDto, SnippetFolderDto, SnippetItemDto } from './types'
import { convert } from './colors'
import { chart, ocrText, processImage } from './demoImage'
import { defaultExclusions } from '@/lib/defaults'
import { placeholders, render } from '@/lib/templates'

const ago = (minutes = 0) => new Date(Date.now() - minutes * 60_000).toISOString()
const uid = () => crypto.randomUUID()
const ok = { ok: true }
const home = 'C:\\Users\\demo\\'
const paths = [home + 'Downloads', home + 'Documents\\Atlas', home + 'Desktop']
const matches = (term: string | null | undefined, ...values: unknown[]) =>
  values.join(' ').toLowerCase().includes(term?.trim().toLowerCase() ?? '')

function pickFile(accept: string, directory = false) {
  return new Promise<File | null>(resolve => {
    const input = document.createElement('input')
    input.type = 'file'
    input.accept = accept
    input.webkitdirectory = directory
    input.oncancel = () => resolve(null)
    input.onchange = () => resolve(input.files?.[0] ?? null)
    input.click()
  })
}

function download(href: string, name: string) {
  const link = document.createElement('a')
  link.href = href
  link.download = name
  link.click()
  return name
}

export function createDemo(emit: (push: Push) => void): Backend {
  let temporary = false
  let clipboard = ''
  const synced = new Map<string,string>()
  let settings: AppSettingsDto = {
    openPanelHotkey: { modifiers: 1, virtualKeyCode: 86, displayLabel: 'Alt+V' },
    enableHoldToPaste: true, enableDoubleCopyInstantEdit: true, doubleCopyWindowMs: 450,
    placementMode: 'MouseCursor', multiPasteMode: 'JoinWithNewLine', multiPasteSeparator: '\r\n',
    retention: { maxDays: 30, maxItems: 1000, imageMaxDays: 30, excludePinnedFromLimits: true },
    enableBackgroundOcr: true, ocrEngine: 'WindowsOcr', glassAnimationIntensity: 'High',
    enableUrlMetadataFetch: true, launchAtWindowsStartup: false,
    excludedProcessNames: [...defaultExclusions], watchedFolders: [...paths], snippetSyncFolderPath: null,
  }
  function item(text: string, sourceApp: string, minutes: number, extra: Partial<ClipboardItemDto> = {}): ClipboardItemDto {
    return {
      id: uid(), contentType: 'Text', textContent: text, previewText: text.slice(0,180), ocrText: '',
      charCount: text.length, contentHash: uid(), filePaths: [], sourceApp, isPinned: false, isEphemeral: temporary,
      createdAtUtc: ago(minutes), lastUsedAtUtc: ago(minutes), useCount: 1, ...extra,
    }
  }
  const png = chart()
  const url = 'https://github.com/dotnet/wpf'
  const documents = ['プロジェクト提案書.pdf', '見積書.xlsx', 'logo.svg'].map(name => paths[1] + '\\' + name)
  const sql = "SELECT date_trunc('day', created_at) AS day,\n       COUNT(DISTINCT user_id) AS active_users\nFROM events\nWHERE created_at >= CURRENT_DATE - INTERVAL '30 days'\nGROUP BY 1 ORDER BY 1;"
  let history = [
    item('明日のデザインレビューは 14:00 開始です。\n最新のプロトタイプは Figma にまとめました。ご確認お願いします！', 'Slack', 0, { isPinned: true }),
    item('', 'Figma', 2, { contentType: 'Image', imageUrl: png, thumbnailUrl: png, imageWidth: 1280, imageHeight: 800, imageFormat: 'Png', ocrText }),
    item(url, 'Edge', 5, { contentType: 'Url', url, urlTitle: 'dotnet/wpf · GitHub', urlDescription: 'WPF is a .NET UI framework for building Windows desktop applications.' }),
    item('#38BDF8', 'Figma', 8, { contentType: 'Color', colorHex: '#38BDF8' }),
    item(sql, 'VS Code', 12),
    item('', 'Explorer', 18, { contentType: 'Files', filePaths: documents }),
    item('見積書と提案書を添付いたします。ご不明点がございましたら、お気軽にお知らせください。', 'Outlook', 41),
    item('The details are not the details. They make the design.', 'Notion', 78),
    item('#A78BFA', 'Figma', 106, { contentType: 'Color', colorHex: '#A78BFA' }),
    item('pnpm exec tsc --noEmit', 'Terminal', 48 * 1440),
  ]
  let folders: SnippetFolderDto[] = ['ビジネス', '開発', '個人用'].map((name, sortOrder) => ({ id: uid(), name, sortOrder, createdAtUtc: ago(100) }))
  function snippet(folder: number, title: string, textContent: string, shortcutAlias: string, image = false): SnippetItemDto {
    return { id: uid(), folderId: folders[folder].id, title, textContent, shortcutAlias,
      contentType: image ? 'Image' : 'Text', imagePath: image ? png : null, imageUrl: image ? png : null,
      sortOrder: 0, createdAtUtc: ago(100), updatedAtUtc: ago(20) }
  }
  let snippets = [
    snippet(0, '打ち合わせのお礼', '{{company:株式会社アトラス}}\n{{name:田中}} 様\n\nいつもお世話になっております。\n本日はお忙しい中、お時間をいただきありがとうございました。\n\n本日（{{date}}）の打ち合わせ資料をお送りします。\n引き続きよろしくお願いいたします。', '/thanks'),
    snippet(0, '資料のご確認', '{{name}} 様\n\nご依頼の資料を添付いたします。\nご確認のほどよろしくお願いいたします。', '/review'),
    snippet(0, '日程のご相談', '{{name}} 様\n{{date}} 以降でご都合のよい日時をお知らせいただけますか。', '/meet'),
    snippet(1, 'Daily active users', sql, '/dau'),
    snippet(1, 'PR description', '## Summary\n{{clipboard}}\n\n## Test plan\n- [ ] Unit tests\n- [ ] Visual review', '/pr'),
    snippet(2, '日付スタンプ', '{{iso_date}}', '/today'),
    snippet(0, '利用状況のグラフ', '', '/chart', true),
  ]
  const files = ['Design System v3.fig', 'プロジェクト提案書.pdf', 'スクリーンショット.png', '見積書.xlsx', 'release-notes.md', 'CursorClip.zip', 'meeting-notes.docx']
    .map((fileName,i) => {
      const directoryName = paths[[0,1,2,1,1,0,2][i]]
      return { fullPath: directoryName + '\\' + fileName, fileName, directoryName, sizeBytes: [8421182,1356823,364827,57500,5677,7129693,132844][i],
        lastWriteTimeUtc: ago([1,5,12,26,52,99,165][i]), isDirectory: false }
    })

  const active = () => history.filter(i => i.isEphemeral === temporary)
  const get = (id: string) => {
    const value = active().find(i => i.id === id)
    if (!value) throw new Error('履歴が見つかりません')
    return value
  }
  function updated(value: ClipboardItemDto) {
    emit({ event: 'history:updated', payload: { item: value } })
    return value
  }
  function add(value: ClipboardItemDto) {
    history.unshift(value)
    return updated(value)
  }
  function stats() {
    const list = active()
    return { totalCount: list.length, pinnedCount: list.filter(i => i.isPinned).length,
      imageCount: list.filter(i => i.contentType === 'Image').length, databaseSizeBytes: temporary ? 0 : new Blob([JSON.stringify(list)]).size,
      isTemporaryModeActive: temporary, ephemeralCount: temporary ? list.length : 0, databasePath: home + 'AppData\\Local\\CursorClip\\history.db' }
  }
  const putText = ({ text, saveToHistory }: Methods['history.copyText'][0]) => {
    clipboard = text
    if (saveToHistory) add(item(text,'CursorClip',0))
    return ok
  }
  const paste = (id: string) => {
    const value = get(id)
    value.lastUsedAtUtc = ago()
    value.useCount++
    clipboard = value.textContent || value.filePaths.join('\n') || value.imageUrl || ''
    updated(value)
    return clipboard
  }
  const preview = ({ itemId, sourceDataUrl, request }: Methods['image.processPreview'][0]) =>
    processImage(sourceDataUrl || get(itemId!).imageUrl || '', request)
  return {
    'history.query': ({ searchText, contentType, minChars, maxChars, pinnedOnly, offset = 0, limit = 200 }) =>
      active().filter(i => (!contentType || i.contentType === contentType) && (!pinnedOnly || i.isPinned) &&
        i.charCount >= (minChars ?? 0) && i.charCount <= (maxChars ?? Infinity) &&
        matches(searchText, i.textContent, i.ocrText, i.urlTitle, i.urlDescription, i.sourceApp, ...i.filePaths))
        .sort((a,b) => Number(b.isPinned) - Number(a.isPinned) || b.lastUsedAtUtc.localeCompare(a.lastUsedAtUtc)).slice(offset, offset + limit),
    'history.get': ({ id }) => active().find(i => i.id === id) ?? null,
    'history.pin': ({ id, isPinned }) => { updated(Object.assign(get(id), { isPinned })); return ok },
    'history.delete': ({ ids }) => {
      const before = history.length
      history = history.filter(i => i.isEphemeral !== temporary || !ids.includes(i.id))
      return { deleted: before - history.length }
    },
    'history.updateText': ({ id, text }) => updated(Object.assign(get(id), { textContent: text, charCount: text.length, previewText: text.slice(0,180) })),
    'history.paste': ({ id }) => { paste(id); return ok },
    'history.pasteText': putText,
    'history.copyText': putText,
    'history.pasteMultiple': ({ ids, mode, separator }) => {
      const parts = ids.map(paste)
      if (mode === 'JoinWithNewLine') clipboard = parts.join(separator ?? settings.multiPasteSeparator)
      return ok
    },
    'history.setTempMode': ({ enabled }) => {
      temporary = enabled
      if (!enabled) history = history.filter(i => !i.isEphemeral)
      emit({ event: 'tempMode:changed', payload: { enabled } })
      return { enabled }
    },
    'history.stats': stats,
    'history.prune': () => {
      const { maxDays, maxItems, imageMaxDays, excludePinnedFromLimits } = settings.retention
      const before = history.length
      let kept = 0
      if (!temporary) history = history.sort((a,b) => b.lastUsedAtUtc.localeCompare(a.lastUsedAtUtc)).filter(i => {
        if (i.isPinned && excludePinnedFromLimits) return true
        const days = i.contentType === 'Image' ? imageMaxDays ?? maxDays : maxDays
        return (days == null || i.lastUsedAtUtc >= ago(days*1440)) && ++kept <= (maxItems ?? Infinity)
      })
      return { deleted: before-history.length, stats: stats() }
    },
    'image.processPreview': preview,
    'image.commitEdit': async p => {
      const result = await preview(p)
      clipboard = result.dataUrl
      return add(item('', 'CursorClip', 0, { contentType: 'Image', imageUrl: result.dataUrl, thumbnailUrl: result.dataUrl,
        imageWidth: result.width, imageHeight: result.height, imageFormat: result.format }))
    },
    'image.saveToFile': async p => ({ savedPath: download((await preview(p)).dataUrl, 'CursorClip.' + p.request.format.toLowerCase()) }),
    'color.convert': convert,
    'snippets.listFolders': () => folders,
    'snippets.upsertFolder': p => {
      const value = folders.find(f => f.id === p.id) ?? { id: uid(), createdAtUtc: ago(), sortOrder: folders.length, name: '' }
      if (!folders.includes(value)) folders.push(value)
      return Object.assign(value,p)
    },
    'snippets.deleteFolder': ({ id }) => {
      folders = folders.filter(f => f.id !== id)
      snippets.forEach(s => { if (s.folderId === id) s.folderId = null })
      return ok
    },
    'snippets.list': ({ folderId, searchText }) => snippets.filter(s => (!folderId || s.folderId === folderId) && matches(searchText, s.title, s.textContent, s.shortcutAlias)),
    'snippets.upsert': p => {
      const { id, ...fields } = p
      const value = snippets.find(s => s.id === id) ?? { ...fields, id:uid(), createdAtUtc:ago(), updatedAtUtc:ago(), sortOrder:snippets.length }
      if (!snippets.includes(value)) snippets.unshift(value)
      return Object.assign(value, fields, { imageUrl: p.imagePath, updatedAtUtc: ago() })
    },
    'snippets.delete': ({ id }) => { snippets = snippets.filter(s => s.id !== id); return ok },
    'snippets.pickImage': async () => {
      const file = await pickFile('image/png,image/jpeg,image/webp')
      if (!file) return null
      const imageUrl = await new Promise<string>((resolve,reject) => {
        const reader = new FileReader()
        reader.onerror = () => reject(reader.error)
        reader.onload = () => resolve(String(reader.result))
        reader.readAsDataURL(file)
      })
      return { imageUrl, imagePath: imageUrl }
    },
    'snippets.extractPlaceholders': ({ template }) => placeholders(template),
    'snippets.renderTemplate': ({ template, values }) => ({ rendered: render(template, values, clipboard) }),
    'snippets.paste': ({ id, renderedText }) => {
      const value = snippets.find(s => s.id === id)!
      clipboard = renderedText ?? value.imageUrl ?? render(value.textContent, {}, clipboard)
      return ok
    },
    'snippets.exportJson': ({ targetPath }) => {
      const json = JSON.stringify({ folders, snippets }, null, 2)
      if (targetPath) {
        synced.set(targetPath,json)
        return { savedPath:targetPath,count:snippets.length }
      }
      const href = URL.createObjectURL(new Blob([json], { type: 'application/json' }))
      setTimeout(() => URL.revokeObjectURL(href), 10000)
      return { savedPath: download(href,'CursorClip.json'), count: snippets.length }
    },
    'snippets.importJson': async ({ sourcePath,replaceExisting }) => {
      const json = sourcePath ? synced.get(sourcePath) : await (await pickFile('.json'))?.text()
      if (sourcePath && !json) throw new Error('同期先に snippets.json がありません')
      if (!json) return { imported: 0 }
      const data = JSON.parse(json)
      if (!Array.isArray(data.folders) || !Array.isArray(data.snippets) ||
        !data.folders.every((f: SnippetFolderDto) => typeof f?.id === 'string' && typeof f.name === 'string') ||
        !data.snippets.every((s: SnippetItemDto) => typeof s?.id === 'string' && typeof s.title === 'string' &&
          typeof s.textContent === 'string' && (!s.imageUrl || /^data:image\/(png|jpeg|webp);base64,/.test(s.imageUrl))))
        throw new Error('CursorClip の JSON を選択してください')
      const merge = <T extends { id: string }>(old: T[], next: T[]) =>
        [...new Map([...(replaceExisting ? [] : old), ...next].map(x => [x.id,x])).values()]
      folders = merge(folders,data.folders)
      snippets = merge(snippets,data.snippets)
      return { imported: data.snippets.length }
    },
    'recentFiles.list': ({ maxCount, searchFilter }) => files.filter(f => settings.watchedFolders.includes(f.directoryName) && matches(searchFilter, f.fullPath)).slice(0,maxCount ?? 100),
    'recentFiles.paste': ({ fullPaths }) => putText({ text: fullPaths.join('\n') }),
    'recentFiles.startDrag': ({ fullPaths }) => putText({ text: fullPaths.join('\n') }),
    'overlay.screenOcr': () => ({ text: ocrText, item: add(item(ocrText,'OCR',0)) }),
    'overlay.eyedropper': () => convert({ hex: '#38BDF8' }),
    'ocr.status': () => ({
      activeEngine: settings.ocrEngine,
      windowsOcrSupported: true,
      onnxModelsReady: true,
      onnxModelsDirectory: home + 'AppData\\Local\\CursorClip\\ocr-models\\v6',
      onnxModelsSizeBytes: 31_457_280,
      lastError: null,
    }),
    'ocr.prepareOnnx': () => ({
      activeEngine: settings.ocrEngine,
      windowsOcrSupported: true,
      onnxModelsReady: true,
      onnxModelsDirectory: home + 'AppData\\Local\\CursorClip\\ocr-models\\v6',
      onnxModelsSizeBytes: 31_457_280,
      lastError: null,
    }),
    'settings.get': () => settings,
    'settings.save': p => {
      settings = structuredClone(p)
      emit({ event: 'settings:changed', payload: settings })
      emit({ event: 'recentFiles:changed', payload: {} })
      return settings
    },
    'settings.pickFolder': async () => {
      const file = await pickFile('',true)
      return { path: file ? home + file.webkitRelativePath.split('/')[0] : null }
    },
    'system.openUrl': ({ url }) => {
      if (!/^https?:\/\//i.test(url)) throw new Error('URL を開けません')
      window.open(url,'_blank','noopener,noreferrer')
      return ok
    },
    'window.resize': () => ok,
    'window.hide': () => ok,
  }
}
