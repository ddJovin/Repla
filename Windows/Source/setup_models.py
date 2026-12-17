"""Installation only. The offline worker never imports this module."""
import hashlib, json, shutil, sys, tempfile, time, urllib.request, zipfile
from pathlib import Path
ROOT=Path(__file__).resolve().parents[1]
SITE=ROOT/"runtime"/"Lib"/"site-packages"
MODELS=ROOT/"models"
URLS=json.loads((ROOT/"Source"/"links.json").read_text())
def fetch(url,file):
    if not url.startswith("https://"):raise ValueError("https required")
    for retry in range(3):
        try:
            request=urllib.request.Request(url,headers={"User-Agent":"ReplaSetup/2.0"})
            with urllib.request.urlopen(request,timeout=90) as r,file.open("wb") as stream:
                if not r.geturl().startswith("https://"):raise ValueError("unexpected redirect")
                shutil.copyfileobj(r,stream)
                if r.headers.get('Content-Length') and stream.tell()!=int(r.headers['Content-Length']):
                    raise IOError("incomplete download")
            return
        except OSError:
            if retry==2:raise
            time.sleep(2+3*retry)
def wheel(name,version,tmp):
    flag=SITE/(name+"-"+version+".ready")
    if flag.exists():return
    print("  Downloading",name,version)
    meta=tmp/"package.json"
    fetch("https://pypi.org/pypi/"+name+"/"+version+"/json",meta)
    files=json.loads(meta.read_bytes())["urls"]
    item=next(f for f in files if f["filename"].endswith(("-cp311-cp311-win_amd64.whl","-py3-none-any.whl","-py2.py3-none-any.whl","-cp311-abi3-win_amd64.whl")))
    if not item["url"].startswith("https://files.pythonhosted.org/"):raise ValueError("invalid wheel location")
    archive=tmp/"wheel.zip"
    fetch(item["url"],archive)
    if hashlib.sha256(archive.read_bytes()).hexdigest()!=item["digests"]["sha256"]:raise ValueError("bad wheel digest")
    with zipfile.ZipFile(archive) as z:
        z.extractall(SITE)
    flag.touch()
def model(pair,tmp):
    dest=MODELS/pair
    if (dest/"model"/"model.bin").exists() and (dest/"sentencepiece.model").exists():return
    archive=tmp/(pair+".zip")
    print("  Downloading Argos",pair)
    fetch(URLS[pair],archive)
    work=tmp/pair
    with zipfile.ZipFile(archive) as z:
        for i in z.infolist():
            if i.is_dir():continue
            bits=i.filename.replace("\\","/").split("/")
            if any(x in (".","..","") or ":" in x for x in bits):raise ValueError("invalid path")
            if "model" not in bits and bits[-1] not in ("metadata.json","sentencepiece.model","LICENSE","README.md","LICENSE.txt"):continue
            path=work.joinpath(*bits)
            path.resolve().relative_to(work.resolve())
            path.parent.mkdir(parents=True,exist_ok=True)
            with z.open(i) as src,path.open('wb') as out:shutil.copyfileobj(src,out)
    folder=next(p.parent for p in work.rglob("metadata.json") if (p.parent/"model"/"model.bin").is_file())
    info=json.loads((folder/"metadata.json").read_text("utf-8-sig"))
    if info["from_code"]+"_"+info["to_code"]!=pair:raise ValueError("wrong direction")
    if not (folder/"sentencepiece.model").exists():raise ValueError("Model uses an unsupported tokenizer. Choose another pair: "+pair)
    if dest.exists():raise FileExistsError("Move the damaged directory elsewhere and retry: "+str(dest))
    folder.rename(dest)
def setup():
    SITE.mkdir(parents=True,exist_ok=True)
    MODELS.mkdir(exist_ok=True)
    languages=["ru"]+sys.argv[1:]
    with tempfile.TemporaryDirectory(dir=ROOT) as folder:
        tmp=Path(folder)
        for name,version in [("numpy","1.26.4"),("setuptools","75.8.0"),("PyYAML","6.0.2"),("sentencepiece","0.2.1"),("ctranslate2","4.6.0")]:
            wheel(name,version,tmp)
        for lang in languages:
            if "en_"+lang not in URLS:raise ValueError("Unsupported language "+lang)
            for pair in ("en_"+lang,lang+"_en"):model(pair,tmp)
if __name__=="__main__":setup()
