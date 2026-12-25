# EVEL Web

*English below.*

EVEL Web liest bekannte öffentliche Webseiten und Dateien und gibt ihren Text als Markdown aus: im Terminal oder als Werkzeug für KI-Programme. Es läuft ganz auf deinem Computer, ohne Konto und ohne Server dazwischen.

Es gibt zwei Fassungen: für den **Mac** (auf dieser Seite beschrieben) und für **Windows** ([Anleitung und Unterschiede](windows/README.md)). Fertige Programme zum Herunterladen gibt es noch nicht, beide baust du selbst.

**Was es liest:** Webseiten (auch solche, die ihren Text erst mit Skripten aufbauen), PDF, Word, Excel, PowerPoint (docx, xlsx, pptx), ältere Word-Dateien (doc, rtf), reinen Text und Text in Bildern und eingescannten PDFs. HEIC- und AVIF-Bilder liest es nicht. WebSocket ist gesperrt: Seiten, die ihren Text nur darüber bekommen, bleiben leer.

**Was es nicht tut:** Es sucht nicht im Internet, meldet sich nirgends an, klickt nicht, füllt nichts aus und liest keine ganzen Websites. Es umgeht keine Sperren: Verlangt eine Seite eine Anmeldung oder einen Nachweis, dass ein Mensch liest, oder verbietet sie automatische Leser in ihrer robots.txt, wird das gemeldet.

## Bauen und benutzen auf dem Mac

Für Windows gilt die [eigene Anleitung](windows/README.md).

Braucht macOS 14 oder neuer und Swift 6.2 oder neuer. Geprüft ist es bisher nur auf macOS 26 mit Apple-Chip und Swift 6.4.

```bash
swift build -c release
.build/release/evel-web --ohne-links https://example.com
.build/release/evel-web --suche="Kündigungsfrist Probezeit" https://www.gesetze-im-internet.de/bgb/__622.html
.build/release/evel-web --laden https://example.com/datei.pdf
```

`--ohne-links` lässt Verweise weg. `--suche` zeigt nur passende Abschnitte. `--laden` legt ein Dokument (PDF, Office, Text, Bild, höchstens 200 MB, alle zusammen höchstens 1 GB) in „Downloads/EVEL Web“ ab und öffnet es nie. Programme, Installationspakete und Archive werden abgelehnt.

## Für KI-Programme

`evel-web mcp` spricht das Model Context Protocol über Ein- und Ausgabe. Einen Netzwerkanschluss gibt es nicht. Beispiel für Claude Code:

```bash
claude mcp add evel-web -- /voller/pfad/zu/evel-web mcp
```

| Werkzeug | Zweck |
| --- | --- |
| `seite_lesen` | bis zu vier Adressen lesen, auf Wunsch nur Stellen, die zu Suchwörtern passen |
| `datei_laden` | ein Dokument in den Ordner „Downloads/EVEL Web“ laden |

## Schutz

- **Eigenes Netz gesperrt:** Weder eine Adresse noch eine Umleitung, ein Skript oder eine Datei erreicht Geräte im Heimnetz oder Programme auf diesem Computer.
- **Dateien im Käfig:** Fremde Dateien öffnet ein eigener Prozess ohne Netz, ohne Schreibrecht und ohne Zugriff auf deine Dateien.
- **Fremder Text bleibt erkennbar:** Er steht in einem Rahmen mit zufälliger Kennung. Unsichtbare Zeichen werden entfernt, bekannte Sätze zum Steuern einer KI bekommen einen Warnhinweis.
- **Geheimnisse:** Adressen, in denen erkennbar Schlüssel oder Passwörter stehen, werden nicht geöffnet. Zusätze, die erst eine Umleitung an die Adresse hängt, erscheinen nicht im Ergebnis.

Kein Schutz ist vollständig. Der Warnhinweis erkennt nur bekannte Wendungen, und eine KI kann trotzdem auf eine Seite hereinfallen. Grenzen und Meldeweg stehen in [SECURITY.md](SECURITY.md), der Umgang mit Daten in [DATENSCHUTZ.md](DATENSCHUTZ.md).

## Bekannte Grenzen

- In einem Netz, das selbst einen Proxy verlangt, lädt nichts.
- Unverschlüsselte Seiten (http) werden nicht gelesen, auch nicht nach einer Umleitung.
- Zeigt eine Seite kaum Text, wartet EVEL Web bis zu 15 Sekunden auf mehr und warnt, wenn dann noch etwas fehlen könnte. Seiten, die schon viel Text zeigen und später noch mehr einblenden, werden unter Umständen ohne Warnung zu früh gelesen.
- Altes Excel und PowerPoint (xls, ppt), Diagramme und Kommentare in Office-Dateien werden nicht gelesen.
- Ein Text endet nach 200.000 Zeichen. Das Ergebnis sagt es dann.

## Lizenz

[Apache 2.0](LICENSE). Die Lizenz gibt kein Recht am Namen „EVEL“.

---

## English

EVEL Web reads known public web pages and files and returns their text as Markdown, on the command line or as an MCP tool for AI programs. Everything runs on your computer: no account, no server in between.

There are two versions: one for **macOS** (described here) and one for **Windows** ([build instructions and differences](windows/README.md#english)). There are no ready-made downloads yet; you build it yourself.

**Reads:** web pages (including script-built ones), PDF, Word, Excel, PowerPoint, plain text, and text in images and scanned PDFs (on-device recognition).
**Does not:** search, log in, click, fill in forms, crawl sites, or bypass blocks. It follows robots.txt and reports refusals.

The Mac version requires macOS 14+ and Swift 6.2+; tested only on macOS 26 (Apple silicon) so far. Messages are in German.

```bash
swift build -c release
.build/release/evel-web --ohne-links https://example.com   # without links
.build/release/evel-web --suche="words" https://…           # matching passages only
.build/release/evel-web --laden https://…                   # save a document, never opens it; no programs or archives
.build/release/evel-web mcp                                 # MCP over stdio
```

Security: the local network is unreachable from any address, redirect, page or file; files are parsed in a sandboxed process without network or file access; page text is framed and marked as untrusted. No protection is complete, see [SECURITY.md](SECURITY.md).

License: [Apache 2.0](LICENSE). It grants no rights to the name "EVEL".
