import Foundation

nonisolated enum Stellen {
    /// Nur die Abschnitte, die zu den Suchwörtern passen: die besten zuerst, bis `laenge` Zeichen voll sind, ausgegeben in der Reihenfolge des Textes. Nil: Nichts passt.
    nonisolated static func finde(_ suche: String, in text: String, laenge: Int) -> String? {
        let terme = suchWorte(suche)
        guard !terme.isEmpty, laenge > 0 else { return nil }
        let bl = bloecke(text)
        guard !bl.isEmpty else { return nil }

        var cache: [String: [(Int, Double)]] = [:]
        func passend(_ w: String) -> [(Int, Double)] {
            if let c = cache[w] { return c }
            var r: [(Int, Double)] = []
            for (i, q) in terme.enumerated() {
                if w == q {
                    r.append((i, 1))
                } else if (q.count >= 4 && w.contains(q)) || (w.count >= 4 && q.hasPrefix(w)) {
                    r.append((i, 0.6))
                }
            }
            cache[w] = r
            return r
        }

        // Überschriften zählen doppelt.
        var tfs: [[Double]] = []
        var lens: [Double] = []
        var pfad = "", imPfad: [String] = []
        for b in bl {
            var tf = [Double](repeating: 0, count: terme.count)
            let koerper = woerter(b.text)
            for w in koerper { for (i, g) in passend(w) { tf[i] += g } }
            if b.pfad != pfad { (pfad, imPfad) = (b.pfad, woerter(b.pfad)) }
            for w in imPfad { for (i, g) in passend(w) { tf[i] += 2 * g } }
            tfs.append(tf)
            lens.append(Double(max(koerper.count, 1)))
        }

        // BM25 (k1 = 1.2, b = 0.75). Mehr verschiedene Suchworte kommen vor Wiederholungen.
        let n = Double(bl.count)
        let schnitt = max(lens.reduce(0, +) / n, 1)
        var df = [Double](repeating: 0, count: terme.count)
        for tf in tfs { for i in terme.indices where tf[i] > 0 { df[i] += 1 } }
        let idf = df.map { log(1 + (n - $0 + 0.5) / ($0 + 0.5)) }

        var rang: [(idx: Int, anzahl: Int, wert: Double)] = []
        for (k, tf) in tfs.enumerated() {
            var wert = 0.0
            var anzahl = 0
            for i in terme.indices where tf[i] > 0 {
                anzahl += 1
                wert += idf[i] * tf[i] * 2.2 / (tf[i] + 1.2 * (0.25 + 0.75 * lens[k] / schnitt))
            }
            if anzahl > 0 { rang.append((k, anzahl, wert)) }
        }
        rang.sort { $0.anzahl != $1.anzahl ? $0.anzahl > $1.anzahl : $0.wert > $1.wert }

        var gewaehlt: [(von: Int, bis: Int, kopf: String, text: String)] = []
        var belegt = Set<Int>()
        var verbraucht = 0
        for r in rang where !belegt.contains(r.idx) {
            let b = bl[r.idx]
            let kopf = "[ab Zeichen \(b.start), \(b.pfad.isEmpty ? "ohne Überschrift" : b.pfad)]"
            let sep = gewaehlt.isEmpty ? 0 : 2
            let platz = laenge - verbraucht - sep - kopf.count - 1
            if platz < 3 { continue }

            // Tabelle oder Liste direkt nach einem Hit mit Doppelpunkt gehört dazu.
            var nach: Int? = nil
            if r.idx + 1 < bl.count, b.doppelpunkt, bl[r.idx + 1].tabelleOderListe, !belegt.contains(r.idx + 1) {
                nach = r.idx + 1
            }
            var body = nach.map { b.text + "\n\n" + bl[$0].text } ?? b.text
            if body.count > platz {
                nach = nil
                body = b.text
            }
            var voll = false
            if body.count > platz {
                body = String(body.prefix(platz - 2)) + " …"
                voll = true
            }
            belegt.insert(r.idx)
            if let m = nach { belegt.insert(m) }
            gewaehlt.append((r.idx, nach ?? r.idx, kopf, body))
            verbraucht += sep + kopf.count + 1 + body.count
            if voll { break }
        }
        guard !gewaehlt.isEmpty else { return nil }
        // Was im Text direkt aufeinander folgt, bleibt ein Stück mit einer Fundstelle.
        var ausgabe = "", vorher: Int?
        for stelle in gewaehlt.sorted(by: { $0.von < $1.von }) {
            let schliesstAn = vorher == stelle.von - 1 && bl[stelle.von].pfad == bl[stelle.von - 1].pfad
            ausgabe += (ausgabe.isEmpty ? "" : "\n\n") + (schliesstAn ? "" : stelle.kopf + "\n") + stelle.text
            vorher = stelle.bis
        }
        return ausgabe
    }

    nonisolated struct Abschnitt {
        let start: Int
        let text: String
        let pfad: String
        let tabelleOderListe: Bool
        let doppelpunkt: Bool
    }

    /// Geteilt an Leerzeilen. Code und Tabellen bleiben ganz, lange Blöcke werden an Zeilenenden geteilt.
    nonisolated static func bloecke(_ text: String) -> [Abschnitt] {
        // isNewline erkennt auch CRLF als eine Zeile; Offsets zählen Zeichen des Originals.
        let z = Array(text)
        var out: [Abschnitt] = []
        var start: Int? = nil
        var ende = 0
        var erste = ""
        var pfad = ""
        var startPfad = ""
        var stapel: [(Int, String)] = []
        var code = false

        func schliessen() {
            guard let s = start else { return }
            let t = String(z[s..<ende])
            out.append(Abschnitt(
                start: s,
                text: t,
                pfad: startPfad,
                tabelleOderListe: erste.hasPrefix("|") || listenStart(erste),
                doppelpunkt: t.trimmingCharacters(in: .whitespacesAndNewlines).hasSuffix(":")))
            start = nil
        }

        func zeile(_ a: Int, _ b: Int) {
            let t = String(z[a..<b]).trimmingCharacters(in: .whitespaces)
            if !code && t.isEmpty {
                schliessen()
                return
            }
            if !code, let u = ueberschrift(t) {
                schliessen()
                while let l = stapel.last, l.0 >= u.0 { stapel.removeLast() }
                // Eine riesige Überschrift zählte sonst bei jedem Abschnitt mit und hielte die Suche auf.
                stapel.append((u.0, String(u.1.prefix(200))))
                pfad = stapel.map { $0.1 }.filter { !$0.isEmpty }.joined(separator: " › ")
            }
            if let s = start, b - s > 2000 { schliessen() }
            if start == nil {
                start = a
                startPfad = pfad
                erste = t
            }
            ende = b
            if t.hasPrefix("```") { code.toggle() }
        }

        var a = 0
        var i = 0
        while true {
            if i == z.count || z[i].isNewline {
                zeile(a, i)
                if i == z.count { break }
                a = i + 1
            }
            i += 1
        }
        schliessen()
        return out
    }

    nonisolated static func ueberschrift(_ t: String) -> (Int, String)? {
        let n = t.prefix(while: { $0 == "#" }).count
        guard (1...6).contains(n), t.dropFirst(n).first == " " else { return nil }
        return (n, t.dropFirst(n).trimmingCharacters(in: .whitespaces))
    }

    nonisolated static func listenStart(_ t: String) -> Bool {
        if t.hasPrefix("- ") || t.hasPrefix("* ") || t.hasPrefix("+ ") { return true }
        let ziffern = t.prefix(while: { $0.isNumber }).count
        return ziffern > 0 && (t.dropFirst(ziffern).hasPrefix(". ") || t.dropFirst(ziffern).hasPrefix(") "))
    }

    /// Klein, ohne Punkte und Akzente, ß = ss.
    nonisolated static func woerter(_ s: String) -> [String] {
        s.folding(options: [.caseInsensitive, .diacriticInsensitive], locale: nil)
            .replacingOccurrences(of: "ß", with: "ss")
            .split { !$0.isLetter && !$0.isNumber }
            .map { String($0) }
    }

    nonisolated static let stopp: Set<String> = [
        "der", "die", "das", "den", "dem", "des", "ein", "eine", "einer", "einem", "einen",
        "und", "oder", "ist", "sind", "im", "in", "am", "an", "auf", "mit", "von", "zu", "zum", "zur",
        "fur", "auch", "nicht", "wie", "als", "bei", "es", "sie", "er",
        "the", "and", "or", "of", "to", "in", "is", "a", "an", "for", "with", "on", "at", "by", "it", "be", "as", "that", "this",
    ]

    nonisolated static func suchWorte(_ s: String) -> [String] {
        let alle = woerter(s).filter { $0.count > 1 }
        let ohne = alle.filter { !stopp.contains($0) }
        var gesehen = Set<String>()
        return (ohne.isEmpty ? alle : ohne).filter { gesehen.insert($0).inserted }
    }
}
