using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows.Forms;

namespace NexoraHive
{
    internal static class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
            // 供打包脚本与人工核验使用的无界面入口：
            //   NexoraHive.exe --verify [目录] [--out 结果文件]
            // 退出码：0 = 全部一致，1 = 有不一致，2 = 无法执行校验
            if (args != null && args.Length > 0 &&
                string.Equals(args[0], "--verify", StringComparison.OrdinalIgnoreCase))
            {
                Environment.ExitCode = RunVerify(args);
                return;
            }

            // 单个文件的 Authenticode 判定，供发版脚本核验：
            //   NexoraHive.exe --sig 文件路径 [--out 结果文件]
            if (args != null && args.Length > 1 &&
                string.Equals(args[0], "--sig", StringComparison.OrdinalIgnoreCase))
            {
                Environment.ExitCode = RunSig(args);
                return;
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);

            // 启动自检：发布目录里带签名清单时，逐文件核对哈希。
            // 清单签名用离线私钥签，改程序的人没有私钥，改不出合法的清单。
            bool ok = Integrity.VerifyInstallDir(
                AppContext.BaseDirectory, out string reason, out var bad, out string version);

            if (!ok)
            {
                string detail = bad != null && bad.Count > 0
                    ? string.Join("\n", bad.GetRange(0, Math.Min(bad.Count, 8)))
                    : reason;

                MessageBox.Show(
                    "程序文件与发布清单不一致，已停止启动。\n\n" + detail +
                    "\n\n请重新下载安装包。",
                    "Nexora - 文件被篡改",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);

                try
                {
                    Process.Start(new ProcessStartInfo(Endpoint.DownloadUrl) { UseShellExecute = true });
                }
                catch { }
                return;
            }

            Application.Run(new MainForm());
        }

        private static int RunVerify(string[] args)
        {
            string dir = AppContext.BaseDirectory;
            string outPath = "";

            for (int i = 1; i < args.Length; i++)
            {
                if (string.Equals(args[i], "--out", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                {
                    outPath = args[++i];
                }
                else if (Directory.Exists(args[i]))
                {
                    dir = args[i];
                }
            }

            var sb = new StringBuilder();
            int code;
            try
            {
                bool ok = Integrity.VerifyInstallDir(dir, out string reason, out var bad, out string version);
                sb.AppendLine("目录: " + dir);
                sb.AppendLine("版本: " + (string.IsNullOrEmpty(version) ? "<无清单>" : version));
                sb.AppendLine("结果: " + (ok ? "PASS" : "FAIL"));
                sb.AppendLine("说明: " + reason);
                foreach (var b in bad) sb.AppendLine("  - " + b);
                code = ok ? 0 : 1;
            }
            catch (Exception ex)
            {
                sb.AppendLine("异常: " + ex.Message);
                code = 2;
            }

            try
            {
                if (!string.IsNullOrEmpty(outPath))
                    File.WriteAllText(outPath, sb.ToString(), new UTF8Encoding(false));
            }
            catch { }

            return code;
        }

        private static int RunSig(string[] args)
        {
            string target = args[1];
            string outPath = "";
            for (int i = 2; i < args.Length; i++)
            {
                if (string.Equals(args[i], "--out", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                    outPath = args[++i];
            }

            var sb = new StringBuilder();
            int code;
            try
            {
                Integrity.VerifyAuthenticode(target,
                    out bool hasSig, out bool trusted, out string reason, out int hr);

                sb.AppendLine("文件: " + target);
                sb.AppendLine("有签名: " + (hasSig ? "是" : "否"));
                sb.AppendLine("可信: " + (trusted ? "是" : "否"));
                sb.AppendLine("WinVerifyTrust: 0x" + hr.ToString("X8"));
                sb.AppendLine("说明: " + reason);
                code = trusted ? 0 : 1;
            }
            catch (Exception ex)
            {
                sb.AppendLine("异常: " + ex.Message);
                code = 2;
            }

            try
            {
                if (!string.IsNullOrEmpty(outPath))
                    File.WriteAllText(outPath, sb.ToString(), new UTF8Encoding(false));
            }
            catch { }

            return code;
        }
    }
}
