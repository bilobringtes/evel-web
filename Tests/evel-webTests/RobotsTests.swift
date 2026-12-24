import Foundation
import XCTest
@testable import evel_web

/// Die robots.txt-Regeln nach RFC 9309. Ohne Netz: Die Dateien stehen als Text hier.
final class RobotsTests: XCTestCase {
    private let me = WebPageReader.product

    private func allowed(_ robots: String, _ path: String) -> Bool {
        RobotsRules(robots, product: me).allows(URL(string: "https://example.com" + path)!)
    }

    // Jede Zeile: Regeln, Pfad, erlaubt?, Grund.
    func testRulesDecideWhetherAPathIsAllowed() {
        let rfc = "user-agent: *\nallow: /p\ndisallow: /"
        let twoGroups = "user-agent: evel-web\ndisallow: /a\n\nuser-agent: evel-web\ndisallow: /b"
        let afterRule = "user-agent: evel-web\ndisallow: /a\nuser-agent: other\ndisallow: /b"
        let cases: [(robots: String, path: String, expected: Bool, reason: String)] = [
            // Grundlagen
            ("", "/x", true, "empty robots allows all"),
            ("user-agent: *\ndisallow: /", "/x", false, "star disallow all"),
            ("user-agent: *\ndisallow: /", "/robots.txt", true, "robots.txt always allowed"),
            ("user-agent: other\ndisallow: /", "/x", true, "no matching group: allowed"),
            // RFC 9309: der längste Treffer gewinnt
            (rfc, "/p", true, "RFC: allow /p beats disallow /"),
            (rfc, "/page", true, "RFC: /page allowed"),
            (rfc, "/folder/x", false, "RFC: /folder disallowed"),
            // Eigene Gruppe gegen "*"
            ("user-agent: *\ndisallow: /\nuser-agent: evel-web\nallow: /", "/x", true, "own group overrides star disallow"),
            ("user-agent: *\nallow: /\nuser-agent: evel-web\ndisallow: /private", "/private/a", false, "own group rule applies"),
            ("user-agent: *\nallow: /\nuser-agent: evel-web\ndisallow: /private", "/x", true, "own group ignores star rules"),
            ("user-agent: *\ndisallow: /\nuser-agent: evel-web\ndisallow: /private", "/x", true, "own group ignores star disallow all"),
            ("user-agent: *\ndisallow: /x\nuser-agent: evel\nallow: /", "/x", false, "agent name must be equal, not a prefix"),
            // Zwei Gruppen für denselben Namen ergeben zusammen eine Liste
            (twoGroups, "/a", false, "two groups: /a disallowed"),
            (twoGroups, "/b", false, "two groups: /b disallowed"),
            (twoGroups, "/c", true, "two groups: /c allowed"),
            ("user-agent: foo\nuser-agent: evel-web\ndisallow: /r", "/r", false, "consecutive user-agent lines share one group"),
            (afterRule, "/b", true, "user-agent after rule starts new group"),
            // Groß- und Kleinschreibung, nur der Name ohne Version
            ("User-Agent: EVEL-WEB\nDisallow: /k", "/k", false, "agent match is case-insensitive"),
            ("user-agent: evel-web/1.0\ndisallow: /k", "/k", false, "agent value uses leading token only"),
            // Gleich lange Treffer und das längste Muster
            ("user-agent: *\ndisallow: /p\nallow: /p", "/p", true, "tie: allow wins"),
            ("user-agent: *\ndisallow: /p\nallow: /page", "/pa", false, "shorter rule still applies"),
            ("user-agent: *\ndisallow: /p\nallow: /page", "/page.html", true, "longer allow wins"),
            // Leere Werte
            ("user-agent: *\ndisallow:", "/x", true, "empty disallow is no rule"),
            ("user-agent: evel-web\ndisallow:\nuser-agent: *\ndisallow: /", "/x", true, "empty disallow still ends the user-agent list"),
            // Zeilenenden, BOM, Kommentare
            ("User-agent: *\r\nDisallow: /private\r\n", "/private/a", false, "CRLF file"),
            ("User-agent: *\r\nDisallow: /private\r\n", "/public", true, "CRLF file: other path allowed"),
            ("user-agent: *\rdisallow: /x\r", "/x", false, "CR-only line endings"),
            ("\u{FEFF}user-agent: *\ndisallow: /z", "/z", false, "BOM stripped"),
            ("  User-Agent :  *  # all\n# note\n  disallow :  /c   # trailing", "/c/d", false, "spacing and comments"),
            ("  User-Agent :  *  # all\n# note\n  disallow :  /c   # trailing", "/d", true, "comment text is not a rule"),
            // Regeln vor der ersten user-agent-Zeile zählen nicht
            ("disallow: /\nuser-agent: *\nallow: /", "/x", true, "rule before user-agent ignored"),
            // Unbekannte Zeilen beenden keine Gruppe
            ("user-agent: evel-web\ncrawl-delay: 5\nsitemap: https://example.com/s.xml\ndisallow: /q", "/q", false, "unknown lines keep the group"),
            ("user-agent: foo\nfoo-bar: 1\nuser-agent: evel-web\ndisallow: /r", "/r", false, "unknown key between user-agent lines"),
            // Platzhalter "*" und "$"
            ("user-agent: *\ndisallow: /a*/b", "/aa/c/b", false, "star in the middle"),
            ("user-agent: *\ndisallow: /a*/b", "/aa/c", true, "star in the middle: no match"),
            ("user-agent: *\ndisallow: /*.php", "/x/y.php", false, "star then suffix"),
            ("user-agent: *\ndisallow: /*.php", "/x.html", true, "star then suffix: other file"),
            ("user-agent: *\ndisallow: /*.php$", "/a.php", false, "$ matches end"),
            ("user-agent: *\ndisallow: /*.php$", "/a.php?x=1", true, "$ does not match query"),
            ("user-agent: *\ndisallow: /*.php$", "/a.php5", true, "$ does not match longer name"),
            ("user-agent: *\ndisallow: /*ab$", "/aab", false, "$ with star backtrack"),
            ("user-agent: *\ndisallow: /*ab$", "/abx", true, "$ with star: mismatch at end"),
            ("user-agent: *\ndisallow: /a*a$", "/aa", false, "star may be empty before last piece"),
            ("user-agent: *\ndisallow: /a$b", "/a$b", false, "$ in the middle is literal"),
            ("user-agent: *\ndisallow: /a$b", "/ab", true, "$ in the middle: no match"),
            // Abfragezeichenfolge
            ("user-agent: *\ndisallow: /s?q=", "/s?q=1", false, "query is matched"),
            ("user-agent: *\ndisallow: /s?q=", "/s?x=1", true, "other query allowed"),
            ("user-agent: *\ndisallow: /s?q=", "/s", true, "path without query allowed"),
            // Leerer Pfad ist "/"
            ("user-agent: *\ndisallow: /", "", false, "empty path is /"),
            // Nicht-ASCII
            ("user-agent: *\ndisallow: /Müller", "/Müller", false, "umlaut path disallowed"),
            ("user-agent: *\ndisallow: /Müller", "/Muller", true, "umlaut rule: plain path allowed"),
            ("user-agent: *\ndisallow: /%C3%BC", "/ü", false, "encoded pattern matches decoded URL"),
        ]
        for c in cases {
            XCTAssertEqual(allowed(c.robots, c.path), c.expected, c.reason)
        }
    }

