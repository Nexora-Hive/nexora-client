using System;
using System.IO;
using System.Text.Json;

namespace NexoraHive
{
    /// <summary>
    /// 本机保存的接口设置。密钥只落在当前用户的 AppData 下，不上传、不写入日志。
    /// </summary>
    public sealed class ProviderSettings
    {
        public string ProviderId { get; set; } = "nexora";
        public string ApiKey { get; set; } = "";
        public string Model { get; set; } = "";
        /// <summary>仅自定义接口使用：用户自己填的地址。</summary>
        public string BaseUrl { get; set; } = "";
    }

    public static class ProviderStore
    {
        private static readonly string Dir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "Nexora Hive");

        public static readonly string FilePath = Path.Combine(Dir, "provider.json");

        public static ProviderSettings Load()
        {
            try
            {
                if (!File.Exists(FilePath)) return new ProviderSettings();
                string json = File.ReadAllText(FilePath);
                var s = JsonSerializer.Deserialize<ProviderSettings>(json);
                if (s == null) return new ProviderSettings();
                if (string.IsNullOrEmpty(s.ProviderId)) s.ProviderId = "nexora";
                return s;
            }
            catch
            {
                return new ProviderSettings();
            }
        }

        public static void Save(ProviderSettings s)
        {
            if (s == null) return;
            Directory.CreateDirectory(Dir);
            string json = JsonSerializer.Serialize(s, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(FilePath, json);
        }
    }
}
