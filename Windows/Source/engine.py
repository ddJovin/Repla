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

# Source glossary. Longest match wins, and values never go back to the model.
@lru_cache(maxsize=8)
def glossary(rules):
    table={}
    for line in rules.splitlines():
        key,sep,val=line.partition("=")
        if sep and key.strip() and val.strip():
            table[key.strip().lower()]=val.strip()
    if not table:return None,table
    keys=sorted(table,key=len,reverse=True)
    return re.compile(r"(?<!\w)(?:"+"|".join(map(re.escape,keys))+r")(?!\w)",re.I),table

def chunks(text,rules):
    def gap(raw,follows):
        if follows:
            punct=re.match(r"[^\w]*",raw).group()
            yield False,punct
            raw=raw[len(punct):]
        yield from split(raw)
    pattern,table=glossary(rules)
    for i,block in enumerate(protected.split(text)):
        if i%2:
            yield False,block
            continue
        pos=0
        if pattern:
            for m in pattern.finditer(block):
                yield from gap(block[pos:m.start()],pos)
                yield False,table.get(m.group().lower(),m.group())
                pos=m.end()
        yield from gap(block[pos:],pos)

def ranked(values,q):
    context=set(re.findall(r"\w{4,}",(q.get("context") or "").casefold()))
    def score(p):
        i,text=p
        common=context.intersection(re.findall(r"\w{4,}",text.casefold()))
        chat=bool(re.search(r"\b(?:ты|тебе|тебя|твой|привет|hey)\b|['’](?:re|m|ll|t|ve)\b",text,re.I))
        return i-1.25*min(3,len(common))-1.4*chat
    return [v for i,v in sorted(enumerate(values),key=score)]

MEDIA=r"(?:videos?|clips?|photos?|pictures?|pics?|shots?|footage|content|outfits?|dresses?|tops?|swimsuits?)"
INTIMATE=r"(?:откровенн\w*|откровен|откровенна|откровенны|откровеннее)"
def match_case(old,new):
    return new[:1].upper()+new[1:] if old[:1].isupper() else new

def conversational(text,source,a,b,context=""):
    if b!="en" or a==b:return text
    if a=="ru" and re.search(r"\bя\s+(?:так много\s+)?(?:за (?:них|него|неё|нее|это)\s+)?беру\b",source,re.I):
        text=re.sub(r"\bI (?:pay|take)(?= (?:so much|that much|a lot|this much) for (?:them|it)\b)","I charge",text)
    if a=="ru" and re.search(r"\b"+INTIMATE+r"\b",source,re.I):
        # Restrict the adjective to its noun, not e.g. a candid conversation on video.
        def adj(m):
            left=text[:m.start()].lower()
            right=text[m.end():].lower()
            if (re.search(r"\b"+MEDIA+r"\s+(?:is|are|was|were|look|looks|seem|seems)\s+(?:(?:a lot|much|more|less|really|too|very|pretty|so|quite|a bit)\s+)*$",left)
                or re.match(r"\s+"+MEDIA+r"\b",right)
                or (re.search(r"\b(?:they|it|these|those)\s+(?:are|is|were|was)\s+(?:more |too )?$",left)
                    and re.search(r"\b(?:видео|фото|ролик\w*|снимк\w*|"+MEDIA+r")\b",context[-300:],re.I))):
                return match_case(m.group(),"revealing")
            return m.group()
        text=re.sub(r"\b(?:frank|candid|outspoken|open|explicit)\b",adj,text,flags=re.I)
    for old,new in [("I am","I'm"),("what is","what's"),("who is","who's"),("how is","how's"),("I have been","I've been"),("I will","I'll"),
                    ("you are","you're"),("we are","we're"),("they are","they're"),
                    ("it is","it's"),("that is","that's"),("do not","don't"),
                    ("does not","doesn't"),("did not","didn't"),("cannot","can't"),
                    ("will not","won't"),("would not","wouldn't"),("could not","couldn't")]:
        # Avoid dangling contractions in short answers ("yes, I am").
        tail=r"(?=\s+\w)" if old.endswith((" am"," are"," is"," will")) else ""
        text=re.sub(r"\b"+old+r"\b"+tail,lambda m:match_case(m.group(),new),text,flags=re.I)
    return text

