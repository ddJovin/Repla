using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;

namespace Repla
{
    internal sealed class Hotkey
    {
        public readonly int Mods;
        public readonly Key Key;
        public Hotkey(int mods, Key key) { Mods = mods; Key = key; }
        public static string Pretty(string value) { return String.IsNullOrEmpty(value) ? "Отключено" : value; }

        public override string ToString()
        {
            var names = new List<string>();
            if ((Mods & 2) != 0) names.Add("Ctrl");
            if ((Mods & 1) != 0) names.Add("Alt");
            if ((Mods & 4) != 0) names.Add("Shift");
            if ((Mods & 8) != 0) names.Add("Win");
            string key = Key.ToString();
            if (Key == Key.Return) key = "Enter";
            if (Key >= Key.D0 && Key <= Key.D9) key = ((int)Key - (int)Key.D0).ToString();
            names.Add(key);
            return String.Join("+", names);
        }

        public static Hotkey From(KeyEventArgs e)
        {
            Key key = e.Key == Key.System ? e.SystemKey : e.Key;
            var mods = Keyboard.Modifiers;
            int bits = ((mods & ModifierKeys.Alt) != 0 ? 1 : 0) | ((mods & ModifierKeys.Control) != 0 ? 2 : 0) |
                ((mods & ModifierKeys.Shift) != 0 ? 4 : 0) | ((mods & ModifierKeys.Windows) != 0 ? 8 : 0);
            return Allowed(bits, key) ? new Hotkey(bits, key) : null;
        }

        private static bool Allowed(int mods, Key key)
        {
            bool fn = key >= Key.F1 && key <= Key.F24;
            return (fn || mods != 0) && (fn || key >= Key.A && key <= Key.Z || key >= Key.D0 && key <= Key.D9 ||
                key == Key.Enter || key == Key.Space || key == Key.Insert || key == Key.Home || key == Key.End);
        }

        public static Hotkey Parse(string text)
        {
            if (String.IsNullOrWhiteSpace(text)) return null;
            var parts = text.Split('+');
            int mods = 0;
            for (int i = 0; i < parts.Length - 1; i++)
            {
                switch (parts[i].Trim().ToLowerInvariant())
                {
                    case "ctrl": mods |= 2; break;
                    case "alt": mods |= 1; break;
                    case "shift": mods |= 4; break;
                    case "win": mods |= 8; break;
                    default: return null;
                }
            }
            string name = parts[parts.Length - 1].Trim();
            if (name.Length == 1 && Char.IsDigit(name[0])) name = "D" + name;
            Key key;
            return Enum.TryParse<Key>(name, true, out key) && Allowed(mods, key) ? new Hotkey(mods, key) : null;
        }

        public static string Normalize(string value, string fallback)
        {
            if (value == "") return "";
            var parsed = Parse(value);
            return parsed == null ? fallback : parsed.ToString();
        }
    }

    internal sealed class GlobalKeys : IDisposable
    {
        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool RegisterHotKey(IntPtr window, int id, int mods, int key);
        [DllImport("user32.dll")]
        private static extern bool UnregisterHotKey(IntPtr window, int id);
        private delegate IntPtr KeyboardCallback(int code, IntPtr message, IntPtr keyData);
        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr SetWindowsHookEx(int type, KeyboardCallback callback, IntPtr module, uint thread);
        [DllImport("user32.dll")] private static extern bool UnhookWindowsHookEx(IntPtr hook);
        [DllImport("user32.dll")] private static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr message, IntPtr data);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandle(string name);

        private readonly HwndSource source;
        private readonly DispatcherTimer timer;
        private readonly KeyboardCallback copyCallback;
        private IntPtr copyHook;
        private bool leftCtrl, rightCtrl;
        private readonly Dictionary<int, string> bound = new Dictionary<int, string>();
        private bool wasC, doubleEnabled;
        private long lastTap;
        private uint firstCopySequence;
        private IntPtr lastWindow;
        public bool Paused;
        public event Action<bool, uint?> Invoked;
        private const int ShowId = 0x3E21, ReplaceId = 0x3E22;

        public GlobalKeys(HwndSource source)
        {
            this.source = source;
            copyCallback = WatchCopy;
            source.AddHook(Receive);
            timer = new DispatcherTimer(DispatcherPriority.Input);
            timer.Interval = TimeSpan.FromMilliseconds(20);
            timer.Tick += PollDoubleCopy;
        }

