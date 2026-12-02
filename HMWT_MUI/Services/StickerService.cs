using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace HMWT_MUI.Services
{
    /// <summary>
    /// Стикеры: папки-паки в «Документы\HMWT\Stickers». Пак — это группа,
    /// как в Telegram/Discord: свои картинки, гифки и джпеги, можно завести
    /// сколько угодно паков и переключаться между ними.
    /// </summary>
    public static class StickerService
    {
        private static readonly string[] Allowed = { ".png", ".jpg", ".jpeg", ".gif", ".webp", ".bmp" };

        public const string DefaultPackName = "Мои стикеры";

        public static string Root => Path.Combine(AppPaths.Root, "Stickers");

        /// <summary>Список паков. Если ничего нет — создаём стартовый.</summary>
        public static IReadOnlyList<string> GetPacks()
        {
            try
            {
                Directory.CreateDirectory(Root);

                var packs = Directory.GetDirectories(Root)
                    .Select(Path.GetFileName)
                    .Where(n => !string.IsNullOrWhiteSpace(n))
                    .OrderBy(n => n, StringComparer.CurrentCultureIgnoreCase)
                    .ToList();

                if (packs.Count == 0)
                {
                    Directory.CreateDirectory(Path.Combine(Root, DefaultPackName));
                    packs.Add(DefaultPackName);
                }

                return packs;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[Stickers] паки: {ex.Message}");
                return new List<string>();
            }
        }

        /// <summary>Создаёт пак. Возвращает имя или null, если имя занято/пустое.</summary>
        public static string CreatePack(string name)
        {
            string clean = Sanitize(name);
            if (string.IsNullOrWhiteSpace(clean)) return null;

            try
            {
                string dir = Path.Combine(Root, clean);
                if (Directory.Exists(dir)) return null;
                Directory.CreateDirectory(dir);
                return clean;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[Stickers] пак: {ex.Message}");
                return null;
            }
        }

        public static void DeletePack(string name)
        {
            try
            {
                string dir = Path.Combine(Root, Sanitize(name));
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[Stickers] удаление пака: {ex.Message}");
            }
        }

        /// <summary>Файлы стикеров в паке (по времени добавления).</summary>
        public static IReadOnlyList<string> GetStickers(string pack)
        {
            try
            {
                string dir = Path.Combine(Root, Sanitize(pack));
                if (!Directory.Exists(dir)) return new List<string>();

                return Directory.GetFiles(dir)
                    .Where(f => Allowed.Contains(Path.GetExtension(f).ToLowerInvariant()))
                    .OrderByDescending(File.GetLastWriteTimeUtc)
                    .ToList();
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[Stickers] список: {ex.Message}");
                return new List<string>();
            }
        }

        /// <summary>
        /// Копирует выбранный файл в пак. Имя делаем уникальным по содержимому,
        /// чтобы один и тот же стикер не плодился дважды.
        /// </summary>
        public static string AddSticker(string pack, string sourcePath)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(sourcePath) || !File.Exists(sourcePath)) return null;

                string dir = Path.Combine(Root, Sanitize(pack));
                Directory.CreateDirectory(dir);

                string ext = Path.GetExtension(sourcePath).ToLowerInvariant();
                if (!Allowed.Contains(ext)) return null;

                string hash;
                using (var sha = System.Security.Cryptography.SHA1.Create())
                using (var stream = File.OpenRead(sourcePath))
                    hash = BitConverter.ToString(sha.ComputeHash(stream))
                        .Replace("-", "").Substring(0, 12).ToLowerInvariant();

                string target = Path.Combine(dir, hash + ext);
                if (!File.Exists(target)) File.Copy(sourcePath, target);

                return target;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[Stickers] добавление: {ex.Message}");
                return null;
            }
        }

        public static void DeleteSticker(string path)
        {
            try { if (File.Exists(path)) File.Delete(path); }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"[Stickers] удаление: {ex.Message}"); }
        }

        private static string Sanitize(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return "";

            string clean = new string(name.Trim()
                .Where(c => !Path.GetInvalidFileNameChars().Contains(c))
                .ToArray());

            clean = clean.Trim().TrimEnd('.');
            return clean.Length > 60 ? clean.Substring(0, 60).Trim() : clean;
        }
    }
}
