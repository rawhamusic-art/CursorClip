import { useRef, useState, type PointerEvent } from 'react'
import { ClipboardPaste, Copy, Palette } from 'lucide-react'
import { bridge, type ColorInput } from '@/bridge/hostBridge'
import type { ColorConversionsDto } from '@/bridge/types'
import { copy, pasteText, report, type Close } from '@/lib/ui'
import { RangeSlider } from './liquid-glass/controls/RangeSlider'
import { Input, Studio } from './GlassUI'

const channels = [
  ['r',255,'#ff5266'],['g',255,'#15ba86'],['b',255,'#0a84ff'],
  ['h',360,'#9560ed'],['s',100,'#12b5c7'],['l',100,'#8395a9'],
] as const
type Hsl = Pick<ColorConversionsDto,'h'|'s'|'l'>
const clamp = (n:number) => Math.min(1,Math.max(0,n))

function spectrum({ h,s,l }: Hsl) {
  const v = l + s * Math.min(l,1-l)
  return { h, s:v ? 2*(1-l/v) : 0, v }
}

export function ColorEditorModal({ color, close }: { color: ColorConversionsDto; close: Close }) {
  const [value, set] = useState(color)
  const [hex, setHex] = useState(color.hex)
  const [hsl, setHsl] = useState<Hsl>({ h:color.h, s:color.s, l:color.l })
  const [picker, setPicker] = useState(() => spectrum(color))
  const sequence = useRef(0)
  function change(input: ColorInput) {
    const step = ++sequence.current
    bridge.call('color.convert', input).then(next => {
      if (step !== sequence.current) return
      set(next)
      if (!input.hex) setHex(next.hex)
      if (input.h == null) {
        const hsl = { h:next.s ? next.h : picker.h, s:next.s, l:next.l }
        setHsl(hsl)
        setPicker(spectrum(hsl))
      }
    }).catch(report)
  }
  // Keep the hue and cursor even at black, where conversion through RGB loses both.
  function pick(h:number, s:number, v:number) {
    const l = v * (1 - s/2)
    const next = { h, s:l && l < 1 ? clamp((v-l)/Math.min(l,1-l)) : 0, l }
    setPicker({ h,s,v })
    setHsl(next)
    change({ ...next,a:value.a })
  }
  function drag(e:PointerEvent<HTMLDivElement>) {
    const rect = e.currentTarget.getBoundingClientRect()
    pick(picker.h,clamp((e.clientX-rect.left)/rect.width),clamp(1-(e.clientY-rect.top)/rect.height))
  }
  const valid = /^#?(?:[\da-f]{3,4}|[\da-f]{6}|[\da-f]{8})$/i.test(hex)
  return <Studio title="カラー編集" icon={Palette} close={close} className="colors" tools={<>
    <span className="current-color" style={{ backgroundColor:value.hex }}/>
    <Input aria-label="HEX" className="w-28" value={hex} inputClassName="text-center font-mono" aria-invalid={!valid}
      onValueChange={next => {
        setHex(next)
        ++sequence.current
        const digits = next.replace(/^#/,'')
        if (/^(?:[\da-f]{3,4}|[\da-f]{6}|[\da-f]{8})$/i.test(digits)) change({ hex:'#'+digits })
      }} onBlur={() => setHex(value.hex)}/>
  </>}>
    <div className="formats">
      {(['hex','rgb','hsl','oklch'] as const).map(key => <div className="format" key={key}>
        <code>{value[key]}</code>
        <button title={key.toUpperCase()+' をコピー'} onClick={() => copy(value[key])}><Copy/></button>
        <button title={key.toUpperCase()+' を貼り付け'} onClick={() => pasteText(value[key],close)}><ClipboardPaste/></button>
      </div>)}
    </div>
    <div className="picker">
      <div className="spectrum" style={{ backgroundColor:`hsl(${picker.h} 100% 50%)` }}
        tabIndex={0} role="group" aria-label="彩度と明度" aria-description="左右で彩度、上下で明度を調整"
        onKeyDown={e => {
          const step = e.shiftKey ? .1 : .01
          const dx = e.key === 'ArrowLeft' ? -step : e.key === 'ArrowRight' ? step : 0
          const dy = e.key === 'ArrowDown' ? -step : e.key === 'ArrowUp' ? step : 0
          if (!dx && !dy) return
          e.preventDefault()
          pick(picker.h,clamp(picker.s + dx),clamp(picker.v + dy))
        }}
        onPointerDown={e => {
          if (!e.isPrimary || e.button !== 0) return
          e.currentTarget.setPointerCapture(e.pointerId)
          drag(e)
        }}
        onPointerMove={e => { if (e.currentTarget.hasPointerCapture(e.pointerId)) drag(e) }}>
        <span style={{ left:100*picker.s+'%', top:100*(1-picker.v)+'%', backgroundColor:value.hex }}/>
      </div>
      <input className="hue" type="range" min={0} max={360} aria-label="色相" value={Math.round(picker.h)}
        onChange={e => pick(e.target.valueAsNumber,picker.s,picker.v)}/>
    </div>
    <div className="channel-grid">
      {channels.map(([key,max,accent]) => <RangeSlider key={key} label={key.toUpperCase()} size="sm" max={max} color={accent}
        value={key === 'h' ? Math.round(hsl.h) : key === 's' || key === 'l' ? Math.round(hsl[key]*100) : value[key]}
        onChange={n => {
          const { r,g,b,a } = value
          if (key === 'r' || key === 'g' || key === 'b') change({r,g,b,a,[key]:n})
          else if (key === 'h') pick(n,picker.s,picker.v)
          else {
            const next = { ...hsl, [key]:n/100 }
            setHsl(next)
            setPicker(spectrum(next))
            change({ ...next,a })
          }
        }}/>)}
    </div>
  </Studio>
}
