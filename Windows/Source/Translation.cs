using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace Repla
{
    internal sealed class Language
    {
        public readonly string Id;
        public readonly string Title;
        public readonly string Prompt;

        public Language(string id, string title, string prompt)
        {
            Id = id;
            Title = title;
            Prompt = prompt;
        }

        public override string ToString() { return Title; }

        public static readonly Language Detect = new Language("auto", "Автоопределение (RU / EN)", "detect from the message");
        public static readonly Language Pair = new Language("pair", "Авто · EN / RU", "automatic Russian / US English pair");
        public static readonly Language[] Known = {
            new Language("en-US", "Английский", "American English"),
            new Language("ru", "Русский", "Russian"),
            new Language("en-GB", "Английский (UK)", "British English"),
            new Language("de", "Немецкий", "German"), new Language("fr", "Французский", "French"),
            new Language("es", "Испанский", "Spanish"), new Language("it", "Итальянский", "Italian"),
            new Language("pt-BR", "Португальский (BR)", "Brazilian Portuguese"), new Language("pl", "Польский", "Polish"),
            new Language("uk", "Украинский", "Ukrainian"), new Language("tr", "Турецкий", "Turkish"),
            new Language("ko", "Корейский", "Korean"), new Language("ja", "Японский", "Japanese"),
            new Language("zh", "Китайский", "Simplified Chinese")
        };

        public static Language Get(string id)
        {
            if (id == "auto") return Detect;
            if (id == "pair") return Pair;
            if (String.Equals(id, "en", StringComparison.OrdinalIgnoreCase)) return Known[0];
            return Known.FirstOrDefault(x => String.Equals(x.Id, id, StringComparison.OrdinalIgnoreCase));
        }

        public static string Display(string code)
        {
            var language = Get(code);
            return language == null ? code : language.Title;
        }
    }

    internal static class TranslationStyle
    {
        public static readonly string[] Names = { "Обычный", "Разговорный", "На «вы»", "Со строчной" };
    }

    internal static class Punctuation
    {
        private const string Dash = @"[\u2012-\u2015]";
        private static readonly Regex WebAddress = new Regex(@"(?:https?://|www\.)[^\s<>]+", RegexOptions.IgnoreCase);

        public static string Clean(string text)
        {
            // Operate on prose outside URLs. Percent-encoding a typographical dash preserves its URL.
            var result = new StringBuilder();
            int start = 0;
            foreach (Match url in WebAddress.Matches(text))
            {
                result.Append(CleanProse(text.Substring(start, url.Index - start)));
                result.Append(Regex.Replace(url.Value, Dash, x => Uri.EscapeDataString(x.Value)));
                start = url.Index + url.Length;
            }
            result.Append(CleanProse(text.Substring(start)));
            return result.ToString();
        }

        private static string CleanProse(string text)
        {
            if (!Regex.IsMatch(text, Dash + @"|[ \t]-{1,2}[ \t]|(?<=\w)--(?=\w)")) return text;
            text = Regex.Replace(text, @"(?<=\d)[ \t]*" + Dash + @"[ \t]*(?=\d)", "-");
            text = Regex.Replace(text, @"(?<!\S)" + Dash + @"(?=\d)", "-");
            string mark = "(?:" + Dash + @"+|(?<=[ \t])-{1,2}(?=[ \t])|(?<=\w)--(?=\w))";
            text = Regex.Replace(text, @"(?m)^([ \t]*)" + mark + @"[ \t]*", "$1");
            text = Regex.Replace(text, @"[ \t]*" + mark + @"[ \t]*(?=[,.:;!?…)\]}]|\r?$)", "", RegexOptions.Multiline);
            text = Regex.Replace(text, @"(?<=[,.!?;:…])[ \t]*" + mark + @"[ \t]*", " ");
            return Regex.Replace(text, @"[ \t]*" + mark + @"[ \t]*", ", ");
        }
    }

    internal sealed class TranslationInput
    {
        public string Message, Context, Previous;
        public Language Source, Target;
        public Settings Options;
    }

    internal sealed class TranslationResult
    {
        public string Text, Source, Target;
        public TranslationResult Copy() { return (TranslationResult)MemberwiseClone(); }
    }

}
