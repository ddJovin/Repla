"""Repla local worker. Only stdin/stdout connect it to the editor."""
import base64, json, os, re, sys, traceback
from pathlib import Path
from functools import lru_cache

ROOT=Path(__file__).resolve().parents[1]
def metadata(path):
    return json.loads((path/"metadata.json").read_text(encoding="utf-8-sig"))

@lru_cache(maxsize=3)
def load(a,b):
    import ctranslate2 as ct
    import sentencepiece as sp
    folder=ROOT/"models"/(a+"_"+b)
    info=metadata(folder)
    processor=sp.SentencePieceProcessor(model_proto=(folder/"sentencepiece.model").read_bytes())
    model=ct.Translator(str(folder/"model"),device="cpu",compute_type="default",
                        inter_threads=1,intra_threads=max(1,min(4,(os.cpu_count() or 2)//2)))
    return processor,model,info.get("target_prefix") or ""

def translate(text,a,b,n=1,fast=True):
    if a==b or not any(c.isalpha() for c in text):return [text]
    if "en" not in (a,b):return translate(translate(text,a,"en",1,fast)[0],"en",b,n,fast)
    tokenizer,model,prefix=load(a,b)
    pieces=tokenizer.encode(text,out_type=str)
    if len(pieces)>230:
        pivot=text.rfind(" ",len(text)//4,len(text)*3//4)
        if pivot<0:pivot=len(text)//2
        return [translate(text[:pivot],a,b,1,fast)[0]+" "+translate(text[pivot:],a,b,1,fast)[0]]
    out=model.translate_batch([pieces],target_prefix=[[prefix]] if prefix else None,
        beam_size=max(n,2 if fast else 5),num_hypotheses=n,replace_unknowns=True,
        max_input_length=0,max_decoding_length=min(600,max(56,len(pieces)*3+15)))[0]
    values=[]
    for hyp in out.hypotheses:
        if prefix and hyp and hyp[0]==prefix:hyp=hyp[1:]
        value="".join(hyp).replace("▁"," ").strip()
        if value and value not in values:values.append(value)
    if not values:raise ValueError("empty")
    return values

protected=re.compile(r"(https?://\S+|www\.\S+|[\w.+-]+@[\w.-]+\.\w+|@\w+|[\U0001f000-\U0001faff\u2600-\u27bf\u200d\ufe0f]+|[\r\n]+)",re.I)
def split(text):
    for i,part in enumerate(protected.split(text)):
        if i%2:
            yield False,part
            continue
        for line in re.split(r"(?<=[.!?…])(?=\s)",part):
            while line:
                end=len(line)
                if end>420:end=line.rfind(" ",170,420)
                if end<1:end=400
                raw,line=line[:end],line[end:]
                if not any(c.isalpha() for c in raw):
                    yield False,raw
                    continue
                yield False,raw[:len(raw)-len(raw.lstrip())]
                yield True,raw.strip()
                yield False,raw[len(raw.rstrip()):]

def direction(q):
    a=q["src"].split("-")[0]
    text=protected.sub("",q["message"])
    if a=="auto":
        ru=len(re.findall("[а-яё]",text,re.I))
        en=len(re.findall("[a-z]",text,re.I))
        a="ru" if ru>=en else "en"
    b=q["dst"].split("-")[0]
    if b=="pair": b="ru" if a=="en" else "en"
    return a,b

def customize(text,q):
    if q.get("style")==3:text=text.lower()
    for line in (q.get("rules") or "").splitlines():
        key,sep,val=line.partition("=")
        if sep and key.strip() and val.strip():
            text=re.sub(r"(?<!\w)"+re.escape(key.strip())+r"(?!\w)",lambda _:val.strip(),text,flags=re.I)
    return text

def ranked(values,q):
    context=set(re.findall(r"\w{4,}",(q.get("context") or "").casefold()))
    style=q.get("style")
    def score(p):
        i,text=p
        common=context.intersection(re.findall(r"\w{4,}",text.casefold()))
        bonus=1.5*min(3,len(common))
        if style==1 and re.search(r"\b(?:ты|тебе|тебя|твой|тебя|привет|hey)\b|['’](?:re|m|ll|t|ve)\b",text,re.I):bonus+=2
        if style==2 and re.search(r"\b(?:вы|вам|вас|ваш|здравствуйте|please|would|could)\b",text,re.I):bonus+=3
        return i-bonus
    return [v for i,v in sorted(enumerate(values),key=score)]

def variants(q,a,b):
    prev=q.get("previous")
    n=6 if prev else (4 if q.get("context") or q.get("style") in (1,2) else 1)
    result=[""]
    for translatable,part in split(q["message"]):
        if not part:continue
        if translatable:
            opts=ranked(translate(part,a,b,n,q.get("fast",True)),q)
            result=[result[min(i,len(result)-1)]+customize(opts[min(i,len(opts)-1)],q) for i in range(max(len(result),len(opts)))]
            yield result[0]
        else:result=[r+part for r in result]
    yield next((r for r in result if r!=prev),result[0])

def choices(q,a,b):
    word=q["selected"]
    before,after=q["before"],q["after"]
    found=[]
    def add(candidate):
        x=candidate.strip()
        if word[:1].isupper():x=x[:1].upper()+x[1:]
        if (x and len(x)<=100 and x.casefold()!=word.casefold() and x.casefold() not in [s.casefold() for s in found]
          and not re.search(r"[\n\r.!?,;:]",x) and len(x.split())<=len(word.split())+3):
            found.append(x)
    if len(q["message"])<380 and not protected.search(q["message"]):
        for v in ranked(translate(q["message"],a,b,9),q):
            v=customize(v,q)
            if v.startswith(before) and v.endswith(after) and len(v)>len(before)+len(after):
                add(v[len(before):len(v)-len(after)])
    if len(found)<4 and a!=b and len(word)<100:
        back=translate(word,b,a,1)[0]
        for x in translate(back,a,b,7):add(x)
    return found[:5]

def send(obj):
    print(base64.b64encode(json.dumps(obj,ensure_ascii=False).encode()).decode(),flush=True)
def serve():
    for line in sys.stdin.buffer:
        try:
            q=json.loads(base64.b64decode(line))
            a,b=direction(q)
            if "selected" in q:
                send(dict(choices=choices(q,a,b)))
                continue
            published=-121
            stopped=False
            for value in variants(q,a,b):
                if len(q["message"])>420 and len(value)>published+120:
                    published=len(value)
                    send(dict(partial=value))
                    if sys.stdin.buffer.readline().strip()!=b"next":
                        stopped=True
                        break
            if not stopped:send(dict(text=value,src=a,dst=b))
        except Exception:
            send(dict(error="Ошибка локального перевода. Проверьте модели через Install.cmd."))
if __name__=="__main__":
    if "--check" in sys.argv:
        for folder in (ROOT/"models").iterdir():
            if folder.is_dir() and "_" in folder.name and not folder.name.startswith("."):
                a,b=folder.name.split("_")
                result=translate("Hello, how are you?" if a=="en" else "Как у тебя дела?",a,b,2)
                if not result[0]:raise RuntimeError("empty test translation")
                print(folder.name,"OK",ascii(result[0]))
    else:
        try:
            load("ru","en")
            load("en","ru")
        except Exception:
            pass  # An explicit request will report a failed direction.
        serve()

