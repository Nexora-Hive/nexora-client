import models from "../models.json";

const CORS = {
  "Access-Control-Allow-Origin": "*",
  "Access-Control-Allow-Methods": "GET,POST,OPTIONS",
  "Access-Control-Allow-Headers": "Content-Type,Authorization,Accept",
  "Access-Control-Max-Age": "86400",
};

const ENDPOINTS = {
  "free-ai-1": { base: "https://api.apiaifree.com/v1", kind: "openai" },
  "free-ai-2": { base: "https://api.apisfreellm.com/v1", kind: "openai" },
  "free-ai-3": { base: "https://api.freeapiai.com/v1", kind: "openai" },
  "free-ai-4": { base: "https://api.apillmfree.com/v1", kind: "openai" },
  pollinations: { base: "https://text.pollinations.ai/openai", kind: "direct" },
};

const FALLBACK_ORDER = ["free-ai-2", "free-ai-3", "free-ai-4", "pollinations", "free-ai-1"];

const RELEASE = {
  version: "8.2.0",
  stage: "Stage 3 RC3",
  build: "2026121301",
  release: "8.2.0-stage3.rc3+2026121301",
  label: "8.2.0 · Stage 3 RC3 · Build 2026121301",
  tag: "v8.2.0-stage3-rc3-b2026121301",
  setup: "NexoraHub-Setup-8.2.0-stage3-rc3-b2026121301.exe",
  sha256: "EB894605419E40725A2AD1F466F13C96616E6F45ACA5EE14FB9FBFDBDEC61DE0",
  size: 88560578,
};

const DOWNLOADS = {
  [RELEASE.setup.toLowerCase()]: `${RELEASE.tag}/${RELEASE.setup}`,
  "nexorahub-win-x64-8.2.0-stage3-rc3-b2026121301.zip": `${RELEASE.tag}/NexoraHub-win-x64-8.2.0-stage3-rc3-b2026121301.zip`,
  "nexorahub-android-8.2.0-stage3-rc3-b2026121301.apk": `${RELEASE.tag}/NexoraHub-Android-8.2.0-stage3-rc3-b2026121301.apk`,
  "nexorahub-harmonyos-8.2.0-stage3-rc3-b2026121301.hap": `${RELEASE.tag}/NexoraHub-HarmonyOS-8.2.0-stage3-rc3-b2026121301.hap`,
  "nexorahub-harmonyos4-8.2.0-stage3-rc3-b2026121301.apk": `${RELEASE.tag}/NexoraHub-HarmonyOS4-8.2.0-stage3-rc3-b2026121301.apk`,
  "nexorahub-linux-8.2.0-stage3-rc3-b2026121301.tar.gz": `${RELEASE.tag}/NexoraHub-Linux-8.2.0-stage3-rc3-b2026121301.tar.gz`,
};

function json(data, status = 200) {
  return new Response(JSON.stringify(data, null, 2), {
    status,
    headers: { ...CORS, "Content-Type": "application/json; charset=utf-8", "Cache-Control": "no-store" },
  });
}

function text(message, status = 200) {
  return new Response(message, {
    status,
    headers: { ...CORS, "Content-Type": "text/plain; charset=utf-8", "Cache-Control": "no-store" },
  });
}

function upstreamUrl(endpointName) {
  const endpoint = ENDPOINTS[endpointName];
  if (!endpoint) return null;
  return endpoint.kind === "direct" ? endpoint.base : `${endpoint.base}/chat/completions`;
}

function upstreamModel(endpointName) {
  return endpointName === "pollinations" ? "openai-fast" : "free-ai";
}

async function handleModels() {
  return json({
    object: "list",
    data: models.map((model) => ({
      id: model.id,
      object: "model",
      created: model.created,
      owned_by: model.owned_by,
      available: model.available !== false,
      description: model.description || "Nexora 公共聚合线路",
    })),
  });
}

