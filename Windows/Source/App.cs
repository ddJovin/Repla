using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;

[assembly: AssemblyTitle("Repla")]
[assembly: AssemblyProduct("Repla")]
[assembly: AssemblyDescription("Repla Offline")]
[assembly: AssemblyVersion("2.2.2.0")]
[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8")]
[assembly: AssemblyFileVersion("2.2.2.0")]

namespace Repla
{
    internal abstract class View
    {
        public Window Window { get; private set; }

        protected View(string resource) { Window = (Window)Read(resource); Window.SourceInitialized += delegate { Palette.Title(Window); }; }

        internal static Stream Resource(string file)
        {
            return typeof(View).Assembly.GetManifestResourceStream("Repla." + file);
        }

        internal static object Read(string file)
        {
            using (var stream = Resource(file)) return XamlReader.Load(stream);
        }

        public T C<T>(string name) where T : FrameworkElement
        {
            return (T)Window.FindName(name);
        }

        internal static SolidColorBrush Brush(string color)
        {
            var value = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));
            value.Freeze();
            return value;
        }

        internal static Visibility Visible(bool show) { return show ? Visibility.Visible : Visibility.Collapsed; }

        protected static void FitToScreen(Window window)
        {
            var area = SystemParameters.WorkArea;
            window.MinWidth = Math.Min(window.MinWidth, Math.Max(360, area.Width - 12));
            window.MinHeight = Math.Min(window.MinHeight, Math.Max(310, area.Height - 12));
            window.Width = Math.Min(window.Width, Math.Max(window.MinWidth, area.Width - 24));
            window.Height = Math.Min(window.Height, Math.Max(window.MinHeight, area.Height - 28));
        }
    }

    internal static class Program
    {
        private const string MutexName = @"Local\Repla.Desktop.2e4076.v1";
        private const string WakeName = @"Local\Repla.Activate.2e4076.v1";

        [STAThread]
        public static void Main()
        {
            bool first;
            using (var single = new Mutex(true, MutexName, out first))
            {
                if (!first)
                {
                    for (int attempt = 0; attempt < 8; attempt++)
                    {
                        try { using (var evt = EventWaitHandle.OpenExisting(WakeName)) evt.Set(); break; }
                        catch (WaitHandleCannotBeOpenedException) { Thread.Sleep(45); }
                    }
                    return;
                }
                using (var signal = new EventWaitHandle(false, EventResetMode.AutoReset, WakeName))
                try
                {

                    var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
                    Palette.Apply(false);
                    app.Resources.MergedDictionaries.Add((ResourceDictionary)View.Read("Theme.xaml"));
                    using (var client = new OfflineEngine())
                    {
                        var ui = new Studio(new SettingsStore(SettingsStore.DefaultFolder), client);
                        var listener = ThreadPool.RegisterWaitForSingleObject(signal, delegate
                        {
                            if (!app.Dispatcher.HasShutdownStarted) app.Dispatcher.BeginInvoke(new Action(ui.Raise));
                        }, null, Timeout.Infinite, false);
                        try { app.Run(ui.Window); }
                        finally { listener.Unregister(null); }
                    }
                }
                catch (Exception e)
                {
                    MessageBox.Show("Не удалось запустить Repla.\n" + e.GetBaseException().Message, "Repla", MessageBoxButton.OK, MessageBoxImage.Error);
                }
                finally { single.ReleaseMutex(); }
            }
        }
    }
}
