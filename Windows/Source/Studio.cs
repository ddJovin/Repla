using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Media;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

namespace Repla
{
    internal sealed class Studio : View
    {
        private readonly SettingsStore store;
        private readonly OfflineEngine engine;
        private readonly TextBox source, output, context;
        private readonly ComboBox sourceLanguage, targetLanguage;
        private readonly DispatcherTimer typing = new DispatcherTimer();
        private readonly Stopwatch clock = Stopwatch.StartNew();
        private readonly WordPicker words;
        private readonly RecentTranslations recent = new RecentTranslations();
        private bool liveQueued, pasting;
        private bool settingOutput, manual;
        private CancellationTokenSource copyEdit;
        private long firstEdit, latestEdit, liveDue;
        private string liveSource, shownFor;
        private Settings options;
        private TranslationResult last;
        private ExternalSelection origin;
        private CancellationTokenSource active;
        private GlobalKeys keys;
        private Forms.NotifyIcon tray;
        private Icon trayIcon;
        private IntPtr handle;
        private bool updating, prefsOpen, quitting, trayHintShown, closed;
        private int inputOperations;

        public Studio(SettingsStore store, OfflineEngine engine) : base("Main.xaml")
        {
            this.store = store;
            this.engine = engine;
            options = store.Load();
            Palette.Apply(options.DarkTheme, options.Modern);
            FitToScreen(Window);
            using (var stream = Resource("Repla.ico")) Window.Icon = BitmapFrame.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            source = C<TextBox>("SourceText");
            output = C<TextBox>("ResultText");
            context = C<TextBox>("Conversation");
            sourceLanguage = C<ComboBox>("SourceChoice");
            targetLanguage = C<ComboBox>("TargetChoice");
            sourceLanguage.ItemsSource = new[] { Language.Detect }.Concat(OfflineEngine.Languages());
            targetLanguage.ItemsSource = new[] { Language.Pair }.Concat(OfflineEngine.Languages());
            sourceLanguage.SelectedItem = Language.Get(options.SourceId);
            targetLanguage.SelectedItem = Language.Get(options.TargetId);
            if (sourceLanguage.SelectedIndex < 0) sourceLanguage.SelectedIndex = 0;
            if (targetLanguage.SelectedIndex < 0) targetLanguage.SelectedIndex = 0;
            words = new WordPicker(output, () => !closed && !prefsOpen && last != null && active == null,
                LoadWordChoices, ApplyWord);
            typing.Tick += async delegate
            {
                typing.Stop();
                if (liveQueued && (active == null || liveSource != null) && !prefsOpen && !closed)
                    await Translate(false, IntPtr.Zero, null, true);
            };

            output.TextChanged += delegate { if (!settingOutput) OutputEdited(); };
            source.TextChanged += delegate
            {
                if (!updating) { origin = null; Changed(true, pasting); }
                pasting = false;
            };
            context.TextChanged += delegate { if (!updating) Changed(false); };
            DataObject.AddPastingHandler(source, delegate(object sender, DataObjectPastingEventArgs e)
            {
                string pasted = e.DataObject.GetData(DataFormats.UnicodeText) as string;
                if (pasted != null && source.Text.Length - source.SelectionLength + pasted.Length > ExternalSelection.Limit)
                {
                    e.CancelCommand();
                    Status("До 24 000 символов за раз. Разделите текст на части.", true);
                }
                else
                {
                    pasting = true;
                    Window.Dispatcher.BeginInvoke(new Action(delegate { pasting = false; }));
                }
            });
            sourceLanguage.SelectionChanged += ChoiceChanged;
            targetLanguage.SelectionChanged += ChoiceChanged;
            C<Button>("CopyButton").Click += async delegate { await Copy(); };
            C<Button>("ApplyButton").Click += async delegate { await PasteBack(); };
            C<Button>("PasteButton").Click += delegate { PasteSource(); };
            C<Button>("ClearButton").Click += delegate {
                if (source.Text.Length == 0) Changed(true);
                else source.Clear();
                source.Focus();
            };
            C<Button>("ClearContext").Click += delegate { context.Clear(); context.Focus(); };
            C<Button>("ContextButton").Click += delegate { ToggleContext(); };
            C<Button>("SwapButton").Click += delegate { Swap(); };
            C<Button>("UpdateButton").Click += CheckUpdates;
            C<Button>("SettingsButton").Click += delegate { ShowPreferences(false); };
            Window.PreviewKeyDown += LocalKey;
            Window.SourceInitialized += StartDesktop;
            Window.Closing += Closing;
            Window.Closed += delegate
            {
                closed = true; StopCopyEdit(); StopQueued(); Cancel(); words.Reset(); recent.Clear();
                if (keys != null) keys.Dispose();
                if (tray != null) { tray.Visible = false; tray.Dispose(); }
                if (trayIcon != null) trayIcon.Dispose();
            };
            Window.ContentRendered += delegate { source.Focus(); };
            Refresh();
            Idle();
            if (!String.IsNullOrEmpty(store.Notice)) Status(store.Notice, true);
        }

