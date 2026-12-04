using System;
using System.Windows;
using System.Windows.Input;

namespace HMWT_MUI.Windows
{
    /// <summary>
    /// Окно стикеров: панель паков в отдельном окне, которое можно растянуть.
    /// Стикер отправляется кликом, окно при этом не закрывается — удобно
    /// отправить несколько подряд.
    /// </summary>
    public partial class StickerWindow : Window
    {
        /// <summary>Выбран стикер (путь к файлу).</summary>
        public event Action<string> StickerClicked;

        public StickerWindow()
        {
            InitializeComponent();
            Panel.StickerClicked += path => StickerClicked?.Invoke(path);
            Loaded += (_, __) => Panel.Reload();
        }

        private void Header_MouseDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ChangedButton == MouseButton.Left) DragMove();
        }

        private void Window_Drop(object sender, DragEventArgs e)
        {
            try
            {
                if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;

                var files = e.Data.GetData(DataFormats.FileDrop) as string[];
                if (files == null || files.Length == 0) return;

                Panel.AddDroppedFiles(files);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[StickerWindow] drop: {ex.Message}");
            }
        }

        private void Close_Click(object sender, RoutedEventArgs e) => Close();
    }
}
