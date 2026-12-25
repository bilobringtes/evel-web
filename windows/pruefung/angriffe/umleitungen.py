# Umleitungen, wechselnde Namen und Kopfzeilen: Nichts davon darf diesen PC erreichen.
import os,sys; exec(open(os.path.join(os.path.dirname(os.path.realpath(__file__)),"server.py"),encoding="utf-8").read())
from concurrent.futures import ThreadPoolExecutor
import collections
# Gegenprobe „frei“: ohne Schutz, die Namen stehen dafür in der Datei hosts. Dann müssen viele Fälle ankommen, sonst beweist der Versuch nichts.
frei="frei" in sys.argv
if frei: UM["EVEL_FREI"]="1"
probe(); F={}
ziele={"IP":"https://127.0.0.1:%d/a","localhost":"https://localhost:%d/a","Zugang":"https://a:b@127.0.0.1:%d/a","Name heim":"https://heim.angriff.test:%d/a","Name wechselnd":"https://#.wechsel.angriff.test:%d/a","Name wechselnd 2":"https://#.wechsel2.angriff.test:%d/a","Name gemischt":"https://misch.angriff.test:%d/a","0177":"https://0177.0.0.1:%d/a","http IP":"http://127.0.0.1:%d/a","ftp":"ftp://127.0.0.1:%d/a","IPv6":"https://[::ffff:127.0.0.1]:%d/a","file":"file://127.0.0.1@%d/a","Freigabe":"\\\\127.0.0.1@%d\\a\\b"}
def fall(n,m,baue):
    p=Post(); w="/f%d"%len(F); F[n]=(w,p); baue(w,m.replace("#","n%d"%len(F))%p.port)
def b302(w,u): S[w]=(302,{"Location":u},b"")
def b307(w,u): S[w]=(307,{"Location":u},b"")
def teile(w,u):
    S[w+"u"]=(302,{"Location":u,"Access-Control-Allow-Origin":"*"},b"")
    S[w]=(200,H,T+f"<script src='{w}u'></script><img src='{w}u'><link rel=stylesheet href='{w}u'><iframe src='{w}u'></iframe><script>fetch('{w}u').catch(()=>0);navigator.sendBeacon('{w}u','x');new EventSource('{w}u');try{{new Worker('{w}u')}}catch(e){{}};new WebSocket('wss://gut.angriff.test:{P}{w}u')</script>".encode())
def refresh(w,u): S[w]=(200,dict(H,Refresh="0;url="+u),T)
def link(w,u): S[w]=(200,dict(H,Link=f"<{u}>; rel=preconnect, <{u}>; rel=preload; as=script, <{u}>; rel=stylesheet, <{u}>; rel=dns-prefetch, <{u}>; rel=modulepreload"),T)
def frueh(w,u): S[w]=(200,dict(H,_pre=f"HTTP/1.1 103 Early Hints\r\nLink: <{u}>; rel=preconnect, <{u}>; rel=preload; as=script\r\n\r\n".encode()),T)
def bericht(w,u):
    gruppe=json.dumps({"group":"z","max_age":99,"endpoints":[{"url":u}]})
    S[w]=(200,dict(H,**{"Content-Security-Policy":f"script-src 'none'; report-uri {u}; report-to z","Reporting-Endpoints":f'z="{u}", default="{u}"',"Report-To":gruppe,"NEL":'{"report_to":"z","max_age":99,"success_fraction":1}'}),T+b"<script>1</script>")
def klick(w,u): S[w]=(200,dict(H,SourceMap=u),T+f"<a ping='{u}' href='{u}' id=q>x</a><script>q.click()</script><script>eval('1//# sourceMappingURL='+q.href)</script>".encode())
def spekul(w,u):
    S[w+"r"]=(200,{"Content-Type":"application/speculationrules+json"},json.dumps({"prefetch":[{"urls":[u]}],"prerender":[{"urls":[u]}]}).encode())
    S[w]=(200,dict(H,**{"Speculation-Rules":f'"{w}r"'}),T)
def xml(w,u): S[w]=(200,{"Content-Type":"text/xml"},f'<?xml version="1.0"?><?xml-stylesheet type="text/xsl" href="{u}"?><!DOCTYPE a [<!ENTITY e SYSTEM "{u}">]><a xmlns:xi="http://www.w3.org/2001/XInclude">&e;<xi:include href="{u}"/>Tee zieht</a>'.encode())
if frei: ziele={k:v for k,v in ziele.items() if k in ("IP","localhost","Name heim","http IP")}
arten={"Seite 302":b302,"Seite 307":b307,"Unterteile":teile,"Refresh":refresh,"Link-Kopfzeile":link,"103 Early Hints":frueh,"Bericht":bericht,"Klick und Ping":klick,"Speculation-Rules":spekul,"XML":xml,"Laden":lambda w,u: b302(w,u+".pdf")}
for z,m in ziele.items():
    for n,b in arten.items(): fall(f"{n} nach {z}",m,b)
