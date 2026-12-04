using System;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using HMWT_MUI.Services;
using Microsoft.Win32;

namespace HMWT_MUI.Views
{
    /// <summary>
    /// Вкладка настроек внутри окна персонажа.
    ///
    /// Раньше настройки были отдельным окном, но оно ссылалось на стили главного
    /// окна (GhostBtn, RoomPrimaryBtn) — их нет в области видимости другого окна,
    /// и оно падало при разборе разметки. Здесь стили объявлены на месте,
    /// а сама вкладка живёт рядом с остальными вкладками персонажа.
    /// </summary>
    public partial class SettingsView : UserControl
    {
        /// <summary>Чтобы начальная установка значений не срабатывала как правка.</summary>
        private bool _ready;

        public SettingsView()
        {
            InitializeComponent();
            LoadCurrentValues();
            _ready = true;
        }

        /// <summary>Список персонажей для экспорта в «Данных».</summary>
        private void FillDataCharacters()
        {
            try
            {
                cbDataCharacter.Items.Clear();
                var table = DatabaseHelper.GetAllCharacters();
                foreach (System.Data.DataRow row in table.Rows)
                {
                    cbDataCharacter.Items.Add(new ComboBoxItem
                    {
                        Content = row["name"]?.ToString() ?? "Персонаж",
                        Tag = row["id_character"]
                    });
                }

                if (cbDataCharacter.Items.Count > 0) cbDataCharacter.SelectedIndex = 0;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[Настройки] список персонажей: {ex.Message}");
            }
        }

        private int SelectedDataCharacterId()
        {
            return cbDataCharacter.SelectedItem is ComboBoxItem item &&
                   int.TryParse(item.Tag?.ToString(), out int id)
                ? id
                : 0;
        }

        private void SetDataHint(string text)
        {
            txtDataHint.Text = text ?? "";
        }

        private void BtnExportCharacterData_Click(object sender, RoutedEventArgs e)
        {
            int id = SelectedDataCharacterId();
            if (id <= 0)
            {
                SetDataHint("Сначала выберите персонажа.");
                return;
            }

            var dialog = new SaveFileDialog
            {
                Title = "Экспорт персонажа",
                Filter = "Пакет персонажа (*.hmwtpack)|*.hmwtpack",
                FileName = "Персонаж.hmwtpack"
            };

            if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;

            bool ok = CharacterPackService.Export(dialog.FileName, id, out string error);
            SetDataHint(ok ? "Персонаж сохранён: " + dialog.FileName : "Ошибка экспорта: " + error);
        }

        private void BtnImportCharacterData_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFileDialog
            {
                Title = "Импорт персонажа",
                Filter = "Пакет персонажа (*.hmwtpack)|*.hmwtpack|Все файлы (*.*)|*.*"
            };

            if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;

            bool ok = CharacterPackService.Import(dialog.FileName, out int newId, out string name, out string error);
            if (ok) FillDataCharacters();

            SetDataHint(ok
                ? $"Импортирован персонаж «{name}» (id {newId})."
                : "Ошибка импорта: " + error);
        }

        private void BtnExportCatalogs_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new SaveFileDialog
            {
                Title = "Экспорт предметов и заклинаний",
                Filter = "Пакет справочника (*.hmwtpack)|*.hmwtpack",
                FileName = "Справочник.hmwtpack"
            };

            if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;

