using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using HMWT_MUI.Helpers;
using HMWT_MUI.Net;
using Microsoft.Web.WebView2.Core;

namespace HMWT_MUI.Controls
{
    /// <summary>
    /// Лента чата на WebView2. WPF рисует только контейнер: сообщения,
    /// картинки и гифки живут в браузерном движке, поэтому GIF не грузит
    /// поток интерфейса и не тормозит карту с листом.
    ///
    /// Если WebView2 не поднялся, панель остаётся скрытой, а RoomView
    /// продолжает показывать старую нативную ленту — ничего не теряется.
    /// </summary>
    public partial class ChatWebView : UserControl
    {
        public event Action Ready;

        /// <summary>Нажали «Сохранить…» на карточке файла: (id, имя, размер).</summary>
        public event Action<string, string, long> FileSaveRequested;

        /// <summary>Долистали до верха — просим более старые записи.</summary>
        public event Action OlderRequested;

        /// <summary>
        /// «Открыть»/«Показать в папке» на карточке: (id, имя, размер, показать).
        /// Файл скачивается во временную папку и открывается системным приложением.
        /// </summary>
        public event Action<string, string, long, bool> FileOpenRequested;

        public bool IsReady { get; private set; }

        private static readonly List<WeakReference> _live = new List<WeakReference>();
        private static int _dialogDepth;
        private bool _ownerOccluded;

        /// <summary>Спрятать все ленты, пока поверх окна открыт модальный диалог.</summary>
        public static void DialogOpened()
        {
            _dialogDepth++;
            foreach (var view in Alive()) view.UpdateVisibility();
        }

        public static void DialogClosed()
        {
            if (_dialogDepth > 0) _dialogDepth--;
            foreach (var view in Alive()) view.UpdateVisibility();
        }

        private static IEnumerable<ChatWebView> Alive()
        {
            foreach (var weak in _live.ToList())
            {
                ChatWebView view;
                try { view = weak.Target as ChatWebView; } catch { view = null; }
                if (view == null) _live.Remove(weak);
                else yield return view;
            }
        }

        /// <summary>Оверлей самого листа (КД, хиты и т.п.) — тоже прячем.</summary>
        public void SetOwnerOccluded(bool hidden)
        {
            _ownerOccluded = hidden;
            UpdateVisibility();
        }

        private void UpdateVisibility()
        {
            Visibility = (_dialogDepth > 0 || _ownerOccluded) ? Visibility.Collapsed : Visibility.Visible;
            ApplyWebVisibility();
        }

        /// <summary>
        /// Прячет только внутренний WebView2. Вкладку могли не выгружать, а просто
        /// скрыть: HWND WebView2 — отдельное окно и без этого остаётся поверх
        /// соседней вкладки. Проверяем IsVisible, а не только флаги диалогов.
        /// </summary>
        private void ApplyWebVisibility()
        {
            if (Web == null) return;

            bool show = IsVisible && _dialogDepth == 0 && !_ownerOccluded;
            Web.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        }

        private CoreWebView2 _core;
        private bool _initStarted;
        private readonly List<string> _pendingMessages = new List<string>();
        private readonly JsonSerializerOptions _json = new JsonSerializerOptions
        {
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        };

        public ChatWebView()
        {
            InitializeComponent();
            Loaded += OnLoaded;
            Loaded += (s, e) => { if (!_live.Any(w => ReferenceEquals(w.Target, this))) _live.Add(new WeakReference(this)); };
            IsVisibleChanged += (s, e) => ApplyWebVisibility();
            Unloaded += (s, e) =>
            {
                _live.RemoveAll(w => ReferenceEquals(w.Target, this));
                // Вкладку убрали из дерева: HWND не должен пережить её.
                if (Web != null) Web.Visibility = Visibility.Collapsed;
            };
        }

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            if (_core != null || _initStarted) return;
            _initStarted = true;
            StartAsync();
        }

