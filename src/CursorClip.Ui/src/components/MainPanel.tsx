import { useEffect, useRef, useState, type MouseEvent } from 'react'
import { ArrowDownLeft, ArrowUpRight, BookOpen, Clock3, Ellipsis, FileText, FolderClock, FolderCog,
  Moon, Pin, Pipette, ScanText, Search, Settings2, ShieldCheck, SlidersHorizontal, Sun, X } from 'lucide-react'
import type { Session } from '@/App'
import { bridge, demo, demoView, type Tab } from '@/bridge/hostBridge'
import type { AppSettingsDto, ClipboardContentType, ClipboardItemDto, MultiPasteMode, SnippetItemDto } from '@/bridge/types'
import { perform, relative, report, size, toast, useKeys, useLoad, type Close, type Modal } from '@/lib/ui'
import { placeholders } from '@/lib/templates'
import { GlassButtonGroup, GlassButtonGroupItem } from './liquid-glass'
import { GlassDropdownMenu, GlassDropdownMenuContent, GlassDropdownMenuItem, GlassDropdownMenuSeparator,
  GlassDropdownMenuTrigger } from './liquid-glass/glass-dropdown-menu'
import { GlassPane, useTheme } from './Stage'
import { RangeSlider } from './liquid-glass/controls/RangeSlider'
import { Button, Input, FolderDot } from './GlassUI'
import { HistoryRow, kinds, openLink, Preview } from './History'

type PanelProps = {
  session: Session; endHold: Close; temporary: boolean; setTemporary: (mode: boolean) => void
  expanded: boolean; expand: (next: boolean) => void; active: boolean; open: (view: Modal) => void
  edit: (item: ClipboardItemDto) => void; settings?: AppSettingsDto; version: number; refresh: Close
}
const tabs = [
  { value:'history', label:'履歴' },
  { value:'snippets', label:'スニペット' },
  { value:'files', label:'最近のファイル' },
] as const
const filters: Record<string,ClipboardContentType | null> = { a:null, t:'Text', i:'Image', u:'Url', c:'Color', f:'Files' }
const maxLength = 10000

