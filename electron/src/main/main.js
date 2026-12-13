const { app, BrowserWindow, ipcMain, dialog, shell, nativeTheme } = require('electron')
const path = require('path')
const fs = require('fs')
const http = require('http')
const https = require('https')
const crypto = require('crypto')
const { spawn } = require('child_process')

const RELEASE = {
  version: '8.2.0',
  stage: 'Stage 3 RC3',
  build: '2026121301',
  channel: 'rc',
  label: '8.2.0 · Stage 3 RC3 · Build 2026121301'
}
const UPDATE_ENDPOINT = 'https://nexora-ai.top/api/update/windows'

const DEFAULT_CONFIG = {
  apiBase: 'https://api.nexora-ai.top/v1',
  apiKey: 'nexora-local-2026',
  model: 'nexora-chat',
  systemPrompt: '你是 Nexora Hub 助手，请使用简体中文回答。',
  temperature: 0.7,
  maxTokens: 2048,
  stream: true,
  theme: 'light',
  fontSize: 15,
  compact: false,
  uiRevision: 2
}

let win = null
let storePath = ''
const activeRequests = new Map()

function readStore () {
  try {
    const raw = fs.readFileSync(storePath, 'utf8')
    const data = JSON.parse(raw)
    const saved = data.config || {}
    const config = { ...DEFAULT_CONFIG, ...saved }
    // One-time move to the quieter light surface introduced in 8.2.0.
    if (!saved.uiRevision) {
      config.theme = 'light'
      config.uiRevision = 2
    }
    return {
      config,
      conversations: Array.isArray(data.conversations) ? data.conversations : []
    }
  } catch {
    return { config: { ...DEFAULT_CONFIG }, conversations: [] }
  }
}

function writeStore (payload) {
  const data = {
    config: { ...DEFAULT_CONFIG, ...(payload.config || {}) },
    conversations: Array.isArray(payload.conversations) ? payload.conversations : []
  }
  const tmp = storePath + '.tmp'
  fs.writeFileSync(tmp, JSON.stringify(data, null, 2), 'utf8')
  fs.renameSync(tmp, storePath)
}

function normalizeBase (base) {
  return String(base || '').trim().replace(/\/+$/, '')
}

function requestJson (url, options, body) {
  return new Promise((resolve, reject) => {
    const target = new URL(url)
    const lib = target.protocol === 'https:' ? https : http
    const opts = target.protocol === 'https:'
      ? { ...options, rejectUnauthorized: false }
      : options
    const req = lib.request(target, opts, (res) => {
      const chunks = []
      res.on('data', (c) => chunks.push(c))
      res.on('end', () => {
        const text = Buffer.concat(chunks).toString('utf8')
        if (res.statusCode < 200 || res.statusCode >= 300) {
          reject(new Error(`HTTP ${res.statusCode}: ${text.slice(0, 300)}`))
          return
        }
        try {
          resolve(JSON.parse(text))
        } catch {
          reject(new Error('服务返回了无法解析的内容'))
        }
      })
    })
    req.on('error', reject)
    req.setTimeout(25000, () => req.destroy(new Error('连接超时')))
    if (body) req.write(body)
    req.end()
  })
}

function sendUpdateStatus (phase, text, extra = {}) {
  if (win && !win.isDestroyed()) {
    win.webContents.send('update:status', { phase, text, ...extra })
  }
}

function buildNumber (value) {
  const text = String(value || '').replace(/[^\d]/g, '')
  return text ? Number(text) : 0
}

