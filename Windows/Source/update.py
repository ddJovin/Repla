"""One-shot update helper. No settings, text, or credentials are sent."""
import hashlib
import json
import os
from pathlib import Path
import re
import shutil
import ssl
import subprocess
import sys
import tempfile
import time
import urllib.request
import zipfile

VERSION = "2.3.0"
BASE = "https://raw.githubusercontent.com/ddJovin/Repla/main/"
MAC = sys.platform == "darwin"
SYSTEM = "macOS" if MAC else "Windows"
HERE = Path(__file__).resolve()
ROOT = HERE.parents[3] if MAC else HERE.parents[1]
FILES = ("Repla.exe", "Source", "README.txt", "Install.cmd", "Languages.cmd")


def download(path, limit):
    ctx = ssl.create_default_context()
    if MAC:
        import certifi
        ctx.load_verify_locations(certifi.where())
    request = urllib.request.Request(BASE + path, headers={"Cache-Control": "no-cache"})
    with urllib.request.urlopen(request, timeout=18, context=ctx) as response:
        if response.url != request.full_url:
            raise ValueError("unexpected redirect")
        data = response.read(limit + 1)
        if len(data) > limit:
            raise ValueError("size")
        return data


def package():
    meta = json.loads(download("updates.json", 16384))[SYSTEM]
    version = meta["version"]
    if not re.fullmatch(r"[0-9]+\.[0-9]+\.[0-9]+", version):
        raise ValueError("version")
    if tuple(map(int,version.split("."))) <= tuple(map(int,VERSION.split("."))):
        return None
    data = download(f"releases/Repla-Offline-{version}-{SYSTEM}.zip", 32 << 20)
    if hashlib.sha256(data).hexdigest() != meta["sha256"]:
        raise ValueError("digest")
    return version,data


def unpack(data, stage):
    import io
    with zipfile.ZipFile(io.BytesIO(data)) as archive:
        if sum(f.file_size for f in archive.infolist()) > 96 << 20:
            raise ValueError("size")
        for f in archive.infolist():
            name=f.filename
            if (any(x in name for x in ("\\",":")) or
                any(x in (".","..","") for x in name.rstrip("/").split("/")) or
                (f.external_attr >> 16) & 0o170000 == 0o120000):
                raise ValueError("path")
            archive.extract(f, stage)
    if MAC:
        app=stage/"Repla Offline"/"Repla Offline.app"
        exe=app/"Contents/MacOS/Repla"
        exe.chmod(0o755)
        subprocess.run([exe,"--check"],check=True,timeout=100,stdout=subprocess.DEVNULL)
        return app
    shell=Path(os.environ["SystemRoot"])/"System32/WindowsPowerShell/v1.0/powershell.exe"
    subprocess.run([shell,"-NoProfile","-NonInteractive","-ExecutionPolicy","Bypass",
                    "-File",stage/"Source/Build.ps1"],cwd=stage,check=True,timeout=90,stdout=subprocess.DEVNULL)
    if not all((stage/f).exists() for f in FILES):
        raise ValueError("incomplete")
    return stage


def wait_exit(pid):
    if MAC:
        for i in range(300):
            try:os.kill(pid,0)
            except ProcessLookupError:return
            time.sleep(.1)
    else:
        import ctypes
        from ctypes import wintypes
        k=ctypes.WinDLL("kernel32",use_last_error=True)
        k.OpenProcess.restype=wintypes.HANDLE
        handle=k.OpenProcess(0x100000,False,pid)
        if not handle:
            if ctypes.get_last_error()==87:return
            raise OSError("process")
        try:
            if k.WaitForSingleObject(wintypes.HANDLE(handle),30000)==0:return
        finally:k.CloseHandle(wintypes.HANDLE(handle))
    raise TimeoutError()


def restart(root):
    if MAC:
        subprocess.run(["/usr/bin/open",root],check=True)
    else:
        subprocess.Popen([root/"Repla.exe"],cwd=root,close_fds=True)


def swap(items,backup,launch):
    backup.mkdir()
    moved=[]
    try:
        for old,new in items:
            saved=backup/old.name
            if old.exists():old.rename(saved)
            moved.append((old,new,saved))
            new.rename(old)
        launch()
    except Exception:
        for old,new,saved in reversed(moved):
            if old.exists():old.rename(new)
            if saved.exists():saved.rename(old)
        raise


def main():
    result=package()
    if not result:
        print("CURRENT",flush=True)
        return
    version,data=result
    folder=ROOT.parent if MAC else ROOT
    stage=Path(tempfile.mkdtemp(prefix=".repla-",dir=folder))
    try:
        new=unpack(data,stage)
        items=[(ROOT,new)] if MAC else [(ROOT/f,new/f) for f in FILES]
        print("READY "+version,flush=True)
        if sys.stdin.readline().strip()!="YES":return
        wait_exit(int(sys.argv[1]))
        try:swap(items,stage/"backup",lambda:restart(ROOT))
        except Exception:
            restart(ROOT)
            raise
    finally:
        if not (stage/"backup").exists() or all(old.exists() for old,new in items):
            shutil.rmtree(stage,ignore_errors=True)


if __name__=="__main__":
    try:main()
    except Exception:
        if MAC:
            subprocess.run(["/usr/bin/osascript","-e",'display alert "Repla" message "Update failed. Check your connection and write permissions."'])
        else:
            import ctypes
            ctypes.windll.user32.MessageBoxW(None,"Не удалось обновить Repla. Проверьте интернет и права записи в папку приложения.","Repla",16)
        sys.exit(1)
