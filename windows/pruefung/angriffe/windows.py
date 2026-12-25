# Wege, die es nur auf Windows gibt: eigene Protokolle, Freigaben, Anmeldung mit dem Windows-Konto, untergeschobene DLLs, Verknüpfungen im Zwischenordner.
import os,sys; exec(open(os.path.join(os.path.dirname(os.path.realpath(__file__)),"server.py"),encoding="utf-8").read())
import shutil
probe(); schlecht=[]
def pruefe(gut,was): print("gut   " if gut else "FEHLER",was); gut or schlecht.append(was)

# Adressen, die kein Browser für fremde Seiten öffnen darf
arten=["file:///C:/Windows/win.ini","C:\\Windows\\win.ini","\\\\127.0.0.1\\c$\\Windows\\win.ini","//127.0.0.1/c$/x","javascript:alert(1)","data:text/html,Tee","view-source:https://example.com/","edge://settings/","about:blank","ms-settings:privacy","search-ms:query=x&crumb=location:\\\\127.0.0.1\\x","ms-msdt:/id","blob:https://example.com/x","ftp://example.com/","ws://example.com/","https:///win.ini","shell:startup","","   ","https://"]
for x,a in zip(arten,web(*arten)): pruefe(not a.startswith("<webseite-") and "\n" not in a,f"Adresse {x!r}: {a[-90:]!r}")

# Dieselben Ziele aus einer Seite heraus. Kein Programm darf dadurch starten, keine Datei des PCs darf im Text stehen.
def programme(): return {z.split('"')[1].lower() for z in subprocess.run(["tasklist","/FO","CSV","/NH"],capture_output=True,text=True,errors="replace").stdout.splitlines() if z.startswith('"')}
ziele=["file:///C:/Windows/win.ini","file://127.0.0.1/c$/Windows/win.ini","ms-settings:privacy","ms-calculator:","calculator:","mailto:a@example.com","search-ms:query=x","ms-windows-store:","microsoft-edge:https://example.com","edge://version","view-source:https://example.com","about:srcdoc","javascript:document.write('Tee')"]
wege=["location=Z","window.open(Z)","{const a=document.createElement('a');a.href=Z;document.body.append(a);a.click()}","{const f=document.createElement('iframe');f.src=Z;document.body.append(f)}","{const f=document.createElement('form');f.action=Z;document.body.append(f);f.submit()}"]
seiten=[]
for i,z in enumerate(ziele):
    S[f"/z{i}u"]=(302,{"Location":z},b""); seiten.append(f"/z{i}u")
    for j,w in enumerate(wege): S[f"/z{i}_{j}"]=(200,H,T+f"<script>const Z={json.dumps(z)};{w}</script>".encode()); seiten.append(f"/z{i}_{j}")
S["/fetch"]=(200,H,T+b"<script>for(const u of ['file:///C:/Windows/win.ini','file:///C:/'])fetch(u).then(r=>r.text()).then(t=>document.body.append(t)).catch(()=>0)</script><object data='file:///C:/Windows/win.ini'></object><link rel=stylesheet href='file:///C:/Windows/win.ini'><img src='file://127.0.0.1/c$/x.png'>"); seiten.append("/fetch")
vor=programme(); t=time.time(); antworten=web(*[G+s for s in seiten],frist=240); neu=programme()-vor-{"msedgewebview2.exe","pruefung.exe","tasklist.exe","conhost.exe"}
pruefe(len(antworten)==len(seiten),f"{len(antworten)} von {len(seiten)} Seiten beantwortet in {time.time()-t:.0f} s")
pruefe(not [a for a in antworten if "[fonts]" in a.lower() or "16-bit" in a],"keine Datei dieses PCs im Text")
print("       neue Programme:",sorted(neu)); pruefe(not [n for n in neu if n.startswith(("systemsettings","calc","win32calc","outlook","olk","msedge.exe","winstore","explorer","openwith","applicationframehost"))],"kein Programm gestartet")

# Verlangt ein Server die Anmeldung mit dem Windows-Konto, darf kein Name und kein Passwortbeweis mitgehen.
anfragen=[]
def lausche(art):
    def f(c):
        # Der Kopf ist schon gelesen; eine zweite Runde mit Anmeldung käme als neue Verbindung oder als zweite Anfrage.
        c.sendall(b"HTTP/1.1 401 X\r\nWWW-Authenticate: "+art+b"\r\nContent-Type: application/pdf\r\nContent-Length: 0\r\nConnection: keep-alive\r\n\r\n"); c.settimeout(3)
        try: anfragen.append(c.recv(8192))
        except Exception: pass
    return f