        private void StartDesktop(object sender, EventArgs e)
        {
            handle = new WindowInteropHelper(Window).Handle;
            keys = new GlobalKeys(HwndSource.FromHwnd(handle));
            keys.Invoked += Shortcut;
            string issue = keys.Apply(options, false);
            if (issue != "") Status(issue, true);
            using (var stream = Resource("Repla.ico"))
            using (var original = new Icon(stream, new System.Drawing.Size(32, 32))) trayIcon = (Icon)original.Clone();
            var menu = new Forms.ContextMenuStrip();
            menu.Items.Add("Открыть Repla", null, delegate { Raise(); });
            menu.Items.Add("Настройки", null, delegate { Raise(); ShowPreferences(false); });
            menu.Items.Add(new Forms.ToolStripSeparator());
            menu.Items.Add("Выйти", null, delegate { Exit(); });
            tray = new Forms.NotifyIcon { Icon = trayIcon, Text = "Repla · Переводчик", ContextMenuStrip = menu, Visible = true };
            tray.DoubleClick += delegate { Raise(); };
        }

        private async void Shortcut(bool replace, uint? previousClipboard)
        {
            if (prefsOpen || closed || inputOperations > 0) return;
            IntPtr other = DesktopInput.Foreground();
            if (other == IntPtr.Zero) { Raise(); Status("Выделите текст в исходном окне и повторите сочетание.", true); return; }
            if (other == handle || DesktopInput.ProcessOf(other) == (uint)Process.GetCurrentProcess().Id)
            {
                if (previousClipboard.HasValue) return;
                Raise();
                await Translate(false, IntPtr.Zero);
                return;
            }
            await Translate(replace, other, previousClipboard);
        }

