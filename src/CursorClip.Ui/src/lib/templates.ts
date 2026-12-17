import type { TemplatePlaceholderDto } from '@/bridge/types'

const pattern = /\{\{([^{}:\r\n]+)(?::([^{}\r\n]*))?\}\}/g
export const builtIns = ['date', 'time', 'datetime', 'iso_date', 'clipboard']
export function placeholders(template: string) {
  const seen = new Set<string>()
  const fields: TemplatePlaceholderDto[] = []
  for (const [, raw, fallback] of template.matchAll(pattern)) {
    const name = raw.trim()
    const key = name.toLowerCase()
    if (!name || seen.has(key)) continue
    seen.add(key)
    fields.push({ name, defaultValue: fallback ?? null, isBuiltIn: builtIns.includes(key) })
  }
  return fields
}

export function render(template: string, values: Record<string,string>, clipboard: string) {
  const now = new Date()
  const date = now.toLocaleDateString('sv-SE')
  const time = now.toTimeString().slice(0,5)
  const inputs = new Map(Object.entries(values).map(([name,value]) => [name.toLowerCase(),value]))
  inputs.set('date', date.replaceAll('-', '/'))
  inputs.set('time', time)
  inputs.set('datetime', inputs.get('date') + ' ' + time)
  inputs.set('iso_date', date)
  inputs.set('clipboard', clipboard)
  return template.replace(pattern, (raw, name: string, fallback: string) =>
    name.trim() ? inputs.get(name.trim().toLowerCase()) ?? fallback ?? '' : raw)
}
