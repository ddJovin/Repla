"""Regression suite without external downloads. python -B -m unittest discover tests"""
import hashlib,io,json,sys,tempfile,unittest,zipfile
from pathlib import Path
from unittest.mock import patch
from types import SimpleNamespace
root=Path(__file__).resolve().parents[1]
src=root/"Windows/Source"
mac=next((root/"macOS").rglob("engine.py")).parent
sys.path.insert(0,str(src))
import engine as e, update as u

class Translation(unittest.TestCase):
    def test_platform_parity(self):
        for name in ("engine.py","update.py"):
            self.assertEqual((src/name).read_text(),(mac/name).read_text())

    def test_source(self):
        q=dict(message="Ммм, привет! Ммм 😃",rules="Ммм = Mmm\nhello = wrong")
        with patch.object(e,"translate",return_value=["hello!"]) as tr:
            self.assertEqual(list(e.variants(q,"ru","en"))[-1],"Mmm, hello! Mmm 😃")
            self.assertEqual(tr.call_args.args[0],"привет!")
            self.assertEqual(tr.call_count,1)

    def test_longest(self):
        s="Blue sky BLUE skyblue https://blue.com"
        self.assertEqual("".join(p for _,p in e.chunks(s,"blue = A\nblue sky = B\nA = X")),
                         "B A skyblue https://blue.com")

    def test_context(self):
        for noun,want in [("photos","revealing"),("answers","candid")]:
            result=e.conversational("The "+noun+" are more candid","Они более откровенные","ru","en")
            self.assertTrue(result.endswith(want))
        self.assertEqual(e.conversational("I am glad you are here","", "ru","en"),"I'm glad you're here")
        self.assertEqual(e.conversational("I pay so much for it","Я плачу","ru","en"),"I pay so much for it")

    def test_auxiliary(self):
        q=dict(message="Они яркие",before="The pictures ",selected="are",after=" very bright")
        scored=[]
        def score(inputs,targets,**kw):
            scored.extend(targets)
            return [SimpleNamespace(log_probs=[-2]),SimpleNamespace(log_probs=[-1])]
        model=SimpleNamespace(score_batch=score)
        tok=SimpleNamespace(encode=lambda s,**kw:s.split())
        with patch.object(e,'load',return_value=(tok,model,'')),patch.object(e,'translate',side_effect=AssertionError):
            self.assertEqual(e.choices(q,"ru","en"),["look","seem"])
            self.assertEqual(scored[0],"The pictures seem very bright".split())
            self.assertEqual(e.choices(dict(q,after=" at home"),"ru","en"),[])

    def test_alignment(self):
        q=dict(message="Привет. Здесь тепло и уютно.",before="Hello. It's ",selected="warm",after=" and cozy.")
        with patch.object(e,"translate",return_value=["It's nice and cozy.","It's freezing up here."]) as tr:
            self.assertEqual(e.choices(q,"ru","en"),["nice"])
            self.assertEqual(tr.call_args.args[0],"Здесь тепло и уютно.")
            self.assertEqual(tr.call_count,1)

class Updater(unittest.TestCase):
    def test_manifest(self):
        blob=b"test"
        def data(version,digest):
            return json.dumps({u.SYSTEM:dict(version=version,sha256=digest)}).encode()
        with patch.object(u,"download",return_value=data(u.VERSION,"")):
            self.assertIsNone(u.package())
        with patch.object(u,"download",side_effect=[data("2.4.0","bad"),blob]):
            self.assertRaises(ValueError,u.package)
        with patch.object(u,"download",side_effect=[data("2.4.0",hashlib.sha256(blob).hexdigest()),blob]):
            self.assertEqual(u.package(),("2.4.0",blob))

    def test_zip(self):
        buf=io.BytesIO()
        with zipfile.ZipFile(buf,"w") as z:z.writestr("../never","test")
        with tempfile.TemporaryDirectory() as d:self.assertRaises(ValueError,u.unpack,buf.getvalue(),Path(d))

    def test_restore(self):
        with tempfile.TemporaryDirectory() as d:
            old=Path(d)/"app";new=Path(d)/"next"
            old.write_text("a");new.write_text("b")
            def fail():raise OSError()
            self.assertRaises(OSError,u.swap,[(old,new)],Path(d)/"save",fail)
            self.assertEqual(old.read_text(),"a")
            u.swap([(old,new)],Path(d)/"save2",lambda:None)
            self.assertEqual(old.read_text(),"b")

class SentenceEdits(unittest.TestCase):
    def test_mid_sentence(self):
        for source,model,expected in [
            ("Ммм ты тут?","Are you here?","Mmm are you here?"),
            ("Ммм, ты тут?","Are you here?","Mmm, are you here?"),
            ("Ммм. Ты тут?","Are you here?","Mmm. Are you here?"),
            ("Ммм я здесь","I'm here","Mmm I'm here"),
            ("Ммм Анна дома","Anna is home","Mmm Anna is home"),
            ("Ммм США","USA","Mmm USA")]:
            with patch.object(e,"translate",return_value=[model]):
                self.assertEqual(list(e.variants(dict(message=source,rules="Ммм = Mmm"),"ru","en"))[-1],expected)

    def test_change_tense(self):
        q=dict(message="Привет! Ты получил письмо? Хорошо.",before="Hello! ",selected="You",
               after=" must have received the letter? Great.")
        with patch.object(e,"continuations",return_value=[]):
            choices=e.suggestions(q,"ru","en")
        self.assertGreaterEqual(len(choices),6)
        self.assertIn("Have you received the letter?",[x["text"] for x in choices])
        item=next(x for x in choices if x["text"]=="Did you receive the letter?")
        self.assertTrue(item["phrase"])
        self.assertEqual(q["before"].removesuffix(item["lead"])+item["text"]+q["after"].removeprefix(item["tail"]),
                         "Hello! Did you receive the letter? Great.")

    def test_glossary_and_emoji(self):
        q=dict(message="Ммм, ты видел это? 😊",before="Mmm, ",selected="did",
               after=" you see it? 😊",rules="Ммм = Mmm")
        with patch.object(e,"continuations",return_value=[]) as gen:
            rows=e.suggestions(q,"ru","en")
            self.assertEqual(gen.call_args.args[0],"ты видел это?")
            self.assertIn("have you seen it?",[x["text"] for x in rows])
            self.assertTrue(all(not x['lead'] and x['tail']==" you see it?" for x in rows))

    def test_filter(self):
        q=dict(message="Ты получил 2 письма?",before="",selected="Did",after=" you get 2 letters?")
        with patch.object(e,"continuations",return_value=["Didn't you get 2 letters?","Have you get 2 letters?","Have you received 3 letters?","Have they received 2 letters?"]):
            rows=e.suggestions(q,"ru","en")
            self.assertTrue(rows)
            self.assertTrue(all("2 letters" in x["text"] and "they" not in x["text"] and "n't" not in x["text"] for x in rows))

    def test_decoder_at_cursor(self):
        tok=SimpleNamespace(encode=lambda x,**kw:["▁"+y for y in x.split()])
        def decode(src,**kw):
            self.assertTrue(kw["return_alternatives"])
            self.assertEqual(kw["target_prefix"],[["▁I"]])
            return [SimpleNamespace(hypotheses=[["▁I","▁"+x,"▁it"] for x in ("see","love","like")])]
        with patch.object(e,"load",return_value=(tok,SimpleNamespace(translate_batch=decode),"")):
            result=e.continuations("Я вижу это","I ","ru","en")
            self.assertIn("I see it",result)
            e.continuations.cache_clear()