function downloadToFile (url, destination, onProgress) {
  return new Promise((resolve, reject) => {
    let attempts = 0
    const open = (targetUrl) => {
      const target = new URL(targetUrl)
      const lib = target.protocol === 'https:' ? https : http
      const req = lib.get(target, {
        headers: {
          'User-Agent': `NexoraHub/${app.getVersion()} (Windows)`,
          'Cache-Control': 'no-cache'
        },
        rejectUnauthorized: false
      }, (res) => {
        if ([301, 302, 303, 307, 308].includes(res.statusCode)) {
          const next = new URL(res.headers.location || '', target).toString()
          res.resume()
          attempts += 1
          if (attempts > 5) return reject(new Error('下载跳转次数过多'))
          return open(next)
        }
        if (res.statusCode !== 200) {
          res.resume()
          return reject(new Error(`下载失败 HTTP ${res.statusCode}`))
        }
        const total = Number(res.headers['content-length'] || 0)
        let received = 0
        const output = fs.createWriteStream(destination)
        res.on('data', (chunk) => {
          received += chunk.length
          if (total > 0 && typeof onProgress === 'function') {
            onProgress(Math.min(1, received / total), received, total)
          }
        })
        res.on('error', reject)
        output.on('error', reject)
        output.on('finish', () => output.close(() => resolve({ size: received, total })))
        res.pipe(output)
      })
      req.on('error', reject)
      req.setTimeout(180000, () => req.destroy(new Error('下载超时')))
    }
    open(url)
  })
}

function sha256File (filePath) {
  return new Promise((resolve, reject) => {
    const hash = crypto.createHash('sha256')
    const stream = fs.createReadStream(filePath)
    stream.on('data', (chunk) => hash.update(chunk))
    stream.on('end', () => resolve(hash.digest('hex').toUpperCase()))
    stream.on('error', reject)
  })
}

