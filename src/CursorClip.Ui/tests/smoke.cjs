// Run after pnpm build with Playwright available to Node. Set CHROMIUM_PATH to
// use an existing Chromium installation. No HTTP server or running host required.
const { chromium } = require('playwright')
const assert = require('node:assert/strict')
const path = require('node:path')
const { test } = require('node:test')

const origin = 'https://app.cursorclip.local'
const dist = path.resolve(__dirname,'../dist')
const views = [
  ['panel',360,520,'.tile'],
  ['expanded',720,520,'.preview-image'],
  ['text-editor',540,400,'.editor'],
  ['image-editor',900,640,'.artboard canvas'],
  ['color-editor',520,500,'.formats code'],
  ['template',520,480,'.template pre'],
  ['settings',740,580,'.settings-grid'],
  ['snippets',840,580,'.side-row.snippet'],
]

test('production Liquid Glass UI', async t => {
  const browser = await chromium.launch({
    executablePath:process.env.CHROMIUM_PATH || undefined,
    args:['--enable-unsafe-swiftshader','--use-angle=swiftshader'],
  })
  t.after(() => browser.close())
  const page = await browser.newPage()
  const errors = [], consoleErrors = []
  page.on('pageerror', e => errors.push(e.message))
  page.on('console', m => { if (m.type() === 'error') consoleErrors.push(m.text()) })
  function checkErrors() {
    assert.deepEqual(errors,[])
    assert.deepEqual(consoleErrors,[])
  }
  await page.addInitScript(() => {
    if (new URLSearchParams(location.search).get('demoView') !== 'image-editor') return
    // Inspect the very first mounted frame. A blank canvas of the right size is not a pass.
    const observer = new MutationObserver(() => {
      const canvas = document.querySelector('.artboard canvas')
      if (!canvas) return
      observer.disconnect()
      const {width,height} = canvas
      const pixels = canvas.getContext('2d').getImageData(0,0,width,height).data
      let opaque = 0, cyan = 0, white = 0
      for (let i=0; i<pixels.length; i+=4) {
        if (pixels[i+3] === 255) opaque++
        if (pixels[i] < 100 && pixels[i+1] > 200 && pixels[i+2] > 240) cyan++
        if (pixels[i] > 240 && pixels[i+1] > 240 && pixels[i+2] > 240) white++
      }
      window.firstFrame = { width,height,opaque,cyan,white,ready:!document.querySelector('.studio-footer .primary').disabled }
    })
    observer.observe(document,{subtree:true,childList:true})
  })
  await page.route('**/*', route => {
    const url = new URL(route.request().url())
    if (url.origin !== origin) return route.abort()
    const file = path.resolve(dist, url.pathname === '/' ? 'index.html' : '.' + url.pathname)
    return file.startsWith(dist + path.sep) ? route.fulfill({path:file}) : route.abort()
  })
  page.setDefaultTimeout(30000)
  const press = key => page.keyboard.press(key)
  const button = name => page.getByRole('button',{name,exact:true})
  const tile = page.locator('.tile')
  const demo = async (params='') => {
    await page.goto(origin+'/?demo=1'+params)
    await tile.first().waitFor()
    await page.locator('.rail .shell[data-glass-ready]').waitFor()
  }
  const menu = async name => {
    await button('クイックメニュー').click()
    await page.getByRole('menuitem',{name}).click()
    await page.locator('[data-glass-popup]:not([data-closed])').waitFor({state:'detached'})
  }
  const theme = value => page.waitForFunction(v => document.documentElement.dataset.theme === v,value)

  for (const [name,width,height,selector] of views) await t.test(name,async () => {
    await page.setViewportSize({width,height})
    await page.goto(origin + '/?demo=1&demoView=' + name)
    await page.locator(selector).first().waitFor()
    await page.locator('.shell[data-glass-ready]').first().waitFor()
    assert.equal(await page.locator('html').getAttribute('data-theme'),'light')
    assert.deepEqual(await page.locator('.stage').boundingBox(),{x:0,y:0,width,height})
    if (name === 'panel') {
      assert.ok(await page.evaluate(() => !!document.createElement('canvas').getContext('webgl2')))
      assert.equal(await page.locator('.filters,.floating').count(),0)
      assert.equal((await page.locator('.categories').boundingBox()).height,28)
      assert.equal((await tile.first().boundingBox()).height,39)
      assert.equal((await page.locator('.thumb').first().boundingBox()).height,34)
      // Enter can be faster than the debounced query. Only the matching URL should be promoted.
      const box = page.getByLabel('検索',{exact:true})
      await box.fill('dotnet')
      await page.keyboard.press('Enter')
      await page.locator('[role=status]').waitFor()
      await box.fill('')
      await page.waitForFunction(() => document.querySelectorAll('.tile').length > 1)
      assert.match(await page.locator('.tile').nth(1).innerText(),/dotnet\/wpf/)
    }
    if (name === 'expanded') {
      const rail = await page.locator('.rail').boundingBox()
      assert.equal(rail.width,360)
      assert.equal((await page.locator('.preview').boundingBox()).x-rail.width,12)
      assert.match(await page.locator('.preview .inset').innerText(),/48,216/)
      await tile.first().click()
      assert.match(await page.locator('.preview pre').innerText(),/デザインレビュー/)
      await press('Control+Space')
      assert.equal(await page.locator('.preview').count(),0)
    }
    if (name === 'text-editor') {
      await page.locator('textarea').fill('  Hello\n\nWorld  ')
      for (const label of ['前後トリム','空行削除','1行化','大文字']) await button(label).click()
      assert.equal(await page.locator('textarea').inputValue(),'HELLO WORLD')
      await button('完了').click()
      await page.getByText('HELLO WORLD',{exact:true}).waitFor()
    }
    if (name === 'image-editor') {
      const frame = await page.evaluate(() => window.firstFrame)
      t.diagnostic('Initial image canvas '+JSON.stringify(frame))
      assert.deepEqual([frame.width,frame.height,frame.opaque,frame.ready],[1280,800,1280*800,true])
      assert.ok(frame.cyan > 1000 && frame.white > 1000)
      assert.match(await page.locator('.estimate').innerText(),/1280 × 800 px/)
      const box = await page.locator('.artboard canvas').boundingBox()
      assert.ok(box.width>500 && box.height>300)
      await page.mouse.move(box.x+box.width*.25,box.y+box.height*.5)
      await page.mouse.down()
      await page.mouse.move(box.x+box.width*.75,box.y+box.height*.5)
      await page.mouse.up()
      await page.waitForFunction(() => {
        const c = document.querySelector('.artboard canvas')
        const pixels = c.getContext('2d').getImageData(638,396,4,8).data
        return pixels.some((red,i) => i%4===0 && red===255 && pixels[i+1]===81 && pixels[i+2]===102)
      })
      await press('Control+z')
      await page.locator('.estimate[aria-busy=false]').waitFor()
      await page.getByRole('combobox').click()
      await page.getByRole('option',{name:'JPEG',exact:true}).click()
      await page.waitForFunction(() => !document.querySelector('.studio-footer .primary').disabled &&
        !document.querySelector('[data-glass-popup][data-open]'))
      await page.keyboard.press('Control+Enter')
      await page.locator('.tile[data-kind=Image]').first().waitFor()
      await page.waitForFunction(() => document.querySelector('.tile[data-kind=Image]')?.textContent.includes('JPEG'))
    }
    if (name === 'color-editor') {
      const hex = page.getByLabel('HEX',{exact:true})
      const hue = page.locator('.hue')
      await hue.focus()
      await press('Home')
      const box = await page.locator('.spectrum').boundingBox()
      await page.mouse.move(box.x+box.width/2,box.y+box.height/2)
      await page.mouse.down()
      await page.mouse.move(box.x+box.width+5,box.y-5,{steps:3})
      await page.mouse.up()
      assert.equal(await hex.inputValue(),'#FF0000')
      assert.deepEqual((await page.locator('.formats code').allTextContents()).slice(0,3),['#FF0000','rgb(255, 0, 0)','hsl(0, 100%, 50%)'])
      await hex.fill('#00FF00')
      await page.waitForFunction(() => document.querySelector('.hue').value === '120')
      assert.equal(await page.locator('.spectrum span').evaluate(el => el.style.left),'100%')
      await page.getByTitle('RGB をコピー').click()
      await page.getByText('コピーしました').waitFor()
      await page.getByTitle('HEX を貼り付け').click()
      await page.getByText('#00FF00',{exact:true}).waitFor()
    }
    if (name === 'template') {
      await page.getByLabel('name',{exact:true}).fill('青木')
      await page.locator('.template pre').filter({hasText:'青木 様'}).waitFor()
      await press('Control+Enter')
      await tile.first().waitFor()
    }
    if (name === 'settings') {
      const radio = name => page.getByRole('radio',{name,exact:true})
      await radio('ダーク').click()
      await theme('dark')
      await radio('ライト').click()
      await theme('light')
      for (const label of ['保存ポリシー','プライバシー','フォルダ・同期','一般']) await radio(label).click()
      await button('設定を保存').click()
      await tile.first().waitFor()
    }
    if (name === 'snippets') {
      await page.getByTitle('新規スニペット').click()
      await page.getByLabel('タイトル',{exact:true}).fill('Test')
      await page.getByLabel('本文',{exact:true}).fill('Hello {{name}}')
      await page.getByText('保存',{exact:true}).click()
      await page.getByText('削除',{exact:true}).waitFor()
      await page.getByText('Test',{exact:true}).waitFor()
    }
    checkErrors()
  })

  await t.test('menu, persisted theme, query override and temporary history',async () => {
    await page.setViewportSize({width:360,height:520})
    await demo()
    await menu('ダークに切り替え')
    await theme('dark')
    await demo()
    await theme('dark')
    await menu('ライトに切り替え')
    await theme('light')
    await demo('&theme=dark')
    await theme('dark')
    await demo()
    await theme('light')
    await menu('一時履歴モード')
    await page.locator('.temporary').waitFor()
    assert.equal(await tile.count(),0)
    await button('解除').click()
    await tile.first().waitFor()
    await menu('設定')
    await page.locator('.settings-grid').waitFor()
    checkErrors()
  })

  await t.test('keyboard filtering, tabs, snippets and selection',async () => {
    await page.setViewportSize({width:900,height:640})
    await demo()
    for (const [key,kind] of Object.entries({i:'Image',u:'Url',c:'Color',f:'Files',t:'Text',a:null})) {
      await press('Alt+t')
      await press(key)
      await tile.first().waitFor()
      const kinds = await tile.evaluateAll(els => [...new Set(els.map(el => el.dataset.kind))])
      if (kind) assert.deepEqual(kinds,[kind])
      else assert.equal(kinds.length,5)
    }
    await button('フィルター').click()
    await page.locator('.range').waitFor()
    await page.locator('.range [data-slot=slider-track]').first().click()
    await page.getByText('一致する項目がありません').waitFor()
    await button('絞り込みを解除').click()
    await tile.first().waitFor()
    await button('ピン').click()
    await tile.first().waitFor()
    assert.equal(await tile.count(),1)
    await button('開発').click()
    await page.getByText('Daily active users',{exact:true}).waitFor()
    assert.equal(await tile.count(),2)
    await button('ビジネス').click()
    await page.getByText('打ち合わせのお礼',{exact:true}).click()
    await page.locator('.template').waitFor()
    await press('Escape')
    await press('Control+2')
    await page.getByText('Daily active users',{exact:true}).waitFor()
    await press('Control+3')
    await page.locator('.tile[draggable=true]').first().waitFor()
    await press('Control+1')
    await page.locator('[data-kind=Image]').first().waitFor()
    await tile.nth(2).click({modifiers:['Control']})
    assert.deepEqual(await page.locator('.order').allTextContents(),['1','2'])
    await tile.nth(4).click({modifiers:['Shift']})
    assert.deepEqual(await page.locator('.order').allTextContents(),['1','2','3'])
    await tile.nth(2).click()
    await page.evaluate(() => { window.open = url => { window.opened = url } })
    await press('r')
    assert.equal(await page.evaluate(() => window.opened),'https://github.com/dotnet/wpf')
    await press('p')
    await page.locator('.tile[data-kind=Url] .pin').waitFor()
    await press('Delete')
    await page.locator('.tile[data-kind=Url]').waitFor({state:'detached'})
    await press('s')
    await page.locator('.text-studio').waitFor()
    await press('Escape')
    await press('c')
    await page.locator('.spectrum').waitFor()
    await press('Escape')
    await page.locator('.tile[data-kind=Image]').first().click()
    await press('e')
    await page.locator('.image-studio .estimate[aria-busy=false]').waitFor()
    checkErrors()
  })

  await t.test('WebView2 transport and early hold commit',async () => {
    await page.setViewportSize({width:720,height:520})
    await page.addInitScript(() => {
      const webview = new EventTarget()
      window.chrome ??= {}
      window.chrome.webview = webview
      const send = data => webview.dispatchEvent(new MessageEvent('message',{data}))
      const rows = ['one','two','three'].map(id => ({
        id,contentType:'Text',textContent:id,previewText:id,charCount:id.length,ocrText:'',
        filePaths:[],isPinned:false,isEphemeral:false,lastUsedAtUtc:new Date().toISOString(),
      }))
      window.calls = []
      webview.postMessage = raw => {
        const request = JSON.parse(raw)
        window.calls.push(request)
        const {id,method} = request
        const result = method === 'snippets.listFolders' ? [] : method === 'history.query' ? rows : method === 'settings.get' ?
          { multiPasteMode:'JoinWithNewLine',multiPasteSeparator:'|' } : {ok:true}
        setTimeout(() => send({id,ok:true,result}),method === 'history.query' ? 200 : 0)
      }
      window.push = (event,payload={}) => send({event,payload})
    })
    await page.goto(origin)
    await page.waitForFunction(() => window.calls.some(r => r.method === 'history.query'))
    await page.evaluate(() => {
      window.push('panel:show',{fromHoldSession:true,isTemporaryMode:false})
      window.push('panel:holdStep',{delta:1})
      window.push('panel:holdCommit')
    })
    const calls = method => page.evaluate(m => window.calls.filter(r => r.method === m).map(r => r.params),method)
    await page.waitForFunction(() => window.calls.some(r => r.method === 'history.paste'))
    assert.deepEqual(await calls('history.paste'),[{id:'two'}])
    await page.keyboard.press('Shift+ArrowDown')
    await page.locator('.multi').waitFor()
    await page.keyboard.press('Enter')
    assert.deepEqual(await calls('history.pasteMultiple'),[{ids:['two','three'],mode:'JoinWithNewLine',separator:'|'}])
    await page.keyboard.press('Space')
    await page.locator('.preview').waitFor()
    await page.waitForFunction(() => window.calls.some(r => r.method === 'window.resize' && r.params.width === 720))
    assert.deepEqual(await calls('window.resize'),[{width:360,height:520},{width:720,height:520}])
    await page.evaluate(() => window.push('panel:show',{fromHoldSession:true,isTemporaryMode:false}))
    await page.locator('.hold').waitFor()
    await page.locator('.tile[data-highlight=true]').waitFor()
    await page.evaluate(() => {
      window.push('panel:holdStep',{delta:1})
      window.push('panel:holdStep',{delta:-1})
      window.push('panel:holdCommit')
    })
    await page.waitForFunction(() => window.calls.filter(r => r.method === 'history.paste').length === 2)
    assert.deepEqual(await calls('history.paste'),[{id:'two'},{id:'one'}])
    await page.goto(origin + '/?demo=1')
    await page.locator('.tile').first().waitFor()
    assert.equal(await page.evaluate(() => window.calls.length),0)
    checkErrors()
  })
  t.diagnostic('Page errors: '+errors.length+' / console errors: '+consoleErrors.length)
})
