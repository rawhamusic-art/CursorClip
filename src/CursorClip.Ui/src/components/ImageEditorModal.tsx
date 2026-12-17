import { useEffect, useLayoutEffect, useRef, useState, type PointerEvent } from 'react'
import { ArrowUpRight, Blend, Check, Crop, FileDown, Grid2x2, Highlighter, Image, PenTool, RotateCcw, Trash2, Type, Undo2, X } from 'lucide-react'
import { bridge, demo } from '@/bridge/hostBridge'
import { chartSource } from '@/bridge/demoImage'
import type { AnnotationToolKind, ClipboardItemDto, ImageAnnotationDto, ImageEditRequestDto, ImageExportFormat, ProcessedImagePreviewDto } from '@/bridge/types'
import { report, size, toast, useKeys, type Close } from '@/lib/ui'
import { GlassButtonGroup, GlassButtonGroupItem } from './liquid-glass'
import { RangeSlider } from './liquid-glass/controls/RangeSlider'
import { Checkbox } from './liquid-glass/controls/Checkbox'
import { Button, Choice, IconButton, Input, Studio, Surface } from './GlassUI'

type Tool = AnnotationToolKind | 'Crop'
type Region = NonNullable<ImageEditRequestDto['cropRect']>
type Point = { x: number; y: number }
type Stroke = { a: Point; b: Point; points?: Point[] }
type Edit = { crop: Region | null; annotations: ImageAnnotationDto[] }
type BaseImage = { source: CanvasImageSource; width: number; height: number }

const tools = [
  ['Pen', 'ペン', PenTool], ['Arrow', '矢印', ArrowUpRight], ['Text', 'テキスト', Type], ['Highlight', 'ハイライト', Highlighter],
  ['Mosaic', 'モザイク', Grid2x2], ['Blur', 'ぼかし', Blend], ['Crop', '切り抜き', Crop],
] as const
const inks = ['#FF5166', '#FFCD4A', '#40E3B3', '#38BDF8', '#B28DFF', '#FFFFFF']
const rectOf = ({ a, b }: Stroke): Region => ({
  x: Math.min(a.x, b.x), y: Math.min(a.y, b.y), width: Math.abs(a.x - b.x), height: Math.abs(a.y - b.y),
})
const formats = [['Png', 'PNG'], ['Jpeg', 'JPEG'], ['Webp', 'WebP']] as const

