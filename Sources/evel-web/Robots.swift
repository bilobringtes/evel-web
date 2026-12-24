import Foundation

/// Holt und merkt sich die Regeln, die ein Anbieter automatischen Lesern gibt. Sie gelten für die gelesene Seite selbst,
/// nicht für Skripte und andere Teile, die sie nachlädt.
enum Robots {
    static var known: [String: (rules: RobotsRules, readAt: Date)] = [:]

    /// Wirft, wenn der Anbieter nicht antwortet.
    static func allow(_ url: URL) async throws -> Bool {
        guard var parts = URLComponents(url: url, resolvingAgainstBaseURL: false) else { return false }
        (parts.path, parts.query, parts.fragment) = ("/robots.txt", nil, nil)
        guard let address = parts.url else { return false }
        if let entry = known[address.absoluteString], entry.readAt.timeIntervalSinceNow > -3600 { return entry.rules.allows(url) }
        let (data, response) = try await FileLoader.load(address, timeout: 8, maxBytes: 500_000)
        // Nach RFC 9309 gilt: Gibt es keine Datei (4xx), ist alles erlaubt. Ist der Anbieter gestört (5xx), wird nicht gelesen.
        if response.statusCode >= 500 { throw WebPageError.status(response.statusCode) }
        let rules = RobotsRules(response.statusCode == 200 ? String(decoding: data, as: UTF8.self) : "", product: WebPageReader.product)
        if known.count >= 200 { known.removeAll() }
        known[address.absoluteString] = (rules, Date())
        return rules.allows(url)
    }
}

/// Die Regeln einer robots.txt nach RFC 9309. Ohne reguläre Ausdrücke, damit eine böswillige Datei das Programm nicht aufhält.
nonisolated struct RobotsRules: Sendable {
    private struct Rule: Sendable {
        let allow: Bool
        let anchored: Bool      // Muster endet mit "$"
        let pieces: [[UInt8]]   // Muster an "*" geteilt, mindestens ein Stück
        let length: Int         // Bytes des Musters: Das längste passende gewinnt.

        init?(_ value: String, allow: Bool) {
            if value.isEmpty { return nil }
            let encoded = percentEncodeNonASCII(value)
            var bytes = encoded
            let isAnchored = bytes.last == 36   // "$"
            if isAnchored { bytes.removeLast() }
            var parts: [[UInt8]] = [[]]
            for b in bytes {
                if b == 42 { parts.append([]) } else { parts[parts.count - 1].append(b) }   // "*"
            }
            self.allow = allow
            self.anchored = isAnchored
            self.pieces = parts
            self.length = encoded.count
        }

        // Die früheste Fundstelle je Stück genügt: Sie lässt den folgenden Stücken am meisten Platz.
        func matches(_ text: [UInt8]) -> Bool {
            let first = pieces[0]
            guard startsAt(0, with: first, in: text) else { return false }
            if pieces.count == 1 { return !anchored || first.count == text.count }
            var pos = first.count
            for middle in pieces[1..<(pieces.count - 1)] {
                guard let found = indexOf(middle, in: text, from: pos) else { return false }
                pos = found + middle.count
            }
            let last = pieces[pieces.count - 1]
            if anchored {
                let start = text.count - last.count
                return start >= pos && startsAt(start, with: last, in: text)
            }
            return indexOf(last, in: text, from: pos) != nil
        }
    }

    private struct Group {
        var agents: [String] = []
        var rules: [Rule] = []
    }

    private let rules: [Rule]

    init(_ text: String, product: String) {
        let body = text.hasPrefix("\u{FEFF}") ? String(text.dropFirst()) : text
        let me = product.lowercased()
        var groups: [Group] = []
        var inRules = false

        // "\r\n" ist in Swift ein einziges Zeichen, deshalb isNewline.
        for raw in body.split(whereSeparator: \.isNewline) {
            var line = raw
            if let hash = line.firstIndex(of: "#") { line = line[..<hash] }
            guard let colon = line.firstIndex(of: ":") else { continue }
            let key = String(line[..<colon]).trimmingCharacters(in: .whitespaces).lowercased()
            let value = String(line[line.index(after: colon)...]).trimmingCharacters(in: .whitespaces)
            switch key {
            case "user-agent":
                if groups.isEmpty || inRules {
                    groups.append(Group())
                    inRules = false
                }
                groups[groups.count - 1].agents.append(agentToken(value).lowercased())
            case "allow", "disallow":
                guard !groups.isEmpty else { continue }
                inRules = true
                if let rule = Rule(value, allow: key == "allow") {
                    groups[groups.count - 1].rules.append(rule)
                }
            default:
                continue   // Unbekannte Zeilen beenden keine Gruppe.
            }
        }

        // Eigene Regeln gehen vor; "*" gilt nur, wenn es keine gibt.
        let own = groups.filter { $0.agents.contains(me) }
        let chosen = own.isEmpty ? groups.filter { $0.agents.contains("*") } : own
        rules = chosen.flatMap { $0.rules }
    }

    func allows(_ url: URL) -> Bool {
        let parts = URLComponents(url: url, resolvingAgainstBaseURL: false)
        var path = parts?.percentEncodedPath ?? ""
        if path.isEmpty { path = "/" }
        if path == "/robots.txt" { return true }
        var target = path
        if let query = parts?.percentEncodedQuery { target += "?" + query }
        let bytes = percentEncodeNonASCII(target)

        var best: Rule?
        for rule in rules where rule.matches(bytes) {
            guard let current = best else { best = rule; continue }
            if rule.length > current.length || (rule.length == current.length && rule.allow) {
                best = rule
            }
        }
        return best?.allow ?? true
    }
}

// Jedes Byte außerhalb von ASCII wird zu %XX. Vorhandenes %XX bleibt.
private nonisolated func percentEncodeNonASCII(_ s: String) -> [UInt8] {
    let hex = Array("0123456789ABCDEF".utf8)
    var out: [UInt8] = []
    out.reserveCapacity(s.utf8.count)
    for b in s.utf8 {
        if b < 0x80 {
            out.append(b)
        } else {
            out += [37, hex[Int(b >> 4)], hex[Int(b & 0x0F)]]   // 37 = "%"
        }
    }
    return out
}

// Nur der Name ohne Version: "evel-web/1.0" wird "evel-web".
private nonisolated func agentToken(_ value: String) -> String {
    if value == "*" { return "*" }
    return String(value.prefix(while: { c in
        c.isASCII && (c.isLetter || c.isNumber || c == "_" || c == "-")
    }))
}

private nonisolated func startsAt(_ i: Int, with p: [UInt8], in t: [UInt8]) -> Bool {
    if i < 0 || i + p.count > t.count { return false }
    return p.indices.allSatisfy { t[i + $0] == p[$0] }
}

private nonisolated func indexOf(_ p: [UInt8], in t: [UInt8], from: Int) -> Int? {
    var i = from
    while i + p.count <= t.count {
        if startsAt(i, with: p, in: t) { return i }
        i += 1
    }
    return nil
}
