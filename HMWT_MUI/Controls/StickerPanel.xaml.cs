using HMWT_MUI.Helpers;
using HMWT_MUI.Services;
using Microsoft.Web.WebView2.Core;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;

namespace HMWT_MUI.Controls
{
    /// <summary>
    /// Стикеры: паки-папки, сетку рисует WebView2 — так видны и играются
    /// webp и webm, которые Telegram отдаёт при экспорте. Нативно кадры
    /// не декодируем: это дорого и не умеет webp/webm без кодека.
    /// </summary>
    public partial class StickerPanel : UserControl
    {
        /// <summary>Выбран стикер: путь к файлу.</summary>
        public event Action<string> StickerClicked;

        private bool _webReady;
        private bool _initStarted;
        private bool _ready;

        public StickerPanel()
        {
            InitializeComponent();
            Loaded += async (_, __) =>
            {
                await InitWebAsync();
                Reload();
            };
        }

        /// <summary>Перечитывает паки и стикеры.</summary>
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

                PushPacks();
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[Stickers] панель: {ex.Message}");
            }
        }

        /// <summary>Короткое сообщение под сеткой: что импортировалось/добавилось.</summary>
        private void SetStatus(string text)
        {
            txtStatus.Text = text ?? "";
            txtStatus.Visibility = string.IsNullOrWhiteSpace(text) ? Visibility.Collapsed : Visibility.Visible;
        }

        private string CurrentPack => cbPack.SelectedItem as string;

        private void CbPack_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!_ready) return;
            SelectPack();
        }

        #region === WEBVIEW ===

        private async System.Threading.Tasks.Task InitWebAsync()
        {
            if (_initStarted || _webReady) return;
            _initStarted = true;

            try
            {
                var environment = await WebView2Host.GetEnvironmentAsync();
                await Web.EnsureCoreWebView2Async(environment);

                if (Web.CoreWebView2 == null) throw new InvalidOperationException("WebView2 не создан");

                // Файлы отдаём браузеру напрямую по виртуальному хосту:
                // не читаем каждый стикер в C# и не гоняем base64.
                Web.CoreWebView2.SetVirtualHostNameToFolderMapping(
                    "hmwt.stickers", StickerService.Root,
                    CoreWebView2HostResourceAccessKind.Allow);

                Web.CoreWebView2.WebMessageReceived += OnWebMessage;
                Web.CoreWebView2.NavigateToString(Html());

                Web.Visibility = Visibility.Visible;
                txtFallback.Visibility = Visibility.Collapsed;
                _webReady = true;

                // Панель уже могла выбрать пак до готовности движка
                PushPacks();
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[Stickers] WebView2: {ex}");
                txtFallback.Text = "Стикеры не показать: нужен компонент WebView2";
            }
        }

        private static readonly JsonSerializerOptions JsonOptions = new JsonSerializerOptions
        {
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        };

        /// <summary>
        /// Отправляет в WebView ВСЕ паки сразу. Дальше переключение пака —
        /// только показ уже построенной сетки: без перезагрузки картинок
        /// и без мерцания.
        /// </summary>
        private void PushPacks()
        {
            if (!_webReady || Web.CoreWebView2 == null) return;

            try
            {
                string root = Path.GetFullPath(StickerService.Root)
                    .TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;

                var packs = new List<object>();

                foreach (string pack in StickerService.GetPacks())
                {
                    var items = new List<object>();

                    foreach (string file in StickerService.GetStickers(pack))
                    {
                        try
                        {
                            string ext = Path.GetExtension(file).ToLowerInvariant();
                            string full = Path.GetFullPath(file);
                            if (!full.StartsWith(root, StringComparison.OrdinalIgnoreCase)) continue;

                            string relative = full.Substring(root.Length)
                                .Replace(Path.DirectorySeparatorChar, '/');

                            string url = "https://hmwt.stickers/" + string.Join("/",
                                relative.Split('/').Select(Uri.EscapeDataString));

                            items.Add(new
                            {
                                path = file,
                                name = Path.GetFileName(file),
                                url,
                                video = ext == ".webm"
                            });
                        }
                        catch (Exception ex)
                        {
                            Debug.WriteLine($"[Stickers] путь {file}: {ex.Message}");
                        }
                    }

                    packs.Add(new { name = pack, items });
                }

                string json = JsonSerializer.Serialize(new
                {
                    type = "packs",
                    packs,
                    select = CurrentPack ?? ""
                }, JsonOptions);

                Web.CoreWebView2.PostWebMessageAsJson(json);
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[Stickers] отрисовка: {ex.Message}");
            }
        }

        /// <summary>Показать выбранный пак без пересылки данных.</summary>
        private void SelectPack()
        {
            if (!_webReady || Web.CoreWebView2 == null) return;

            try
            {
                string json = JsonSerializer.Serialize(new { type = "select", name = CurrentPack ?? "" }, JsonOptions);
                Web.CoreWebView2.PostWebMessageAsJson(json);
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[Stickers] выбор пака: {ex.Message}");
            }
        }

        private void OnWebMessage(object sender, CoreWebView2WebMessageReceivedEventArgs e)
        {
            try
            {
                using var doc = JsonDocument.Parse(e.WebMessageAsJson);
                var root = doc.RootElement;

                string type = root.TryGetProperty("type", out var t) ? t.GetString() : "";
                if (string.IsNullOrEmpty(type)) return;

                if (type == "ready")
                {
                    PushPacks();
                    return;
                }

                if (!root.TryGetProperty("path", out var p)) return;
                string path = p.GetString();
                if (string.IsNullOrWhiteSpace(path)) return;

                if (type == "open")
                {
                    StickerClicked?.Invoke(path);
                }
                else if (type == "delete")
                {
                    StickerService.DeleteSticker(path);
                    PushPacks();
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[Stickers] сообщение из WebView: {ex.Message}");
            }
        }

        /// <summary>
        /// HTML сетки. Внутри свои тёмные подсказки и контекстное меню —
        /// системное белое меню здесь не появляется.
        /// </summary>
        private static string Html() => @"<!DOCTYPE html><html><head><meta charset=""utf-8"">
<style>
  html,body { margin:0; padding:0; background:#221E2C; height:100%; font-family:'Segoe UI',sans-serif; }
  #grid { padding:8px; }
  .pack { display:none; flex-wrap:wrap; align-content:flex-start; gap:8px; }
  .pack.active { display:flex; }
  .tile { width:150px; height:150px; background:#1C1924; border:1px solid #3E3548; border-radius:10px;
          display:flex; align-items:center; justify-content:center; overflow:hidden; position:relative; cursor:pointer; }
  .tile:hover { border-color:#D9A94E; }
  .tile img, .tile video { max-width:100%; max-height:100%; object-fit:contain; pointer-events:none; }
  .empty { color:#9C94A8; font-size:13px; font-style:italic; padding:18px; }
  #menu { position:fixed; display:none; background:#1C1924; border:1px solid #D9A94E; border-radius:8px;
          padding:4px; z-index:10; box-shadow:0 8px 22px rgba(0,0,0,.55); }
  #menu div { padding:6px 14px; color:#EDE6D6; font-size:12px; cursor:pointer; border-radius:5px; }
  #menu div:hover { background:#282334; color:#D9A94E; }
</style></head><body>
<div id=""grid""></div>
<div id=""menu""><div id=""del"">Удалить стикер</div></div>
<script>
let current = null;
let selectName = '';
const byName = new Map();
const grid = document.getElementById('grid');
const menu = document.getElementById('menu');

window.chrome.webview.addEventListener('message', (e) => {
  const m = e.data;
  if (!m) return;

  if (m.type === 'packs') {
    build(m.packs || [], m.select || '');
  } else if (m.type === 'select') {
    show(m.name || '');
  } else if (m.type === 'filter') {
    filterTiles(m.text || '');
  }
});

function build(packs, select) {
  grid.innerHTML = '';
  byName.clear();

  for (const p of packs) {
    const box = document.createElement('div');
    box.className = 'pack';
    box.dataset.name = p.name;

    if (!p.items.length) {
      const empty = document.createElement('div');
      empty.className = 'empty';
      empty.textContent = 'В паке пока нет стикеров';
      box.appendChild(empty);
    }

    for (const it of p.items) {
      const tile = document.createElement('div');
      tile.className = 'tile';
      tile.title = it.name || '';
      tile.dataset.path = it.path;
      tile.dataset.name = it.name || '';

      if (it.video) {
        const v = document.createElement('video');
        v.src = it.url; v.autoplay = true; v.loop = true; v.muted = true;
        v.setAttribute('playsinline', '');
        tile.appendChild(v);
      } else {
        const img = document.createElement('img');
        img.src = it.url;
        tile.appendChild(img);
      }

      tile.addEventListener('click', () => {
        hideMenu();
        window.chrome.webview.postMessage({ type: 'open', path: it.path });
      });

      tile.addEventListener('contextmenu', (ev) => {
        ev.preventDefault();
        current = it.path;
        menu.style.display = 'block';
        menu.style.left = Math.min(ev.clientX, window.innerWidth - 170) + 'px';
        menu.style.top = Math.min(ev.clientY, window.innerHeight - 44) + 'px';
      });

      box.appendChild(tile);
    }

    byName.set(p.name, box);
    grid.appendChild(box);
  }

  selectName = select;
  show(select);
}

function show(name) {
  hideMenu();
  selectName = name;

  let shown = false;
  for (const [key, box] of byName) {
    const active = key === name;
    box.classList.toggle('active', active);
    if (active) shown = true;
  }

  if (!shown && byName.size) {
    const first = byName.values().next().value;
    first.classList.add('active');
  }
}

function filterTiles(text) {
  const q = (text || '').toLowerCase().trim();
  document.querySelectorAll('.tile').forEach((tile) => {
    const name = (tile.dataset.name || '').toLowerCase();
    tile.style.display = (!q || name.indexOf(q) >= 0) ? '' : 'none';
  });
}

function hideMenu() { menu.style.display = 'none'; }
document.addEventListener('click', hideMenu);
document.getElementById('del').addEventListener('click', (e) => {
  e.stopPropagation();
  if (!current) return;
  window.chrome.webview.postMessage({ type: 'delete', path: current });
  hideMenu();
});

window.chrome.webview.postMessage({ type: 'ready' });
</script></body></html>";

        #endregion

        #region === КНОПКИ ===

        private void BtnNewPack_Click(object sender, RoutedEventArgs e)
        {
            string name = Windows.NotePromptWindow.AskText(
                Window.GetWindow(this), "Новый пак стикеров", "Название пака:", "", "Создать");
            if (string.IsNullOrWhiteSpace(name)) return;

            string created = StickerService.CreatePack(name);
            if (created == null)
            {
                Windows.MessageDialog.Info(Window.GetWindow(this),
                    "Пак с таким названием уже есть или имя пустое.", "Стикеры");
                return;
            }

            Reload();
            cbPack.SelectedItem = created;
        }

        private void BtnRenamePack_Click(object sender, RoutedEventArgs e)
        {
            string pack = CurrentPack;
            if (string.IsNullOrWhiteSpace(pack)) return;

            string name = Windows.NotePromptWindow.AskText(Window.GetWindow(this),
                "Стикеры", "Новое имя пака", pack);
            if (string.IsNullOrWhiteSpace(name)) return;

            if (!StickerService.RenamePack(pack, name.Trim(), out string error))
            {
                SetStatus("Не удалось переименовать: " + error);
                return;
            }

            Reload();
            SetStatus($"Пак переименован: {name.Trim()}.");
        }

        private void TxtSearch_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (!_webReady || Web.CoreWebView2 == null) return;

            try
            {
                string json = JsonSerializer.Serialize(new { type = "filter", text = txtSearch.Text ?? "" }, JsonOptions);
                Web.CoreWebView2.PostWebMessageAsJson(json);
            }
            catch { }
        }

        /// <summary>Файлы, брошенные в окно стикеров, добавляем в текущий пак.</summary>
        public int AddDroppedFiles(IEnumerable<string> files)
        {
            if (files == null) return 0;

            int added = 0;
            foreach (string file in files)
            {
                try
                {
                    if (Directory.Exists(file))
                    {
                        added += StickerService.ImportFolder(file);
                        continue;
                    }

                    string ext = Path.GetExtension(file).ToLowerInvariant();
                    if (!new[] { ".png", ".jpg", ".jpeg", ".gif", ".webp", ".bmp", ".webm" }.Contains(ext)) continue;
                    if (StickerService.AddSticker(CurrentPack, file) != null) added++;
                }
                catch (Exception ex)
                {
                    Debug.WriteLine($"[Stickers] drop {file}: {ex.Message}");
                }
            }

            if (added > 0)
            {
                Reload();
                SetStatus($"Добавлено стикеров: {added}.");
            }

            return added;
        }

        private void BtnDeletePack_Click(object sender, RoutedEventArgs e)
        {
            string pack = CurrentPack;
            if (string.IsNullOrWhiteSpace(pack)) return;

            if (!Windows.NotePromptWindow.Confirm(Window.GetWindow(this),
                    "Удалить пак?",
                    $"Пак «{pack}» и все его стикеры будут удалены.",
                    "Удалить", true))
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
                Filter = "Стикеры (*.png;*.jpg;*.jpeg;*.gif;*.webp;*.webm)|*.png;*.jpg;*.jpeg;*.gif;*.webp;*.webm|Все файлы (*.*)|*.*"
            };

            if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;

            int added = 0;
            foreach (string file in dialog.FileNames)
                if (StickerService.AddSticker(pack, file) != null) added++;

            if (added > 0)
            {
                PushPacks();
                SetStatus($"Добавлено стикеров: {added}.");
            }
        }

        private async void BtnImport_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new System.Windows.Forms.FolderBrowserDialog
            {
                Description = "Папка со стикерами (внутри могут быть папки-паки)"
            };

            if (dialog.ShowDialog() != System.Windows.Forms.DialogResult.OK) return;

            string folder = dialog.SelectedPath;

            // Копирование сотен файлов — в фоне: иначе окно «зависает»
            SetStatus("Импортируем папку…");
            SetButtonsEnabled(false);

            try
            {
                int packs = await System.Threading.Tasks.Task.Run(() => StickerService.ImportFolder(folder));
                Reload();
                SetStatus(packs > 0
                    ? $"Импортировано паков: {packs}."
                    : "В папке не нашлось картинок (PNG, JPG, GIF, WebP, WebM).");
            }
            catch (Exception ex)
            {
                SetStatus("Импорт не удался: " + ex.Message);
            }
            finally
            {
                SetButtonsEnabled(true);
            }
        }

        private async void BtnImportZip_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new Microsoft.Win32.OpenFileDialog
            {
                Title = "Импорт стикеров из ZIP",
                Filter = "Архив (*.zip)|*.zip|Все файлы (*.*)|*.*"
            };

            if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;

            string zip = dialog.FileName;

            SetStatus("Импортируем архив…");
            SetButtonsEnabled(false);

            try
            {
                int packs = await System.Threading.Tasks.Task.Run(() => StickerService.ImportZip(zip));
                Reload();
                SetStatus(packs > 0
                    ? $"Импортировано паков: {packs}."
                    : "В архиве не нашлось картинок (PNG, JPG, GIF, WebP, WebM).");
            }
            catch (Exception ex)
            {
                SetStatus("Импорт не удался: " + ex.Message);
            }
            finally
            {
                SetButtonsEnabled(true);
            }
        }

        private void SetButtonsEnabled(bool enabled)
        {
            btnAddSticker.IsEnabled = enabled;
            btnImport.IsEnabled = enabled;
            btnImportZip.IsEnabled = enabled;
            btnExport.IsEnabled = enabled;
            btnNewPack.IsEnabled = enabled;
            btnDeletePack.IsEnabled = enabled;
        }

        private void BtnExport_Click(object sender, RoutedEventArgs e)
        {
            string pack = CurrentPack;
            if (string.IsNullOrWhiteSpace(pack))
            {
                Windows.MessageDialog.Info(Window.GetWindow(this), "Сначала выберите пак.", "Стикеры");
                return;
            }

            var dialog = new Microsoft.Win32.SaveFileDialog
            {
                Title = "Экспорт пака стикеров",
                FileName = pack + ".zip",
                Filter = "Архив (*.zip)|*.zip"
            };

            if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;

            bool ok = StickerService.ExportPack(pack, dialog.FileName);
            Windows.MessageDialog.Info(Window.GetWindow(this),
                ok ? "Пак сохранён: " + dialog.FileName : "Не удалось сохранить пак.",
                "Стикеры");
        }

        #endregion
    }
}
