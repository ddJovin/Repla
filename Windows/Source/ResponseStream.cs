using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Repla
{
    internal sealed partial class OpenAIClient
    {
        private static async Task<TranslationResult> ReadStream(Stream stream, bool clean, Action<string> preview, CancellationToken token, DirectTranslation direct)
        {
            var value = new TranslationFragment(direct != null);
            var throttle = Stopwatch.StartNew();
            bool published = false;
            var data = new StringBuilder();
            using (var reader = new StreamReader(stream, Encoding.UTF8, true, 4096, true))
            {
                while (true)
                {
                    token.ThrowIfCancellationRequested();
                    string line = await reader.ReadLineAsync().ConfigureAwait(false);
                    if (line != null && line.Length > 0)
                    {
                        if (line.StartsWith("data:", StringComparison.Ordinal))
                        {
                            if (data.Length > 0) data.Append('\n');
                            data.Append(line.Substring(5).TrimStart(' '));
                            if (data.Length > 4000000) throw new ApplicationException("Ответ модели слишком большой.");
                        }
                        continue;
                    }
                    if (data.Length > 0)
                    {
                        string payload = data.ToString();
                        data.Clear();
                        if (payload == "[DONE]") break;
                        var item = Object(payload);
                        string type = Field(item, "type") as string;
                        if (type == "response.output_text.delta")
                        {
                            bool added = value.Append(Field(item, "delta") as string);
                            if (added && (!published || value.Length <= 120 || throttle.ElapsedMilliseconds >= 30))
                            {
                                string partial = value.Preview();
                                if (partial.Length > 0)
                                {
                                    preview(clean ? Punctuation.Clean(partial) : partial);
                                    published = true;
                                    throttle.Restart();
                                }
                            }
                        }
                        else if (type == "response.completed")
                            return ParseTranslation(Field(item, "response") as System.Collections.Generic.Dictionary<string, object>, clean, direct);
                        else if (type == "response.failed" || type == "error" || type == "response.incomplete")
                            throw new ApplicationException("OpenAI прервал перевод. Повторите запрос или измените текст.");
                    }
                    if (line == null) break;
                }
            }
            throw new ApplicationException("Соединение прервалось до окончания перевода. Повторите запрос.");
        }
    }

    // Decode only the translation string. JSON punctuation and half-written escape sequences
    // must never appear in the editor, even when a network chunk ends inside a Unicode escape.
    internal sealed class TranslationFragment
    {
        private static readonly Regex FieldName = new Regex(@"(?:\{|,)\s*""translation""\s*:\s*""");
        private readonly StringBuilder head = new StringBuilder();
        private readonly StringBuilder text = new StringBuilder();
        private bool started, escaped, finished;
        private int digits, code;
        private readonly bool plain;

        public TranslationFragment(bool plain = false) { this.plain = plain; }
        public int Length { get { return text.Length; } }

        public bool Append(string delta)
        {
            if (finished || String.IsNullOrEmpty(delta)) return false;
            if (plain)
            {
                text.Append(delta);
                if (text.Length > 4000000) throw new ApplicationException("Ответ модели слишком большой.");
                return true;
            }
            if (!started)
            {
                head.Append(delta);
                var header = head.ToString();
                var match = FieldName.Match(header);
                if (!match.Success)
                {
                    if (head.Length > 4096) finished = true;
                    return false;
                }
                started = true;
                delta = header.Substring(match.Index + match.Length);
                head.Clear();
            }
            int before = text.Length;
            foreach (char ch in delta)
            {
                if (digits > 0)
                {
                    int hex;
                    if (!Int32.TryParse(ch.ToString(), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out hex))
                    { finished = true; break; }
                    code = code * 16 + hex;
                    if (--digits == 0) text.Append((char)code);
                }
                else if (escaped)
                {
                    escaped = false;
                    switch (ch)
                    {
                        case 'u': code = 0; digits = 4; break;
                        case 'n': text.Append('\n'); break;
                        case 'r': text.Append('\r'); break;
                        case 't': text.Append('\t'); break;
                        case 'b': text.Append('\b'); break;
                        case 'f': text.Append('\f'); break;
                        default: text.Append(ch); break;
                    }
                }
                else if (ch == '\\') escaped = true;
                else if (ch == '"') { finished = true; break; }
                else text.Append(ch);
            }
            return text.Length != before;
        }

        public string Preview()
        {
            int length = text.Length;
            if (length > 0 && Char.IsHighSurrogate(text[length - 1])) length--;
            return text.ToString(0, length);
        }
    }
}
