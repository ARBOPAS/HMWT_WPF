using HMWT_MUI.Services;
using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;

namespace HMWT_MUI.Windows
{
    /// <summary>
    /// Окно обновления: показывает новую версию, заметки релиза и качает
    /// установщик с GitHub, проверяя SHA-256.
    /// </summary>
    public partial class UpdateWindow : Window
    {
        private readonly UpdateInfo _info;
        private CancellationTokenSource _cts;

        public UpdateWindow(UpdateInfo info)
        {
            InitializeComponent();
            _info = info;

            if (info != null) Fill(info);
        }

        private void Fill(UpdateInfo info)
        {
            txtVersion.Text = $"Сейчас: {info.CurrentVersion}   →   Новая: {info.Version}";
            txtNotes.Text = string.IsNullOrWhiteSpace(info.Notes)
                ? "Описание изменений не указано."
                : info.Notes;

            txtStatus.Text = info.Size > 0
                ? $"Установщик: {info.InstallerName} · {info.Size / 1024.0 / 1024:0.0} МБ"
                : $"Установщик: {info.InstallerName}";

            btnInstall.IsEnabled = !string.IsNullOrWhiteSpace(info.InstallerUrl);
        }

        private async void Install_Click(object sender, RoutedEventArgs e)
        {
            if (_info == null || string.IsNullOrWhiteSpace(_info.InstallerUrl)) return;

            btnInstall.IsEnabled = false;
            btnLater.IsEnabled = false;
            barProgress.Visibility = Visibility.Visible;
            txtStatus.Text = "Скачиваем установщик…";

            _cts = new CancellationTokenSource();
            var progress = new Progress<double>(value =>
            {
                int percent = (int)Math.Round(value * 100);
                barProgress.Value = percent;
                txtProgress.Text = percent >= 100 ? "Проверяем файл…" : $"Скачано {percent}%";
            });

            try
            {
                string path = await UpdateService.DownloadAsync(_info, progress, _cts.Token);

                txtStatus.Text = "Установщик готов. Запускаем установку…";
                txtProgress.Text = "";

                UpdateService.Install(path);
                Application.Current.Shutdown();
            }
            catch (Exception ex)
            {
                txtStatus.Text = "Не удалось обновиться: " + ex.Message;
                txtProgress.Text = "";
                btnInstall.IsEnabled = true;
                btnLater.IsEnabled = true;
                barProgress.Visibility = Visibility.Collapsed;
            }
        }

        private void Header_MouseDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ChangedButton == MouseButton.Left) DragMove();
        }

        private void Close_Click(object sender, RoutedEventArgs e)
        {
            try { _cts?.Cancel(); } catch { }
            Close();
        }
    }
}
