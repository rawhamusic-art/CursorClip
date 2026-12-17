import { useEffect, useRef, useState } from 'react'
import { Cpu, Database, Download, FolderPlus, Keyboard, Moon, Plus, RotateCcw, Settings2, Sun, X } from 'lucide-react'
import { applyGlassMotion, useTheme } from './Stage'
import { bridge } from '@/bridge/hostBridge'
import type { AppSettingsDto, GlassAnimationIntensity, OcrEngineKind } from '@/bridge/types'
import { defaultExclusions } from '@/lib/defaults'
import { report, size, toast, useLoad, type Close } from '@/lib/ui'
import { GlassTabs } from './liquid-glass'
import { RangeSlider } from './liquid-glass/controls/RangeSlider'
import { Switch } from './liquid-glass/controls/Switch'
import { Checkbox } from './liquid-glass/controls/Checkbox'
import { Button, Choice, IconButton, Input, Studio, Surface, Transfer } from './GlassUI'

const tabs = [
  {value:'general',label:'一般'}, {value:'retention',label:'保存ポリシー'},
  {value:'privacy',label:'プライバシー'}, {value:'folders',label:'フォルダ・同期'},
] as const
const modifiers = [['1','Alt'],['6','Ctrl+Shift'],['3','Ctrl+Alt'],['9','Win+Alt']] as const
const keys = [...'ABCDEFGHIJKLMNOPQRSTUVWXYZ '].map(k => [String(k.charCodeAt(0)),k === ' ' ? 'Space' : k] as const)
const limits = [
  ['maxDays','保存期間','日',[1,7,30,90,365]],
  ['imageMaxDays','画像の保存期間','日',[1,7,30,90]],
  ['maxItems','保存件数','件',[30,100,500,1000,10000,100000]],
] as const
const escape = (s:string) => s.replaceAll('\\','\\\\').replaceAll('\n','\\n').replaceAll('\r','\\r').replaceAll('\t','\\t')

