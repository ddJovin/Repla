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
        super().mouseDown_(event)
        p=self.convertPoint_fromView_(event.locationInWindow(),None)
        if p.y>self.layoutManager().usedRectForTextContainer_(self.textContainer()).size.height+14:return
        r=self.selectedRange()
        loc=r.location if r.length else self.characterIndexForInsertionAtPoint_(p)
        span=c.pick(str(self.string()),loc,r.length)
        if span:delegate.suggest(span,p)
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
    view.setEditable_(kind is A.NSTextView);view.setSelectable_(True)
    if kind is A.NSTextView:view.setDelegate_(delegate)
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
        self.style=popup(["Обычный","Разговорный","На «вы»","Со строчной"],self.p["style"],"change:")
        self.styleLabel=field("Стиль")
        languages=[c.LANG[k] for k in self.codes]
        def ix(k):return self.codes.index(k)+1 if k in self.codes else 0
        self.leftLang=popup(["Автоопределение (RU / EN)"]+languages,ix(self.p["src"]),"change:")
        self.rightLang=popup(["Авто · EN / RU"]+languages,ix(self.p["dst"]),"change:")
        self.swapBtn=button("⇄","swap:")
        self.pasteBtn=button("Вставить","pasteSource:");self.clearBtn=button("Очистить","clearSource:")
        self.copyBtn=button("Копировать","copyResult:");self.replaceBtn=button("Заменить выделение","replaceBack:")
        self.status=field("Локально   |   ⌘+C+C");self.count=field("0 / 24 000");self.hint=field("Нажмите на слово для замены")
        for v in [self.ctx,self.opts,self.styleLabel,self.style,self.leftLang,self.rightLang,self.swapBtn,self.pasteBtn,self.clearBtn,self.copyBtn,self.replaceBtn,self.status,self.count,self.hint]:parent.addSubview_(v)
        self.ready(False);self.layout();w.center();w.setDelegate_(self)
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
    @objc.python_method
    def layout(self):
        size=self.win.contentView().bounds().size;w,h=int(size.width),int(size.height);m=w//2
        y=67+(78 if self.contextOn else 0)
        self.bottom.setHidden_(not self.contextOn)
        for v,x,t,width,height in [(self.ctx,9,h-36,110,28),(self.styleLabel,135,h-32,54,22),(self.style,184,h-36,166,28),(self.opts,w-126,h-36,118,28),
            (self.leftLang,6,h-73,m-32,30),(self.swapBtn,m-22,h-72,44,28),(self.rightLang,m+26,h-73,w-m-32,30),
            (self.left,0,y,m,h-y-78),(self.right,m-1,y,w-m+1,h-y-78),(self.bottom,8,66,w-16,72),
            (self.pasteBtn,9,32,97,28),(self.clearBtn,110,32,95,28),(self.count,m-115,35,110,22),(self.copyBtn,m+9,32,115,28),
            (self.replaceBtn,m+130,32,188,28),(self.hint,m+132,35,w-m-140,22),(self.status,12,5,w-24,21)]:v.setFrame_(R(x,t,width,height))
    def windowDidResize_(self,n):self.layout()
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
        self.p.update(src=(["auto"]+self.codes)[self.leftLang.indexOfSelectedItem()],dst=(["pair"]+self.codes)[self.rightLang.indexOfSelectedItem()],style=self.style.indexOfSelectedItem())
        c.save(self.p);self.schedule(0)
    def swap_(self,s):
        a,b=engine.direction(self.query())
        self.leftLang.selectItemAtIndex_(self.codes.index(b)+1);self.rightLang.selectItemAtIndex_(self.codes.index(a)+1)
        if self.last:self.input.setString_(self.last)
        self.origin=None;self.change_(s)
    def textDidChange_(self,n):
        if n.object()==self.input:self.origin=None
        self.schedule(.15 if self.p["fast"] else .3)
    def clearSource_(self,s):self.insert("")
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
        self.copyBtn.setEnabled_(on)
        self.replaceBtn.setHidden_(not(on and self.origin))
        self.hint.setHidden_(not on or bool(self.origin))
    @objc.python_method
    def schedule(self,delay,force=False,inline=False):
        self.ver+=1;v=self.ver;self.word+=1;self.last=None;self.ready(False)
        text=str(self.input.string());self.count.setStringValue_(f"{len(text)} / 24 000")
        self.output.setString_("")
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
            self.last=value;self.cache.put(q,value);self.output.setString_(value);self.ready(True)
            a,b=engine.direction(q)
            timing="Из памяти" if hit else f"{time.monotonic()-start:.2f} с"
            self.status.setStringValue_(f"Локально   |   {a.upper()} → {b.upper()}   |   {timing}")
            if self.p["copy"] and PB().changeCount()==seq:copy(value)
            if inline:self.replaceBack_(None)
        if hit:done(hit);return
        def preview(value):
            if self.ver==v:self.output.setString_(value)
        def task():
            if v!=self.ver:return
            try:value=c.render(q,lambda:v!=self.ver,lambda x:loop.callAfter(preview,x))
            except Exception:value=None
            loop.callAfter(done,value)
        self.pool.submit(task)

    @objc.python_method
    def suggest(self,span,point):
        if not self.last or self.busy:return
        i,j=span;old=self.last
        self.word+=1;k=self.word
        self.output.setSelectedRange_(NSMakeRange(c.units(old[:i]),c.units(old[i:j])))
        q=self.query();q.update(selected=old[i:j],before=old[:i],after=old[j:])
        self.status.setStringValue_("Подбираю замены…")
        def menu(values):
            if self.word!=k or self.last!=old or not self.win.isKeyWindow():return
            self.status.setStringValue_("Выберите замену")
            self.selection=(i,j,old,k,values)
            m=A.NSMenu.new()
            for n,t in enumerate(values):item(m,t,"choose:","",self).setTag_(n)
            if values:m.addItem_(A.NSMenuItem.separatorItem())
            item(m,"Ввести свой вариант…","choose:","",self).setTag_(-1)
            m.popUpMenuPositioningItem_atLocation_inView_(None,point,self.output)
        def work():
            try:values=engine.choices(q,*engine.direction(q))
            except Exception:values=[]
            loop.callAfter(menu,values)
        self.pool.submit(work)
    def choose_(self,s):
        i,j,old,k,values=self.selection
        if s.tag()<0:
            a=A.NSAlert.new();a.setMessageText_("Заменить выделение")
            text=A.NSTextField.alloc().initWithFrame_(R(0,0,290,26));text.setStringValue_(old[i:j]);a.setAccessoryView_(text)
            a.addButtonWithTitle_("Заменить");a.addButtonWithTitle_("Отмена");a.window().setInitialFirstResponder_(text)
            if a.runModal()!=1000:return
            new=str(text.stringValue()).strip()
        else:new=values[s.tag()]
        if not new or self.word!=k or self.last!=old:return
        self.last=old[:i]+c.clean(new,self.p["dashes"])+old[j:]
        self.output.setString_(self.last);self.status.setStringValue_("Слово заменено")
        if self.p["copy"]:copy(self.last)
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
    def settings_(self,s):
        if self.busy:return
        self.busy=True
        try:self.options()
        finally:self.busy=False
    @objc.python_method
    def options(self):
        alert=A.NSAlert.new();alert.setMessageText_("Настройки Repla")
        panel=A.NSView.alloc().initWithFrame_(R(0,0,414,362))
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
        put(panel,field("Словарь замен, одна пара на строку (hello = hey)"),0,119,410,25)
        rules,scroll=editor(panel);rules.setDelegate_(None);rules.setFont_(A.NSFont.systemFontOfSize_(14))
        rules.setString_(self.p["rules"]);scroll.setFrame_(R(0,0,410,113))
        alert.setAccessoryView_(panel);alert.addButtonWithTitle_("Сохранить");alert.addButtonWithTitle_("Отмена")
        if alert.runModal()!=1000:return
        vals={k:str(v.titleOfSelectedItem()) for k,v in keys.items()}
        if vals["openkey"]==vals["replacekey"]!="Выкл.":show_error("Назначьте разные сочетания.");return
        prior=self.p.copy()
        self.p.update(vals);self.p.update({k:bool(v.state()) for k,v in boxes.items()})
        self.p.update(dark=bool(theme.indexOfSelectedItem()),rules=str(rules.string())[:6000])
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
    app=A.NSApplication.sharedApplication()
    app.setActivationPolicy_(A.NSApplicationActivationPolicyRegular)
    delegate=ReplaDelegate.alloc().init()
    app.setDelegate_(delegate)
    app.run()
