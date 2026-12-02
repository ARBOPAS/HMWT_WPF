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

        private void Close_Click(object sender, RoutedEventArgs e) => Close();
    }
}
