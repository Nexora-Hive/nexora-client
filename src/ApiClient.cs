using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Security;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace NexoraHive
{
    /// <summary>
    /// 端点与证书指纹（死命令：软件间传输只允许 HTTPS）。
    /// SakuraFrp 节点证书为自签，按 SHA256 指纹固定校验，防中间人。
    /// 版本号延续旧线：Windows 客户端 = 7.0。
    /// </summary>
    public static class Endpoint
    {
        public const string Server = "https://api.example.com";   // TODO: 换成你自己的服务端
        public const string PinSha256 = "";   // 可选：自签证书的 SHA-256 指纹；留空则按系统信任链校验
        public const string AppVersion = "7.2.0";
        public const string UserAgent = "NexoraHive/7.2.0";
        public const string DownloadUrl = "https://example.com/";   // TODO: 换成你自己的下载站
    }

    /// <summary>
    /// 运行时常量。安全边界：端点、证书指纹、下载地址一律由编译期决定，
    /// 不接受服务端下发——"远程改通信地址"是典型的远控特征。
    /// </summary>
    public static class CloudConfig
    {
        public static string Server = Endpoint.Server;
        public static string PinSha256 = Endpoint.PinSha256;
        public static string DownloadUrl = Endpoint.DownloadUrl;
        /// <summary>12 小时。只做版本提示，不做心跳回连。</summary>
        public static int PollIntervalMs = 43200000;
        public static bool ForceUpdate = false;
        public static string LatestVersion = Endpoint.AppVersion;
        /// <summary>最新安装包的 SHA-256（小写十六进制）。为空表示服务端未下发，客户端拒绝自动下载。</summary>
        public static string LatestSha256 = "";
        /// <summary>最新安装包字节数，0 表示未知。</summary>
        public static long LatestSize = 0;

        public static void Apply(JsonElement cfg)
        {
            if (cfg.ValueKind != JsonValueKind.Object) return;
            // 安全边界：server / pin_sha256 / download_url / poll_interval 不再接受服务端下发。
            // 端点与证书指纹是编译期常量，轮询间隔是本地常量。
            // 服务端只能告诉客户端"有新版本"，不能告诉它"去哪里下载、连哪台机器"。
            if (cfg.TryGetProperty("latest_version", out var lv) && lv.ValueKind == JsonValueKind.String)
                LatestVersion = lv.GetString();
            if (cfg.TryGetProperty("latest_sha256", out var lh) && lh.ValueKind == JsonValueKind.String)
                LatestSha256 = lh.GetString().Trim().ToLowerInvariant();
            if (cfg.TryGetProperty("latest_size", out var ls) && ls.ValueKind == JsonValueKind.Number)
                LatestSize = ls.GetInt64();
            if (cfg.TryGetProperty("force_update", out var fu))
                ForceUpdate = fu.ValueKind == JsonValueKind.True || fu.ValueKind == JsonValueKind.False && fu.GetBoolean();
        }
    }

    public sealed class ApiClient : IDisposable
    {
        private readonly HttpClient _http;
        private readonly CookieContainer _cookies;

        public ApiClient()
        {
            _cookies = new CookieContainer();
            var handler = new HttpClientHandler
            {
                CookieContainer = _cookies,
                UseCookies = true,
                AllowAutoRedirect = true,
                ServerCertificateCustomValidationCallback = ValidateCert,
            };
            _http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(90) };
            _http.DefaultRequestHeaders.UserAgent.ParseAdd(Endpoint.UserAgent);
            _http.DefaultRequestHeaders.Accept.ParseAdd("application/json");
            _http.DefaultRequestHeaders.Add("X-Client-Version", Endpoint.AppVersion);
        }

        /// <summary>证书指纹校验：仅信任 PinSha256，其余一律拒绝。</summary>
        private static bool ValidateCert(HttpRequestMessage req, X509Certificate2 cert, X509Chain chain, SslPolicyErrors errors)
        {
            if (cert == null) return false;
            // 未固定指纹时按系统信任链校验；固定了指纹就必须一字不差。
            if (string.IsNullOrEmpty(CloudConfig.PinSha256))
                return errors == SslPolicyErrors.None;
            try
            {
                string actual = cert.GetCertHashString(HashAlgorithmName.SHA256);
                return string.Equals(actual, CloudConfig.PinSha256, StringComparison.OrdinalIgnoreCase);
            }
            catch
            {
                return false;
            }
        }

        public async Task<(int code, JsonElement data)> PostJsonAsync(string path, object payload, CancellationToken ct = default)
        {
            string body = JsonSerializer.Serialize(payload);
            using var content = new StringContent(body, Encoding.UTF8, "application/json");
            using var resp = await _http.PostAsync(CloudConfig.Server + path, content, ct);
            string text = await resp.Content.ReadAsStringAsync(ct);
            return ((int)resp.StatusCode, Parse(text));
        }

        /// <summary>把登录会话 Cookie 落盘，下次启动直接恢复，不用再登录。</summary>
        public void SaveSession(string path)
        {
            try
            {
                var uri = new Uri(CloudConfig.Server);
                var sb = new StringBuilder();
                foreach (Cookie c in _cookies.GetCookies(uri))
                    sb.Append(c.Name).Append('=').Append(c.Value).Append("; ");
                var dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                File.WriteAllText(path, sb.ToString().TrimEnd());
            }
            catch { }
        }

        /// <summary>启动时载入本地保存的 Cookie，返回是否读到了内容。</summary>
        public bool LoadSession(string path)
        {
            try
            {
                if (!File.Exists(path)) return false;
                string text = File.ReadAllText(path).Trim();
                if (text.Length == 0) return false;
                var uri = new Uri(CloudConfig.Server);
                foreach (var part in text.Split(new[] { "; " }, StringSplitOptions.RemoveEmptyEntries))
                {
                    int eq = part.IndexOf('=');
                    if (eq <= 0) continue;
                    try { _cookies.Add(uri, new Cookie(part.Substring(0, eq).Trim(), part.Substring(eq + 1).Trim())); }
                    catch { }
                }
                return true;
            }
            catch { return false; }
        }

        /// <summary>清除本地会话（退出登录用）。</summary>
        public void ClearSession(string path)
        {
            try { if (File.Exists(path)) File.Delete(path); } catch { }
        }

        public async Task<(int code, JsonElement data)> GetJsonAsync(string path, CancellationToken ct = default)
        {
            using var resp = await _http.GetAsync(CloudConfig.Server + path, ct);
            string text = await resp.Content.ReadAsStringAsync(ct);
            return ((int)resp.StatusCode, Parse(text));
        }

        /// <summary>
        /// 云控检查：拉取下发的运行时配置 + 版本状态。
        /// 返回 (configOk, status)：status ∈ ok / deprecated / blocked。
        /// blocked 时调用方必须强制升级（停止使用并引导下载新版）。
        /// </summary>
        public async Task<(bool configOk, string status, string message)> CheckCloudAsync(CancellationToken ct = default)
        {
            string status = "ok", message = "";
            bool configOk = false;
            try
            {
                var (cc, cfg) = await GetJsonAsync("/api/client/config", ct);
                if (cc == 200)
                {
                    CloudConfig.Apply(cfg);
                    configOk = true;
                }
            }
            catch
            {
                // 云控不可用时使用内置配置继续
            }
            try
            {
                using var resp = await _http.GetAsync(CloudConfig.Server + "/api/client/check", ct);
                string text = await resp.Content.ReadAsStringAsync(ct);
                var data = Parse(text);
                if ((int)resp.StatusCode == 200 && data.ValueKind == JsonValueKind.Object)
                {
                    if (data.TryGetProperty("status", out var st) && st.ValueKind == JsonValueKind.String)
                        status = st.GetString();
                    if (data.TryGetProperty("message", out var m) && m.ValueKind == JsonValueKind.String)
                        message = m.GetString();
                    if (data.TryGetProperty("latest_version", out var lv) && lv.ValueKind == JsonValueKind.String)
                        CloudConfig.LatestVersion = lv.GetString();
                    if (data.TryGetProperty("sha256", out var sh) && sh.ValueKind == JsonValueKind.String)
                        CloudConfig.LatestSha256 = sh.GetString().Trim().ToLowerInvariant();
                    if (data.TryGetProperty("size", out var sz) && sz.ValueKind == JsonValueKind.Number)
                        CloudConfig.LatestSize = sz.GetInt64();
                    // 安全边界：服务端下发的 download_url 一律忽略。
                    // 下载地址由客户端按固定模板拼：{Endpoint.DownloadUrl}downloads/Nexora-Setup-{version}.exe
                }
            }
            catch
            {
                // 版本检查失败不阻塞启动
            }
            return (configOk, status, message);
        }

        private static JsonElement Parse(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return default;
            try
            {
                using var doc = JsonDocument.Parse(text);
                return doc.RootElement.Clone();
            }
            catch
            {
                return default;
            }
        }

        /// <summary>
        /// 流式对话：POST /api/chat/stream，逐块产出增量文本。
        /// 兼容两种 SSE 载荷：{"delta":"..."} 与 OpenAI choices[0].delta.content。
        /// </summary>
        public async IAsyncEnumerable<string> ChatStreamAsync(
            object payload,
            [EnumeratorCancellation] CancellationToken ct = default)
        {
            string body = JsonSerializer.Serialize(payload);
            using var content = new StringContent(body, Encoding.UTF8, "application/json");
            using var req = new HttpRequestMessage(HttpMethod.Post, CloudConfig.Server + "/api/chat/stream")
            {
                Content = content,
            };
            using var resp = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
            if ((int)resp.StatusCode != 200)
            {
                string errText = await resp.Content.ReadAsStringAsync(ct);
                yield return "[ERR]" + errText;
                yield break;
            }

            using var stream = await resp.Content.ReadAsStreamAsync(ct);
            using var reader = new StreamReader(stream);
            string line;
            while ((line = await reader.ReadLineAsync()) != null)
            {
                ct.ThrowIfCancellationRequested();
                if (line.Length == 0) continue;
                if (line.StartsWith("data:"))
                {
                    string d = line.Substring(5).Trim();
                    if (d == "[DONE]") break;
                    string piece = ExtractDelta(d);
                    if (piece != null) yield return piece;
                }
            }
        }

        /// <summary>从 SSE 数据行提取增量文本；无法解析返回 null。</summary>
        private static string ExtractDelta(string d)
        {
            try
            {
                using var doc = JsonDocument.Parse(d);
                var root = doc.RootElement;
                if (root.TryGetProperty("delta", out var delta) &&
                    delta.ValueKind == JsonValueKind.String)
                {
                    return delta.GetString();
                }
                if (root.TryGetProperty("choices", out var choices) &&
                    choices.ValueKind == JsonValueKind.Array &&
                    choices.GetArrayLength() > 0)
                {
                    var first = choices[0];
                    if (first.TryGetProperty("delta", out var delta2) &&
                        delta2.TryGetProperty("content", out var c) &&
                        c.ValueKind == JsonValueKind.String)
                    {
                        return c.GetString();
                    }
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