export function MainPanel({ session, endHold, temporary, setTemporary, expanded, expand, active, open, edit, settings, version, refresh }: PanelProps) {
  const { theme, setTheme } = useTheme()
  const [tab, setTab] = useState<Tab>(session.tab)
  const [search, setSearch] = useState('')
  const [type, setType] = useState<ClipboardContentType | null>(null)
  const [drawer, showDrawer] = useState(false)
  const [pinned, setPinned] = useState(false)
  const [min, setMin] = useState(0)
  const [max, setMax] = useState(maxLength)
  const [chord, setChord] = useState(false)
  const [folder, setFolder] = useState<string | null>(null)
  const [selectedIds, select] = useState<string[]>([])
  const [cursor, point] = useState('')
  const [mode, setMode] = useState<MultiPasteMode>()
  const anchor = useRef('')
  const list = useRef<HTMLDivElement>(null)
  const searchRowRef = useRef<HTMLElement>(null)
  const focusedSession = useRef(0)
  const processed = useRef(0)
  const committed = useRef(false)
  const first = useRef(demoView === 'expanded' && !session.id)
  const history = tab === 'history'
  const snippets = tab === 'snippets'
  const filtered = !!type || min > 0 || max < maxLength
  const folders = useLoad(() => bridge.call('snippets.listFolders',{}), [active])
  useEffect(() => {
    if (active && folder && folders && !folders.some(f => f.id === folder)) setFolder(null)
  }, [folders,folder,active])

  // A keypress during debounce belongs to the new query, never the old rows still on screen.
  const queryKey = JSON.stringify([tab,search,type,pinned,min,max,folder,temporary])
  const queuedEnter = useRef<string | null>(null)
  const result = useLoad(async () => {
    if (history) {
      const rows = await bridge.call('history.query', { searchText:search, contentType:type,
        pinnedOnly:pinned, minChars:min || null, maxChars:max < maxLength ? max : null, limit:200 })
      return { tab, rows, queryKey }
    }
    if (snippets) {
      const entries = await bridge.call('snippets.list',{ folderId:folder, searchText:search })
      return { tab, entries, queryKey }
    }
    return { tab, queryKey, files:await bridge.call('recentFiles.list',{ searchFilter:search, maxCount:100 }) }
  }, [tab,search,type,pinned,min,max,folder,temporary,version], search || (history && (min || max < maxLength)) ? 125 : 0)
  const ready = result?.queryKey === queryKey
  const rows = ready ? result.rows ?? [] : []
  const entries = ready ? result.entries ?? [] : []
  const files = ready ? result.files ?? [] : []
  const ids = history ? rows.map(i => i.id) : snippets ? entries.map(i => i.id) : files.map(i => i.fullPath)
  const current = ids.includes(cursor) ? cursor : first.current && history ? rows.find(i => i.contentType === 'Image')?.id ?? ids[0] : ids[0]
  const selected = selectedIds.filter(id => ids.includes(id))
  if (!selected.length && current) selected.push(current)
  const chosen = rows.filter(i => selected.includes(i.id))
  const row = rows.find(i => i.id === current)
  const multi = chosen.length > 1
  const canJoin = !chosen.some(i => i.contentType === 'Image' || i.contentType === 'Files')
  const pasteMode = canJoin ? mode ?? settings?.multiPasteMode ?? 'JoinWithNewLine' : 'SequentialPaste'

  function choose(id: string, event?: MouseEvent | KeyboardEvent) {
    first.current = false
    point(id)
    if (history && event?.shiftKey) {
      const from = Math.max(0,ids.indexOf(anchor.current || current))
      const to = ids.indexOf(id)
      select(ids.slice(Math.min(from,to), Math.max(from,to)+1))
    } else if (history && event?.ctrlKey) {
      const next = selected.includes(id) ? selected.filter(x => x!==id) : [...selected,id]
      select(next)
      anchor.current = next.at(-1) ?? id
      point(anchor.current)
    } else {
      select(id ? [id] : [])
      anchor.current = id
    }
  }
  function switchTab(next: Tab, folderId: string | null = null, pinnedOnly = false) {
    focusedSession.current = session.id
    list.current?.focus({ preventScroll:true })
    if (tab === next && folder === folderId && pinned === pinnedOnly) return
    setFolder(folderId)
    setPinned(pinnedOnly)
    endHold()
    setTab(next)
    expand(false)
    setSearch('')
    setChord(false)
    choose('')
  }
  function move(id: string, delta: number) {
    return ids[Math.max(0,Math.min(ids.length-1,ids.indexOf(id)+delta))]
  }
  useEffect(() => {
    if (!active) return
    list.current?.children[ids.indexOf(current)]?.scrollIntoView({ block:'nearest' })
  },[current,active,drawer,result,multi])
  useEffect(() => {
    if (!chord) return
    const timer = setTimeout(() => setChord(false),2100)
    return () => clearTimeout(timer)
  },[chord])

  async function useSnippet(s: SnippetItemDto) {
    choose(s.id)
    if (s.contentType !== 'Image') {
      const fields = await bridge.call('snippets.extractPlaceholders',{ template:s.textContent })
      if (fields.some(f => !f.isBuiltIn)) return open({ kind:'template', snippet:s, fields })
      const { rendered } = await bridge.call('snippets.renderTemplate',{ template:s.textContent, values:{} })
      return perform(bridge.call('snippets.paste',{ id:s.id, renderedText:rendered }))
    }
    return perform(bridge.call('snippets.paste',{ id:s.id }))
  }
  function paste(id = current) {
    if (!id) return
    if (snippets) return void useSnippet(entries.find(s => s.id === id)!).catch(report)
    if (!history) {
      choose(id)
      return void perform(bridge.call('recentFiles.paste',{ fullPaths:[id] }))
    }
    if (multi) return void perform(bridge.call('history.pasteMultiple',{ ids:chosen.map(i => i.id), mode:pasteMode, separator:settings?.multiPasteSeparator }))
    void perform(bridge.call('history.paste',{ id }))
  }
  useEffect(() => {
    if (!active || queuedEnter.current !== queryKey) queuedEnter.current = null
    else if (ready) {
      queuedEnter.current = null
      paste()
    }
  },[active,queryKey,result])
  useEffect(() => {
    if (!session.hold || !ready || committed.current || !active) return
    // Hold steps can arrive before the first query finishes.
    const pending = session.steps.slice(processed.current)
    processed.current = session.steps.length
    const id = pending.reduce(move,current)
    if (pending.length && id) choose(id)
    if (session.commit) {
      committed.current = true
      endHold()
      if (id) paste(id)
      else bridge.call('window.hide',{}).catch(report)
    }
  },[session,result,active,ready])

  useEffect(() => {
    if (!active || session.hold || session.id === 0 || focusedSession.current === session.id) return
    focusedSession.current = session.id
    const id = window.requestAnimationFrame(() => {
      searchRowRef.current?.querySelector<HTMLInputElement>('input')?.focus({ preventScroll: true })
    })
    return () => window.cancelAnimationFrame(id)
  }, [session.id, active, session.hold])

  const pin = (i: ClipboardItemDto) => perform(bridge.call('history.pin',{ id:i.id, isPinned:!i.isPinned }), i.isPinned ? 'ピンを外しました' : 'ピン留めしました',refresh)
  const remove = (ids: string[]) => bridge.call('history.delete',{ ids }).then(({ deleted }) => {
    choose(''); refresh(); toast(deleted+' 件削除しました')
  }).catch(report)
  const toggleTemp = () => bridge.call('history.setTempMode',{ enabled:!temporary }).then(({ enabled }) => {
    switchTab('history'); choose(''); setTemporary(enabled); refresh()
  }).catch(report)
  const scan = () => bridge.call('overlay.screenOcr',{}).then(result => {
    if (result) { refresh(); open({ kind:'text', text:result.text }) }
  }).catch(report)
  const pick = () => bridge.call('overlay.eyedropper',{}).then(color => {
    if (color) open({ kind:'color', color })
  }).catch(report)
  function filter(next: ClipboardContentType | null) {
    setType(next); choose(''); setChord(false); showDrawer(!!next || min > 0 || max < maxLength)
    list.current?.focus({ preventScroll:true })
  }
  useKeys(e => {
    if (!active || e.metaKey) return
    if (e.key !== 'Enter') queuedEnter.current = null
    const key = e.key.toLowerCase()
    const target = e.target as HTMLElement
    const typing = target.matches('input:not([type="radio"],[type="range"]),textarea')
    const control = target.closest('button,[role="radio"],[role="slider"]')
    if (chord && Object.hasOwn(filters,key)) filter(filters[key])
    else if (e.ctrlKey && key === 'f') {
      const box = searchRowRef.current?.querySelector<HTMLInputElement>('input')
      box?.focus({ preventScroll: true })
      box?.select()
    }
    else if (e.ctrlKey && ['1','2','3'].includes(key)) switchTab(tabs[Number(key)-1].value)
    else if (history && (e.altKey || e.ctrlKey) && key === 't') { setChord(true); showDrawer(true) }
    else if (history && key === ' ' && (e.ctrlKey || (!typing || !search) && !control)) expand(!expanded)
    else if (e.ctrlKey || target.matches('input[type=range]')) return
    else if (key === 'arrowdown' || key === 'arrowup') {
      if (control) list.current?.focus({preventScroll:true})
      if (ids.length) choose(move(current,key === 'arrowdown' ? 1 : -1),e)
    } else if (key === 'enter' && !control) {
      if (!e.repeat && ready) paste()
      else if (!e.repeat) queuedEnter.current = queryKey
    }
    else if (typing && !e.altKey) return
    else if (key === 's') scan()
    else if (key === 'c') pick()
    else if (key === 'p' && row) pin(row)
    else if (key === 'e' && row) edit(row)
    else if (key === 'r' && row?.contentType === 'Url') openLink(row)
    else if (key === 'delete' && row && !e.repeat) remove(selected)
    else return
    e.preventDefault()
  })

  if (!active) return null
  return <div className={'panel ' + (expanded ? 'expanded' : '')}>
    <section className="crystal rail">
      <GlassPane/>
      <header className="search-row" ref={searchRowRef}>
        <Input className="search w-full min-w-0 flex-1" start={<Search/>} aria-label="検索"
          placeholder={history ? '検索...' : snippets ? 'スニペットを検索' : 'ファイルを検索'}
          value={search} onValueChange={s => { setSearch(s); choose('') }}
          end={<>
            {search && <button aria-label="クリア" onClick={() => { setSearch(''); choose('') }}><X/></button>}
            {history && <button aria-label="フィルター" title="フィルター (Alt+T)" aria-expanded={drawer}
              aria-pressed={filtered} onClick={() => { showDrawer(!drawer); setChord(false) }}><SlidersHorizontal/></button>}
          </>}/>
        <GlassDropdownMenu tempo="quick">
          <GlassButtonGroup aria-label="ツール" material="clear" size="sm" className="tools">
            <GlassDropdownMenuTrigger asChild>
              <GlassButtonGroupItem title="クイックメニュー" aria-label="クイックメニュー"><Ellipsis/></GlassButtonGroupItem>
            </GlassDropdownMenuTrigger>
            {history && <GlassButtonGroupItem title="プレビュー (Space)" aria-label="プレビュー" aria-pressed={expanded}
              onClick={() => { expand(!expanded); list.current?.focus({ preventScroll:true }) }}>
              {expanded ? <ArrowDownLeft/> : <ArrowUpRight/>}
            </GlassButtonGroupItem>}
            {snippets && <GlassButtonGroupItem title="スニペット管理" aria-label="スニペット管理" onClick={() => open({kind:'snippets'})}>
              <FolderCog/>
            </GlassButtonGroupItem>}
          </GlassButtonGroup>
          <GlassDropdownMenuContent className="quick-menu" align="end">
            <GlassDropdownMenuItem onSelect={scan}><ScanText/>画面 OCR<kbd>S</kbd></GlassDropdownMenuItem>
            <GlassDropdownMenuItem onSelect={pick}><Pipette/>スポイト<kbd>C</kbd></GlassDropdownMenuItem>
            <GlassDropdownMenuItem onSelect={toggleTemp}><ShieldCheck/>一時履歴モード{temporary && 'を解除'}</GlassDropdownMenuItem>
            <GlassDropdownMenuSeparator/>
            <GlassDropdownMenuItem onSelect={() => switchTab('snippets')}><BookOpen/>すべてのスニペット<kbd>Ctrl 2</kbd></GlassDropdownMenuItem>
            <GlassDropdownMenuItem onSelect={() => open({kind:'snippets'})}><FolderCog/>スニペット管理</GlassDropdownMenuItem>
            <GlassDropdownMenuSeparator/>
            <GlassDropdownMenuItem onSelect={() => setTheme(theme === 'light' ? 'dark' : 'light')}>
              {theme === 'light' ? <><Moon/>ダークに切り替え</> : <><Sun/>ライトに切り替え</>}
            </GlassDropdownMenuItem>
            <GlassDropdownMenuItem onSelect={() => open({kind:'settings'})}><Settings2/>設定</GlassDropdownMenuItem>
          </GlassDropdownMenuContent>
        </GlassDropdownMenu>
      </header>
      <nav className="categories" aria-label="表示">
        <div className="shortcuts">
          <button title="履歴 (Ctrl+1)" aria-label="履歴" aria-pressed={history && !pinned} onClick={() => switchTab('history')}><Clock3/></button>
          <button title="ピン" aria-label="ピン" aria-pressed={pinned} onClick={() => switchTab('history',null,true)}><Pin/></button>
          <button title="最近のファイル (Ctrl+3)" aria-label="最近のファイル" aria-pressed={tab === 'files'} onClick={() => switchTab('files')}><FolderClock/></button>
        </div>
        <div className="folders" onWheel={e => { if (!e.deltaX) e.currentTarget.scrollLeft += e.deltaY }}>
          {folders?.map((f,i) => <button key={f.id} title={f.name} aria-pressed={snippets && folder === f.id}
            onClick={e => {
              e.currentTarget.scrollIntoView({ block:'nearest',inline:'nearest' })
              switchTab('snippets',f.id)
            }}><FolderDot index={i}/><span className="truncate">{f.name}</span></button>)}
          <button title="すべてのスニペット (Ctrl+2)" aria-label="すべてのスニペット" aria-pressed={snippets && !folder}
            onClick={() => switchTab('snippets')}><BookOpen/></button>
        </div>
      </nav>
      {history && drawer && <div className="filters">
        <div className="pills">
          {Object.entries(filters).map(([key,value]) => <button key={key} title={'Alt+T → '+key.toUpperCase()}
            aria-pressed={type === value} onClick={() => filter(value)}>
            {chord && <kbd>{key.toUpperCase()}</kbd>}{value ? kinds[value].label : 'すべて'}
          </button>)}
        </div>
        <div className="range">
          <RangeSlider size="sm" label="最小文字数" min={0} max={maxLength} value={min} onChange={n => {setMin(n);setMax(Math.max(n,max));choose('')}}/>
          <RangeSlider size="sm" label={max === maxLength ? '最大・制限なし' : '最大文字数'} min={0} max={maxLength} value={max} onChange={n => {setMax(n);setMin(Math.min(n,min));choose('')}}/>
        </div>
        {filtered && <button className="reset" onClick={() => { setMin(0); setMax(maxLength); filter(null); showDrawer(false) }}>絞り込みを解除</button>}
      </div>}
      <div className="entries scroll" role="listbox" aria-label={pinned ? 'ピン' : tabs.find(t => t.value === tab)!.label}
        aria-multiselectable={history} tabIndex={0} ref={list} onMouseDown={e => { if (!(e.target as Element).closest('button')) list.current?.focus({preventScroll:true}) }}>
        {rows.map(i => <HistoryRow key={i.id} item={i} selected={selected.includes(i.id)} hold={session.hold}
          order={multi ? chosen.indexOf(i)+1 : 0}
          choose={e => choose(i.id,e)} paste={() => paste(i.id)} pin={() => pin(i)} edit={() => edit(i)} remove={() => remove([i.id])}/>)}
        {entries.map(s => <div key={s.id} className="tile" role="option" aria-selected={current === s.id} onClick={() => paste(s.id)}>
          {s.imageUrl ? <img className="thumb" src={s.imageUrl} alt=""/> : <span className="mark"><BookOpen/></span>}
          <div className="tile-title">{s.title}</div>
          <small>{s.shortcutAlias || placeholders(s.textContent)[0]?.name}</small>
        </div>)}
        {files.map(f => <div key={f.fullPath} className="tile" role="option" aria-selected={current === f.fullPath} title={f.fullPath}
          onClick={() => paste(f.fullPath)} draggable onDragStart={e => {
            if (demo) e.dataTransfer.setData('text/plain',f.fullPath)
            else e.preventDefault()
            bridge.call('recentFiles.startDrag',{ fullPaths:[f.fullPath] }).catch(report)
          }}>
          <span className="mark">{f.isDirectory ? <FolderClock/> : <FileText/>}</span>
          <div className="tile-title">{f.fileName}</div>
          <small>{size(f.sizeBytes)} · {relative(f.lastWriteTimeUtc)}</small>
        </div>)}
        {!ids.length && ready && <div className="empty"><Search size={25}/>
          {search || filtered && history ? '一致する項目がありません' : history && temporary ? 'このモードでコピーした内容が表示されます' :
            tab === 'files' ? '設定で監視フォルダを追加できます' : '表示する項目がありません'}</div>}
      </div>
      {multi ? <div className="floating multi">
        <button onClick={() => paste()}>{chosen.length} 件まとめて貼り付け</button>
        <Button disabled={!canJoin} onClick={() => setMode(pasteMode === 'SequentialPaste' ? 'JoinWithNewLine' : 'SequentialPaste')}>
          {pasteMode === 'JoinWithNewLine' ? '改行結合' : '連続貼り付け'}
        </Button>
      </div> : session.hold ? <div className="floating hold">離して貼り付け</div> :
        temporary && <div className="floating temporary"><ShieldCheck size={15}/>一時履歴モード中<Button onClick={toggleTemp}>解除</Button></div>}
    </section>
    {expanded && (row ? <Preview item={row} list={list} index={ids.indexOf(current)} collapse={() => expand(false)} edit={() => edit(row)} paste={() => paste()}/> :
      <div className="crystal preview empty"><GlassPane/>プレビューする項目がありません</div>)}
  </div>
}
