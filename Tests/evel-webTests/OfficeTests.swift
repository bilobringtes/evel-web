import Compression
import XCTest
@testable import evel_web

// MARK: - Test-Bausteine: ZIP-Schreiber (nur für Tests)

private struct Bytes {
    var b: [UInt8] = []
    mutating func u16(_ v: Int) { b += [UInt8(v & 0xFF), UInt8((v >> 8) & 0xFF)] }
    mutating func u32(_ v: Int) {
        b += [UInt8(v & 0xFF), UInt8((v >> 8) & 0xFF), UInt8((v >> 16) & 0xFF), UInt8((v >> 24) & 0xFF)]
    }
    mutating func raw(_ x: [UInt8]) { b += x }
}

private struct ZItem {
    let name: String
    let payload: [UInt8]
    let method: Int
    let flags: Int
    let usize: Int
}

private func stored(_ name: String, _ data: [UInt8]) -> ZItem {
    ZItem(name: name, payload: data, method: 0, flags: 0, usize: data.count)
}

private func deflated(_ name: String, _ data: [UInt8]) -> ZItem {
    ZItem(name: name, payload: deflateRaw(data), method: 8, flags: 0, usize: data.count)
}

/// Rohes DEFLATE über die Compression-Bibliothek (COMPRESSION_ZLIB ist roh).
private func deflateRaw(_ src: [UInt8]) -> [UInt8] {
    var dst = [UInt8](repeating: 0, count: src.count + src.count / 2 + 1024)
    let n = compression_encode_buffer(&dst, dst.count, src, src.count, nil, COMPRESSION_ZLIB)
    return Array(dst[0..<n])
}

private func makeZip(_ items: [ZItem]) -> [UInt8] {
    var out = Bytes()
    var central = Bytes()
    for it in items {
        let off = out.b.count
        let nameB = Array(it.name.utf8)
        out.u32(0x0403_4B50); out.u16(20); out.u16(it.flags); out.u16(it.method)
        out.u16(0); out.u16(0); out.u32(0)
        out.u32(it.payload.count); out.u32(it.usize)
        out.u16(nameB.count); out.u16(0)
        out.raw(nameB); out.raw(it.payload)

        central.u32(0x0201_4B50); central.u16(20); central.u16(20); central.u16(it.flags); central.u16(it.method)
        central.u16(0); central.u16(0); central.u32(0)
        central.u32(it.payload.count); central.u32(it.usize)
        central.u16(nameB.count); central.u16(0); central.u16(0); central.u16(0); central.u16(0)
        central.u32(0); central.u32(off)
        central.raw(nameB)
    }
    let cdStart = out.b.count
    out.raw(central.b)
    out.u32(0x0605_4B50); out.u16(0); out.u16(0)
    out.u16(items.count); out.u16(items.count)
    out.u32(central.b.count); out.u32(cdStart); out.u16(0)
    return out.b
}

/// Schreibt Bytes an eine Stelle (little endian).
private func patch(_ d: [UInt8], _ at: Int, _ v: Int, _ n: Int) -> [UInt8] {
    var o = d
    for i in 0..<n { o[at + i] = UInt8((v >> (8 * i)) & 0xFF) }
    return o
}

private func u32At(_ d: [UInt8], _ at: Int) -> Int {
    Int(d[at]) | Int(d[at + 1]) << 8 | Int(d[at + 2]) << 16 | Int(d[at + 3]) << 24
}

/// Lage des zentralen Verzeichnisses (ohne Kommentar im Archiv).
private func cdOffset(_ d: [UInt8]) -> Int { u32At(d, d.count - 22 + 16) }

// MARK: - Ergebnis-Hilfen

private enum Res {
    case ok(String?, String)
    case err(OfficeError)
}

private func read(_ d: Data) -> Res {
    do {
        let r = try Office.markdown(from: d)
        return .ok(r.title, r.text)
    } catch let e as OfficeError {
        return .err(e)
    } catch {
        return .err(.damaged)
    }
}

private func isErr(_ r: Res, _ e: OfficeError) -> Bool {
    if case .err(let x) = r { return x == e }
    return false
}

private func textOf(_ r: Res) -> String {
    if case .ok(_, let t) = r { return t }
    return ""
}

private func titleOf(_ r: Res) -> String? {
    if case .ok(let t, _) = r { return t }
    return nil
}

// MARK: - Test-Bausteine: Word

private let NS_W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main"
private let NS_MC = "http://schemas.openxmlformats.org/markup-compatibility/2006"
private let NS_RR = "http://schemas.openxmlformats.org/officeDocument/2006/relationships"
private let NS_DC = "http://purl.org/dc/elements/1.1/"
private let NS_CP = "http://schemas.openxmlformats.org/package/2006/metadata/core-properties"
private let XML_HEAD = "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>\n"

private func wDoc(_ body: String) -> String {
    XML_HEAD + "<w:document xmlns:w=\"\(NS_W)\" xmlns:mc=\"\(NS_MC)\" xmlns:r=\"\(NS_RR)\"><w:body>" + body + "</w:body></w:document>"
}

