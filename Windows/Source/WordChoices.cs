using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace Repla
{
    internal sealed class WordSpan
    {
        private static readonly Regex Words = new Regex(@"[\p{L}\p{M}\p{Nd}]+(?:['’\-\u2010\u2011][\p{L}\p{M}\p{Nd}]+)*");
        public static readonly string[] Marks = { "?", "!", ".", ",", "…", "?!", ":", ";" };
        private static readonly Regex Signs = new Regex(@"[.]{3}|[?!]+|[.,…:;。！？、，：；]");
        public bool IsMark { get { return Regex.IsMatch(Word, @"^[.?!,…:;。！？、，：；]+$"); } }
        public readonly string Text;
        public readonly int Start, Length;
        public WordSpan(string text, int start, int length) { Text = text; Start = start; Length = length; }
        public string Word { get { return Text.Substring(Start, Length); } }
        public string Before { get { return Text.Substring(0, Start); } }
        public string After { get { return Text.Substring(Start + Length); } }
        public string With(string replacement) { return Before + replacement + After; }

        public static WordSpan At(string text, int character)
        {
            if (character < 0 || character >= text.Length) return null;
            if (".?!,…:;。！？、，：；".IndexOf(text[character]) >= 0)
                foreach (Match sign in Signs.Matches(text))
                    if (sign.Index <= character && character < sign.Index + sign.Length)
                        return new WordSpan(text, sign.Index, sign.Length);
            foreach (Match m in Words.Matches(text))
            {
                if (m.Index > character) return null;
                if (character < m.Index + m.Length) return new WordSpan(text, m.Index, m.Length);
            }
            return null;
        }
    }

    internal sealed class WordPicker
    {
        private readonly TextBox editor;
        private readonly Func<bool> enabled;
        private readonly Func<WordSpan, CancellationToken, Task<OfflineEngine.Suggestion[]>> load;
        private readonly Action<WordSpan, string> replace;
        private readonly Dictionary<string, OfflineEngine.Suggestion[]> cache = new Dictionary<string, OfflineEngine.Suggestion[]>();
        private Popup menu;
        private CancellationTokenSource request;
        private Point down;
        private bool clicked;

        public WordPicker(TextBox editor, Func<bool> enabled, Func<WordSpan, CancellationToken, Task<OfflineEngine.Suggestion[]>> load, Action<WordSpan, string> replace)
        {
            this.editor = editor;
            this.enabled = enabled;
            this.load = load;
            this.replace = replace;
            editor.LostKeyboardFocus += delegate { Close(); };
            editor.PreviewMouseWheel += delegate { Close(); };
            editor.Loaded += delegate {
                var window = Window.GetWindow(editor);
                if (window == null) return;
                window.Deactivated += delegate { Close(); };
                window.LocationChanged += delegate { Close(); };
                window.SizeChanged += delegate { Close(); };
            };
            editor.PreviewMouseLeftButtonDown += delegate(object sender, MouseButtonEventArgs e)
            {
                Close();
                clicked = e.ClickCount == 1 && Keyboard.Modifiers == ModifierKeys.None && enabled();
                down = e.GetPosition(editor);
            };
            editor.AddHandler(UIElement.MouseLeftButtonUpEvent, new MouseButtonEventHandler(Released), true);
            editor.PreviewKeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (menu != null) {
                    Close();
                    if (e.Key == Key.Escape) { e.Handled = true; return; }
                }
                var key = e.Key == Key.System ? e.SystemKey : e.Key;
                if (key != Key.Down || Keyboard.Modifiers != ModifierKeys.Alt || !enabled()) return;
                int index = editor.CaretIndex;
                WordSpan span = null;
                if (editor.SelectionLength > 0 && editor.SelectionLength <= 100 && !String.IsNullOrWhiteSpace(editor.SelectedText))
                    span = new WordSpan(editor.Text, editor.SelectionStart, editor.SelectionLength);
                else span = WordSpan.At(editor.Text, index) ?? WordSpan.At(editor.Text, index - 1);
                if (span != null) { e.Handled = true; Open(span, span.Start); }
            };
        }

        private void Released(object sender, MouseButtonEventArgs e)
        {
            if (!clicked) return;
            clicked = false;
            if (!enabled()) return;
            var point = e.GetPosition(editor);
            if (Math.Abs(point.X - down.X) > SystemParameters.MinimumHorizontalDragDistance ||
                Math.Abs(point.Y - down.Y) > SystemParameters.MinimumVerticalDragDistance) return;
            int near = editor.GetCharacterIndexFromPoint(point, true);
            if (near < 0) return;
            foreach (int i in new[] { near, near - 1, near + 1 })
            {
                if (i < 0 || i >= editor.Text.Length) continue;
                var a = editor.GetRectFromCharacterIndex(i);
                var b = editor.GetRectFromCharacterIndex(i, true);
                if (a.IsEmpty || b.IsEmpty || point.Y < a.Top || point.Y > a.Bottom ||
                    point.X < Math.Min(a.X, b.X) - 0.5 || point.X > Math.Max(a.X, b.X) + 0.5) continue;
                var span = WordSpan.At(editor.Text, i);
                if (span != null) { e.Handled = true; Open(span, i); }
                return;
            }
        }

        public void Reset()
        {
            Close();
            cache.Clear();
        }

        private void Close()
        {
            if (request != null) { request.Cancel(); request = null; }
            var old = menu; menu = null;
            if (old != null) old.IsOpen = false;
        }

        private static Button Item(string title, bool available)
        {
            var item = new Button { Content = new TextBlock { Text = title, TextWrapping = TextWrapping.Wrap, MaxWidth = 390 },
                IsEnabled = available, Focusable = false, HorizontalContentAlignment = HorizontalAlignment.Left,
                Padding = new Thickness(10,4,10,4), MinHeight = 28, BorderThickness = new Thickness(0) };
            return item;
        }

        private async void Open(WordSpan span, int anchor)
        {
            Close();
            if (!enabled() || editor.Text != span.Text) return;
            var rect = editor.GetRectFromCharacterIndex(anchor);
            if (rect.IsEmpty) return;
            var items = new StackPanel();
            var scroll = new ScrollViewer { Content = items, Focusable = false,
                MaxHeight = Math.Min(385, SystemParameters.WorkArea.Height * 0.60),
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
            var frame = new Border { Child = scroll, BorderThickness = new Thickness(1), Padding = new Thickness(2) };
            frame.SetResourceReference(Border.BackgroundProperty, "Paper");
            frame.SetResourceReference(Border.BorderBrushProperty, "Line");
            var popup = new Popup { StaysOpen = true, Focusable = false, Child = frame, PlacementTarget = editor, Placement = PlacementMode.Bottom,
                PlacementRectangle = new Rect(rect.Left, rect.Top, 1, rect.Height), VerticalOffset = 4,
                MinWidth = 190, MaxWidth = 440 };

            menu = popup;
            if (span.IsMark)
            {
                editor.Select(span.Start, span.Length);
                var row = new WrapPanel { Width = 196 };
                items.Children.Add(row);
                foreach (string mark in WordSpan.Marks)
                {
                    if (mark == span.Word) continue;
                    var choice = Item(mark, true);
                    choice.Width = 49;
                    choice.FontSize = 19;
                    choice.HorizontalContentAlignment = HorizontalAlignment.Center;
                    choice.Click += delegate {
                        popup.IsOpen = false;
                        if (enabled() && editor.Text == span.Text) replace(span, mark);
                    };
                    row.Children.Add(choice);
                }
                var remove = Item("Удалить знак", true);
                remove.Click += delegate {
                    popup.IsOpen = false;
                    if (enabled() && editor.Text == span.Text) replace(span, "");
                };
                items.Children.Add(remove);
                popup.Closed += delegate { if (menu == popup) menu = null; };
                popup.IsOpen = true;
                return;
            }
            var title = Item("Варианты для «" + span.Word + "»", false);
            title.FontWeight = FontWeights.SemiBold;
            items.Children.Add(title);
            items.Children.Add(Item("Подбираю варианты…", false));
            var custom = Item("Ввести свой вариант…", true);
            custom.Click += delegate {
                popup.IsOpen = false;
                var box = new TextBox { Text = span.Word, Margin = new Thickness(12), MaxLength = 400 };
                var ok = new Button { Content = "Заменить", IsDefault = true, Margin = new Thickness(12,0,12,12) };
                var panel = new StackPanel(); panel.Children.Add(box); panel.Children.Add(ok);
                var dialog = new Window { Owner = Window.GetWindow(editor), Title = "Замена", Content = panel,
                    Width = 370, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize,
                    WindowStartupLocation = WindowStartupLocation.CenterOwner };
                dialog.SourceInitialized += delegate { Palette.Title(dialog); };
                dialog.ContentRendered += delegate { box.Focus(); box.SelectAll(); };
                ok.Click += delegate { dialog.DialogResult = true; };
                if (dialog.ShowDialog() == true && enabled() && editor.Text == span.Text && box.Text.Trim().Length > 0)
                    replace(span, box.Text.Trim());
            };
            items.Children.Add(custom);
            var token = new CancellationTokenSource();
            request = token;
            popup.Closed += delegate
            {
                if (menu == popup) { menu = null; if (request == token) { request = null; token.Cancel(); } }
            };
            popup.IsOpen = true;
            try
            {
                string cacheKey = span.Start.ToString(CultureInfo.InvariantCulture) + "/" + span.Length;
                OfflineEngine.Suggestion[] options;
                if (!cache.TryGetValue(cacheKey, out options))
                {
                    options = await load(span, token.Token);
                    if (token.IsCancellationRequested || menu != popup || editor.Text != span.Text || !enabled()) return;
                    cache[cacheKey] = options;
                }
                items.Children.RemoveAt(1);
                if (options.Length == 0) items.Children.Add(Item("Подходящих замен не нашлось", false));
                bool header = false;
                foreach (var option in options)
                {
                    if (option.phrase && !header) {
                        items.Children.Add(Item("Заменить фразу целиком", false));
                        header = true;
                    }
                    var target = new WordSpan(span.Text, span.Start-option.lead.Length,
                        span.Length+option.lead.Length+option.tail.Length);
                    string word = option.text;
                    var choice = Item(word, true);
                    choice.ToolTip = option.phrase ? "Заменить «" + target.Word + "»" : "Заменить выделение";
                    choice.Click += delegate
                    {
                        popup.IsOpen = false;
                        if (enabled() && editor.Text == span.Text) replace(target, word);
                    };
                    items.Children.Add(choice);
                }
            }
            catch (Exception e)
            {
                if (!token.IsCancellationRequested && menu == popup)
                {
                    items.Children.RemoveAt(1);
                    items.Children.Add(Item(OfflineEngine.Explain(e), false));
                    var retry = Item("Повторить", true);
                    retry.Click += delegate { editor.Dispatcher.BeginInvoke(new Action(delegate { Open(span, anchor); })); };
                    items.Children.Add(retry);
                }
            }
            finally
            {
                if (request == token) request = null;
                token.Dispose();
            }
        }
    }
}
