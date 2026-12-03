using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace HMWT_MUI.Services
{
    /// <summary>
    /// Обновления с GitHub: смотрим последний релиз репозитория, сравниваем
    /// версии, качаем установщик и проверяем его SHA-256 из ответа GitHub.
    /// </summary>
    public static class UpdateService
    {
        public const string Owner = "ARBOPAS";
        public const string Repository = "HMWT_WPF";

        private const string ApiLatest =
            "https://api.github.com/repos/" + Owner + "/" + Repository + "/releases/latest";

        private static readonly HttpClient Http = CreateClient();

        private static HttpClient CreateClient()
        {
            try
            {
                ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            }
            catch { }

            var client = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
            client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("HMWT-Grimoire", "1.0"));
            client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
            return client;
        }

        /// <summary>Есть ли сеть и доступен ли GitHub (быстрая проверка перед запросом).</summary>
        public static async Task<UpdateInfo> CheckAsync(CancellationToken token = default)
        {
            string json;
            using (var response = await Http.GetAsync(ApiLatest, token).ConfigureAwait(false))
            {
                if (response.StatusCode == HttpStatusCode.NotFound)
                    throw new InvalidOperationException("На GitHub нет опубликованных релизов.");

                response.EnsureSuccessStatusCode();
                json = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
            }

            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;

            string tag = root.TryGetProperty("tag_name", out var t) ? (t.GetString() ?? "") : "";
            string name = root.TryGetProperty("name", out var n) ? (n.GetString() ?? "") : tag;
            string notes = root.TryGetProperty("body", out var b) ? (b.GetString() ?? "") : "";

            if (!TryParseVersion(tag, out Version latest))
                throw new InvalidOperationException("Не удалось разобрать версию релиза: " + tag);

            var info = new UpdateInfo
            {
                Version = latest,
                Tag = tag,
                Name = name,
                Notes = notes,
                CurrentVersion = Net.NetVersions.AppVersion
            };

            if (root.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
            {
                foreach (var asset in assets.EnumerateArray())
                {
                    string assetName = asset.TryGetProperty("name", out var an) ? (an.GetString() ?? "") : "";
                    if (!assetName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) continue;
                    if (assetName.IndexOf("Setup", StringComparison.OrdinalIgnoreCase) < 0) continue;

                    info.InstallerUrl = asset.TryGetProperty("browser_download_url", out var u)
                        ? (u.GetString() ?? "") : "";
                    info.InstallerName = assetName;
                    info.Size = asset.TryGetProperty("size", out var s) && s.TryGetInt64(out long size) ? size : 0;

                    string digest = asset.TryGetProperty("digest", out var d) ? (d.GetString() ?? "") : "";
                    if (digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase))
                        info.Sha256 = digest.Substring("sha256:".Length).Trim();

                    break;
                }
            }

            return info;
        }

        /// <summary>
        /// Качает установщик во временную папку и проверяет SHA-256.
        /// Прогресс — от 0 до 1.
        /// </summary>
        public static async Task<string> DownloadAsync(UpdateInfo info, IProgress<double> progress,
            CancellationToken token = default)
        {
            if (info == null) throw new ArgumentNullException(nameof(info));
            if (string.IsNullOrWhiteSpace(info.InstallerUrl))
                throw new InvalidOperationException("В релизе нет установщика .exe.");

            string dir = Path.Combine(Path.GetTempPath(), "HMWT_Updates");
            Directory.CreateDirectory(dir);

            string target = Path.Combine(dir, info.InstallerName);
            string partial = target + ".part";

            using (var response = await Http.GetAsync(info.InstallerUrl,
                       HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false))
            {
                response.EnsureSuccessStatusCode();

                long total = response.Content.Headers.ContentLength ?? info.Size;
                using var source = await response.Content.ReadAsStreamAsync().ConfigureAwait(false);
                using var file = File.Create(partial);

                byte[] buffer = new byte[81920];
                long readTotal = 0;
                int read;
                while ((read = await source.ReadAsync(buffer, 0, buffer.Length, token).ConfigureAwait(false)) > 0)
                {
                    await file.WriteAsync(buffer, 0, read, token).ConfigureAwait(false);
                    readTotal += read;

                    if (total > 0)
                        progress?.Report(Math.Min(1.0, (double)readTotal / total));
                }
            }

            if (File.Exists(target)) File.Delete(target);
            File.Move(partial, target);

            progress?.Report(1.0);

            if (!string.IsNullOrWhiteSpace(info.Sha256))
            {
                string actual = HashFile(target);
                if (!string.Equals(actual, info.Sha256, StringComparison.OrdinalIgnoreCase))
                {
                    try { File.Delete(target); } catch { }
                    throw new InvalidOperationException(
                        "Контрольная сумма установщика не совпала. Скачивание отменено.");
                }
            }

            return target;
        }

        private static string HashFile(string path)
        {
            using var sha = SHA256.Create();
            using var stream = File.OpenRead(path);
            return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "").ToLowerInvariant();
        }

        /// <summary>Запускает установщик и закрывает приложение.</summary>
        public static void Install(string installerPath)
        {
            if (string.IsNullOrWhiteSpace(installerPath) || !File.Exists(installerPath))
                throw new FileNotFoundException("Установщик не найден.", installerPath);

            Process.Start(new ProcessStartInfo(installerPath)
            {
                Arguments = "/SILENT /CLOSEAPPLICATIONS /NORESTART /SP-",
                UseShellExecute = true
            });
        }

        /// <summary>Разбирает тег вида v1.3.24.0 (или 1.3.24.0).</summary>
        public static bool TryParseVersion(string tag, out Version version)
        {
            version = null;
            string clean = (tag ?? "").Trim().TrimStart('v', 'V');
            if (clean.Length == 0) return false;

            if (Version.TryParse(clean, out Version parsed))
            {
                version = parsed;
                return true;
            }

            return false;
        }

        /// <summary>Сравнение версий: true, если latest новее current.</summary>
        public static bool IsNewer(string latestTag, string currentVersion)
        {
            if (!TryParseVersion(latestTag, out Version latest)) return false;
            if (!Version.TryParse((currentVersion ?? "").Trim(), out Version current)) return true;
            return latest > current;
        }
    }

    /// <summary>Данные о найденном обновлении.</summary>
    public sealed class UpdateInfo
    {
        public Version Version { get; set; }
        public string Tag { get; set; } = "";
        public string Name { get; set; } = "";
        public string Notes { get; set; } = "";
        public string CurrentVersion { get; set; } = "";
        public string InstallerUrl { get; set; } = "";
        public string InstallerName { get; set; } = "";
        public long Size { get; set; }
        public string Sha256 { get; set; } = "";
    }
}
