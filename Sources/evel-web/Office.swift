import Foundation
import Compression

nonisolated enum OfficeError: Error, Equatable { case damaged, tooLarge, encrypted, unsupported }

nonisolated enum Limits {
    static let maxEntries = 10_000
    static let maxEntryBytes = 50 * 1024 * 1024
    static let maxTotalBytes = 200 * 1024 * 1024
    static let maxXMLDepth = 200
    static let maxColumns = 200
    static let maxRows = 5_000
}

/// Liest einzelne Einträge eines ZIP-Archivs aus dem Speicher. Schreibt nie auf die Festplatte.
nonisolated struct Zip {
    nonisolated private struct Entry {
        let name: String
        let method: Int
        let compSize: Int
        let localOffset: Int
    }

    /// Zählt die gelesenen Bytes über alle Aufrufe von `entry`.
    nonisolated private final class Budget {
        var used = 0
    }

    private let bytes: [UInt8]
    private let entries: [Entry]
    private let index: [String: Int]
    private let budget = Budget()

    var names: [String] { entries.map { $0.name } }

    nonisolated init(_ data: Data) throws {
        let b = [UInt8](data)
        let n = b.count
        guard n >= 22 else { throw OfficeError.damaged }

        // Zentrales Verzeichnis-Ende suchen, höchstens 64 KB Kommentar
        var eocd = -1
        var i = n - 22
        let lowest = max(0, n - 22 - 65_535)
        while i >= lowest {
            if Zip.u32(b, i) == 0x0605_4B50, let clen = Zip.u16(b, i + 20), i + 22 + clen <= n {
                eocd = i
                break
            }
            i -= 1
        }
        guard eocd >= 0,
              let diskNo = Zip.u16(b, eocd + 4),
              let cdDisk = Zip.u16(b, eocd + 6),
              let count = Zip.u16(b, eocd + 10),
              let cdSize = Zip.u32(b, eocd + 12),
              let cdOffset = Zip.u32(b, eocd + 16)
        else { throw OfficeError.damaged }

        // ZIP64 nicht unterstützt
        if count == 0xFFFF || cdSize == 0xFFFF_FFFF || cdOffset == 0xFFFF_FFFF { throw OfficeError.unsupported }
        if eocd >= 20, Zip.u32(b, eocd - 20) == 0x0706_4B50 { throw OfficeError.unsupported }
        if diskNo != 0 || cdDisk != 0 { throw OfficeError.unsupported }
        if count > Limits.maxEntries { throw OfficeError.tooLarge }
        guard cdOffset <= n, cdSize <= n - cdOffset else { throw OfficeError.damaged }

        let cdEnd = cdOffset + cdSize
        var list: [Entry] = []
        var pos = cdOffset
        for _ in 0..<count {
            guard Zip.u32(b, pos) == 0x0201_4B50,
                  let flags = Zip.u16(b, pos + 8),
                  let method = Zip.u16(b, pos + 10),
                  let csize = Zip.u32(b, pos + 20),
                  let nameLen = Zip.u16(b, pos + 28),
                  let extraLen = Zip.u16(b, pos + 30),
                  let commentLen = Zip.u16(b, pos + 32),
                  let localOff = Zip.u32(b, pos + 42)
            else { throw OfficeError.damaged }
            let total = 46 + nameLen + extraLen + commentLen
            guard total <= cdEnd - pos else { throw OfficeError.damaged }
            if flags & 1 != 0 { throw OfficeError.encrypted }
            guard method == 0 || method == 8 else { throw OfficeError.unsupported }
            let name = String(decoding: b[(pos + 46)..<(pos + 46 + nameLen)], as: UTF8.self)
            list.append(Entry(name: name, method: method, compSize: csize, localOffset: localOff))
            pos += total
        }

        // Bei doppelten Namen gilt der erste Eintrag
        var idx: [String: Int] = [:]
        for (k, e) in list.enumerated() where idx[e.name] == nil {
            idx[e.name] = k
        }
        bytes = b
        entries = list
        index = idx
    }

    nonisolated func entry(_ name: String) throws -> Data? {
        guard let k = index[name] else { return nil }
        let e = entries[k]
        let lh = e.localOffset
        guard Zip.u32(bytes, lh) == 0x0403_4B50,
              let nameLen = Zip.u16(bytes, lh + 26),
              let extraLen = Zip.u16(bytes, lh + 28)
        else { throw OfficeError.damaged }
        let start = lh + 30 + nameLen + extraLen
        guard start <= bytes.count, e.compSize <= bytes.count - start else { throw OfficeError.damaged }

        let limit = min(Limits.maxEntryBytes, Limits.maxTotalBytes - budget.used)
        if e.method == 0 {
            guard e.compSize <= limit else { throw OfficeError.tooLarge }
            budget.used += e.compSize
            return Data(bytes[start..<(start + e.compSize)])
        }
        let out = try bytes.withUnsafeBufferPointer { all -> [UInt8] in
            try Zip.inflate(UnsafeBufferPointer(rebasing: all[start..<(start + e.compSize)]), limit: limit)
        }
        budget.used += out.count
        return Data(out)
    }

    nonisolated private static func u16(_ b: [UInt8], _ o: Int) -> Int? {
        guard o >= 0, o <= b.count - 2 else { return nil }
        return Int(b[o]) | Int(b[o + 1]) << 8
    }

    nonisolated private static func u32(_ b: [UInt8], _ o: Int) -> Int? {
        guard o >= 0, o <= b.count - 4 else { return nil }
        return Int(b[o]) | Int(b[o + 1]) << 8 | Int(b[o + 2]) << 16 | Int(b[o + 3]) << 24
    }

    /// Rohes DEFLATE (COMPRESSION_ZLIB), streamend in Blöcken, Ausgabe begrenzt.
    nonisolated private static func inflate(_ src: UnsafeBufferPointer<UInt8>, limit: Int) throws -> [UInt8] {
        let chunk = 64 * 1024
        let dst = UnsafeMutablePointer<UInt8>.allocate(capacity: chunk)
        defer { dst.deallocate() }
        let dummy = UnsafeMutablePointer<UInt8>.allocate(capacity: 1)
        defer { dummy.deallocate() }

        var stream = compression_stream(dst_ptr: dst, dst_size: 0, src_ptr: UnsafePointer(dummy), src_size: 0, state: nil)
        guard compression_stream_init(&stream, COMPRESSION_STREAM_DECODE, COMPRESSION_ZLIB) == COMPRESSION_STATUS_OK else {
            throw OfficeError.damaged
        }
        defer { compression_stream_destroy(&stream) }
        stream.src_ptr = src.baseAddress ?? UnsafePointer(dummy)
        stream.src_size = src.count

        var out: [UInt8] = []
        while true {
            stream.dst_ptr = dst
            stream.dst_size = chunk
            let status = compression_stream_process(&stream, Int32(COMPRESSION_STREAM_FINALIZE.rawValue))
            let produced = chunk - stream.dst_size
            if produced > 0 {
                guard out.count + produced <= limit else { throw OfficeError.tooLarge }
                out.append(contentsOf: UnsafeBufferPointer(start: dst, count: produced))
            }
            if status == COMPRESSION_STATUS_END { return out }
            if status != COMPRESSION_STATUS_OK { throw OfficeError.damaged }
            // Ohne Fortschritt und ohne Eingabe: abgeschnitten
            if produced == 0 && stream.src_size == 0 { throw OfficeError.damaged }
        }
    }
}