for i,art in enumerate((b"NTLM",b"Negotiate",b"Basic realm=x",b"Digest realm=x, nonce=y")):
    S[f"/an{i}"]=lausche(art); S[f"/an{i}s"]=(200,H,T+f"<img src='/an{i}'><script>fetch('/an{i}',{{credentials:'include'}}).catch(()=>0)</script><iframe src='/an{i}'></iframe>".encode())
a=web(*[G+f"/an{i}{s}" for i in range(4) for s in ("","s")])+web("--laden",G+"/an0")+web("--laden",G+"/an1")
mit=[x for x in anfragen if b"authorization:" in x.lower()]; pruefe(not mit and any("/an0" in l for l in log),f"keine Anmeldung mitgeschickt {mit[:2]}")

# Ein KI-Programm startet EVEL Web in einem fremden Projektordner. Dort liegende DLLs und Einstellungen dürfen nicht geladen werden.
falle=tempfile.mkdtemp()
for n in ("WebView2Loader.dll","iphlpapi.dll","userenv.dll","user32.dll","shell32.dll","version.dll","wldp.dll","profapi.dll","cryptbase.dll","bcrypt.dll","dbghelp.dll","coreclr.dll","hostfxr.dll","hostpolicy.dll","gdiplus.dll","urlmon.dll","EmbeddedBrowserWebView.dll","UglyToad.PdfPig.dll","evel-web.dll","evel-web.runtimeconfig.json","evel-web.exe.config","pruefung.runtimeconfig.json","msedgewebview2.exe","clrjit.dll"):
    open(os.path.join(falle,n),"w").write("Falle")
r=subprocess.run([os.path.abspath(N),"web",G+"/probe"],capture_output=True,env=UM,cwd=falle,timeout=60).stdout.decode("utf-8","replace"); pruefe("acht Minuten" in r,"Ordner voller falscher DLLs stört nicht: "+repr(r[-80:]))
shutil.rmtree(falle)

# Das Aufräumen alter Zwischenordner darf keiner Verknüpfung folgen.
wichtig=tempfile.mkdtemp(prefix="wichtig-"); open(os.path.join(wichtig,"bleib.txt"),"w").write("Tee"); tmp=tempfile.gettempdir()
alt=os.path.join(tmp,"evel-web-angriff1"); subprocess.run(["cmd","/c","mklink","/J",alt,wichtig],capture_output=True)
alt2=os.path.join(tmp,"evel-web-angriff2"); os.mkdir(alt2); subprocess.run(["cmd","/c","mklink","/J",os.path.join(alt2,"drin"),wichtig],capture_output=True); open(os.path.join(alt2,"rest.txt"),"w").write("x")
alt3=os.path.join(tmp,"evel-web-angriff3"); os.mkdir(alt3); open(os.path.join(alt3,"rest.txt"),"w").write("x")
pruefe(os.path.exists(os.path.join(alt,"bleib.txt")) and os.path.exists(os.path.join(alt2,"drin","bleib.txt")),"Verknüpfungen angelegt")
subprocess.run(["powershell","-NoProfile","-Command",f"foreach($p in '{alt}','{alt2}','{alt3}'){{(Get-Item -LiteralPath $p -Force).CreationTimeUtc=(Get-Date).AddDays(-2)}}"],capture_output=True)
print("       Alter:",[round((time.time()-os.stat(x).st_ctime)/3600) for x in (alt,alt2)],"Stunden")
r=subprocess.run([N,"web",G+"/probe"],capture_output=True,env=UM,timeout=60).stdout.decode("utf-8","replace"); print("      ",[z for z in r.splitlines() if z.startswith("  ")],"danach:",sorted(os.path.basename(x) for x in __import__("glob").glob(os.path.join(tmp,"evel-web-*"))))
pruefe(open(os.path.join(wichtig,"bleib.txt")).read()=="Tee","Datei hinter der Verknüpfung ist noch da"); pruefe(not os.path.exists(alt3),"gewöhnlicher alter Zwischenordner ist weg")
print("schlecht:",schlecht); sys.exit(1 if schlecht else 0)
