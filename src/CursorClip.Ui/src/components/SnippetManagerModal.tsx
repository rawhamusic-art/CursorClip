import { useEffect, useRef, useState } from 'react'
import { BookMarked, Check, ImagePlus, Pencil, Plus, Trash2, X } from 'lucide-react'
import { bridge, type Methods } from '@/bridge/hostBridge'
import type { SnippetItemDto } from '@/bridge/types'
import { perform, report, toast, useLoad, type Close } from '@/lib/ui'
import { placeholders } from '@/lib/templates'
import { GlassButtonGroup, GlassButtonGroupItem, GlassTabs } from './liquid-glass'
import { Button, Choice, FolderDot, Input, Studio, Surface, Tags, Transfer } from './GlassUI'

type Draft = Methods['snippets.upsert'][0] & { imageUrl?:string | null }
const blank = (folderId:string | null): Draft => ({ title:'',folderId,contentType:'Text',textContent:'' })

export function SnippetManagerModal({ close }: {close:Close}) {
  const [version,set] = useState(0)
  const [filter,select] = useState<string | null>(null)
  const [editing,setEditing] = useState<{id?:string; name:string}>()
  const [draft,setDraft] = useState<Draft>()
  const [dirty,mark] = useState(false)
  const body = useRef<HTMLTextAreaElement>(null)
  const data = useLoad(async () => {
    const [folders,list] = await Promise.all([bridge.call('snippets.listFolders',{}),bridge.call('snippets.list',{})])
    return { folders,list }
  },[version])
  const folders = data?.folders ?? []
  const list = data?.list.filter(s => !filter || s.folderId === filter) ?? []
  const folder = folders.find(f => f.id === filter)
  const current:Draft = draft ?? list[0] ?? blank(filter)
  const image = current.contentType === 'Image'
  const refresh = () => set(n => n+1)
  function change(patch:Partial<Draft>) { setDraft({ ...current,...patch }); mark(true) }
  function discard() { return !dirty || confirm('未保存の変更を破棄しますか？') }
  useEffect(() => {
    function beforeClose(e:KeyboardEvent) {
      if (e.key !== 'Escape' || e.isComposing || document.querySelector('[data-glass-popup]:not([data-closed])')) return
      if (editing) { setEditing(undefined); e.preventDefault() }
      else if (!discard()) e.preventDefault()
    }
    window.addEventListener('keydown',beforeClose,true)
    return () => window.removeEventListener('keydown',beforeClose,true)
  },[dirty,editing])
  function show(item?:Draft) { setDraft(item); mark(false) }
  function switchTo(id:string | null) {
    if (!discard()) return
    select(id); show(); setEditing(undefined)
  }
  function saveFolder() {
    if (!editing?.name.trim()) return
    bridge.call('snippets.upsertFolder',{ ...editing,name:editing.name.trim() }).then(f => {
      refresh(); setEditing(undefined)
      if (!dirty) { select(f.id); show() }
    }).catch(report)
  }
  function insert(name:string) {
    const el = body.current!
    const token = '{{'+name+'}}'
    const pos = el.selectionStart + token.length
    change({ textContent:el.value.slice(0,el.selectionStart)+token+el.value.slice(el.selectionEnd) })
    requestAnimationFrame(() => { el.focus(); el.setSelectionRange(pos,pos) })
  }
  function save() {
    const { id,title,contentType,textContent,folderId,imagePath,shortcutAlias } = current
    bridge.call('snippets.upsert',{ id,title:title.trim(),contentType,folderId,shortcutAlias:shortcutAlias || null,
      textContent:image ? '' : textContent, imagePath:image ? imagePath : null }).then((s:SnippetItemDto) => {
      show(s); refresh(); select(s.folderId ?? null); toast('保存しました')
    }).catch(report)
  }
  return <Studio title="スニペット管理" icon={BookMarked} className="manager" close={() => { if (discard()) close() }}
    tools={<Transfer refresh={() => { refresh(); if (!dirty) show() }}/>}>
    <div className="columns">
      <Surface>
        <header><h2>フォルダ</h2><button title="新規フォルダ" onClick={() => setEditing({name:''})}><Plus/></button></header>
        <div className="scroll grow">
          <button className="side-row" aria-pressed={!filter} onClick={() => switchTo(null)}><BookMarked/>すべて</button>
          {folders.map((f,i) => <button key={f.id} className="side-row" aria-pressed={filter===f.id} onClick={() => switchTo(f.id)}>
            <FolderDot index={i}/><span className="truncate">{f.name}</span></button>)}
        </div>
        {editing ? <>
          <Input aria-label="フォルダ名" autoFocus placeholder="フォルダ名" value={editing.name} onValueChange={name => setEditing({ ...editing,name })}
            onKeyDown={e => {if (!e.nativeEvent.isComposing && e.key==='Enter') saveFolder()}}/>
          <div className="flex justify-evenly"><button title="中止" onClick={() => setEditing(undefined)}><X/></button><button title="確定" onClick={saveFolder}><Check/></button></div>
        </> : folder && <div className="flex justify-between">
          <button title="名前変更" onClick={() => setEditing({id:folder.id,name:folder.name})}><Pencil/></button>
          <button title="フォルダを削除" onClick={() => {
            if (discard() && confirm('「'+folder.name+'」を削除しますか？ 中のスニペットは未分類になります。'))
              perform(bridge.call('snippets.deleteFolder',{id:folder.id}),'フォルダを削除しました',() => {select(null);refresh();show()})
          }}><Trash2/></button>
        </div>}
      </Surface>
      <Surface>
        <header><h2>スニペット</h2><button title="新規スニペット" onClick={() => { if (discard()) show(blank(filter)) }}><Plus/></button></header>
        <div className="scroll grow">
          {list.map(s => <button key={s.id} className="side-row snippet" aria-pressed={current.id===s.id} onClick={() => {if (discard()) show(s)}}>
            <span className="truncate">{s.title}</span><small className="truncate">{s.shortcutAlias || s.textContent || '画像'}</small>
          </button>)}
          {!list.length && <p className="caption p-2">まだありません</p>}
        </div>
      </Surface>
      <Surface className="edit-snippet">
        <div className="flex items-center justify-between"><h2>{current.id ? '編集' : '新規作成'}</h2>
          <GlassTabs size="sm" className="nav" highlightClassName="lens" aria-label="形式" value={image ? 'Image' : 'Text'}
            options={[{value:'Text',label:'テキスト'},{value:'Image',label:'画像'}]} onValueChange={contentType => change({contentType})}/>
        </div>
        <Input aria-label="タイトル" value={current.title} placeholder="タイトル" onValueChange={title => change({title})}/>
        <div className="grid grid-cols-2 gap-3">
          <Choice label="フォルダ" value={current.folderId ?? ''} choices={[['','未分類'],...folders.map(f => [f.id,f.name] as const)]}
            onChange={folderId => change({folderId:folderId || null})}/>
          <label className="field">エイリアス<Input aria-label="エイリアス" placeholder="/alias" value={current.shortcutAlias ?? ''} onValueChange={shortcutAlias => change({shortcutAlias})}/></label>
        </div>
        {image ? <div className="grow min-h-0 flex flex-col items-center gap-2 justify-center">
          {current.imageUrl && <img className="min-h-0 rounded-xl object-contain" alt="選択画像" src={current.imageUrl}/>}
          <Button icon={<ImagePlus/>} onClick={() => bridge.call('snippets.pickImage',{}).then(pic => { if (pic) change(pic) }).catch(report)}>画像を選択</Button>
        </div> : <>
          <GlassButtonGroup aria-label="変数を挿入" size="sm" material="clear" tint={.24} className="self-start insert">
            {['name','company','date','time','clipboard'].map(name => <GlassButtonGroupItem key={name} title={'{{'+name+'}}'} onClick={() => insert(name)}>{name}</GlassButtonGroupItem>)}
          </GlassButtonGroup>
          <textarea className="editor grow min-h-0" ref={body} value={current.textContent} aria-label="本文" placeholder="本文を入力" onChange={e => change({textContent:e.target.value})}/>
          <Tags names={placeholders(current.textContent).map(p => p.name)}/>
        </>}
        <div className="flex items-center">
          {current.id && <Button icon={<Trash2/>} iconPosition="start" onClick={() => {
            if (current.id && confirm('このスニペットを削除しますか？')) perform(bridge.call('snippets.delete',{id:current.id}),'削除しました',() => {show();refresh()})
          }}>削除</Button>}
          <Button primary className="ml-auto" onClick={save} disabled={!current.title.trim() || !(image ? current.imagePath : current.textContent)}>保存</Button>
        </div>
      </Surface>
    </div>
  </Studio>
}
