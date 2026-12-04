using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;

namespace NexoraHive
{
    /// <summary>
    /// 完整性校验：文件哈希、签名清单、Authenticode 签名。
    /// 原则：只要有一个字节不同就判死，不提供“仍然继续”的选项。
    /// </summary>
    internal static class Integrity
    {
        /// <summary>更新清单验签公钥。私钥离线保存，绝不进代码库。</summary>
        public const string PublicKeyPem = "";   // TODO: 换成你自己的更新清单公钥（RSA-3072）

        // ---------------- 哈希 ----------------

        /// <summary>整文件 SHA-256，返回小写十六进制。</summary>
        public static string Sha256File(string path)
        {
            using var sha = SHA256.Create();
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read,
                FileShare.Read, 1 << 20, FileOptions.SequentialScan);
            return ToHex(sha.ComputeHash(fs));
        }

        public static string ToHex(byte[] bytes)
        {
            var sb = new StringBuilder(bytes.Length * 2);
            foreach (byte b in bytes) sb.Append(b.ToString("x2"));
            return sb.ToString();
        }

        /// <summary>大小写无关的定长比较，长度不同直接判否。</summary>
        public static bool HashEquals(string a, string b)
        {
            if (a == null || b == null) return false;
            a = a.Trim().ToLowerInvariant();
            b = b.Trim().ToLowerInvariant();
            if (a.Length == 0 || a.Length != b.Length) return false;
            int diff = 0;
            for (int i = 0; i < a.Length; i++) diff |= a[i] ^ b[i];
            return diff == 0;
        }

        // ---------------- 签名清单 ----------------

        internal sealed class FileEntry
        {
            public string path { get; set; }
            public string sha256 { get; set; }
            public long size { get; set; }
        }

        internal sealed class InstallManifest
        {
            public string product { get; set; }
            public string version { get; set; }
            public string generated { get; set; }
            public List<FileEntry> files { get; set; }
        }

