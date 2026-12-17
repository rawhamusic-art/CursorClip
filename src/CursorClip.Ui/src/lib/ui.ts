import { useEffect, useEffectEvent, useState, type DependencyList } from 'react'
import { bridge, demo } from '@/bridge/hostBridge'
import type { ClipboardItemDto, ColorConversionsDto, SnippetItemDto, TemplatePlaceholderDto } from '@/bridge/types'

export type Modal =
  | { kind: 'settings' | 'snippets' }
  | { kind: 'text'; text: string }
  | { kind: 'image'; item: ClipboardItemDto }
  | { kind: 'color'; color: ColorConversionsDto }
  | { kind: 'template'; snippet: SnippetItemDto; fields: TemplatePlaceholderDto[] }
export type Close = () => void

export function toast(message: string) {
  window.dispatchEvent(new CustomEvent('cursorclip:notice', { detail: message }))
}
export function report(reason: unknown) {
  toast(reason instanceof Error ? reason.message : String(reason))
}
export async function perform(task: Promise<{ ok: boolean }>, message = '貼り付けました', done?: Close) {
  try {
    if (!(await task).ok) throw new Error('操作を完了できませんでした')
    done?.()
    if (demo || message !== '貼り付けました') toast(message)
  } catch (e) { report(e) }
}

export function useLoad<T>(read: () => Promise<T>, deps: DependencyList, delay = 0) {
  const [value, set] = useState<T>()
  const load = useEffectEvent(read)
  useEffect(() => {
    let current = true
    const timer = setTimeout(() => {
      load().then(v => { if (current) set(v) }, e => { if (current) report(e) })
    }, delay)
    return () => { current = false; clearTimeout(timer) }
  }, deps)
  return value
}
export function useKeys(handle: (e: KeyboardEvent) => void) {
  const onKey = useEffectEvent((e: KeyboardEvent) => {
    if (!e.isComposing && !e.defaultPrevented && !document.querySelector('[data-glass-popup]:not([data-closed])')) handle(e)
  })
  useEffect(() => {
    window.addEventListener('keydown', onKey)
    return () => window.removeEventListener('keydown', onKey)
  }, [])
}

export const copy = (text: string, saveToHistory = false, done?: Close) =>
  perform(bridge.call('history.copyText', { text, saveToHistory }), 'コピーしました', done)
export const pasteText = (text: string, done: Close) =>
  perform(bridge.call('history.pasteText', { text, saveToHistory: true }), '貼り付けました', done)

export function size(bytes: number) {
  if (bytes < 1024) return bytes + ' B'
  const power = Math.min(3, Math.floor(Math.log(bytes) / Math.log(1024)))
  return (bytes / 1024 ** power).toLocaleString('ja-JP',{ maximumFractionDigits: 1 }) + [' B',' KB',' MB',' GB'][power]
}
export function relative(utc: string) {
  const minutes = Math.floor((Date.now() - Date.parse(utc))/60000)
  if (minutes < 1) return '今'
  if (minutes < 60) return minutes + '分'
  if (minutes < 1440) return Math.floor(minutes/60) + '時間'
  return Math.floor(minutes/1440) + '日'
}
