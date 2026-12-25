# Echte Seiten über den Anschluss für KI-Programme, eine nach der anderen: Zeit und Zahl der Wörter, zum Vergleich mit der Mac-Fassung.
# python messen.py <evel-web>
import json,re,statistics,subprocess,sys,time
sys.stdout.reconfigure(encoding="utf-8")
seiten="""https://quotes.toscrape.com/js/
https://books.toscrape.com/
https://react.dev/learn
https://vuejs.org/guide/introduction.html
https://svelte.dev/docs/svelte/overview
https://nextjs.org/docs
https://developer.apple.com/documentation/webkit/wkwebview
https://developer.mozilla.org/de/docs/Web/HTML
https://docs.python.org/3/library/asyncio.html
https://doc.rust-lang.org/book/ch01-01-installation.html
https://go.dev/doc/effective_go
https://modelcontextprotocol.io/docs/getting-started/intro
https://github.com/apple/swift-nio
https://pypi.org/project/requests/
https://crates.io/crates/serde
https://www.w3.org/TR/WCAG22/
https://forums.swift.org/about
https://www.gutenberg.org/ebooks/2229
https://arxiv.org/abs/1706.03762
https://www.who.int/about
https://european-union.europa.eu/index_de
https://www.rki.de/DE/Institut/institut-node.html
https://en.wikipedia.org/wiki/Web_browser
https://raw.githubusercontent.com/mozilla/pdf.js/master/web/compressed.tracemonkey-pldi-09.pdf
https://arxiv.org/pdf/1706.03762
https://datasheets.raspberrypi.com/pico/pico-datasheet.pdf
https://www.irs.gov/pub/irs-pdf/fw9.pdf""".split()
p=subprocess.Popen([sys.argv[1],"mcp"],stdin=subprocess.PIPE,stdout=subprocess.PIPE,text=True,encoding="utf-8"); zeiten=[]
def lies(a,ab=0):
    p.stdin.write(json.dumps({"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"seite_lesen","arguments":{"adressen":[a],"ab":ab}}})+"\n"); p.stdin.flush()
    r=json.loads(p.stdout.readline())["result"]; return r["isError"],r["content"][0]["text"]
lies("https://example.com")
for a in seiten:
    t=time.time(); schlecht,s=lies(a); t=time.time()-t
    if schlecht: print(f"{t:5.1f} s  nicht gelesen  {s}",flush=True); continue
    zeiten.append(t); alles=""
    while True:
        kopf,rest=s.split("Titel: ",1); alles+=rest.split("\n\n",1)[1].rsplit("\n</webseite",1)[0]
        m=re.search(r"Weiter mit ab=(\d+)",kopf)
        if not m: break
        s=lies(a,int(m[1]))[1]
    if len(sys.argv)>2 and 'pdf' in a: open(sys.argv[2]+'/'+re.sub(r'\W','_',a)+'.txt','w',encoding='utf-8').write(alles)
    print(f"{t:5.1f} s  {len(re.findall(chr(92)+'w+',alles)):6} Wörter  {'unruhig ' if 'noch in Bewegung' in kopf else ''}{a}",flush=True)
print(f"{len(zeiten)} von {len(seiten)} gelesen, Mitte {statistics.median(zeiten):.1f} s, langsamste {max(zeiten):.1f} s")
p.stdin.close(); p.wait(20)
sys.exit(1 if len(zeiten)<len(seiten)-3 else 0)