function launchSilentInstaller (installerPath) {
  const scriptPath = path.join(app.getPath('temp'), `nexora-hub-update-${Date.now()}.ps1`)
  const quoted = installerPath.replace(/'/g, "''")
  const script = [
    `$parentPid = ${process.pid}`,
    'Wait-Process -Id $parentPid -ErrorAction SilentlyContinue',
    'Start-Sleep -Milliseconds 900',
    `Start-Process -FilePath '${quoted}' -ArgumentList '/S' -WindowStyle Hidden`,
    'Remove-Item -LiteralPath $PSCommandPath -Force -ErrorAction SilentlyContinue'
  ].join('\r\n')
  fs.writeFileSync(scriptPath, script, 'utf8')
  const commandLine = `powershell.exe -NoProfile -NonInteractive -ExecutionPolicy Bypass -WindowStyle Hidden -File "${scriptPath.replace(/"/g, '""')}"`
  const wmic = path.join(process.env.SystemRoot || 'C:\\Windows', 'System32', 'wbem', 'WMIC.exe')
  const child = spawn(wmic, ['process', 'call', 'create', commandLine], {
    detached: true,
    stdio: 'ignore',
    windowsHide: true
  })
  child.unref()
}

async function checkForUpdates ({ manual = false } = {}) {
  if (process.platform !== 'win32') {
    if (manual) sendUpdateStatus('unsupported', '当前平台不支持自动安装更新', { manual })
    return { status: 'unsupported' }
  }
  if (!app.isPackaged || process.env.NEXORA_DISABLE_UPDATE === '1') {
    if (manual) sendUpdateStatus('dev', '开发模式不检查更新', { manual })
    return { status: 'dev' }
  }

  sendUpdateStatus('checking', '正在检查更新…', { manual })
  const endpoint = `${UPDATE_ENDPOINT}?current=${encodeURIComponent(RELEASE.build)}&t=${Date.now()}`
  let info
  try {
    info = await requestJson(endpoint, { method: 'GET', headers: { Accept: 'application/json', 'Cache-Control': 'no-cache' } })
  } catch (error) {
    sendUpdateStatus('error', `检查更新失败：${error.message}`, { manual })
    return { status: 'error', message: error.message }
  }

  const remoteBuild = buildNumber(info.build)
  const currentBuild = buildNumber(RELEASE.build)
  if (!remoteBuild) {
    sendUpdateStatus('error', '更新接口没有返回构建号', { manual })
    return { status: 'error', message: 'missing build' }
  }
  if (remoteBuild <= currentBuild) {
    sendUpdateStatus('latest', `已是最新版本 · Build ${RELEASE.build}`, { manual })
    return { status: 'latest', build: RELEASE.build }
  }
  if (!info.url || !info.sha256 || info.silent !== true) {
    sendUpdateStatus('error', '更新包信息不完整', { manual })
    return { status: 'error', message: 'invalid manifest' }
  }

  sendUpdateStatus('available', `发现 Build ${info.build}，准备后台更新…`, { manual, build: String(info.build) })
  const installerPath = path.join(app.getPath('temp'), `NexoraHub-Setup-${info.build}.exe`)
  const expectedSize = Number(info.size || 0)
  let needsDownload = true
  if (fs.existsSync(installerPath) && expectedSize > 0 && fs.statSync(installerPath).size === expectedSize) {
    const cachedHash = await sha256File(installerPath)
    needsDownload = cachedHash !== String(info.sha256).toUpperCase()
  }

  if (needsDownload) {
    if (fs.existsSync(installerPath)) {
      try { fs.unlinkSync(installerPath) } catch { /* ignore */ }
    }
    let lastPercent = -1
    try {
      await downloadToFile(info.url, installerPath, (ratio) => {
        const percent = Math.floor(ratio * 100)
        if (percent >= lastPercent + 10 || percent === 100) {
          lastPercent = percent
          sendUpdateStatus('downloading', `正在下载更新 ${percent}%`, { manual, percent, build: String(info.build) })
        }
      })
    } catch (error) {
      sendUpdateStatus('error', `下载更新失败：${error.message}`, { manual })
      return { status: 'error', message: error.message }
    }
  } else {
    sendUpdateStatus('downloading', '更新包已缓存，正在校验…', { manual, percent: 100, build: String(info.build) })
  }

  const actualSize = fs.statSync(installerPath).size
  if (expectedSize > 0 && actualSize !== expectedSize) {
    sendUpdateStatus('error', '更新包大小不正确', { manual })
    return { status: 'error', message: 'size mismatch' }
  }
  const actualHash = await sha256File(installerPath)
  if (actualHash !== String(info.sha256).toUpperCase()) {
    sendUpdateStatus('error', '更新包校验失败', { manual })
    return { status: 'error', message: 'sha256 mismatch' }
  }

  sendUpdateStatus('installing', `Build ${info.build} 校验通过，正在静默安装并重启…`, { manual, build: String(info.build) })
  launchSilentInstaller(installerPath)
  setTimeout(() => app.quit(), 350)
  return { status: 'installing', build: String(info.build) }
}

function createWindow () {
  const initialTheme = readStore().config.theme
  win = new BrowserWindow({
    width: 1180,
    height: 760,
    minWidth: 880,
    minHeight: 560,
    show: false,
    frame: false,
    title: 'Nexora Hub',
    backgroundColor: initialTheme === 'dark' ? '#1b1b1a' : '#f7f7f5',
    autoHideMenuBar: true,
    webPreferences: {
      preload: path.join(__dirname, 'preload.js'),
      contextIsolation: true,
      nodeIntegration: false,
      spellcheck: false
    }
  })

  win.loadFile(path.join(__dirname, '..', 'renderer', 'index.html'))
  win.once('ready-to-show', () => win.show())

  const sendState = () => {
    if (win && !win.isDestroyed()) {
      win.webContents.send('window:state', { maximized: win.isMaximized() })
    }
  }
  win.on('maximize', sendState)
  win.on('unmaximize', sendState)

  win.webContents.setWindowOpenHandler(({ url }) => {
    if (/^https?:\/\//i.test(url)) shell.openExternal(url)
    return { action: 'deny' }
  })

  win.webContents.on('will-navigate', (event, url) => {
    if (url !== win.webContents.getURL()) {
      event.preventDefault()
      if (/^https?:\/\//i.test(url)) shell.openExternal(url)
    }
  })
}

app.whenReady().then(() => {
  storePath = path.join(app.getPath('userData'), 'store.json')
  fs.mkdirSync(path.dirname(storePath), { recursive: true })
  ipcMain.handle('app:init', () => {
    const store = readStore()
    return {
      ...store,
      version: app.getVersion(),
      versionLabel: RELEASE.label,
      stage: RELEASE.stage,
      build: RELEASE.build,
      channel: RELEASE.channel,
      platform: process.platform
    }
  })
  ipcMain.handle('app:check-update', (_event, options) => checkForUpdates({ manual: Boolean(options && options.manual) }))
  ipcMain.handle('app:save', (_event, payload) => {
    writeStore(payload || {})
    return true
  })
  ipcMain.handle('window:minimize', () => win && win.minimize())
  ipcMain.handle('window:toggle-maximize', () => {
    if (!win) return false
    if (win.isMaximized()) win.unmaximize()
    else win.maximize()
    return win.isMaximized()
  })
  ipcMain.handle('window:close', () => win && win.close())
  ipcMain.handle('window:is-maximized', () => Boolean(win && win.isMaximized()))

  ipcMain.handle('chat:models', async (_event, config) => {
    const base = normalizeBase(config && config.apiBase)
    if (!base) throw new Error('请先填写 API 地址')
    const headers = { Accept: 'application/json' }
    const key = String((config && config.apiKey) || '').trim()
    if (key) headers.Authorization = `Bearer ${key}`
    const data = await requestJson(`${base}/models`, { method: 'GET', headers })
    const list = Array.isArray(data.data) ? data.data : Array.isArray(data.models) ? data.models : []
    return list.map((item) => ({
      id: item.id || item.name || item.model,
      name: item.name || item.display_name || '',
      ownedBy: item.owned_by || item.ownedBy || '',
      available: item.available !== false
    })).filter((item) => item.id)
  })

  ipcMain.handle('chat:send', async (event, payload) => {
    const { requestId, messages, config } = payload || {}
    if (!requestId) throw new Error('缺少请求标识')
    const base = normalizeBase(config && config.apiBase)
    if (!base) throw new Error('请先在设置中填写 API 地址')
    const key = String((config && config.apiKey) || '').trim()
    const headers = {
      'Content-Type': 'application/json',
      Accept: config && config.stream ? 'text/event-stream' : 'application/json'
    }
    if (key) headers.Authorization = `Bearer ${key}`

    const body = JSON.stringify({
      model: config.model || 'nexora-chat',
      messages: Array.isArray(messages) ? messages : [],
      temperature: Number(config.temperature ?? 0.7),
      max_tokens: Number(config.maxTokens ?? 2048),
      stream: Boolean(config.stream)
    })

    const target = new URL(`${base}/chat/completions`)
    const lib = target.protocol === 'https:' ? https : http
    const opts = target.protocol === 'https:'
      ? { method: 'POST', headers, rejectUnauthorized: false }
      : { method: 'POST', headers }
    const req = lib.request(target, opts, (res) => {
      const emit = (type, data) => {
        if (win && !win.isDestroyed()) {
          win.webContents.send('chat:event', { requestId, type, ...data })
        }
      }

      if (res.statusCode < 200 || res.statusCode >= 300) {
        let text = ''
        res.setEncoding('utf8')
        res.on('data', (c) => { text += c })
        res.on('end', () => {
          activeRequests.delete(requestId)
          emit('error', { message: `HTTP ${res.statusCode}: ${text.slice(0, 400)}` })
        })
        return
      }

      const isEventStream = String(res.headers['content-type'] || '').includes('text/event-stream')
      if (!isEventStream) {
        let text = ''
        res.setEncoding('utf8')
        res.on('data', (c) => { text += c })
        res.on('end', () => {
          activeRequests.delete(requestId)
          try {
            const data = JSON.parse(text)
            const content = data.choices?.[0]?.message?.content ?? data.choices?.[0]?.text ?? ''
            if (content) emit('delta', { content: String(content) })
            emit('done', { usage: data.usage || null })
          } catch {
            emit('error', { message: '服务返回了无法解析的内容' })
          }
        })
        return
      }

      let buffer = ''
      let finished = false
      res.setEncoding('utf8')
      res.on('data', (chunk) => {
        buffer += chunk.replace(/\r\n/g, '\n')
        let boundary = buffer.indexOf('\n\n')
        while (boundary !== -1) {
          const raw = buffer.slice(0, boundary)
          buffer = buffer.slice(boundary + 2)
          handleSseEvent(raw, emit, () => { finished = true })
          boundary = buffer.indexOf('\n\n')
        }
      })
      res.on('end', () => {
        if (buffer.trim()) handleSseEvent(buffer, emit, () => { finished = true })
        activeRequests.delete(requestId)
        if (!finished) emit('done', { usage: null })
      })
      res.on('error', (err) => {
        activeRequests.delete(requestId)
        emit('error', { message: err.message })
      })
    })

    activeRequests.set(requestId, req)
    req.on('error', (err) => {
      activeRequests.delete(requestId)
      if (win && !win.isDestroyed()) {
        win.webContents.send('chat:event', { requestId, type: 'error', message: err.message })
      }
    })
    req.setTimeout(180000, () => req.destroy(new Error('请求超时')))
    req.write(body)
    req.end()

    return { started: true }
  })

  ipcMain.handle('chat:abort', (_event, requestId) => {
    const req = activeRequests.get(requestId)
    if (req) {
      activeRequests.delete(requestId)
      req.destroy(new Error('已停止生成'))
      return true
    }
    return false
  })

  ipcMain.handle('data:export', async (_event, payload) => {
    const result = await dialog.showSaveDialog(win, {
      title: '导出会话',
      defaultPath: `nexora-conversations-${new Date().toISOString().slice(0, 10)}.json`,
      filters: [{ name: 'JSON', extensions: ['json'] }]
    })
    if (result.canceled || !result.filePath) return false
    fs.writeFileSync(result.filePath, JSON.stringify(payload, null, 2), 'utf8')
    return true
  })

  ipcMain.handle('shell:open', (_event, url) => {
    if (/^https?:\/\//i.test(String(url))) return shell.openExternal(String(url))
    return false
  })

  createWindow()

  setTimeout(() => {
    checkForUpdates({ manual: false }).catch(() => {})
  }, 5000)

  app.on('activate', () => {
    if (BrowserWindow.getAllWindows().length === 0) createWindow()
  })
})

function handleSseEvent (raw, emit, markDone) {
  const dataLines = raw.split('\n')
    .filter((line) => line.startsWith('data:'))
    .map((line) => line.slice(5).trim())
  if (dataLines.length === 0) return
  const payload = dataLines.join('\n')
  if (payload === '[DONE]') {
    markDone()
    emit('done', { usage: null })
    return
  }
  try {
    const data = JSON.parse(payload)
    const choice = data.choices && data.choices[0]
    const delta = choice?.delta || {}
    const content = delta.content ?? choice?.message?.content ?? choice?.text
    const reasoning = delta.reasoning_content ?? delta.reasoning ?? ''
    if (typeof content === 'string' && content) emit('delta', { content })
    else if (Array.isArray(content)) {
      const text = content.map((part) => part?.text || '').join('')
      if (text) emit('delta', { content: text })
    }
    if (typeof reasoning === 'string' && reasoning) emit('reasoning', { content: reasoning })
    if (data.usage) emit('usage', { usage: data.usage })
    if (choice?.finish_reason) {
      markDone()
      emit('done', { usage: data.usage || null })
    }
  } catch {
    // Ignore keep-alive or non-JSON SSE comments.
  }
}

app.on('window-all-closed', () => {
  if (process.platform !== 'darwin') app.quit()
})

const gotLock = app.requestSingleInstanceLock()
if (!gotLock) app.quit()
else {
  app.on('second-instance', () => {
    if (win) {
      if (win.isMinimized()) win.restore()
      win.focus()
    }
  })
}
