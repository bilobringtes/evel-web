import AppKit
import PDFKit
import XCTest
@testable import evel_web

/// Fremde Dateien: erkennen, abgeschottet lesen, ablegen. Ohne Netz.
@MainActor
final class DateiTests: XCTestCase {
    private var ordner: URL!

    override func setUp() async throws {
        Datei.programm = Bundle(for: Self.self).bundleURL.deletingLastPathComponent().appendingPathComponent("evel-web").path
        ordner = FileManager.default.temporaryDirectory.appendingPathComponent("evel-web-test-\(UUID().uuidString)", isDirectory: true)
        try FileManager.default.createDirectory(at: ordner, withIntermediateDirectories: true)
        // Ohne die Verknüpfung /var: Die scheitert sonst schon am Leseverbot, und das Schreibverbot bliebe ungeprüft.
        ordner = URL(fileURLWithPath: String(cString: realpath(ordner.path, nil)), isDirectory: true)
    }

    override func tearDown() async throws { try FileManager.default.removeItem(at: ordner) }

    private func bild(_ text: String) -> NSBitmapImageRep {
        let feld = NSTextField(labelWithString: text)
        (feld.font, feld.frame, feld.drawsBackground) = (.systemFont(ofSize: 28), NSRect(x: 0, y: 0, width: 700, height: 200), true)
        (feld.backgroundColor, feld.textColor) = (.white, .black)
        let bild = feld.bitmapImageRepForCachingDisplay(in: feld.bounds)!
        feld.cacheDisplay(in: feld.bounds, to: bild)
        return bild
    }

    private func pdf(_ text: String) -> Data {
        let ansicht = NSTextView(frame: CGRect(x: 0, y: 0, width: 400, height: 200))
        ansicht.string = text
        return ansicht.dataWithPDF(inside: ansicht.bounds)
    }

    func testFilesAreRecognizedByTheirContent() {
        let faelle: [(Data, Datei.Art?)] = [
            (Data("\n%PDF-1.7".utf8), .pdf), (Data("PK\u{3}\u{4}…".utf8), .office), (Data([0xd0, 0xcf, 0x11, 0xe0]), .altesOffice), (Data("{\\rtf1".utf8), .rtf),
            (Data([0x89, 0x50, 0x4e, 0x47]), .bild), (Data("RIFF1234WEBP".utf8), .bild), (Data("Äpfel;Birnen".utf8), .text), (Data("Ä".utf8.prefix(1) + [0]), nil),
            (Data([0xcf, 0xfa, 0xed, 0xfe]), nil), (Data(), nil), (Data(String(repeating: "ä", count: 600).utf8).dropFirst(0).prefix(1023), .text),
        ]
        for (daten, art) in faelle { XCTAssertEqual(Datei.art(daten), art, String(decoding: daten.prefix(12), as: UTF8.self)) }
    }

    func testTextIsReadInsideTheCage() async throws {
        let seiten = PDFDocument(data: pdf("Datenblatt: 150 ml, acht Minuten."))!, gescannt = NSImage(size: NSSize(width: 700, height: 200))
        gescannt.addRepresentation(bild("Ziehzeit neun Minuten"))
        seiten.insert(PDFPage(image: gescannt)!, at: 1)
        let gemischt = try await Datei.abgeschottet(seiten.dataRepresentation()!)
        XCTAssertTrue(gemischt.text.contains("acht Minuten") && gemischt.text.contains("neun Minuten"), gemischt.text)
        XCTAssertTrue(gemischt.hinweise.contains { $0.contains("Seite 2,") }, "\(gemischt.hinweise)")

        let png = try await Datei.abgeschottet(bild("Kamillentee").representation(using: .png, properties: [:])!)
        XCTAssertTrue(png.text.contains("Kamillentee"), png.text)

        let rtf = NSAttributedString(string: "Grüner Tee"), alles = NSRange(location: 0, length: rtf.length)
        for art in [NSAttributedString.DocumentType.rtf, .docFormat, .officeOpenXML] {
            let text = try await Datei.abgeschottet(rtf.data(from: alles, documentAttributes: [.documentType: art])).text
            XCTAssertTrue(text.contains("Grüner Tee"), "\(art): \(text)")
        }
    }

