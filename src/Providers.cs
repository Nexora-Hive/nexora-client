using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace NexoraHive
{
    /// <summary>
    /// 连接类型。Official = 本程序自带的服务；SelfHost = 用户自己的服务器；
    /// ThirdParty = 用户自备密钥的第三方接口。
    /// </summary>
    public enum ProviderKind
    {
        Official = 0,
        SelfHost = 1,
        ThirdParty = 2,
    }

    /// <summary>
    /// 一个可连接的接口配置。所有字段都由用户可见、可改，不接受服务器下发。
    /// </summary>
    public sealed class ProviderProfile
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public ProviderKind Kind { get; set; }

        /// <summary>接口根地址，不含尾部斜杠。</summary>
        public string BaseUrl { get; set; }

        /// <summary>鉴权方式：bearer = Authorization: Bearer；x-api-key = Anthropic 风格。</summary>
        public string AuthStyle { get; set; } = "bearer";

        /// <summary>对话路径，默认 /chat/completions。</summary>
        public string ChatPath { get; set; } = "/chat/completions";

        /// <summary>界面上模型输入框的提示。</summary>
        public string ModelHint { get; set; } = "模型名称";

        /// <summary>默认模型名，空表示必须由用户填写。</summary>
        public string DefaultModel { get; set; } = "";

        /// <summary>是否允许用户自行修改地址（自定义接口）。</summary>
        public bool Editable { get; set; }
    }

    /// <summary>
    /// 内置接口清单。除了 official 之外，全部由用户自己填密钥，程序不保存、不上传。
    /// 想加新的一家，在这里加一行即可。
    /// </summary>
    public static class Providers
    {
        public static readonly List<ProviderProfile> All = new List<ProviderProfile>
        {
            new ProviderProfile
            {
                Id = "nexora", Name = "Nexora 官方", Kind = ProviderKind.Official,
                BaseUrl = Endpoint.Server, ChatPath = "/api/chat/stream",
                ModelHint = "由服务端路由", DefaultModel = "auto",
            },
            new ProviderProfile
            {
                Id = "deepseek", Name = "DeepSeek", Kind = ProviderKind.ThirdParty,
                BaseUrl = "https://api.deepseek.com/v1",
                ModelHint = "deepseek-chat / deepseek-reasoner", DefaultModel = "deepseek-chat",
            },
            new ProviderProfile
            {
                Id = "doubao", Name = "豆包（火山方舟）", Kind = ProviderKind.ThirdParty,
                BaseUrl = "https://ark.cn-beijing.volces.com/api/v3",
                ModelHint = "接入点 ID，形如 ep-2024xxxx", DefaultModel = "",
            },
            new ProviderProfile
            {
                Id = "kimi", Name = "Kimi（月之暗面）", Kind = ProviderKind.ThirdParty,
                BaseUrl = "https://api.moonshot.cn/v1",
                ModelHint = "moonshot-v1-8k / kimi-k2", DefaultModel = "moonshot-v1-8k",
            },
            new ProviderProfile
            {
                Id = "zhipu", Name = "智谱清言", Kind = ProviderKind.ThirdParty,
                BaseUrl = "https://open.bigmodel.cn/api/paas/v4",
                ModelHint = "glm-4-plus / glm-4-flash", DefaultModel = "glm-4-flash",
            },
            new ProviderProfile
            {
                Id = "openai", Name = "OpenAI", Kind = ProviderKind.ThirdParty,
                BaseUrl = "https://api.openai.com/v1",
                ModelHint = "gpt-4o / gpt-4o-mini", DefaultModel = "gpt-4o-mini",
            },
            new ProviderProfile
            {
                Id = "gemini", Name = "Gemini", Kind = ProviderKind.ThirdParty,
                BaseUrl = "https://generativelanguage.googleapis.com/v1beta/openai",
                ModelHint = "gemini-2.0-flash", DefaultModel = "gemini-2.0-flash",
            },
            new ProviderProfile
            {
                Id = "grok", Name = "Grok", Kind = ProviderKind.ThirdParty,
                BaseUrl = "https://api.x.ai/v1",
                ModelHint = "grok-2-latest", DefaultModel = "grok-2-latest",
            },
            new ProviderProfile
            {
                Id = "claude", Name = "Claude", Kind = ProviderKind.ThirdParty,
                BaseUrl = "https://api.anthropic.com/v1",
                ModelHint = "claude-sonnet-4-5", DefaultModel = "claude-sonnet-4-5",
            },
            new ProviderProfile
            {
                Id = "custom", Name = "自定义（OpenAI 兼容）", Kind = ProviderKind.SelfHost,
                BaseUrl = "http://127.0.0.1:11434/v1",
                ModelHint = "例如 llama3.1 / qwen2.5", DefaultModel = "",
                Editable = true,
            },
        };

        public static ProviderProfile Find(string id)
        {
            if (string.IsNullOrEmpty(id)) return All[0];
            foreach (var p in All)
                if (string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase)) return p;
            return All[0];
        }
    }

    /// <summary>
    /// OpenAI 兼容的流式传输层。第三方接口全部走这里，一份代码覆盖八家。
    /// 密钥只在本进程内存中使用，不落盘、不上传。
    /// </summary>
    public sealed class ProviderChatClient : IDisposable
    {
        private readonly HttpClient _http;

        public ProviderChatClient()
        {
            var handler = new HttpClientHandler { AllowAutoRedirect = true };
            _http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(180) };
            _http.DefaultRequestHeaders.Add("X-Client-Version", Endpoint.AppVersion);
        }

        public async IAsyncEnumerable<string> StreamAsync(
            ProviderProfile profile,
            string apiKey,
            string model,
            IEnumerable<(string role, string content)> messages,
            [EnumeratorCancellation] CancellationToken ct = default)
        {
            if (profile == null) { yield return "[ERR]未选择接口"; yield break; }
            if (string.IsNullOrWhiteSpace(profile.BaseUrl)) { yield return "[ERR]接口地址为空"; yield break; }
            if (string.IsNullOrWhiteSpace(apiKey)) { yield return "[ERR]未填写 API Key"; yield break; }

            string url = profile.BaseUrl.TrimEnd('/') + profile.ChatPath;
            var list = new List<object>();
            foreach (var m in messages)
                list.Add(new { role = m.role, content = m.content });

            string body = JsonSerializer.Serialize(new
            {
                model = string.IsNullOrWhiteSpace(model) ? profile.DefaultModel : model,
                stream = true,
                messages = list,
            });

            using var req = new HttpRequestMessage(HttpMethod.Post, url);
            req.Content = new StringContent(body, Encoding.UTF8, "application/json");

            if (string.Equals(profile.AuthStyle, "x-api-key", StringComparison.OrdinalIgnoreCase))
            {
                req.Headers.TryAddWithoutValidation("x-api-key", apiKey);
                req.Headers.TryAddWithoutValidation("anthropic-version", "2023-06-01");
            }
            else
            {
                req.Headers.TryAddWithoutValidation("Authorization", "Bearer " + apiKey);
            }

            HttpResponseMessage resp = null;
            string sendError = null;
            try
            {
                resp = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
            }
            catch (Exception ex)
            {
                sendError = ex.Message;
            }

            if (resp == null)
            {
                yield return "[ERR]" + (string.IsNullOrEmpty(sendError) ? "请求失败" : sendError);
                yield break;
            }

            using (resp)
            {
                if ((int)resp.StatusCode != 200)
                {
                    string err = "";
                    try { err = await resp.Content.ReadAsStringAsync(ct); } catch { }
                    yield return "[ERR]" + (int)resp.StatusCode + " " + err;
                    yield break;
                }

                using var stream = await resp.Content.ReadAsStreamAsync(ct);
                using var reader = new System.IO.StreamReader(stream);
                string line;
                while ((line = await reader.ReadLineAsync()) != null)
                {
                    ct.ThrowIfCancellationRequested();
                    line = line.Trim();
                    if (line.Length == 0) continue;
                    if (!line.StartsWith("data:", StringComparison.Ordinal)) continue;

                    string d = line.Substring(5).Trim();
                    if (d == "[DONE]") break;

                    string piece = ExtractDelta(d);
                    if (!string.IsNullOrEmpty(piece)) yield return piece;
                }
            }
        }

        /// <summary>兼容两种 SSE：OpenAI 的 choices[0].delta.content 与自建的 delta 字段。</summary>
        private static string ExtractDelta(string d)
        {
            try
            {
                using var doc = JsonDocument.Parse(d);
                var root = doc.RootElement;

                if (root.TryGetProperty("delta", out var simple) &&
                    simple.ValueKind == JsonValueKind.String)
                    return simple.GetString();

                if (root.TryGetProperty("choices", out var choices) &&
                    choices.ValueKind == JsonValueKind.Array &&
                    choices.GetArrayLength() > 0)
                {
                    var first = choices[0];
                    if (first.TryGetProperty("delta", out var delta) &&
                        delta.TryGetProperty("content", out var c) &&
                        c.ValueKind == JsonValueKind.String)
                        return c.GetString();
                }
                return null;
            }
            catch
            {
                return null;
            }
        }

        public void Dispose() => _http.Dispose();
    }
}