        private async void StartAsync()
        {
            try
            {
                // Окно движка должно существовать до EnsureCoreWebView2Async:
                // у скрытого контрола нет HWND, и инициализация зависает.
                Web.Visibility = Visibility.Visible;
                Fallback.Visibility = Visibility.Collapsed;

                var environment = await WebView2Host.GetEnvironmentAsync();
                await Web.EnsureCoreWebView2Async(environment);
                if (Web.CoreWebView2 == null) throw new InvalidOperationException("WebView2 не создан");

                _core = Web.CoreWebView2;
                _core.Settings.AreDefaultContextMenusEnabled = false;
                _core.Settings.IsStatusBarEnabled = false;
                _core.Settings.AreDevToolsEnabled = false;
                _core.Settings.IsZoomControlEnabled = false;
                _core.Settings.IsSwipeNavigationEnabled = false;

                Web.DefaultBackgroundColor = System.Drawing.Color.FromArgb(0x14, 0x12, 0x1A);
                _core.WebMessageReceived += OnWebMessage;
                _core.NavigationCompleted += (s, ev) =>
                {
                    if (_core != null) TrySendPending();
                };

                ApplyWebVisibility();
                Fallback.Visibility = Visibility.Collapsed;
                _core.NavigateToString(PageHtml());
            }
            catch (Exception ex)
            {
                Debug.WriteLine("[ChatWeb] WebView2 не поднялся: " + ex.Message);
                IsReady = false;
                Web.Visibility = Visibility.Collapsed;
                Fallback.Visibility = Visibility.Visible;
            }
        }

        /// <summary>Передаёт всю ленту в страницу (первый показ/сброс истории).</summary>
        public void SetFeed(IList<FeedEntry> entries)
        {
            if (entries == null) entries = new List<FeedEntry>();
            Send("feed", entries);
        }

        /// <summary>Дописывает только новые записи: не гоняем старые картинки заново.</summary>
        public void AppendFeed(IList<FeedEntry> entries)
        {
            if (entries == null || entries.Count == 0) return;
            Send("append", entries);
        }

        /// <summary>Вставляет старые записи над лентой (постраничная подгрузка).</summary>
        public void PrependFeed(IList<FeedEntry> entries)
        {
            if (entries == null || entries.Count == 0) return;
            Send("prepend", entries);
        }

        private void Send(string type, IList<FeedEntry> entries)
        {
            var payload = new
            {
                type,
                entries = entries.Select(e => new
                {
                    kind = (int)e.Kind,
                    time = e.At.ToString("HH:mm"),
                    author = e.AuthorName ?? "",
                    text = e.Text ?? "",
                    formula = e.Formula ?? "",
                    rollType = e.RollType ?? "",
                    total = e.Total,
                    rolls = e.IndividualRolls ?? new List<int>(),
                    image = e.ImageBase64 ?? "",
                    ext = e.ImageExtension ?? "",
                    name = e.ImageName ?? "",
                    id = e.ImageId ?? "",
                    fileId = e.FileId ?? "",
                    fileName = e.FileName ?? "",
                    fileSize = e.FileSize,
                    sticker = e.Sticker
                }).ToList()
            };

            string json = JsonSerializer.Serialize(payload, _json);

            // Полная лента заменяет всё, что ещё не успело уйти. Дописывание и
            // подгрузка старых записей, наоборот, копятся в очереди: раньше
            // единственная строка ожидания перезаписывалась следующим
            // пакетом, и часть пачек «prepend»/«append» терялась.
            if (type == "feed")
            {
                _pendingMessages.Clear();
            }
            else if (_pendingMessages.Count > 0)
            {
                ChatLog($"queue {type} behind {_pendingMessages.Count} unsent");
            }

            _pendingMessages.Add(json);
            if (_pendingMessages.Count > 40)
            {
                // Страховка от бесконечного роста, если страница так и не поднялась.
                _pendingMessages.RemoveAt(0);
            }

            if (type == "prepend")
            {
                ChatLog($"send prepend n={entries.Count} ready={IsReady} core={_core != null} " +
                        $"queued={_pendingMessages.Count}");
            }

            TrySendPending();
        }

