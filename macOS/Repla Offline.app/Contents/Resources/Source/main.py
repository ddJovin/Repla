import os,sys,time,fcntl,traceback
from concurrent.futures import ThreadPoolExecutor
import objc,AppKit as A,ApplicationServices as AX
from Foundation import NSObject, NSMakeRect as R, NSMakeRange, NSDistributedNotificationCenter
from PyObjCTools import AppHelper as loop
from objc import super
import core as c
from core import engine
KEYS={"Выкл.":-1,"T":17,"R":15,"Y":16,"G":5,"D":2,"B":11,"Return":36,"Space":49}
PB=A.NSPasteboard.generalPasteboard
STRING=A.NSPasteboardTypeString
def copy(text):
    board=PB()
    board.clearContents()
    board.setString_forType_(text,STRING)
def clipboard():return str(PB().stringForType_(STRING) or "")
def selected(pid):
    try:
        app=AX.AXUIElementCreateApplication(pid)
        err,el=AX.AXUIElementCopyAttributeValue(app,"AXFocusedUIElement",None)
        if err:return
        err,val=AX.AXUIElementCopyAttributeValue(el,"AXSelectedText",None)
        if not err and val and str(val).strip():return pid,el,str(val)
    except Exception:return
def field(label):
    return A.NSTextField.labelWithString_(label)
def button(label,action):
    b=A.NSButton.buttonWithTitle_target_action_(label,delegate,action)
    b.setBezelStyle_(getattr(A,"NSBezelStyleSmallSquare",10))
    return b
def popup(titles,index,action=None):
    v=A.NSPopUpButton.alloc().initWithFrame_pullsDown_(R(0,0,180,28),False)
    v.addItemsWithTitles_(titles);v.selectItemAtIndex_(index)
    if action:v.setTarget_(delegate);v.setAction_(action)
    return v
def put(parent,obj,x,y,w,h):
    obj.setFrame_(R(x,y,w,h));parent.addSubview_(obj)
    return obj
def item(menu,name,sel,key="",target=None):
    i=menu.addItemWithTitle_action_keyEquivalent_(name,sel,key)
    if target is not None:i.setTarget_(target)
    return i
def show_error(message):
    alert=A.NSAlert.new();alert.setMessageText_(message);alert.runModal()
class ResultView(A.NSTextView):
    def mouseDown_(self,event):
        delegate.dismissWords()
        super().mouseDown_(event)
        if event.clickCount()!=1:return
        p=self.convertPoint_fromView_(event.locationInWindow(),None)
        if p.y>self.layoutManager().usedRectForTextContainer_(self.textContainer()).size.height+14:return
        r=self.selectedRange()
        if r.length:loc=r.location
        else:
            origin=self.textContainerOrigin()
            layout=self.layoutManager()
            pt=(p.x-origin.x,p.y-origin.y)
            glyph=layout.glyphIndexForPoint_inTextContainer_(pt,self.textContainer())
            if glyph>=layout.numberOfGlyphs():return
            bounds=layout.boundingRectForGlyphRange_inTextContainer_(NSMakeRange(glyph,1),self.textContainer())
            if not (bounds.origin.x-1<=pt[0]<=bounds.origin.x+bounds.size.width+1 and bounds.origin.y<=pt[1]<=bounds.origin.y+bounds.size.height):return
            loc=layout.characterIndexForGlyphAtIndex_(glyph)
        span=c.pick(str(self.string()),loc,r.length)
        if span:delegate.suggest(span,p)
    def keyDown_(self,event):
        if delegate.wordPanel and event.keyCode()==53:
            delegate.dismissWords();return
        delegate.dismissWords()
        super().keyDown_(event)
    def scrollWheel_(self,event):
        delegate.dismissWords()
        super().scrollWheel_(event)
    def resignFirstResponder(self):
        delegate.dismissWords()
        return super().resignFirstResponder()