private func para(_ inner: String, style: String? = nil, num: Int? = nil, ilvl: Int = 0, outline: Int? = nil) -> String {
    var ppr = ""
    if let s = style { ppr += "<w:pStyle w:val=\"\(s)\"/>" }
    if let n = num { ppr += "<w:numPr><w:ilvl w:val=\"\(ilvl)\"/><w:numId w:val=\"\(n)\"/></w:numPr>" }
    if let o = outline { ppr += "<w:outlineLvl w:val=\"\(o)\"/>" }
    let pPr = ppr.isEmpty ? "" : "<w:pPr>" + ppr + "</w:pPr>"
    return "<w:p>" + pPr + inner + "</w:p>"
}

private func txt(_ s: String) -> String { "<w:t xml:space=\"preserve\">" + s + "</w:t>" }
private func r(_ s: String) -> String { "<w:r>" + txt(s) + "</w:r>" }
private func tc(_ inner: String) -> String { "<w:tc>" + inner + "</w:tc>" }
private func tr(_ cells: [String]) -> String { "<w:tr>" + cells.joined() + "</w:tr>" }
private func tbl(_ rows: [String]) -> String { "<w:tbl>" + rows.joined() + "</w:tbl>" }
private let BR = "<w:r><w:br/></w:r>"
private let TAB = "<w:r><w:tab/></w:r>"

private let W_STYLES = XML_HEAD + "<w:styles xmlns:w=\"\(NS_W)\">"
    + "<w:style w:type=\"paragraph\" w:styleId=\"Title\"><w:name w:val=\"Title\"/></w:style>"
    + "<w:style w:type=\"paragraph\" w:styleId=\"Heading2\"><w:name w:val=\"heading 2\"/></w:style>"
    + "<w:style w:type=\"paragraph\" w:styleId=\"Heading1\"><w:name w:val=\"Heading 1\"/>"
    + "<w:pPr><w:outlineLvl w:val=\"0\"/></w:pPr></w:style>"
    + "</w:styles>"

private func coreXML(title: String?) -> String {
    let t = title.map { "<dc:title>" + $0 + "</dc:title>" } ?? ""
    return XML_HEAD + "<cp:coreProperties xmlns:cp=\"\(NS_CP)\" xmlns:dc=\"\(NS_DC)\">" + t + "</cp:coreProperties>"
}

private func docxData(body: String, footnotes: String? = nil, core: String? = nil, styles: Bool = true) -> Data {
    var items = [deflated("word/document.xml", Array(body.utf8))]
    if styles { items.append(deflated("word/styles.xml", Array(W_STYLES.utf8))) }
    if let f = footnotes { items.append(deflated("word/footnotes.xml", Array(f.utf8))) }
    if let c = core { items.append(deflated("docProps/core.xml", Array(c.utf8))) }
    return Data(makeZip(items))
}

/// Handgeschriebenes Testdokument mit allen Word-Regeln.
private func handmadeDocx() -> Data {
    var body = ""
    body += para(r("Haupttitel"), style: "Title")
    body += para(r("Abschnitt Größe äöü ß"), style: "Heading2")
    body += para(r("Kapitel"), style: "Heading1")
    body += para(r("Gliederung"), outline: 2)
    body += para(r("Punkt A"), num: 1, ilvl: 0)
    body += para(r("Unterpunkt"), num: 1, ilvl: 1)
    body += para(r("Punkt B"), num: 1, ilvl: 0)
    body += para(r("Vor") + TAB + r("Nach"))
    body += para(r("Zeile1") + BR + r("Zeile2"))
    body += para("<w:del w:id=\"1\" w:author=\"x\"><w:r><w:delText>Gelöscht</w:delText></w:r></w:del>"
                 + "<w:ins w:id=\"2\" w:author=\"x\">" + r("Neu") + "</w:ins>")
    body += para("<w:r><w:instrText>PAGE</w:instrText></w:r>" + r("Seite"))
    body += para("<w:r><w:rPr><w:vanish/></w:rPr>" + txt("Geheim") + "</w:r>"
                 + "<w:r><w:rPr><w:vanish w:val=\"0\"/></w:rPr>" + txt("Sichtbar") + "</w:r>")
    body += para("<mc:AlternateContent><mc:Choice Requires=\"wps\">" + r("Choice Text") + "</mc:Choice>"
                 + "<mc:Fallback>" + r("Fallback Text") + "</mc:Fallback></mc:AlternateContent>")
    body += tbl([
        tr([tc(para(r("Name"))), tc(para(r("Wert")))]),
        tr([tc(para(r("a|b"))), tc(para(r("x") + BR + r("y")))]),
    ])
    body += tbl([
        tr([tc(para(r("A"))), tc(para(r("Text")) + tbl([tr([tc(para(r("Innen")))])]))]),
    ])
    let fn = XML_HEAD + "<w:footnotes xmlns:w=\"\(NS_W)\">"
        + "<w:footnote w:type=\"separator\" w:id=\"-1\"><w:p><w:r><w:separator/></w:r></w:p></w:footnote>"
        + "<w:footnote w:type=\"continuationSeparator\" w:id=\"0\"><w:p><w:r><w:continuationSeparator/></w:r></w:p></w:footnote>"
        + "<w:footnote w:id=\"1\"><w:p><w:r><w:footnoteRef/></w:r>" + r("Fußnote eins") + "</w:p></w:footnote>"
        + "</w:footnotes>"
    return docxData(body: wDoc(body), footnotes: fn, core: coreXML(title: "Mein Titel"))
}

