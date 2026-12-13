# Nexora Hub · Electron 客户端

8.2 起的 Windows 桌面客户端。Electron 38，主进程 + 预加载 + 渲染层，不含内嵌浏览器之外的运行时。

## 目录

```
electron/
  package.json
  installer.nsi
  src/main/main.js       主进程：窗口、IPC、模型列表、聊天、更新
  src/main/preload.js    安全暴露 window.nexora
  src/renderer/index.html
  src/renderer/styles.css
  src/renderer/app.js
  src/renderer/vendor/   marked / purify / highlight（本地静态依赖）
```

## 默认连接

- API：`https://api.nexora-ai.top/v1`
- 更新：`https://nexora-ai.top/api/update/windows`
- 模型：`nexora-chat` 为默认，模型列表由服务端返回 40 个。

客户端不依赖家里的 FRP、SAKURATRP 或任何固定内网地址。断网时只影响聊天，不影响本地会话记录。

## 开发

```powershell
npm install
npm start
```

`src/renderer/vendor/` 需要 `marked.min.js`、`purify.min.js`、`highlight.min.js`。可以从本机已有目录复制，或从对应 npm 包取出压缩版放进该目录。

## 打包

```powershell
npm run pack
```

产物在 `dist/Nexora Hub-win32-x64/`。安装包用仓库根目录的 `installer.nsi` 配合 NSIS 生成：

```powershell
makensis installer.nsi
```

版本号在 `package.json`、`installer.nsi` 和 `src/main/main.js` 的 `RELEASE` 中保持一致。当前为 `8.2.0-stage3.rc3+2026121301`，文件版本 `8.2.0.3`。

## 更新

`/api/update/windows` 返回版本、SHA-256、大小和 Cloudflare 下载地址；客户端下载后先校验哈希，再以静默方式运行安装包。更新地址和 API 地址都不是服务端可远程改写的，避免把客户端变成可远控的壳。
