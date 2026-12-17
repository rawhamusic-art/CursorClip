import { useState } from 'react'
import { Braces } from 'lucide-react'
import { bridge } from '@/bridge/hostBridge'
import type { SnippetItemDto, TemplatePlaceholderDto } from '@/bridge/types'
import { perform, report, useKeys, useLoad, type Close } from '@/lib/ui'
import { Button, Input, Studio, Surface } from './GlassUI'

export function TemplateFillModal({ snippet, fields, close }: { snippet: SnippetItemDto; fields: TemplatePlaceholderDto[]; close: Close }) {
  const variables = fields.filter(f => !f.isBuiltIn)
  const [values,set] = useState<Record<string,string>>(() => Object.fromEntries(variables.map(f => [f.name,f.defaultValue ?? ''])))
  const render = () => bridge.call('snippets.renderTemplate',{ template:snippet.textContent,values })
  const preview = useLoad(render,[values],60)
  const submit = () => render().then(({ rendered }) =>
    perform(bridge.call('snippets.paste',{ id:snippet.id, renderedText:rendered }), '貼り付けました', close)).catch(report)
  useKeys(e => { if (e.ctrlKey && e.key === 'Enter') { e.preventDefault(); submit() } })
  return <Studio title={snippet.title} icon={Braces} close={close} className="template" footer={<>
    <Button onClick={close}>キャンセル</Button>
    <Button primary className="ml-auto" onClick={submit}>貼り付け (Ctrl+Enter)</Button>
  </>}>
    <div className="variables scroll">
      {variables.map((f,i) => <label key={f.name} className="field">
        <span>{'{{'+f.name+'}}'}</span>
        <Input aria-label={f.name} value={values[f.name]} autoFocus={!i} clearable
          onValueChange={next => set(old => ({ ...old, [f.name]:next }))}/>
      </label>)}
    </div>
    <Surface className="grow min-h-0 flex flex-col gap-2 p-4">
      <h2>プレビュー</h2>
      <pre className="scroll">{preview?.rendered}</pre>
    </Surface>
  </Studio>
}
