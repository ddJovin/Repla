using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Automation;
using Forms = System.Windows.Forms;

namespace Repla
{
    internal static class DesktopInput
    {
        [DllImport("user32.dll", EntryPoint = "GetForegroundWindow")] public static extern IntPtr Foreground();
        [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr hwnd);
        [DllImport("user32.dll")] public static extern bool IsWindow(IntPtr hwnd);
        [DllImport("user32.dll")] public static extern uint GetClipboardSequenceNumber();
        [DllImport("user32.dll")] private static extern IntPtr GetClipboardOwner();
        [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
        [DllImport("user32.dll")] private static extern bool GetGUIThreadInfo(uint thread, ref GuiInfo info);
        [DllImport("user32.dll", SetLastError = true)] private static extern uint SendInput(uint count, INPUT[] data, int size);

        [StructLayout(LayoutKind.Sequential)] private struct GuiInfo
        {
            public int size, flags;
            public IntPtr active, focus, capture, menu, moveSize, caret;
            public int left, top, right, bottom;
        }
        [StructLayout(LayoutKind.Sequential)] private struct Mouse { public int x, y; public uint data, flags, time; public UIntPtr extra; }
        [StructLayout(LayoutKind.Sequential)] private struct KeyboardInput { public ushort key, scan; public uint flags, time; public UIntPtr extra; }
        [StructLayout(LayoutKind.Explicit)] private struct InputData
        {
            [FieldOffset(0)] public Mouse mouse;
            [FieldOffset(0)] public KeyboardInput keyboard;
        }
        [StructLayout(LayoutKind.Sequential)] private struct INPUT { public uint type; public InputData data; }

        public static bool Down(int key) { return (GetAsyncKeyState(key) & 0x8000) != 0; }
        public static short CopyKeyState() { return GetAsyncKeyState(0x43); }

        public static uint ProcessOf(IntPtr hwnd)
        {
            uint process;
            GetWindowThreadProcessId(hwnd, out process);
            return process;
        }

        public static IntPtr FocusOf(IntPtr window)
        {
            uint pid;
            uint thread = GetWindowThreadProcessId(window, out pid);
            var info = new GuiInfo { size = Marshal.SizeOf(typeof(GuiInfo)) };
            return thread != 0 && GetGUIThreadInfo(thread, ref info) ? info.focus : IntPtr.Zero;
        }

        private static INPUT Input(ushort key, bool up)
        {
            var data = new InputData { keyboard = new KeyboardInput { key = key, flags = up ? 2u : 0u } };
            return new INPUT { type = 1, data = data };
        }

        private static void Chord(ushort key)
        {
            var keys = new[] { Input(0x11, false), Input(key, false), Input(key, true), Input(0x11, true) };
            int size = Marshal.SizeOf(typeof(INPUT));
            uint sent = SendInput((uint)keys.Length, keys, size);
            if (sent != keys.Length)
            {
                if (sent > 0) SendInput(2, new[] { Input(key, true), Input(0x11, true) }, size);
                throw new ApplicationException("Windows не передала сочетание. Проверьте, что оба приложения запущены с одинаковыми правами.");
            }
        }

        public static async Task ReleaseKeys(CancellationToken token)
        {
            for (int i = 0; i < 120; i++)
            {
                if (!Down(0x11) && !Down(0x12) && !Down(0x10) && !Down(0x5B) && !Down(0x5C) && !Down(0x43)) return;
                await Task.Delay(20, token);
            }
            throw new ApplicationException("Отпустите клавиши и повторите сочетание.");
        }

        public static bool CheckFocus(ExternalSelection origin)
        {
            return IsWindow(origin.Window) && Foreground() == origin.Window &&
                (origin.Focus == IntPtr.Zero || FocusOf(origin.Window) == origin.Focus);
        }

        private static bool SourceOwnsClipboard(IntPtr window)
        {
            IntPtr owner = GetClipboardOwner();
            return owner == IntPtr.Zero || ProcessOf(owner) == ProcessOf(window);
        }

        private sealed class AccessibleSelection
        {
            public string Text, Id;
        }

        private static AccessibleSelection ReadAccessible(uint pid)
        {
            try
            {
                var element = AutomationElement.FocusedElement;
                object pattern;
                if (element == null || element.Current.ProcessId != pid || element.Current.IsPassword ||
                    !element.TryGetCurrentPattern(TextPattern.Pattern, out pattern)) return null;
                var ranges = ((TextPattern)pattern).GetSelection();
                if (ranges == null || ranges.Length != 1) return null;
                string selected = ranges[0].GetText(ExternalSelection.Limit + 1);
                if (String.IsNullOrWhiteSpace(selected)) return null;
                return new AccessibleSelection { Text = selected, Id = String.Join(".", element.GetRuntimeId()) };
            }
            catch (Exception) { return null; }
        }

        private static async Task<AccessibleSelection> ReadSelected(ExternalSelection origin, CancellationToken token)
        {
            await ReleaseKeys(token);
            if (!CheckFocus(origin)) throw Moved();
            var pid = ProcessOf(origin.Window);
            var accessible = Task.Run(() => ReadAccessible(pid));
            var first = await Task.WhenAny(accessible, Task.Delay(330, token));
            token.ThrowIfCancellationRequested();
            if (!CheckFocus(origin)) throw Moved();
            if (first == accessible && accessible.Result != null) return accessible.Result;

            var saved = ClipboardBackup.Take();
            uint before = GetClipboardSequenceNumber();
            uint copied = 0;
            try
            {
                if (!CheckFocus(origin)) throw Moved();
                Chord(0x43);
                for (int i = 0; i < 40; i++)
                {
                    await Task.Delay(25, token);
                    uint sequence = GetClipboardSequenceNumber();
                    if (sequence == before) continue;
                    if (!SourceOwnsClipboard(origin.Window)) break;
                    copied = sequence;
                    if (!CheckFocus(origin)) throw Moved();
                    var text = ClipboardBackup.TryRead();
                    if (text != null) return new AccessibleSelection { Text = text, Id = null };
                }
            }
            finally
            {
                if (copied != 0 && copied == GetClipboardSequenceNumber()) saved.Restore();
            }
            throw new ApplicationException("Не удалось прочитать выделение. Выделите текст или вставьте его в левое поле.");
        }

        public static async Task<ExternalSelection> Capture(IntPtr window, CancellationToken token, uint? previousClipboard = null)
        {
            if (window == IntPtr.Zero || !IsWindow(window)) throw Moved();
            var origin = new ExternalSelection { Window = window, Focus = FocusOf(window) };
            AccessibleSelection selected = null;
            if (previousClipboard.HasValue)
            {
                // A manual double copy already put the selection on the clipboard. Some editors clear
                // the selection immediately. Accept only a fresh copy from this foreground process.
                for (int attempt = 0; attempt < 5 && selected == null; attempt++)
                {
                    await Task.Delay(25, token);
                    if (!CheckFocus(origin)) throw Moved();
                    uint seq = GetClipboardSequenceNumber();
                    IntPtr owner = GetClipboardOwner();
                    if (seq == previousClipboard.Value || owner == IntPtr.Zero || ProcessOf(owner) != ProcessOf(window)) continue;
                    string copied = ClipboardBackup.TryRead();
                    if (!String.IsNullOrWhiteSpace(copied) && seq == GetClipboardSequenceNumber())
                        selected = new AccessibleSelection { Text = copied };
                }
            }
            if (selected == null) selected = await ReadSelected(origin, token);
            if (!CheckFocus(origin)) throw Moved();
            if (String.IsNullOrWhiteSpace(selected.Text)) throw new ApplicationException("Выделите текст для перевода.");
            if (selected.Text.Length > ExternalSelection.Limit)
                throw new ApplicationException("Выделено больше 24 000 символов. Разделите текст на части.");
            origin.Text = selected.Text;
            origin.ElementId = selected.Id;
            return origin;
        }

        internal static bool SameText(string a, string b)
        {
            return String.Equals(a.Replace("\r\n", "\n").Replace('\r', '\n'),
                b.Replace("\r\n", "\n").Replace('\r', '\n'), StringComparison.Ordinal);
        }

        private static ApplicationException Moved()
        {
            return new ApplicationException("Исходное окно или выделение изменилось. Перевод можно скопировать вручную.");
        }

        public static async Task Replace(ExternalSelection origin, string result, bool bringBack, bool keepClipboard, CancellationToken token)
        {
            if (origin == null || !IsWindow(origin.Window)) throw Moved();
            if (bringBack && Foreground() != origin.Window)
            {
                SetForegroundWindow(origin.Window);
                for (int i = 0; i < 12 && Foreground() != origin.Window; i++) await Task.Delay(25, token);
            }
            if (!CheckFocus(origin)) throw Moved();
            var current = await ReadSelected(origin, token);
            if (!SameText(origin.Text, current.Text) || !CheckFocus(origin) ||
                (origin.ElementId != null && current.Id != null && origin.ElementId != current.Id)) throw Moved();
            var saved = ClipboardBackup.Take();
            uint written = await ClipboardBackup.Write(result, token);
            bool pasted = false;
            try
            {
                token.ThrowIfCancellationRequested();
                if (!CheckFocus(origin) || GetClipboardSequenceNumber() != written) throw Moved();
                Chord(0x56);
                pasted = true;
                // Let clipboard-based editors consume the paste before restoring a previous clipboard.
                if (!keepClipboard) await Task.Delay(600);
            }
            finally
            {
                if ((!pasted || !keepClipboard) && written == GetClipboardSequenceNumber()) saved.Restore();
            }
        }
    }