        // The copy gesture needs two genuine C presses, including presses shorter than a timer tick.
        // Ordinary keyboard input always continues to the foreground app.
        private IntPtr WatchCopy(int code, IntPtr message, IntPtr data)
        {
            if (code >= 0)
            {
                int key = Marshal.ReadInt32(data);
                bool down = message.ToInt32() == 0x100 || message.ToInt32() == 0x104;
                if (key == 0xA2 || key == 0x11) leftCtrl = down;
                else if (key == 0xA3) rightCtrl = down;
                else if (key == 0x43)
                {
                    if (down && !wasC && !Paused && (leftCtrl || rightCtrl || DesktopInput.Down(0x11)))
                        CopyTap();
                    wasC = down;
                }
            }
            return CallNextHookEx(copyHook, code, message, data);
        }

        private void PollDoubleCopy(object sender, EventArgs e)
        {
            short state = DesktopInput.CopyKeyState();
            bool down = (state & 0x8000) != 0;
            bool tapped = down ? !wasC : (state & 1) != 0;
            wasC = down;
            if (Paused || !doubleEnabled) { lastTap = 0; return; }
            if (tapped && DesktopInput.Down(0x11)) CopyTap();
        }

        private void CopyTap()
        {
            if (DesktopInput.Down(0x10) || DesktopInput.Down(0x12) || DesktopInput.Down(0x5B) || DesktopInput.Down(0x5C)) return;
            IntPtr foreground = DesktopInput.Foreground();
            long now = System.Diagnostics.Stopwatch.GetTimestamp();
            double elapsed = (now - lastTap) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            if (lastTap != 0 && lastWindow == foreground && elapsed <= 670)
            {
                lastTap = 0;
                uint baseline = firstCopySequence;
                source.Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(delegate
                {
                    if (doubleEnabled && !Paused && DesktopInput.Foreground() == foreground) Fire(false, baseline);
                }));
            }
            else { lastTap = now; lastWindow = foreground; firstCopySequence = DesktopInput.GetClipboardSequenceNumber(); }
        }

        private IntPtr Receive(IntPtr hwnd, int message, IntPtr wp, IntPtr lp, ref bool handled)
        {
            if (message == 0x0312 && (wp.ToInt32() == ShowId || wp.ToInt32() == ReplaceId))
            {
                handled = true;
                if (!Paused) Fire(wp.ToInt32() == ReplaceId, null);
            }
            return IntPtr.Zero;
        }

        private void StopCopyGesture()
        {
            timer.Stop();
            if (copyHook != IntPtr.Zero) { UnhookWindowsHookEx(copyHook); copyHook = IntPtr.Zero; }
            doubleEnabled = false;
            lastTap = 0;
        }

        private void Fire(bool replace, uint? previousClipboard)
        {
            var call = Invoked;
            if (call != null) call(replace, previousClipboard);
        }

        private int Bind(int id, string value)
        {
            if (String.IsNullOrEmpty(value)) return 0;
            var key = Hotkey.Parse(value);
            if (key == null) return 87;
            if (!RegisterHotKey(source.Handle, id, key.Mods | 0x4000, KeyInterop.VirtualKeyFromKey(key.Key)))
                return Marshal.GetLastWin32Error();
            bound[id] = value;
            return 0;
        }

        private void Unbind()
        {
            foreach (var id in bound.Keys) UnregisterHotKey(source.Handle, id);
            bound.Clear();
        }

        public string Apply(Settings options, bool rollback)
        {
            var previous = new Dictionary<int, string>(bound);
            Unbind();
            var failed = new List<string>();
            int openError = Bind(ShowId, options.OpenShortcut);
            int replaceError = Bind(ReplaceId, options.ReplaceShortcut);
            if (openError != 0) failed.Add(options.OpenShortcut);
            if (replaceError != 0) failed.Add(options.ReplaceShortcut);
            if (failed.Count > 0 && rollback)
            {
                Unbind();
                foreach (var pair in previous) Bind(pair.Key, pair.Value);
            }
            else
            {
                StopCopyGesture();
                doubleEnabled = options.DoubleCopy;
                wasC = DesktopInput.Down(0x43);
                leftCtrl = DesktopInput.Down(0xA2); rightCtrl = DesktopInput.Down(0xA3);
                if (doubleEnabled)
                {
                    copyHook = SetWindowsHookEx(13, copyCallback, GetModuleHandle(null), 0);
                    timer.IsEnabled = copyHook == IntPtr.Zero;
                }
            }
            if (failed.Count == 0) return "";
            string cause = openError == 5 || replaceError == 5
                ? "Windows ограничила доступ к глобальным сочетаниям. Перевод доступен из окна Repla."
                : "Сочетание занято или зарезервировано. Выберите другое.";
            return String.Join(", ", failed) + ". " + cause;
        }

        public void SuspendBindings()
        {
            Unbind();
            StopCopyGesture();
            Paused = true;
        }

        public void Dispose()
        {
            StopCopyGesture();
            Unbind();
            source.RemoveHook(Receive);
        }
    }
}