export function SettingsModal({ settings, saved, close, refresh }: { settings:AppSettingsDto; saved:(s:AppSettingsDto) => void; close:Close; refresh:Close }) {
  const { theme, setTheme } = useTheme()
  const [tab,changeTab] = useState<typeof tabs[number]['value']>('general')
  const [s,set] = useState(settings)
  const [separator,setSeparator] = useState(escape(settings.multiPasteSeparator))
  const [name,rename] = useState('')
  const [revision,bump] = useState(0)
  const [ocrRevision,bumpOcr] = useState(0)
  const [preparingOnnx,setPreparingOnnx] = useState(false)
  const savedMotionRef = useRef<GlassAnimationIntensity | null>(null)
  const stats = useLoad(() => bridge.call('history.stats',{}),[revision])
  const ocrStatus = useLoad(() => bridge.call('ocr.status',{}),[ocrRevision])
  const { retention, openPanelHotkey: hotkey, watchedFolders, excludedProcessNames, snippetSyncFolderPath:sync } = s
  const update = (delta:Partial<AppSettingsDto>) => set(prev => ({ ...prev,...delta }))

  // Live preview of Liquid Glass motion intensity inside Settings; restore if cancelled or Escaped.
  useEffect(() => {
    applyGlassMotion(s.glassAnimationIntensity, false)
  }, [s.glassAnimationIntensity])

  useEffect(() => {
    return () => {
      applyGlassMotion(savedMotionRef.current ?? settings.glassAnimationIntensity, false)
    }
  }, [settings.glassAnimationIntensity])

  function cancel() {
    applyGlassMotion(settings.glassAnimationIntensity, false)
    close()
  }

  async function prepareOnnx() {
    if (preparingOnnx) return
    setPreparingOnnx(true)
    try {
      const next = await bridge.call('ocr.prepareOnnx', {})
      bumpOcr(n => n + 1)
      if (next.onnxModelsReady) toast('PP-OCRv6 ONNX モデルの準備が完了しました')
      else toast(next.lastError || 'ONNX モデルの取得に失敗しました')
    } catch (err) {
      report(err)
    } finally {
      setPreparingOnnx(false)
    }
  }
  const bind = (mod:string,key:string) => {
    const displayLabel = modifiers.find(([id]) => id === mod)?.[1] + '+' + keys.find(([id]) => id === key)?.[1]
    update({ openPanelHotkey:{ modifiers:+mod, virtualKeyCode:+key, displayLabel } })
  }
  function save() {
    const multiPasteSeparator = separator.replace(/\\[rnt\\]/g, token => ({ '\\r':'\r', '\\n':'\n', '\\t':'\t' }[token] ?? '\\'))
    bridge.call('settings.save',{ ...s,multiPasteSeparator }).then(next => {
      savedMotionRef.current = next.glassAnimationIntensity
      applyGlassMotion(next.glassAnimationIntensity, true)
      saved(next); close(); toast('設定を保存しました')
    }).catch(report)
  }
  function addApp() {
    const value = name.trim().replace(/\.exe$/i,'').toLowerCase()
    if (value && !excludedProcessNames.includes(value)) update({ excludedProcessNames:[...excludedProcessNames,value] })
    rename('')
  }
  function pick(isSync = false) {
    bridge.call('settings.pickFolder',{ title:isSync ? '同期フォルダ' : '監視フォルダ' }).then(({path}) => {
      if (!path) return
      if (isSync) update({ snippetSyncFolderPath:path })
      else if (!watchedFolders.includes(path)) update({ watchedFolders:[...watchedFolders,path] })
    }).catch(report)
  }
  const syncFile = sync?.replace(/[\\/]$/,'')+'\\snippets.json'
  return <Studio title="設定" icon={Settings2} close={cancel} className="settings"
    tools={<GlassTabs className="nav" aria-label="設定項目" options={tabs} value={tab} onValueChange={changeTab} highlightClassName="lens"/>}
    footer={<><Button className="ml-auto" onClick={cancel}>キャンセル</Button><Button primary onClick={save}>設定を保存</Button></>}>
    <div className="settings-body scroll">
      {tab === 'general' && <div className="settings-grid">
        <Surface>
          <h2><Keyboard size={17}/>起動と表示</h2>
          <div className="flex items-center justify-between">
            外観テーマ
            <GlassTabs size="sm" className="nav" highlightClassName="lens" aria-label="外観テーマ"
              options={[{value:'light',label:'ライト',icon:<Sun size={14}/>},{value:'dark',label:'ダーク',icon:<Moon size={14}/>}]}
              value={theme} onValueChange={setTheme}/>
          </div>
          <div className="flex items-center justify-between gap-2">
            <span>Liquid Glass アニメ</span>
            <GlassTabs size="sm" className="nav" highlightClassName="lens" aria-label="Liquid Glass アニメーション強度"
              options={[
                {value:'Low',label:'弱'},
                {value:'Medium',label:'中'},
                {value:'High',label:'強'},
              ]}
              value={s.glassAnimationIntensity ?? 'High'}
              onValueChange={v => update({ glassAnimationIntensity: v as GlassAnimationIntensity })}/>
          </div>
          <div className="grid grid-cols-2 gap-3">
            <Choice label="修飾キー" value={String(hotkey.modifiers)} choices={modifiers} onChange={v => bind(v,String(hotkey.virtualKeyCode))}/>
            <Choice label="起動キー" value={String(hotkey.virtualKeyCode)} choices={keys} onChange={v => bind(String(hotkey.modifiers),v)}/>
          </div>
          <Choice label="パネルの表示位置" choices={[['MouseCursor','マウスカーソル'],['ActiveCaretWithCursorFallback','入力カーソルを優先']]}
            value={s.placementMode} onChange={placementMode => update({placementMode})}/>
          <Switch label="修飾キーを離して貼り付け" checked={s.enableHoldToPaste} onChange={enableHoldToPaste => update({enableHoldToPaste})}/>
          <Switch label="Windows の起動時に開始" checked={s.launchAtWindowsStartup} onChange={launchAtWindowsStartup => update({launchAtWindowsStartup})}/>
        </Surface>
        <Surface>
          <h2>コピーと貼り付け</h2>
          <Switch label="コピーを2回押して即時編集" checked={s.enableDoubleCopyInstantEdit}
            onChange={enableDoubleCopyInstantEdit => update({enableDoubleCopyInstantEdit})}/>
          <RangeSlider label="連打の判定時間 (ms)" min={200} max={1000} step={10} value={s.doubleCopyWindowMs}
            onChange={doubleCopyWindowMs => update({doubleCopyWindowMs})} size="sm"/>
          <Choice label="複数選択時の貼り付け" choices={[['JoinWithNewLine','区切り文字で結合'],['SequentialPaste','連続貼り付け']]}
            value={s.multiPasteMode} onChange={multiPasteMode => update({multiPasteMode})}/>
          <label className="field">区切り文字<Input value={separator} onValueChange={setSeparator} aria-label="区切り文字"/></label>
        </Surface>
      </div>}
      {tab === 'retention' && <>
        <Surface>
          <div className="grid grid-cols-3 gap-3">
            {limits.map(([key,label,unit,values]) => <Choice key={key} label={label} value={String(retention[key] ?? '')}
              choices={[['',key === 'imageMaxDays' ? '保存期間に合わせる' : '無制限'], ...values.map(n => [String(n),n.toLocaleString()+unit] as const)]}
              onChange={v => update({retention:{ ...retention,[key]:v ? +v : null }})}/>)}
          </div>
          <Checkbox label="ピン留めした項目を保存制限から除外" checked={retention.excludePinnedFromLimits}
            onChange={excludePinnedFromLimits => update({retention:{ ...retention,excludePinnedFromLimits }})}/>
        </Surface>
        <Surface>
          <div className="flex items-center justify-between"><h2><Database size={17}/>履歴データベース</h2>
            <Button onClick={() => {
              if (confirm('保存済みのポリシーに従い、期限・件数を超えた履歴を削除しますか？'))
                bridge.call('history.prune',{}).then(r => { bump(n => n+1); refresh(); toast(r.deleted+' 件削除しました') }).catch(report)
            }}>今すぐ整理</Button>
          </div>
          {stats && <><div className="stats">
            {Object.entries({ '履歴':stats.totalCount, 'ピン留め':stats.pinnedCount, '画像':stats.imageCount, '使用容量':size(stats.databaseSizeBytes) })
              .map(([name,value]) => <div key={name}>{name}<strong>{value}</strong></div>)}
          </div><code className="caption select-text">{stats.databasePath}</code></>}
        </Surface>
      </>}
      {tab === 'privacy' && <>
        <Surface>
          <h2><Cpu size={17}/>OCR と外部取得</h2>
          <Switch label="画像の文字をバックグラウンドで認識" checked={s.enableBackgroundOcr} onChange={enableBackgroundOcr => update({enableBackgroundOcr})}/>
          <Choice label="OCR エンジン" choices={[
            ['WindowsOcr','Windows 標準（高速・軽量）'],
            ['RapidOcrOnnx','PP-OCRv6 ONNX（高精度・日本語対応）'],
          ]} value={(s.ocrEngine ?? 'WindowsOcr') as OcrEngineKind} onChange={ocrEngine => update({ocrEngine})}/>
          <div className="flex items-center justify-between gap-2 text-xs text-[var(--muted-foreground)]">
            <span>
              {ocrStatus?.onnxModelsReady
                ? `ONNX モデル準備済み（${size(ocrStatus.onnxModelsSizeBytes)}・完全オフライン）`
                : preparingOnnx
                  ? 'PP-OCRv6 ONNX モデルをダウンロード中...'
                  : 'ONNX モデル未取得（約 31 MB・初回のみダウンロード）'}
            </span>
            {!ocrStatus?.onnxModelsReady && <Button icon={<Download/>} iconPosition="start" disabled={preparingOnnx} onClick={prepareOnnx}>
              {preparingOnnx ? '取得中...' : 'モデル取得'}
            </Button>}
          </div>
          {ocrStatus?.lastError && <p className="caption text-[#e11d48]">{ocrStatus.lastError}</p>}
          <Switch label="URL のタイトルと説明を取得" checked={s.enableUrlMetadataFetch} onChange={enableUrlMetadataFetch => update({enableUrlMetadataFetch})}/>
        </Surface>
        <Surface>
          <div className="flex items-center justify-between"><h2>履歴に残さないアプリ</h2>
            <Button icon={<RotateCcw/>} iconPosition="start" onClick={() => update({excludedProcessNames:[...defaultExclusions]})}>既定に戻す</Button></div>
          <div className="flex gap-2">
            <Input aria-label="プロセス名" placeholder="プロセス名（例：notepad.exe）" className="min-w-0 flex-1" value={name}
              onValueChange={rename} onKeyDown={e => {if (!e.nativeEvent.isComposing && e.key === 'Enter') addApp()}}/>
            <IconButton icon={Plus} title="除外アプリを追加" onClick={addApp}/>
          </div>
          <div className="app-tags">{excludedProcessNames.map(p => <button key={p} onClick={() => update({ excludedProcessNames:excludedProcessNames.filter(n => n!==p) })}>{p}<X size={13}/></button>)}</div>
        </Surface>
      </>}
      {tab === 'folders' && <>
        <Surface>
          <div className="flex items-center justify-between"><h2>監視フォルダ</h2>
            <Button icon={<FolderPlus/>} iconPosition="start" onClick={() => pick()}>追加</Button></div>
          <div>{watchedFolders.map(path => <div className="path" key={path}>{path}
            <button title="監視から外す" onClick={() => update({ watchedFolders:watchedFolders.filter(p => p!==path) })}><X size={15}/></button></div>)}</div>
        </Surface>
        <Surface>
          <div className="flex gap-2 items-center"><h2 className="mr-auto">スニペット同期</h2><Transfer refresh={refresh}/></div>
          <div className="flex gap-2">
            <Input className="min-w-0 flex-1" clearable value={sync ?? ''} aria-label="同期フォルダ" placeholder="同期フォルダ"
              onValueChange={v => update({snippetSyncFolderPath:v || null})}/>
            <Button onClick={() => pick(true)}>選択</Button>
          </div>
          {sync && <div className="flex gap-2">
            <Button onClick={() => {
              if (confirm('同期先の snippets.json に書き込みますか？ 既存のファイルは上書きされます。'))
                bridge.call('snippets.exportJson',{targetPath:syncFile}).then(r => { if (r.savedPath) toast(r.count+' 件を書き出しました') }).catch(report)
            }}>同期先へ書き出し</Button>
            <Button onClick={() => bridge.call('snippets.importJson',{sourcePath:syncFile,replaceExisting:false}).then(r => {
              refresh(); toast(r.imported+' 件を読み込みました')
            }).catch(report)}>同期先から読み込み</Button>
          </div>}
        </Surface>
      </>}
    </div>
  </Studio>
}
