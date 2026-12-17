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
        public string KeyCipher { get; set; }
        public string CustomRules { get; set; }
        public int Style { get; set; }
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
            Model = "gpt-5.4-mini";
            KeyCipher = "";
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
            if (!OpenAIClient.ValidModel(Model)) Model = "gpt-5.4-mini";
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
        private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("Repla/OpenAI/Windows/v1");
        public string Notice { get; private set; }

        public SettingsStore(string root) { path = Path.Combine(root, "settings.json"); }

        public static string DefaultFolder
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Repla"); }
        }

        public Settings Load()
        {
            Notice = "";
            if (!File.Exists(path)) return new Settings();
            try
            {
                var value = new JavaScriptSerializer().Deserialize<Settings>(File.ReadAllText(path, Encoding.UTF8));
                if (value == null) throw new FormatException();
                value.Normalize();
                return value;
            }
            catch (Exception)
            {
                Notice = "Не удалось прочитать настройки. Открыты значения по умолчанию.";
                return new Settings();
            }
        }

        public string Unlock(Settings value)
        {
            if (String.IsNullOrEmpty(value.KeyCipher)) return "";
            try
            {
                var bytes = ProtectedData.Unprotect(Convert.FromBase64String(value.KeyCipher), Entropy, DataProtectionScope.CurrentUser);
                try { return Encoding.UTF8.GetString(bytes); }
                finally { Array.Clear(bytes, 0, bytes.Length); }
            }
            catch (Exception)
            {
                Notice = "Windows не смогла прочитать сохранённый ключ. Введите его снова.";
                return "";
            }
        }

        public static string Protect(string key)
        {
            if (String.IsNullOrWhiteSpace(key)) return "";
            var bytes = Encoding.UTF8.GetBytes(key.Trim());
            try { return Convert.ToBase64String(ProtectedData.Protect(bytes, Entropy, DataProtectionScope.CurrentUser)); }
            finally { Array.Clear(bytes, 0, bytes.Length); }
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
