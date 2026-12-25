import AppKit
import PDFKit
import Vision

/// Liest den Text fremder Dateien. Geöffnet werden sie nur in einem eigenen, abgeschotteten Prozess: Steckt in einer Datei ein Angriff auf
/// den Leser, kommt er dort weder ins Netz noch an Dateien des Nutzers.
nonisolated enum Datei {
    struct Inhalt: Codable {
        var titel: String?
        var text = ""
        var hinweise: [String] = []
        /// Statt eines Textes: warum die Datei nicht lesbar ist.
        var fehler: Fehler?
    }

    /// Nur diese Sätze kommen an. Ein übernommener Leser könnte sonst über eine Meldung zur KI sprechen, außerhalb des Rahmens für fremden Text.
    enum Fehler: String, Codable {
        case passwort = "Die Datei ist mit einem Passwort geschützt."
        case zuGross = "Die Datei ist entpackt zu groß."
        case unbekannt = "Dieses Dateiformat kann EVEL Web nicht lesen."
        case beschaedigt = "Die Datei ist beschädigt."
        case bildBeschaedigt = "Das Bild ist beschädigt."
        case bildformat = "HEIC- und AVIF-Bilder kann EVEL Web nicht lesen."
        case erkennung = "Die Texterkennung ist fehlgeschlagen."
    }

    enum Art { case pdf, office, altesOffice, rtf, bild, text }

    /// Erkennt die Datei an ihrem Anfang. Name und Angabe des Servers zählen nicht.
    static func art(_ anfang: Data) -> Art? {
        let b = [UInt8](anfang.prefix(1024))
        func beginnt(_ bytes: [UInt8], bei stelle: Int = 0) -> Bool { b.count >= stelle + bytes.count && Array(b[stelle..<stelle + bytes.count]) == bytes }
        if anfang.prefix(1024).range(of: Data("%PDF-".utf8)) != nil { return .pdf }
        if beginnt([0x50, 0x4b, 3, 4]) { return .office }
        if beginnt([0xd0, 0xcf, 0x11, 0xe0]) { return .altesOffice }
        if beginnt(Array("{\\rtf".utf8)) { return .rtf }
        if beginnt([0x89, 0x50, 0x4e, 0x47]) || beginnt([0xff, 0xd8, 0xff]) || beginnt(Array("GIF8".utf8)) || beginnt([0x49, 0x49, 0x2a, 0]) || beginnt([0x4d, 0x4d, 0, 0x2a])
            || (beginnt(Array("RIFF".utf8)) && beginnt(Array("WEBP".utf8), bei: 8)) || ["heic", "heix", "mif1", "avif"].contains(where: { beginnt(Array("ftyp\($0)".utf8), bei: 4) }) { return .bild }
        // Das letzte Zeichen kann mittendrin abgeschnitten sein.
        let istText = !b.isEmpty && !b.contains(0) && (0..<4).contains { String(bytes: b.dropLast($0), encoding: .utf8) != nil }
        return istText ? .text : nil
    }

    // MARK: Im abgeschotteten Prozess

    /// Datei auf der Eingabe, Ergebnis als JSON auf der Ausgabe.
    static func imKaefig() -> Never {
        let inhalt = lies(FileHandle.standardInput.readDataToEndOfFile())
        FileHandle.standardOutput.write((try? JSONEncoder().encode(inhalt)) ?? Data())
        exit(0)
    }

    static func lies(_ daten: Data) -> Inhalt {
        var inhalt = Inhalt()
        switch art(daten) {
        case .pdf: pdf(daten, &inhalt)
        case .office:
            do { (inhalt.titel, inhalt.text) = try Office.markdown(from: daten) } catch { inhalt.fehler = grund(error as? OfficeError) }
        case .altesOffice:
            if let text = try? NSAttributedString(data: daten, options: [.documentType: NSAttributedString.DocumentType.docFormat], documentAttributes: nil) {
                inhalt.text = text.string
            } else {
                do { _ = try Office.markdown(from: daten) } catch { inhalt.fehler = grund(error as? OfficeError) }
            }
        case .rtf: inhalt.text = (try? NSAttributedString(data: daten, options: [.documentType: NSAttributedString.DocumentType.rtf], documentAttributes: nil))?.string ?? ""
        // Diese Formate entschlüsselt macOS in einem Dienst außerhalb des Käfigs, der gesperrt ist: Das Bild käme schwarz heraus.
        case .bild where daten.dropFirst(4).prefix(4) == Data("ftyp".utf8): inhalt.fehler = .bildformat
        case .bild:
            if let quelle = CGImageSourceCreateWithData(daten as CFData, nil), let bild = verkleinert(quelle) {
                if let text = erkenne(bild) { inhalt.text = text } else { inhalt.fehler = .erkennung }
                inhalt.hinweise.append("Text aus einem Bild erkannt, Fehler sind möglich.")
            } else {
                inhalt.fehler = .bildBeschaedigt
            }
        case .text: inhalt.text = String(decoding: daten, as: UTF8.self)
        case nil: inhalt.fehler = .unbekannt
        }
        inhalt.text = String(inhalt.text.prefix(WebPageReader.maxCharacters + 1))
        return inhalt
    }

    private static func grund(_ fehler: OfficeError?) -> Fehler {
        switch fehler {
        case .encrypted: return .passwort
        case .tooLarge: return .zuGross
        case .unsupported: return .unbekannt
        case .damaged, nil: return .beschaedigt
        }
    }

    static let hoechstensErkannteSeiten = 30

    private static func pdf(_ daten: Data, _ inhalt: inout Inhalt) {
        guard let dokument = PDFDocument(data: daten) else { return inhalt.fehler = .beschaedigt }
        guard !dokument.isLocked else { return inhalt.fehler = .passwort }
        // Nicht über `documentAttributes`: PDFKit stürzt dabei ab, wenn der Name einer Angabe kein gültiger Text ist.
        var titel: CGPDFStringRef?
        if let angaben = dokument.documentRef?.info, CGPDFDictionaryGetString(angaben, "Title", &titel), let titel { inhalt.titel = CGPDFStringCopyTextString(titel) as String? }
        var seiten: [String] = [], erkannt: [Int] = [], leer: [Int] = [], versuche = 0, ausgelassen = 0, laenge = 0
        for index in 0..<dokument.pageCount where laenge <= WebPageReader.maxCharacters {
            autoreleasepool {
                guard let seite = dokument.page(at: index) else { return }
                var text = seite.string?.trimmingCharacters(in: .whitespacesAndNewlines) ?? ""
                // Fast kein Text: vermutlich eingescannt, vielleicht mit gedruckter Seitenzahl.
                if text.count < 20 {
                    if versuche >= hoechstensErkannteSeiten { ausgelassen += text.isEmpty ? 1 : 0 } else if let bild = gemalt(seite) {
                        versuche += 1
                        let gelesen = erkenne(bild) ?? ""
                        if gelesen.count > text.count {
                            text = gelesen
                            erkannt.append(index + 1)
                        } else if text.isEmpty { leer.append(index + 1) }
                    }
                }
                if !text.isEmpty { seiten.append("## Seite \(index + 1)\n\n\(text)") }
                laenge += text.count
            }
        }
        inhalt.text = seiten.joined(separator: "\n\n")
        if !erkannt.isEmpty { inhalt.hinweise.append("Text aus Bildern erkannt auf Seite \(erkannt.map(String.init).joined(separator: ", ")), Fehler sind möglich.") }
        if !leer.isEmpty { inhalt.hinweise.append("Kein Text erkannt auf Seite \(leer.map(String.init).joined(separator: ", ")).") }
        if ausgelassen > 0 { inhalt.hinweise.append("Achtung: \(ausgelassen) eingescannte Seiten sind nicht gelesen (höchstens \(hoechstensErkannteSeiten) je Datei).") }
    }

    /// Längste Seite 3000 Punkte: scharf genug für kleine Schrift, und eine riesige Seite sprengt nicht den Speicher.
    private static let bildKante = 3000.0

    private static func gemalt(_ seite: PDFPage) -> CGImage? {
        let rahmen = seite.bounds(for: .cropBox), faktor = min(bildKante / max(rahmen.width, rahmen.height), 4)
        guard rahmen.width >= 1, rahmen.height >= 1, faktor.isFinite else { return nil }
        // `thumbnail` beachtet die Drehung der Seite.
        return seite.thumbnail(of: CGSize(width: rahmen.width * faktor, height: rahmen.height * faktor), for: .cropBox).cgImage(forProposedRect: nil, context: nil, hints: nil)
    }

    private static func verkleinert(_ quelle: CGImageSource) -> CGImage? {
        CGImageSourceCreateThumbnailAtIndex(quelle, 0, [kCGImageSourceCreateThumbnailFromImageAlways: true, kCGImageSourceCreateThumbnailWithTransform: true,
                                                        kCGImageSourceThumbnailMaxPixelSize: bildKante] as CFDictionary)
    }

    /// Nil: Die Erkennung ist gescheitert.
    private static func erkenne(_ bild: CGImage) -> String? {
        let anfrage = VNRecognizeTextRequest()
        anfrage.recognitionLevel = .accurate
        anfrage.recognitionLanguages = ["de-DE", "en-US"]
        anfrage.automaticallyDetectsLanguage = true
        guard (try? VNImageRequestHandler(cgImage: bild).perform([anfrage])) != nil else { return nil }
        return (anfrage.results ?? []).compactMap { $0.topCandidates(1).first?.string }.joined(separator: "\n")
    }

    // MARK: Außerhalb

    /// Das Programm, das mit `--datei-lesen` als abgeschotteter Leser startet.
    @MainActor static var programm = Bundle.main.executablePath
    static let sekunden = 90.0, speicher: UInt64 = 2_000_000_000

    /// Alles ist verboten, was hier nicht steht. Dienste und Treiber braucht nur Apples Texterkennung. Die Namen der Dateien neben dem Programm (nicht ihr
    /// Inhalt) sind lesbar, weil sie sonst still nichts findet. Ohne `process-info*` ließen sich Schlüssel aus der Umgebung anderer Programme lesen,
    /// das verbietet `deny default` nicht von selbst. `/dev` fehlt mit Absicht: Über das Terminal ließen sich dort Befehle eintippen.
    // shortcut: Die Treiber sind die von Macs mit Apple-Chip. Auf Intel-Macs meldet die Texterkennung vermutlich einen Fehler; erweitern, wenn das jemand braucht.
    static func regeln(programm: String) -> String {
        func zitat(_ pfad: String) -> String { "\"" + pfad.replacingOccurrences(of: "\\", with: "\\\\").replacingOccurrences(of: "\"", with: "\\\"") + "\"" }
        let ordner = sequence(first: (programm as NSString).deletingLastPathComponent) { $0 == "/" ? nil : ($0 as NSString).deletingLastPathComponent }
        // Liegt der Leser in einem App-Paket, schaut die Texterkennung in dessen Ordner und findet sonst nichts.
        let paket = programm.range(of: "/Contents/MacOS/").map { "(allow file-read* (subpath \(zitat(String(programm[..<$0.lowerBound])))))" } ?? ""
        return """
        (version 1)(deny default)(deny process-info* (target others))(deny ipc-sysv*)(deny dynamic-code-generation)
        (allow file-read* (literal "/") (subpath "/System") (subpath "/usr/lib") (subpath "/usr/share") (subpath "/Library/Fonts") (subpath "/private/var/db/dyld"))
        (allow file-read-metadata \(ordner.map { "(literal \(zitat($0)))" }.joined(separator: " ")))
        (allow file-read-data (literal \(zitat(ordner.first { _ in true } ?? "/"))))
        (allow file-read* process-exec (literal \(zitat(programm))))
        (allow mach-lookup (global-name "com.apple.appleneuralengine") (global-name "com.apple.bsd.dirhelper") (xpc-service-name "com.apple.MTLCompilerService"))
        (allow iokit-open (iokit-user-client-class "IOSurfaceRootUserClient" "IOSurfaceAcceleratorClient" "AGXDeviceUserClient" "H11ANEInDirectPathClient" "H1xANELoadBalancerDirectPathClient"))
        (allow sysctl-read (sysctl-name-prefix "hw.") (sysctl-name-prefix "kern.os"))
        \(paket)
        """
    }

    @MainActor static func abgeschottet(_ daten: Data) async throws -> Inhalt {
        // Der Käfig kennt nur den echten Pfad, ohne Verknüpfungen.
        guard let programm, let pfad = realpath(programm, nil) else { throw WebPageError.failed("Der abgeschottete Leser fehlt.") }
        defer { free(pfad) }
        let leser = String(cString: pfad)
        let prozess = Process(), eingabe = Pipe(), ausgabe = Pipe()
        prozess.executableURL = URL(fileURLWithPath: "/usr/bin/sandbox-exec")
        prozess.arguments = ["-p", regeln(programm: leser), leser, "--datei-lesen"]
        // Nichts aus der Umgebung weitergeben: Dort stehen oft Schlüssel.
        prozess.environment = ["HOME": "/var/empty"]
        prozess.currentDirectoryURL = URL(fileURLWithPath: "/")
        (prozess.standardInput, prozess.standardOutput, prozess.standardError) = (eingabe, ausgabe, FileHandle.nullDevice)
        // Endet der Leser vorzeitig, soll das Schreiben scheitern und nicht das Programm beenden.
        _ = fcntl(eingabe.fileHandleForWriting.fileDescriptor, F_SETNOSIGPIPE, 1)
        try prozess.run()
        let pid = prozess.processIdentifier
        let waechter = _Concurrency.Task.detached {
            let ende = Date(timeIntervalSinceNow: sekunden)
            while !_Concurrency.Task.isCancelled, Date() < ende, belegt(pid) < speicher { try? await _Concurrency.Task.sleep(nanoseconds: 100_000_000) }
            if !_Concurrency.Task.isCancelled { kill(pid, SIGKILL) }
        }
        defer { waechter.cancel() }
        let antwort = await withTaskCancellationHandler {
            await withCheckedContinuation { continuation in
                DispatchQueue.global().async {
                    try? eingabe.fileHandleForWriting.write(contentsOf: daten)
                    try? eingabe.fileHandleForWriting.close()
                }
                DispatchQueue.global().async {
                    var antwort = Data()
                    // Mehr kann ein ehrlicher Leser nicht liefern.
                    while antwort.count < 20_000_000, let teil = try? ausgabe.fileHandleForReading.read(upToCount: 65536), !teil.isEmpty { antwort += teil }
                    continuation.resume(returning: antwort)
                }
            }
        } onCancel: { kill(pid, SIGKILL) }
        if prozess.isRunning { kill(pid, SIGKILL) }
        if _Concurrency.Task.isCancelled { throw WebPageError.cancelled }
        guard let inhalt = try? JSONDecoder().decode(Inhalt.self, from: antwort) else { throw WebPageError.failed("Die Datei ließ sich nicht sicher öffnen.") }
        if let fehler = inhalt.fehler { throw WebPageError.file(fehler.rawValue) }
        return inhalt
    }

    /// Arbeitsspeicher eines Prozesses in Bytes, 0 wenn nicht lesbar.
    static func belegt(_ pid: pid_t) -> UInt64 {
        var nutzung = rusage_info_v2()
        let ergebnis = withUnsafeMutablePointer(to: &nutzung) { zeiger in
            zeiger.withMemoryRebound(to: rusage_info_t?.self, capacity: 1) { proc_pid_rusage(pid, RUSAGE_INFO_V2, $0) }
        }
        return ergebnis == 0 ? nutzung.ri_phys_footprint : 0
    }
}
