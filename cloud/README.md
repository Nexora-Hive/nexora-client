# Nexora Cloud · Cloudflare Worker

`nexora-hub-api` 是整站的 Cloudflare 入口：官网、网页版、API、更新清单和安装包下载都在同一个 Worker 上。

## 路由

- `nexora-ai.top/*`：官网与静态资源
- `www.nexora-ai.top/*`：同上
- `api.nexora-ai.top`：OpenAI 兼容 API
- `/app/`：Nexora Hub 网页版
- `/v1/models`、`/v1/chat/completions`
- `/api/update/windows`：更新清单
- `/downloads/*`：Worker 从 GitHub Release 取文件并流式回传，用户不需要直连 GitHub

## 部署

```powershell
npm install -g wrangler
wrangler login
wrangler deploy
```

`wrangler.toml` 里已经写好 `account_id`、三条路由和 `PUBLIC_API_KEY`。生产环境建议把 `PUBLIC_API_KEY` 改成 `wrangler secret put PUBLIC_API_KEY`，不要继续用仓库里的默认值。

## 目录

```
cloud/
  src/index.js     Worker 入口、模型表、API、更新与下载代理
  wrangler.toml
  public/          官网、网页版和静态资源（部署时使用）
```

`public/` 没有全部放进这个源码目录；完整静态资源在发布包和 Cloudflare 部署目录中。Worker 本身不依赖家里电脑、FRP 或 SAKURATRP。
