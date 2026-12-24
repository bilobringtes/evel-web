import Network
import WebKit
import XCTest
@testable import evel_web

/// Eine geöffnete Seite darf nichts im eigenen Netz erreichen. Ohne Internet: Die Ziele sind Horchposten auf diesem Mac.
@MainActor
final class HomeNetworkTests: XCTestCase {
    /// Zählt Verbindungen (TCP und UDP) auf einem eigenen Port von 127.0.0.1.
    nonisolated final class Post: @unchecked Sendable {
        private let lock = NSLock()
        private var count = 0
        private var listeners: [NWListener] = []
        private(set) var port: UInt16 = 0
        var hits: Int { lock.withLock { count } }

        init() async throws {
            for parameters in [NWParameters.tcp, .udp] {
                parameters.requiredLocalEndpoint = .hostPort(host: "127.0.0.1", port: NWEndpoint.Port(rawValue: port) ?? .any)
                let listener = try NWListener(using: parameters)
                listener.newConnectionHandler = { [weak self] connection in
                    self?.lock.withLock { self?.count += 1 }
                    connection.cancel()
                }
                await withCheckedContinuation { continuation in
                    listener.stateUpdateHandler = { if case .ready = $0 { continuation.resume() } }
                    listener.start(queue: .global())
                }
                port = listener.port?.rawValue ?? 0
                listeners.append(listener)
            }
        }

        deinit { listeners.forEach { $0.cancel() } }
    }

    /// Wege aus einer Seite heraus; PORT ist der Horchposten.
    private let ways = [
        "localhost": "fetch('https://localhost:PORT/', {mode: 'no-cors'})",
        "localhost mit Punkt": "fetch('https://localhost.:PORT/', {mode: 'no-cors'})",
        "Name mit lokaler Adresse": "fetch('https://geraet.localhost.:PORT/', {mode: 'no-cors'})",
        "Skript": "add('script', {src: 'https://geraet.localhost.:PORT/'})",
        "Rahmen": "add('iframe', {src: 'https://geraet.localhost.:PORT/'})",
        "Vorverbindung": "add('link', {rel: 'preconnect', href: 'https://geraet.localhost.:PORT'})",
        "WebSocket": "new WebSocket('wss://geraet.localhost.:PORT/')",
        "Worker": "new Worker(URL.createObjectURL(new Blob([\"fetch('https://geraet.localhost.:PORT/', {mode: 'no-cors'})\"])))",
        "IP-Adresse": "fetch('https://127.0.0.1:PORT/', {mode: 'no-cors'})",
        "IP-Adresse mit Zugangsdaten": "add('script', {src: 'https://a:b@127.0.0.1:PORT/'})",
        "localhost mit Zugangsdaten": "new WebSocket('wss://a:b@localhost.:PORT/')",
        "Vorverbindung zu IP-Adresse": "add('link', {rel: 'preconnect', href: 'https://127.0.0.1:PORT'})",
        "WebRTC über UDP": "rtc(window, {urls: 'stun:127.0.0.1:PORT'})",
        "WebRTC über TCP": "rtc(window, {urls: 'turn:127.0.0.1:PORT?transport=tcp', username: 'a', credential: 'b'})",
        "WebRTC aus einem Rahmen": "rtc(add('iframe', {}).contentWindow, {urls: 'stun:127.0.0.1:PORT'})",
        "WebTransport": "new WebTransport('https://geraet.localhost.:PORT/')",
    ]

    private func page(_ posts: [String: Post]) -> String {
        let calls = ways.map { "try { \($1.replacingOccurrences(of: "PORT", with: "\(posts[$0]!.port)")) } catch {}" }.joined(separator: "\n")
        return """
        <title>Tee</title><div id=a></div><script>
        const add = (tag, values) => { const e = Object.assign(document.createElement(tag), values); document.body.append(e); return e };
        const rtc = (w, server) => { const c = new w.RTCPeerConnection({iceServers: [server]}); c.createDataChannel('x'); c.setLocalDescription() };
        \(calls)
        setTimeout(() => { a.innerText = 'Fertig.' }, 2000)
        </script>
        """
    }

    private func posts() async throws -> [String: Post] {
        var posts: [String: Post] = [:]
        for name in ways.keys { posts[name] = try await Post() }
        return posts
    }

    func testAPageReachesNothingInTheHomeNetwork() async throws {
        let posts = try await posts()
        let page = try await WebPageReader.read(html: page(posts))
        XCTAssertEqual(page.text, "Fertig.")
        for (name, post) in posts { XCTAssertEqual(post.hits, 0, name) }
    }

