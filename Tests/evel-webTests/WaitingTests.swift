import Foundation
import XCTest
@testable import evel_web

/// Wann eine Seite als fertig gilt. Ohne Netz: Die Seiten stehen als HTML hier.
@MainActor
final class WaitingTests: XCTestCase {
    private let filler = String(repeating: "Der Tee zieht acht Minuten. ", count: 15)
    /// Takt ohne Zeitgeber: Die bremst WebKit in unsichtbaren Seiten.
    private let clock = """
    <script>const each = (ms, act) => { const c = new MessageChannel(); let next = performance.now() + ms;
    c.port1.onmessage = () => { if (performance.now() >= next) { next += ms; act() } c.port2.postMessage(0) }; c.port2.postMessage(0) }</script>
    """

    func testAPageThatChangesForeverIsReturnedAfterAboutFourSeconds() async throws {
        let html = "<title>Tee</title><p id=a>Start</p>\(clock)<script>let n = 0; each(100, () => { document.getElementById('a').innerText = 'Zähler ' + (n++) })</script>"
        let started = Date()
        let page = try await WebPageReader.read(html: html)
        let elapsed = Date().timeIntervalSince(started)
        XCTAssertTrue(page.isUnsettled)
        XCTAssertGreaterThan(elapsed, 3.5)
        XCTAssertLessThan(elapsed, 7)
        XCTAssertTrue(page.text.contains("Zähler"), page.text)
    }

    func testAPageWithoutScriptsReturnsUnderOneAndAHalfSeconds() async throws {
        let started = Date()
        let page = try await WebPageReader.read(html: "<title>Tee</title><p>\(filler)</p>")
        XCTAssertLessThan(Date().timeIntervalSince(started), 1.5)
        XCTAssertTrue(page.text.contains("acht Minuten"), page.text)
    }

    func testAShellPageWithALaterLongTextReturnsTheLongText() async throws {
        let html = "<title>Tee</title><div id=a>Kurz</div><script>setTimeout(() => { document.getElementById('a').innerText = '\(filler)' }, 800)</script>"
        let page = try await WebPageReader.read(html: html)
        XCTAssertTrue(page.text.contains("acht Minuten"), page.text)
        XCTAssertFalse(page.text.hasPrefix("Kurz"), page.text)
    }

    func testANearlyEmptyPageIsReadOnlyAfterItsTimerFired() async throws {
        let page = try await WebPageReader.read(html: "<title>Tee</title><div id=a>Anmelden</div><script>setTimeout(() => { document.getElementById('a').innerText = '\(filler)' }, 6000)</script>")
        XCTAssertTrue(page.text.contains("acht Minuten"), page.text)
        XCTAssertFalse(page.isUnsettled)
    }

    /// Ein langes Menü lässt eine Seite voll aussehen, deren Inhalt noch fehlt.
    func testALongMenuDoesNotHideThatTheContentIsMissing() async throws {
        let page = try await WebPageReader.read(html: "<title>Tee</title><nav>\(filler)</nav><div id=a>Kurz</div><script>setTimeout(() => { document.getElementById('a').innerText = 'Inhalt. \(filler)' }, 6000)</script>")
        XCTAssertTrue(page.text.contains("Inhalt."), page.text)
    }

    func testANearlyEmptyPageIsReadOnlyAfterItsRequestEnded() async throws {
        // Die Meldungen, die `requestScript` bei einer Abfrage von sechs Sekunden schickt.
        let html = "<title>Tee</title><div id=a>Anmelden</div>\(clock)<script>const tell = n => document.dispatchEvent(new Event(n)); tell('evelweb-start'); let done = false; each(6000, () => { if (done) return; done = true; document.getElementById('a').innerText = '\(filler)'; tell('evelweb-ende') })</script>"
        let page = try await WebPageReader.read(html: html)
        XCTAssertTrue(page.text.contains("acht Minuten"), page.text)
    }

    /// Ob noch etwas kommt, ist bei einem Gerüst mit Skripten nicht zu wissen: immer warnen.
    func testANearlyEmptyPageWithScriptsIsReportedAsPossiblyIncomplete() async throws {
        let withScript = try await WebPageReader.read(html: "<title>Tee</title><p>Anmelden</p><script>let a = 1</script>")
        XCTAssertTrue(withScript.isUnsettled)
        let withoutScript = try await WebPageReader.read(html: "<title>Tee</title><p>Anmelden</p>")
        XCTAssertFalse(withoutScript.isUnsettled)
    }

    func testACancelledTimerDoesNotDelayReading() async throws {
        let started = Date()
        _ = try await WebPageReader.read(html: "<title>Tee</title><p>Anmelden</p><script>clearTimeout(setTimeout(() => {}, 9000))</script>")
        XCTAssertLessThan(Date().timeIntervalSince(started), 3.5)
    }

    func testTextThatArrivesInStepsIsCompleteAfterOneAndAHalfSeconds() async throws {
        // Sechs Stücke im Abstand von 250 ms, das letzte bei 1,5 s.
        let html = "<title>Tee</title><p id=a>Start.</p>\(clock)<script>let k = 0; each(250, () => { if (k === 6) return; k++; document.getElementById('a').innerText += ' Abschnitt ' + k + ' \(filler)' })</script>"
        let page = try await WebPageReader.read(html: html)
        for k in 1...6 {
            XCTAssertTrue(page.text.contains("Abschnitt \(k) "), "Abschnitt \(k) fehlt: \(page.text)")
        }
    }

    /// Die Seite füllt höchstens 500 MB, damit der Test dem Mac nicht schadet.
    func testAPageThatFillsTheMemoryIsStopped() async throws {
        WebPageReader.maxMemory = 250_000_000
        defer { WebPageReader.maxMemory = Datei.speicher }
        let fill = "let n = 0; const a = [], f = () => { if (n++ < 25) { const b = new Uint8Array(2e7); for (let i = 0; i < b.length; i += 4096) b[i] = 1; a.push(b); setTimeout(f, 20) } }; f()"
        for script in ["new Worker(URL.createObjectURL(new Blob([`\(fill)`])))", "for (let i = 0; i < 25; i++) globalThis['a' + i] = new Uint8Array(2e7).fill(1); for (;;);"] {
            do {
                _ = try await WebPageReader.read(html: "<title>Tee</title><p>Tee</p><script>\(script)</script>")
                XCTFail("gelesen: \(script)")
            } catch { XCTAssertTrue((error as? WebPageError)?.message.contains("Arbeitsspeicher") == true, "\(error)") }
        }
        let page = try await WebPageReader.read(html: "<title>Tee</title><p>\(filler)</p>")
        XCTAssertTrue(page.text.contains("acht Minuten"), page.text)
    }

    /// Ohne Grenze hinge der Aufruf für immer.
    func testAnEndlessLoopIsGivenUp() async throws {
        let started = Date()
        do {
            _ = try await WebPageReader.read(html: "<title>Tee</title><p>Tee</p><script>setTimeout(() => { for (;;); }, 200)</script>")
            XCTFail("gelesen")
        } catch { XCTAssertEqual(error as? WebPageError, .timeout) }
        XCTAssertLessThan(Date().timeIntervalSince(started), 20)
    }
}
