using System;
using System.IO;
using System.Linq;

namespace HMWT_MUI.Services
{
    /// <summary>
    /// Картинки чата на хосте: лежат рядом с комнатой, поэтому история
    /// с картинками переживает перезапуск и доступна новым участникам.
    /// В ленте едет только id, байты выдаются по запросу.
    /// </summary>
    public static class ChatImageStore
    {
        private static readonly string[] Allowed = { ".png", ".jpg", ".jpeg", ".gif", ".webp", ".bmp", ".webm" };

        private static string Dir(string roomId)
            => Path.Combine(AppPaths.Root, "Rooms", Sanitize(roomId), "images");

        /// <summary>Сохраняет байты картинки и возвращает путь (или null).</summary>
        public static string Save(string roomId, string imageId, string extension, byte[] bytes)
        {
            try
            {
                if (bytes == null || bytes.Length == 0) return null;
                if (string.IsNullOrWhiteSpace(imageId)) return null;

                string ext = Normalize(extension);
                string dir = Dir(roomId);
                Directory.CreateDirectory(dir);

                string path = Path.Combine(dir, Sanitize(imageId) + ext);
                File.WriteAllBytes(path, bytes);
                return path;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[ChatImageStore] сохранение: {ex.Message}");
                return null;
            }
        }

        /// <summary>Путь к сохранённой картинке (null, если её нет).</summary>
        public static string Resolve(string roomId, string imageId, string extension)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(imageId)) return null;

                string dir = Dir(roomId);
                if (!Directory.Exists(dir)) return null;

                string ext = Normalize(extension);
                string path = Path.Combine(dir, Sanitize(imageId) + ext);
                if (File.Exists(path)) return path;

                // Расширение могло не дойти — ищем по id с любым допустимым
                foreach (string candidate in Directory.GetFiles(dir, Sanitize(imageId) + ".*"))
                    if (Allowed.Contains(Path.GetExtension(candidate).ToLowerInvariant()))
                        return candidate;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[ChatImageStore] поиск: {ex.Message}");
            }

            return null;
        }

        private static string Normalize(string extension)
        {
            string ext = (extension ?? "").Trim().ToLowerInvariant();
            if (!ext.StartsWith(".")) ext = "." + ext;
            return Allowed.Contains(ext) ? ext : ".png";
        }

        private static string Sanitize(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return "";

            foreach (char bad in Path.GetInvalidFileNameChars())
                name = name.Replace(bad, '_');

            return name.Length > 80 ? name.Substring(0, 80) : name;
        }
    }
}