    /// Allein, weil ein Klick die ganze Seite verlässt. WebKit verbindet sich dabei, noch bevor es fragt.
    func testAClickReachesNothingInTheHomeNetwork() async throws {
        let post = try await Post(), html = "<title>Tee</title><p>Tee</p><a id=a href='https://127.0.0.1:\(post.port)/'></a><script>a.click()</script>"
        _ = try? await WebPageReader.read(html: html)
        XCTAssertEqual(post.hits, 0)
        let webView = WKWebView(frame: .zero)
        webView.loadHTMLString(html, baseURL: URL(string: "https://example.com/seite"))
        for _ in 0..<100 where post.hits == 0 { try await _Concurrency.Task.sleep(nanoseconds: 100_000_000) }
        XCTAssertGreaterThan(post.hits, 0, "Gegenprobe ohne Schutz")
    }

    func testTheFileLoaderReachesNothingInTheHomeNetwork() async throws {
        let post = try await Post(), url = try XCTUnwrap(URL(string: "https://geraet.localhost.:\(post.port)/tee.pdf"))
        do {
            _ = try await FileLoader.page(at: url, timeout: 5)
            XCTFail("geladen")
        } catch {}
        XCTAssertEqual(post.hits, 0)
        _ = try? await URLSession(configuration: .ephemeral).data(from: url)
        XCTAssertGreaterThan(post.hits, 0, "Gegenprobe ohne Schutz")
    }

    func testTheFileLoaderFollowsNoRedirectIntoTheHomeNetwork() async throws {
        let session = URLSession(configuration: .ephemeral), start = URL(string: "https://example.com/tee.pdf")!
        let task = session.dataTask(with: start), response = try XCTUnwrap(HTTPURLResponse(url: start, statusCode: 302, httpVersion: nil, headerFields: nil))
        for (target, isAllowed) in [("https://127.0.0.1/", false), ("https://192.168.178.1/", false), ("https://[::1]/", false), ("https://geraet.localhost./", false), ("http://192.168.178.1/", false),
                                    ("http://8.8.8.8/", false), ("https://8.8.8.8/", true)] {
            let loader = FileLoader()
            let next = await withCheckedContinuation { answer in
                loader.urlSession(session, task: task, willPerformHTTPRedirection: response, newRequest: URLRequest(url: URL(string: target)!)) { answer.resume(returning: $0) }
            }
            XCTAssertEqual(next != nil, isAllowed, target)
            XCTAssertEqual(loader.refusal, isAllowed ? nil : target == "http://8.8.8.8/" ? .insecure : .localAddress, target)
        }
    }

    /// Die eigene Verbindung nach draußen steht anderen Programmen auf diesem Mac nicht offen.
    func testTheProxyServesOnlyThisProgram() async throws {
        _ = try await PublicProxy.configuration()
        let listener = try await PublicProxy.running?.value, port = try XCTUnwrap(listener?.port)
        for (header, status) in [("", "407"), ("Proxy-Authorization: Basic ZXZlbC13ZWI6ZmFsc2No\r\n", "407"), ("Proxy-Authorization: Basic \(Data("evel-web:\(PublicProxy.password)".utf8).base64EncodedString())\r\n", "403")] {
            let client = NWConnection(host: "127.0.0.1", port: port, using: .tcp)
            client.start(queue: .global())
            client.send(content: Data("CONNECT 127.0.0.1:443 HTTP/1.1\r\n\(header)\r\n".utf8), completion: .contentProcessed { _ in })
            let answer: Data? = await withCheckedContinuation { done in client.receive(minimumIncompleteLength: 12, maximumLength: 200) { data, _, _, _ in done.resume(returning: data) } }
            XCTAssertTrue(String(decoding: answer ?? Data(), as: UTF8.self).hasPrefix("HTTP/1.1 \(status)"), header)
            client.cancel()
        }
    }

    /// Gegenprobe: Ohne Schutz kommt jeder dieser Wege an. Sonst bewiesen null Verbindungen nichts.
    func testWithoutProtectionEveryWayArrives() async throws {
        let posts = try await posts()
        let configuration = WKWebViewConfiguration()
        configuration.websiteDataStore = .nonPersistent()
        let webView = WKWebView(frame: CGRect(x: 0, y: 0, width: 800, height: 600), configuration: configuration)
        webView.loadHTMLString(page(posts), baseURL: URL(string: "https://example.com/seite"))
        for _ in 0..<100 where posts.values.contains(where: { $0.hits == 0 }) { try await _Concurrency.Task.sleep(nanoseconds: 100_000_000) }
        for (name, post) in posts { XCTAssertGreaterThan(post.hits, 0, name) }
    }
}
