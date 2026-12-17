import { useEffect, useRef, useState } from 'react'
import { ClipboardList } from 'lucide-react'
import { bridge, demo, demoView, type Push, type Tab } from './bridge/hostBridge'
import type { AppSettingsDto, ClipboardItemDto } from './bridge/types'
import { report, useKeys, type Modal } from './lib/ui'
import { applyGlassMotion, Stage } from './components/Stage'
import { Button } from './components/GlassUI'
import { MainPanel } from './components/MainPanel'
import { TextEditorModal } from './components/TextEditorModal'
import { ImageEditorModal } from './components/ImageEditorModal'
import { ColorEditorModal } from './components/ColorEditorModal'
import { TemplateFillModal } from './components/TemplateFillModal'
import { SettingsModal } from './components/SettingsModal'
import { SnippetManagerModal } from './components/SnippetManagerModal'
import { MotionShowcase } from './components/MotionShowcase'
import type { GlassMotionLevel } from './components/liquid-glass'

const sizes = { image: [900,640], settings: [740,580], snippets: [840,580], text: [540,400], color: [520,500], template: [520,480] }
export type Session = { id: number; tab: Tab; hold: boolean; steps: number[]; commit: boolean }
const initial: Session = { id: 0, tab: 'history', hold: false, steps: [], commit: false }

function Notices() {
  const [message, set] = useState('')
  useEffect(() => {
    let timeout: number
    function show(event: Event) {
      set((event as CustomEvent<string>).detail)
      clearTimeout(timeout)
      timeout = window.setTimeout(() => set(''), 2100)
    }
    window.addEventListener('cursorclip:notice',show)
    return () => { clearTimeout(timeout); window.removeEventListener('cursorclip:notice',show) }
  },[])
  return message ? <div className="notice" role="status">{message}</div> : null
}

