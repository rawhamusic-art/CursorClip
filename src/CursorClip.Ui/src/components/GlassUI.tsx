import type { ReactNode } from 'react'
import { Download, Upload, X, type LucideIcon } from 'lucide-react'
import { GlassButton, GlassCard, type GlassButtonProps, type GlassCardProps } from './liquid-glass'
import { GlassInput, type GlassInputProps } from './liquid-glass/glass-input'
import { GlassSelect } from './liquid-glass/glass-select'
import { bridge } from '@/bridge/hostBridge'
import { report, toast, type Close } from '@/lib/ui'
import { GlassPane } from './Stage'

const optics = { saturation: 1.02, bendMode: 'bezel', bendDepth: .09, refraction: 1.5,
  dispersion: .18, light: .48, rimShine: .52, borderColor: '#ffffff', borderAlpha: .85,
  outlineAlpha: .08, shadow: .12, dark: { tintColor:'#29384a', borderAlpha:.18 } } as const

const dots = ['#ff9d24','#9c72ff','#10b981','#0a84ff','#f05e87']
export function FolderDot({ index }: { index: number }) {
  return <span className="folder-dot" style={{ backgroundColor:dots[index % dots.length] }}/>
}

export function Surface({ className = '', ...props }: GlassCardProps) {
  return <GlassCard tint={.68} blur={6} optics={optics} className={'surface rounded-[16px] ' + className} {...props} />
}
export function Button({ primary, className = '', ...props }: GlassButtonProps & { primary?: boolean }) {
  return <GlassButton size="sm" material={primary ? 'tinted' : 'clear'} tint={primary ? .86 : .28}
    className={'action ' + (primary ? 'primary ' : '') + className} {...props} />
}
export function IconButton({ title, icon: Icon, ...props }: Omit<GlassButtonProps,'icon'> & { title: string; icon: LucideIcon }) {
  return <Button title={title} aria-label={title} className="icon-button" {...props}><Icon /></Button>
}
export function Input(props: GlassInputProps) {
  return <GlassInput size="sm" tint={.64} clearLabel="クリア" clearable={false} className="w-full"
    optics={{ saturation:1, shadow:.26, rim:.7, outlineAlpha:.12, dark:{ tintColor:'#253248' } }} {...props} />
}
export function Choice<T extends string>({ label, value, choices, onChange }: {
  label: string; value: T; choices: readonly (readonly [T, string])[]; onChange: (value: T) => void
}) {
  return <GlassSelect className="choice" label={label} value={value}
    options={choices.map(([value,label]) => ({ value, label }))}
    onValueChange={next => { if (next !== null) onChange(next as T) }} />
}
export function Studio({ title, close, icon: Icon, tools, children, footer, className = '' }: {
  title: string; close: Close; icon: LucideIcon; tools?: ReactNode; children: ReactNode; footer?: ReactNode; className?: string
}) {
  return <section className={'crystal studio ' + className} role="dialog" aria-label={title} aria-modal="true">
    <GlassPane/>
    <header className="studio-header">
      <h1><Icon size={20}/>{title}</h1>
      <div className="ml-auto flex items-center gap-2">{tools}</div>
      <IconButton title="閉じる (Esc)" icon={X} onClick={close}/>
    </header>
    {children}
    {footer && <footer className="studio-footer">{footer}</footer>}
  </section>
}
export function Tags({ names }: { names: string[] }) {
  return <div className="tags">{names.map(name => <span key={name} className="tag">{name}</span>)}</div>
}
export function Transfer({ refresh }: { refresh: Close }) {
  return <>
    <Button icon={<Download/>} iconPosition="start" onClick={() => bridge.call('snippets.exportJson', {}).then(r => {
      if (r.savedPath) toast(r.count + ' 件を書き出しました')
    }).catch(report)}>JSON 書き出し</Button>
    <Button icon={<Upload/>} iconPosition="start" onClick={() => bridge.call('snippets.importJson', { replaceExisting: false }).then(r => {
      if (r.imported) { refresh(); toast(r.imported + ' 件を読み込みました') }
    }).catch(report)}>読み込み</Button>
  </>
}
