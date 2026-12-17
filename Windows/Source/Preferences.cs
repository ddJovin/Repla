using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Repla
{
    internal sealed class Preferences : View
    {
        private readonly Settings edit;
        private readonly OpenAIClient api;
        private readonly Func<Settings, string, string> save;
        private readonly Dictionary<Button, string> chords = new Dictionary<Button, string>();
        private readonly string[] models = { "gpt-5.4-mini", "gpt-5.4", "gpt-5.5", "gpt-6-luna", "Другая модель…" };
        private Button listening;
        private CancellationTokenSource checking;
        private bool closed;
        private readonly PasswordBox secret;
        private readonly ComboBox model;
        private readonly TextBox custom;

        public Preferences(Window owner, Settings current, string key, OpenAIClient api, Func<Settings, string, string> save)
            : base("Preferences.xaml")
        {
            this.api = api;
            this.save = save;
            this.edit = current.Copy();
            Window.Owner = owner;
            Window.Icon = owner.Icon;
            FitToScreen(Window);
            secret = C<PasswordBox>("Secret");
            model = C<ComboBox>("ModelChoices");
            custom = C<TextBox>("CustomModel");
            secret.Password = key;
            foreach (var m in models) model.Items.Add(m);
            custom.Text = current.Model;
            model.SelectionChanged += delegate { custom.Visibility = Visible(model.SelectedIndex == models.Length - 1); ClearCheck(); };
            model.SelectedIndex = Array.IndexOf(models, current.Model);
            if (model.SelectedIndex < 0) model.SelectedIndex = models.Length - 1;
            secret.PasswordChanged += delegate { ClearCheck(); };
            custom.TextChanged += delegate { ClearCheck(); };
            C<TextBox>("CustomRules").Text = current.CustomRules;
            C<CheckBox>("Dashes").IsChecked = current.NoDashes;
            C<CheckBox>("FastTranslation").IsChecked = current.FastTranslation;
            C<CheckBox>("AutoCopy").IsChecked = current.AutoCopy;
            C<CheckBox>("TrayOption").IsChecked = current.CloseToTray;
            C<CheckBox>("DoubleCopy").IsChecked = current.DoubleCopy;
            AddRecorder("OpenKey", current.OpenShortcut);
            AddRecorder("ReplaceKey", current.ReplaceShortcut);
            AddRecorder("TranslateKey", current.TranslateShortcut);
            AddRecorder("CopyKey", current.CopyShortcut);
            Window.PreviewKeyDown += Record;
            C<TabControl>("Tabs").SelectionChanged += delegate(object s, SelectionChangedEventArgs e)
            {
                if (e.OriginalSource == s) StopRecording();
            };
            C<Button>("RemoveKey").Click += delegate { secret.Clear(); secret.Focus(); };
            C<Button>("GetKey").Click += delegate
            {
                try { Process.Start(new ProcessStartInfo("https://platform.openai.com/api-keys") { UseShellExecute = true }); }
                catch (Exception) { Feedback("Откройте platform.openai.com/api-keys в браузере.", true); }
            };
            C<Button>("TestModel").Click += async delegate { await Test(); };
            C<Button>("SavePrefs").Click += delegate { Save(); };
            Window.Closed += delegate { closed = true; if (checking != null) checking.Cancel(); };
        }

        public void Show(bool focusKey)
        {
            if (focusKey) Window.ContentRendered += delegate { secret.Focus(); };
            Window.ShowDialog();
        }

        private string ModelId { get { return model.SelectedIndex == models.Length - 1 ? custom.Text.Trim() : model.SelectedItem as string; } }
        private bool On(string name) { return C<CheckBox>(name).IsChecked == true; }
        private string Chord(string name) { return chords[C<Button>(name)]; }

        private void AddRecorder(string name, string value)
        {
            var button = C<Button>(name);
            chords.Add(button, value);
            button.Content = Hotkey.Pretty(value);
            button.Click += delegate
            {
                StopRecording();
                listening = button;
                button.Content = "Нажмите клавиши…";
                Feedback("Esc отменяет запись. Backspace отключает сочетание.", false);
                button.Focus();
            };
        }

        private void StopRecording()
        {
            if (listening != null) listening.Content = Hotkey.Pretty(chords[listening]);
            listening = null;
        }

        private void Record(object sender, KeyEventArgs e)
        {
            if (listening == null) return;
            e.Handled = true;
            if (e.IsRepeat) return;
            if (e.Key == Key.Escape) { StopRecording(); Feedback("", false); return; }
            if ((e.Key == Key.Back || e.Key == Key.Delete) && Keyboard.Modifiers == ModifierKeys.None)
            {
                chords[listening] = "";
                StopRecording(); Feedback("", false); return;
            }
            var chord = Hotkey.From(e);
            if (chord == null) return;
            chords[listening] = chord.ToString();
            StopRecording();
            Feedback("", false);
        }

        private void Feedback(string text, bool error)
        {
            var label = C<TextBlock>("Feedback");
            label.Text = text;
            label.Foreground = Brush(error ? "#96442A" : "#296453");
        }

        private void ClearCheck()
        {
            if (checking != null) checking.Cancel();
            Feedback("", false);
        }

        private bool Validate(bool needKey)
        {
            string key = secret.Password.Trim();
            if ((needKey && key == "") || key.Any(ch => ch > 126 || ch < 33))
            {
                Feedback(key == "" ? "Введите ключ OpenAI API." : "Проверьте символы и пробелы в ключе.", true);
                return false;
            }
            if (!OpenAIClient.ValidModel(ModelId))
            {
                Feedback("Введите корректный идентификатор модели.", true);
                return false;
            }
            return true;
        }

        private async Task Test()
        {
            if (!Validate(true)) return;
            var token = new CancellationTokenSource();
            checking = token;
            C<Button>("TestModel").IsEnabled = false;
            Feedback("Проверяю доступ к модели…", false);
            try
            {
                await api.CheckModel(ModelId, secret.Password.Trim(), token.Token);
                if (!closed && !token.IsCancellationRequested) Feedback("Ключ работает. Модель доступна.", false);
            }
            catch (Exception e)
            {
                if (!closed && !token.IsCancellationRequested) Feedback(OpenAIClient.Explain(e), true);
            }
            finally
            {
                checking = null;
                if (!closed) C<Button>("TestModel").IsEnabled = true;
                token.Dispose();
            }
        }

        private void Save()
        {
            StopRecording();
            if (!Validate(false)) return;
            var keys = chords.Values.Where(x => !String.IsNullOrEmpty(x)).ToList();
            if (keys.Distinct(StringComparer.OrdinalIgnoreCase).Count() != keys.Count ||
                (On("DoubleCopy") && keys.Contains("Ctrl+C")))
            {
                Feedback("Действиям нужны разные сочетания. Проверьте вкладку «Клавиши».", true);
                return;
            }
            edit.Model = ModelId;
            edit.CustomRules = C<TextBox>("CustomRules").Text.Trim();
            edit.NoDashes = On("Dashes");
            edit.FastTranslation = On("FastTranslation");
            edit.AutoCopy = On("AutoCopy");
            edit.CloseToTray = On("TrayOption");
            edit.DoubleCopy = On("DoubleCopy");
            edit.OpenShortcut = Chord("OpenKey");
            edit.ReplaceShortcut = Chord("ReplaceKey");
            edit.TranslateShortcut = Chord("TranslateKey");
            edit.CopyShortcut = Chord("CopyKey");
            string problem = save(edit, secret.Password.Trim());
            if (!String.IsNullOrEmpty(problem)) { Feedback(problem, true); return; }
            Window.DialogResult = true;
        }
    }
}
