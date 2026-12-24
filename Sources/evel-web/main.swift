import AppKit

// EVEL Web im Terminal: liest öffentliche Webseiten und PDF-Dateien mit `WebPageReader`.

let hilfe = """
Aufruf: evel-web [--ohne-links] [--suche=Wörter] Adresse [Adresse …]
        evel-web --laden Adresse [Adresse …]
        evel-web mcp
Öffnet öffentliche Webseiten unsichtbar und gibt ihren Text als Markdown aus. Rückgabewert 1, wenn eine Seite nicht lesbar war.
Liest auch PDF, Word, Excel, PowerPoint und Text in Bildern. `--suche` zeigt nur passende Abschnitte.
`--laden` legt Dateien in „Downloads/EVEL Web“ ab, ohne sie zu öffnen.
Mit `mcp` ist es ein Werkzeug für KI-Programme (Model Context Protocol über Ein- und Ausgabe).
"""

let argumente = Array(CommandLine.arguments.dropFirst())
if argumente == ["--datei-lesen"] { Datei.imKaefig() }
let adressen = argumente.filter { !$0.hasPrefix("--") }
let unbekannt = argumente.filter { $0.hasPrefix("--") && !["--ohne-links", "--laden"].contains($0) && !$0.hasPrefix("--suche=") }
guard !adressen.isEmpty, unbekannt.isEmpty else {
    print(hilfe)
    exit(argumente == ["--hilfe"] ? 0 : 2)
}

let app = NSApplication.shared
app.setActivationPolicy(.prohibited)
// Ohne Fenster würde macOS das Programm nach einer Weile ausbremsen.
let wach = ProcessInfo.processInfo.beginActivity(options: .userInitiatedAllowingIdleSystemSleep, reason: "Webseiten lesen")
if argumente == ["mcp"] {
    MCP.starten()
} else {
    Task {
        var ergebnisse: [(text: String, ok: Bool)] = []
        if argumente.contains("--laden") {
            for adresse in adressen { ergebnisse.append(await Ausgabe.laden(adresse)) }
        } else {
            let suche = argumente.first { $0.hasPrefix("--suche=") }?.dropFirst(8) ?? ""
            ergebnisse = await Ausgabe.lies(adressen, mitLinks: !argumente.contains("--ohne-links"), suche: String(suche))
        }
        for ergebnis in ergebnisse { print(ergebnis.text + "\n") }
        fflush(stdout)
        exit(ergebnisse.allSatisfy(\.ok) ? 0 : 1)
    }
}
app.run()
