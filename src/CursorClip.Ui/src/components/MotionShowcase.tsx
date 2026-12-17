import { useEffect, useState } from 'react'
import { Sparkles } from 'lucide-react'
import { GlassTabs, setGlassMotionLevel, type GlassMotionLevel } from './liquid-glass'
import { Switch } from './liquid-glass/controls/Switch'
import { RangeSlider } from './liquid-glass/controls/RangeSlider'
import { Button, Choice, Surface } from './GlassUI'
import { GlassPane } from './Stage'

const meta: Record<GlassMotionLevel, { badge: string; title: string; sub: string; accent: string }> = {
  high: {
    badge: 'HIGH',
    title: '強（現在の既定）',
    sub: 'ぷるぷる弾力・引っ張り伸縮・フル演出',
    accent: '#0a84ff',
  },
  medium: {
    badge: 'MEDIUM',
    title: '中（バランス）',
    sub: 'ほどよい弾力・軽快なテンポ',
    accent: '#0ea5e9',
  },
  low: {
    badge: 'LOW',
    title: '弱（静か・高速）',
    sub: '揺れ最小・キレのある静かなガラス',
    accent: '#64748b',
  },
}

const tabOptions = [
  { value: 'general', label: '一般' },
  { value: 'retention', label: '保存' },
  { value: 'privacy', label: 'プライバシー' },
] as const

const ocrChoices = [
  ['WindowsOcr', 'Windows 標準（高速）'],
  ['RapidOcrOnnx', 'PP-OCRv6 ONNX（高精度）'],
] as const

export function MotionShowcase({ level }: { level: GlassMotionLevel }) {
  const [tab, setTab] = useState<'general' | 'retention' | 'privacy'>('general')
  const [hold, setHold] = useState(true)
  const [ms, setMs] = useState(450)
  const [ocr, setOcr] = useState<'WindowsOcr' | 'RapidOcrOnnx'>('WindowsOcr')
  const [stepLabel, setStepLabel] = useState('待機中')
  const [cursor, setCursor] = useState<{ x: number; y: number; down: boolean; visible: boolean }>({
    x: -100, y: -100, down: false, visible: false,
  })

  useEffect(() => {
    setGlassMotionLevel(level)
  }, [level])

  useEffect(() => {
    const onMove = (e: PointerEvent) => setCursor(c => ({ ...c, x: e.clientX, y: e.clientY, visible: true }))
    const onDown = (e: PointerEvent) => setCursor({ x: e.clientX, y: e.clientY, down: true, visible: true })
    const onUp = (e: PointerEvent) => setCursor({ x: e.clientX, y: e.clientY, down: false, visible: true })
    const onStep = (e: Event) => setStepLabel((e as CustomEvent<string>).detail || '')
    window.addEventListener('pointermove', onMove, true)
    window.addEventListener('pointerdown', onDown, true)
    window.addEventListener('pointerup', onUp, true)
    window.addEventListener('cursorclip:demoStep', onStep)
    return () => {
      window.removeEventListener('pointermove', onMove, true)
      window.removeEventListener('pointerdown', onDown, true)
      window.removeEventListener('pointerup', onUp, true)
      window.removeEventListener('cursorclip:demoStep', onStep)
    }
  }, [])

  const info = meta[level]

  return (
    <section
      className="crystal relative flex h-full w-full flex-col gap-3 p-4 select-none"
      style={{ borderRadius: 22 }}
    >
      <GlassPane />

      {/* Header */}
      <header className="flex items-center justify-between gap-2 px-1">
        <div>
          <div className="flex items-center gap-2">
            <span
              className="rounded-full px-2 py-0.5 text-[10px] font-bold tracking-wider text-white"
              style={{ background: info.accent }}
            >
              {info.badge}
            </span>
            <h1 className="text-[16px] font-bold tracking-tight text-[var(--foreground)]">{info.title}</h1>
          </div>
          <p className="mt-0.5 text-[11.5px] text-[var(--muted-foreground)]">{info.sub}</p>
        </div>
        <Sparkles size={16} style={{ color: info.accent }} />
      </header>

      {/* 1. GlassTabs */}
      <Surface className="flex flex-col gap-2 p-3">
        <div className="text-[11px] font-semibold text-[var(--muted-foreground)]">1. タブ移動（レンズスライド）</div>
        <div id="demo-tabs">
          <GlassTabs
            className="nav w-full"
            aria-label="デモタブ"
            options={tabOptions}
            value={tab}
            onValueChange={setTab}
            highlightClassName="lens"
          />
        </div>
      </Surface>

      {/* 2. GlassButton */}
      <Surface className="flex flex-col gap-2.5 p-3">
        <div className="text-[11px] font-semibold text-[var(--muted-foreground)]">2. ボタン（ホバー膨張・ドラッグ伸縮）</div>
        <div className="flex items-center gap-3 py-1">
          <Button id="demo-btn-primary" primary>設定を保存</Button>
          <Button id="demo-btn-clear">キャンセル</Button>
        </div>
      </Surface>

      {/* 3. GlassSelect */}
      <Surface className="flex flex-col gap-2 p-3">
        <div className="text-[11px] font-semibold text-[var(--muted-foreground)]">3. ドロップダウン（伸縮ポップアップ）</div>
        <div id="demo-select">
          <Choice label="OCR エンジン" value={ocr} choices={ocrChoices} onChange={setOcr} />
        </div>
      </Surface>

      {/* 4. Switch & 5. RangeSlider */}
      <Surface className="flex flex-col gap-3 p-3">
        <div className="text-[11px] font-semibold text-[var(--muted-foreground)]">4. トグル & 5. スライダー</div>
        <div id="demo-switch">
          <Switch label="修飾キーを離して貼り付け" checked={hold} onChange={setHold} />
        </div>
        <div id="demo-slider">
          <RangeSlider
            label="連打の判定時間 (ms)"
            min={200}
            max={1000}
            step={10}
            value={ms}
            onChange={setMs}
            size="sm"
          />
        </div>
      </Surface>

      {/* Current Step Caption */}
      <footer className="mt-auto flex items-center justify-between px-1 text-[11.5px] font-medium text-[var(--muted-foreground)]">
        <span>操作: <strong className="text-[var(--foreground)]">{stepLabel}</strong></span>
        <span className="font-mono text-[10.5px] opacity-75">Liquid Glass</span>
      </footer>

      {/* Synchronized pointer indicator */}
      {cursor.visible && (
        <div
          aria-hidden
          style={{
            position: 'fixed',
            left: cursor.x,
            top: cursor.y,
            width: cursor.down ? 24 : 18,
            height: cursor.down ? 24 : 18,
            borderRadius: '999px',
            transform: 'translate(-50%, -50%)',
            background: cursor.down ? 'rgba(10, 132, 255, 0.34)' : 'rgba(15, 23, 42, 0.14)',
            border: cursor.down ? '2.5px solid #0a84ff' : '2px solid rgba(15, 23, 42, 0.55)',
            boxShadow: '0 2px 8px rgba(15, 23, 42, 0.25)',
            pointerEvents: 'none',
            zIndex: 9999,
            transition: 'width 80ms ease, height 80ms ease, background 80ms ease',
          }}
        />
      )}
    </section>
  )
}