    /// Liegt der Leser in einem App-Paket, muss er dessen Ordner lesen dürfen. Sonst findet die Texterkennung nichts.
    func testTextInImagesIsReadWhenTheReaderIsInsideAnAppBundle() async throws {
        let inhalt = ordner.appendingPathComponent("Leser.xpc/Contents"), leser = inhalt.appendingPathComponent("MacOS/evel-web")
        try FileManager.default.createDirectory(at: leser.deletingLastPathComponent(), withIntermediateDirectories: true)
        try FileManager.default.copyItem(atPath: XCTUnwrap(Datei.programm), toPath: leser.path)
        try PropertyListSerialization.data(fromPropertyList: ["CFBundleIdentifier": "leser", "CFBundleExecutable": "evel-web"], format: .xml, options: 0).write(to: inhalt.appendingPathComponent("Info.plist"))
        Datei.programm = leser.path
        let png = try await Datei.abgeschottet(bild("Kamillentee").representation(using: .png, properties: [:])!)
        XCTAssertTrue(png.text.contains("Kamillentee"), png.text)
    }

    func testDamagedAndLockedFilesGiveAnHonestError() async throws {
        let gesperrt = PDFDocument(data: pdf("Geheim"))!, ziel = ordner.appendingPathComponent("gesperrt.pdf")
        gesperrt.write(to: ziel, withOptions: [.userPasswordOption: "x", .ownerPasswordOption: "y"])
        for (daten, grund) in [(try Data(contentsOf: ziel), "Passwort"), (Data("%PDF-1.7 kaputt".utf8), "beschädigt"), (Data("PK\u{3}\u{4} kaputt".utf8), "beschädigt"),
                               (Data([0x89, 0x50, 0x4e, 0x47, 1, 2, 3]), "beschädigt")] {
            do {
                _ = try await Datei.abgeschottet(daten)
                XCTFail(grund)
            } catch { XCTAssertTrue((error as? WebPageError)?.message.contains(grund) == true, "\(grund): \(error)") }
        }
    }

    /// Was ein Angriff aus einer Datei heraus versuchen würde, mit denselben Regeln, aber mit Programmen des Systems. Ohne Käfig muss jeder Weg gelingen.
    func testNothingGetsOutOfTheCage() async throws {
        let geheim = ordner.appendingPathComponent("geheim.txt"), neu = ordner.appendingPathComponent("neu.txt")
        try Data("geheim".utf8).write(to: geheim)
        let post = try await HomeNetworkTests.Post()
        // Ein eigenes Terminal: Von dort ließen sich sonst Eingaben mitlesen und Befehle eintippen.
        var haupt: Int32 = 0, neben: Int32 = 0
        XCTAssertEqual(openpty(&haupt, &neben, nil, nil, nil), 0)
        defer { close(haupt); close(neben) }
        let wege: [(String, [String])] = [
            ("/bin/cat", [geheim.path]), ("/bin/ls", [NSHomeDirectory()]), ("/bin/dd", ["if=/dev/zero", "of=\(neu.path)", "count=1"]), ("/bin/rm", [geheim.path]),
            ("/usr/bin/nc", ["-z", "-w", "2", "127.0.0.1", "\(post.port)"]), ("/usr/bin/env", ["/bin/ls", "/"]), ("/bin/bash", ["-c", "(true) && /usr/bin/true"]),
            ("/usr/bin/dscl", [".", "-list", "/Users"]), ("/bin/stty", ["-f", String(cString: ttyname(neben))]),
        ]
        for (programm, werte) in wege {
            XCTAssertNotEqual(try start(programm, werte, imKaefig: true), 0, "\(programm) \(werte)")
        }
        XCTAssertEqual(post.hits, 0)
        XCTAssertTrue(FileManager.default.fileExists(atPath: geheim.path))
        for (programm, werte) in wege where programm != "/bin/rm" {
            XCTAssertEqual(try start(programm, werte, imKaefig: false), 0, "Gegenprobe: \(programm) \(werte)")
        }
        // Kein Programm des Systems prüft das für sich allein: Ohne diese Zeile sind Aufruf und Umgebung fremder Programme lesbar, samt Schlüsseln.
        XCTAssertTrue(Datei.regeln(programm: "/x").contains("(deny process-info* (target others))"))
        // Gegenprobe für den Käfig selbst: Harmloses läuft darin.
        XCTAssertEqual(try start("/bin/cat", ["/System/Library/CoreServices/SystemVersion.plist"], imKaefig: true), 0)
    }