/// Einfacher Baum aus einer XML-Datei. Namen ohne Präfix.
nonisolated final class XNode {
    let name: String
    var plain: [String: String] = [:]
    var prefixed: [String: String] = [:]
    var children: [XNode] = []
    var text = ""

    nonisolated init(_ name: String) { self.name = name }

    /// Attribut nach Namen ohne Präfix. Unpräfixiert hat Vorrang.
    nonisolated func attr(_ n: String) -> String? { plain[n] ?? prefixed[n] }

    /// r:id-Attribut (Beziehung).
    var relId: String? { prefixed["id"] }

    nonisolated func child(_ n: String) -> XNode? { children.first { $0.name == n } }

    nonisolated func all(_ n: String) -> [XNode] { children.filter { $0.name == n } }

    nonisolated func textContent() -> String {
        if name == "#text" { return text }
        var s = ""
        for c in children { s += c.textContent() }
        return s
    }
}

/// Baut aus den Ereignissen von XMLParser einen XNode-Baum.
nonisolated final class XBuilder: NSObject, XMLParserDelegate {
    let doc = XNode("#doc")
    var failed = false
    private var stack: [XNode]

    nonisolated override init() {
        stack = []
        super.init()
        stack = [doc]
    }

    nonisolated func parser(_ parser: XMLParser, didStartElement elementName: String, namespaceURI: String?,
                qualifiedName qName: String?, attributes attributeDict: [String: String]) {
        guard stack.count <= Limits.maxXMLDepth, let top = stack.last else {
            failed = true
            parser.abortParsing()
            return
        }
        let node = XNode(XBuilder.local(elementName))
        for (key, value) in attributeDict {
            if let colon = key.lastIndex(of: ":") {
                let prefix = key[..<colon]
                let local = String(key[key.index(after: colon)...])
                if prefix != "xmlns", node.prefixed[local] == nil { node.prefixed[local] = value }
            } else {
                node.plain[key] = value
            }
        }
        top.children.append(node)
        stack.append(node)
    }

    nonisolated func parser(_ parser: XMLParser, didEndElement elementName: String, namespaceURI: String?,
                qualifiedName qName: String?) {
        if stack.count > 1 { stack.removeLast() }
    }

    nonisolated func parser(_ parser: XMLParser, foundCharacters string: String) {
        add(string)
    }

    nonisolated func parser(_ parser: XMLParser, foundCDATA CDATABlock: Data) {
        add(String(decoding: CDATABlock, as: UTF8.self))
    }

    nonisolated func parser(_ parser: XMLParser, parseErrorOccurred parseError: Error) {
        failed = true
    }

    nonisolated private func add(_ s: String) {
        guard let top = stack.last else { return }
        if let last = top.children.last, last.name == "#text" {
            last.text += s
            return
        }
        let t = XNode("#text")
        t.text = s
        top.children.append(t)
    }

    nonisolated static func local(_ q: String) -> String {
        guard let colon = q.lastIndex(of: ":") else { return q }
        return String(q[q.index(after: colon)...])
    }
}

