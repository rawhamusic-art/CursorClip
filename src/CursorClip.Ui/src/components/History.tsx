import { ArrowUpRight, ClipboardPaste, CodeXml, Copy, ExternalLink, File, Files, Github, Globe, Image,
  Mail, MessageCircle, NotebookText, Pencil, ScanText, SquareTerminal, Star, Trash2, Type, X } from 'lucide-react'
import { useLayoutEffect, useRef, type MouseEvent, type RefObject } from 'react'
import type { ClipboardItemDto } from '@/bridge/types'
import { bridge } from '@/bridge/hostBridge'
import { copy, perform, relative } from '@/lib/ui'
import { Button, IconButton } from './GlassUI'
import { GlassPane } from './Stage'

export const kinds = {
  Text: { label:'テキスト', icon:Type },
  Image: { label:'画像', icon:Image },
  Url: { label:'URL', icon:Globe },
  Color: { label:'色', icon:Type },
  Files: { label:'ファイル', icon:Files },
}
const apps: Record<string,typeof Type> = {
  slack:MessageCircle, outlook:Mail, 'vs code':CodeXml, code:CodeXml, terminal:SquareTerminal, notion:NotebookText,
}

export function openLink(item: ClipboardItemDto) {
  return perform(bridge.call('system.openUrl', { url:item.url || item.textContent }), 'ブラウザで開きました')
}

function Mark({ item }: { item: ClipboardItemDto }) {
  if (item.contentType === 'Color') return <span className="orb" style={{ backgroundColor:item.colorHex ?? item.textContent }}/>
  if (item.contentType === 'Image') return <img className="thumb" alt="" src={item.thumbnailUrl || item.imageUrl || undefined}/>
  const app = item.sourceApp?.toLowerCase() ?? ''
  const Icon = item.contentType === 'Text' ? apps[app] ?? Type :
    item.url?.startsWith('https://github.com/') ? Github : kinds[item.contentType].icon
  return <span className="mark" data-app={app} title={item.sourceApp ?? undefined}>
    {item.urlFaviconUrl ? <img src={item.urlFaviconUrl} alt=""/> : <Icon/>}
  </span>
}

function Title({ item }: { item: ClipboardItemDto }) {
  switch (item.contentType) {
    case 'Image': return <>{item.imageFormat?.toUpperCase()}　{item.imageWidth} × {item.imageHeight}</>
    case 'Color': return item.colorHex ?? item.textContent
    case 'Url': return <>{item.urlTitle || item.url || item.textContent} <ArrowUpRight className="inline" size={12}/></>
    case 'Files': return item.filePaths.map(p => p.split(/[\\/]/).pop()).join('、')
    case 'Text': return item.textContent || item.previewText
  }
}

export function HistoryRow({ item, selected, hold, order, choose, paste, pin, edit, remove }: {
  item: ClipboardItemDto; selected: boolean; hold: boolean; order: number; choose: (event: MouseEvent) => void
  paste: () => void; pin: () => void; edit: () => void; remove: () => void
}) {
  const highlight = selected && (hold || order > 0)
  return <div className="tile" role="option" aria-selected={selected} data-highlight={highlight}
    data-kind={item.contentType} onClick={choose} onDoubleClick={paste}>
    <Mark item={item}/>
    <div className="tile-title"><Title item={item}/></div>
    {item.isPinned && <Star className="pin" size={13} fill="currentColor" aria-label="ピン留め済み"/>}
    <time dateTime={item.lastUsedAtUtc}>{relative(item.lastUsedAtUtc)}</time>
    {order > 0 && <span className="order">{order}</span>}
    {!highlight && <div className="quick" onClick={e => e.stopPropagation()} onDoubleClick={e => e.stopPropagation()}>
      <button title={item.isPinned ? 'ピンを外す (P)' : 'ピン留め (P)'} onClick={pin}><Star fill={item.isPinned ? '#ffb226' : 'none'}/></button>
      {item.contentType !== 'Files' && <button title="編集 (E)" onClick={edit}><Pencil/></button>}
      <button title="削除 (Delete)" onClick={remove}><Trash2/></button>
    </div>}
  </div>
}

type PreviewProps = {
  item: ClipboardItemDto; list: RefObject<HTMLDivElement | null>; index: number
  edit: () => void; paste: () => void; collapse: () => void
}

export function Preview({ item, list, index, edit, paste, collapse }: PreviewProps) {
  const text = item.textContent || item.filePaths.join('\r\n')
  const card = useRef<HTMLElement>(null)
  // Keep a short preview beside its row, clamping long content to the available height.
  useLayoutEffect(() => {
    const el = card.current!, entries = list.current!
    const panel = el.parentElement!
    const align = () => {
      const row = entries.children[index]?.getBoundingClientRect()
      if (!row) return
      const center = row.top + row.height/2 - panel.getBoundingClientRect().top
      const top = Math.max(0, Math.min(center - el.offsetHeight/2, panel.clientHeight - el.offsetHeight))
      el.style.setProperty('--top',Math.round(top)+'px')
    }
    const observer = new ResizeObserver(align)
    observer.observe(el)
    observer.observe(entries)
    entries.addEventListener('scroll',align)
    align()
    return () => { observer.disconnect(); entries.removeEventListener('scroll',align) }
  },[index,list])

  return <aside className="crystal preview" ref={card} data-kind={item.contentType} aria-label="プレビュー">
    <GlassPane/>
    <button className="close-preview" aria-label="プレビューを閉じる" onClick={collapse}><X size={16}/></button>
    <div className="preview-scroll scroll" key={item.id}>
      {item.contentType === 'Image' ? <>
        <img className="preview-image" alt="プレビュー" src={item.imageUrl || item.thumbnailUrl || undefined}/>
        <p className="caption">{item.imageWidth} × {item.imageHeight} px　{item.imageFormat?.toUpperCase()}</p>
        {item.ocrText && <section className="inset">
          <h2><ScanText size={15}/>OCR テキスト
            <button className="ml-auto" title="認識テキストをコピー" onClick={() => copy(item.ocrText)}><Copy size={15}/></button>
          </h2>
          <pre>{item.ocrText}</pre>
        </section>}
      </> : item.contentType === 'Url' ? <div className="inset link">
        <h2><Mark item={item}/>{item.urlTitle || 'URL'}</h2>
        <p>{item.urlDescription}</p><pre>{item.url ?? text}</pre>
        <Button icon={<ExternalLink/>} onClick={() => openLink(item)}>開く (R)</Button>
      </div> : item.contentType === 'Files' ? item.filePaths.map(p =>
        <div key={p} className="inset flex gap-2"><File className="shrink-0" size={16}/><pre>{p}</pre></div>) :
        <>{item.contentType === 'Color' && <div className="color-sample" style={{ backgroundColor:item.colorHex ?? text }}/>}
          <pre className={item.sourceApp === 'VS Code' ? 'code' : ''}>{text}</pre></>}
    </div>
    <footer>
      {item.contentType !== 'Files' && <Button title="編集 (E)" onClick={edit}>編集 <kbd>E</kbd></Button>}
      {text && <IconButton title="コピー" icon={Copy} onClick={() => copy(text)}/>}
      <IconButton title="貼り付け" icon={ClipboardPaste} onClick={paste}/>
      {item.sourceApp && <span className="source" title={item.sourceApp}>{item.sourceApp}</span>}
      <small>{relative(item.lastUsedAtUtc)}{item.charCount > 0 && ' · ' + item.charCount.toLocaleString() + '字'}</small>
    </footer>
  </aside>
}