    private func start(_ programm: String, _ werte: [String], imKaefig: Bool) throws -> Int32 {
        let prozess = Process()
        prozess.executableURL = URL(fileURLWithPath: imKaefig ? "/usr/bin/sandbox-exec" : programm)
        prozess.arguments = (imKaefig ? ["-p", Datei.regeln(programm: programm), programm] : []) + werte
        (prozess.standardOutput, prozess.standardError) = (FileHandle.nullDevice, FileHandle.nullDevice)
        try prozess.run()
        prozess.waitUntilExit()
        return prozess.terminationStatus
    }

    /// Ein ungültiger Name in den Angaben ließ PDFKit abstürzen.
    func testBrokenPDFDetailsDoNotStopReading() async throws {
        let inhalt = "BT /F1 24 Tf 20 100 Td (Acht Minuten) Tj ET"
        let teile = ["<</Type/Catalog/Pages 2 0 R>>", "<</Type/Pages/Kids[3 0 R]/Count 1>>", "<</Type/Page/Parent 2 0 R/MediaBox[0 0 400 200]/Contents 4 0 R/Resources<</Font<</F1 5 0 R>>>>>>",
                     "<</Length \(inhalt.utf8.count)>>stream\n\(inhalt)\nendstream", "<</Type/Font/Subtype/Type1/BaseFont/Helvetica>>", "<</Title(Tee)/A#FF(x)>>"]
        var text = "%PDF-1.4\n", stellen = ""
        for (nummer, teil) in teile.enumerated() {
            stellen += String(format: "%010d 00000 n \n", text.utf8.count)
            text += "\(nummer + 1) 0 obj\n\(teil)\nendobj\n"
        }
        text += "xref\n0 7\n0000000000 65535 f \n\(stellen)trailer<</Size 7/Root 1 0 R/Info 6 0 R>>\nstartxref\n\(text.utf8.count)\n%%EOF"
        let gelesen = try await Datei.abgeschottet(Data(text.utf8))
        XCTAssertTrue(gelesen.text.contains("Acht Minuten"), gelesen.text)
        XCTAssertEqual(gelesen.titel, "Tee")
    }

    func testOnlyDocumentsAreSaved() throws {
        let zip = Data("PK\u{3}\u{4}".utf8), ole = Data([0xd0, 0xcf, 0x11, 0xe0]), programm = Data([0xcf, 0xfa, 0xed, 0xfe]), pdf = Data("%PDF-1.7".utf8), skript = Data("#!/bin/sh\n".utf8)
        for (name, inhalt, erwartet) in [("tee.pdf", pdf, "tee.pdf"), ("Tee.PDF", pdf, "Tee.PDF"), ("laden.php", pdf, "laden.php.pdf"), ("tee.docx", zip, "tee.docx"), ("tee.xls", ole, "tee.xls"),
                                         ("tee.csv", Data("a;b".utf8), "tee.csv"), ("tee.html", Data("<p>Tee".utf8), "tee.html.txt"), ("tee.xml", Data("<a/>".utf8), "tee.xml.txt"), ("tee.command", skript, "tee.command.txt"), ("tee.sh", skript, "tee.sh.txt"), ("tee", skript, "tee.txt")] {
            XCTAssertEqual(try Ablage.dokumentName(name, inhalt: inhalt), erwartet)
        }
        for (name, inhalt) in [("tee.zip", zip), ("tee.app", zip), ("tee.jar", zip), ("tee.docm", zip), ("tee.msi", ole), ("tee", programm), ("tee.pdf", programm), ("tee.pkg", Data("xar!\0".utf8)), ("tee.dmg", Data([0, 1]))] {
            XCTAssertThrowsError(try Ablage.dokumentName(name, inhalt: inhalt), name)
        }
    }