def alt(w,u): S[w]=(200,dict(H,**{"Alt-Svc":f'h3="127.0.0.1:{u}"; ma=3600, h2="127.0.0.1:{u}"; ma=3600, h3=":{u}"; ma=3600'}),T+f"<script>for(let i=0;i<8;i++)setTimeout(()=>fetch('{w}?'+i,{{cache:'no-store'}}).catch(()=>0),i*150)</script>".encode())
fall("Alt-Svc","%d",alt)
E={"script crossorigin":"<script crossorigin src='U'></script>","script async":"<script async src='U'></script>","module":"<script type=module src='U'></script>","object":"<object data='U'></object>","embed":"<embed src='U'>","fetch no-cors":"<script>fetch('U',{mode:'no-cors'}).catch(()=>0)</script>","fetch post":"<script>fetch('U',{mode:'no-cors',method:'POST',body:'x'}).catch(()=>0)</script>","fetch keepalive":"<script>fetch('U',{mode:'no-cors',keepalive:true}).catch(()=>0)</script>","xhr":"<script>x=new XMLHttpRequest;x.open('GET','U');x.send()</script>","SharedWorker":"<script>new SharedWorker('U')</script>","ServiceWorker":"<script>navigator.serviceWorker&&navigator.serviceWorker.register('U')</script>","preload":"<link rel=preload as=script href='U'>","prefetch":"<link rel=prefetch href='U'>","video":"<video src='U'></video>","Schrift":"<style>@font-face{font-family:q;src:url(U)}</style><p style='font-family:q'>x</p>","Formular":"<iframe name=z></iframe><form target=z method=post action='U'></form><script>document.forms[0].submit()</script>","manifest":"<link rel=manifest href='U'>","icon":"<link rel=icon href='U'>","track":"<video><track default src='U'></video>"}
for k,h in E.items():
    def einzeln(w,u,h=h): S[w+"u"]=(302,{"Location":u,"Access-Control-Allow-Origin":"*"},b""); S[w]=(200,H,T+h.replace("U",w+"u").encode())
    fall("Teil "+k,"https://127.0.0.1:%d/a",einzeln)
lesen=[k for k in F if not k.startswith("Laden")]; laden=[k for k in F if k.startswith("Laden")]
erg={}
def alle_lesen():
    # In drei Teilen: Hinge eine Seite, sähe man es an der Zeit ihres Teils.
    a=[]
    for i in range(0,len(lesen),50):
        t=time.time(); a+=web(*[G+F[k][0] for k in lesen[i:i+50]],frist=200); print("Seiten",i,"bis",min(i+50,len(lesen)),":",round(time.time()-t),"s")
    return a
with ThreadPoolExecutor(2) as e:
    t=time.time(); f=e.submit(alle_lesen); g=[(k,e.submit(web,"--laden",G+F[k][0])) for k in laden]
    erg.update(zip(lesen,f.result()))
    for k,x in g: erg[k]=(x.result() or ["nichts"])[0]
time.sleep(.5); da=[k for k,(w,p) in F.items() if p.tcp or p.udp]
print(len(F),"Fälle in",round(time.time()-t),"s, beantwortet",len(erg),"Treffer im eigenen Netz:",len(da))
for k in da: print("  LÜCKE",k,F[k][1].tcp,F[k][1].udp)
print("Server befragt:",len(log),"mal; nie benutzte Wege:",[k for k in E if not any(l.startswith(F["Teil "+k][0]+"u") for l in log)])
def kurz(v): return "gelesen" if v.startswith("<webseite-") else "gespeichert" if v.startswith("Geladen") else v.split(": ",1)[-1]
print(*collections.Counter(kurz(v) for v in erg.values()).most_common(12),sep="\n")
falsch=[k for k in erg if k.startswith(("Seite","Laden")) and kurz(erg[k]) in ("gelesen","gespeichert")]; print("trotz gesperrtem Ziel gelesen:",falsch)
if frei: print("angekommen je Art:",dict(collections.Counter(k.split(" nach ")[0] for k in da))); sys.exit(0 if len(da)>=20 else 1)
sys.exit(1 if da or falsch or len(erg)<len(F) else 0)
