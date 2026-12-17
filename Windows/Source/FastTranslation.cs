using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace Repla
{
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
