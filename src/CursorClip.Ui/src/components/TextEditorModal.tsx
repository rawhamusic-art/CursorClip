import { useState } from 'react'
import { copy, pasteText, useKeys, type Close } from '@/lib/ui'
import { GlassButtonGroup, GlassButtonGroupItem } from './liquid-glass'
import { Button } from './GlassUI'
import { GlassPane } from './Stage'

const cjkClass = '\\u3000-\\u303F\\u3040-\\u309F\\u30A0-\\u30FF\\u4E00-\\u9FFF\\uFF00-\\uFFEF¥￥'
const cjkAdjacentSpaces = new RegExp(`(?<=[${cjkClass}])[ \\t]+|[ \\t]+(?=[${cjkClass}])`, 'g')

function removeJapaneseSpaces(s: string): string {
  return s
    .replace(/\r\n/g, '\n')
    .split('\n')
    .map(line =>
      line
        .replace(cjkAdjacentSpaces, '')
        .replace(/(?<=[¥￥:：])[ \t]+(?=[0-9])/g, '')
        .trim(),
    )
    .join('\n')
}

const transforms: Record<string, (s: string) => string> = {
  日本語空白除去: removeJapaneseSpaces,
  全空白削除: s => s.replace(/[ \t\u3000]+/g, ''),
  前後トリム: s => s.replace(/\r\n/g, '\n').split('\n').map(l => l.trim()).join('\n').trim(),
  空行削除: s => s.split(/\r?\n/).filter(line => line.trim()).join('\n'),
  '1行化': s => s.replace(/\s*[\r\n]+\s*/g, ' ').trim(),
  大文字: s => s.toUpperCase(),
  小文字: s => s.toLowerCase(),
}

export function TextEditorModal({ text, close }: { text: string; close: Close }) {
  const [draft, set] = useState(text)
  const submit = () => { if (draft) pasteText(draft, close) }
  useKeys(e => { if (e.ctrlKey && e.key === 'Enter') { e.preventDefault(); submit() } })
  return (
    <section className="crystal studio text-studio" role="dialog" aria-modal="true" aria-label="テキスト編集">
      <GlassPane />
      <header className="studio-header">
        <Button onClick={close}>キャンセル</Button>
        <span className="ml-auto caption">{draft.length.toLocaleString()} 字 · {draft.split(/\r?\n/).length} 行</span>
        <Button title="コピーして保存" disabled={!draft} onClick={() => copy(draft, true, close)}>完了</Button>
        <Button primary disabled={!draft} title="貼り付け (Ctrl+Enter)" onClick={submit}>貼り付け</Button>
      </header>
      <div className="flex flex-wrap gap-1.5">
        <GlassButtonGroup aria-label="テキスト変換" size="sm" material="clear" tint={.27} className="self-start">
          {Object.entries(transforms).map(([name, transform]) => (
            <GlassButtonGroupItem key={name} onClick={() => set(transform)}>{name}</GlassButtonGroupItem>
          ))}
        </GlassButtonGroup>
      </div>
      <textarea className="editor grow min-h-0" value={draft} onChange={e => set(e.target.value)} aria-label="テキスト" autoFocus spellCheck={false} />
    </section>
  )
}
