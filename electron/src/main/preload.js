const { contextBridge, ipcRenderer } = require('electron')

contextBridge.exposeInMainWorld('nexora', {
  init: () => ipcRenderer.invoke('app:init'),
  save: (payload) => ipcRenderer.invoke('app:save', payload),
  minimize: () => ipcRenderer.invoke('window:minimize'),
  toggleMaximize: () => ipcRenderer.invoke('window:toggle-maximize'),
  close: () => ipcRenderer.invoke('window:close'),
  isMaximized: () => ipcRenderer.invoke('window:is-maximized'),
  onWindowState: (callback) => {
    const handler = (_event, state) => callback(state)
    ipcRenderer.on('window:state', handler)
    return () => ipcRenderer.removeListener('window:state', handler)
  },
  models: (config) => ipcRenderer.invoke('chat:models', config),
  send: (payload) => ipcRenderer.invoke('chat:send', payload),
  abort: (requestId) => ipcRenderer.invoke('chat:abort', requestId),
  onChatEvent: (callback) => {
    const handler = (_event, payload) => callback(payload)
    ipcRenderer.on('chat:event', handler)
    return () => ipcRenderer.removeListener('chat:event', handler)
  },
  exportData: (payload) => ipcRenderer.invoke('data:export', payload),
  openExternal: (url) => ipcRenderer.invoke('shell:open', url),
  checkUpdate: (options) => ipcRenderer.invoke('app:check-update', options || {}),
  onUpdateStatus: (callback) => {
    const handler = (_event, payload) => callback(payload)
    ipcRenderer.on('update:status', handler)
    return () => ipcRenderer.removeListener('update:status', handler)
  }
})
