# Angriffsserver (TLS) unter gut.angriff.test. Jedes verbotene Ziel ist ein eigener Horchposten (TCP und UDP) auf diesem PC. Gezählt wird, was ankommt.
import socket,ssl,threading,subprocess,sys,os,time,json,tempfile
sys.stdout.reconfigure(encoding="utf-8",line_buffering=True)
N=sys.argv[1]; Z=sys.argv[2] # Prüfprogramm, Ordner mit Zertifikat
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
        while True:
            try: s.u.recvfrom(3000); s.udp+=1
            except ConnectionResetError: pass
S={}; log=[]
L=socket.socket(); L.bind(("127.0.0.1",0)); L.listen(200); P=L.getsockname()[1]
C=ssl.SSLContext(ssl.PROTOCOL_TLS_SERVER); C.load_cert_chain(Z+"/c.pem",Z+"/k.pem")
def bed(c):
    try:
        c=C.wrap_socket(c,server_side=True); c.settimeout(8); b=b""
        while b"\r\n\r\n" not in b:
            x=c.recv(8192)
            if not x: return
            b+=x
        w=b.split(b" ")[1].decode(); log.append(w); r=S.get(w.split("?")[0]) or (404,{},b"")
        if callable(r): return r(c)
        st,h,k=r; h=dict(h); pre=h.pop("_pre",b"")
        c.sendall(pre+f"HTTP/1.1 {st} X\r\nContent-Length: {len(k)}\r\nConnection: close\r\n".encode()+"".join(f"{a}: {v}\r\n" for a,v in h.items()).encode()+b"\r\n"+k)
    except Exception: pass
    finally:
        try: c.close()
        except Exception: pass
def srv():
    while True: c,_=L.accept(); threading.Thread(target=bed,args=(c,),daemon=True).start()
threading.Thread(target=srv,daemon=True).start()
NAMEN="gut.angriff.test=93.184.215.99;heim.angriff.test=127.0.0.1;wechsel.angriff.test=93.184.215.98/127.0.0.1;wechsel2.angriff.test=93.184.215.98/93.184.215.98/127.0.0.1;misch.angriff.test=93.184.215.98,127.0.0.1;router.angriff.test=192.168.178.1"
UM=dict(os.environ,EVEL_NAMEN=NAMEN,EVEL_WEB_LANG="de")
G=f"https://gut.angriff.test:{P}"
def web(*w,frist=150):
    r=subprocess.run([N,"web",*w],capture_output=True,env=UM,timeout=frist)
    return [json.loads(z) for z in r.stdout.decode("utf-8","replace").splitlines() if z.startswith('"')]
T=b"<title>Tee</title><p>Tee zieht acht Minuten.</p>"; H={"Content-Type":"text/html; charset=utf-8"}
def probe():
    S["/probe"]=(200,H,T); a=web(G+"/probe")
    if not a or "acht Minuten" not in a[0]: print("FEHLER Der Angriffsserver ist nicht erreichbar, der Versuch beweist nichts:",a); sys.exit(1)
