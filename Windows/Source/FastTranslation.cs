using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace Repla
{
    // For clear language pairs we can ask for text from the very first token.
    // Mixed scripts, ambiguous phrases and other languages still use model detection.
    internal sealed class DirectTranslation
    {
        private static readonly Regex Russian = new Regex(
            @"\b(?:как|что|где|почему|сегодня|тебя|тебе|ты|твой|твои|меня|привет|приветик|спасибо|давай|очень|можешь|хочу|сейчас|пожалуйста|прости|хорошо|скучаю|завтра|будешь|дела|нравится|люблю|когда|просто|было|будет|есть|уже|конечно|пока|хочешь|классно|увидеть|доброе|утро|вечер|спокойной)\b",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static readonly Regex English = new Regex(
            @"\b(?:you|your|my|how|what|hello|hey|hi|thanks|thank|sorry|please|today|tonight|tomorrow|where|why|doing|have|this|that|just|really|about|would|could|should|love|want|know|think|miss|wish|good|morning|night|pretty|nice|like|happy|beautiful|ready|feel|the|with|when|who|there|don['’]t|i['’]m)\b",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        public readonly Language Source, Target;

        private DirectTranslation(Language source, Language target)
        {
            Source = source;
            Target = target;
        }

        internal static DirectTranslation For(TranslationInput input)
        {
            if (!input.Options.FastTranslation) return null;
            var source = input.Source;
            if (source == Language.Detect)
            {
                if (input.Message.Length > 1200) return null;
                bool ru = false, en = false;
                foreach (char ch in input.Message)
                {
                    if (!Char.IsLetter(ch)) continue;
                    if ((ch >= 'А' && ch <= 'я') || ch == 'ё' || ch == 'Ё') ru = true;
                    else if ((ch >= 'A' && ch <= 'Z') || (ch >= 'a' && ch <= 'z')) en = true;
                    else return null;
                    if (ru && en) return null;
                }
                if (ru && Russian.IsMatch(input.Message)) source = Language.Get("ru");
                else if (en && English.IsMatch(input.Message)) source = Language.Get("en");
                else return null;
            }
            var target = input.Target == Language.Pair
                ? Language.Get(source.Id.StartsWith("en", StringComparison.Ordinal) ? "ru" : "en-US") : input.Target;
            return new DirectTranslation(source, target);
        }
    }

    // UI-thread only. Keep a bounded set of completed short messages in RAM.
    // Word edits must never mutate the original answer in this cache.
    internal sealed class RecentTranslations
    {
        private sealed class Entry
        {
            public string Message, Context, Model, Rules;
            public Language Source, Target;
            public bool Clean, Fast;
            public int Style;
            public TranslationResult Answer;

            public bool Matches(TranslationInput input)
            {
                return Message == input.Message && Context == input.Context && Source == input.Source && Target == input.Target
                    && Model == input.Options.Model && Rules == input.Options.CustomRules && Style == input.Options.Style
                    && Clean == input.Options.NoDashes && Fast == input.Options.FastTranslation;
            }
        }
        private readonly List<Entry> items = new List<Entry>();

        public void Clear() { items.Clear(); }

        public TranslationResult Get(TranslationInput input)
        {
            if (input.Previous != null) return null;
            int index = items.FindIndex(x => x.Matches(input));
            if (index < 0) return null;
            var entry = items[index];
            items.RemoveAt(index);
            items.Insert(0, entry);
            return entry.Answer.Copy();
        }

        public void Remember(TranslationInput input, TranslationResult answer)
        {
            if (input.Previous != null) return;
            items.RemoveAll(x => x.Matches(input));
            if (input.Message.Length + (input.Context ?? "").Length + answer.Text.Length > 12000) return;
            items.Insert(0, new Entry {
                Message = input.Message, Context = input.Context, Source = input.Source, Target = input.Target,
                Model = input.Options.Model, Rules = input.Options.CustomRules, Style = input.Options.Style,
                Clean = input.Options.NoDashes, Fast = input.Options.FastTranslation, Answer = answer.Copy()
            });
            if (items.Count > 40) items.RemoveAt(40);
        }
    }
}