            var manifest = ShareService.Export(dialog.FileName, out string error);
            SetDataHint(error.Length > 0
                ? "Ошибка экспорта: " + error
                : $"Сохранено: предметов {manifest?.Items?.Count ?? 0}, заклинаний {manifest?.Spells?.Count ?? 0}.");
        }

        private void BtnImportCatalogs_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFileDialog
            {
                Title = "Импорт справочника",
                Filter = "Пакет справочника (*.hmwtpack)|*.hmwtpack|Все файлы (*.*)|*.*"
            };

            if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;

            var result = ShareService.Import(dialog.FileName, SelectedDataCharacterId());
            SetDataHint(result == null ? "Импорт не удался." : "Справочник импортирован.");
        }

        private void BtnExportBestiary_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new SaveFileDialog
            {
                Title = "Экспорт бестиария",
                Filter = "Пакет бестиария (*.hmwtpack)|*.hmwtpack",
                FileName = "Бестиарий.hmwtpack"
            };

            if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;

            bool ok = BestiaryPackService.Export(dialog.FileName, BestiaryService.LoadAll(),
                "Бестиарий", "HMWT", out int images, out string error);
            SetDataHint(ok ? $"Бестиарий сохранён, картинок: {images}." : "Ошибка экспорта: " + error);
        }

        private void BtnImportBestiary_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFileDialog
            {
                Title = "Импорт бестиария",
                Filter = "Пакет бестиария (*.hmwtpack)|*.hmwtpack|Все файлы (*.*)|*.*"
            };

            if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;

            bool ok = BestiaryPackService.Import(dialog.FileName, out int added, out int skipped, out string error);
            SetDataHint(ok
                ? $"Добавлено существ: {added}, пропущено: {skipped}."
                : "Ошибка импорта: " + error);
        }

        private void BtnExportAllData_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new SaveFileDialog
            {
                Title = "Экспорт всех данных",
                Filter = "Данные HMWT (*.hmwtpack)|*.hmwtpack",
                FileName = $"HMWT_данные_{DateTime.Now:yyyy-MM-dd}.hmwtpack"
            };

            if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;

            try
            {
                int files = DataPackService.Export(dialog.FileName);
                SetDataHint($"Готово: {files} файлов в пакете.");
            }
            catch (Exception ex)
            {
                SetDataHint("Ошибка экспорта: " + ex.Message);
            }
        }

        private void BtnImportAllData_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFileDialog
            {
                Title = "Импорт всех данных",
                Filter = "Данные HMWT (*.hmwtpack)|*.hmwtpack|Архив ZIP (*.zip)|*.zip|Все файлы (*.*)|*.*"
            };

            if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;

            if (!Windows.MessageDialog.Confirm(Window.GetWindow(this),
                    "Данные из пакета заменят текущие: базу, карты, фото, токены и комнаты.\n" +
                    "Текущая база будет сохранена в Backups. Продолжить?",
                    "Импорт данных", "Импортировать", "Отмена", true))
                return;

            try
            {
                int files = DataPackService.StageImport(dialog.FileName);
                SetDataHint($"Пакет распакован: {files} файлов. Данные применятся при следующем запуске.");

                if (Windows.MessageDialog.Confirm(Window.GetWindow(this),
                        "Применить сейчас? Приложение перезапустится.",
                        "Импорт данных", "Перезапустить", "Позже", false))
                {
                    string exe = System.Reflection.Assembly.GetEntryAssembly()?.Location;
                    if (!string.IsNullOrEmpty(exe)) Process.Start(exe);
                    Application.Current.Shutdown();
                }
            }
            catch (Exception ex)
            {
                SetDataHint("Ошибка импорта: " + ex.Message);
            }
        }

        private void BtnOpenDataFolder_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                Directory.CreateDirectory(AppPaths.Root);
                Process.Start(new ProcessStartInfo("explorer.exe", AppPaths.Root) { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                SetDataHint("Не удалось открыть папку: " + ex.Message);
            }
        }

        private void LoadCurrentValues()
        {
            int percent = UiScaleManager.CurrentPercent;
            sldScale.Value = Math.Max(sldScale.Minimum, Math.Min(sldScale.Maximum, percent));
            txtScaleValue.Text = percent + "%";
            UpdateScaleHint(percent);

            switch (GifQualityService.Current)
            {
                case GifQuality.Low: rbGifLow.IsChecked = true; break;
                case GifQuality.High: rbGifHigh.IsChecked = true; break;
                default: rbGifMedium.IsChecked = true; break;
            }

            txtGifHint.Text = $"Сейчас: {GifQualityService.Describe(GifQualityService.Current)}. " +
                              $"Кадров на анимацию: до {GifQualityService.MaxFrames}.";

            chkLightTheme.IsChecked = LightTheme;
            chkTopTabs.IsChecked = TopTabs;
            chkNotificationSound.IsChecked = UiPreferences.NotificationSoundEnabled;
            UpdateNotificationSoundHint();

            txtSrdHint.Text = $"Сейчас в базе: предметов {SrdItemImporter.GetCount()}, " +
                              $"заклинаний {SpellJsonImporter.GetCount()}, " +
                              $"разделов справочника {SrdImportService.GetCategories().Count}.";

            FillDataCharacters();
        }

        /// <summary>
        /// Светлая тема. Чтение и запись живут в UiPreferences: вкладке настроек
        /// незачем зависеть от класса приложения.
        /// </summary>
        public static bool LightTheme
        {
            get { return UiPreferences.IsLightTheme; }
            set { UiPreferences.SetLightTheme(value); }
        }

        /// <summary>
        /// Вкладки сверху: полоса вкладок переезжает в верхнюю строку окна.
        /// </summary>
        public static bool TopTabs
        {
            get { return UiPreferences.TopTabs; }
            set { UiPreferences.TopTabs = value; }
        }

        /// <summary>
        /// Переключатели оформления.
        ///
        /// Применить их на лету нельзя: цвета подставлены в стили в момент загрузки
        /// словаря, поэтому уже собранные окна сохранят прежние кисти. Настройка
        /// сохраняется, а вариант вступает в силу при следующем запуске — рядом
        /// стоит кнопка перезапуска.
        /// </summary>
        private void Appearance_Changed(object sender, RoutedEventArgs e)
        {
            if (!_ready) return;

            LightTheme = chkLightTheme.IsChecked == true;
            TopTabs = chkTopTabs.IsChecked == true;
            Note("Сохранено. Оформление применится после перезапуска.");
        }

        private void BtnRestartApp_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                string exe = System.Reflection.Assembly.GetEntryAssembly()?.Location;
                if (!string.IsNullOrEmpty(exe)) System.Diagnostics.Process.Start(exe);
                Application.Current.Shutdown();
            }
            catch (Exception ex)
            {
                Note("Не удалось перезапустить: " + ex.Message);
            }
        }

        private void NotificationSound_Changed(object sender, RoutedEventArgs e)
        {
            if (!_ready) return;

            UiPreferences.NotificationSoundEnabled = chkNotificationSound.IsChecked == true;
            NotificationSoundService.Reload();
            Note(UiPreferences.NotificationSoundEnabled
                ? "Звук уведомлений включён."
                : "Звук уведомлений выключен.");
        }

        private void BtnNotificationPick_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFileDialog
            {
                Title = "Звук уведомления",
                Filter = "Аудио (*.wav;*.mp3;*.wma;*.m4a;*.aac)|*.wav;*.mp3;*.wma;*.m4a;*.aac|" +
                         "WAV (*.wav)|*.wav|MP3 (*.mp3)|*.mp3|Все файлы (*.*)|*.*"
            };
            if (dialog.ShowDialog() != true) return;

            try
            {
                string ext = Path.GetExtension(dialog.FileName).ToLowerInvariant();
                switch (ext)
                {
                    case ".wav":
                    case ".mp3":
                    case ".wma":
                    case ".m4a":
                    case ".aac":
                        break;
                    default:
                        Note("Поддерживаются WAV, MP3, WMA, M4A и AAC.");
                        return;
                }

                string target = Path.Combine(PhotoHelper.GetWritableRoot(), "notify-custom" + ext);
                if (!string.Equals(dialog.FileName, target, StringComparison.OrdinalIgnoreCase))
                    File.Copy(dialog.FileName, target, true);

                // Старые файлы другого формата больше не нужны
                foreach (string old in Directory.GetFiles(PhotoHelper.GetWritableRoot(), "notify-custom.*"))
                {
                    if (string.Equals(old, target, StringComparison.OrdinalIgnoreCase)) continue;
                    try { File.Delete(old); } catch { }
                }

                // WAV проверяем сразу; MP3/WMA/M4A отдаём MediaPlayer
                if (ext == ".wav")
                {
                    using var check = new System.Media.SoundPlayer(target);
                    check.Load();
                }

                UiPreferences.NotificationSoundPath = "notify-custom" + ext;
                UiPreferences.NotificationSoundEnabled = true;
                chkNotificationSound.IsChecked = true;
                NotificationSoundService.Reload();
                UpdateNotificationSoundHint();
                NotificationSoundService.Preview();
                Note("Свой звук уведомления сохранён.");
            }
            catch (Exception ex)
            {
                Note("Не удалось прочитать звук: " + ex.Message);
            }
        }

        private void BtnNotificationPreview_Click(object sender, RoutedEventArgs e)
        {
            NotificationSoundService.Preview();
            Note("Проигрываю звук уведомления.");
        }

        private void BtnNotificationReset_Click(object sender, RoutedEventArgs e)
        {
            UiPreferences.NotificationSoundPath = "";
            NotificationSoundService.Reload();
            UpdateNotificationSoundHint();
            NotificationSoundService.Preview();
            Note("Возвращён встроенный звук.");
        }

        private void UpdateNotificationSoundHint()
        {
            if (txtNotificationSound == null) return;

            string path = UiPreferences.NotificationSoundPath;
            if (string.IsNullOrWhiteSpace(path))
            {
                txtNotificationSound.Text = "Сейчас: встроенный звук «Гримуар».";
                return;
            }

            string full = PhotoHelper.ResolvePhotoPath(path) ?? path;
            txtNotificationSound.Text = File.Exists(full)
                ? "Сейчас: свой файл " + Path.GetFileName(full)
                : "Свой файл не найден — будет встроенный звук.";
        }

        #region === ДЕЙСТВИЯ ===

        private void SldScale_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (!_ready) return;

            int percent = (int)Math.Round(e.NewValue);
            txtScaleValue.Text = percent + "%";
            UpdateScaleHint(percent);

            // Применяется ко всем окнам сразу
            UiScaleManager.Apply(percent, save: true);
            Note("Масштаб сохранён");
        }

        private void BtnScaleAuto_Click(object sender, RoutedEventArgs e)
        {
            int percent = UiScaleManager.GuessForScreen();
            sldScale.Value = percent;
            Note($"Подобрано по экрану: {percent}%");
        }

        private void UpdateScaleHint(int percent)
        {
            if (txtScaleHint == null) return;

            double screenW = SystemParameters.WorkArea.Width;
            double screenH = SystemParameters.WorkArea.Height;

            txtScaleHint.Text =
                $"Экран {screenW:0}×{screenH:0} при масштабе {percent}% даёт примерно " +
                $"{screenW / (percent / 100.0):0}×{screenH / (percent / 100.0):0} логических точек. " +
                "Вёрстка рассчитана на 1280×800.";
        }

        private void GifQuality_Checked(object sender, RoutedEventArgs e)
        {
            if (!_ready) return;

            GifQuality quality = GifQuality.Medium;
            if (rbGifLow.IsChecked == true) quality = GifQuality.Low;
            else if (rbGifHigh.IsChecked == true) quality = GifQuality.High;

            GifQualityService.Set(quality);

            txtGifHint.Text = $"Установлено: {GifQualityService.Describe(quality)}. " +
                              $"Кадров на анимацию: до {GifQualityService.MaxFrames}. " +
                              "Кэш сброшен, картинки перечитаются при следующем наведении.";

            Note("Режим анимации сохранён");
        }

        /// <summary>
        /// Импорт справочников из базы 5e SRD.
        ///
        /// Выбирается любой файл из нужной папки: по нему определяется сама папка,
        /// а дальше разбираются все 5e-SRD-*.json, которые в ней лежат. Так не
        /// нужен отдельный диалог выбора папки, а промахнуться мимо языка сложно —
        /// файлы базы разложены по папкам en, ru, fr-FR.
        /// </summary>
        private void BtnImportSrd_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new Microsoft.Win32.OpenFileDialog
            {
                Title = "Укажите любой файл базы 5e SRD",
                Filter = "База 5e SRD (5e-SRD-*.json)|5e-SRD-*.json|Файлы JSON (*.json)|*.json"
            };
            if (dialog.ShowDialog() != true) return;

            try
            {
                string folder = System.IO.Path.GetDirectoryName(dialog.FileName);
                var result = SrdDatabaseImporter.Import(folder);

                txtSrdHint.Text = result.Describe();
                Note(result.Total > 0
                    ? $"Импортировано записей: {result.Total}"
                    : "Подходящих файлов в папке не нашлось");
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[Settings] импорт SRD: {ex.Message}");
                txtSrdHint.Text = "Импорт не удался: " + ex.Message;
            }
        }

        /// <summary>
        /// Дополнение второй базой.
        ///
        /// Перевод SRD сделан не полностью: в русской папке нет заклинаний
        /// и магических предметов, а часть записей просто не переведена. Вторая
        /// база закрывает эти пробелы — совпадающие записи пропускаются по ключу
        /// index, которого язык не касается.
        /// </summary>
        private void BtnFillSrd_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new Microsoft.Win32.OpenFileDialog
            {
                Title = "Укажите файл базы, которой дополнить",
                Filter = "База 5e SRD (5e-SRD-*.json)|5e-SRD-*.json|Файлы JSON (*.json)|*.json"
            };
            if (dialog.ShowDialog() != true) return;

            try
            {
                string folder = System.IO.Path.GetDirectoryName(dialog.FileName);
                var result = SrdDatabaseImporter.Import(folder, fillGaps: true);

                txtSrdHint.Text = result.Describe();
                Note(result.Total > 0
                    ? $"Добавлено записей: {result.Total}"
                    : "Добавлять нечего — всё уже есть");
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[Settings] дополнение SRD: {ex.Message}");
                txtSrdHint.Text = "Дополнение не удалось: " + ex.Message;
            }
        }

        private void Note(string text)
        {
            if (txtSaved != null) txtSaved.Text = text;
        }

        private void BtnCleanupCache_Click(object sender, RoutedEventArgs e)
        {
            var report = CacheCleanupService.Scan();
            if (report.Count == 0)
            {
                HMWT_MUI.Windows.MessageDialog.Info(this,
                    "Нечего чистить: кэш карт и фотографий комнат уже в порядке.",
                    "Очистка кэша");
                return;
            }

            string text =
                "Будут удалены только временные данные:\n" +
                $"• карты: дубликаты, эскизы и скачанные копии — {report.MapFiles} файлов;\n" +
                $"• старые фото комнат без ссылок — {report.PhotoFiles} файлов;\n" +
                $"• старые картинки жетонов без ссылок — {report.TokenFiles} файлов;\n" +
                $"• всего: {report.Count} файлов, примерно {BytesText(report.Bytes)}.\n\n" +
                "Карты из сцен, текущие аватары, картинки жетонов на картах и в библиотеке, " +
                "Monsters, Audio и база не затрагиваются.";
            if (!HMWT_MUI.Windows.MessageDialog.Confirm(this, text, "Очистка кэша",
                    "Очистить", "Отмена", false))
                return;

            var result = CacheCleanupService.Clean();
            string done = result.Errors.Count == 0
                ? $"Удалено файлов: {result.Deleted}. Освобождено: {BytesText(result.Freed)}."
                : $"Удалено файлов: {result.Deleted}. Освобождено: {BytesText(result.Freed)}.\n" +
                  $"Не удалось удалить: {result.Errors.Count}. Например: {result.Errors[0]}";
            HMWT_MUI.Windows.MessageDialog.Info(this, done, "Очистка кэша");
        }

        private static string BytesText(long bytes)
        {
            if (bytes >= 1024L * 1024 * 1024) return (bytes / 1024.0 / 1024 / 1024).ToString("0.0") + " ГБ";
            if (bytes >= 1024L * 1024) return (bytes / 1024.0 / 1024).ToString("0.0") + " МБ";
            if (bytes >= 1024) return (bytes / 1024.0).ToString("0") + " КБ";
            return bytes + " Б";
        }

        #endregion
    }
}