function pickAIModel(id) {
  const name = String(id || "").toLowerCase();
  if (/qwen|deepseek|coder|glm|kimi|moonshot|yi-|ernie|doubao|hunyuan/.test(name)) {
    return "@cf/qwen/qwen2.5-coder-32b-instruct";
  }
  if (/llama|mistral|mixtral|codestral/.test(name)) {
    return "@cf/meta/llama-3.3-70b-instruct-fp8-fast";
  }
  if (/gpt|claude|gemini|grok|o3|o4/.test(name)) {
    return "@cf/meta/llama-3.3-70b-instruct-fp8-fast";
  }
  return "@cf/meta/llama-3.2-3b-instruct";
}

async function handleAI(request, env) {
  let body = {};
  try { body = await request.json(); } catch {}
  const messages = Array.isArray(body.messages) && body.messages.length
    ? body.messages
    : [{ role: "user", content: "Reply with exactly: NEXORA-AI-OK" }];
  const model = body.model && String(body.model).startsWith("@cf/")
    ? body.model
    : "@cf/meta/llama-3.2-3b-instruct";
  try {
    const result = await env.AI.run(model, { messages, max_tokens: 256 });
    return json({ ok: true, model, result });
  } catch (error) {
    return json({ ok: false, model, error: String(error && error.message ? error.message : error) }, 502);
  }
}

async function handleChat(request, env) {
  let body;
  try {
    body = await request.json();
  } catch {
    return json({ error: { message: "请求体不是合法 JSON" } }, 400);
  }

  if (!Array.isArray(body.messages) || body.messages.length === 0) {
    return json({ error: { message: "messages 不能为空" } }, 400);
  }

  const requested = body.model || "nexora-chat";
  const selected = models.find((model) => model.id === requested) || models[0];
  const stream = body.stream !== false;
  const failures = [];

  if (env.AI) {
    try {
      const aiModel = pickAIModel(requested);
      if (stream) {
        const aiStream = await env.AI.run(aiModel, { messages: body.messages, stream: true, max_tokens: 2048 });
        const headers = new Headers(CORS);
        headers.set("Content-Type", "text/event-stream; charset=utf-8");
        headers.set("Cache-Control", "no-store");
        headers.set("X-Nexora-Route", `workers-ai:${aiModel}`);
        return new Response(aiStream, { status: 200, headers });
      }
      const result = await env.AI.run(aiModel, { messages: body.messages, max_tokens: 2048 });
      return json({
        id: `chatcmpl-nexora-${Date.now()}`,
        object: "chat.completion",
        created: Math.floor(Date.now() / 1000),
        model: requested,
        choices: [{ index: 0, message: { role: "assistant", content: result.response || "" }, finish_reason: "stop" }],
        usage: result.usage || { prompt_tokens: 0, completion_tokens: 0, total_tokens: 0 },
        nexora_route: `workers-ai:${aiModel}`,
      });
    } catch (error) {
      failures.push({ endpoint: "workers-ai", error: String(error && error.message ? error.message : error) });
    }
  }

  const order = [selected.route, ...FALLBACK_ORDER.filter((name) => name !== selected.route)];
  for (const endpointName of order) {
    const endpoint = ENDPOINTS[endpointName];
    const url = upstreamUrl(endpointName);
    if (!endpoint || !url) continue;

    const payload = {
      ...body,
      model: endpoint.upstream_model || upstreamModel(endpointName),
      stream,
    };

    try {
      const upstream = await fetch(url, {
        method: "POST",
        headers: {
          "Content-Type": "application/json",
          Accept: stream ? "text/event-stream" : "application/json",
        },
        body: JSON.stringify(payload),
        signal: AbortSignal.timeout(120000),
      });

      if (upstream.ok) {
        const headers = new Headers(CORS);
        headers.set("Content-Type", upstream.headers.get("content-type") || (stream ? "text/event-stream; charset=utf-8" : "application/json; charset=utf-8"));
        headers.set("Cache-Control", "no-store");
        headers.set("X-Nexora-Route", endpointName);
        return new Response(upstream.body, { status: 200, headers });
      }

      const detail = await upstream.text().catch(() => "");
      failures.push({ endpoint: endpointName, status: upstream.status, detail: detail.slice(0, 300) });
    } catch (error) {
      failures.push({ endpoint: endpointName, error: String(error && error.message ? error.message : error) });
    }
  }

  return json({
    error: {
      message: "所有公共节点暂时不可用，请稍后重试",
      type: "upstream_unavailable",
      tried: failures,
    },
  }, 502);
}

