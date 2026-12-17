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
        private readonly Func<Settings, string> save;
        private readonly Dictionary<Button, string> chords = new Dictionary<Button, string>();
        private Button listening;
        public Preferences(Window owner, Settings current, Func<Settings, string> save)
            : base("Preferences.xaml")
        {
            this.save = save;
            this.edit = current.Copy();
            Window.Owner = owner;
            Window.Icon = owner.Icon;
            FitToScreen(Window);
            C<TextBox>("CustomRules").Text = current.CustomRules;
            C<ComboBox>("Appearance").SelectedIndex = current.Modern ? 1 : 0;
            C<ComboBox>("ThemeChoice").SelectedIndex = current.DarkTheme ? 1 : 0;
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
            C<Button>("SavePrefs").Click += delegate { Save(); };
            C<TabControl>("Tabs").SelectionChanged += delegate(object s, SelectionChangedEventArgs e)
            {
                if (e.OriginalSource == s) StopRecording();
            };
        }
        public void Show() { Window.ShowDialog(); }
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
            label.Foreground = Brush(error ? (edit.DarkTheme ? "#FFA08B" : "#96442A") : (edit.DarkTheme ? "#89D9AD" : "#296453"));
        }

        private void Save()
        {
            StopRecording();

            var keys = chords.Values.Where(x => !String.IsNullOrEmpty(x)).ToList();
            if (keys.Distinct(StringComparer.OrdinalIgnoreCase).Count() != keys.Count ||
                (On("DoubleCopy") && keys.Contains("Ctrl+C")))
            {
                Feedback("Действиям нужны разные сочетания. Проверьте вкладку «Клавиши».", true);
                return;
            }

            edit.CustomRules = C<TextBox>("CustomRules").Text.Trim();
            edit.Modern = C<ComboBox>("Appearance").SelectedIndex == 1;
            edit.DarkTheme = C<ComboBox>("ThemeChoice").SelectedIndex == 1;
            edit.NoDashes = On("Dashes");
            edit.FastTranslation = On("FastTranslation");
            edit.AutoCopy = On("AutoCopy");
            edit.CloseToTray = On("TrayOption");
            edit.DoubleCopy = On("DoubleCopy");
            edit.OpenShortcut = Chord("OpenKey");
            edit.ReplaceShortcut = Chord("ReplaceKey");
            edit.TranslateShortcut = Chord("TranslateKey");
            edit.CopyShortcut = Chord("CopyKey");
            string problem = save(edit);
            if (!String.IsNullOrEmpty(problem)) { Feedback(problem, true); return; }
            Window.DialogResult = true;
        }
    }
}
