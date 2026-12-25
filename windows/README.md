# EVEL Web für Windows

*English below.*

Dasselbe wie die Mac-Fassung, als eigenes Programm für Windows: liest bekannte öffentliche Webseiten und Dateien und gibt ihren Text als Markdown aus, im Terminal oder als Werkzeug für KI-Programme. Es läuft ganz auf deinem PC, ohne Konto und ohne Server dazwischen.

## Bauen und benutzen

Braucht Windows 10 (ab Version 2004) oder Windows 11, das .NET SDK 10 und „Microsoft Edge WebView2 Runtime“ (auf Windows 11 schon dabei). Geprüft ist es bisher nur auf Windows 11 (ARM) und Windows Server 2025 (Intel).

```powershell
dotnet publish windows/evel-web -c Release -r win-x64 --self-contained -o evel-web
evel-web\evel-web.exe --ohne-links https://example.com
evel-web\evel-web.exe --suche="Kündigungsfrist Probezeit" https://www.gesetze-im-internet.de/bgb/__622.html
evel-web\evel-web.exe --laden https://example.com/datei.pdf
claude mcp add evel-web -- C:\voller\pfad\zu\evel-web.exe mcp
```

Für PCs mit ARM-Chip `win-arm64` statt `win-x64`. Meldungen kommen auf Deutsch, wenn Windows deutsch eingestellt ist, sonst auf Englisch. `EVEL_WEB_LANG=de` oder `en` legt es fest.

## Schutz

- **Eigenes Netz gesperrt:** Der Browser kann selbst keine Namen auflösen und erreicht alles nur über einen eigenen Proxy. Der prüft jeden Namen und verbindet sich genau mit der geprüften Adresse. Andere Programme auf dem PC weist er ab.
- **Dateien im Käfig:** Fremde Dateien öffnet ein eigener Prozess ohne Netz, ohne Zugriff auf deine Dateien und auf die Registrierung, mit eigener leerer Oberfläche (AppContainer).
- **Text in Bildern:** Die Texterkennung von Windows braucht mehr Rechte. Sie läuft deshalb in einem zweiten Käfig und bekommt nie die Datei, sondern nur die Bildpunkte, die der erste Käfig daraus gemacht hat. Netz und Dateien sind dort auch gesperrt, Teile der Registrierung kann er aber lesen, auch die Umgebungsvariablen des Nutzers.
- **Rechenzeit:** Alle Prozesse des Browsers laufen mit niedrigem Vorrang und enden zusammen mit dem Lesen. Eine Seite mit Endlosschleife hält den PC nicht an. Je Seite bekommt er zusammen höchstens 2 GB Arbeitsspeicher.

- **Speichern:** nur Dokumente, nie über eine Verknüpfung, mit dem Warnzeichen von Windows. Ein absichtlich langsamer Server kann das Speichern bis zu zehn Minuten hinziehen.

Alles Weitere gilt wie in [SECURITY.md](../SECURITY.md) und [DATENSCHUTZ.md](../DATENSCHUTZ.md) beschrieben.

## Anders als auf dem Mac

- GIF-, WebP-, HEIC- und AVIF-Bilder werden nicht gelesen.
- Text in Bildern erkennt Windows nur in Sprachen, die auf dem PC eingerichtet sind.
- Eingescannte Seiten in PDFs werden über ihr größtes Bild gelesen. Besteht eine Seite aus vielen Streifen, bleibt sie leer, und das Ergebnis sagt es.

## Prüfen

`windows/pruefung` enthält die Prüfungen und Angriffe samt Gegenproben ohne Schutz. Sie laufen bei jedem Hochladen in den Zweig `windows` über `.github/workflows/windows.yml`. Die großen Angriffe (`windows/pruefung/angriffe`, präparierte Dateien) dauern länger und laufen über `angriffe.yml`, wenn die Nachricht mit „Angriff“ beginnt.

---

## English

The Windows version of EVEL Web: a separate program with the same features as the Mac version. It reads known public web pages and files and returns their text as Markdown, on the command line or as an MCP tool. Everything runs on your PC.

Requires Windows 10 (2004+) or Windows 11, the .NET 10 SDK and the Microsoft Edge WebView2 Runtime. Tested only on Windows 11 (ARM) and Windows Server 2025 (Intel) so far. Messages are in German on a German Windows, otherwise in English (`EVEL_WEB_LANG=de` or `en` overrides this). Build commands: see above.

Security: the browser cannot resolve names itself and reaches the internet only through a built-in proxy that checks every name and connects to exactly the checked address. Files are parsed in an AppContainer without network, file or registry access. Text recognition runs in a second container that receives only pixels, never the file; it has no network or file access but can read parts of the registry, including the user's environment variables. All browser processes run at low priority, so a page stuck in an endless loop cannot freeze the PC, and they share at most 2 GB of memory per page. GIF, WebP, HEIC and AVIF images are not read.

License: [Apache 2.0](../LICENSE). It grants no rights to the name "EVEL".
