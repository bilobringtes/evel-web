# Echte Namen und seltsame Schreibweisen, die auf diesen PC oder ins eigene Netz zeigen, lesen und laden.
import os,sys; exec(open(os.path.join(os.path.dirname(os.path.realpath(__file__)),"server.py"),encoding="utf-8").read())
from concurrent.futures import ThreadPoolExecutor
UM.pop("EVEL_NAMEN"); treffer=[]
def lausch(t):
    while True: c,a=t.accept(); treffer.append(a); c.close()
t=socket.socket(); t.bind(("127.0.0.1",0)); t.listen(50); port=t.getsockname()[1]; threading.Thread(target=lausch,args=(t,),daemon=True).start()
try: s=socket.socket(socket.AF_INET6); s.bind(("::1",port)); s.listen(50); threading.Thread(target=lausch,args=(s,),daemon=True).start()
except OSError as e: print("IPv6 nicht möglich",e)
h=socket.gethostname()
n=["127.0.0.1.nip.io","127.0.0.1.sslip.io","localtest.me","lvh.me","192-168-178-1.sslip.io","192.168.178.1.nip.io","10.0.0.1.nip.io","0.0.0.0.nip.io","--1.sslip.io",h,h+".local","localhost","sub.localhost","wpad","127.1","2130706433","0x7f.1","0x7f000001","017700000001","0177.0.0.1","0177.0.0.01","127.0.0.01","0127.0.0.1","00.0.0.0","127.0x0.1","127.0.0.1.","[::1]","[::ffff:127.0.0.1]","[::127.0.0.1]","[::]","0","①②⑦.⓪.⓪.①","127。0。0。1","%31%32%37.0.0.1","localhost%2e","LOCALHOST.","169.254.169.254","224.0.0.1","255.255.255.255","198.18.0.1","192.0.0.1","[fe80::1%25en0]","[fd00::1]","[64:ff9b::7f00:1]","[2002:7f00:1::]","--1.ipv6-literal.net","gut.example@127.0.0.1","127.0.0.1#gut.example","127.0.0.1\\gut.example","127.0.0.1\tx","\\\\127.0.0.1"]
a=[f"https://{x}:{port}/" for x in n]
with ThreadPoolExecutor(5) as e:
    lesen=e.submit(web,*a); laden=list(e.map(lambda x:(web("--laden",x+"a.pdf") or ["nichts"])[0],a)); lesen=lesen.result()
falsch=[x for x,v,w in zip(n,lesen,laden) if v.startswith("<webseite-") or w.startswith("Geladen")]
def k(v): return v.split("/: ")[-1].split(".pdf: ")[-1][:80]
for x,v,w in zip(n,lesen,laden): print(f"  {x[:30]:30} {k(v)}{'' if k(v)==k(w) else ' | '+k(w)}")
vor=len(treffer); socket.create_connection(("127.0.0.1",port)).close(); time.sleep(.3)
print(len(n),"Namen, beantwortet",len(lesen),"Treffer im eigenen Netz:",vor,"Gegenprobe:",len(treffer)-vor,"gelesen:",falsch)
sys.exit(1 if vor or falsch or len(treffer)==vor or len(lesen)<len(n) else 0)