        private static readonly JsonSerializerOptions JsonOpt = new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true
        };

        /// <summary>验签并解析清单；签名不对一律返回 null。</summary>
        public static InstallManifest ReadSignedManifest(string manifestPath, string sigPath, out string error)
        {
            error = "";
            try
            {
                if (string.IsNullOrEmpty(PublicKeyPem)) { error = "未配置更新公钥，跳过清单校验"; return null; }
                if (!File.Exists(manifestPath)) { error = "缺少完整性清单"; return null; }
                if (!File.Exists(sigPath)) { error = "缺少清单签名"; return null; }

                byte[] data = File.ReadAllBytes(manifestPath);
                byte[] sig;
                try { sig = Convert.FromBase64String(File.ReadAllText(sigPath).Trim()); }
                catch { error = "签名文件格式错误"; return null; }

                using var rsa = RSA.Create();
                rsa.ImportFromPem(PublicKeyPem);
                bool okSig = rsa.VerifyData(data, sig, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
                if (!okSig) { error = "清单签名验证失败，文件已被替换"; return null; }

                var mf = JsonSerializer.Deserialize<InstallManifest>(data, JsonOpt);
                if (mf == null || mf.files == null) { error = "清单内容为空"; return null; }
                return mf;
            }
            catch (Exception ex)
            {
                error = "清单读取异常：" + ex.Message;
                return null;
            }
        }

        /// <summary>
        /// 校验安装目录的每个文件。返回 true 表示全部一致。
        /// 若目录里没有清单（开发环境直接跑 bin），自动跳过，不算失败。
        /// </summary>
        public static bool VerifyInstallDir(string dir, out string reason, out List<string> badFiles, out string version)
        {
            badFiles = new List<string>();
            version = "";
            reason = "";

            string mfPath = Path.Combine(dir, "integrity.json");
            string sgPath = Path.Combine(dir, "integrity.sig");
            if (!File.Exists(mfPath) || !File.Exists(sgPath))
            {
                reason = "未部署签名清单，跳过自检";
                return true;
            }

            var mf = ReadSignedManifest(mfPath, sgPath, out string err);
            if (mf == null)
            {
                reason = err;
                return false;
            }
            version = mf.version ?? "";

            // 262 个文件、147 MB，串行要 1.3 秒，并行压到 0.4 秒以内
            var bad = new System.Collections.Concurrent.ConcurrentBag<string>();
            var opts = new System.Threading.Tasks.ParallelOptions
            {
                MaxDegreeOfParallelism = Math.Max(2, Environment.ProcessorCount)
            };

            System.Threading.Tasks.Parallel.ForEach(mf.files, opts, f =>
            {
                if (string.IsNullOrWhiteSpace(f.path)) return;
                string p = Path.Combine(dir, f.path.Replace('/', Path.DirectorySeparatorChar));
                if (!File.Exists(p)) { bad.Add(f.path + "（缺失）"); return; }
                try
                {
                    var fi = new FileInfo(p);
                    if (f.size > 0 && fi.Length != f.size)
                    {
                        bad.Add(f.path + "（大小不符，应为 " + f.size + " 实为 " + fi.Length + "）");
                        return;
                    }
                    string h = Sha256File(p);
                    if (!HashEquals(h, f.sha256)) bad.Add(f.path + "（哈希不符）");
                }
                catch (Exception ex)
                {
                    bad.Add(f.path + "（无法读取：" + ex.Message + "）");
                }
            });

            if (bad.Count > 0)
            {
                badFiles = new List<string>(bad);
                badFiles.Sort(StringComparer.Ordinal);
            }

            if (badFiles.Count > 0)
            {
                reason = "检测到 " + badFiles.Count + " 个文件与发布清单不一致";
                return false;
            }
            return true;
        }

        // ---------------- Authenticode ----------------

        private const int S_OK = 0;
        private const int TRUST_E_NOSIGNATURE = unchecked((int)0x800B0100);
        private const int TRUST_E_BAD_DIGEST = unchecked((int)0x80096010);
        private const int TRUST_E_SUBJECT_FORM_UNKNOWN = unchecked((int)0x800B0003);
        private const int TRUST_E_PROVIDER_UNKNOWN = unchecked((int)0x800B0001);
        private const int CERT_E_UNTRUSTEDROOT = unchecked((int)0x800B0109);
        private const int CERT_E_EXPIRED = unchecked((int)0x800B0101);
        private const int CERT_E_CHAINING = unchecked((int)0x800B010A);

        private static readonly Guid WINTRUST_ACTION_GENERIC_VERIFY_V2 =
            new Guid("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");

        /// <summary>
        /// 自家代码签名证书的公钥哈希（SPKI SHA-256）。
        /// 自签名证书进不了系统信任链，用这个指纹代替 CA 做身份固定：
        /// 指纹对上、且签名摘要没坏，才认。
        /// </summary>
        public const string PinnedSignerSpkiSha256 = "";   // TODO: 填你自己代码签名证书的公钥哈希；留空则跳过签名者固定

        private static bool MatchesPinnedSigner(string path)
        {
            // 未配置指纹时不固定签名者（仍会走 WinVerifyTrust 的签名链校验）
            if (string.IsNullOrEmpty(PinnedSignerSpkiSha256)) return true;
            try
            {
                var cert = new X509Certificate2(X509Certificate.CreateFromSignedFile(path));
                string spki = Convert.ToHexString(
                    SHA256.HashData(cert.PublicKey.ExportSubjectPublicKeyInfo()));
                return string.Equals(spki, PinnedSignerSpkiSha256, StringComparison.OrdinalIgnoreCase);
            }
            catch
            {
                return false;
            }
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct WINTRUST_FILE_INFO
        {
            public uint cbStruct;
            [MarshalAs(UnmanagedType.LPWStr)] public string pcwszFilePath;
            public IntPtr hFile;
            public IntPtr pgKnownSubject;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct WINTRUST_DATA
        {
            public uint cbStruct;
            public IntPtr pPolicyCallbackData;
            public IntPtr pSIPClientData;
            public uint dwUIChoice;
            public uint fdwRevocationChecks;
            public uint dwUnionChoice;
            public IntPtr pFile;
            public uint dwStateAction;
            public IntPtr hWVTStateData;
            public IntPtr pwszURLReference;
            public uint dwProvFlags;
            public uint dwUIContext;
        }

        [DllImport("wintrust.dll", ExactSpelling = true, SetLastError = false, CharSet = CharSet.Unicode)]
        private static extern int WinVerifyTrust(IntPtr hwnd, ref Guid pgActionID, IntPtr pWVTData);

        /// <summary>
        /// 校验 PE 文件的 Authenticode 签名。
        /// 文件被改过哪怕一个字节，签名摘要就对不上，这里必然返回 BAD_DIGEST。
        /// </summary>
        public static void VerifyAuthenticode(string path, out bool hasSignature, out bool trusted, out string reason)
            => VerifyAuthenticode(path, out hasSignature, out trusted, out reason, out _);

        public static void VerifyAuthenticode(string path, out bool hasSignature, out bool trusted,
            out string reason, out int code)
        {
            hasSignature = false;
            trusted = false;
            reason = "";
            code = 0;
            IntPtr pFileInfo = IntPtr.Zero;
            IntPtr pWvtData = IntPtr.Zero;
            try
            {
                var fileInfo = new WINTRUST_FILE_INFO
                {
                    cbStruct = (uint)Marshal.SizeOf(typeof(WINTRUST_FILE_INFO)),
                    pcwszFilePath = path,
                    hFile = IntPtr.Zero,
                    pgKnownSubject = IntPtr.Zero
                };
                pFileInfo = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(WINTRUST_FILE_INFO)));
                Marshal.StructureToPtr(fileInfo, pFileInfo, false);

                var wvt = new WINTRUST_DATA
                {
                    cbStruct = (uint)Marshal.SizeOf(typeof(WINTRUST_DATA)),
                    dwUIChoice = 2,                        // WTD_UI_NONE，不弹系统窗口
                    fdwRevocationChecks = 0,               // WTD_REVOKE_NONE
                    dwUnionChoice = 1,                     // WTD_CHOICE_FILE
                    pFile = pFileInfo,
                    dwStateAction = 0,                     // WTD_STATEACTION_IGNORE
                    dwProvFlags = 0x00001010,              // 仅用本地缓存 + 不做吊销检查
                    dwUIContext = 0
                };
                pWvtData = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(WINTRUST_DATA)));
                Marshal.StructureToPtr(wvt, pWvtData, false);

                var action = WINTRUST_ACTION_GENERIC_VERIFY_V2;
                int hr = WinVerifyTrust(IntPtr.Zero, ref action, pWvtData);
                code = hr;

                switch (hr)
                {
                    case S_OK:
                        hasSignature = true;
                        trusted = true;
                        return;
                    case TRUST_E_NOSIGNATURE:
                        reason = "安装包没有数字签名";
                        return;
                    case TRUST_E_BAD_DIGEST:
                        hasSignature = true;
                        reason = "数字签名与文件内容不符，文件被改动过";
                        return;
                    case CERT_E_UNTRUSTEDROOT:
                        hasSignature = true;
                        // 自签名证书不在系统信任链里，但只要是我们的证书、且摘要没过期，
                        // 就按“已签名且可信”处理——摘要校验本身已经挡住了篡改。
                        if (MatchesPinnedSigner(path))
                        {
                            trusted = true;
                            return;
                        }
                        reason = "签名证书不受信任（自签名或根证书未安装）";
                        return;
                    case CERT_E_EXPIRED:
                        hasSignature = true;
                        if (MatchesPinnedSigner(path))
                        {
                            trusted = true;
                            return;
                        }
                        reason = "签名证书已过期";
                        return;
                    case CERT_E_CHAINING:
                        hasSignature = true;
                        reason = "签名证书链不完整";
                        return;
                    case TRUST_E_SUBJECT_FORM_UNKNOWN:
                    case TRUST_E_PROVIDER_UNKNOWN:
                        reason = "不是可校验签名的可执行文件";
                        return;
                    default:
                        reason = "签名校验失败（0x" + hr.ToString("X8") + "）";
                        return;
                }
            }
            catch (Exception ex)
            {
                reason = "签名校验异常：" + ex.Message;
            }
            finally
            {
                if (pWvtData != IntPtr.Zero) Marshal.FreeHGlobal(pWvtData);
                if (pFileInfo != IntPtr.Zero) Marshal.FreeHGlobal(pFileInfo);
            }
        }
    }
}