export function App() {
  if (demoView === 'motion') {
    const raw = new URLSearchParams(location.search).get('motion')
    const level: GlassMotionLevel = raw === 'low' || raw === 'medium' ? raw : 'high'
    return <Stage width={400} height={600}><MotionShowcase level={level} /></Stage>
  }
  const [modal, setModal] = useState<Modal | null>(demoView === 'settings' || demoView === 'snippets' ? { kind: demoView } : null)
  const [session, setSession] = useState(initial)
  const [temporary, setTemporary] = useState(false)
  const [expanded, expand] = useState(demoView === 'expanded')
  const [settings, setSettings] = useState<AppSettingsDto>()
  const [version, setVersion] = useState(0)
  const [hidden, hide] = useState(false)
  const started = useRef(false)
  const [width,height] = modal ? sizes[modal.kind] : [expanded ? 720 : 360,520]
  const refresh = () => setVersion(n => n+1)
  const endHold = () => setSession(s => s.hold ? { ...s, hold:false, commit:false } : s)
  function open(view: Modal | null) {
    endHold()
    setModal(view)
    hide(false)
  }
  const close = () => { open(null); refresh() }
  async function edit(item: ClipboardItemDto) {
    if (item.contentType === 'Image') open({ kind:'image', item })
    else if (item.contentType === 'Color') {
      const color = await bridge.call('color.convert', { hex: item.colorHex || item.textContent })
      open({ kind:'color', color })
    } else if (item.contentType !== 'Files') open({ kind:'text', text: item.textContent })
  }

  useEffect(() => {
    if (settings?.glassAnimationIntensity) {
      applyGlassMotion(settings.glassAnimationIntensity, true)
    }
  }, [settings?.glassAnimationIntensity])
  const lastSize = useRef('')
  useEffect(() => {
    const key = width + 'x' + height
    if (lastSize.current !== key) {
      lastSize.current = key
      bridge.resizeWindow(width,height).catch(report)
    }
  },[width,height])
  useEffect(() => {
    let current = true, gotMode = false, gotSettings = false
    const unsubscribe = bridge.subscribe((push: Push) => {
      switch (push.event) {
        case 'panel:show': {
          const p = push.payload
          gotMode = true
          setTemporary(p.isTemporaryMode)
          setSession(s => ({ ...initial, id:s.id+1, tab:p.initialTab ?? 'history', hold:p.fromHoldSession }))
          setModal(p.openModal ? { kind:p.openModal } : null)
          expand(false)
          hide(false)
          break
        }
        case 'panel:holdStep': {
          const delta = push.payload.delta
          setSession(s => ({ ...s, hold: true, steps: [...s.steps, delta] }))
          break
        }
        case 'panel:holdCommit':
          setSession(s => ({ ...s, hold: true, commit: true }))
          break
        case 'panel:holdCancel':
          setSession(s => s.hold ? { ...s, hold: false, commit: false } : s)
          break
        case 'panel:openInstantEdit':
          edit(push.payload.item).catch(report)
          break
        case 'panel:openView': {
          const view = push.payload.view
          if (view === 'history') setSession(s => ({ ...initial, id:s.id+1 }))
          open(view === 'history' ? null : { kind:view })
          break
        }
        case 'history:updated':
        case 'recentFiles:changed':
          refresh()
          break
        case 'tempMode:changed':
          gotMode = true
          setTemporary(push.payload.enabled)
          refresh()
          break
        case 'settings:changed':
          gotSettings = true
          setSettings(push.payload)
          refresh()
      }
    })
    bridge.call('settings.get',{}).then(s => { if (current && !gotSettings) setSettings(s) }).catch(report)
    bridge.call('history.stats',{}).then(s => { if (current && !gotMode) setTemporary(s.isTemporaryModeActive) }).catch(report)
    return () => { current = false; unsubscribe() }
  },[])
  useEffect(() => {
    if (started.current) return
    started.current = true
    if (demoView === 'image-editor' || demoView === 'color-editor' || demoView === 'text-editor') {
      const contentType = demoView === 'image-editor' ? 'Image' : demoView === 'color-editor' ? 'Color' : 'Text'
      bridge.call('history.query',{ contentType, limit:1 })
        .then(([item]) => edit(item)).catch(report)
    }
    if (demoView === 'template') bridge.call('snippets.list',{}).then(async ([snippet]) => {
      const fields = await bridge.call('snippets.extractPlaceholders',{ template:snippet.textContent })
      open({ kind:'template', snippet, fields })
    }).catch(report)
  },[])
  useKeys(e => {
    if (e.key !== 'Escape' || e.repeat) return
    e.preventDefault()
    if (modal) close()
    else {
      endHold()
      if (demo) hide(!hidden)
      bridge.call('window.hide',{}).catch(report)
    }
  })
  return <Stage width={width} height={height}>
    {hidden ? <div className="grid h-full place-items-center">
      <Button icon={<ClipboardList/>} onClick={() => hide(false)}>CursorClip を開く</Button>
    </div> : <MainPanel key={session.id} session={session} endHold={endHold} temporary={temporary} setTemporary={setTemporary}
      expanded={expanded} expand={expand} active={!modal} open={open} edit={item => edit(item).catch(report)}
      settings={settings} version={version} refresh={refresh} />}
    {modal?.kind === 'text' && <TextEditorModal text={modal.text} close={close}/>}
    {modal?.kind === 'image' && <ImageEditorModal key={modal.item.id} item={modal.item} close={close}/>}
    {modal?.kind === 'color' && <ColorEditorModal color={modal.color} close={close}/>}
    {modal?.kind === 'template' && <TemplateFillModal snippet={modal.snippet} fields={modal.fields} close={close}/>}
    {modal?.kind === 'settings' && settings && <SettingsModal settings={settings} saved={setSettings} close={close} refresh={refresh}/>}
    {modal?.kind === 'snippets' && <SnippetManagerModal close={close}/>}
    <Notices/>
  </Stage>
}
