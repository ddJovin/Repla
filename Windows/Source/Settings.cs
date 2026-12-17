using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;

namespace Repla
{
    internal sealed class Settings
    {
        public string Model { get; set; }
        public string CustomRules { get; set; }
        public int Style { get; set; }
        public bool DarkTheme { get; set; }
        public bool NoDashes { get; set; }
        public bool FastTranslation { get; set; }
        public bool AutoCopy { get; set; }
        public bool CloseToTray { get; set; }
        public bool DoubleCopy { get; set; }
        public string OpenShortcut { get; set; }
        public string ReplaceShortcut { get; set; }
        public string TranslateShortcut { get; set; }
        public string CopyShortcut { get; set; }
        public string SourceId { get; set; }
        public string TargetId { get; set; }

        public Settings()
        {
            Model = "Argos";
            CustomRules = "";
            NoDashes = true;
            FastTranslation = true;
            AutoCopy = true;
            CloseToTray = true;
            DoubleCopy = true;
            OpenShortcut = "Ctrl+Alt+T";
            ReplaceShortcut = "Ctrl+Alt+Enter";
            TranslateShortcut = "Ctrl+Enter";
            CopyShortcut = "Ctrl+Shift+C";
            SourceId = "auto";
            TargetId = "pair";
        }

        public Settings Copy() { return (Settings)MemberwiseClone(); }

        public void Normalize()
        {
            Model = "Argos";
            if (Style < 0 || Style >= TranslationStyle.Names.Length) Style = 0;
            if (CustomRules == null) CustomRules = "";
            if (Language.Get(SourceId) == null || SourceId == "pair") SourceId = "auto";
            if (Language.Get(TargetId) == null || TargetId == "auto") TargetId = "pair";
            OpenShortcut = Hotkey.Normalize(OpenShortcut, "Ctrl+Alt+T");
            ReplaceShortcut = Hotkey.Normalize(ReplaceShortcut, "Ctrl+Alt+Enter");
            TranslateShortcut = Hotkey.Normalize(TranslateShortcut, "Ctrl+Enter");
            CopyShortcut = Hotkey.Normalize(CopyShortcut, "Ctrl+Shift+C");
        }
    }

    internal sealed class SettingsStore
    {
        private readonly string path;
        public string Notice { get; private set; }

        public SettingsStore(string root) { path = Path.Combine(root, "offline.json"); }

        public static string DefaultFolder
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Repla"); }
        }

        public Settings Load()
        {
            Notice = "";
            string from = File.Exists(path) ? path : Path.Combine(Path.GetDirectoryName(path), "settings.json");
            if (!File.Exists(from)) return new Settings();
            try
            {
                var value = new JavaScriptSerializer().Deserialize<Settings>(File.ReadAllText(from, Encoding.UTF8));
                if (value == null) throw new FormatException();
                if (from != path) { value.CustomRules = ""; value.Style = 0; }
                value.Normalize();
                return value;
            }
            catch (Exception)
            {
                Notice = "Не удалось прочитать настройки. Открыты значения по умолчанию.";
                return new Settings();
            }
        }

        public void Save(Settings value)
        {
            string folder = Path.GetDirectoryName(path);
            Directory.CreateDirectory(folder);
            string temp = Path.Combine(folder, ".settings-" + Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                File.WriteAllText(temp, new JavaScriptSerializer().Serialize(value), new UTF8Encoding(false));
                if (File.Exists(path)) File.Replace(temp, path, null, true);
                else File.Move(temp, path);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }
    }
}