    /// Keine Website ist ausgenommen, auch nicht für direkt genannte Dateien.
    @MainActor func testNoSiteIsExempt() async throws {
        Robots.known["https://github.com/robots.txt"] = (RobotsRules("user-agent: *\ndisallow: /*/raw/", product: me), Date())
        let isAllowed = try await Robots.allow(URL(string: "https://github.com/a/b/raw/main/x.pdf")!)
        XCTAssertFalse(isAllowed)
    }

    /// Auch das Ziel einer Umleitung muss erlaubt sein.
    @MainActor func testTheFileLoaderAsksForTheRulesOfARedirectTarget() async throws {
        let session = URLSession(configuration: .ephemeral), start = URL(string: "https://example.com/tee.pdf")!
        let task = session.dataTask(with: start), response = try XCTUnwrap(HTTPURLResponse(url: start, statusCode: 302, httpVersion: nil, headerFields: nil))
        Robots.known["https://8.8.8.8/robots.txt"] = (RobotsRules("user-agent: *\ndisallow: /zu", product: me), Date())
        for (path, obeys, isAllowed) in [("zu/a.pdf", true, false), ("auf/a.pdf", true, true), ("zu/a.pdf", false, true)] {
            let loader = FileLoader(obeysRobots: obeys)
            let next = await withCheckedContinuation { answer in
                loader.urlSession(session, task: task, willPerformHTTPRedirection: response, newRequest: URLRequest(url: URL(string: "https://8.8.8.8/" + path)!)) { answer.resume(returning: $0) }
            }
            XCTAssertEqual(next != nil, isAllowed, path)
            XCTAssertEqual(loader.refusal, isAllowed ? nil : .disallowed, path)
        }
    }

    /// Umleitung beim Lesen: Jedes neue Ziel muss erlaubt, öffentlich und verschlüsselt sein. WebKit fragt dafür bei jeder Art von Umleitung dieselbe Stelle.
    @MainActor func testTheReaderChecksEveryRedirectTarget() async throws {
        for host in ["example.com", "8.8.8.8"] { Robots.known["https://\(host)/robots.txt"] = (RobotsRules("user-agent: *\ndisallow: /zu", product: me), Date()) }
        for (target, expected) in [("https://8.8.8.8/zu/a", WebPageError.disallowed), ("http://8.8.8.8/auf", .insecure), ("http://192.168.178.1/", .localAddress), ("https://192.168.178.1/", .localAddress)] {
            do {
                let page = try await WebPageReader.read(html: "<title>Tee</title><script>location = '\(target)'</script><p>Tee</p>", obeysRobots: true)
                XCTFail("\(target): \(page.text)")
            } catch { XCTAssertEqual(error as? WebPageError, expected, target) }
        }
    }

    func testAgentNameInLowerCaseMatchesToo() {
        XCTAssertFalse(RobotsRules("User-Agent: EVEL-WEB\nDisallow: /k", product: "evel-web").allows(URL(string: "https://example.com/k")!))
    }

    /// Fünftausend Sterne gegen einen 2000 Zeichen langen Pfad: darf nicht hängen.
    func testManyStarsFinishQuickly() {
        let noMatch = "user-agent: *\ndisallow: /" + String(repeating: "*a", count: 5000)
        let match = "user-agent: *\ndisallow: /" + String(repeating: "*", count: 5000) + "z"
        let path = "/" + String(repeating: "a", count: 2000)
        let started = Date()
        XCTAssertTrue(allowed(noMatch, path), "5000 stars without match: allowed")
        XCTAssertFalse(allowed(match, path + "z"), "5000 stars with match: disallowed")
        XCTAssertLessThan(Date().timeIntervalSince(started), 1.0, "5000 stars finish in under 1 second")
    }
}