private let HANDMADE_EXPECTED = "# Haupttitel\n\n## Abschnitt Größe äöü ß\n\n# Kapitel\n\n### Gliederung\n\n"
    + "- Punkt A\n  - Unterpunkt\n- Punkt B\n\nVor Nach\n\nZeile1\nZeile2\n\nNeu\n\nSeite\n\nSichtbar\n\nChoice Text\n\n"
    + "| Name | Wert |\n| --- | --- |\n| a/b | x y |\n\n"
    + "| A | Text Innen |\n| --- | --- |\n\n"
    + "## Fußnoten\n\n1. Fußnote eins"

// MARK: - Test-Bausteine: Excel

private let NS_MAIN = "http://schemas.openxmlformats.org/spreadsheetml/2006/main"
private let NS_REL = "http://schemas.openxmlformats.org/officeDocument/2006/relationships"

private let XLSX_STYLES = XML_HEAD + "<styleSheet xmlns=\"\(NS_MAIN)\">"
    + "<numFmts count=\"2\"><numFmt numFmtId=\"164\" formatCode=\"DD.MM.YYYY\"/>"
    + "<numFmt numFmtId=\"165\" formatCode=\"&quot;y&quot;0\"/></numFmts>"
    + "<cellXfs count=\"5\"><xf numFmtId=\"0\"/><xf numFmtId=\"14\"/><xf numFmtId=\"164\"/>"
    + "<xf numFmtId=\"165\"/><xf numFmtId=\"22\"/></cellXfs></styleSheet>"

private let XLSX_SST = XML_HEAD + "<sst xmlns=\"\(NS_MAIN)\"><si><r><t>Fett</t></r>"
    + "<r><t xml:space=\"preserve\"> und normal</t></r><rPh sb=\"0\" eb=\"1\"><t>フ</t></rPh></si></sst>"

private func sheetXML(_ rows: String) -> String {
    XML_HEAD + "<worksheet xmlns=\"\(NS_MAIN)\"><sheetData>" + rows + "</sheetData></worksheet>"
}

private struct SheetDef {
    let name: String
    let state: String?
    let rid: String
    let target: String
    let xml: String
}

private func xlsxData(_ sheets: [SheetDef], sst: Bool = true, styles: Bool = true, date1904: Bool = false) -> Data {
    var wb = XML_HEAD + "<workbook xmlns=\"\(NS_MAIN)\" xmlns:r=\"\(NS_REL)\">"
    wb += "<workbookPr date1904=\"\(date1904 ? 1 : 0)\"/><sheets>"
    for s in sheets {
        let st = s.state.map { " state=\"\($0)\"" } ?? ""
        wb += "<sheet name=\"\(s.name)\"\(st) sheetId=\"1\" r:id=\"\(s.rid)\"/>"
    }
    wb += "</sheets></workbook>"

    var rels = XML_HEAD + "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">"
    var items: [ZItem] = []
    for s in sheets {
        rels += "<Relationship Id=\"\(s.rid)\" Type=\"\(NS_REL)/worksheet\" Target=\"\(s.target)\"/>"
        let path = s.target.hasPrefix("/") ? String(s.target.dropFirst()) : "xl/" + s.target
        items.append(deflated(path, Array(s.xml.utf8)))
    }
    if sst {
        rels += "<Relationship Id=\"rIdS\" Type=\"\(NS_REL)/sharedStrings\" Target=\"sharedStrings.xml\"/>"
        items.append(deflated("xl/sharedStrings.xml", Array(XLSX_SST.utf8)))
    }
    if styles {
        rels += "<Relationship Id=\"rIdT\" Type=\"\(NS_REL)/styles\" Target=\"styles.xml\"/>"
        items.append(deflated("xl/styles.xml", Array(XLSX_STYLES.utf8)))
    }
    rels += "</Relationships>"
    items.insert(deflated("xl/workbook.xml", Array(wb.utf8)), at: 0)
    items.insert(deflated("xl/_rels/workbook.xml.rels", Array(rels.utf8)), at: 1)
    return Data(makeZip(items))
}

/// Hauptblatt "Daten" mit Datums- und Zellarten.
private let DATEN_XML = sheetXML(
    "<row r=\"1\"><c r=\"A1\" s=\"1\"><v>45658</v></c><c r=\"B1\" t=\"s\"><v>0</v></c>"
    + "<c r=\"C1\" t=\"b\"><v>1</v></c><c r=\"D1\" t=\"b\"><v>0</v></c><c r=\"E1\" t=\"e\"><v>#DIV/0!</v></c></row>"
    + "<row r=\"2\"><c r=\"A2\" s=\"1\"><v>59</v></c><c r=\"B2\" s=\"1\"><v>60</v></c><c r=\"C2\" s=\"1\"><v>61</v></c>"
    + "<c r=\"D2\" s=\"3\"><v>5</v></c><c r=\"E2\" s=\"0\"><v>45658</v></c></row>"
    + "<row r=\"3\"><c r=\"A3\" s=\"1\"><v>45658.5</v></c><c r=\"B3\" s=\"2\"><v>45658</v></c>"
    + "<c r=\"C3\" s=\"4\"><v>45658.25</v></c><c r=\"D3\"><v>1.5</v></c>"
    + "<c r=\"E3\" t=\"str\"><f>A1</f><v>Text</v></c></row>"
    + "<row><c t=\"inlineStr\"><is><t>x</t></is></c><c><v>2</v></c></row>"
    + "<row r=\"5\"><c r=\"A5\" t=\"inlineStr\"><is><t>a|b</t></is></c><c r=\"D5\" t=\"inlineStr\"><is><t>Zelle</t></is></c></row>"
)