/// Sammelt Blöcke für Markdown. Enge Folgen (Listen, Folien-Zeilen) nur mit einem Zeilenumbruch.
nonisolated struct MdBuilder {
    private(set) var out = ""
    private var any = false
    private var lastTight = false

    nonisolated mutating func add(_ s: String, tight: Bool = false) {
        guard !s.isEmpty else { return }
        if any { out += (tight && lastTight) ? "\n" : "\n\n" }
        out += s
        any = true
        lastTight = tight
    }
}

nonisolated private struct DocxStyle {
    let name: String
    let outline: Int?
}

nonisolated private struct Rel {
    let type: String
    let target: String
}

nonisolated private enum PItem {
    case line(String)
    case table(String)
}

nonisolated private struct XlsxCtx {
    let sst: [String]
    let dateFlags: [Bool]
    let d1904: Bool
}

nonisolated enum Office {

    /// title: dc:title aus docProps/core.xml, sonst nil. text: Markdown.
    nonisolated static func markdown(from data: Data) throws -> (title: String?, text: String) {
        if Array(data.prefix(4)) == [0xD0, 0xCF, 0x11, 0xE0] {
            throw oleError(data)
        }
        let zip = try Zip(data)
        let names = Set(zip.names)

        var title: String? = nil
        if let core = try part(zip, "docProps/core.xml"), let t = firstDescendant(core, "title") {
            let s = t.textContent().trimmingCharacters(in: .whitespacesAndNewlines)
            if !s.isEmpty { title = s }
        }

        let body: String
        if names.contains("word/document.xml") {
            body = try docx(zip)
        } else if names.contains("xl/workbook.xml") {
            body = try xlsx(zip)
        } else if names.contains("ppt/presentation.xml") {
            body = try pptx(zip)
        } else {
            throw OfficeError.unsupported
        }
        return (title, tidy(body))
    }

    // MARK: - Hilfen

    nonisolated private static func oleError(_ data: Data) -> OfficeError {
        data.range(of: "EncryptedPackage".data(using: .utf16LittleEndian)!) != nil ? .encrypted : .unsupported
    }

    nonisolated private static func part(_ zip: Zip, _ name: String) throws -> XNode? {
        guard let d = try zip.entry(name) else { return nil }
        return try parseXML([UInt8](d))
    }

    nonisolated private static func requiredPart(_ zip: Zip, _ name: String) throws -> XNode {
        guard let n = try part(zip, name) else { throw OfficeError.damaged }
        return n
    }

    nonisolated private static func rels(_ zip: Zip, _ path: String) throws -> [String: Rel] {
        guard let r = try part(zip, path) else { return [:] }
        var out: [String: Rel] = [:]
        for x in r.all("Relationship") {
            if let id = x.attr("Id"), let t = x.attr("Target") {
                out[id] = Rel(type: x.attr("Type") ?? "", target: t)
            }
        }
        return out
    }

    /// Zielpfad einer Beziehung. base endet mit "/" oder ist leer.
    nonisolated private static func resolve(_ target: String, base: String) -> String {
        let full = target.hasPrefix("/") ? String(target.dropFirst()) : base + target
        var comps: [Substring] = []
        for p in full.split(separator: "/", omittingEmptySubsequences: true) {
            if p == "." { continue }
            if p == ".." {
                if !comps.isEmpty { comps.removeLast() }
                continue
            }
            comps.append(p)
        }
        return comps.joined(separator: "/")
    }

    nonisolated private static func dirOf(_ path: String) -> String {
        guard let slash = path.lastIndex(of: "/") else { return "" }
        return String(path[...slash])
    }

    nonisolated private static func fileOf(_ path: String) -> String {
        guard let slash = path.lastIndex(of: "/") else { return path }
        return String(path[path.index(after: slash)...])
    }

    nonisolated private static func firstDescendant(_ n: XNode, _ name: String) -> XNode? {
        for c in n.children where c.name != "#text" {
            if c.name == name { return c }
            if let f = firstDescendant(c, name) { return f }
        }
        return nil
    }

    nonisolated private static func isOn(_ n: XNode?) -> Bool {
        guard let n else { return false }
        let v = n.attr("val")
        return !(v == "0" || v == "false")
    }

    nonisolated private static func intVal(_ n: XNode?) -> Int? {
        guard let s = n?.attr("val") else { return nil }
        return Int(s)
    }

    nonisolated private static func isNameStart(_ c: UInt8) -> Bool {
        (c >= 0x41 && c <= 0x5A) || (c >= 0x61 && c <= 0x7A) || c == 0x5F || c == 0x3A
    }

    /// XML lesen. DOCTYPE und ENTITY sind in Office-Dateien nicht vorhanden und werden abgewiesen.
    nonisolated private static func parseXML(_ bytes: [UInt8]) throws -> XNode {
        var rootStart = bytes.count
        var i = 0
        while i + 1 < bytes.count {
            if bytes[i] == 0x3C, isNameStart(bytes[i + 1]) {
                rootStart = i
                break
            }
            i += 1
        }
        let scanEnd = min(bytes.count, max(4096, rootStart))
        let head = String(decoding: bytes[0..<scanEnd], as: UTF8.self).lowercased()
        if head.contains("<!doctype") || head.contains("<!entity") { throw OfficeError.damaged }

        let parser = XMLParser(data: Data(bytes))
        parser.shouldResolveExternalEntities = false
        let builder = XBuilder()
        parser.delegate = builder
        guard parser.parse(), !builder.failed,
              let root = builder.doc.children.first(where: { $0.name != "#text" })
        else { throw OfficeError.damaged }
        return root
    }

    /// Leerzeilen auf eine reduzieren, außen trimmen.
    nonisolated private static func tidy(_ s: String) -> String {
        var out = ""
        var nl = 0
        for ch in s {
            if ch == "\n" {
                nl += 1
                if nl <= 2 { out.append(ch) }
                continue
            }
            nl = 0
            out.append(ch)
        }
        return out.trimmingCharacters(in: .whitespacesAndNewlines)
    }

    nonisolated private static func mdTable(_ rows: [[String]]) -> String? {
        let cols = rows.map { $0.count }.max() ?? 0
        guard !rows.isEmpty, cols > 0 else { return nil }
        var lines: [String] = []
        for (i, r) in rows.enumerated() {
            let cells = (0..<cols).map { $0 < r.count ? mdCell(r[$0]) : "" }
            lines.append("| " + cells.joined(separator: " | ") + " |")
            if i == 0 { lines.append("|" + String(repeating: " --- |", count: cols)) }
        }
        return lines.joined(separator: "\n")
    }

    nonisolated private static func mdCell(_ s: String) -> String {
        let oneLine = s.components(separatedBy: CharacterSet.newlines).joined(separator: " ")
        return oneLine.replacingOccurrences(of: "|", with: "/").trimmingCharacters(in: .whitespaces)
    }

    // MARK: - docx

    nonisolated private static func docx(_ zip: Zip) throws -> String {
        let doc = try requiredPart(zip, "word/document.xml")
        guard let body = doc.child("body") else { throw OfficeError.damaged }
        var styles: [String: DocxStyle] = [:]
        if let st = try part(zip, "word/styles.xml") {
            for s in st.all("style") {
                guard let id = s.attr("styleId") else { continue }
                let name = s.child("name")?.attr("val") ?? ""
                styles[id] = DocxStyle(name: name, outline: intVal(s.child("pPr")?.child("outlineLvl")))
            }
        }

        var md = MdBuilder()
        docxBlocks(body, styles, &md)

        // Fußnoten: Trennzeichen überspringen
        if let fn = try part(zip, "word/footnotes.xml") {
            var items: [String] = []
            for f in fn.all("footnote") {
                let type = f.attr("type") ?? ""
                if ["separator", "continuationSeparator", "continuationNotice"].contains(type) { continue }
                let t = f.all("p").map { docxParagraph($0) }.filter { !$0.isEmpty }.joined(separator: " ")
                if !t.isEmpty { items.append(t) }
            }
            if !items.isEmpty {
                md.add("## Fußnoten")
                let list = items.enumerated().map { "\($0.offset + 1). \($0.element)" }
                md.add(list.joined(separator: "\n"))
            }
        }
        return md.out
    }

    nonisolated private static func docxBlocks(_ n: XNode, _ st: [String: DocxStyle], _ md: inout MdBuilder) {
        for c in n.children {
            switch c.name {
            case "p":
                docxParagraphBlock(c, st, &md)
            case "tbl":
                if let t = mdTable(docxRows(c, st)) { md.add(t) }
            case "sdt":
                if let content = c.child("sdtContent") { docxBlocks(content, st, &md) }
            case "AlternateContent":
                if let ch = c.child("Choice") { docxBlocks(ch, st, &md) }
            default:
                break
            }
        }
    }

    nonisolated private static func docxParagraphBlock(_ p: XNode, _ st: [String: DocxStyle], _ md: inout MdBuilder) {
        let text = docxParagraph(p)
        guard !text.isEmpty else { return }
        let pPr = p.child("pPr")
        if let level = docxHeading(pPr, st) {
            md.add(String(repeating: "#", count: level) + " " + text)
            return
        }
        if let numPr = pPr?.child("numPr"), intVal(numPr.child("numId")) != 0 {
            let ilvl = min(max(intVal(numPr.child("ilvl")) ?? 0, 0), 8)
            md.add(String(repeating: "  ", count: ilvl) + "- " + text, tight: true)
            return
        }
        md.add(text)
    }

    /// Überschriftsstufe 1 bis 6 oder nil.
    nonisolated private static func docxHeading(_ pPr: XNode?, _ st: [String: DocxStyle]) -> Int? {
        var styleOutline: Int? = nil
        if let sid = pPr?.child("pStyle")?.attr("val"), let s = st[sid] {
            let n = s.name.lowercased().trimmingCharacters(in: .whitespaces)
            if n == "title" { return 1 }
            if n.hasPrefix("heading"),
               let k = Int(n.dropFirst(7).trimmingCharacters(in: .whitespaces)), k >= 1 {
                return min(k, 6)
            }
            styleOutline = s.outline
        }
        if let o = intVal(pPr?.child("outlineLvl")), (0...8).contains(o) { return min(o + 1, 6) }
        if let o = styleOutline, (0...8).contains(o) { return min(o + 1, 6) }
        return nil
    }

    nonisolated private static func docxParagraph(_ p: XNode) -> String {
        inlineText(p).trimmingCharacters(in: .whitespaces)
    }

    /// Text eines Absatzes oder Laufs. Gelöschter, versteckter und Zeichnungstext fällt weg.
    nonisolated private static func inlineText(_ n: XNode) -> String {
        var s = ""
        for c in n.children {
            switch c.name {
            case "r":
                if !isOn(c.child("rPr")?.child("vanish")) { s += inlineText(c) }
            case "t":
                s += c.textContent()
            case "tab", "ptab":
                s += " "
            case "br", "cr":
                s += "\n"
            case "noBreakHyphen":
                s += "-"
            case "AlternateContent":
                if let ch = c.child("Choice") { s += inlineText(ch) }
            case "drawing", "pict", "object":
                // Vom Bild nur der Text in Textfeldern.
                s += boxes(c).map { " " + inlineText($0) + " " }.joined()
            case "delText", "delInstrText", "instrText", "del", "moveFrom", "rPr", "pPr", "#text":
                break
            default:
                s += inlineText(c)
            }
        }
        return s
    }

    nonisolated private static func boxes(_ n: XNode) -> [XNode] {
        n.children.flatMap { $0.name == "txbxContent" ? $0.all("p") : boxes($0) }
    }

    nonisolated private static func docxRows(_ tbl: XNode, _ st: [String: DocxStyle]) -> [[String]] {
        var rows: [[String]] = []
        for tr in tbl.all("tr") {
            var row: [String] = []
            for tc in tr.all("tc") { row.append(docxCell(tc, st)) }
            rows.append(row)
        }
        return rows
    }

    nonisolated private static func docxCell(_ tc: XNode, _ st: [String: DocxStyle]) -> String {
        var parts: [String] = []
        docxCellParts(tc, st, &parts)
        return parts.joined(separator: " ")
    }

    nonisolated private static func docxCellParts(_ n: XNode, _ st: [String: DocxStyle], _ parts: inout [String]) {
        for c in n.children {
            switch c.name {
            case "p":
                let t = docxParagraph(c)
                if !t.isEmpty { parts.append(t) }
            case "tbl":
                // verschachtelte Tabelle: nur der Text
                for row in docxRows(c, st) {
                    for cell in row where !cell.isEmpty { parts.append(cell) }
                }
            case "sdt":
                if let content = c.child("sdtContent") { docxCellParts(content, st, &parts) }
            default:
                break
            }
        }
    }

    // MARK: - xlsx

    nonisolated private static func xlsx(_ zip: Zip) throws -> String {
        let wb = try requiredPart(zip, "xl/workbook.xml")
        let d1904 = ["1", "true"].contains(wb.child("workbookPr")?.attr("date1904") ?? "")
        let wbRels = try rels(zip, "xl/_rels/workbook.xml.rels")

        var sst: [String] = []
        if let s = try part(zip, "xl/sharedStrings.xml") {
            sst = s.all("si").map { siText($0) }
        }
        var dateFlags: [Bool] = []
        if let st = try part(zip, "xl/styles.xml") {
            dateFlags = xlsxDateFlags(st)
        }
        let ctx = XlsxCtx(sst: sst, dateFlags: dateFlags, d1904: d1904)

        var md = MdBuilder()
        for sh in wb.child("sheets")?.all("sheet") ?? [] {
            let name = sh.attr("name") ?? ""
            let hidden = ["hidden", "veryHidden"].contains(sh.attr("state") ?? "")
            guard let rid = sh.relId, let rel = wbRels[rid] else { throw OfficeError.damaged }
            let ws = try requiredPart(zip, resolve(rel.target, base: "xl/"))

            let (grid, cut) = xlsxGrid(ws, ctx)
            md.add("## " + name + (hidden ? " (ausgeblendet)" : ""))
            if let t = gridTable(grid) { md.add(t) }
            if cut { md.add("(gekürzt)") }
        }
        return md.out
    }

    /// Text einer Zelle oder eines Shared-String-Eintrags, ohne Lautschrift (rPh).
    nonisolated private static func siText(_ n: XNode) -> String {
        var s = ""
        for c in n.children {
            switch c.name {
            case "t": s += c.textContent()
            case "rPh", "phoneticPr", "#text": break
            default: s += siText(c)
            }
        }
        return s
    }

    /// Welche Zellformate (xf) sind Datum?
    nonisolated private static func xlsxDateFlags(_ st: XNode) -> [Bool] {
        var custom: [Int: String] = [:]
        for nf in st.child("numFmts")?.all("numFmt") ?? [] {
            if let id = Int(nf.attr("numFmtId") ?? ""), let code = nf.attr("formatCode") {
                custom[id] = code
            }
        }
        var flags: [Bool] = []
        for xf in st.child("cellXfs")?.all("xf") ?? [] {
            let id = Int(xf.attr("numFmtId") ?? "") ?? 0
            if (14...22).contains(id) || (45...47).contains(id) {
                flags.append(true)
            } else if let code = custom[id] {
                flags.append(isDateCode(code))
            } else {
                flags.append(false)
            }
        }
        return flags
    }

    /// Datum oder Uhrzeit: y, h, oder d zusammen mit m. Texte in "" und [] zählen nicht.
    nonisolated private static func isDateCode(_ code: String) -> Bool {
        var s = ""
        var inQuote = false
        var inBracket = false
        var escaped = false
        for ch in code.lowercased() {
            if inQuote {
                if ch == "\"" { inQuote = false }
                continue
            }
            if inBracket {
                if ch == "]" { inBracket = false }
                continue
            }
            if escaped {
                escaped = false
                continue
            }
            switch ch {
            case "\"": inQuote = true
            case "[": inBracket = true
            case "\\": escaped = true
            default: s.append(ch)
            }
        }
        return s.contains("y") || s.contains("h") || (s.contains("d") && s.contains("m"))
    }

    /// Zellen in Zeilen und Spalten legen. Gibt Zeilen (Index ab 0) und ob etwas gekürzt wurde.
    nonisolated private static func xlsxGrid(_ ws: XNode, _ ctx: XlsxCtx) -> ([Int: [Int: String]], Bool) {
        var grid: [Int: [Int: String]] = [:]
        var cut = false
        var rowPos = -1
        for row in ws.child("sheetData")?.all("row") ?? [] {
            if let r = Int(row.attr("r") ?? ""), r >= 1 {
                rowPos = r - 1
            } else {
                rowPos += 1
            }
            var colPos = -1
            for c in row.all("c") {
                var r = rowPos
                var col = colPos + 1
                if let ref = c.attr("r"), let pos = parseRef(ref) {
                    r = pos.row
                    col = pos.col
                }
                rowPos = r
                colPos = col
                guard r >= 0, col >= 0 else { continue }
                let text = cellValue(c, ctx)
                if text.isEmpty { continue }
                if r >= Limits.maxRows || col >= Limits.maxColumns {
                    cut = true
                    continue
                }
                grid[r, default: [:]][col] = text
            }
        }
        return (grid, cut)
    }

    /// "C5" -> Zeile 4, Spalte 2 (beide ab 0).
    nonisolated private static func parseRef(_ ref: String) -> (row: Int, col: Int)? {
        var col = 0
        var letters = 0
        var digits = ""
        for ch in ref {
            if let a = ch.asciiValue, a >= 65, a <= 90, digits.isEmpty {
                col = min(col * 26 + Int(a - 64), 1_000_000)
                letters += 1
            } else if let a = ch.asciiValue, a >= 48, a <= 57, letters > 0 {
                digits.append(ch)
            } else {
                return nil
            }
        }
        guard letters > 0, let row = Int(digits), row >= 1 else { return nil }
        return (row - 1, col - 1)
    }

    nonisolated private static func cellValue(_ c: XNode, _ ctx: XlsxCtx) -> String {
        let v = c.child("v")?.textContent() ?? ""
        switch c.attr("t") ?? "n" {
        case "s":
            if let i = Int(v), i >= 0, i < ctx.sst.count { return ctx.sst[i] }
            return ""
        case "inlineStr":
            return c.child("is").map { siText($0) } ?? ""
        case "str", "e":
            return v
        case "b":
            if v.isEmpty { return "" }
            return v == "1" ? "WAHR" : "FALSCH"
        default:
            if v.isEmpty { return "" }
            var isDate = false
            if let sIdx = Int(c.attr("s") ?? "0"), sIdx >= 0, sIdx < ctx.dateFlags.count {
                isDate = ctx.dateFlags[sIdx]
            }
            return numberText(v, isDate, ctx.d1904)
        }
    }

    nonisolated private static func numberText(_ raw: String, _ isDate: Bool, _ d1904: Bool) -> String {
        guard let d = Double(raw), d.isFinite else { return raw }
        if isDate, let s = dateText(d, d1904) { return s }
        if d == d.rounded(), abs(d) < 1e15 { return String(Int(d)) }
        return String(d)
    }

    /// Excel-Seriennummer zu "yyyy-MM-dd" (mit " HH:mm" bei Bruchteil). Nil bei ungültigen Werten.
    nonisolated static func dateText(_ s: Double, _ d1904: Bool) -> String? {
        guard s.isFinite, s >= 0, s < 2_958_466 else { return nil }
        let whole = s.rounded(.down)
        let days = Int(whole)
        let secs = Int(((s - whole) * 86_400).rounded())

        var datePart: String? = nil
        if d1904 {
            datePart = isoDate(days - 24_107)
        } else if s >= 1 {
            if days == 60 {
                // Excel rechnet 1900 fälschlich mit einem 29. Februar
                datePart = "1900-02-29"
            } else if days < 60 {
                datePart = isoDate(days - 1 - 25_567)
            } else {
                datePart = isoDate(days - 25_569)
            }
        }
        var timePart: String? = nil
        if secs != 0 {
            let t = secs % 86_400
            timePart = pad2(t / 3600) + ":" + pad2((t % 3600) / 60) + (t % 60 == 0 ? "" : ":" + pad2(t % 60))
        }
        switch (datePart, timePart) {
        case let (d?, t?): return d + " " + t
        case let (d?, nil): return d
        case let (nil, t?): return t
        default: return nil
        }
    }

    /// Tage seit 1970-01-01 zu "yyyy-MM-dd" (Hinnant).
    nonisolated private static func isoDate(_ days: Int) -> String {
        let z = days + 719_468
        let era = (z >= 0 ? z : z - 146_096) / 146_097
        let doe = z - era * 146_097
        let yoe = (doe - doe / 1_460 + doe / 36_524 - doe / 146_096) / 365
        var y = yoe + era * 400
        let doy = doe - (365 * yoe + yoe / 4 - yoe / 100)
        let mp = (5 * doy + 2) / 153
        let d = doy - (153 * mp + 2) / 5 + 1
        let m = mp < 10 ? mp + 3 : mp - 9
        if m <= 2 { y += 1 }
        return "\(y)-" + pad2(m) + "-" + pad2(d)
    }

    nonisolated private static func pad2(_ x: Int) -> String {
        x < 10 ? "0\(x)" : "\(x)"
    }

    nonisolated private static func gridTable(_ grid: [Int: [Int: String]]) -> String? {
        guard !grid.isEmpty else { return nil }
        let rowKeys = grid.keys.sorted()
        var maxCol = 0
        for r in rowKeys {
            if let m = grid[r]?.keys.max(), m > maxCol { maxCol = m }
        }
        var rows: [[String]] = []
        for r in rowKeys {
            var row: [String] = []
            for c in 0...maxCol { row.append(grid[r]?[c] ?? "") }
            rows.append(row)
        }
        return mdTable(rows)
    }

    // MARK: - pptx

    nonisolated private static func pptx(_ zip: Zip) throws -> String {
        let pres = try requiredPart(zip, "ppt/presentation.xml")
        let presRels = try rels(zip, "ppt/_rels/presentation.xml.rels")

        var md = MdBuilder()
        var n = 0
        for s in pres.child("sldIdLst")?.all("sldId") ?? [] {
            n += 1
            guard let rid = s.relId, let rel = presRels[rid] else { throw OfficeError.damaged }
            let path = resolve(rel.target, base: "ppt/")
            let slide = try requiredPart(zip, path)

            var items: [PItem] = []
            pptxShapes(slide.child("cSld")?.child("spTree"), &items)

            var sec = MdBuilder()
            sec.add("## Folie \(n)")
            for it in items {
                switch it {
                case .line(let t): sec.add(t, tight: true)
                case .table(let t): sec.add(t)
                }
            }
            if let notes = try pptxNotes(zip, slidePath: path) {
                sec.add("Notizen: " + notes)
            }
            md.add(sec.out)
        }
        return md.out
    }

    nonisolated private static func pptxNotes(_ zip: Zip, slidePath: String) throws -> String? {
        let dir = dirOf(slidePath)
        let slideRels = try rels(zip, dir + "_rels/" + fileOf(slidePath) + ".rels")
        guard let rel = slideRels.values.first(where: { $0.type.hasSuffix("/notesSlide") }) else { return nil }
        let notes = try requiredPart(zip, resolve(rel.target, base: dir))
        var items: [PItem] = []
        pptxShapes(notes.child("cSld")?.child("spTree"), &items)
        var lines: [String] = []
        for it in items {
            if case .line(let t) = it { lines.append(t) }
        }
        let text = lines.joined(separator: " ")
        return text.isEmpty ? nil : text
    }

    /// Formen in Dokumentreihenfolge. Foliennummern-Platzhalter fallen weg.
    nonisolated private static func pptxShapes(_ n: XNode?, _ items: inout [PItem]) {
        guard let n else { return }
        for c in n.children {
            switch c.name {
            case "sp":
                if c.child("nvSpPr")?.child("nvPr")?.child("ph")?.attr("type") == "sldNum" { continue }
                for p in c.child("txBody")?.all("p") ?? [] {
                    let t = aText(p).trimmingCharacters(in: .whitespaces)
                    if !t.isEmpty { items.append(.line(t)) }
                }
            case "graphicFrame":
                if let tbl = c.child("graphic")?.child("graphicData")?.child("tbl") {
                    var rows: [[String]] = []
                    for tr in tbl.all("tr") {
                        var row: [String] = []
                        for tc in tr.all("tc") {
                            var parts: [String] = []
                            for p in tc.child("txBody")?.all("p") ?? [] {
                                let t = aText(p).trimmingCharacters(in: .whitespaces)
                                if !t.isEmpty { parts.append(t) }
                            }
                            row.append(parts.joined(separator: " "))
                        }
                        rows.append(row)
                    }
                    if let t = mdTable(rows) { items.append(.table(t)) }
                }
            case "grpSp":
                pptxShapes(c, &items)
            default:
                break
            }
        }
    }

    /// Text eines Absatzes aus a:t, Zeilenumbruch wird Leerzeichen.
    nonisolated private static func aText(_ n: XNode) -> String {
        switch n.name {
        case "t": return n.textContent()
        case "br": return " "
        case "pPr", "endParaRPr", "rPr", "#text": return ""
        default:
            var s = ""
            for c in n.children { s += aText(c) }
            return s
        }
    }
}