def variants(q,a,b):
    prev=q.get("previous")
    fast=q.get("fast",True)
    n=6 if prev else (3 if fast else 5)
    result=[""]
    for translatable,part in chunks(q["message"],q.get("rules") or ""):
        if not part:continue
        if translatable:
            opts=ranked(translate(part,a,b,n,fast),q)
            opts=[conversational(x,part,a,b,q.get("context") or "") for x in opts]
            result=[result[min(i,len(result)-1)]+opts[min(i,len(opts)-1)] for i in range(max(len(result),len(opts)))]
            yield result[0]
        else:result=[r+part for r in result]
    yield next((r for r in result if r!=prev),result[0])

def choices(q,a,b):
    from difflib import SequenceMatcher
    word=q["selected"]
    left,right=q["before"],q["after"]
    # Align the selected sentence, including manual edits elsewhere.
    sep=r'(?<=[.!?…])\s+|[\r\n]+'
    before=re.split(sep,left)[-1]
    after=re.split(sep,right,maxsplit=1)[0]
    src=re.split(sep,q["message"])
    index=len(re.findall(sep,left))
    if index>=len(src) or len(src[index])>420 or a==b:return []
    source=src[index]
    _,fixed=glossary(q.get("rules") or "")
    if any(word.casefold()==s.casefold() for s in fixed.values()):return []
    found=[]
    def add(x):
        x=match_case(word,x.strip())
        if (x and len(x)<=80 and x.casefold()!=word.casefold() and x.casefold() not in [s.casefold() for s in found]
            and not re.search(r"[\n\r.!?,;:]",x) and len(x.split())<=len(word.split())+2):
            found.append(x)
    w=word.lower()
    def ordered():
        # Conditional probability of each complete edited sentence, given the
        # source. Context on both sides also contributes to the target score.
        if any(k in source.lower() for k in fixed):return found[:5]
        if len(found)<2 or "en" not in (a,b) or len(before)+len(after)>500:return found[:5]
        try:
            tokenizer,model,prefix=load(a,b)
            inputs=tokenizer.encode(source,out_type=str)
            targets=[([prefix] if prefix else [])+tokenizer.encode(before+x+after,out_type=str) for x in found]
            results=model.score_batch([inputs]*len(found),targets,max_batch_size=4)
            scores=[sum(r.log_probs)/max(1,len(r.log_probs)) for r in results]
            if len(scores)==len(found):
                return [found[i] for i in sorted(range(len(found)),key=lambda i:-scores[i])[:5]]
        except (ValueError,RuntimeError,AttributeError,ImportError,OSError):
            pass
        return found[:5]
    if b=="en" and w in ("are","is","was","were","am"):
        if re.match(r"\s+(?:much |a lot |even )?(?:more|less|very|really|quite|too|so|pretty|revealing|candid|beautiful|nice|happy|cute|good|great|hot|sweet|funny)\b",after,re.I):
            for x in (["seems","looks"] if w=="is" else ["seemed","looked"] if w in ("was","were") else ["seem","look"]):add(x)
        return ordered()
    if b=="en" and w in ("frank","candid","revealing","explicit") and re.search(r"\b"+MEDIA+r"\b",before[-70:]+after[:40],re.I):
        for x in ("revealing","suggestive","explicit"):add(x)
    # Only use hypotheses from the full source sentence. Never translate a lone
    # target word back into the source language to generate guesses.
    tokens=lambda s:re.findall(r"\w+(?:['’-]\w+)*|[^\w\s]",s)
    L,W,R=map(tokens,(before,word,after))
    ref=L+W+R
    if not W:return found
    # Do not send protected phrases to either the translation or scoring path.
    if any(k in source.lower() for k in fixed):return found[:5]
    if not protected.search(source):
        for sentence in ranked(translate(source,a,b,10,False),q):
            alt=tokens(conversational(sentence,source,a,b,q.get("context") or ""))
            matcher=SequenceMatcher(None,[s.lower() for s in ref],[s.lower() for s in alt],autojunk=False)
            for op,i,j,k,l in matcher.get_opcodes():
                if op!="replace" or i!=len(L) or j!=i+len(W):continue
                if L and (not k or alt[k-1].lower()!=L[-1].lower()):continue
                if R and (l>=len(alt) or alt[l].lower()!=R[0].lower()):continue
                if not L and k or not R and l!=len(alt):continue
                if all(t[0].isalpha() for t in alt[k:l]):add(" ".join(alt[k:l]))
    return ordered()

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