function renderLocalComposite(
  targetCanvas: HTMLCanvasElement,
  base: BaseImage,
  crop: Region | null,
  annotations: ImageAnnotationDto[],
  outWidth: number,
  outHeight: number,
) {
  // Stage 1: render base + annotations at full source resolution on reusable scratch canvas
  const work = document.createElement('canvas')
  work.width = base.width
  work.height = base.height
  const wctx = work.getContext('2d', { willReadFrequently: true })!
  wctx.drawImage(base.source, 0, 0, base.width, base.height)

  for (const ann of annotations) {
    const x = Math.max(0, Math.floor(Math.min(ann.startX, ann.endX)))
    const y = Math.max(0, Math.floor(Math.min(ann.startY, ann.endY)))
    const x2 = Math.min(base.width, Math.ceil(Math.max(ann.startX, ann.endX)))
    const y2 = Math.min(base.height, Math.ceil(Math.max(ann.startY, ann.endY)))
    const w = Math.max(0, x2 - x)
    const h = Math.max(0, y2 - y)

    if (ann.kind === 'Arrow') {
      const sw = Math.max(2, ann.strokeWidth || 6)
      const angle = Math.atan2(ann.endY - ann.startY, ann.endX - ann.startX)
      const head = Math.max(14, sw * 3.4)
      const lineEndX = ann.endX - Math.cos(angle) * (head * 0.65)
      const lineEndY = ann.endY - Math.sin(angle) * (head * 0.65)
      wctx.save()
      wctx.strokeStyle = ann.colorHex || '#FF5166'
      wctx.fillStyle = ann.colorHex || '#FF5166'
      wctx.lineWidth = sw
      wctx.lineCap = 'round'
      wctx.beginPath()
      wctx.moveTo(ann.startX, ann.startY)
      wctx.lineTo(lineEndX, lineEndY)
      wctx.stroke()
      wctx.beginPath()
      wctx.moveTo(ann.endX, ann.endY)
      wctx.lineTo(ann.endX - head * Math.cos(angle - 0.45), ann.endY - head * Math.sin(angle - 0.45))
      wctx.lineTo(ann.endX - head * Math.cos(angle + 0.45), ann.endY - head * Math.sin(angle + 0.45))
      wctx.closePath()
      wctx.fill()
      wctx.restore()
    } else if (ann.kind === 'Highlight' && w > 0 && h > 0) {
      wctx.save()
      wctx.globalAlpha = 0.4
      wctx.fillStyle = ann.colorHex || '#FFCD4A'
      wctx.fillRect(x, y, w, h)
      wctx.restore()
    } else if (ann.kind === 'Text' && ann.text) {
      const fs = Math.max(12, ann.fontSize || 28)
      wctx.save()
      wctx.font = `700 ${fs}px "Segoe UI", "Yu Gothic UI", sans-serif`
      wctx.textBaseline = 'top'
      wctx.lineJoin = 'round'
      wctx.lineWidth = Math.max(3, fs * 0.16)
      wctx.strokeStyle = 'rgba(15, 23, 42, 0.85)'
      wctx.strokeText(ann.text, ann.startX, ann.startY)
      wctx.fillStyle = ann.colorHex || '#FFFFFF'
      wctx.fillText(ann.text, ann.startX, ann.startY)
      wctx.restore()
    } else if (ann.kind === 'Mosaic' && w > 0 && h > 0) {
      const blk = Math.max(4, Math.round(ann.blockSize || 14))
      const imgData = wctx.getImageData(x, y, w, h)
      const data = imgData.data
      for (let by = 0; by < h; by += blk) {
        const bh = Math.min(blk, h - by)
        for (let bx = 0; bx < w; bx += blk) {
          const bw = Math.min(blk, w - bx)
          let r = 0, g = 0, b = 0, a = 0, count = 0
          for (let py = by; py < by + bh; py++) {
            for (let px = bx; px < bx + bw; px++) {
              const idx = (py * w + px) * 4
              r += data[idx]; g += data[idx + 1]; b += data[idx + 2]; a += data[idx + 3]; count++
            }
          }
          if (!count) continue
          const ar = (r / count) | 0, ag = (g / count) | 0, ab = (b / count) | 0, aa = (a / count) | 0
          for (let py = by; py < by + bh; py++) {
            for (let px = bx; px < bx + bw; px++) {
              const idx = (py * w + px) * 4
              data[idx] = ar; data[idx + 1] = ag; data[idx + 2] = ab; data[idx + 3] = aa
            }
          }
        }
      }
      wctx.putImageData(imgData, x, y)
    } else if (ann.kind === 'Blur' && w > 0 && h > 0) {
      const sigma = Math.max(2, ann.blurSigma || 8)
      const blurCanvas = document.createElement('canvas')
      blurCanvas.width = w
      blurCanvas.height = h
      const bctx = blurCanvas.getContext('2d')!
      bctx.filter = `blur(${sigma}px)`
      bctx.drawImage(work, x, y, w, h, 0, 0, w, h)
      wctx.save()
      wctx.beginPath()
      wctx.rect(x, y, w, h)
      wctx.clip()
      wctx.drawImage(blurCanvas, x, y)
      wctx.restore()
    } else if (ann.kind === 'Pen') {
      const sw = Math.max(2, ann.strokeWidth || 5)
      const pts = ann.points
      wctx.save()
      wctx.strokeStyle = ann.colorHex || '#FF5166'
      wctx.fillStyle = ann.colorHex || '#FF5166'
      wctx.lineWidth = sw
      wctx.lineCap = 'round'
      wctx.lineJoin = 'round'
      if (pts && pts.length >= 2) {
        wctx.beginPath()
        wctx.moveTo(pts[0].x, pts[0].y)
        for (let i = 1; i < pts.length - 1; i++) {
          const midX = (pts[i].x + pts[i + 1].x) * 0.5
          const midY = (pts[i].y + pts[i + 1].y) * 0.5
          wctx.quadraticCurveTo(pts[i].x, pts[i].y, midX, midY)
        }
        wctx.lineTo(pts[pts.length - 1].x, pts[pts.length - 1].y)
        wctx.stroke()
      } else if (pts && pts.length === 1) {
        wctx.beginPath()
        wctx.arc(pts[0].x, pts[0].y, sw * 0.5, 0, Math.PI * 2)
        wctx.fill()
      } else {
        wctx.beginPath()
        wctx.moveTo(ann.startX, ann.startY)
        wctx.lineTo(ann.endX, ann.endY)
        wctx.stroke()
      }
      wctx.restore()
    }
  }

  // Stage 2: crop & resize onto visible canvas immediately
  const sx = crop ? Math.max(0, Math.min(base.width - 1, Math.round(crop.x))) : 0
  const sy = crop ? Math.max(0, Math.min(base.height - 1, Math.round(crop.y))) : 0
  const sw = crop ? Math.max(1, Math.min(base.width - sx, Math.round(crop.width))) : base.width
  const sh = crop ? Math.max(1, Math.min(base.height - sy, Math.round(crop.height))) : base.height

  const finalW = Math.max(1, Math.round(outWidth || sw))
  const finalH = Math.max(1, Math.round(outHeight || sh))
  targetCanvas.width = finalW
  targetCanvas.height = finalH
  const tctx = targetCanvas.getContext('2d')!
  tctx.imageSmoothingEnabled = true
  tctx.imageSmoothingQuality = 'high'
  tctx.drawImage(work, sx, sy, sw, sh, 0, 0, finalW, finalH)
}