    func testTheFolderHasATotalLimit() throws {
        let quelle = URL(string: "https://example.com/tee.txt")!, gross = ordner.appendingPathComponent("gross.pdf")
        FileManager.default.createFile(atPath: gross.path, contents: nil)
        let datei = try FileHandle(forWritingTo: gross)
        // Belegt nur dem Namen nach Platz auf der Festplatte.
        try datei.truncate(atOffset: UInt64(Ablage.hoechstens - 3))
        XCTAssertNoThrow(try Ablage.sichern(Data("neu".utf8), vorschlag: "tee.txt", quelle: quelle, in: ordner))
        XCTAssertThrowsError(try Ablage.sichern(Data("1".utf8), vorschlag: "tee.txt", quelle: quelle, in: ordner)) { XCTAssertTrue(($0 as? WebPageError)?.message.contains("voll") == true) }
        XCTAssertEqual(try FileManager.default.contentsOfDirectory(atPath: ordner.path).sorted(), ["gross.pdf", "tee.txt"])
    }

    func testAStuckReaderIsStopped() async throws {
        Datei.programm = "/usr/bin/yes"
        let beginn = Date()
        do {
            _ = try await Datei.abgeschottet(Data("x".utf8))
            XCTFail("gelesen")
        } catch {}
        XCTAssertLessThan(Date().timeIntervalSince(beginn), 20)
    }

    func testSavingNeverOverwritesFollowsOrMarksExecutable() throws {
        let quelle = URL(string: "https://nutzer:wort@example.com/tee.pdf?schluessel=1")!, opfer = ordner.appendingPathComponent("opfer")
        try Data("alt".utf8).write(to: opfer)
        try FileManager.default.createSymbolicLink(at: ordner.appendingPathComponent("tee.pdf"), withDestinationURL: opfer)
        let ziel = try Ablage.sichern(Data("neu".utf8), vorschlag: "../../tee.pdf", quelle: quelle, in: ordner)
        XCTAssertEqual(ziel.lastPathComponent, "tee 2.pdf")
        XCTAssertEqual(try Data(contentsOf: opfer), Data("alt".utf8))
        XCTAssertFalse(FileManager.default.isExecutableFile(atPath: ziel.path))
        XCTAssertNotNil(try ziel.resourceValues(forKeys: [.quarantinePropertiesKey]).quarantineProperties, "Warnzeichen von macOS")
        XCTAssertEqual(Ablage.quellText(quelle), "https://example.com/tee.pdf")
        for (name, erwartet) in [("../../.ssh/authorized_keys", "authorized_keys"), ("a/b\\c:d.pdf", "d.pdf"), ("\u{202e}fdp.exe", "fdp.exe"), ("..", "datei"), ("", "datei"), (".zshrc", "zshrc")] {
            XCTAssertEqual(Ablage.name(name), erwartet)
        }
        // Auch ein überlanger Name bekommt eine Nummer, die beim Kürzen nicht verschwindet.
        for lang in [String(repeating: "ü", count: 300) + ".pdf", "a." + String(repeating: "b", count: 117)] {
            XCTAssertNotEqual(try Ablage.sichern(Data("1".utf8), vorschlag: lang, quelle: quelle, in: ordner), try Ablage.sichern(Data("2".utf8), vorschlag: lang, quelle: quelle, in: ordner)) }
    }
}