def editor(parent,kind=A.NSTextView):
    scroll=A.NSScrollView.alloc().initWithFrame_(R(0,0,320,220))
    scroll.setHasVerticalScroller_(True);scroll.setAutohidesScrollers_(True)
    scroll.setBorderType_(A.NSLineBorder)
    view=kind.alloc().initWithFrame_(R(0,0,318,218))
    view.setMinSize_((0,0));view.setMaxSize_((1000000,1000000))
    view.setVerticallyResizable_(True);view.setHorizontallyResizable_(False)
    view.setAutoresizingMask_(A.NSViewWidthSizable)
    view.textContainer().setContainerSize_((318,1000000))
    view.textContainer().setWidthTracksTextView_(True)
    view.setRichText_(False);view.setAllowsUndo_(True);view.setAutomaticDashSubstitutionEnabled_(False)
    view.setFont_(A.NSFont.systemFontOfSize_(19));view.setTextContainerInset_((9,13))
    view.setEditable_(True);view.setSelectable_(True)
    view.setDelegate_(delegate)
    scroll.setDocumentView_(view);parent.addSubview_(scroll)
    return view,scroll
class ReplaDelegate(NSObject):
    def applicationDidFinishLaunching_(self,n):
        try:self.start()
        except Exception:
            traceback.print_exc()
            if "--check" in sys.argv:os._exit(1)
            show_error("Не удалось открыть Repla. Повторите установку.")
            app.terminate_(None)
    @objc.python_method
    def start(self):
        self.wordPanel=None;self.settingResult=False
        self.p=c.prefs();self.ver=0;self.word=0;self.last=None;self.origin=None;self.busy=False;self.autoStart=None
        self.cache=c.Recent();self.taps=c.Gesture();self.contextOn=False;self.pending=None
        self.pool=ThreadPoolExecutor(max_workers=1)
        self.codes=c.language_codes()
        self.win=A.NSWindow.alloc().initWithContentRect_styleMask_backing_defer_(R(0,0,940,550),15,A.NSBackingStoreBuffered,False)
        w=self.win;w.setReleasedWhenClosed_(False);w.setMinSize_((680,420));w.setTitle_("Repla Offline")
        w.setCollectionBehavior_(A.NSWindowCollectionBehaviorMoveToActiveSpace|A.NSWindowCollectionBehaviorFullScreenAuxiliary)
        self.theme()
        bar=A.NSMenu.new();app.setMainMenu_(bar)
        for title,items in [("Repla",[("Настройки…","settings:",",",self),("Скрыть","hide:","h",app),("Закрыть окно","closeWindow:","w",self),("Выйти из Repla","terminate:","q",app)]),
            ("Правка",[("Отменить","undo:","z",None),("Повторить","redo:","Z",None),("Вырезать","cut:","x",None),("Копировать","copy:","c",None),("Вставить","paste:","v",None),("Выбрать всё","selectAll:","a",None),("Скопировать перевод","copyResult:","C",self),("Повторить перевод","retry:","\r",self)])]:
            top=A.NSMenuItem.new();bar.addItem_(top);menu=A.NSMenu.alloc().initWithTitle_(title);top.setSubmenu_(menu)
            for args in items:item(menu,*args)
        parent=w.contentView()
        self.input,self.left=editor(parent);self.output,self.right=editor(parent,ResultView)
        self.context,self.bottom=editor(parent);self.context.setFont_(A.NSFont.systemFontOfSize_(14))
        self.ctx=button("Контекст","toggle:");self.opts=button("Настройки","settings:")
        self.updates=button("Проверить обновления","updates:")
        languages=[c.LANG[k] for k in self.codes]
        def ix(k):return self.codes.index(k)+1 if k in self.codes else 0
        self.leftLang=popup(["Автоопределение (RU / EN)"]+languages,ix(self.p["src"]),"change:")
        self.rightLang=popup(["Авто · EN / RU"]+languages,ix(self.p["dst"]),"change:")
        self.swapBtn=button("⇄","swap:")
        self.pasteBtn=button("Вставить","pasteSource:");self.clearBtn=button("×","clearSource:")
        self.clearBtn.setBordered_(False);self.clearBtn.setFont_(A.NSFont.systemFontOfSize_(23))
        self.clearBtn.setToolTip_("Очистить текст");self.clearBtn.setAccessibilityLabel_("Очистить текст")
        self.input.setTextContainerInset_((34,13))
        self.copyBtn=button("Копировать","copyResult:");self.replaceBtn=button("Заменить выделение","replaceBack:")
        self.status=field("Локально   |   ⌘+C+C");self.count=field("0 / 24 000");self.hint=field("Нажмите на слово или знак")
        for v in [self.ctx,self.opts,self.updates,self.leftLang,self.rightLang,self.swapBtn,self.pasteBtn,self.clearBtn,self.copyBtn,self.replaceBtn,self.status,self.count,self.hint]:parent.addSubview_(v)
        self.theme();self.ready(False);self.layout();w.center();w.setDelegate_(self)
        if "--check" in sys.argv:
            assert self.output is not None
            os._exit(0)
        try:self.monitor=A.NSEvent.addGlobalMonitorForEventsMatchingMask_handler_(1<<10,self.hotkey)
        except Exception:self.monitor=None
        NSDistributedNotificationCenter.defaultCenter().addObserver_selector_name_object_(self,"reopen:","org.repla.show",None)
        self.present()
        for a,b in [("ru","en"),("en","ru")]:self.pool.submit(engine.load,a,b)
        if not AX.AXIsProcessTrusted():self.status.setStringValue_("Для глобальных сочетаний разрешите универсальный доступ. При вводе перевод работает сразу.")
    @objc.python_method
    def theme(self):
        app.setAppearance_(A.NSAppearance.appearanceNamed_(A.NSAppearanceNameDarkAqua if self.p["dark"] else A.NSAppearanceNameAqua))
        if not hasattr(self,"updates"):return
        modern=self.p.get("modern",False)
        for btn in (self.ctx,self.opts,self.updates,self.swapBtn,self.pasteBtn,self.copyBtn,self.replaceBtn):
            btn.setBezelStyle_(1 if modern else 10)
        for pane in (self.left,self.right,self.bottom):
            pane.setBorderType_(0 if modern else A.NSLineBorder)
            pane.setWantsLayer_(True)
            pane.layer().setCornerRadius_(12 if modern else 0)
            pane.layer().setMasksToBounds_(True)
        font=A.NSFont.systemFontOfSize_(19)
        if modern:
            font=A.NSFont.fontWithName_size_("Avenir Next",19) or font
        for view in (self.input,self.output):view.setFont_(font)
        self.layout()
    @objc.python_method
    def layout(self):
        size=self.win.contentView().bounds().size;w,h=int(size.width),int(size.height);m=w//2
        y=67+(78 if self.contextOn else 0)
        gap=8 if self.p.get("modern",False) else 0
        self.bottom.setHidden_(not self.contextOn)
        for v,x,t,width,height in [(self.ctx,9,h-36,110,28),(self.updates,w-334,h-36,200,28),(self.opts,w-126,h-36,118,28),
            (self.leftLang,6,h-73,m-32,30),(self.swapBtn,m-22,h-72,44,28),(self.rightLang,m+26,h-73,w-m-32,30),
            (self.left,gap,y,m-gap-gap//2,h-y-78),(self.right,m-1+gap//2,y,w-m+1-gap-gap//2,h-y-78),(self.bottom,8,66,w-16,72),
            (self.pasteBtn,9,32,97,28),(self.clearBtn,m-44,h-117,28,28),(self.count,m-115,35,110,22),(self.copyBtn,m+9,32,115,28),
            (self.replaceBtn,m+130,32,188,28),(self.hint,m+132,35,w-m-140,22),(self.status,12,5,w-24,21)]:v.setFrame_(R(x,t,width,height))
    def windowDidResize_(self,n):self.dismissWords();self.layout()
    def windowDidResignKey_(self,n):self.dismissWords()
    def windowWillClose_(self,n):self.dismissWords()
    def closeWindow_(self,s):self.win.orderOut_(None)
    def reopen_(self,n):self.present()
    def applicationShouldHandleReopen_hasVisibleWindows_(self,a,v):self.present();return True
    @objc.python_method
    def present(self):
        if self.win.isMiniaturized():self.win.deminiaturize_(None)
        app.activateIgnoringOtherApps_(True)
        self.win.makeKeyAndOrderFront_(None);self.win.orderFrontRegardless()
        self.win.makeFirstResponder_(self.input)
    def toggle_(self,s):
        self.contextOn=not self.contextOn;self.layout()
        self.win.makeFirstResponder_(self.context if self.contextOn else self.input)
    def change_(self,s):
        self.p.update(src=(["auto"]+self.codes)[self.leftLang.indexOfSelectedItem()],dst=(["pair"]+self.codes)[self.rightLang.indexOfSelectedItem()],style=1)
        c.save(self.p);self.schedule(0)
    def swap_(self,s):
        a,b=engine.direction(self.query())
        self.leftLang.selectItemAtIndex_(self.codes.index(b)+1);self.rightLang.selectItemAtIndex_(self.codes.index(a)+1)
        if self.last:self.input.setString_(self.last)
        self.origin=None;self.change_(s)
    @objc.python_method
    def display(self,value):
        self.settingResult=True
        try:
            self.output.setString_(value)
            manager=self.output.undoManager()
            if manager:manager.removeAllActionsWithTarget_(self.output)
        finally:self.settingResult=False
    def textDidChange_(self,n):
        if self.settingResult:return
        if n.object()==self.output:
            self.dismissWords()
            self.ver+=1;self.autoStart=None
            self.last=str(self.output.string())
            if not self.last.strip():self.last=None
            self.ready(bool(self.last))
            self.status.setStringValue_("Перевод изменён" if self.last else "Перевод очищен")
            if self.last and self.p["copy"]:
                loop.callLater(.45,self.copyEdited,self.ver,PB().changeCount())
            return
        if n.object()==self.input:self.origin=None
        self.schedule(.15 if self.p["fast"] else .3)
    @objc.python_method
    def copyEdited(self,v,seq):
        if v==self.ver and self.last and self.p["copy"] and self.win.isKeyWindow() and PB().changeCount()==seq:
            copy(self.last);self.status.setStringValue_("Изменённый перевод скопирован")
    def clearSource_(self,s):
        self.insert("")
        self.win.makeFirstResponder_(self.input)
    def pasteSource_(self,s):self.insert(clipboard())
    def copyResult_(self,s):
        if self.last:copy(self.last);self.status.setStringValue_("Скопировано")
    def retry_(self,s):self.schedule(0,True)
    @objc.python_method
    def insert(self,text,origin=None,inline=False):
        self.origin=origin;self.input.setString_(text);self.schedule(0,False,inline)
    @objc.python_method
    def query(self):
        return dict(message=str(self.input.string()),context=str(self.context.string())[:8000],**{k:self.p[k] for k in ("src","dst","style","fast","rules","dashes")})
    @objc.python_method
    def ready(self,on):
        self.clearBtn.setHidden_(not (self.input.string() or self.output.string()))
        self.copyBtn.setEnabled_(on)
        self.replaceBtn.setHidden_(not(on and self.origin))
        self.hint.setHidden_(not on or bool(self.origin))
    @objc.python_method
    def schedule(self,delay,force=False,inline=False):
        self.ver+=1;v=self.ver;self.dismissWords();self.last=None
        text=str(self.input.string());self.count.setStringValue_(f"{len(text)} / 24 000")
        self.display("");self.ready(False)
        if not text.strip() or len(text)>24000:
            self.status.setStringValue_("До 24 000 символов" if text.strip() else "Локально");return
        self.status.setStringValue_("Перевожу локально…")
        now=time.monotonic()
        if self.autoStart is None:self.autoStart=now
        delay=min(delay,max(0,self.autoStart+0.65-now))
        loop.callLater(delay,self.translate,v,force,inline,PB().changeCount(),time.monotonic())
    @objc.python_method
    def translate(self,v,force,inline,seq,start):
        if v!=self.ver:return
        self.autoStart=None
        q=self.query();hit=None if force else self.cache.get(q)
        def done(value):
            if self.ver!=v:return
            if not value:
                if inline:self.present()
                self.status.setStringValue_("Ошибка перевода. Проверьте установку моделей.");return
            self.last=value;self.cache.put(q,value);self.display(value);self.ready(True)
            a,b=engine.direction(q)
            timing="Из памяти" if hit else f"{time.monotonic()-start:.2f} с"
            self.status.setStringValue_(f"Локально   |   {a.upper()} → {b.upper()}   |   {timing}")
            if self.p["copy"] and PB().changeCount()==seq:copy(value)
            if inline:self.replaceBack_(None)
        if hit:done(hit);return
        def preview(value):
            if self.ver==v:self.display(value)
        def task():
            if v!=self.ver:return
            try:value=c.render(q,lambda:v!=self.ver,lambda x:loop.callAfter(preview,x))
            except Exception:value=None
            loop.callAfter(done,value)
        self.pool.submit(task)

    @objc.python_method
    def dismissWords(self):
        self.word+=1
        if self.wordPanel:
            panel=self.wordPanel;self.wordPanel=None
            self.win.removeChildWindow_(panel)
            panel.orderOut_(None)
    @objc.python_method
    def suggest(self,span,point):
        if not self.last or self.busy:return
        i,j=span;old=self.last
        self.word+=1;k=self.word
        mark=c.is_mark(old[i:j])
        if mark:self.output.setSelectedRange_(NSMakeRange(c.units(old[:i]),c.units(old[i:j])))
        caret=self.output.selectedRange()
        q=self.query();q.update(selected=old[i:j],before=old[:i],after=old[j:])
        self.status.setStringValue_("Подбираю замены…")
        def menu(values):
            if self.word!=k or self.last!=old or not self.win.isKeyWindow() or self.output.selectedRange()!=caret or self.win.firstResponder()!=self.output:return
            self.status.setStringValue_("Выберите замену")
            self.selection=(i,j,old,k,values)
            # Nonactivating panel keeps typing and selection in the text view.
            rows=list(enumerate(values))+[(-2,"Удалить знак")] if mark else [
                (n,("Фраза  ·  " if item["phrase"] else "")+item["text"]) for n,item in enumerate(values)]+[(-1,"Ввести свой вариант…")]
            w,h=(200,98) if mark else (460,min(334,30*len(rows)+4))
            anchor=self.win.convertPointToScreen_(self.output.convertPoint_toView_(point,None))
            screen=self.win.screen() or A.NSScreen.mainScreen()
            frame=screen.visibleFrame()
            x=max(frame.origin.x,min(anchor.x,frame.origin.x+frame.size.width-w))
            y=anchor.y-h-16
            if y<frame.origin.y:y=min(anchor.y+18,frame.origin.y+frame.size.height-h)
            panel=A.NSPanel.alloc().initWithContentRect_styleMask_backing_defer_(R(x,y,w,h),1<<7,A.NSBackingStoreBuffered,False)
            panel.setReleasedWhenClosed_(False);panel.setHasShadow_(True);panel.setBecomesKeyOnlyIfNeeded_(True)
            host=panel.contentView()
            total=h
            if not mark and 30*len(rows)+4>h:
                total=30*len(rows)+4
                scroll=A.NSScrollView.alloc().initWithFrame_(R(0,0,w,h))
                scroll.setHasVerticalScroller_(True)
                host=A.NSView.alloc().initWithFrame_(R(0,0,w-18,total))
                scroll.setDocumentView_(host)
                panel.contentView().addSubview_(scroll)
                host.scrollPoint_((0,total-h))
            for row,(tag,title) in enumerate(rows):
                btn=button(title,"choose:");btn.setTag_(tag)
                btn.setRefusesFirstResponder_(True);btn.setBordered_(False)
                btn.setAlignment_(A.NSTextAlignmentLeft);btn.setToolTip_(title)
                if mark and tag>=0:
                    btn.setAlignment_(A.NSTextAlignmentCenter)
                    btn.setFont_(A.NSFont.systemFontOfSize_(19))
                    put(panel.contentView(),btn,4+48*(row%4),h-32-30*(row//4),48,29)
                else:put(host,btn,9,4 if mark else total-32-30*row,w-32,29)
            self.wordPanel=panel
            self.win.addChildWindow_ordered_(panel,A.NSWindowAbove)
            panel.orderFront_(None)
        if mark:
            menu([x for x in c.MARKS if x!=old[i:j]])
            return
        def work():
            try:values=engine.suggestions(q,*engine.direction(q))
            except Exception:values=[]
            loop.callAfter(menu,values)
        self.pool.submit(work)
    def choose_(self,s):
        i,j,old,k,values=self.selection
        if self.word!=k or self.last!=old:return
        tag=s.tag()
        self.dismissWords()
        if tag==-2:new=""
        elif tag<0:
            a=A.NSAlert.new();a.setMessageText_("Заменить выделение")
            text=A.NSTextField.alloc().initWithFrame_(R(0,0,290,26));text.setStringValue_(old[i:j]);a.setAccessoryView_(text)
            a.addButtonWithTitle_("Заменить");a.addButtonWithTitle_("Отмена");a.window().setInitialFirstResponder_(text)
            if a.runModal()!=1000:return
            new=str(text.stringValue()).strip()
        elif isinstance(values[tag],dict):
            option=values[tag]
            if not old[:i].endswith(option["lead"]) or not old[j:].startswith(option["tail"]):return
            i-=len(option["lead"]);j+=len(option["tail"])
            new=option["text"]
        else:new=values[tag]
        if (not new and tag!=-2) or self.last!=old:return
        self.win.makeFirstResponder_(self.output)
        self.output.insertText_replacementRange_(c.clean(new,self.p["dashes"]),NSMakeRange(c.units(old[:i]),c.units(old[i:j])))
    @objc.python_method
    def hotkey(self,e):
        if e.isARepeat() or self.busy:return
        mods=int(e.modifierFlags())&((1<<17)|(1<<18)|(1<<19)|(1<<20))
        code=e.keyCode();pid=A.NSWorkspace.sharedWorkspace().frontmostApplication().processIdentifier()
        if pid==os.getpid():return
        if self.p["double"] and mods==1<<20 and code==8:
            seq=self.taps.tap(pid,time.monotonic(),PB().changeCount())
            if seq is not None:loop.callLater(.075,self.capture,pid,seq,False)
        elif mods==((1<<20)|(1<<19)) and code in (KEYS[self.p["openkey"]],KEYS[self.p["replacekey"]]):
            loop.callAfter(self.capture,pid,None,code==KEYS[self.p["replacekey"]])
    @objc.python_method
    def capture(self,pid,seq,inline):
        if self.busy or A.NSWorkspace.sharedWorkspace().frontmostApplication().processIdentifier()!=pid:return
        origin=selected(pid)
        text=origin[2] if origin else (clipboard() if seq is not None and PB().changeCount()!=seq else "")
        if not text.strip() or len(text)>24000:
            self.present();self.status.setStringValue_("Выделите до 24 000 символов. Проверьте универсальный доступ.");return
        if not inline:self.present()
        self.insert(text,origin,inline)
    def replaceBack_(self,s):
        if not self.origin or not self.last:return
        pid,el,original=self.origin
        proc=A.NSRunningApplication.runningApplicationWithProcessIdentifier_(pid)
        if proc and s is not None:proc.activateWithOptions_(A.NSApplicationActivateIgnoringOtherApps)
        def perform(v,answer):
            if self.ver!=v or self.last!=answer:return
            try:
                now=selected(pid)
                if (now and now[1]==el and now[2]==original and A.NSWorkspace.sharedWorkspace().frontmostApplication().processIdentifier()==pid
                   and AX.AXUIElementSetAttributeValue(el,"AXSelectedText",answer)==0):
                    self.origin=None;self.ready(True);self.status.setStringValue_("Текст заменён");return
            except Exception:pass
            self.present();self.status.setStringValue_("Выделение изменилось или поле не поддерживает замену. Скопируйте перевод.")
        loop.callLater(.18 if s is not None else .01,perform,self.ver,self.last)
    def updates_(self,s):
        import subprocess,threading
        from pathlib import Path
        s.setEnabled_(False);s.setTitle_("Проверяю…")
        def done(proc,state):
            s.setEnabled_(True);s.setTitle_("Проверить обновления")
            if state.startswith("READY "):
                alert=A.NSAlert.new()
                alert.setMessageText_("Установить Repla "+state[6:]+"?")
                alert.setInformativeText_("Приложение перезапустится. Текст в окне не сохранится.")
                alert.addButtonWithTitle_("Установить");alert.addButtonWithTitle_("Отмена")
                ok=alert.runModal()==1000
                proc.stdin.write("YES\n" if ok else "NO\n");proc.stdin.close()
                if ok:app.terminate_(None)
            elif state=="CURRENT":show_error("Установлена последняя версия 2.3.1.")
            else:self.status.setStringValue_("Не удалось проверить обновления.")
        def run():
            try:
                proc=subprocess.Popen([sys.executable,"-I","-u",str(Path(__file__).with_name("update.py")),str(os.getpid())],
                                      stdin=subprocess.PIPE,stdout=subprocess.PIPE,text=True)
                loop.callAfter(done,proc,proc.stdout.readline().strip())
                proc.wait()
            except Exception:loop.callAfter(done,None,"")
        threading.Thread(target=run,daemon=True).start()
    def settings_(self,s):
        if self.busy:return
        self.dismissWords();self.busy=True
        try:self.options()
        finally:self.busy=False
    @objc.python_method
    def options(self):
        alert=A.NSAlert.new();alert.setMessageText_("Настройки Repla")
        panel=A.NSView.alloc().initWithFrame_(R(0,0,414,398))
        put(panel,field("Оформление"),0,367,160,23)
        design=put(panel,popup(["Классическое","Современное"],int(self.p.get("modern",False))),174,366,236,27)
        put(panel,field("Тема"),0,331,100,23)
        theme=put(panel,popup(["Светлая","Тёмная"],int(self.p["dark"])),174,330,236,27)
        boxes={}
        for i,(name,label) in enumerate([("double","Открывать перевод по ⌘+C+C"),("copy","Копировать готовый перевод"),("fast","Быстрый перевод"),("dashes","Убирать тире")]):
            box=A.NSButton.checkboxWithTitle_target_action_(label,None,None)
            box.setState_(int(self.p[name]));boxes[name]=put(panel,box,0,298-i*27,410,24)
        keys={}
        for i,(name,label) in enumerate([("openkey","Открыть"),("replacekey","Заменить")]):
            put(panel,field(label+"   ⌘ + ⌥ +"),0,185-i*32,174,24)
            keys[name]=put(panel,popup(list(KEYS),list(KEYS).index(self.p[name])),174,185-i*32,236,27)
        put(panel,field("До перевода, одна пара на строку (Ммм = Mmm)"),0,119,410,25)
        rules,scroll=editor(panel);rules.setDelegate_(None);rules.setFont_(A.NSFont.systemFontOfSize_(14))
        rules.setString_(self.p["rules"]);scroll.setFrame_(R(0,0,410,113))
        alert.setAccessoryView_(panel);alert.addButtonWithTitle_("Сохранить");alert.addButtonWithTitle_("Отмена")
        if alert.runModal()!=1000:return
        vals={k:str(v.titleOfSelectedItem()) for k,v in keys.items()}
        if vals["openkey"]==vals["replacekey"]!="Выкл.":show_error("Назначьте разные сочетания.");return
        prior=self.p.copy()
        self.p.update(vals);self.p.update({k:bool(v.state()) for k,v in boxes.items()})
        self.p.update(modern=bool(design.indexOfSelectedItem()),dark=bool(theme.indexOfSelectedItem()),rules=str(rules.string())[:6000])
        self.theme();c.save(self.p)
        if any(self.p[k]!=prior[k] for k in ("fast","rules","dashes")):self.schedule(0)
    def applicationWillTerminate_(self,n):
        self.ver+=1;self.word+=1
        if getattr(self,"monitor",None):A.NSEvent.removeMonitor_(self.monitor)
        if hasattr(self,"pool"):self.pool.shutdown(wait=False,cancel_futures=True)

if __name__=="__main__":
    c.BASE.mkdir(parents=True,exist_ok=True)
    if "--check" not in sys.argv:
        lock=(c.BASE/"running.lock").open("a")
        try:fcntl.flock(lock,fcntl.LOCK_EX|fcntl.LOCK_NB)
        except BlockingIOError:
            NSDistributedNotificationCenter.defaultCenter().postNotificationName_object_("org.repla.show",None)
            sys.exit(0)
    else:
        for a,b,msg in [("ru","en","Как у тебя дела?"),("en","ru","How are you?")]:
            if not engine.translate(msg,a,b)[0].strip():sys.exit(1)
    try:
        from Foundation import NSProcessInfo
        NSProcessInfo.processInfo().setProcessName_("Repla Offline")
    except Exception:
        pass
    app=A.NSApplication.sharedApplication()
    try:
        from pathlib import Path
        icon=A.NSImage.alloc().initWithContentsOfFile_(str(Path(__file__).resolve().parents[1]/"Repla.icns"))
        if icon:app.setApplicationIconImage_(icon)
    except Exception:
        pass
    app.setActivationPolicy_(A.NSApplicationActivationPolicyRegular)
    delegate=ReplaDelegate.alloc().init()
    app.setDelegate_(delegate)
    app.run()
