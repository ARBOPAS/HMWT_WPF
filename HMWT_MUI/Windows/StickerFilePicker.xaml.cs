using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace HMWT_MUI.Windows
{
    /// <summary>
    /// Тёмный выбор файлов для стикеров: папки слева, картинки справа.
    /// Системный проводник здесь не открываем — он светлый и выбивается
    /// из оформления. Режимы: выбрать файлы или выбрать папку для импорта.
    /// </summary>
    public partial class StickerFilePicker : Window
    {
        private static readonly string[] Allowed =
            { ".png", ".jpg", ".jpeg", ".gif", ".webp", ".bmp" };

        private readonly bool _folderMode;
        private string _currentDir;

        /// <summary>Выбранные файлы (в режиме файлов).</summary>
        public List<string> SelectedFiles { get; } = new List<string>();

        /// <summary>Выбранная папка (в режиме папки).</summary>
        public string SelectedFolder { get; private set; }

        private StickerFilePicker(bool folderMode)
        {
            InitializeComponent();
            _folderMode = folderMode;

            Title = folderMode ? "Импорт пака стикеров" : "Добавить стикеры";
            HeaderText.Text = folderMode ? "ИМПОРТ ПАКА" : "ДОБАВИТЬ СТИКЕРЫ";
            HintText.Text = folderMode
                ? "Откройте папку, в которой лежат стикеры, и нажмите «Выбрать папку»"
                : "Выберите картинки — PNG, JPG, GIF или WebP. Можно несколько сразу";
            btnOk.Content = folderMode ? "Выбрать папку" : "Добавить";

            Loaded += (_, __) =>
            {
                FillDrives();
                string start = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
                if (!Directory.Exists(start)) start = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                Navigate(start);
            };
        }

        /// <summary>Выбор картинок для пака. null — отмена.</summary>
        public static StickerFilePicker PickFiles(Window owner)
        {
            var window = new StickerFilePicker(false)
            {
                Owner = owner ?? Application.Current?.MainWindow
            };
            return window.ShowDialog() == true ? window : null;
        }

        /// <summary>Выбор папки для импорта. null — отмена.</summary>
        public static StickerFilePicker PickFolder(Window owner)
        {
            var window = new StickerFilePicker(true)
            {
                Owner = owner ?? Application.Current?.MainWindow
            };
            return window.ShowDialog() == true ? window : null;
        }

        private void FillDrives()
        {
            cbDrives.Items.Clear();
            foreach (string drive in Environment.GetLogicalDrives())
                cbDrives.Items.Add(drive.TrimEnd('\\'));
        }

        private void Navigate(string dir)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir)) return;

                _currentDir = dir;
                txtPath.Text = dir;

                lbFolders.Items.Clear();
                foreach (string sub in Directory.GetDirectories(dir)
                             .OrderBy(d => Path.GetFileName(d), StringComparer.CurrentCultureIgnoreCase))
                {
                    lbFolders.Items.Add(new ListBoxItem
                    {
                        Content = "📁  " + Path.GetFileName(sub),
                        Tag = sub,
                        Foreground = (Brush)FindResource("B.Ink"),
                        Padding = new Thickness(6, 4, 6, 4)
                    });
                }

                lbFiles.Items.Clear();
                int images = 0;

                foreach (string file in Directory.GetFiles(dir)
                             .Where(f => Allowed.Contains(Path.GetExtension(f).ToLowerInvariant()))
                             .OrderBy(f => Path.GetFileName(f), StringComparer.CurrentCultureIgnoreCase))
                {
                    lbFiles.Items.Add(BuildTile(file));
                    images++;
                }

                txtEmpty.Visibility = images == 0 ? Visibility.Visible : Visibility.Collapsed;
                txtCount.Text = _folderMode ? "" : images + " картинок";
                txtStatus.Text = _folderMode ? "Текущая папка: " + Path.GetFileName(dir) : "";

                if (cbDrives.SelectedItem == null ||
                    !dir.StartsWith(cbDrives.SelectedItem + "\\", StringComparison.OrdinalIgnoreCase))
                {
                    string root = Path.GetPathRoot(dir)?.TrimEnd('\\');
                    if (!string.IsNullOrEmpty(root) && cbDrives.Items.Contains(root))
                        cbDrives.SelectedItem = root;
                }
            }
            catch (Exception ex)
            {
                txtStatus.Text = "Не удалось открыть папку: " + ex.Message;
            }
        }

        /// <summary>Плитка картинки с превью; тег — полный путь.</summary>
        private ListBoxItem BuildTile(string path)
        {
            var image = new Image { Width = 96, Height = 96, Stretch = Stretch.Uniform };

            try
            {
                var bitmap = new BitmapImage();
                bitmap.BeginInit();
                bitmap.CacheOption = BitmapCacheOption.OnLoad;
                bitmap.DecodePixelWidth = 192;
                bitmap.UriSource = new Uri(path);
                bitmap.EndInit();
                bitmap.Freeze();
                image.Source = bitmap;
            }
            catch { }

            var stack = new StackPanel { Width = 110 };
            stack.Children.Add(image);
            stack.Children.Add(new TextBlock
            {
                Text = Path.GetFileName(path),
                FontSize = 10,
                Foreground = (Brush)FindResource("B.Mute"),
                TextTrimming = TextTrimming.CharacterEllipsis,
                Margin = new Thickness(0, 4, 0, 0),
                HorizontalAlignment = HorizontalAlignment.Center
            });

            return new ListBoxItem
            {
                Content = stack,
                Tag = path,
                Margin = new Thickness(4),
                Padding = new Thickness(4),
                ToolTip = path
            };
        }

        private void Folders_DoubleClick(object sender, MouseButtonEventArgs e)
        {
            if (lbFolders.SelectedItem is ListBoxItem item && item.Tag is string dir)
                Navigate(dir);
        }

        private void Up_Click(object sender, RoutedEventArgs e)
        {
            var parent = Directory.GetParent(_currentDir ?? "");
            if (parent != null) Navigate(parent.FullName);
        }

        private void Drives_Changed(object sender, SelectionChangedEventArgs e)
        {
            if (cbDrives.SelectedItem is string drive)
                Navigate(drive + "\\");
        }

        private void Ok_Click(object sender, RoutedEventArgs e)
        {
            if (_folderMode)
            {
                if (string.IsNullOrWhiteSpace(_currentDir)) return;
                SelectedFolder = _currentDir;
                DialogResult = true;
                return;
            }

            foreach (var item in lbFiles.SelectedItems.OfType<ListBoxItem>())
                if (item.Tag is string file) SelectedFiles.Add(file);

            if (SelectedFiles.Count == 0)
            {
                txtStatus.Text = "Выберите хотя бы одну картинку.";
                return;
            }

            DialogResult = true;
        }

        private void Close_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
            Close();
        }

        private void Header_MouseDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ChangedButton == MouseButton.Left) DragMove();
        }
    }
}
