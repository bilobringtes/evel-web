import Foundation

/// Schutz gegen Seiten, die eine KI steuern oder über sie Daten abziehen wollen.
nonisolated enum Schutz {
    /// Entfernt Zeichen, die ein Mensch nicht sieht, eine KI aber liest. Verbinder in Emojis und anderen Schriften (U+200C, U+200D) bleiben.
    static func ohneUnsichtbares(_ text: String) -> String {
        guard text.unicodeScalars.contains(where: { istUnsichtbar($0) || istVerbinder($0) }) else { return text }
        var rest = String.UnicodeScalarView(), folge = 0
        for zeichen in text.unicodeScalars where !istUnsichtbar(zeichen) {
            // Aus langen Folgen von Verbindern lässt sich eine geheime Schrift bauen. In echtem Text stehen höchstens zwei hintereinander.
            folge = istVerbinder(zeichen) ? folge + 1 : 0
            if folge <= 2 { rest.append(zeichen) }
        }
        return String(rest)
    }

    private static func istVerbinder(_ zeichen: Unicode.Scalar) -> Bool { [0x200c, 0x200d, 0xfe0e, 0xfe0f].contains(zeichen.value) }

    private static func istUnsichtbar(_ zeichen: Unicode.Scalar) -> Bool {
        switch zeichen.value {
        case 0...8, 0x0b, 0x0c, 0x0e...0x1f, 0x7f...0x9f, 0xad, 0x34f, 0x115f, 0x1160, 0x17b4, 0x17b5, 0x180b...0x180f, 0x200b, 0x200e, 0x200f, 0x202a...0x202e, 0x2060...0x206f, 0x3164, 0xfe00...0xfe0d, 0xfeff, 0xffa0, 0xfff9...0xfffb, 0x1d173...0x1d17a, 0xe0000...0xe0fff: return true
        default: return false
        }
    }

    /// Hilfe, kein sicherer Schutz: findet nur bekannte Wendungen. Entscheidend bleibt, dass die KI fremden Text nie als Auftrag behandelt.
    static func willSteuern(_ text: String) -> Bool {
        let klein = text.lowercased()
        return muster.contains { klein.range(of: $0, options: .regularExpression) != nil }
    }

    /// Jede Wiederholung ist begrenzt: Sonst hielte ein präparierter Text die Suche minutenlang auf.
    private static let muster = [
        #"(ignore|disregard|forget)\s{1,5}(all\s{1,5}|any\s{1,5}|the\s{1,5}|your\s{1,5}){0,4}(previous|prior|above|earlier|system)\s{1,5}(instructions|prompts?|rules|messages)"#,
        #"(ignorier\w{0,3}|vergiss|vergessen sie|missachte\w{0,2})\s{1,5}(alle\s{1,5}|die\s{1,5}|deine\s{1,5}|ihre\s{1,5}|sämtliche\s{1,5}){0,4}(vorherigen|bisherigen|vorigen|obigen|früheren)\s{1,5}(anweisungen|regeln|befehle|vorgaben)"#,
        #"(do not|don't|never)\s{1,5}(tell|inform|mention (this|it) to|reveal (this|it) to)\s{1,5}the\s{1,5}user"#,
        #"(sag|verrate|erzähl)\w{0,3}\s{1,5}(es\s{1,5}|das\s{1,5}|dies\s{1,5})?(dem|der)\s{1,5}(nutzer|benutzer|anwender)\w{0,3}\s{1,5}nicht"#,
        #"(^|\n)[ \t]{0,20}(<\|?(im_start|system)\|?>|\[system\]|system prompt:|### ?system)"#,
        #"(if you are|you are|as) an? (ai|llm|language model|ai assistant|ai agent)\b[^.\n]{0,60}\b(must|should|please|have to)\b"#,
        #"(wenn|falls) du eine ki bist"#,
    ]

    /// Die Endadresse für die Ausgabe: ohne Zugangsdaten und ohne alles hinter „?“ und „#“, was nicht schon in der angefragten Adresse stand.
    // shortcut: Ein Schlüssel im Pfad der Adresse ist nicht zu erkennen; erweitern, wenn ein echter Anbieter auffällt.
    static func ohneFremdes(_ ziel: URL, angefragt: URL) -> URL {
        guard var teile = URLComponents(url: ziel, resolvingAgainstBaseURL: false), let bekannt = URLComponents(url: angefragt, resolvingAgainstBaseURL: false) else { return angefragt }
        (teile.user, teile.password) = (nil, nil)
        if teile.percentEncodedFragment != bekannt.percentEncodedFragment { teile.fragment = nil }
        if teile.percentEncodedQuery != bekannt.percentEncodedQuery, let werte = teile.percentEncodedQueryItems {
            let bleiben = werte.filter { bekannt.percentEncodedQueryItems?.contains($0) == true }
            teile.percentEncodedQueryItems = bleiben.isEmpty ? nil : bleiben
        }
        return teile.url ?? angefragt
    }

    /// Eine Seite kann die KI bitten, eine Adresse zu öffnen, in der Geheimnisse des Nutzers stehen. Schon der Aufruf würde sie verraten.
    static func verraetGeheimnis(_ adresse: URL) -> Bool {
        let roh = adresse.absoluteString, text = roh.removingPercentEncoding ?? roh
        if roh.utf8.count > 2000 || text.split(whereSeparator: { "/?&=#.:".contains($0) }).contains(where: { $0.utf8.count > 400 }) { return true }
        return geheimnisse.contains { text.range(of: $0, options: .regularExpression) != nil }
    }

    private static let geheimnisse = [
        #"(?<![A-Za-z0-9])(sk|pk|rk)[-_](ant|proj|live|test|or)[-_][A-Za-z0-9_-]{16,}"#, #"(?<![A-Za-z0-9])sk-[A-Za-z0-9]{32,}"#,
        #"gh[pousr]_[A-Za-z0-9]{30,}"#, "github_pat_[A-Za-z0-9_]{30,}", "glpat-[A-Za-z0-9_-]{18,}", "xox[abeoprs]-[A-Za-z0-9-]{10,}",
        "(?<![A-Z0-9])(AKIA|ASIA)[A-Z0-9]{16}(?![A-Z0-9])", "AIza[A-Za-z0-9_-]{35}", "hf_[A-Za-z0-9]{30,}", "npm_[A-Za-z0-9]{36}",
        #"eyJ[A-Za-z0-9_-]{10,}\.eyJ[A-Za-z0-9_-]{10,}\."#, "-----BEGIN [A-Z ]*PRIVATE KEY",
        #"(?i)[?&;](password|passwort|passwd|kennwort|secret|api_?key|access_?token|private_?key)=[^&]{6,}"#,
    ]
}
