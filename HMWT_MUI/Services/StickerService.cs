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
        private static readonly string[] Allowed = { ".png", ".jpg", ".jpeg", ".gif", ".webp", ".bmp", ".webm" };

        public const string DefaultPackName = "Мои стикеры";

        public static string Root => Path.Combine(AppPaths.Root, "Stickers");

        /// <summary>Переименовывает пак (папку). Возвращает false, если имя занято.</summary>
        public static bool RenamePack(string oldName, string newName, out string error)
        {
            error = "";
            try
            {
                if (string.IsNullOrWhiteSpace(oldName) || string.IsNullOrWhiteSpace(newName))
                {
                    error = "Пустое имя пака.";
                    return false;
                }

                foreach (char bad in Path.GetInvalidFileNameChars())
                    newName = newName.Replace(bad, '_');

                newName = newName.Trim();
                if (newName.Length == 0)
                {
                    error = "Пустое имя пака.";
                    return false;
                }

                string root = Root;
                string from = Path.Combine(root, oldName);
                string to = Path.Combine(root, newName);

                if (!Directory.Exists(from)) { error = "Пак не найден."; return false; }
                if (Directory.Exists(to) && !string.Equals(oldName, newName, StringComparison.OrdinalIgnoreCase))
                {
                    error = "Пак с таким именем уже есть.";
                    return false;
                }

                Directory.Move(from, to);
                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }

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

        /// <summary>
        /// Импорт папки со стикерами. Если внутри есть подпапки с картинками —
        /// каждая становится отдельным паком (удобно перенести сразу коллекцию).
        /// </summary>
        public static int ImportFolder(string folderPath)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(folderPath) || !Directory.Exists(folderPath)) return 0;

                var subdirs = Directory.GetDirectories(folderPath)
                    .Where(d => Directory.GetFiles(d).Any(IsAllowed))
                    .ToList();

                int packs = 0;
                if (subdirs.Count > 0)
                {
                    foreach (string dir in subdirs)
                        if (ImportPackFolder(dir) != null) packs++;
                }
                else if (ImportPackFolder(folderPath) != null)
                {
                    packs = 1;
                }

                return packs;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[Stickers] импорт папки: {ex.Message}");
                return 0;
            }
        }

        /// <summary>Импорт zip-архива с паком (или набором паков).</summary>
        public static int ImportZip(string zipPath)
        {
            string temp = null;
            try
            {
                if (string.IsNullOrWhiteSpace(zipPath) || !File.Exists(zipPath)) return 0;

                temp = Path.Combine(Path.GetTempPath(), "hmwt-stickers-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(temp);

                System.IO.Compression.ZipFile.ExtractToDirectory(zipPath, temp);

                // Имя архива как имя пака (если внутри нет подпапок)
                var dirs = Directory.GetDirectories(temp);
                int packs = 0;

                if (dirs.Length == 0)
                {
                    string name = UniquePackName(
                        Path.GetFileNameWithoutExtension(zipPath) ?? DefaultPackName);
                    Directory.CreateDirectory(Path.Combine(Root, name));
                    foreach (string file in Directory.GetFiles(temp))
                        if (IsAllowed(file)) CopyAsSticker(Path.Combine(Root, name), file);
                    packs = 1;
                }
                else
                {
                    packs = ImportFolder(temp);
                }

                return packs;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[Stickers] импорт zip: {ex.Message}");
                return 0;
            }
            finally
            {
                try { if (temp != null && Directory.Exists(temp)) Directory.Delete(temp, true); } catch { }
            }
        }

        /// <summary>Экспорт пака в zip: стикеры с оригинальными расширениями.</summary>
        public static bool ExportPack(string pack, string zipPath)
        {
            try
            {
                string dir = Path.Combine(Root, Sanitize(pack));
                if (!Directory.Exists(dir)) return false;

                if (File.Exists(zipPath)) File.Delete(zipPath);
                System.IO.Compression.ZipFile.CreateFromDirectory(dir, zipPath,
                    System.IO.Compression.CompressionLevel.Optimal, false);
                return true;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[Stickers] экспорт: {ex.Message}");
                return false;
            }
        }

        private static string ImportPackFolder(string dir)
        {
            var files = Directory.GetFiles(dir).Where(IsAllowed).ToList();
            if (files.Count == 0) return null;

            string name = UniquePackName(Path.GetFileName(dir));
            string target = Path.Combine(Root, name);
            Directory.CreateDirectory(target);

            foreach (string file in files) CopyAsSticker(target, file);
            return name;
        }

        private static string CopyAsSticker(string dir, string source)
        {
            string ext = Path.GetExtension(source).ToLowerInvariant();
            string hash;
            using (var sha = System.Security.Cryptography.SHA1.Create())
            using (var stream = File.OpenRead(source))
                hash = BitConverter.ToString(sha.ComputeHash(stream))
                    .Replace("-", "").Substring(0, 12).ToLowerInvariant();

            string target = Path.Combine(dir, hash + ext);
            if (!File.Exists(target)) File.Copy(source, target);
            return target;
        }

        private static string UniquePackName(string baseName)
        {
            string name = Sanitize(baseName);
            if (string.IsNullOrWhiteSpace(name)) name = DefaultPackName;

            string candidate = name;
            int index = 2;
            while (Directory.Exists(Path.Combine(Root, candidate)))
            {
                candidate = name + " (" + index + ")";
                index++;
            }
            return candidate;
        }

        private static bool IsAllowed(string path) =>
            Allowed.Contains(Path.GetExtension(path).ToLowerInvariant());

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
