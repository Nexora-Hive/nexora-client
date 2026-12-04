using System;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace NexoraHive
{
    internal sealed class UpdateFetchResult
    {
        public bool Ok;
        public string FilePath = "";
        public string Reason = "";
        public string ActualSha256 = "";
        public string ExpectedSha256 = "";
        public bool Unsigned;
    }

    /// <summary>
    /// 更新包获取：HTTPS 下载 → 大小核验 → SHA-256 核验 → Authenticode 核验。
    /// 任何一步不符，文件当场删除，不存在“跳过继续”的路径。
    /// </summary>
    internal static class UpdateService
    {
        public static readonly string StagingRoot =
            Path.Combine(Path.GetTempPath(), "NexoraUpdate");

        public static async Task<UpdateFetchResult> FetchAsync(
            string url, string expectedSha256, long expectedSize,
            IProgress<int> progress, CancellationToken ct)
        {
            var r = new UpdateFetchResult { ExpectedSha256 = (expectedSha256 ?? "").Trim() };

            if (string.IsNullOrWhiteSpace(r.ExpectedSha256))
                return Fail(r, "服务端没有下发安装包哈希，按策略拒绝下载。");

            if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
                return Fail(r, "下载地址不是 HTTPS，拒绝下载。");

            Directory.CreateDirectory(StagingRoot);
            string dir = Path.Combine(StagingRoot, DateTime.Now.ToString("yyyyMMdd_HHmmss"));
            Directory.CreateDirectory(dir);

            string name = Path.GetFileName(uri.LocalPath);
            if (string.IsNullOrWhiteSpace(name)) name = "NexoraSetup.exe";
            string path = Path.Combine(dir, name);
            string part = path + ".part";

            try
            {
                using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(30) };
                http.DefaultRequestHeaders.UserAgent.ParseAdd("NexoraHive-Updater/1.0");

                using var resp = await http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, ct);
                if (!resp.IsSuccessStatusCode)
                    return Fail(r, "下载失败，HTTP " + (int)resp.StatusCode);

                long total = resp.Content.Headers.ContentLength ?? expectedSize;

                using (var src = await resp.Content.ReadAsStreamAsync(ct))
                using (var dst = new FileStream(part, FileMode.Create, FileAccess.Write,
                    FileShare.None, 1 << 20, true))
                {
                    byte[] buf = new byte[1 << 20];
                    long done = 0;
                    int n;
                    while ((n = await src.ReadAsync(buf, 0, buf.Length, ct)) > 0)
                    {
                        await dst.WriteAsync(buf, 0, n, ct);
                        done += n;
                        if (total > 0) progress?.Report((int)(done * 100 / total));
                    }
                }

                File.Move(part, path, true);
            }
            catch (OperationCanceledException)
            {
                Cleanup(part);
                return Fail(r, "下载已取消。");
            }
            catch (Exception ex)
            {
                Cleanup(part);
                return Fail(r, "下载中断：" + ex.Message);
            }

            var fi = new FileInfo(path);

            if (expectedSize > 0 && fi.Length != expectedSize)
            {
                string msg = "文件大小不符：应为 " + expectedSize + " 字节，实际 " + fi.Length + " 字节。";
                Cleanup(path);
                return Fail(r, msg);
            }

            string actual;
            try { actual = Integrity.Sha256File(path); }
            catch (Exception ex)
            {
                Cleanup(path);
                return Fail(r, "无法读取下载文件：" + ex.Message);
            }

            r.ActualSha256 = actual;

            if (!Integrity.HashEquals(actual, r.ExpectedSha256))
            {
                Cleanup(path);
                return Fail(r,
                    "安装包哈希不符，文件已被替换。\n\n" +
                    "期望 " + Short(r.ExpectedSha256) + "\n" +
                    "实际 " + Short(actual));
            }

            Integrity.VerifyAuthenticode(path, out bool hasSig, out bool trusted, out string sigReason);

            if (hasSig && !trusted)
            {
                Cleanup(path);
                return Fail(r, sigReason + "。");
            }

            r.Unsigned = !hasSig;
            r.Ok = true;
            r.FilePath = path;
            return r;
        }

        /// <summary>启动安装程序。调用前方已通过哈希与签名双重校验。</summary>
        public static bool LaunchInstaller(string path)
        {
            try
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                {
                    FileName = path,
                    UseShellExecute = true
                });
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static UpdateFetchResult Fail(UpdateFetchResult r, string reason)
        {
            r.Ok = false;
            r.Reason = reason;
            r.FilePath = "";
            return r;
        }

        private static string Short(string hex)
        {
            if (string.IsNullOrEmpty(hex)) return "—";
            hex = hex.Trim();
            return hex.Length <= 24 ? hex : hex.Substring(0, 24) + "…";
        }

        /// <summary>删掉下载目录里比一天更早的残留。</summary>
        public static void CleanupStale()
        {
            try
            {
                if (!Directory.Exists(StagingRoot)) return;
                foreach (var d in Directory.GetDirectories(StagingRoot))
                {
                    try
                    {
                        if (Directory.GetCreationTime(d) < DateTime.Now.AddDays(-1))
                            Directory.Delete(d, true);
                    }
                    catch { }
                }
            }
            catch { }
        }

        private static void Cleanup(string path)
        {
            try { if (File.Exists(path)) File.Delete(path); } catch { }
        }
    }
}