        private int raiseNumber;
        public void Raise()
        {
            if (closed) return;
            if (prefsOpen)
            {
                foreach (Window child in Window.OwnedWindows) if (child.IsVisible) child.Activate();
                return;
            }
            if (!Window.IsVisible) Window.Show();
            if (Window.WindowState == WindowState.Minimized) Window.WindowState = WindowState.Normal;
            // Windows can deny focus to a background process. Bring the window
            // above ordinary windows regardless, then restore its usual Z-order.
            int ticket = ++raiseNumber;
            Window.Topmost = true;
            if (handle != IntPtr.Zero) DesktopInput.SetForegroundWindow(handle);
            Window.Activate();
            var release = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(280) };
            release.Tick += delegate {
                release.Stop();
                if (ticket == raiseNumber && !closed) Window.Topmost = false;
            };
            release.Start();
            Window.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(delegate {
                if (ticket != raiseNumber || closed) return;
                if (Window.IsVisible && !Window.IsActive) Window.Activate();
                if (Window.IsActive) source.Focus();
            }));
        }

        private async void CheckUpdates(object sender, RoutedEventArgs args)
        {
            var button = C<Button>("UpdateButton");
            button.IsEnabled = false;
            button.Content = "Проверяю…";
            try {
                string dir = AppDomain.CurrentDomain.BaseDirectory;
                var info = new ProcessStartInfo(System.IO.Path.Combine(dir,"runtime","python.exe"),
                    "-I -u Source\\update.py " + Process.GetCurrentProcess().Id) {
                    WorkingDirectory=dir, UseShellExecute=false, CreateNoWindow=true,
                    RedirectStandardInput=true, RedirectStandardOutput=true
                };
                using (var proc = Process.Start(info)) {
                    string state = await proc.StandardOutput.ReadLineAsync();
                    if (state=="CURRENT") {
                        MessageBox.Show(Window,"Установлена последняя версия 2.3.1.","Repla");
                    } else if (state!=null && state.StartsWith("READY ")) {
                        bool ok = MessageBox.Show(Window,"Установить Repla " + state.Substring(6) +
                            " и перезапустить приложение? Текст в окне не сохранится.","Обновление Repla",
                            MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No)==MessageBoxResult.Yes;
                        proc.StandardInput.WriteLine(ok?"YES":"NO");
                        proc.StandardInput.Close();
                        if(ok) Exit();
                    } else Status("Не удалось проверить обновления.",true);
                }
            } catch (Exception) { Status("Ошибка запуска обновления. Проверьте установку Repla.",true); }
            finally { button.Content="Проверить обновления"; button.IsEnabled=true; }
        }

        internal void Exit() { quitting = true; Window.Close(); }

        private void Closing(object sender, CancelEventArgs e)
        {
            words.Reset();
            if (quitting || !options.CloseToTray || tray == null) return;
            e.Cancel = true;
            Window.Hide();
            if (!trayHintShown)
            {
                trayHintShown = true;
                tray.ShowBalloonTip(2200, "Repla в трее", "Горячие клавиши работают. Дважды нажмите значок, чтобы открыть окно.", Forms.ToolTipIcon.Info);
            }
        }

        private void PauseInput(int change)
        {
            inputOperations += change;
            if (keys != null) keys.Paused = prefsOpen || inputOperations > 0;
        }

        private async void LocalKey(object sender, KeyEventArgs e)
        {
            if (prefsOpen || e.IsRepeat || e.Handled) return;
            if (e.Key == Key.Escape && (active != null || liveQueued))
            {
                e.Handled = true; StopQueued(); Cancel(); if (last == null) ClearResult();
                Status("Перевод остановлен."); Refresh(); return;
            }
            var chord = Hotkey.From(e);
            if (chord == null) return;
            if (chord.ToString() == options.TranslateShortcut)
            {
                e.Handled = true;
                if (active == null) await Translate(false, IntPtr.Zero);
            }
            else if (chord.ToString() == options.CopyShortcut) { e.Handled = true; await Copy(); }
        }

        private void ChoiceChanged(object sender, SelectionChangedEventArgs e)
        {
            if (updating || sourceLanguage.SelectedItem == null || targetLanguage.SelectedItem == null) return;
            options.SourceId = ((Language)sourceLanguage.SelectedItem).Id;
            options.TargetId = ((Language)targetLanguage.SelectedItem).Id;

            Changed(false);
            Persist();
        }

        private void Persist()
        {
            try { store.Save(options); }
            catch (Exception) { Status("Настройки применены только на этот запуск. Windows не разрешила сохранить их.", true); }
        }

        private void Swap()
        {
            var from = sourceLanguage.SelectedItem as Language;
            var to = targetLanguage.SelectedItem as Language;
            if (from == Language.Detect)
                from = last == null ? null : Language.Get(last.Source);
            if (from == null)
                from = source.Text.Any(ch => ch >= '\u0400' && ch <= '\u052F') ? Language.Get("ru")
                    : (source.Text.Length == 0 && to == Language.Pair ? Language.Get("ru") : Language.Get("en-US"));
            if (to == Language.Pair)
                to = last == null ? null : Language.Get(last.Target);
            if (to == null) to = from.Id.StartsWith("en") ? Language.Get("ru") : Language.Get("en-US");
            updating = true;
            try
            {
                sourceLanguage.SelectedItem = to;
                targetLanguage.SelectedItem = from;
                if (last != null) source.Text = last.Text;
                origin = null;
            }
            finally { updating = false; }
            ChoiceChanged(this, null);
            source.Focus();
        }

        private void ToggleContext()
        {
            var panel = C<FrameworkElement>("ContextBox");
            bool opening = panel.Visibility != Visibility.Visible;
            Window.MinHeight = Math.Min(opening ? 605 : 495, Math.Max(310, SystemParameters.WorkArea.Height - 12));
            if (opening && Window.WindowState == WindowState.Normal && Window.ActualHeight < Window.MinHeight)
                Window.Height = Window.MinHeight;
            panel.Visibility = Visible(opening);
            C<TextBlock>("ContextArrow").Text = opening ? "\uE70D" : "\uE76C";
            if (opening) context.Focus();
        }

        private void PasteSource()
        {
            string value = ClipboardBackup.TryRead();
            if (String.IsNullOrWhiteSpace(value)) { Status("В буфере обмена нет доступного текста.", true); return; }
            if (value.Length > ExternalSelection.Limit) { Status("До 24 000 символов за раз. Разделите текст на части.", true); return; }
            pasting = true;
            try { source.Text = value; }
            finally { pasting = false; }
            source.CaretIndex = source.Text.Length;
            source.Focus();
        }

        private TranslationInput CurrentInput(string previous = null)
        {
            return new TranslationInput { Source = (Language)sourceLanguage.SelectedItem, Target = (Language)targetLanguage.SelectedItem,
                Message = source.Text, Context = context.Text, Options = options.Copy(), Previous = previous };
        }

        private void SetOutput(string value)
        {
            StopCopyEdit();
            manual = false;
            if (value == output.Text) return;
            settingOutput = true;
            try {
                output.IsUndoEnabled = false;
                output.Text = value;
            }
            finally { output.IsUndoEnabled = true; settingOutput = false; }
        }

        private void StopCopyEdit()
        {
            if (copyEdit != null) { copyEdit.Cancel(); copyEdit = null; }
        }

        private async void OutputEdited()
        {
            if (closed) return;
            string value = output.Text;
            var prior = last;
            last = null; // Cancel must not restore the previous translation over the typed edit.
            StopCopyEdit(); StopQueued(); Cancel(); words.Reset();
            manual = true;
            shownFor = source.Text;
            if (!String.IsNullOrWhiteSpace(value)) {
                if (prior == null) {
                    var from = (Language)sourceLanguage.SelectedItem;
                    var to = (Language)targetLanguage.SelectedItem;
                    if (from == Language.Detect) {
                        int ru = source.Text.Count(ch => ch >= 'А' && ch <= 'я' || ch == 'ё' || ch == 'Ё');
                        int en = source.Text.Count(ch => ch >= 'a' && ch <= 'z' || ch >= 'A' && ch <= 'Z');
                        from = Language.Get(ru >= en ? "ru" : "en");
                    }
                    if (to == Language.Pair) to = Language.Get(from.Id.StartsWith("en") ? "ru" : "en");
                    prior = new TranslationResult { Source = from.Id, Target = to.Id };
                }
                last = new TranslationResult { Source = prior.Source, Target = prior.Target, Text = value };
            }
            Refresh();
            Status(last == null ? "Перевод очищен" : "Перевод изменён");
            if (last == null || !options.AutoCopy) return;
            uint sequence = DesktopInput.GetClipboardSequenceNumber();
            var job = new CancellationTokenSource();
            copyEdit = job;
            try {
                await Task.Delay(450, job.Token);
                if (job != copyEdit || closed || !options.AutoCopy || !Window.IsActive ||
                    sequence != DesktopInput.GetClipboardSequenceNumber() || output.Text != value) return;
                await ClipboardBackup.Write(value, job.Token);
                if (job == copyEdit) Status("Изменённый перевод скопирован.", false, true);
            }
            catch (Exception e) { if (!job.IsCancellationRequested) Status(OfflineEngine.Explain(e), true); }
            finally { if (copyEdit == job) copyEdit = null; job.Dispose(); }
        }

        private void Changed(bool sourceEdit, bool paste = false)
        {
            StopCopyEdit(); manual = false;
            words.Reset();
            string value = source.Text;
            bool empty = String.IsNullOrWhiteSpace(value);
            bool hasPrefix = sourceEdit && !empty && liveSource != null && value.StartsWith(liveSource, StringComparison.Ordinal);
            if (!hasPrefix) Cancel();
            if (!sourceEdit || empty || shownFor == null || !value.StartsWith(shownFor, StringComparison.Ordinal)) ClearResult();
            else last = null;
            if (empty) { StopQueued(); Idle(); }
            else
            {
                // Show a known translation immediately. Still wait for the user to pause
                // before enabling copy, to avoid copying a prefix while they type.
                var hit = recent.Get(CurrentInput());
                if (hit != null)
                {
                    Cancel();
                    shownFor = value;
                    SetOutput(hit.Text);
                }
                Status("Обновляю перевод…");
                QueueLive(paste && options.FastTranslation, sourceEdit);
            }
            Refresh();
        }

        private void StopQueued() { typing.Stop(); liveQueued = false; }

        private void QueueLive(bool immediately, bool sourceEdit = true)
        {
            if (closed || prefsOpen || String.IsNullOrWhiteSpace(source.Text)) return;
            latestEdit = clock.ElapsedMilliseconds;
            if (!liveQueued) firstEdit = latestEdit;
            bool fast = options.FastTranslation && sourceEdit;
            int pause = fast ? 150 : 300;
            // Avoid cancel/restart loops when a person types more slowly than the debounce.
            if (fast && (active != null || source.Text.Length < 3)) pause = 260;
            if (fast && "?!…。\n".IndexOf(source.Text[source.Text.Length - 1]) >= 0) pause = 45;
            liveDue = immediately ? latestEdit : latestEdit + pause;
            if (active == null) liveDue = Math.Min(liveDue, firstEdit + (fast ? 650 : 900));
            liveQueued = true;
            ArmLive();
        }

        private void ArmLive()
        {
            typing.Stop();
            if (!liveQueued || (active != null && liveSource == null) || closed || prefsOpen) return;
            // Debounce bursts, but begin translating a snapshot during continuous typing as well.
            typing.Interval = TimeSpan.FromMilliseconds(Math.Max(1, liveDue - clock.ElapsedMilliseconds));
            typing.Start();
        }

        private void ClearResult()
        {
            last = null; shownFor = null; SetOutput("");
            Label("SourceCaption", "ОРИГИНАЛ");
            Label("TargetCaption", "ПЕРЕВОД");
        }

        private void Label(string name, string text) { C<TextBlock>(name).Text = text; }

        private void Refresh()
        {
            bool busy = active != null;
            C<TextBlock>("SourceHint").Visibility = Visible(source.Text.Length == 0);
            C<TextBlock>("ResultHint").Visibility = Visible(output.Text.Length == 0);
            Label("ResultHint", busy || liveQueued ? "Перевожу…" : "Здесь появится перевод");
            Label("CharCount", source.Text.Length.ToString("#,0", CultureInfo.GetCultureInfo("ru-RU")) + " / 24 000");
            Label("ContextLabel", String.IsNullOrWhiteSpace(context.Text) ? "Контекст переписки" : "Контекст добавлен");
            C<Button>("ClearButton").Visibility = Visible(source.Text.Length > 0 || output.Text.Length > 0);
            C<Button>("ClearContext").Visibility = Visible(context.Text.Length > 0);
            C<TextBlock>("WordHint").Visibility = Visible(last != null && !busy);
            C<Button>("CopyButton").IsEnabled = last != null && !busy;
            C<Button>("CopyButton").ToolTip = options.CopyShortcut == "" ? "Копировать перевод" : options.CopyShortcut;
            C<Button>("ApplyButton").Visibility = Visible(origin != null && last != null);
            C<Button>("ApplyButton").IsEnabled = !busy;
            Label("ModelStatus", last == null ? "Локально   |   Argos" : last.Source.ToUpperInvariant() + " → " + last.Target.ToUpperInvariant() + "   |   Локально");
        }

        private void Status(string text, bool error = false, bool success = false)
        {
            Label("Status", text);
            C<TextBlock>("Status").ToolTip = null;
            C<TextBlock>("Status").SetResourceReference(TextBlock.ForegroundProperty, error ? "Fault" : "Muted");
        }

        private void Idle()
        {
            string key = options.DoubleCopy ? "Ctrl+C+C" : options.OpenShortcut;
            Status(key == "" ? "Готов к переводу" : "Перевод выделения   " + key);
        }

        private void Cancel()
        {
            var old = active; active = null; liveSource = null;
            if (old != null)
            {
                old.Cancel();
                if (last != null && output.Text != last.Text) SetOutput(last.Text);
            }
        }

        private CancellationTokenSource Start()
        {
            StopCopyEdit(); StopQueued(); Cancel(); words.Reset();
            active = new CancellationTokenSource(); Refresh();
            return active;
        }

        private void End(CancellationTokenSource work)
        {
            if (active == work) { active = null; liveSource = null; if (!closed) { Refresh(); ArmLive(); } }
            work.Dispose();
        }

        private static string TimeLabel(long ms)
        {
            if (ms < 100) return ms.ToString(CultureInfo.InvariantCulture) + " мс";
            return (ms / 1000.0).ToString("0.00", CultureInfo.GetCultureInfo("ru-RU")) + " с";
        }

        private void Completed(bool copied, bool cached, long started, long sent, long first, long finished)
        {
            if (cached) { Status(copied ? "Из памяти  ·  Скопировано" : "Готово  ·  Из памяти", false, true); return; }
            string timing = "Первые слова за " + TimeLabel(first - started) + "  ·  Готово за " + TimeLabel(finished - started);
            if (copied) timing += "  ·  Скопировано";
            Status(timing, false, true);
            C<TextBlock>("Status").ToolTip = "Пауза ввода " + TimeLabel(sent - started) +
                "\nОбработка до первых слов " + TimeLabel(first - sent) +
                "\nПолная обработка " + TimeLabel(finished - sent);
        }

        internal async Task Translate(bool inline, IntPtr captureWindow, uint? previousClipboard = null, bool live = false)
        {
            if (closed || prefsOpen) return;
            if (captureWindow == IntPtr.Zero && String.IsNullOrWhiteSpace(source.Text)) { source.Focus(); return; }
            long started = live ? latestEdit : clock.ElapsedMilliseconds;
            var work = Start();
            bool streamFinished = false;
            try
            {
                if (captureWindow != IntPtr.Zero)
                {
                    PauseInput(1);
                    ExternalSelection captured;
                    try { captured = await DesktopInput.Capture(captureWindow, work.Token, previousClipboard); }
                    finally { PauseInput(-1); }
                    work.Token.ThrowIfCancellationRequested();
                    if (!inline) Raise();
                    updating = true;
                    try { source.Text = captured.Text; origin = captured; ClearResult(); }
                    finally { updating = false; }
                    Refresh();
                }
                var input = CurrentInput();
                if (live) liveSource = input.Message;
                uint clipboardAtStart = DesktopInput.GetClipboardSequenceNumber();
                // Ctrl+Enter always requests a fresh answer.
                var answer = (live || captureWindow != IntPtr.Zero) ? recent.Get(input) : null;
                bool cached = answer != null;
                if (!cached) Status("Перевожу локально…");
                long first = -1;
                Action<string> preview = null;
                if (!inline) preview = delegate(string fragment)
                {
                    if (Window.Dispatcher.HasShutdownStarted) return;
                    Window.Dispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(delegate
                    {
                        if (streamFinished || closed || active != work || work.IsCancellationRequested) return;
                        if (!source.Text.StartsWith(input.Message, StringComparison.Ordinal)) return;
                        if (first < 0 && !String.IsNullOrWhiteSpace(fragment))
                        {
                            first = clock.ElapsedMilliseconds;
                            Status("Перевожу…");
                        }
                        shownFor = input.Message;
                        SetOutput(fragment);
                        C<TextBlock>("ResultHint").Visibility = Visible(fragment.Length == 0);
                    }));
                };
                long sent = clock.ElapsedMilliseconds;
                if (!cached) answer = await engine.Translate(input, work.Token, preview);
                streamFinished = true;
                work.Token.ThrowIfCancellationRequested();
                long finished = clock.ElapsedMilliseconds;
                if (first < 0) first = finished;
                shownFor = input.Message;
                SetOutput(answer.Text);
                if (live && source.Text != input.Message)
                {
                    Status("Обновляю перевод…");
                    return;
                }
                // Edits during copying must also cancel this completed snapshot.
                liveSource = null;
                last = answer;
                if (!cached) recent.Remember(input, answer);
                Label("SourceCaption", "ОРИГИНАЛ · " + Language.Display(answer.Source).ToUpperInvariant());
                Label("TargetCaption", "ПЕРЕВОД · " + Language.Display(answer.Target).ToUpperInvariant());
                bool mayCopy = options.AutoCopy && DesktopInput.GetClipboardSequenceNumber() == clipboardAtStart;
                if (inline && origin != null)
                {
                    PauseInput(1);
                    try { await DesktopInput.Replace(origin, answer.Text, false, mayCopy, work.Token); }
                    finally { PauseInput(-1); }
                    work.Token.ThrowIfCancellationRequested();
                    origin = null;
                    Status("Перевод передан в исходное поле.", false, true);
                }
                else if (mayCopy)
                {
                    await ClipboardBackup.Write(answer.Text, work.Token);
                    if (!work.IsCancellationRequested) Completed(true, cached, started, sent, first, finished);
                }
                else if (options.AutoCopy) Status("Перевод готов. Вы уже скопировали другой текст.", false, true);
                else Completed(false, cached, started, sent, first, finished);
            }
            catch (Exception e)
            {
                if (!work.IsCancellationRequested && !closed)
                {
                    streamFinished = true;
                    if (last == null) ClearResult();
                    else if (output.Text != last.Text) SetOutput(last.Text);
                    if (captureWindow != IntPtr.Zero || inline) Raise();
                    Status(OfflineEngine.Explain(e), true);
                }
            }
            finally { End(work); }
        }

        private Task<OfflineEngine.Suggestion[]> LoadWordChoices(WordSpan span, CancellationToken token)
        {
            var input = new TranslationInput { Message = source.Text, Context = context.Text, Options = options.Copy() };
            return engine.Alternatives(input, last, span, token);
        }

        private void ApplyWord(WordSpan span, string replacement)
        {
            if (last == null || active != null || output.Text != span.Text) return;
            output.Focus();
            output.Select(span.Start, span.Length);
            output.SelectedText = replacement;
            output.CaretIndex = span.Start + replacement.Length;
        }

        private async Task PasteBack()
        {
            if (last == null || origin == null || active != null) return;
            var work = Start(); PauseInput(1);
            try
            {
                await DesktopInput.Replace(origin, last.Text, true, options.AutoCopy, work.Token);
                work.Token.ThrowIfCancellationRequested();
                origin = null;
                Status("Перевод передан в исходное поле.", false, true);
            }
            catch (Exception e) { if (!work.IsCancellationRequested) { Raise(); Status(OfflineEngine.Explain(e), true); } }
            finally { PauseInput(-1); End(work); }
        }

        private async Task Copy()
        {
            if (last == null || active != null) return;
            try { await ClipboardBackup.Write(last.Text, CancellationToken.None); Status("Перевод скопирован.", false, true); }
            catch (Exception e) { Status(OfflineEngine.Explain(e), true); }
        }

        private void ShowPreferences(bool focusKey)
        {
            if (prefsOpen || closed) return;
            StopCopyEdit(); StopQueued(); Cancel(); words.Reset(); Refresh();
            if (last == null && !manual) ClearResult();
            prefsOpen = true;
            if (keys != null) keys.SuspendBindings();
            PauseInput(0);
            try { new Preferences(Window, options, CommitPreferences).Show(); }
            finally
            {
                prefsOpen = false;
                string issue = keys == null ? "" : keys.Apply(options, false);
                PauseInput(0);
                if (issue != "") Status(issue, true);
                if (last == null && !manual) QueueLive(true);
                Refresh();
            }
        }

        private string CommitPreferences(Settings candidate)
        {
            bool newChords = candidate.OpenShortcut != options.OpenShortcut || candidate.ReplaceShortcut != options.ReplaceShortcut;
            string issue = keys == null ? "" : keys.Apply(candidate, newChords);
            if (issue != "" && newChords) return issue;
            try
            {
                store.Save(candidate);
            }
            catch (Exception)
            {
                if (keys != null) keys.SuspendBindings();
                return "Windows не смогла сохранить настройки. Проверьте доступ к локальному профилю.";
            }
            bool newTranslation = options.NoDashes != candidate.NoDashes || options.Model != candidate.Model ||
                options.CustomRules != candidate.CustomRules || options.FastTranslation != candidate.FastTranslation;
            options = candidate;
            Palette.Apply(options.DarkTheme, options.Modern);
            if (newTranslation) { recent.Clear(); if (!manual) ClearResult(); }
            Refresh(); Status("Настройки сохранены.", false, true);
            return "";
        }
    }
}
