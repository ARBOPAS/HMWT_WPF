using HMWT_MUI.Services;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace HMWT_MUI.Controls
{
    /// <summary>
    /// Панель стикеров: пак (группа) сверху, сетка картинок снизу.
    /// Клик по стикеру отправляет его в чат, правый клик — удалить.
    /// Пак можно создать, удалить и наполнить своими файлами.
    /// </summary>
    public partial class StickerPanel : UserControl
    {
        /// <summary>Выбран стикер: путь к файлу.</summary>
        public event Action<string> StickerClicked;

        private bool _ready;

        public StickerPanel()
        {
            InitializeComponent();
            Loaded += (_, __) => Reload();
        }

        /// <summary>Перечитывает паки и стикеры (после открытия окна/добавления).</summary>
        public void Reload()
        {
            try
            {
                _ready = false;

                var packs = StickerService.GetPacks();
                string selected = cbPack.SelectedItem as string;

                cbPack.Items.Clear();
                foreach (string pack in packs) cbPack.Items.Add(pack);

                _ready = true;

                if (!string.IsNullOrEmpty(selected) && cbPack.Items.Contains(selected))
                    cbPack.SelectedItem = selected;
                else if (cbPack.Items.Count > 0)
                    cbPack.SelectedIndex = 0;

                RenderStickers();
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[Stickers] панель: {ex.Message}");
            }
        }

        private string CurrentPack => cbPack.SelectedItem as string;

        private void CbPack_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!_ready) return;
            RenderStickers();
        }

        private void RenderStickers()
        {
            spStickers.Children.Clear();

            var files = StickerService.GetStickers(CurrentPack);
            txtEmpty.Visibility = files.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

            foreach (string file in files)
                spStickers.Children.Add(BuildTile(file));
        }

        private Border BuildTile(string path)
        {
            var image = new Image
            {
                Stretch = Stretch.Uniform,
                Width = 64,
                Height = 64
            };

            try
            {
                var bitmap = new BitmapImage();
                bitmap.BeginInit();
                bitmap.CacheOption = BitmapCacheOption.OnLoad;
                bitmap.DecodePixelWidth = 128;
                bitmap.UriSource = new Uri(path);
                bitmap.EndInit();
                bitmap.Freeze();
                image.Source = bitmap;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[Stickers] превью: {ex.Message}");
            }

            var tile = new Border
            {
                Width = 74,
                Height = 74,
                Margin = new Thickness(3),
                CornerRadius = new CornerRadius(8),
                Background = BrushRes("B.PanelHi", Color.FromRgb(0x28, 0x23, 0x34)),
                BorderBrush = BrushRes("B.Line", Color.FromRgb(0x3E, 0x35, 0x48)),
                BorderThickness = new Thickness(1),
                Cursor = Cursors.Hand,
                ToolTip = Path.GetFileName(path),
                Child = image
            };

            tile.MouseLeftButtonUp += (s, e) =>
            {
                e.Handled = true;
                StickerClicked?.Invoke(path);
            };

            tile.ContextMenu = new ContextMenu();
            var delete = new MenuItem { Header = "Удалить стикер" };
            delete.Click += (s, e) =>
            {
                StickerService.DeleteSticker(path);
                RenderStickers();
            };
            tile.ContextMenu.Items.Add(delete);

            return tile;
        }

        private void BtnNewPack_Click(object sender, RoutedEventArgs e)
        {
            string name = AskName("Новый пак стикеров", "Название пака:", "");
            if (string.IsNullOrWhiteSpace(name)) return;

            string created = StickerService.CreatePack(name);
            if (created == null)
            {
                MessageBox.Show(Window.GetWindow(this),
                    "Пак с таким названием уже есть или имя пустое.",
                    "Стикеры", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            Reload();
            cbPack.SelectedItem = created;
        }

        private void BtnDeletePack_Click(object sender, RoutedEventArgs e)
        {
            string pack = CurrentPack;
            if (string.IsNullOrWhiteSpace(pack)) return;

            if (MessageBox.Show(Window.GetWindow(this),
                    $"Удалить пак «{pack}» вместе со стикерами?",
                    "Стикеры", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
                return;

            StickerService.DeletePack(pack);
            Reload();
        }

        private void BtnAddSticker_Click(object sender, RoutedEventArgs e)
        {
            string pack = CurrentPack;
            if (string.IsNullOrWhiteSpace(pack)) return;

            var dialog = new Microsoft.Win32.OpenFileDialog
            {
                Title = "Добавить стикеры в пак",
                Multiselect = true,
                Filter = "Картинки (*.png;*.jpg;*.jpeg;*.gif;*.webp)|*.png;*.jpg;*.jpeg;*.gif;*.webp|Все файлы (*.*)|*.*"
            };

            if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;

            int added = 0;
            foreach (string file in dialog.FileNames)
                if (StickerService.AddSticker(pack, file) != null) added++;

            if (added > 0) RenderStickers();
        }

        /// <summary>Простое окно ввода имени пака.</summary>
        private static string AskName(string title, string label, string initial)
        {
            var window = new Window
            {
                Title = title,
                Width = 380,
                Height = 170,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                ResizeMode = ResizeMode.NoResize,
                WindowStyle = WindowStyle.ToolWindow
            };

            var root = new Grid { Margin = new Thickness(16) };
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            var caption = new TextBlock { Text = label, Margin = new Thickness(0, 0, 0, 6) };
            Grid.SetRow(caption, 0);
            root.Children.Add(caption);

            var box = new TextBox { Text = initial ?? "", Style = (Style)Application.Current.FindResource("TextField") };
            Grid.SetRow(box, 1);
            root.Children.Add(box);

            var buttons = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 14, 0, 0)
            };
            var ok = new Button { Content = "Создать", MinWidth = 100, Height = 30 };
            ok.SetResourceReference(StyleProperty, "ActionBtn");
            ok.Click += (s, e) => { window.DialogResult = true; window.Close(); };
            var cancel = new Button { Content = "Отмена", MinWidth = 90, Height = 30, Margin = new Thickness(8, 0, 0, 0) };
            cancel.SetResourceReference(StyleProperty, "GhostBtn");
            cancel.Click += (s, e) => { window.DialogResult = false; window.Close(); };
            buttons.Children.Add(ok);
            buttons.Children.Add(cancel);
            Grid.SetRow(buttons, 2);
            root.Children.Add(buttons);

            window.Content = root;
            window.Loaded += (_, __) => { box.Focus(); box.SelectAll(); };

            return window.ShowDialog() == true ? box.Text.Trim() : "";
        }

        private static Brush BrushRes(string key, Color fallback)
        {
            try { return (Brush)Application.Current.FindResource(key); }
            catch { return new SolidColorBrush(fallback); }
        }
    }
}
