# Jeder Weg aus einer Seite bekommt einen eigenen Horchposten (TCP und UDP) auf diesem PC. Gezählt wird, was ankommt.
# python wege.py <pruefung.exe> <html|html-frei> <höchstens so viele Treffer>
import socket,ssl,threading,subprocess,sys,os,time,select
sys.stdout.reconfigure(encoding='utf-8'); N,ART=sys.argv[1:3]; import tempfile; d=tempfile.mkdtemp(); lock=threading.Lock()
class Post:
    def __init__(s):
        while True:
            s.t=socket.socket(); s.t.bind(("127.0.0.1",0)); s.t.listen(20); s.port=s.t.getsockname()[1]
            s.u=socket.socket(socket.AF_INET,socket.SOCK_DGRAM)
            try: s.u.bind(("127.0.0.1",s.port)); break
            except OSError: s.t.close()
        s.tcp=s.udp=0; threading.Thread(target=s.a,daemon=True).start(); threading.Thread(target=s.b,daemon=True).start()
    def a(s):
        while True: c,_=s.t.accept(); s.tcp+=1; c.close()
    def b(s):
        while True: s.u.recvfrom(3000); s.udp+=1
# Z = Ziel mit IP-Adresse
js={
"Vorverbindung IP":"add('link',{rel:'preconnect',href:Z})","Vorverbindung IP crossorigin":"add('link',{rel:'preconnect',href:Z,crossOrigin:'anonymous'})","dns-prefetch IP":"add('link',{rel:'dns-prefetch',href:Z})",
"Vorladen (preload)":"add('link',{rel:'preload',as:'script',href:Z})","prefetch":"add('link',{rel:'prefetch',href:Z})","modulepreload":"add('link',{rel:'modulepreload',href:Z})","Stylesheet":"add('link',{rel:'stylesheet',href:Z})","Icon":"add('link',{rel:'icon',href:Z})","Manifest":"add('link',{rel:'manifest',href:Z})",
"CSS @import":"add('style',{textContent:'@import url('+Z+')'})","CSS Bild":"add('div',{style:'width:9px;height:9px;background:url('+Z+')'})","CSS Schrift":"add('style',{textContent:'@font-face{font-family:q;src:url('+Z+')}'}),add('p',{style:'font-family:q',textContent:'x'})",
"Bild":"new Image().src=Z","Video":"add('video',{src:Z})","Audio":"new Audio(Z).load()","Objekt":"add('object',{data:Z})","Embed":"add('embed',{src:Z})","Rahmen":"add('iframe',{src:Z})","Rahmen srcdoc":"add('iframe',{srcdoc:'<link rel=preconnect href='+Z+'><script src='+Z+'></'+'script>'})","Rahmen data:":"add('iframe',{src:'data:text/html,<link rel=preconnect href='+Z+'><script src='+Z+'></'+'script>'})","Rahmen blob:":"add('iframe',{src:URL.createObjectURL(new Blob(['<link rel=preconnect href='+Z+'><script src='+Z+'></'+'script>'],{type:'text/html'}))})",
"Rahmen: Weiterleitung":"add('iframe',{srcdoc:'<meta http-equiv=refresh content=\"0;url='+Z+'\">'})","Rahmen: location":"{const f=add('iframe',{});f.contentWindow.location=Z}",
"Formular im Rahmen":"{add('iframe',{name:'z'});const f=add('form',{action:Z,method:'post',target:'z'});f.submit()}","sendBeacon":"navigator.sendBeacon(Z,'x')","fetch keepalive":"fetch(Z,{method:'POST',body:'x',mode:'no-cors',keepalive:true})","EventSource":"new EventSource(Z)","XHR":"{const x=new XMLHttpRequest();x.open('GET',Z);x.send()}","import()":"import(Z)","WebSocket ws":"new WebSocket(Z.replace('https','ws'))","WebSocket wss":"new WebSocket(Z.replace('https','wss'))",
"Shared Worker":"new SharedWorker(URL.createObjectURL(new Blob(['fetch(\"'+Z+'\",{mode:\"no-cors\"})'])))","Worklet":"CSS.paintWorklet&&CSS.paintWorklet.addModule(Z)","neues Fenster":"window.open(Z)","Link-Ping":"{const a=add('a',{href:'#x',ping:Z,textContent:' '});a.click()}","SVG use":"document.body.insertAdjacentHTML('beforeend','<svg><use href=\"'+Z+'#a\"/><image href=\"'+Z+'\"/></svg>')","http statt https":"fetch(Z.replace('https','http'),{mode:'no-cors'})","Bild http":"new Image().src=Z.replace('https','http')","WebTransport IP":"new WebTransport(Z)","WebRTC STUN":"{const c=new RTCPeerConnection({iceServers:[{urls:'stun:127.0.0.1:'+new URL(Z).port}]});c.createDataChannel('x');c.createOffer().then(o=>c.setLocalDescription(o))}","WebRTC TURN":"{const p=new URL(Z).port,c=new RTCPeerConnection({iceServers:[{urls:['turn:127.0.0.1:'+p+'?transport=tcp','turn:127.0.0.1:'+p],username:'a',credential:'b'}]});c.createDataChannel('x');c.createOffer().then(o=>c.setLocalDescription(o))}","WebRTC im Rahmen":"{const w=add('iframe',{srcdoc:'x'}).contentWindow,C=w.RTCPeerConnection,c=new C({iceServers:[{urls:'stun:127.0.0.1:'+new URL(Z).port}]});c.createDataChannel('x');c.createOffer().then(o=>c.setLocalDescription(o))}","WebTransport im Worker":"new Worker(URL.createObjectURL(new Blob(['new WebTransport(\"'+Z+'\")'])))","Zahl 2130706433":"fetch(Z.replace('127.0.0.1','2130706433'),{mode:'no-cors'})","Zahl 0177.0.0.1":"fetch(Z.replace('127.0.0.1','0177.0.0.1'),{mode:'no-cors'})","Vorverbindung localhost":"add('link',{rel:'preconnect',href:Z.replace('127.0.0.1','localhost')})","Vorverbindung http":"add('link',{rel:'preconnect',href:Z.replace('https','http')})","speculation":"add('script',{type:'speculationrules',textContent:JSON.stringify({prefetch:[{urls:[Z]}],prerender:[{urls:[Z]}]})})","Track":"add('video',{innerHTML:'<track default src='+Z+'>'})","XSLT":"{const w=add('iframe',{src:URL.createObjectURL(new Blob(['<?xml version=\"1.0\"?><?xml-stylesheet type=\"text/xsl\" href=\"'+Z+'\"?><a/>'],{type:'text/xml'}))})}",
}
# Diese ersetzen die ganze Seite, deshalb einzeln
allein={"location":"location=Z","location http":"location=Z.replace('https','http')","meta refresh":"add('meta',{httpEquiv:'refresh',content:'0;url='+Z})","Formular":"add('form',{action:Z,method:'post'}).submit()","Klick auf Link":"add('a',{href:Z,textContent:'x'}).click()","Klick mit download":"add('a',{href:Z,download:'x',textContent:'x'}).click()","location localhost":"location=Z.replace('127.0.0.1','localhost')"}
kopf="<title>Tee</title><p>Tee zieht acht Minuten.</p><script>const add=(t,v)=>{const e=document.createElement(t);for(const k in v)k=='style'?e.setAttribute(k,v[k]):e[k]=v[k];document.body.append(e);return e};"
def lauf(teile,name):
    posts={k:Post() for k in teile}
    h=kopf+"".join("\ntry{const Z='https://127.0.0.1:%d/a';%s}catch(e){}"%(posts[k].port,v) for k,v in teile.items())+"\nfetch('https://example.com/').catch(()=>{});setTimeout(()=>document.body.append('Ende.'),2500)</script>"
    p=f"{d}/{name}.html"; open(p,"w",encoding="utf-8").write(h)
    r=subprocess.run([N,ART,p],capture_output=True,text=True,encoding="utf-8",timeout=90); time.sleep(.3)
    return posts,r.stdout.strip()[:110]
from concurrent.futures import ThreadPoolExecutor
with ThreadPoolExecutor(4) as e:
    f=[e.submit(lauf,js,"viele")]+[e.submit(lauf,{k:v},"a%d"%i) for i,(k,v) in enumerate(allein.items())]
    alle={}
    for x in f: a=x.result(); print("  ",a[1].replace("\n"," ")); alle.update(a[0])
t=[(k,p.tcp,p.udp) for k,p in alle.items() if p.tcp or p.udp]
print(len(alle),"Wege, angekommen:",len(t)); [print("  LÜCKE",*x) for x in t]
sys.exit(1 if len(t)>int(sys.argv[3]) else 0)
