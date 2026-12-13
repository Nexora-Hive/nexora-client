(() => {
  'use strict'

  const $ = (selector, scope = document) => scope.querySelector(selector)
  const $$ = (selector, scope = document) => Array.from(scope.querySelectorAll(selector))
  const uid = () => (crypto.randomUUID ? crypto.randomUUID() : `${Date.now()}-${Math.random().toString(16).slice(2)}`)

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

  const state = {
    config: { ...DEFAULT_CONFIG },
    conversations: [],
    activeId: null,
    models: [],
    streaming: null,
    search: '',
    attachment: null,
    version: '8.2.0',
    versionLabel: '8.2.0 · Stage 3 RC3 · Build 2026121301',
    lastError: ''
  }

  const els = {
    messages: $('#messages'),
    messagesInner: $('#messages-inner'),
    input: $('#input'),
    sendBtn: $('#send-btn'),
    sendIcon: $('.send-icon'),
    stopIcon: $('.stop-icon'),
    composer: $('#composer'),
    conversationList: $('#conversation-list'),
    listEmpty: $('#list-empty'),
    convCount: $('#conv-count'),
    chatTitle: $('#chat-title'),
    chatMeta: $('#chat-meta'),
    modelLabel: $('#model-label'),
    modelPopover: $('#model-popover'),
    modelList: $('#model-list'),
    modelFoot: $('#model-foot'),
    statusDot: $('#status-dot'),
    statusTitle: $('#status-title'),
    statusSub: $('#status-sub'),
    tokenCounter: $('#token-counter'),
    attachChip: $('#attach-chip'),
    settingsModal: $('#settings-modal'),
    settingsNav: $('#settings-nav'),
    updateStatus: $('#update-status'),
    checkUpdate: $('#check-update'),
    keyhint: $('#keyhint')
  }

  const icons = {
    copy: '<svg viewBox="0 0 20 20"><rect x="7" y="7" width="8" height="8" rx="1.5"/><path d="M13 7V5.5A1.5 1.5 0 0 0 11.5 4h-6A1.5 1.5 0 0 0 4 5.5v6A1.5 1.5 0 0 0 5.5 13H7"/></svg>',
    check: '<svg viewBox="0 0 20 20"><path d="M4 10.5l4 4 8-9"/></svg>',
    refresh: '<svg viewBox="0 0 20 20"><path d="M16 7a6 6 0 1 0 .4 5.2M16 3v4h-4"/></svg>',
    user: '<svg viewBox="0 0 20 20"><circle cx="10" cy="7" r="3"/><path d="M4.5 17c.8-3 2.7-4.5 5.5-4.5s4.7 1.5 5.5 4.5"/></svg>',
    bot: '<svg viewBox="0 0 20 20"><rect x="4" y="6" width="12" height="9" rx="2.5"/><path d="M10 3v3M7 10h.01M13 10h.01M7.5 13h5"/></svg>',
    trash: '<svg viewBox="0 0 20 20"><path d="M4 6h12M8 6V4h4v2M6 6l.7 10h6.6L14 6"/></svg>',
    edit: '<svg viewBox="0 0 20 20"><path d="M4 16l1-4 8-8 3 3-8 8-4 1z"/></svg>',
    download: '<svg viewBox="0 0 20 20"><path d="M10 3v9M6 8l4 4 4-4M4 16h12"/></svg>'
  }

  let saveTimer = null
  let streamFrame = null
  let lastAutoScroll = 0

  function activeConversation () {
    return state.conversations.find((item) => item.id === state.activeId) || null
  }

  function persist () {
    clearTimeout(saveTimer)
    saveTimer = setTimeout(() => {
      window.nexora.save({ config: state.config, conversations: state.conversations }).catch(() => {})
    }, 180)
  }

  function applyTheme () {
    const theme = state.config.theme || 'dark'
    const resolved = theme === 'system'
      ? (window.matchMedia('(prefers-color-scheme: light)').matches ? 'light' : 'dark')
      : theme
    document.body.dataset.theme = resolved
    document.documentElement.style.setProperty('--fs-body', `${state.config.fontSize || 15}px`)
    document.body.classList.toggle('compact', Boolean(state.config.compact))
  }

  function formatTime (timestamp) {
    const date = new Date(timestamp)
    const diff = Date.now() - date.getTime()
    if (diff < 60_000) return '刚刚'
    if (diff < 3_600_000) return `${Math.floor(diff / 60_000)} 分钟`
    if (diff < 86_400_000) return `${Math.floor(diff / 3_600_000)} 小时`
    if (diff < 7 * 86_400_000) return `${Math.floor(diff / 86_400_000)} 天`
    return `${date.getMonth() + 1}/${date.getDate()}`
  }

  function truncateTitle (text) {
    const clean = String(text || '').replace(/\s+/g, ' ').trim()
    return clean.length > 26 ? `${clean.slice(0, 26)}…` : clean || '新对话'
  }

  function displayModel (id) {
    if (id === 'nexora-chat') return 'Nexora Hub'
    const model = state.models.find((item) => item.id === id)
    if (model && model.name) return model.name
    return id || 'Nexora Hub'
  }

  function escapeHtml (text) {
    return String(text)
      .replaceAll('&', '&amp;')
      .replaceAll('<', '&lt;')
      .replaceAll('>', '&gt;')
      .replaceAll('"', '&quot;')
  }

  function renderMarkdown (text) {
    if (!window.marked || !window.DOMPurify) return `<p>${escapeHtml(text)}</p>`
    try {
      const html = window.marked.parse(String(text || ''), { gfm: true, breaks: true })
      return window.DOMPurify.sanitize(html, { USE_PROFILES: { html: true } })
    } catch {
      return `<p>${escapeHtml(text)}</p>`
    }
  }

  function decorateCode (root) {
    $$('pre', root).forEach((pre) => {
      if (pre.dataset.decorated === '1') return
      const code = $('code', pre)
      if (!code) return
      pre.dataset.decorated = '1'
      const languageClass = Array.from(code.classList).find((name) => name.startsWith('language-'))
      const language = languageClass ? languageClass.replace('language-', '') : '文本'
      const head = document.createElement('div')
      head.className = 'code-head'
      head.innerHTML = `<span>${escapeHtml(language)}</span><button class="code-copy" type="button">${icons.copy}<span>复制</span></button>`
      pre.insertBefore(head, code)
      if (window.hljs) {
        try { window.hljs.highlightElement(code) } catch { /* unknown language */ }
      }
    })
  }

  function paintAssistant (container, message, streaming = false) {
    const reasoning = message.reasoning
      ? `<details class="reasoning" ${streaming ? 'open' : ''}><summary>思考过程</summary><div>${renderMarkdown(message.reasoning)}</div></details>`
      : ''
    const body = message.content
      ? renderMarkdown(message.content)
      : (streaming ? '<span class="thinking"><i></i><i></i><i></i></span>' : '')
    container.innerHTML = reasoning + body
    decorateCode(container)
    if (streaming) {
      const cursor = document.createElement('span')
      cursor.className = 'stream-cursor'
      container.appendChild(cursor)
    }
    if (message.error) {
      const error = document.createElement('div')
      error.className = 'message-error'
      error.textContent = message.error
      container.appendChild(error)
    }
  }

  function messageTemplate (message, index, conversation) {
    const isUser = message.role === 'user'
    const isLast = index === conversation.messages.length - 1
    if (isUser) {
      const attachment = message.attachment
        ? `<div class="attach-chip">${escapeHtml(message.attachment.name)}</div>`
        : ''
      return `
        <article class="message message-user" data-msg-id="${message.id}">
          <div class="message-body">
            <div class="user-bubble">${escapeHtml(message.content)}</div>
            ${attachment}
            <div class="message-actions">
              <button class="msg-action" data-action="copy-message" data-id="${message.id}">${icons.copy}<span>复制</span></button>
            </div>
          </div>
        </article>`
    }
    return `
      <article class="message message-assistant" data-msg-id="${message.id}">
        <div class="message-avatar">N</div>
        <div class="message-body">
          <div class="message-meta"><strong>Nexora</strong><span>${escapeHtml(displayModel(message.model || state.config.model))}</span></div>
          <div class="assistant-content"></div>
          <div class="message-actions">
            <button class="msg-action" data-action="copy-message" data-id="${message.id}">${icons.copy}<span>复制</span></button>
            ${isLast ? `<button class="msg-action" data-action="regenerate">${icons.refresh}<span>重新生成</span></button>` : ''}
          </div>
        </div>
      </article>`
  }

  function renderMessages () {
    const conversation = activeConversation()
    if (!conversation || conversation.messages.length === 0) {
      els.messagesInner.innerHTML = emptyStateTemplate()
      return
    }
    els.messagesInner.innerHTML = conversation.messages.map((message, index) =>
      messageTemplate(message, index, conversation)
    ).join('')

    conversation.messages.forEach((message) => {
      if (message.role !== 'assistant') return
      const node = $(`[data-msg-id="${message.id}"] .assistant-content`, els.messagesInner)
      if (node) paintAssistant(node, message, Boolean(state.streaming && state.streaming.msgId === message.id))
    })
    scrollToBottom(true)
  }

  function emptyStateTemplate () {
    return `
      <div class="empty-state">
        <div class="empty-mark"><svg viewBox="0 0 32 32"><path d="M8 24V8l16 16V8"/></svg></div>
        <h2>今天想聊点什么？</h2>
        <p>Nexora Hub 已连接到 Nexora Hub 推理服务。</p>
        <div class="prompt-grid">
          <button class="prompt-card" data-prompt="帮我把一个模糊的想法梳理成清晰的执行步骤。">
            <strong>梳理一个想法</strong>
            <span>从模糊到可执行</span>
          </button>
          <button class="prompt-card" data-prompt="写一个 Python 脚本，读取目录下的 CSV 并汇总统计。">
            <strong>写一段代码</strong>
            <span>带解释，可直接运行</span>
          </button>
          <button class="prompt-card" data-prompt="用通俗的语言解释一下什么是向量数据库。">
            <strong>解释一个概念</strong>
            <span>从直觉到细节</span>
          </button>
          <button class="prompt-card" data-prompt="把下面这段文字压缩成三条要点：\n\n">
            <strong>总结一段文字</strong>
            <span>保留关键信息</span>
          </button>
        </div>
      </div>`
  }

  function renderSidebar () {
    const query = state.search.trim().toLowerCase()
    const list = [...state.conversations]
      .sort((a, b) => b.updatedAt - a.updatedAt)
      .filter((item) => !query || item.title.toLowerCase().includes(query) || item.messages.some((m) => String(m.content).toLowerCase().includes(query)))

    els.convCount.textContent = String(state.conversations.length)
    els.listEmpty.hidden = list.length > 0 || Boolean(query)
    if (query && list.length === 0) {
      els.conversationList.innerHTML = '<div class="list-empty">没有匹配的对话。</div>'
      return
    }
    els.conversationList.innerHTML = list.map((item) => `
      <button class="conv-item ${item.id === state.activeId ? 'active' : ''}" data-conv-id="${item.id}">
        <span class="conv-dot"></span>
        <span class="conv-title">${escapeHtml(item.title)}</span>
        <span class="conv-time">${formatTime(item.updatedAt)}</span>
      </button>`).join('')
  }

  function renderHeader () {
    const conversation = activeConversation()
    els.chatTitle.textContent = conversation ? conversation.title : '新对话'
    const count = conversation ? conversation.messages.filter((m) => m.role === 'user').length : 0
    els.chatMeta.textContent = `${displayModel(state.config.model)}${count ? ` · ${count} 轮` : ''}`
    els.modelLabel.textContent = displayModel(state.config.model)
    const chars = conversation
      ? conversation.messages.reduce((sum, m) => sum + String(m.content || '').length, 0)
      : 0
    els.tokenCounter.textContent = chars ? `${chars.toLocaleString('zh-CN')} 字符` : ''
    if (conversation) conversation.model = state.config.model
  }

  function renderAll () {
    applyTheme()
    renderSidebar()
    renderMessages()
    renderHeader()
    renderModelList()
    updateSendState()
  }

  function renderModelList () {
    const models = state.models.length ? state.models : [{ id: state.config.model }]
    els.modelList.innerHTML = models.map((model) => {
      const unavailable = model.available === false
      const meta = [model.ownedBy, unavailable ? '未部署' : ''].filter(Boolean).join(' · ')
      return `
      <button class="model-option ${model.id === state.config.model ? 'selected' : ''} ${unavailable ? 'unavailable' : ''}" data-model="${escapeHtml(model.id)}" ${unavailable ? 'disabled' : ''} title="${unavailable ? '这个模型还没部署到本地节点' : ''}">
        <span>
          ${escapeHtml(displayModel(model.id))}
          ${meta ? `<small>${escapeHtml(meta)}</small>` : ''}
        </span>
        <span class="check">${icons.check}</span>
      </button>`
    }).join('')
    const usable = models.filter((model) => model.available !== false).length
    els.modelFoot.textContent = state.lastError
      ? state.lastError
      : `${state.config.apiBase} · ${models.length} 个模型 · ${usable} 个可用`
  }

  function scrollToBottom (force = false) {
    const now = performance.now()
    if (!force && now - lastAutoScroll < 120) return
    lastAutoScroll = now
    const distance = els.messages.scrollHeight - els.messages.scrollTop - els.messages.clientHeight
    if (force || distance < 160) els.messages.scrollTop = els.messages.scrollHeight
  }

  function updateSendState () {
    const streaming = Boolean(state.streaming)
    els.sendIcon.hidden = streaming
    els.stopIcon.hidden = !streaming
    els.sendBtn.disabled = streaming ? false : (!els.input.value.trim() && !state.attachment)
    els.sendBtn.title = streaming ? '停止生成' : '发送'
    els.sendBtn.setAttribute('aria-label', streaming ? '停止生成' : '发送')
    els.keyhint.textContent = streaming ? '生成中…' : 'Enter 发送'
  }

  function autoResize () {
    els.input.style.height = 'auto'
    els.input.style.height = `${Math.min(els.input.scrollHeight, 190)}px`
  }

  function createConversation (firstText) {
    const now = Date.now()
    const conversation = {
      id: uid(),
      title: truncateTitle(firstText),
      createdAt: now,
      updatedAt: now,
      model: state.config.model,
      messages: []
    }
    state.conversations.unshift(conversation)
    state.activeId = conversation.id
    return conversation
  }

  function buildApiMessages (conversation) {
    const messages = []
    if (state.config.systemPrompt.trim()) {
      messages.push({ role: 'system', content: state.config.systemPrompt.trim() })
    }
    conversation.messages.forEach((message) => {
      if (!message.content && !message.attachment) return
      if (message.role === 'assistant' && message.pending) return
      let content = message.content
      if (message.role === 'user' && message.attachment) {
        content += `\n\n[附件：${message.attachment.name}]\n\`\`\`\n${message.attachment.content}\n\`\`\``
      }
      messages.push({ role: message.role, content })
    })
    return messages
  }

  async function sendMessage () {
    if (state.streaming) return
    const text = els.input.value.trim()
    const attachment = state.attachment
    if (!text && !attachment) return

    let conversation = activeConversation()
    if (!conversation) conversation = createConversation(text || attachment.name)

    const now = Date.now()
    const userMessage = {
      id: uid(),
      role: 'user',
      content: text,
      attachment,
      createdAt: now
    }
    const assistantMessage = {
      id: uid(),
      role: 'assistant',
      content: '',
      reasoning: '',
      model: state.config.model,
      createdAt: now,
      pending: true,
      usage: null,
      error: ''
    }
    conversation.messages.push(userMessage, assistantMessage)
    conversation.updatedAt = now
    if (conversation.title === '新对话') conversation.title = truncateTitle(text || attachment.name)

    els.input.value = ''
    state.attachment = null
    els.attachChip.hidden = true
    els.attachChip.textContent = ''
    autoResize()

    state.streaming = { id: uid(), convId: conversation.id, msgId: assistantMessage.id, aborted: false }
    renderAll()
    els.input.focus()

    try {
      await window.nexora.send({
        requestId: state.streaming.id,
        messages: buildApiMessages(conversation),
        config: { ...state.config, model: conversation.model || state.config.model }
      })
    } catch (error) {
      finishStreaming({ error: error.message || '请求失败' })
    }
  }

  function handleChatEvent (event) {
    if (!state.streaming || event.requestId !== state.streaming.id) return
    const conversation = state.conversations.find((item) => item.id === state.streaming.convId)
    if (!conversation) return
    const message = conversation.messages.find((item) => item.id === state.streaming.msgId)
    if (!message) return

    if (event.type === 'delta') {
      message.content += event.content || ''
      scheduleStreamPaint(message)
    } else if (event.type === 'reasoning') {
      message.reasoning += event.content || ''
      scheduleStreamPaint(message)
    } else if (event.type === 'usage') {
      message.usage = event.usage || null
    } else if (event.type === 'done') {
      if (event.usage) message.usage = event.usage
      finishStreaming()
    } else if (event.type === 'error') {
      if (state.streaming.aborted) finishStreaming()
      else finishStreaming({ error: event.message || '请求失败' })
    }
  }

  function scheduleStreamPaint (message) {
    if (streamFrame) return
    streamFrame = requestAnimationFrame(() => {
      streamFrame = null
      if (!state.streaming || state.streaming.msgId !== message.id) return
      const node = $(`[data-msg-id="${message.id}"] .assistant-content`, els.messagesInner)
      if (node) {
        paintAssistant(node, message, true)
        scrollToBottom()
      } else {
        renderMessages()
      }
    })
  }

  function finishStreaming (options = {}) {
    if (!state.streaming) return
    if (streamFrame) {
      cancelAnimationFrame(streamFrame)
      streamFrame = null
    }
    const conversation = state.conversations.find((item) => item.id === state.streaming.convId)
    const message = conversation && conversation.messages.find((item) => item.id === state.streaming.msgId)
    if (message) {
      message.pending = false
      if (options.error) message.error = options.error
      if (!message.content && !options.error) message.error = '服务没有返回内容'
      if (conversation) conversation.updatedAt = Date.now()
    }
    state.streaming = null
    renderMessages()
    renderSidebar()
    renderHeader()
    updateSendState()
    persist()
    els.input.focus()
  }

  function abortStreaming () {
    if (!state.streaming) return
    state.streaming.aborted = true
    window.nexora.abort(state.streaming.id).catch(() => {})
    finishStreaming()
  }

  async function loadModels (options = {}) {
    const { silent = false } = options
    try {
      const models = await window.nexora.models(state.config)
      state.models = models
      state.lastError = ''
      const usable = models.filter((m) => m.available !== false)
      const currentUsable = usable.some((m) => m.id === state.config.model)
      if (!currentUsable) {
        const fallback = usable.find((m) => m.id === 'nexora-chat') || usable[0]
        if (fallback) state.config.model = fallback.id
      }
      setConnection(true)
      renderModelList()
      populateModelSelect()
      renderHeader()
      persist()
      if (!silent) toast(`已获取 ${models.length} 个模型，${usable.length} 个可用`, 'ok')
      return models
    } catch (error) {
      state.lastError = error.message || '连接失败'
      setConnection(false)
      renderModelList()
      if (!silent) toast(state.lastError, 'bad')
      return []
    }
  }

  function setConnection (online) {
    els.statusDot.classList.toggle('online', online)
    els.statusDot.classList.toggle('offline', !online)
    els.statusTitle.textContent = online ? '服务已连接' : '服务未连接'
    let host = state.config.apiBase
    try { host = new URL(state.config.apiBase).host } catch { /* keep raw */ }
    els.statusSub.textContent = online ? host : '点击检查连接'
  }

  function toast (text, kind = '') {
    const node = document.createElement('div')
    node.className = `toast ${kind}`.trim()
    node.textContent = text
    $('#toast-stack').appendChild(node)
    setTimeout(() => {
      node.style.opacity = '0'
      node.style.transform = 'translateY(4px)'
      setTimeout(() => node.remove(), 180)
    }, 2600)
  }

  function handleUpdateStatus (payload) {
    if (!payload) return
    if (els.updateStatus && payload.text) els.updateStatus.textContent = payload.text
    if (payload.phase === 'installing') toast(payload.text, 'good')
    else if (payload.manual && payload.phase === 'latest') toast(payload.text, 'good')
    else if (payload.manual && payload.phase === 'error') toast(payload.text, 'bad')
  }

  async function checkForUpdates () {
    if (!window.nexora || typeof window.nexora.checkUpdate !== 'function') {
      toast('当前版本不支持自动更新', 'bad')
      return
    }
    if (els.updateStatus) els.updateStatus.textContent = '正在检查更新…'
    try {
      await window.nexora.checkUpdate({ manual: true })
    } catch (error) {
      handleUpdateStatus({ phase: 'error', text: `检查更新失败：${error.message}`, manual: true })
    }
  }

  function openSettings () {
    fillSettings()
    els.settingsModal.hidden = false
    switchSettingsTab('general')
    setTimeout(() => $('#set-api-base').focus(), 60)
  }

  function closeSettings () {
    collectSettings()
    els.settingsModal.hidden = true
    persist()
    applyTheme()
    renderHeader()
  }

  function switchSettingsTab (tab) {
    $$('.settings-nav button').forEach((button) => button.classList.toggle('active', button.dataset.tab === tab))
    $$('.settings-pane').forEach((pane) => pane.classList.toggle('active', pane.dataset.pane === tab))
  }

  function fillSettings () {
    $('#set-api-base').value = state.config.apiBase
    $('#set-api-key').value = state.config.apiKey
    $('#set-api-key').type = 'password'
    $('#toggle-key').textContent = '显示'
    $('#set-system-prompt').value = state.config.systemPrompt
    $('#set-temperature').value = state.config.temperature
    $('#temp-value').textContent = Number(state.config.temperature).toFixed(1)
    $('#set-max-tokens').value = state.config.maxTokens
    $('#set-stream').checked = Boolean(state.config.stream)
    $('#set-theme').value = state.config.theme
    $('#set-font-size').value = state.config.fontSize
    $('#font-value').textContent = `${state.config.fontSize}px`
    $('#set-compact').checked = Boolean(state.config.compact)
    populateModelSelect()
    $('#about-version').textContent = state.versionLabel || `版本 ${state.version}`
    $('#about-api').textContent = state.config.apiBase
    $('#about-model').textContent = displayModel(state.config.model)
  }

  function collectSettings () {
    state.config.apiBase = $('#set-api-base').value.trim().replace(/\/+$/, '')
    state.config.apiKey = $('#set-api-key').value.trim()
    state.config.systemPrompt = $('#set-system-prompt').value
    state.config.temperature = Number($('#set-temperature').value)
    state.config.maxTokens = Number($('#set-max-tokens').value) || 2048
    state.config.stream = $('#set-stream').checked
    state.config.theme = $('#set-theme').value
    state.config.fontSize = Number($('#set-font-size').value) || 15
    state.config.compact = $('#set-compact').checked
    state.config.model = $('#set-model').value || state.config.model
    persist()
  }

  function populateModelSelect () {
    const select = $('#set-model')
    if (!select) return
    const usable = state.models.filter((model) => model.available !== false)
    const list = usable.length ? usable : state.models
    const ids = list.length ? list.map((model) => model.id) : [state.config.model]
    if (!ids.includes(state.config.model)) ids.unshift(state.config.model)
    select.innerHTML = ids.map((id) => `<option value="${escapeHtml(id)}">${escapeHtml(displayModel(id))}</option>`).join('')
    select.value = state.config.model
  }

  async function testConnection () {
    collectSettings()
    const result = $('#test-result')
    result.className = 'test-result'
    result.textContent = '正在连接…'
    try {
      const models = await window.nexora.models(state.config)
      state.models = models
      state.lastError = ''
      setConnection(true)
      populateModelSelect()
      renderModelList()
      result.className = 'test-result ok'
      result.textContent = `连接成功 · ${models.length} 个模型 / ${models.filter((m) => m.available !== false).length} 个可用`
      toast('连接成功', 'ok')
    } catch (error) {
      setConnection(false)
      result.className = 'test-result bad'
      result.textContent = error.message || '连接失败'
      toast('连接失败', 'bad')
    }
  }

  function newChat () {
    if (state.streaming) abortStreaming()
    state.activeId = null
    state.attachment = null
    els.attachChip.hidden = true
    els.input.value = ''
    autoResize()
    renderAll()
    els.input.focus()
    closeMobileSidebar()
  }

  function selectConversation (id) {
    if (state.streaming) abortStreaming()
    state.activeId = id
    state.attachment = null
    els.attachChip.hidden = true
    renderAll()
    closeMobileSidebar()
  }

  function deleteConversation (id) {
    const conversation = state.conversations.find((item) => item.id === id)
    if (!conversation) return
    if (!confirm(`删除对话「${conversation.title}」？`)) return
    state.conversations = state.conversations.filter((item) => item.id !== id)
    if (state.activeId === id) state.activeId = null
    renderAll()
    persist()
    toast('已删除对话')
  }

  function regenerate () {
    if (state.streaming) return
    const conversation = activeConversation()
    if (!conversation) return
    let lastAssistant = -1
    for (let i = conversation.messages.length - 1; i >= 0; i -= 1) {
      if (conversation.messages[i].role === 'assistant') { lastAssistant = i; break }
    }
    if (lastAssistant === -1) return
    conversation.messages.splice(lastAssistant, 1)
    const lastUser = [...conversation.messages].reverse().find((message) => message.role === 'user')
    if (!lastUser) return
    renderMessages()
    sendMessageFromHistory(lastUser)
  }

  async function sendMessageFromHistory (userMessage) {
    const conversation = activeConversation()
    if (!conversation) return
    const assistantMessage = {
      id: uid(),
      role: 'assistant',
      content: '',
      reasoning: '',
      model: state.config.model,
      createdAt: Date.now(),
      pending: true,
      usage: null,
      error: ''
    }
    conversation.messages.push(assistantMessage)
    state.streaming = { id: uid(), convId: conversation.id, msgId: assistantMessage.id, aborted: false }
    renderAll()
    try {
      await window.nexora.send({
        requestId: state.streaming.id,
        messages: buildApiMessages(conversation),
        config: { ...state.config }
      })
    } catch (error) {
      finishStreaming({ error: error.message || '请求失败' })
    }
  }

  async function copyText (text) {
    try {
      if (navigator.clipboard && window.isSecureContext) {
        await navigator.clipboard.writeText(text)
      } else {
        const helper = document.createElement('textarea')
        helper.value = text
        helper.style.position = 'fixed'
        helper.style.opacity = '0'
        document.body.appendChild(helper)
        helper.select()
        document.execCommand('copy')
        helper.remove()
      }
      toast('已复制', 'ok')
    } catch {
      toast('复制失败', 'bad')
    }
  }

  function openMobileSidebar () {
    $('#sidebar').classList.add('open')
    $('#sidebar-scrim').classList.add('open')
  }

  function closeMobileSidebar () {
    $('#sidebar').classList.remove('open')
    $('#sidebar-scrim').classList.remove('open')
  }

  function closePopovers () {
    els.modelPopover.classList.remove('open')
    $('#chat-menu-popover').classList.remove('open')
    $('#model-pill').setAttribute('aria-expanded', 'false')
  }

  function toggleModelPopover () {
    const open = !els.modelPopover.classList.contains('open')
    closePopovers()
    if (open) {
      renderModelList()
      els.modelPopover.classList.add('open')
      $('#model-pill').setAttribute('aria-expanded', 'true')
      if (!state.models.length) loadModels({ silent: true })
    }
  }

  function bindEvents () {
    window.nexora.onChatEvent(handleChatEvent)
    if (typeof window.nexora.onUpdateStatus === 'function') {
      window.nexora.onUpdateStatus(handleUpdateStatus)
    }
    window.nexora.onWindowState(({ maximized }) => {
      const button = $('#win-max')
      button.title = maximized ? '还原' : '最大化'
    })

    $('#win-min').addEventListener('click', () => window.nexora.minimize())
    $('#win-max').addEventListener('click', () => window.nexora.toggleMaximize())
    $('#win-close').addEventListener('click', () => window.nexora.close())

    $('#new-chat').addEventListener('click', newChat)
    $('#open-settings').addEventListener('click', openSettings)
    if (els.checkUpdate) els.checkUpdate.addEventListener('click', checkForUpdates)
    $('#settings-close').addEventListener('click', closeSettings)
    $$('[data-close-settings]').forEach((node) => node.addEventListener('click', closeSettings))

    els.settingsNav.addEventListener('click', (event) => {
      const button = event.target.closest('button[data-tab]')
      if (button) switchSettingsTab(button.dataset.tab)
    })

    els.conversationList.addEventListener('click', (event) => {
      const button = event.target.closest('[data-conv-id]')
      if (button) selectConversation(button.dataset.convId)
    })

    $('#search').addEventListener('input', (event) => {
      state.search = event.target.value
      renderSidebar()
    })

    els.input.addEventListener('input', () => {
      autoResize()
      updateSendState()
    })

    els.input.addEventListener('keydown', (event) => {
      if (event.key === 'Enter' && !event.shiftKey && !event.isComposing) {
        event.preventDefault()
        if (state.streaming) return
        sendMessage()
      }
    })

    els.sendBtn.addEventListener('click', () => {
      if (state.streaming) abortStreaming()
      else sendMessage()
    })

    $('#model-pill').addEventListener('click', (event) => {
      event.stopPropagation()
      toggleModelPopover()
    })

    $('#refresh-models').addEventListener('click', (event) => {
      event.stopPropagation()
      loadModels()
    })

    els.modelList.addEventListener('click', (event) => {
      const option = event.target.closest('[data-model]')
      if (!option) return
      state.config.model = option.dataset.model
      const conversation = activeConversation()
      if (conversation) conversation.model = state.config.model
      renderHeader()
      renderModelList()
      populateModelSelect()
      persist()
      closePopovers()
    })

    $('#chat-menu').addEventListener('click', (event) => {
      event.stopPropagation()
      const menu = $('#chat-menu-popover')
      const open = !menu.classList.contains('open')
      closePopovers()
      if (open) menu.classList.add('open')
    })

    $('#chat-menu-popover').addEventListener('click', async (event) => {
      const button = event.target.closest('button[data-action]')
      if (!button) return
      const conversation = activeConversation()
      if (!conversation) {
        toast('当前没有对话')
        return
      }
      closePopovers()
      if (button.dataset.action === 'rename') {
        const title = prompt('重命名对话', conversation.title)
        if (title && title.trim()) {
          conversation.title = title.trim().slice(0, 60)
          conversation.updatedAt = Date.now()
          renderAll()
          persist()
        }
      } else if (button.dataset.action === 'export') {
        await window.nexora.exportData({ conversations: [conversation] })
        toast('已导出', 'ok')
      } else if (button.dataset.action === 'delete') {
        deleteConversation(conversation.id)
      }
    })

    document.addEventListener('click', (event) => {
      if (event.target.closest('#model-pill') || event.target.closest('#model-popover')) return
      if (!event.target.closest('.chat-header-actions')) closePopovers()
    })

    els.messagesInner.addEventListener('click', (event) => {
      const promptCard = event.target.closest('[data-prompt]')
      if (promptCard) {
        els.input.value = promptCard.dataset.prompt
        autoResize()
        updateSendState()
        els.input.focus()
        return
      }

      const codeCopy = event.target.closest('.code-copy')
      if (codeCopy) {
        const code = $('code', codeCopy.closest('pre'))
        if (code) {
          copyText(code.textContent)
          codeCopy.innerHTML = `${icons.check}<span>已复制</span>`
          setTimeout(() => { codeCopy.innerHTML = `${icons.copy}<span>复制</span>` }, 1500)
        }
        return
      }

      const link = event.target.closest('a[href]')
      if (link && /^https?:\/\//i.test(link.href)) {
        event.preventDefault()
        window.nexora.openExternal(link.href)
        return
      }

      const action = event.target.closest('[data-action]')
      if (!action) return
      if (action.dataset.action === 'copy-message') {
        const conversation = activeConversation()
        const message = conversation && conversation.messages.find((m) => m.id === action.dataset.id)
        if (message) copyText(message.content)
      } else if (action.dataset.action === 'regenerate') {
        regenerate()
      }
    })

    $('#attach-btn').addEventListener('click', () => {
      const picker = document.createElement('input')
      picker.type = 'file'
      picker.accept = '.txt,.md,.markdown,.json,.csv,.log,.js,.ts,.jsx,.tsx,.py,.html,.css,.xml,.yaml,.yml,.ini,.toml'
      picker.addEventListener('change', async () => {
        const file = picker.files && picker.files[0]
        if (!file) return
        if (file.size > 512 * 1024) {
          toast('附件请小于 512 KB', 'bad')
          return
        }
        const content = await file.text()
        state.attachment = { name: file.name, content }
        els.attachChip.textContent = file.name
        els.attachChip.hidden = false
        updateSendState()
        els.input.focus()
      })
      picker.click()
    })

    $('#connection-card').addEventListener('click', async () => {
      toast('正在检查服务…')
      const models = await loadModels({ silent: true })
      if (models.length) toast(`连接正常 · ${models.length} 个模型`, 'ok')
      else toast(state.lastError || '连接失败', 'bad')
    })

    $('#toggle-key').addEventListener('click', () => {
      const input = $('#set-api-key')
      const show = input.type === 'password'
      input.type = show ? 'text' : 'password'
      $('#toggle-key').textContent = show ? '隐藏' : '显示'
    })

    $('#load-models').addEventListener('click', async () => {
      collectSettings()
      const models = await loadModels({ silent: true })
      if (models.length) {
        $('#test-result').className = 'test-result ok'
        $('#test-result').textContent = `已拉取 ${models.length} 个模型`
        populateModelSelect()
      }
    })

    $('#test-connection').addEventListener('click', testConnection)

    $('#set-temperature').addEventListener('input', (event) => {
      $('#temp-value').textContent = Number(event.target.value).toFixed(1)
      state.config.temperature = Number(event.target.value)
      persist()
    })

    $('#set-font-size').addEventListener('input', (event) => {
      $('#font-value').textContent = `${event.target.value}px`
      state.config.fontSize = Number(event.target.value)
      applyTheme()
      persist()
    })

    $('#set-theme').addEventListener('change', (event) => {
      state.config.theme = event.target.value
      applyTheme()
      persist()
    })

    $('#set-compact').addEventListener('change', (event) => {
      state.config.compact = event.target.checked
      applyTheme()
      persist()
    })

    $('#set-model').addEventListener('change', (event) => {
      state.config.model = event.target.value
      renderHeader()
      persist()
    })

    $('#export-all').addEventListener('click', async () => {
      const ok = await window.nexora.exportData({ conversations: state.conversations })
      if (ok) toast('已导出全部会话', 'ok')
    })

    $('#clear-all').addEventListener('click', () => {
      if (!state.conversations.length) {
        toast('没有可清空的会话')
        return
      }
      if (!confirm(`确定清空全部 ${state.conversations.length} 个对话？此操作不可撤销。`)) return
      state.conversations = []
      state.activeId = null
      renderAll()
      persist()
      toast('已清空全部会话')
    })

    $('#sidebar-open').addEventListener('click', openMobileSidebar)
    $('#sidebar-close').addEventListener('click', closeMobileSidebar)
    $('#sidebar-scrim').addEventListener('click', closeMobileSidebar)

    document.addEventListener('keydown', (event) => {
      const mod = event.ctrlKey || event.metaKey
      if (mod && event.key.toLowerCase() === 'n') {
        event.preventDefault()
        newChat()
      } else if (mod && event.key === ',') {
        event.preventDefault()
        openSettings()
      } else if (mod && event.key.toLowerCase() === 'k') {
        event.preventDefault()
        $('#search').focus()
      } else if (event.key === '/' && !['INPUT', 'TEXTAREA', 'SELECT'].includes(document.activeElement.tagName)) {
        event.preventDefault()
        $('#search').focus()
      } else if (event.key === 'Escape') {
        if (!els.settingsModal.hidden) closeSettings()
        else {
          closePopovers()
          closeMobileSidebar()
        }
      }
    })

    window.matchMedia('(prefers-color-scheme: light)').addEventListener('change', () => {
      if (state.config.theme === 'system') applyTheme()
    })
  }

  async function bootstrap () {
    try {
      const data = await window.nexora.init()
      state.config = { ...DEFAULT_CONFIG, ...(data.config || {}) }
      state.conversations = (Array.isArray(data.conversations) ? data.conversations : []).map((conversation) => ({
        ...conversation,
        messages: Array.isArray(conversation.messages) ? conversation.messages : []
      }))
      if (state.conversations.length) {
        const latest = [...state.conversations].sort((a, b) => b.updatedAt - a.updatedAt)[0]
        state.activeId = latest.id
      }
      state.version = data.version || '8.2.0'
      state.versionLabel = data.versionLabel || `版本 ${state.version}`
    } catch (error) {
      toast('本地数据加载失败', 'bad')
    }

    applyTheme()
    bindEvents()
    renderAll()
    autoResize()
    setConnection(false)
    loadModels({ silent: true })
    setTimeout(() => els.input.focus(), 120)
  }

  bootstrap()
})()