    internal sealed class ExternalSelection
    {
        public const int Limit = 24000;
        public IntPtr Window, Focus;
        public string Text, ElementId;
    }

    internal sealed class ClipboardBackup
    {
        private readonly Forms.DataObject copy = new Forms.DataObject();
        private bool empty, available;
        private static readonly string[] Standard = { Forms.DataFormats.UnicodeText, Forms.DataFormats.Text,
            Forms.DataFormats.Html, Forms.DataFormats.Rtf, Forms.DataFormats.FileDrop, Forms.DataFormats.Bitmap,
            Forms.DataFormats.CommaSeparatedValue, "PNG", "Preferred DropEffect" };

        // Take detached copies of standard formats. Clipboard owners may disappear after Ctrl+C.
        public static ClipboardBackup Take()
        {
            var backup = new ClipboardBackup();
            try
            {
                var previous = Forms.Clipboard.GetDataObject();
                if (previous == null || previous.GetFormats(false).Length == 0) { backup.empty = true; return backup; }
                foreach (string format in Standard)
                {
                    if (!previous.GetDataPresent(format, false)) continue;
                    object item = previous.GetData(format, false);
                    if (item is MemoryStream) item = new MemoryStream(((MemoryStream)item).ToArray());
                    else if (item is Bitmap) item = new Bitmap((Bitmap)item);
                    else if (item is Array) item = ((Array)item).Clone();
                    if (item == null) continue;
                    backup.copy.SetData(format, false, item);
                    backup.available = true;
                }
            }
            catch (Exception) { /* Busy or provider-specific clipboard formats cannot be snapshotted. */ }
            return backup;
        }

        public void Restore()
        {
            try
            {
                if (available) Forms.Clipboard.SetDataObject(copy, true, 3, 10);
                else if (empty) Forms.Clipboard.Clear();
            }
            catch (ExternalException) { }
        }

        public static string TryRead()
        {
            try { return Forms.Clipboard.ContainsText() ? Forms.Clipboard.GetText() : null; }
            catch (ExternalException) { return null; }
        }

        public static async Task<uint> Write(string text, CancellationToken token)
        {
            for (int i = 0; i < 7; i++)
            {
                token.ThrowIfCancellationRequested();
                try
                {
                    Forms.Clipboard.SetText(text, Forms.TextDataFormat.UnicodeText);
                    return DesktopInput.GetClipboardSequenceNumber();
                }
                catch (ExternalException) { }
                await Task.Delay(35, token);
            }
            throw new ApplicationException("Буфер обмена занят. Нажмите «Копировать» ещё раз.");
        }
    }
}
