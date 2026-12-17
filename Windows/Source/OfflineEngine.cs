using System;
using System.IO;
using System.Linq;
using System.Diagnostics;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Collections.Generic;

namespace Repla
{
    internal sealed class OfflineEngine : IDisposable
    {
        static readonly string Root = AppDomain.CurrentDomain.BaseDirectory;
        readonly SemaphoreSlim queue = new SemaphoreSlim(1);
        readonly object sync = new object();
        Process process;
        bool closed;
        public OfflineEngine()
        {
            Task.Run(delegate { try { Start(); } catch { /* Report on first request. */ } });
        }
        public static IEnumerable<Language> Languages()
        {
            return Language.Known.Where(x => {
                string code = x.Id.Split('-')[0];
                return x.Id != "en-GB" && (code == "en" || code == "ru" ||
                    (Directory.Exists(Path.Combine(Root,"models",code+"_en")) && Directory.Exists(Path.Combine(Root,"models","en_"+code))));
            });
        }
        public sealed class Suggestion
        {
            public string text {get;set;}
            public string lead {get;set;}
            public string tail {get;set;}
            public bool phrase {get;set;}
        }
        public class Reply
        {
            public string text {get;set;}
            public string src {get;set;}
            public string dst {get;set;}
            public string error {get;set;}
            public Suggestion[] choices {get;set;}
            public string partial {get;set;}
        }

        Process Start()
        {
            lock(sync)
            {
                if (closed) throw new OperationCanceledException();
                if (process != null && !process.HasExited) return process;
                if (process != null) process.Dispose();
                var info = new ProcessStartInfo(Path.Combine(Root,"runtime","python.exe"), "-I -u Source\\engine.py")
                {
                    WorkingDirectory=Root, UseShellExecute=false, CreateNoWindow=true,
                    RedirectStandardInput=true, RedirectStandardOutput=true
                };
                process = Process.Start(info);
                return process;
            }
        }
        void Stop()
        {
            lock(sync)
            {
                if (process == null) return;
                try { if (!process.HasExited) process.Kill(); } catch {}
                process.Dispose();
                process=null;
            }
        }
        async Task<Reply> Ask(object data, CancellationToken token, Action<string> preview)
        {
            await queue.WaitAsync(token).ConfigureAwait(false);
            try
            {
                return await Task.Run(async delegate {
                    token.ThrowIfCancellationRequested();
                    var json = new JavaScriptSerializer {MaxJsonLength=8000000};
                    var p = Start();
                    string encoded = Convert.ToBase64String(Encoding.UTF8.GetBytes(json.Serialize(data)));
                    p.StandardInput.WriteLine(encoded);
                    p.StandardInput.Flush();
                    while (true)
                    {
                        var read = p.StandardOutput.ReadLineAsync();
                        using (var limit = new CancellationTokenSource())
                        {
                            if (await Task.WhenAny(read,Task.Delay(90000,limit.Token)).ConfigureAwait(false) != read)
                            {
                                Stop();
                                throw new ApplicationException("Модель не ответила. Повторите перевод.");
                            }
                            limit.Cancel();
                        }
                        var line = await read.ConfigureAwait(false);
                        if (line == null) throw new IOException();
                        var answer = json.Deserialize<Reply>(Encoding.UTF8.GetString(Convert.FromBase64String(line)));
                        if (answer.error != null) throw new ApplicationException(answer.error);
                        if (answer.partial == null) {token.ThrowIfCancellationRequested(); return answer;}
                        if (!token.IsCancellationRequested && preview != null) preview(answer.partial);
                        bool stop = token.IsCancellationRequested;
                        p.StandardInput.WriteLine(stop ? "stop" : "next");
                        p.StandardInput.Flush();
                        if (stop) token.ThrowIfCancellationRequested();
                    }
                }).ConfigureAwait(false);
            }
            catch (OperationCanceledException) {throw;}
            catch (ApplicationException) {throw;}
            catch (Exception) {Stop();throw new ApplicationException("Не запустилась локальная модель. Выполните Install.cmd.");}
            finally {queue.Release();}
        }
        public async Task<TranslationResult> Translate(TranslationInput input,CancellationToken token,Action<string> preview)
        {
            bool clean=input.Options.NoDashes;
            var reply=await Ask(new {message=input.Message,src=input.Source.Id,dst=input.Target.Id,
                context=input.Context,style=input.Options.Style,fast=input.Options.FastTranslation,
                rules=input.Options.CustomRules,previous=input.Previous},token,
                delegate(string text){if(preview!=null)preview(clean?Punctuation.Clean(text):text);}).ConfigureAwait(false);
            if(String.IsNullOrWhiteSpace(reply.text)) throw new ApplicationException("Не удалось перевести текст.");
            return new TranslationResult {Text=clean?Punctuation.Clean(reply.text):reply.text, Source=reply.src,Target=reply.dst};
        }
        public async Task<Suggestion[]> Alternatives(TranslationInput input,TranslationResult result,WordSpan span,CancellationToken token)
        {
            var reply=await Ask(new {message=input.Message,src=result.Source,dst=result.Target,selected=span.Word,
                before=span.Before,after=span.After,context=input.Context,style=input.Options.Style,rules=input.Options.CustomRules},token,null).ConfigureAwait(false);
            var resultOptions = new List<Suggestion>();
            foreach (var item in reply.choices ?? new Suggestion[0]) {
                if (item == null || item.lead == null || item.tail == null || String.IsNullOrWhiteSpace(item.text)) continue;
                if (!span.Before.EndsWith(item.lead,StringComparison.Ordinal) ||
                    !span.After.StartsWith(item.tail,StringComparison.Ordinal)) continue;
                if (input.Options.NoDashes) item.text = Punctuation.Clean(item.text);
                if (!String.IsNullOrWhiteSpace(item.text) && item.text != item.lead + span.Word + item.tail)
                    resultOptions.Add(item);
            }
            return resultOptions.ToArray();
        }
        public static string Explain(Exception e)
        {
            return e is ApplicationException ? e.Message : "Действие не удалось. Повторите попытку.";
        }
        public void Dispose() {lock(sync){closed=true;Stop();}}
    }
}
