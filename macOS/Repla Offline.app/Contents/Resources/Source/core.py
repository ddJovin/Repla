import re,json,os
from pathlib import Path
import engine
from collections import OrderedDict
BASE=Path.home()/"Library"/"Application Support"/"Repla Offline"
engine.ROOT=BASE
DEFAULT=dict(modern=False,dark=False,copy=True,dashes=True,fast=True,double=True,style=0,rules="",src="auto",dst="pair",openkey="T",replacekey="Return")
LANG=dict(en="Английский",ru="Русский",de="Немецкий",fr="Французский",es="Испанский",it="Итальянский",pt="Португальский",pl="Польский",uk="Украинский",tr="Турецкий",ko="Корейский",ja="Японский",zh="Китайский")
def prefs():
    try:return DEFAULT|json.loads((BASE/"settings.json").read_text())
    except (OSError,ValueError):return DEFAULT.copy()
def save(p):
    BASE.mkdir(parents=True,exist_ok=True)
    file=BASE/"settings.tmp"
    file.write_text(json.dumps(p,ensure_ascii=False))
    os.replace(file,BASE/"settings.json")
def language_codes():
    return [k for k in LANG if k in ("en","ru") or all((BASE/"models"/pair/"model"/"model.bin").exists() for pair in ("en_"+k,k+"_en"))]
def clean(text,on):
    if not on:return text
    parts=engine.protected.split(text)
    for i in range(0,len(parts),2):
        t=re.sub(r"(?<=\d) *[‒–—―] *(?=\d)","-",parts[i])
        t=re.sub(r"(?<!\S)[‒–—―](?=\d)","-",t)
        t=re.sub(r"^[‒–—―]+ *","",t)
        t=re.sub(r" *(?:[‒–—―]+|(?<= )--?(?= )) *(?=[,.:;!?…]|$)","",t)
        parts[i]=re.sub(r" *(?:[‒–—―]+|(?<= )--?(?= )) *",", ",t)
    return "".join(parts)
def units(text):return len(text.encode("utf-16-le"))//2
def index(text,unit):return len(text.encode("utf-16-le")[:2*unit].decode("utf-16-le","ignore"))
MARKS=("?","!",".",",","…","?!",":",";")
def is_mark(text):return bool(re.fullmatch(r"[.?!,…:;。！？、，：；]+",text))
def pick(text,start,length):
    pos=index(text,start)
    if length:
        end=index(text,start+length)
        if end-pos<=100 and text[pos:end].strip():return pos,end
        return
    for m in re.finditer(r"[.]{3}|[?!]+|[.,…:;。！？、，：；]|[^\W_]+(?:['’‑-][^\W_]+)*",text):
        if m.start()<=pos<m.end():return m.span()
class Recent:
    def __init__(self):self.entries=OrderedDict()
    def get(self,q):
        return self.entries.get(json.dumps(q,sort_keys=True))
    def put(self,q,text):
        if len(q["message"])+len(text)>12000:return
        key=json.dumps(q,sort_keys=True)
        self.entries[key]=text
        self.entries.move_to_end(key)
        if len(self.entries)>40:self.entries.popitem(last=False)
class Gesture:
    def __init__(self):self.last=None
    def tap(self,pid,now,seq):
        prev=self.last
        if prev and prev[0]==pid and 0<now-prev[1]<=0.67:
            self.last=None
            return prev[2]
        self.last=pid,now,seq
def render(q,stale,partial):
    a,b=engine.direction(q)
    last=0
    for value in engine.variants(q,a,b):
        if stale():return None
        if len(q["message"])>420 and len(value)>=last+100:
            partial(clean(value,q["dashes"]))
            last=len(value)
    return clean(value,q["dashes"])