private let SPARSE_XML = sheetXML("<row r=\"5\"><c r=\"C5\" t=\"inlineStr\"><is><t>Nur C5</t></is></c></row>")
private let HIDDEN_XML = sheetXML("<row r=\"1\"><c r=\"A1\" t=\"inlineStr\"><is><t>geheim</t></is></c></row>")

private func standardWorkbook() -> Data {
    xlsxData([
        SheetDef(name: "Sparse", state: nil, rid: "rId2", target: "/xl/worksheets/sheet2.xml", xml: SPARSE_XML),
        SheetDef(name: "Daten", state: nil, rid: "rId1", target: "worksheets/sheet1.xml", xml: DATEN_XML),
        SheetDef(name: "Versteckt", state: "hidden", rid: "rId3", target: "worksheets/sheet3.xml", xml: HIDDEN_XML),
    ])
}

// MARK: - Test-Bausteine: PowerPoint

private let NS_P = "http://schemas.openxmlformats.org/presentationml/2006/main"
private let NS_A = "http://schemas.openxmlformats.org/drawingml/2006/main"

private func pSp(_ phType: String?, _ paras: String) -> String {
    let ph = phType.map { "<p:ph type=\"\($0)\"/>" } ?? "<p:ph idx=\"1\"/>"
    return "<p:sp><p:nvSpPr><p:cNvPr id=\"2\" name=\"x\"/><p:cNvSpPr/><p:nvPr>\(ph)</p:nvPr></p:nvSpPr>"
        + "<p:spPr/><p:txBody><a:bodyPr/><a:lstStyle/>" + paras + "</p:txBody></p:sp>"
}

private func aP(_ inner: String) -> String { "<a:p>" + inner + "</a:p>" }
private func aR(_ s: String) -> String { "<a:r><a:rPr lang=\"de-DE\"/><a:t>\(s)</a:t></a:r>" }

private func pSlide(_ shapes: String) -> String {
    XML_HEAD + "<p:sld xmlns:p=\"\(NS_P)\" xmlns:a=\"\(NS_A)\" xmlns:r=\"\(NS_REL)\"><p:cSld><p:spTree>"
        + "<p:nvGrpSpPr><p:cNvPr id=\"1\" name=\"\"/><p:cNvGrpSpPr/><p:nvPr/></p:nvGrpSpPr><p:grpSpPr/>"
        + shapes + "</p:spTree></p:cSld></p:sld>"
}

private func aCell(_ s: String) -> String {
    "<a:tc><a:txBody><a:bodyPr/><a:lstStyle/>" + aP(aR(s)) + "</a:txBody><a:tcPr/></a:tc>"
}

private func pTable(_ rows: [[String]]) -> String {
    var t = "<p:graphicFrame><p:nvGraphicFramePr><p:cNvPr id=\"5\" name=\"Tabelle\"/><p:cNvGraphicFramePr/><p:nvPr/></p:nvGraphicFramePr>"
    t += "<p:xfrm/><a:graphic><a:graphicData uri=\"http://schemas.openxmlformats.org/drawingml/2006/table\"><a:tbl><a:tblGrid/>"
    for row in rows {
        t += "<a:tr h=\"1\">" + row.map { aCell($0) }.joined() + "</a:tr>"
    }
    t += "</a:tbl></a:graphicData></a:graphic></p:graphicFrame>"
    return t
}

private func pptxData() -> Data {
    let pres = XML_HEAD + "<p:presentation xmlns:p=\"\(NS_P)\" xmlns:r=\"\(NS_REL)\"><p:sldIdLst>"
        + "<p:sldId id=\"256\" r:id=\"rId3\"/><p:sldId id=\"257\" r:id=\"rId2\"/></p:sldIdLst></p:presentation>"
    let presRels = XML_HEAD + "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">"
        + "<Relationship Id=\"rId2\" Type=\"\(NS_REL)/slide\" Target=\"slides/slide1.xml\"/>"
        + "<Relationship Id=\"rId3\" Type=\"\(NS_REL)/slide\" Target=\"/ppt/slides/slide2.xml\"/></Relationships>"

    // Folie 1 (slide2.xml), Notizen über absoluten Pfad aus der Folien-Beziehung
    let slide2 = pSlide(
        pSp("title", aP(aR("Erste Folie")))
        + pSp(nil, aP(aR("Punkt eins")) + aP(aR("Zeile a") + "<a:br/>" + aR("Zeile b")))
        + pSp("sldNum", aP(aR("3")))
        + pTable([["Spalte A", "Spalte B"], ["1", "2"]])
    )
    let slide2Rels = XML_HEAD + "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">"
        + "<Relationship Id=\"rId1\" Type=\"\(NS_REL)/notesSlide\" Target=\"../notesSlides/notesSlide1.xml\"/></Relationships>"
    let notes = XML_HEAD + "<p:notes xmlns:p=\"\(NS_P)\" xmlns:a=\"\(NS_A)\"><p:cSld><p:spTree>"
        + pSp("body", aP(aR("Sprechernotiz eins")))
        + pSp("sldNum", aP(aR("99")))
        + "</p:spTree></p:cSld></p:notes>"
    // Folie 2 (slide1.xml) ohne Notizen
    let slide1 = pSlide(pSp("title", aP(aR("Zweite Folie"))) + pSp(nil, aP(aR("Inhalt"))))

    let items = [
        deflated("ppt/presentation.xml", Array(pres.utf8)),
        deflated("ppt/_rels/presentation.xml.rels", Array(presRels.utf8)),
        deflated("ppt/slides/slide1.xml", Array(slide1.utf8)),
        deflated("ppt/slides/slide2.xml", Array(slide2.utf8)),
        deflated("ppt/slides/_rels/slide2.xml.rels", Array(slide2Rels.utf8)),
        deflated("ppt/notesSlides/notesSlide1.xml", Array(notes.utf8)),
    ]
    return Data(makeZip(items))
}