function Dimension({ label, value, onChange }: { label: string; value: number; onChange: (n: number) => void }) {
  const [draft, set] = useState(String(value))
  useEffect(() => set(String(value)), [value])
  return (
    <label className="field">
      {label}
      <Input
        aria-label={label}
        inputMode="numeric"
        value={draft}
        onValueChange={s => {
          if (!/^\d{0,5}$/.test(s)) return
          set(s)
          if (+s > 0 && +s <= 16384) onChange(+s)
        }}
        onBlur={() => set(String(value))}
      />
    </label>
  )
}

export function ImageEditorModal({ item, close }: { item: ClipboardItemDto; close: Close }) {
  const [tool, choose] = useState<Tool>('Arrow')
  const [ink, setInk] = useState(inks[0])
  const [edits, setEdits] = useState<Edit[]>([{ crop: null, annotations: [] }])
  const { crop, annotations } = edits.at(-1)!
  const [baseImg, setBaseImg] = useState<BaseImage>()
  const [estimate, setEstimate] = useState<ProcessedImagePreviewDto>()
  const [estimating, setEstimating] = useState(false)
  const [original, setOriginal] = useState({ width: item.imageWidth ?? 0, height: item.imageHeight ?? 0 })
  const [locked, lock] = useState(true)
  const [format, setFormat] = useState<ImageExportFormat>('Png')
  const [quality, setQuality] = useState(90)
  const [target, setTarget] = useState<{ width: number; height: number }>()
  const [drawing, setDrawing] = useState<Stroke>()
  const [pending, setPending] = useState<Point>()
  const [text, setText] = useState('')
  const [busy, setBusy] = useState(false)
  const [failed, setFailed] = useState(false)
  const [attempt, retry] = useState(0)

  const canvas = useRef<HTMLCanvasElement>(null)
  const loaded = !!baseImg
  const area = crop ?? { ...original, x: 0, y: 0 }
  const { width, height } = target ?? area
  const scale = area.width ? Math.round((width * 100) / area.width) : 100
  const source = item.imageUrl?.startsWith('data:') ? { sourceDataUrl: item.imageUrl } : { itemId: item.id }
  const request: ImageEditRequestDto = {
    cropRect: crop,
    annotations,
    format,
    quality,
    maintainAspectRatio: locked,
    targetWidth: target?.width,
    targetHeight: target?.height,
  }

  // 1. Load the original image ONCE so every stroke/annotation renders in 0ms locally.
  useLayoutEffect(() => {
    let active = true
    setFailed(false)
    const sample = demo && chartSource(item.imageUrl)
    if (sample) {
      setOriginal({ width: sample.preview.width, height: sample.preview.height })
      setBaseImg({ source: sample.canvas, width: sample.preview.width, height: sample.preview.height })
      setEstimate(sample.preview)
      return
    }

    async function loadBase() {
      try {
        const decodeUrl = async (url: string) => {
          const img = new window.Image()
          img.crossOrigin = 'anonymous'
          img.src = url
          await img.decode()
          return img
        }
        let img: HTMLImageElement | null = null
        if (item.imageUrl) {
          try { img = await decodeUrl(item.imageUrl) } catch { img = null }
        }
        if (!img) {
          const initial = await bridge.processImagePreview({
            ...source,
            request: { annotations: [], format: 'Png', quality: 100, maintainAspectRatio: true },
          })
          if (!active) return
          setEstimate(initial)
          img = await decodeUrl(initial.dataUrl)
        }
        if (!active) return
        setOriginal({ width: img.naturalWidth, height: img.naturalHeight })
        setBaseImg({ source: img, width: img.naturalWidth, height: img.naturalHeight })
      } catch (e) {
        if (active) {
          setFailed(true)
          report(e)
        }
      }
    }
    void loadBase()
    return () => { active = false }
  }, [item.id, item.imageUrl, attempt])

  // 2. INSTANT 0ms local canvas composite on every edit (arrow, mosaic, blur, highlight, text, crop, resize).
  useLayoutEffect(() => {
    if (!baseImg || !canvas.current) return
    const outW = target?.width ?? (crop ? crop.width : baseImg.width)
    const outH = target?.height ?? (crop ? crop.height : baseImg.height)
    renderLocalComposite(canvas.current, baseImg, crop, annotations, outW, outH)
  }, [baseImg, crop, annotations, target])

  // 3. Background non-blocking byte-size estimate (never blocks drawing or flashes the canvas).
  useEffect(() => {
    if (!baseImg) return
    let active = true
    setEstimating(true)
    const timer = setTimeout(() => {
      bridge.processImagePreview({ ...source, request }).then(result => {
        if (active) {
          setEstimate(result)
          setEstimating(false)
        }
      }).catch(() => {
        if (active) setEstimating(false)
      })
    }, 220)
    return () => { active = false; clearTimeout(timer) }
  }, [baseImg, edits, target, locked, format, quality])

  function push(change: Edit) {
    if (change.crop !== crop) setTarget(undefined)
    setEdits(old => [...old, change])
  }
  function undo() {
    if (edits.length < 2) return
    if (crop !== edits.at(-2)?.crop) setTarget(undefined)
    setEdits(edits.slice(0, -1))
  }
  function resize(w: number, h: number) {
    const nw = Math.max(1, Math.round(w)), nh = Math.max(1, Math.round(h))
    if (Math.max(nw, nh) <= 16384 && nw * nh <= 64_000_000) setTarget({ width: nw, height: nh })
    else toast('画像サイズを小さくしてください')
  }
  function submit(pasteImmediately: boolean) {
    if (busy || !loaded) return
    setBusy(true)
    bridge.call('image.commitEdit', { ...source, request, pasteImmediately }).then(() => {
      close()
      toast(pasteImmediately ? '貼り付けました' : 'コピーして保存しました')
    }).catch(report).finally(() => setBusy(false))
  }
  function addAnnotation(kind: AnnotationToolKind, a: Point, b: Point, label?: string, points?: Point[]) {
    const unit = Math.max(0.55, Math.min(area.width, area.height) / 800)
    push({
      crop,
      annotations: [
        ...annotations,
        {
          kind,
          startX: a.x,
          startY: a.y,
          endX: b.x,
          endY: b.y,
          points,
          colorHex: ink,
          strokeWidth: (kind === 'Pen' ? 5 : 6) * unit,
          text: label,
          fontSize: 34 * unit,
          blockSize: Math.round(19 * unit),
          blurSigma: 10 * unit,
        },
      ],
    })
  }
  function addText() {
    if (!pending || !text.trim()) return
    addAnnotation('Text', pending, pending, text)
    setPending(undefined)
    setText('')
  }
  useKeys(e => {
    if (pending) {
      if (e.key === 'Enter') { e.preventDefault(); addText() }
      return
    }
    if (e.ctrlKey && e.key === 'Enter') { e.preventDefault(); submit(true) }
    if (e.ctrlKey && e.key.toLowerCase() === 'z' && !(e.target instanceof HTMLInputElement)) { e.preventDefault(); undo() }
  })
  function toSource(e: PointerEvent<HTMLCanvasElement>) {
    const box = e.currentTarget.getBoundingClientRect()
    const axis = (t: number, n: number) => Math.round(Math.min(1, Math.max(0, t)) * n)
    return { x: area.x + axis((e.clientX - box.left) / box.width, area.width), y: area.y + axis((e.clientY - box.top) / box.height, area.height) }
  }
  function start(e: PointerEvent<HTMLCanvasElement>) {
    if (!loaded || pending || e.button !== 0 || !e.isPrimary) return
    e.currentTarget.setPointerCapture(e.pointerId)
    const a = toSource(e)
    setDrawing(tool === 'Pen' ? { a, b: a, points: [a] } : { a, b: a })
  }
  function finish(e: PointerEvent<HTMLCanvasElement>) {
    if (!drawing || !e.isPrimary) return
    const { a } = drawing, b = toSource(e)
    const pts = drawing.points ? [...drawing.points, b] : undefined
    setDrawing(undefined)
    const region = rectOf({ a, b })
    if (tool === 'Text') { setPending(a); return }
    if (tool === 'Pen') { addAnnotation('Pen', a, b, undefined, pts); return }
    if (tool === 'Arrow' ? !region.width && !region.height : !region.width || !region.height) return
    if (tool === 'Crop') push({ crop: region, annotations })
    else addAnnotation(tool, a, b)
  }

  const ratio = width && height ? width / height : 1
  const draft = drawing && rectOf(drawing)
  return (
    <Studio
      title="画像編集"
      icon={Image}
      className="image-studio"
      close={close}
      tools={
        <>
          <IconButton icon={Undo2} title="元に戻す (Ctrl+Z)" onClick={undo} disabled={edits.length < 2} />
          <IconButton icon={Trash2} title="注釈を消去" disabled={!annotations.length} onClick={() => push({ crop, annotations: [] })} />
          <Button icon={<RotateCcw />} iconPosition="start" disabled={!crop} onClick={() => push({ crop: null, annotations })}>切り抜きを解除</Button>
        </>
      }
      footer={
        <>
          <Button
            icon={<FileDown />}
            iconPosition="start"
            disabled={!loaded}
            onClick={() => {
              bridge.call('image.saveToFile', { ...source, request }).then(r => { if (r.savedPath) toast('保存しました　' + r.savedPath) }).catch(report)
            }}
          >
            ファイルへ保存…
          </Button>
          <Button className="ml-auto" onClick={() => submit(false)} disabled={busy || !loaded}>コピーして保存</Button>
          <Button primary onClick={() => submit(true)} disabled={busy || !loaded}>貼り付け (Ctrl+Enter)</Button>
        </>
      }
    >
      <div className="image-tools">
        <GlassButtonGroup aria-label="描画ツール" material="clear" tint={.24} size="sm">
          {tools.map(([id, label, Icon]) => (
            <GlassButtonGroupItem key={id} aria-pressed={tool === id} onClick={() => { choose(id); setPending(undefined) }}>
              <Icon />{label}
            </GlassButtonGroupItem>
          ))}
        </GlassButtonGroup>
        <div className="inks">
          {inks.map(c => (
            <button key={c} style={{ backgroundColor: c }} aria-label={c} aria-pressed={ink === c} onClick={() => setInk(c)} />
          ))}
        </div>
      </div>
      <div className="workbench">
        <div className="matte">
          <div className="artboard" style={{ width: `min(100cqw, ${100 * ratio}cqh)`, aspectRatio: ratio }}>
            <canvas
              ref={canvas}
              aria-label="編集キャンバス"
              onPointerDown={start}
              onPointerMove={e => {
                if (!drawing || !e.isPrimary) return
                const b = toSource(e)
                if (tool === 'Pen' && drawing.points) {
                  const prev = drawing.points[drawing.points.length - 1]
                  if (Math.hypot(b.x - prev.x, b.y - prev.y) < 1.5) return
                  setDrawing({ ...drawing, b, points: [...drawing.points, b] })
                } else {
                  setDrawing({ ...drawing, b })
                }
              }}
              onPointerCancel={() => setDrawing(undefined)}
              onPointerUp={finish}
            />
            {drawing && draft && (
              <svg className="stroke" viewBox={`${area.x} ${area.y} ${area.width} ${area.height}`} preserveAspectRatio="none">
                {tool === 'Pen' && drawing.points ? (
                  <polyline
                    points={drawing.points.map(p => `${p.x},${p.y}`).join(' ')}
                    fill="none"
                    stroke={ink}
                    strokeWidth={Math.max(3, 5 * Math.max(0.55, Math.min(area.width, area.height) / 800))}
                    strokeLinecap="round"
                    strokeLinejoin="round"
                  />
                ) : tool === 'Arrow' ? (
                  <line x1={drawing.a.x} y1={drawing.a.y} x2={drawing.b.x} y2={drawing.b.y} stroke={ink} strokeWidth={6} strokeLinecap="round" />
                ) : (
                  <rect {...draft} strokeWidth={2} strokeDasharray="8 4" stroke="#fff" fill={tool === 'Highlight' ? ink : '#c7f3ff'} fillOpacity=".36" />
                )}
              </svg>
            )}
          </div>
          {pending && (
            <div className="inline-text" onKeyDown={e => { if (e.key === 'Escape') { e.stopPropagation(); setPending(undefined) } }}>
              <Input autoFocus value={text} onValueChange={setText} placeholder="テキストを入力" className="w-52" aria-label="注釈" />
              <IconButton icon={Check} title="確定" onClick={addText} />
              <IconButton icon={X} title="中止" onClick={() => setPending(undefined)} />
            </div>
          )}
        </div>
        <Surface className="inspector">
          <h2>サイズ</h2>
          <div className="grid grid-cols-2 gap-2">
            <Dimension label="幅" value={width} onChange={w => resize(w, locked ? (w * area.height) / area.width : height)} />
            <Dimension label="高さ" value={height} onChange={h => resize(locked ? (h * area.width) / area.height : width, h)} />
          </div>
          <Checkbox size="sm" checked={locked} label="縦横比を維持" onChange={v => { lock(v); if (v) resize(width, (width * area.height) / area.width) }} />
          <RangeSlider
            label="拡大率 (%)"
            size="sm"
            min={25}
            max={100}
            value={Math.min(100, Math.max(25, scale))}
            onChange={v => resize((area.width * v) / 100, (area.height * v) / 100)}
          />
          <hr />
          <Choice label="書き出し形式" choices={formats} value={format} onChange={setFormat} />
          <RangeSlider label="品質" size="sm" min={10} max={100} value={quality} onChange={setQuality} />
          {failed ? (
            <Button onClick={() => retry(n => n + 1)}>再読み込み</Button>
          ) : (
            <span className="estimate" aria-busy={!loaded || estimating}>
              {loaded ? `${width} × ${height} px${estimate ? ` · ${size(estimate.byteLength)}` : ''}` : '読み込み中…'}
            </span>
          )}
        </Surface>
      </div>
    </Studio>
  )
}
