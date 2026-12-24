import Foundation
import CoreServices

nonisolated enum Ablage {
    nonisolated enum Fehler: Error {
        case ordnerIstLink
    }

    /// ~/Downloads/EVEL Web
    nonisolated static let ordner = FileManager.default.homeDirectoryForCurrentUser
        .appendingPathComponent("Downloads/EVEL Web", isDirectory: true)

    /// Sicherer Dateiname aus einem fremden Vorschlag.
    nonisolated static func name(_ vorschlag: String) -> String {
        let letzter = vorschlag.split(whereSeparator: { "/\\:".contains($0) }).last.map(String.init) ?? ""

        // Unsichtbare Zeichen (Bidi, Nullbreite, Tags) sind Cf, Steuerzeichen sind Cc, dazu zwei besondere Zeilenumbrüche.
        var s = ""
        for u in letzter.precomposedStringWithCanonicalMapping.unicodeScalars {
            let k = u.properties.generalCategory
            if [.control, .format, .lineSeparator, .paragraphSeparator].contains(k) { continue }
            s.unicodeScalars.append(u)
        }
        s = s.trimmingCharacters(in: .whitespacesAndNewlines)
        while let c = s.first, c == "." || c.isWhitespace { s.removeFirst() }

        // Die Endung bleibt beim Kürzen erhalten.
        var stamm = s
        var endung = ""
        if let p = s.lastIndex(of: "."), s.utf8.count > 120 {
            let e = String(s[p...])
            if e.utf8.count <= 60 {
                stamm = String(s[..<p])
                endung = e
            }
        }
        if s.utf8.count > 120 {
            var k = ""
            for c in stamm {
                if k.utf8.count + String(c).utf8.count > 120 - endung.utf8.count { break }
                k.append(c)
            }
            s = k.isEmpty ? "datei" + endung : k + endung
        }
        if s.isEmpty || s == "." || s == ".." { return "datei" }
        return s
    }

    /// Der Name, unter dem ein Dokument gespeichert wird. Programme, Installationspakete und Archive werden abgelehnt. Es zählt der Inhalt: Ein Skript
    /// ist nur Text und bekommt die Endung `.txt`, damit es sich nicht starten lässt. Das gilt auch für HTML und XML: Im Browser geöffnet liefen darin Skripte.
    static func dokumentName(_ vorschlag: String, inhalt: Data) throws -> String {
        let sauber = name(vorschlag), endung = (sauber as NSString).pathExtension.lowercased()
        let erlaubt: [String], ersatz: String?
        switch Datei.art(inhalt) {
        case .pdf: (erlaubt, ersatz) = (["pdf"], "pdf")
        case .rtf: (erlaubt, ersatz) = (["rtf"], "rtf")
        case .text: (erlaubt, ersatz) = (["txt", "md", "csv", "tsv", "json"], "txt")
        case .bild: (erlaubt, ersatz) = (["png", "jpg", "jpeg", "gif", "tif", "tiff", "webp", "heic", "avif"], "png")
        // Dieselben Anfänge haben auch Archive und Installationspakete.
        case .office: (erlaubt, ersatz) = (["docx", "xlsx", "pptx"], nil)
        case .altesOffice: (erlaubt, ersatz) = (["doc", "xls", "ppt"], nil)
        case nil: (erlaubt, ersatz) = ([], nil)
        }
        if erlaubt.contains(endung) { return sauber }
        guard let ersatz else { throw WebPageError.file("Gespeichert werden nur Dokumente (PDF, Office, Text, Bilder), keine Programme und Archive.") }
        return "\(sauber).\(ersatz)"
    }

    /// So viel darf im Ordner insgesamt liegen, damit eine irregeführte KI nicht die Festplatte füllt.
    static let hoechstens = 1_000_000_000

    static func platz(fuer bytes: Int, in ordner: URL) throws {
        guard FileManager.default.fileExists(atPath: ordner.path) else { return }
        let dateien = try FileManager.default.contentsOfDirectory(at: ordner, includingPropertiesForKeys: [.fileSizeKey])
        let belegt = dateien.reduce(0) { $0 + ((try? $1.resourceValues(forKeys: [.fileSizeKey]).fileSize) ?? 0) }
        guard belegt + bytes <= hoechstens else { throw WebPageError.file("Der Ordner „\(ordner.lastPathComponent)“ ist voll (höchstens 1 GB). Erst müssen dort alte Dateien weg.") }
    }

    /// Überschreibt nie, setzt das Warnzeichen „aus dem Internet geladen“ und öffnet die Datei nicht.
    nonisolated static func sichern(_ data: Data, vorschlag: String, quelle: URL, in ordner: URL = Ablage.ordner) throws -> URL {
        var st = stat()
        if lstat(ordner.path, &st) == 0 {
            if (st.st_mode & S_IFMT) == S_IFLNK { throw Fehler.ordnerIstLink }
        } else {
            try FileManager.default.createDirectory(at: ordner, withIntermediateDirectories: true)
        }

        try platz(fuer: data.count, in: ordner)

        let voll = name(vorschlag)
        let (stamm, endung) = voll.lastIndex(of: ".").map { (String(voll[..<$0]), String(voll[$0...])) } ?? (voll, "")

        for i in 1...10_000 {
            // Platz für die Nummer lassen, sonst fällt sie bei langen Namen dem Kürzen zum Opfer.
            var kurz = stamm
            while !kurz.isEmpty, kurz.utf8.count + endung.utf8.count > 110 { kurz.removeLast() }
            let n = i == 1 ? voll : "\(kurz) \(i)\(endung)"
            let url = ordner.appendingPathComponent(n)
            // O_EXCL und O_NOFOLLOW: nie einer alten oder fremden Datei folgen oder sie überschreiben.
            let fd = open(url.path, O_CREAT | O_EXCL | O_NOFOLLOW | O_WRONLY, 0o644)
            if fd < 0 {
                if errno == EEXIST { continue }
                throw POSIXError(POSIXErrorCode(rawValue: errno) ?? .EIO)
            }
            do {
                try quarantaene(url, quelle: quelle)
                try schreiben(fd, data)
            } catch {
                close(fd)
                unlink(url.path)
                throw error
            }
            close(fd)
            return url
        }
        throw POSIXError(.EEXIST)
    }

    /// Quelle ohne Benutzer, Passwort, Suchteil und Anker.
    nonisolated static func quellText(_ quelle: URL) -> String {
        var teile = URLComponents(url: quelle, resolvingAgainstBaseURL: false)
        teile?.user = nil
        teile?.password = nil
        teile?.query = nil
        teile?.fragment = nil
        return teile?.string ?? ""
    }

    nonisolated static func quarantaene(_ url: URL, quelle: URL) throws {
        var werte = URLResourceValues()
        werte.quarantineProperties = [
            kLSQuarantineTypeKey as String: kLSQuarantineTypeWebDownload as String,
            kLSQuarantineAgentNameKey as String: "EVEL Web",
            kLSQuarantineDataURLKey as String: quellText(quelle),
        ]
        var u = url
        try u.setResourceValues(werte)
    }

    nonisolated static func schreiben(_ fd: Int32, _ data: Data) throws {
        try data.withUnsafeBytes { roh in
            var offset = 0
            while offset < roh.count {
                let n = write(fd, roh.baseAddress! + offset, roh.count - offset)
                if n < 0 {
                    if errno == EINTR { continue }
                    throw POSIXError(POSIXErrorCode(rawValue: errno) ?? .EIO)
                }
                offset += n
            }
        }
    }
}