private let PPTX_EXPECTED = "## Folie 1\n\nErste Folie\nPunkt eins\nZeile a Zeile b\n\n"
    + "| Spalte A | Spalte B |\n| --- | --- |\n| 1 | 2 |\n\n"
    + "Notizen: Sprechernotiz eins\n\n"
    + "## Folie 2\n\nZweite Folie\nInhalt"

private extension Res {
    var isEmptyText: Bool {
        if case .ok(_, let t) = self { return t.isEmpty }
        return false
    }
}

/// Word, Excel und PowerPoint, auch kaputt und bösartig. Alle Dateien entstehen hier.
@MainActor
final class OfficeTests: XCTestCase {
    func testOfficeFiles() {
        // --- ZIP: Grundlagen
        let zipA = Array("Hallo Welt, das ist Datei A.".utf8)
        let zipB = [UInt8](repeating: 0x41, count: 5000)
        let basic = Data(makeZip([stored("a.txt", zipA), deflated("b.txt", zipB)]))
        if let z = try? Zip(basic) {
            XCTAssertTrue(z.names == ["a.txt", "b.txt"], "zip: Namen in Reihenfolge")
            XCTAssertTrue((try? z.entry("a.txt")) == Data(zipA), "zip: gespeicherter Eintrag gleich")
            XCTAssertTrue((try? z.entry("b.txt")) == Data(zipB), "zip: deflate-Eintrag gleich")
            XCTAssertTrue((try? z.entry("gibt-es-nicht")) == nil, "zip: fehlender Eintrag ist nil")
        } else {
            XCTAssertTrue(false, "zip: Grundarchiv lässt sich öffnen")
        }
        XCTAssertTrue(isErr(read(Data([1, 2, 3])), .damaged), "zip: Müll ist damaged")
        XCTAssertTrue(isErr(read(Data()), .damaged), "zip: leere Daten sind damaged")

        // Teilbereich, der nicht bei Index 0 beginnt
        let withPrefix = Data([0xAA, 0xBB, 0xCC]) + basic
        let slice = withPrefix.dropFirst(3)
        XCTAssertTrue(((try? Zip(slice))?.names) == ["a.txt", "b.txt"], "zip: Datenausschnitt ab anderem Index")

        // Verschlüsselungsbit, Methode 12, ZIP64, zu viele Einträge
        let encFlag = Data(makeZip([ZItem(name: "x.txt", payload: zipA, method: 0, flags: 1, usize: zipA.count)]))
        if case .failure = Result(catching: { try Zip(encFlag) }) {
            XCTAssertTrue(true, "zip: Verschlüsselungsbit -> Fehler")
        } else {
            XCTAssertTrue(false, "zip: Verschlüsselungsbit -> Fehler")
        }
        XCTAssertTrue(isErr(read(encFlag), .encrypted), "zip: Verschlüsselungsbit -> encrypted")

        let m12 = Data(makeZip([ZItem(name: "x.txt", payload: zipA, method: 12, flags: 0, usize: zipA.count)]))
        XCTAssertTrue(isErr(read(m12), .unsupported), "zip: Methode 12 -> unsupported")

        let stdOne = makeZip([stored("x.txt", zipA)])
        let zip64 = Data(patch(stdOne, stdOne.count - 22 + 10, 0xFFFF, 2))
        XCTAssertTrue(((try? Zip(zip64)) == nil) && isErr(read(zip64), .unsupported), "zip: ZIP64-Marker -> unsupported")

        let many = Data(patch(stdOne, stdOne.count - 22 + 10, 10_001, 2))
        XCTAssertTrue(isErr(read(many), .tooLarge), "zip: mehr als 10000 Einträge -> tooLarge")

        // Lokaler Header liegt hinter dem Dateiende
        let cd = cdOffset(stdOne)
        let badOff = Data(patch(stdOne, cd + 42, 0x7FFF_FFF0, 4))
        if let z = try? Zip(badOff) {
            var threw = false
            do { _ = try z.entry("x.txt") } catch { threw = true }
            XCTAssertTrue(threw, "zip: Offset hinter Dateiende wirft Fehler")
        } else {
            XCTAssertTrue(false, "zip: Offset-Test baut Archiv")
        }

        // Größe des komprimierten Eintrags über das Dateiende hinaus
        let badSize = Data(patch(stdOne, cd + 20, 0xFF_FFFF, 4))
        var sizeThrew = false
        do {
            let z = try Zip(badSize)
            _ = try z.entry("x.txt")
        } catch {
            sizeThrew = true
        }
        XCTAssertTrue(sizeThrew, "zip: Größe über Dateiende -> Fehler")

        // Abgeschnittener deflate-Strom
        let full = deflateRaw(zipB)
        let halfStream = Array(full[0..<(full.count / 2)])
        let truncatedDoc = Data(makeZip([ZItem(name: "word/document.xml", payload: halfStream, method: 8, flags: 0, usize: zipB.count)]))
        XCTAssertTrue(isErr(read(truncatedDoc), .damaged), "zip: abgeschnittener deflate-Strom -> damaged")

        // Pfadangabe mit ".." bleibt ein harmloser Name
        let evil = Data(makeZip([stored("../../evil", Array("hallo".utf8))]))
        if let z = try? Zip(evil) {
            XCTAssertTrue((try? z.entry("../../evil")) == Data("hallo".utf8), "zip: Name ../../evil wird nur gelesen")
        } else {
            XCTAssertTrue(false, "zip: ../../evil öffnet")
        }
        XCTAssertTrue(isErr(read(evil), .unsupported), "zip: ../../evil ist kein Office-Paket")

        // --- ZIP: Größenlimits
        let bomb = Data(makeZip([deflated("word/document.xml", [UInt8](repeating: 0, count: 60 * 1024 * 1024))]))
        let t0 = Date()
        let bombResult = read(bomb)
        let bombTime = Date().timeIntervalSince(t0)
        XCTAssertTrue(isErr(bombResult, .tooLarge), "zip: 60 MB Zip-Bombe -> tooLarge")
        XCTAssertTrue(bombTime < 3, "zip: Zip-Bombe in unter 3 s (\(String(format: "%.2f", bombTime)) s)")

        let big49 = Data(makeZip([deflated("big", [UInt8](repeating: 1, count: 49 * 1024 * 1024))]))
        if let z = try? Zip(big49) {
            XCTAssertTrue((try? z.entry("big"))?.count == 49 * 1024 * 1024, "zip: 49 MB Eintrag erlaubt")
        } else {
            XCTAssertTrue(false, "zip: 49 MB Archiv öffnet")
        }
        let big51 = Data(makeZip([deflated("big", [UInt8](repeating: 1, count: 50 * 1024 * 1024 + 1))]))
        if let z = try? Zip(big51) {
            var tooBig = false
            do { _ = try z.entry("big") } catch OfficeError.tooLarge { tooBig = true } catch {}
            XCTAssertTrue(tooBig, "zip: 50 MB + 1 Byte -> tooLarge")
        } else {
            XCTAssertTrue(false, "zip: 50 MB + 1 Archiv öffnet")
        }

        // Gesamtlimit: 6 x 45 MB, ab dem fünften Lesen über 200 MB
        let chunk45 = [UInt8](repeating: 2, count: 45 * 1024 * 1024)
        var six: [ZItem] = []
        for i in 0..<6 { six.append(deflated("e\(i)", chunk45)) }
        if let z = try? Zip(Data(makeZip(six))) {
            var okCount = 0
            var lastErr: OfficeError? = nil
            for i in 0..<6 {
                do {
                    _ = try z.entry("e\(i)")
                    okCount += 1
                } catch let e as OfficeError {
                    lastErr = e
                    break
                } catch {
                    break
                }
            }
            XCTAssertTrue(okCount == 4 && lastErr == .tooLarge, "zip: Gesamtlimit 200 MB je Archiv (ok \(okCount))")
        } else {
            XCTAssertTrue(false, "zip: Gesamtlimit-Archiv öffnet")
        }

        // --- OLE / Verschlüsselung
        let utf16Enc: [UInt8] = "EncryptedPackage".utf16.flatMap { [UInt8($0 & 0xFF), UInt8($0 >> 8)] }
        let ole = [UInt8]([0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1]) + [UInt8](repeating: 0, count: 64) + utf16Enc
        XCTAssertTrue(isErr(read(Data(ole)), .encrypted), "ole: EncryptedPackage -> encrypted")
        let oleOther = [UInt8]([0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1]) + [UInt8](repeating: 0, count: 64)
        XCTAssertTrue(isErr(read(Data(oleOther)), .unsupported), "ole: ohne Verschlüsselung -> unsupported")

        // Fremde ZIP-Datei
        let other = Data(makeZip([stored("hello.txt", zipA)]))
        XCTAssertTrue(isErr(read(other), .unsupported), "zip: fremdes Archiv -> unsupported")

        // --- XML-Regeln
        let docType = "<?xml version=\"1.0\"?><!DOCTYPE w:document [<!ENTITY a \"x\">]>"
            + "<w:document xmlns:w=\"\(NS_W)\"><w:body><w:p><w:r><w:t>&a;</w:t></w:r></w:p></w:body></w:document>"
        XCTAssertTrue(isErr(read(docxData(body: docType)), .damaged), "xml: DOCTYPE -> damaged")

        var laughs = "<?xml version=\"1.0\"?><!DOCTYPE lolz [<!ENTITY lol \"lol\"><!ENTITY lol2 \"&lol;&lol;&lol;&lol;\">]>"
        laughs += "<w:document xmlns:w=\"\(NS_W)\"><w:body><w:p><w:r><w:t>&lol2;</w:t></w:r></w:p></w:body></w:document>"
        XCTAssertTrue(isErr(read(docxData(body: laughs)), .damaged), "xml: Billion-Laughs -> damaged")

        let padded = "<?xml version=\"1.0\"?><!--" + String(repeating: "x", count: 5000) + "--><!DOCTYPE w:document>"
            + "<w:document xmlns:w=\"\(NS_W)\"><w:body/></w:document>"
        XCTAssertTrue(isErr(read(docxData(body: padded)), .damaged), "xml: DOCTYPE nach 5000 Bytes vor Wurzel -> damaged")

        var deep = "<w:document xmlns:w=\"\(NS_W)\"><w:body>"
        for _ in 0..<300 { deep += "<w:sdt>" }
        for _ in 0..<300 { deep += "</w:sdt>" }
        deep += "</w:body></w:document>"
        XCTAssertTrue(isErr(read(docxData(body: deep)), .damaged), "xml: Tiefe 300 -> damaged")

        var shallow = "<w:document xmlns:w=\"\(NS_W)\"><w:body>"
        for _ in 0..<150 { shallow += "<w:sdt>" }
        shallow += "<w:p><w:r><w:t>tief</w:t></w:r></w:p>"
        for _ in 0..<150 { shallow += "</w:sdt>" }
        shallow += "</w:body></w:document>"
        XCTAssertTrue(!isErr(read(docxData(body: shallow)), .damaged), "xml: Tiefe 150 wird gelesen")

        // --- docx (handgeschrieben)
        let hand = read(handmadeDocx())
        if case .ok(_, let t) = hand {
            XCTAssertTrue(t == HANDMADE_EXPECTED, "docx: Regeln ergeben den erwarteten Text")
            if t != HANDMADE_EXPECTED { print("---- erhalten ----\n\(t)\n---- erwartet ----\n\(HANDMADE_EXPECTED)") }
        } else {
            XCTAssertTrue(false, "docx: handgeschriebenes Dokument öffnet")
        }
        XCTAssertTrue(titleOf(hand) == "Mein Titel", "docx: Titel aus core.xml")
        XCTAssertTrue(titleOf(read(docxData(body: wDoc(para(r("x")))))) == nil, "docx: ohne core.xml kein Titel")
        XCTAssertTrue(titleOf(read(docxData(body: wDoc(para(r("x"))), core: coreXML(title: "  ")))) == nil, "docx: leerer Titel -> nil")
        XCTAssertTrue(!textOf(hand).contains("Gelöscht") && !textOf(hand).contains("PAGE") && !textOf(hand).contains("Geheim")
              && !textOf(hand).contains("Fallback Text"), "docx: gelöschter, Feld- und versteckter Text fehlen")
        XCTAssertTrue(read(docxData(body: wDoc(""))).isEmptyText, "docx: leeres Dokument -> leerer Text")

        // --- xlsx
        let std = read(standardWorkbook())
        let stdText = textOf(std)
        XCTAssertTrue(!isErr(std, .damaged), "xlsx: Standard-Arbeitsmappe öffnet")
        let daten = [
            "## Daten",
            "| 2025-01-01 | Fett und normal | WAHR | FALSCH | #DIV/0! |",
            "| --- | --- | --- | --- | --- |",
            "| 1900-02-28 | 1900-02-29 | 1900-03-01 | 5 | 45658 |",
            "| 2025-01-01 12:00 | 2025-01-01 | 2025-01-01 06:00 | 1.5 | Text |",
        ]
        for line in daten {
            XCTAssertTrue(stdText.contains(line + "\n") || stdText.hasSuffix(line), "xlsx: Zeile \"\(line.prefix(40))...\"")
        }
        XCTAssertTrue(stdText.contains("| x | 2 |"), "xlsx: Zellen ohne r-Attribut laufen weiter")
        XCTAssertTrue(stdText.contains("| a/b |"), "xlsx: Strich in Zelle wird ersetzt")
        XCTAssertTrue(stdText.contains("## Versteckt (ausgeblendet)"), "xlsx: ausgeblendetes Blatt markiert")
        XCTAssertTrue(!stdText.contains("geheim") || stdText.contains("## Versteckt (ausgeblendet)"), "xlsx: Inhalt ausgeblendeter Blätter nur mit Markierung")
        let iSparse = stdText.range(of: "## Sparse")?.lowerBound
        let iDaten = stdText.range(of: "## Daten")?.lowerBound
        XCTAssertTrue(iSparse != nil && iDaten != nil && iSparse! < iDaten!, "xlsx: Blattreihenfolge aus der Arbeitsmappe")
        XCTAssertTrue(stdText.contains("|  |  | Nur C5 |\n| --- | --- | --- |"), "xlsx: einzelne Zelle C5 ergibt Tabelle")

        XCTAssertTrue(Office.dateText(45658, false) == "2025-01-01", "datum: 45658 -> 2025-01-01")
        XCTAssertTrue(Office.dateText(59, false) == "1900-02-28", "datum: 59 -> 1900-02-28")
        XCTAssertTrue(Office.dateText(60, false) == "1900-02-29", "datum: 60 -> 1900-02-29 (Fehljahr)")
        XCTAssertTrue(Office.dateText(61, false) == "1900-03-01", "datum: 61 -> 1900-03-01")
        XCTAssertTrue(Office.dateText(1, false) == "1900-01-01", "datum: 1 -> 1900-01-01")
        XCTAssertTrue(Office.dateText(45658.5, false) == "2025-01-01 12:00", "datum: Bruchteil -> Uhrzeit")
        XCTAssertTrue(Office.dateText(45658.5 + 7 / 86_400, false) == "2025-01-01 12:00:07", "datum: Sekunden")
        XCTAssertTrue(Office.dateText(0.25, false) == "06:00", "datum: nur Uhrzeit")
        let feld = "<w:r><w:pict><w:txbxContent>" + para(r("Im Textfeld")) + "</w:txbxContent></w:pict></w:r>"
        XCTAssertTrue(textOf(read(docxData(body: wDoc(para(r("Davor") + feld))))) == "Davor Im Textfeld", "docx: Text im Textfeld")
        XCTAssertTrue(Office.dateText(0, true) == "1904-01-01", "datum: 1904-System 0 -> 1904-01-01")
        XCTAssertTrue(Office.dateText(-1, false) == nil && Office.dateText(1e300, false) == nil, "datum: ungültige Werte -> nil")

        let wb1904 = xlsxData([
            SheetDef(name: "Neu", state: nil, rid: "rId1", target: "worksheets/sheet1.xml",
                     xml: sheetXML("<row r=\"1\"><c r=\"A1\" s=\"1\"><v>0</v></c><c r=\"B1\" s=\"1\"><v>1</v></c></row>")),
        ], date1904: true)
        XCTAssertTrue(textOf(read(wb1904)).contains("| 1904-01-01 | 1904-01-02 |"), "xlsx: date1904 im Arbeitsbuch")

        // Zeilen- und Spaltenlimit
        var longRows = ""
        for rr in 1...5001 { longRows += "<row r=\"\(rr)\"><c r=\"A\(rr)\" t=\"inlineStr\"><is><t>z\(rr)</t></is></c></row>" }
        let gross = read(xlsxData([SheetDef(name: "Gross", state: nil, rid: "rId1", target: "worksheets/sheet1.xml", xml: sheetXML(longRows))]))
        let grossLines = textOf(gross).split(separator: "\n").filter { $0.hasPrefix("|") }
        XCTAssertTrue(textOf(gross).contains("(gekürzt)") && grossLines.count == 5001, "xlsx: 5000-Zeilen-Grenze mit (gekürzt)")

        // GS ist Spalte 201 (Index 200): erste Spalte über der Grenze
        let wide = read(xlsxData([SheetDef(name: "Breit", state: nil, rid: "rId1", target: "worksheets/sheet1.xml",
                                          xml: sheetXML("<row r=\"1\"><c r=\"A1\" t=\"inlineStr\"><is><t>x</t></is></c><c r=\"GS1\" t=\"inlineStr\"><is><t>y</t></is></c></row>"))]))
        XCTAssertTrue(textOf(wide).contains("| x |") && textOf(wide).contains("(gekürzt)") && !textOf(wide).contains("y"), "xlsx: 200-Spalten-Grenze mit (gekürzt)")

        // --- pptx
        let pp = read(pptxData())
        let ppText = textOf(pp)
        XCTAssertTrue(ppText == PPTX_EXPECTED, "pptx: Folien, Tabelle, Notizen ergeben erwarteten Text")

        // --- Robustheit
        let base = [UInt8](standardWorkbook())
        var completed = 0
        for n in 0..<base.count {
            _ = read(Data(base[0..<n]))
            completed += 1
        }
        XCTAssertTrue(completed == base.count, "robust: abgeschnittene xlsx bei jeder Länge (\(base.count) Längen) ohne Absturz")

        let docBase = [UInt8](handmadeDocx())
        var docCompleted = 0
        for n in 0..<docBase.count {
            _ = read(Data(docBase[0..<n]))
            docCompleted += 1
        }
        XCTAssertTrue(docCompleted == docBase.count, "robust: abgeschnittene docx bei jeder Länge (\(docBase.count) Längen) ohne Absturz")

        var seed: UInt64 = 0x9E37_79B9_7F4A_7C15
        func nextRand() -> UInt64 {
            seed &+= 0x9E37_79B9_7F4A_7C15
            var z = seed
            z = (z ^ (z >> 30)) &* 0xBF58_476D_1CE4_EC99
            z = (z ^ (z >> 27)) &* 0x94D0_49BB_1331_11EB
            return z ^ (z >> 31)
        }
        var corruptions = 0
        var okAfterCorrupt = 0
        for _ in 0..<2000 {
            var b = base
            let pos = Int(nextRand() % UInt64(b.count))
            b[pos] = UInt8(truncatingIfNeeded: nextRand())
            if case .ok = read(Data(b)) { okAfterCorrupt += 1 }
            corruptions += 1
        }
        XCTAssertTrue(corruptions == 2000, "robust: 2000 zufällige Einzel-Byte-Fehler an xlsx ohne Absturz (ok: \(okAfterCorrupt))")
    }
}