async function handleUpdate(request) {
  const url = new URL(request.url);
  const current = String(url.searchParams.get("current") || "");
  const download = `https://nexora-ai.top/downloads/${RELEASE.setup}`;
  return json({
    ok: true,
    version: RELEASE.version,
    release: RELEASE.release,
    stage: RELEASE.stage,
    build: RELEASE.build,
    label: RELEASE.label,
    current,
    url: download,
    download_url: download,
    sha256: RELEASE.sha256,
    size: RELEASE.size,
    silent: true,
    mandatory: false,
    changelog: "Stage 3 RC3（Build 2026121301）：Nexora Hub 全平台统一版本；Windows 支持从中心服务器静默更新；Android 与 HarmonyOS 使用新发布签名。",
  });
}

async function handleDownload(request) {
  const url = new URL(request.url);
  const name = decodeURIComponent(url.pathname.replace(/^\/downloads\//, "")).toLowerCase();
  const path = DOWNLOADS[name];
  if (!path) return text("资源不存在", 404);

  const upstreamUrl = `https://github.com/Nexora-Hive/nexora-client/releases/download/${path}`;
  let upstream;
  try {
    upstream = await fetch(upstreamUrl, {
      redirect: "follow",
      headers: { "User-Agent": "Nexora-Hub-Downloader" },
    });
  } catch (err) {
    return text("下载源暂时不可达，请稍后重试", 502);
  }
  if (!upstream.ok || !upstream.body) {
    return text(`下载源返回 ${upstream.status}`, 502);
  }

  const headers = new Headers();
  headers.set("Content-Type", upstream.headers.get("content-type") || "application/octet-stream");
  const len = upstream.headers.get("content-length");
  if (len) headers.set("Content-Length", len);
  headers.set("Content-Disposition", `attachment; filename="${name}"`);
  headers.set("Cache-Control", "public, max-age=3600");
  headers.set("X-Nexora-Proxy", "cloudflare");
  return new Response(upstream.body, { status: 200, headers });
}

async function handleVersion(request, env) {
  const assetUrl = new URL("/version.json", request.url);
  const asset = await env.ASSETS.fetch(new Request(assetUrl.toString(), { headers: { Accept: "application/json" } }));
  if (!asset.ok) return json({ error: { message: "version.json 不存在" } }, 404);
  return new Response(asset.body, {
    status: 200,
    headers: { ...CORS, "Content-Type": "application/json; charset=utf-8", "Cache-Control": "no-store" },
  });
}

export default {
  async fetch(request, env) {
    const url = new URL(request.url);

    if (request.method === "OPTIONS") {
      return new Response(null, { status: 204, headers: CORS });
    }

    if (url.pathname === "/v1/models" && request.method === "GET") return handleModels();
    if (url.pathname === "/v1/chat/completions" && request.method === "POST") return handleChat(request, env);
    if (url.pathname === "/api/version" && request.method === "GET") return handleVersion(request, env);
    if (url.pathname === "/api/update/windows" && request.method === "GET") return handleUpdate(request);
    if (url.pathname === "/api/ai-test" && request.method === "POST") return handleAI(request, env);
    if (url.pathname === "/api/download-signal") return new Response(null, { status: 204, headers: CORS });
    if (url.pathname === "/api/health") {
      return json({ ok: true, service: "nexora-hub-api", release: RELEASE.release, models: models.length, time: new Date().toISOString() });
    }
    if (url.pathname === "/downloads" || url.pathname === "/downloads/") {
      return Response.redirect(`${url.origin}/#download`, 302);
    }
    if (url.pathname.startsWith("/downloads/")) return handleDownload(request);
    if (url.pathname === "/app") {
      return Response.redirect(`${url.origin}/app/`, 302);
    }

    return env.ASSETS.fetch(request);
  },
};