        /// <summary>Картинка догрузилась с хоста — подменяем её в уже нарисованной ленте.</summary>
        /// <summary>
        /// Обновляет прогресс скачивания файла на его карточке в ленте.
        /// percent = 0 — спрятать полосу, 100 — «скачано».
        /// </summary>
        public void UpdateFileProgress(string fileId, int percent)
        {
            if (string.IsNullOrWhiteSpace(fileId)) return;

            try
            {
                if (!IsReady || _core == null) return;

                string payload = JsonSerializer.Serialize(new
                {
                    type = "fileProgress",
                    id = fileId,
                    percent = Math.Max(0, Math.Min(100, percent))
                }, _json);
                _core.PostWebMessageAsJson(payload);
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[ChatWeb] прогресс файла: {ex.Message}");
            }
        }

        /// <summary>Картинки нет на хосте (старая история) — снимаем «загружается».</summary>
        public void MarkImageUnavailable(string imageId)
        {
            if (!IsReady || _core == null || string.IsNullOrWhiteSpace(imageId)) return;
            try
            {
                string payload = JsonSerializer.Serialize(new { type = "imageMissing", id = imageId }, _json);
                _core.PostWebMessageAsJson(payload);
            }
            catch { }
        }

        public void UpdateImage(string imageId, string base64, string extension)
        {
            if (!IsReady || _core == null || string.IsNullOrWhiteSpace(imageId)) return;
            try
            {
                string payload = JsonSerializer.Serialize(new
                {
                    type = "image",
                    id = imageId,
                    image = base64 ?? "",
                    ext = extension ?? ""
                }, _json);
                _core.PostWebMessageAsJson(payload);
            }
            catch (Exception ex)
            {
                Debug.WriteLine("[ChatWeb] догрузка картинки: " + ex.Message);
            }
        }

        private void TrySendPending()
        {
            if (!IsReady || _core == null || _pendingMessages.Count == 0) return;

            try
            {
                while (_pendingMessages.Count > 0)
                {
                    _core.PostWebMessageAsJson(_pendingMessages[0]);
                    _pendingMessages.RemoveAt(0);
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine("[ChatWeb] отправка ленты: " + ex.Message);
                ChatLog($"send error: {ex.Message}; left={_pendingMessages.Count}");
            }
        }

        private void OnWebMessage(object sender, CoreWebView2WebMessageReceivedEventArgs e)
        {
            try
            {
                using var doc = JsonDocument.Parse(e.WebMessageAsJson);
                string type = doc.RootElement.TryGetProperty("type", out var t) ? t.GetString() : "";

                if (type == "jsLog")
                {
                    string text = doc.RootElement.TryGetProperty("text", out var logText)
                        ? logText.GetString() : "";
                    ChatLog("js " + (text ?? ""));
                    return;
                }

                // «Сохранить…» на карточке файла: байты запрашиваются только
                // после подтверждения размера, в самой ленте их нет
                if (type == "older")
                {
                    ChatLog("older from page");
                    OlderRequested?.Invoke();
                    return;
                }

                if (type == "chatFile" || type == "chatFileOpen" || type == "chatFileShow")
                {
                    string id = doc.RootElement.TryGetProperty("id", out var fid) ? fid.GetString() : "";
                    string name = doc.RootElement.TryGetProperty("name", out var fname) ? fname.GetString() : "";
                    long size = doc.RootElement.TryGetProperty("size", out var fsize) && fsize.TryGetInt64(out long parsed)
                        ? parsed : 0;

                    if (!string.IsNullOrEmpty(id))
                    {
                        if (type == "chatFile") FileSaveRequested?.Invoke(id, name ?? "", size);
                        else FileOpenRequested?.Invoke(id, name ?? "", size, type == "chatFileShow");
                    }
                    return;
                }

                if (type != "ready") return;

                IsReady = true;
                ChatLog("ready from page");
                UpdateVisibility();
                TrySendPending();
                Ready?.Invoke();
            }
            catch (Exception ex)
            {
                Debug.WriteLine("[ChatWeb] сообщение из страницы: " + ex.Message);
            }
        }

        /// <summary>
        /// Журнал подгрузки ленты и моста WebView. Пишется только на редких
        /// событиях (older/prepend/ready), чтобы не раздувать файл.
        /// </summary>
        internal static void ChatLog(string text)
        {
            try
            {
                string dir = HMWT_MUI.AppPaths.Root;
                Directory.CreateDirectory(dir);
                string path = Path.Combine(dir, "chat-feed.log");
                var info = new FileInfo(path);
                if (info.Exists && info.Length > 200 * 1024)
                    File.WriteAllText(path, "");
                File.AppendAllText(path, $"{DateTime.Now:HH:mm:ss.fff} {text}\r\n");
            }
            catch { }
        }

        private static string PageHtml()
        {
            return @"<!doctype html>
<html><head><meta charset=""utf-8"">
<style>
  :root { color-scheme: dark; }
  * { box-sizing: border-box; }
  html, body { margin: 0; padding: 0; height: 100%; background: #14121A; }
  body { font-family: 'Segoe UI', sans-serif; color: #EDE6D6; font-size: 13px; }
  #feed { padding: 6px 8px 22px 8px; display: flex; flex-direction: column; gap: 7px; }
  #bottom { height: 2px; }
  .row { border: 1px solid #3E3548; background: #1C1924; border-radius: 8px; padding: 8px 10px; }
  .row.me { border-color: #D9A94E; }
  .head { display: flex; justify-content: space-between; gap: 8px; font-size: 11px; color: #9C94A8; margin-bottom: 3px; }
  .author { color: #D9A94E; font-weight: 600; }
  .text { white-space: pre-wrap; word-break: break-word; line-height: 1.35; }
  .roll { border-color: #7C5B24; }
  .roll .total { color: #D9A94E; font-weight: 700; font-size: 16px; }
  .roll .meta { color: #C9A06E; font-size: 11px; margin-top: 2px; }
  .system { border-style: dashed; color: #9C94A8; text-align: center; padding: 6px 10px; }
  .image { display: block; margin-top: 7px; max-width: 100%; max-height: 360px; border-radius: 6px; }
.image.sticker { max-width: 250px; max-height: 250px; margin-top: 6px; }
video.image { display: block; margin-top: 7px; max-width: 360px; max-height: 360px; border-radius: 6px; }
video.image.sticker { max-width: 250px; max-height: 250px; margin-top: 6px; }
  .missing { color: #D06A5E; font-size: 11px; margin-top: 6px; }
  .file-card { margin-top: 7px; border: 1px solid #3E3548; border-radius: 8px; padding: 8px 10px; background: #221E2C; }
  .file-name { color: #EDE6D6; font-weight: 600; word-break: break-all; }
  .file-meta { color: #9C94A8; font-size: 11px; margin-top: 3px; }
  .file-progress { margin-top: 7px; height: 4px; border-radius: 2px; background: #3E3548; overflow: hidden; display: none; }
.file-progress-fill { height: 100%; width: 0; background: #D9A94E; transition: width 0.2s ease; }
.file-progress-label { margin-top: 3px; color: #9C94A8; font-size: 10.5px; display: none; }
.file-save { margin-top: 7px; cursor: pointer; border: 1px solid #7C5B24; background: #282334;
               color: #D9A94E; border-radius: 6px; padding: 4px 10px; font-size: 12px; }
  .file-save:hover { background: #2E2838; }
  .file-actions { margin-top: 6px; display: flex; gap: 12px; }
  .file-link { cursor: pointer; border: none; background: transparent; color: #9C94A8;
               padding: 0; font-size: 11.5px; text-decoration: underline; }
  .file-link:hover { color: #D9A94E; }
  .empty { color: #9C94A8; text-align: center; padding: 14px 8px; }
  #toBottom { position: fixed; right: 18px; bottom: 14px; width: 34px; height: 34px;
              border-radius: 17px; border: 1px solid #D9A94E; background: #1C1924;
              color: #D9A94E; font-size: 17px; cursor: pointer; display: none;
              align-items: center; justify-content: center; z-index: 20;
              box-shadow: 0 4px 14px rgba(0,0,0,.5); }
  #toBottom:hover { background: #282334; }
  #toBottom .badge { position: absolute; top: -4px; right: -4px; min-width: 16px; height: 16px;
                     padding: 0 4px; border-radius: 8px; background: #D06A5E; color: #fff;
                     font-size: 10px; line-height: 16px; text-align: center; display: none; }
</style></head>
<body><div id=""feed""></div><div id=""bottom""></div>
<button id=""toBottom"" title=""Прокрутить вниз"">↓<span class=""badge""></span></button>
<script>
const feed = document.getElementById('feed');
const bottom = document.getElementById('bottom');
const toBottom = document.getElementById('toBottom');
const badge = toBottom.querySelector('.badge');
let autoScroll = true;
let unread = 0;

function atBottom() {
  const el = document.scrollingElement || document.documentElement;
  return (el.scrollTop + window.innerHeight) >= (el.scrollHeight - 40);
}

function refreshToBottom() {
  const el = document.scrollingElement || document.documentElement;
  const far = (el.scrollHeight - el.scrollTop - window.innerHeight) > 220;
  toBottom.style.display = far ? 'flex' : 'none';

  if (unread > 0) {
    badge.style.display = 'block';
    badge.textContent = unread > 99 ? '99+' : String(unread);
  } else {
    badge.style.display = 'none';
  }
}

document.addEventListener('scroll', () => {
  autoScroll = atBottom();
  if (autoScroll) unread = 0;
  refreshToBottom();
}, { passive: true });

toBottom.addEventListener('click', () => {
  autoScroll = true;
  unread = 0;
  refreshToBottom();
  try { bottom.scrollIntoView({ block: 'end', behavior: 'smooth' }); }
  catch (_) { window.scrollTo(0, document.body.scrollHeight); }
});

// Прокрутка вниз после добавления записи. requestAnimationFrame нужен,
// чтобы браузер успел пересчитать высоту: иначе последний бросок
// оказывался под нижним краем окна.
function scrollToBottom() {
  if (!autoScroll) return;
  requestAnimationFrame(() => {
    if (!autoScroll) return;
    try { bottom.scrollIntoView({ block: 'end' }); }
    catch (_) { window.scrollTo(0, document.body.scrollHeight); }
  });
}

// Лента изменила высоту (пришла картинка, показалась инициатива, окно
// поменяло размер) — держим низ в поле зрения.
if (window.ResizeObserver) {
  new ResizeObserver(() => scrollToBottom()).observe(document.body);
}
window.addEventListener('resize', () => scrollToBottom());

window.chrome.webview.addEventListener('message', (e) => {
  const m = e.data;
  if (!m) return;
  if (m.type === 'feed') render(m.entries || []);
  else if (m.type === 'append') append(m.entries || []);
  else if (m.type === 'prepend') prepend(m.entries || []);
  else if (m.type === 'image') updateImage(m);
  else if (m.type === 'fileProgress') setFileProgress(m.id, m.percent);
  else if (m.type === 'imageMissing') markImageMissing(m.id);
});
window.chrome.webview.postMessage({ type: 'ready' });

function el(tag, cls, text) {
  const n = document.createElement(tag);
  if (cls) n.className = cls;
  if (text !== undefined && text !== null) n.textContent = String(text);
  return n;
}
function rowFor(e) {
  if (e.kind === 2) return el('div', 'row system', e.text || '');

  const row = el('div', 'row' + (e.kind === 1 ? ' roll' : ''));
  if (e.kind === 3 && e.id) row.dataset.imageId = e.id;
  const head = el('div', 'head');
  head.appendChild(el('span', 'author', e.author || 'Игрок'));
  head.appendChild(el('span', '', e.time || ''));
  row.appendChild(head);

  if (e.kind === 1) {
    row.appendChild(el('div', 'text', e.rollType || e.text || 'Бросок'));
    row.appendChild(el('div', 'total', 'Итог: ' + (e.total ?? 0)));
    const details = [];
    if (e.formula) details.push(e.formula);
    if (e.rolls && e.rolls.length) details.push('кубы: ' + e.rolls.join(', '));
    if (details.length) row.appendChild(el('div', 'meta', details.join(' · ')));
  } else {
    if (e.text) row.appendChild(el('div', 'text', e.text));
    if (e.kind === 3 && e.image) {
      row.appendChild(makeImage(e.image, e.ext, e.name, e.sticker));
    } else if (e.kind === 3) {
      row.appendChild(el('div', 'missing', 'Картинка загружается…'));
    } else if (e.kind === 4 && e.fileId) {
      row.appendChild(makeFileCard(e));
    }
  }
  return row;
}

// Карточка файла: в ленте только имя и размер. Байты не скачиваются, пока
// получатель не нажал «Сохранить…» — размер показывается заранее.
function makeFileCard(e) {
  const card = el('div', 'file-card');
  card.dataset.fileId = e.fileId || '';
  card.appendChild(el('div', 'file-name', e.fileName || 'файл'));
  card.appendChild(el('div', 'file-meta', humanSize(e.fileSize || 0) + ' · нажмите «Сохранить…», чтобы скачать'));

  // Полоса прогресса: появляется, когда файл реально качается
  const progress = el('div', 'file-progress');
  const progressBar = el('div', 'file-progress-fill');
  progress.appendChild(progressBar);
  progress.style.display = 'none';
  card.appendChild(progress);

  const progressLabel = el('div', 'file-progress-label', '');
  progressLabel.style.display = 'none';
  card.appendChild(progressLabel);

  const button = el('button', 'file-save', 'Сохранить…');
  button.addEventListener('click', () => {
    window.chrome.webview.postMessage({
      type: 'chatFile', id: e.fileId, name: e.fileName || '', size: e.fileSize || 0
    });
  });
  card.appendChild(button);

  // Открыть и показать в папке — сразу на карточке: не нужно сначала
  // сохранять файл через диалог, чтобы потом его найти
  const actions = el('div', 'file-actions');
  const open = el('button', 'file-link', 'Открыть');
  open.addEventListener('click', () => {
    window.chrome.webview.postMessage({
      type: 'chatFileOpen', id: e.fileId, name: e.fileName || '', size: e.fileSize || 0
    });
  });
  const show = el('button', 'file-link', 'Показать в папке');
  show.addEventListener('click', () => {
    window.chrome.webview.postMessage({
      type: 'chatFileShow', id: e.fileId, name: e.fileName || '', size: e.fileSize || 0
    });
  });
  actions.appendChild(open);
  actions.appendChild(show);
  card.appendChild(actions);
  return card;
}

// Прогресс скачивания файла: 0 — спрятать, 100 — «скачано».
function setFileProgress(id, percent) {
  const p = Math.max(0, Math.min(100, parseInt(percent, 10) || 0));
  const cards = document.querySelectorAll('.file-card');
  for (const card of cards) {
    if (card.dataset.fileId !== (id || '')) continue;

    const bar = card.querySelector('.file-progress');
    const fill = card.querySelector('.file-progress-fill');
    const label = card.querySelector('.file-progress-label');

    if (p <= 0) {
      if (bar) bar.style.display = 'none';
      if (label) label.style.display = 'none';
      return;
    }

    if (bar) bar.style.display = 'block';
    if (fill) fill.style.width = p + '%';
    if (label) {
      label.style.display = 'block';
      label.textContent = p >= 100 ? 'скачано' : 'загрузка ' + p + '%';
    }
    return;
  }
}

function humanSize(bytes) {
  if (!bytes) return '0 Б';
  if (bytes >= 1024 * 1024 * 1024) return (bytes / 1024 / 1024 / 1024).toFixed(1) + ' ГБ';
  if (bytes >= 1024 * 1024) return (bytes / 1024 / 1024).toFixed(1) + ' МБ';
  if (bytes >= 1024) return Math.round(bytes / 1024) + ' КБ';
  return bytes + ' Б';
}
function makeImage(base64, ext, name, sticker) {
  const e2 = (ext || '.png').replace('.', '').toLowerCase();

  // Видео-стикеры (Telegram экспортирует webm): рисует WebView, не C#
  if (e2 === 'webm' || e2 === 'mp4') {
    const video = document.createElement('video');
    video.className = sticker ? 'image sticker' : 'image';
    video.src = 'data:video/' + e2 + ';base64,' + base64;
    video.autoplay = true;
    video.loop = true;
    video.muted = true;
    video.playsInline = true;
    video.setAttribute('playsinline', '');
    video.title = name || 'видео-стикер';
    video.addEventListener('loadeddata', () => scrollToBottom());
    return video;
  }

  const img = document.createElement('img');
  img.className = sticker ? 'image sticker' : 'image';
  img.src = 'data:image/' + (e2 === 'jpg' ? 'jpeg' : e2) + ';base64,' + base64;
  img.alt = name || 'картинка';
  img.addEventListener('load', () => scrollToBottom());
  return img;
}
function markImageMissing(id) {
  const row = feed.querySelector('[data-image-id=""' + id + '""]');
  if (!row) return;
  row.innerHTML = '';
  row.appendChild(el('div', 'missing', 'Картинка недоступна (нет в истории)'));
}

function updateImage(m) {
  if (!m || !m.id) return;
  const row = feed.querySelector('[data-image-id=""' + m.id + '""]');
  if (!row) return;

  const ext = (m.ext || '.png').replace('.', '').toLowerCase();
  const isVideo = ext === 'webm' || ext === 'mp4';
  const missing = row.querySelector('.missing');
  if (missing) missing.remove();

  if (isVideo) {
    let video = row.querySelector('video.image');
    if (!video) {
      video = document.createElement('video');
      video.className = 'image';
      video.autoplay = true;
      video.loop = true;
      video.muted = true;
      video.setAttribute('playsinline', '');
      row.appendChild(video);
    }
    video.src = 'data:video/' + ext + ';base64,' + m.image;
    return;
  }

  let img = row.querySelector('img.image');
  if (!img) {
    img = document.createElement('img');
    img.className = 'image';
    row.appendChild(img);
  }
  img.src = 'data:image/' + (ext === 'jpg' ? 'jpeg' : ext) + ';base64,' + m.image;
  img.addEventListener('load', () => scrollToBottom());
}
function prepend(entries) {
  if (!entries || !entries.length) return;

  const empty = feed.querySelector('.empty');
  if (empty) empty.remove();

  const before = document.body.scrollHeight;
  const frag = document.createDocumentFragment();
  for (const e of entries) frag.appendChild(rowFor(e));
  feed.insertBefore(frag, feed.firstChild);

  const after = document.body.scrollHeight;
  const el = document.scrollingElement || document.documentElement;
  el.scrollTop += (after - before);
  window.chrome.webview.postMessage({
    type: 'jsLog', text: 'prepend ' + entries.length + ' scroll ' + before + '->' + after
  });
}

let olderAsked = false;

document.addEventListener('scroll', () => {
  const el = document.scrollingElement || document.documentElement;
  if (el.scrollTop < 80 && !olderAsked) {
    olderAsked = true;
    window.chrome.webview.postMessage({ type: 'older' });
    setTimeout(() => { olderAsked = false; }, 800);
  }
}, { passive: true });

function append(entries) {
  const empty = feed.querySelector('.empty');
  if (empty) empty.remove();

  for (const e of entries) feed.appendChild(rowFor(e));

  if (autoScroll) scrollToBottom();
  else { unread += entries.length; refreshToBottom(); }
}
function render(entries) {
  feed.innerHTML = '';
  autoScroll = true;
  unread = 0;
  refreshToBottom();
  if (!entries.length) {
    feed.appendChild(el('div', 'empty', 'Лента пуста. Броски и сообщения появятся здесь.'));
    return;
  }
  for (const e of entries) feed.appendChild(rowFor(e));
  scrollToBottom();
}</script></body></html>";
        }
    }
}
