using System.Buffers.Binary;
using System.Diagnostics;
using System.IO.Compression;
using System.Text;
using static EvelWeb.Pruefer;

namespace EvelWeb;

/// <summary>Word, Excel und PowerPoint, auch kaputt und bösartig. Dieselben Fälle wie in OfficeTests.swift; alle Dateien entstehen hier.</summary>
static class OfficeFaelle
{
    static void Pruefe(bool gut, string was) => Pruefer.Pruefe(gut, was);
    record Teil(string Name, byte[] Daten, int Art = 8, int Merkmale = 0);
    static byte[] U(string s) => Encoding.UTF8.GetBytes(s);
    static Teil Roh(string name, byte[] d) => new(name, d, 0);
    static Teil Klein(string name, string text) => new(name, Packe(U(text)));
    static byte[] Packe(byte[] d) { var m = new MemoryStream(); using (var p = new DeflateStream(m, CompressionLevel.Fastest, true)) p.Write(d); return m.ToArray(); }

    static byte[] MachZip(params Teil[] teile)
    {
        MemoryStream aus = new(), verzeichnis = new();
        void Z(MemoryStream m, params (int Wert, int Bytes)[] w) { var b = new byte[4]; foreach (var (wert, n) in w) { BinaryPrimitives.WriteInt32LittleEndian(b, wert); m.Write(b, 0, n); } }
        foreach (var t in teile)
        {
            var ort = (int)aus.Length; var name = U(t.Name);
            Z(aus, (0x04034b50, 4), (20, 2), (t.Merkmale, 2), (t.Art, 2), (0, 4), (0, 4), (t.Daten.Length, 4), (0, 4), (name.Length, 2), (0, 2));
            aus.Write(name); aus.Write(t.Daten);
            Z(verzeichnis, (0x02014b50, 4), (20, 2), (20, 2), (t.Merkmale, 2), (t.Art, 2), (0, 4), (0, 4), (t.Daten.Length, 4), (0, 4), (name.Length, 2), (0, 2), (0, 2), (0, 2), (0, 2), (0, 4), (ort, 4));
            verzeichnis.Write(name);
        }
        var start = (int)aus.Length;
        verzeichnis.WriteTo(aus);
        Z(aus, (0x06054b50, 4), (0, 4), (teile.Length, 2), (teile.Length, 2), ((int)verzeichnis.Length, 4), (start, 4), (0, 2));
        return aus.ToArray();
    }

    static byte[] Aendere(byte[] d, int stelle, int wert, int n) { var k = (byte[])d.Clone(); for (var i = 0; i < n; i++) k[stelle + i] = (byte)(wert >> (8 * i)); return k; }

    static (string? Titel, string Text, Datei.Fehler Fehler) Lies(byte[] d)
    {
        try { var (titel, text) = Office.Markdown(d); return (titel, text, Datei.Fehler.Keiner); }
        catch (OfficeFehler f) { return (null, "", f.Art); }
    }
    static void Scheitert(byte[] d, Datei.Fehler soll, string was) => Gleich(Lies(d).Fehler, soll, was);

    const string kopf = "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>\n", W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main", REL = "http://schemas.openxmlformats.org/officeDocument/2006/relationships",
        PAKET = "http://schemas.openxmlformats.org/package/2006/relationships", X = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    // Word
    static string Dok(string k) => $"{kopf}<w:document xmlns:w=\"{W}\" xmlns:mc=\"http://schemas.openxmlformats.org/markup-compatibility/2006\" xmlns:r=\"{REL}\"><w:body>{k}</w:body></w:document>";
    static string T(string s) => $"<w:t xml:space=\"preserve\">{s}</w:t>";
    static string R(string s) => $"<w:r>{T(s)}</w:r>";
    static string P(string innen, string? format = null, int? liste = null, int ebene = 0, int? stufe = null)
    {
        var a = (format is null ? "" : $"<w:pStyle w:val=\"{format}\"/>") + (liste is null ? "" : $"<w:numPr><w:ilvl w:val=\"{ebene}\"/><w:numId w:val=\"{liste}\"/></w:numPr>") + (stufe is null ? "" : $"<w:outlineLvl w:val=\"{stufe}\"/>");
        return $"<w:p>{(a == "" ? "" : $"<w:pPr>{a}</w:pPr>")}{innen}</w:p>";
    }
    static string Zelle(string s) => $"<w:tc>{s}</w:tc>";
    static string Zeile(params string[] z) => $"<w:tr>{string.Concat(z)}</w:tr>";
    static string Tab(params string[] z) => $"<w:tbl>{string.Concat(z)}</w:tbl>";
    static readonly string formate = $"{kopf}<w:styles xmlns:w=\"{W}\"><w:style w:type=\"paragraph\" w:styleId=\"Title\"><w:name w:val=\"Title\"/></w:style><w:style w:type=\"paragraph\" w:styleId=\"Heading2\"><w:name w:val=\"heading 2\"/></w:style>"
        + "<w:style w:type=\"paragraph\" w:styleId=\"Heading1\"><w:name w:val=\"Heading 1\"/><w:pPr><w:outlineLvl w:val=\"0\"/></w:pPr></w:style></w:styles>";
    static string Kern(string titel) => $"{kopf}<cp:coreProperties xmlns:cp=\"http://schemas.openxmlformats.org/package/2006/metadata/core-properties\" xmlns:dc=\"http://purl.org/dc/elements/1.1/\"><dc:title>{titel}</dc:title></cp:coreProperties>";

    static byte[] Docx(string dokument, string? noten = null, string? kern = null)
    {
        List<Teil> t = [Klein("word/document.xml", dokument), Klein("word/styles.xml", formate)];
        if (noten is not null) t.Add(Klein("word/footnotes.xml", noten));
        if (kern is not null) t.Add(Klein("docProps/core.xml", kern));
        return MachZip([.. t]);
    }

    static byte[] Vorlage()
    {
        const string BR = "<w:r><w:br/></w:r>";
        var k = P(R("Haupttitel"), "Title") + P(R("Abschnitt Größe äöü ß"), "Heading2") + P(R("Kapitel"), "Heading1") + P(R("Gliederung"), stufe: 2) + P(R("Punkt A"), liste: 1) + P(R("Unterpunkt"), liste: 1, ebene: 1) + P(R("Punkt B"), liste: 1)
            + P(R("Vor") + "<w:r><w:tab/></w:r>" + R("Nach")) + P(R("Zeile1") + BR + R("Zeile2"))
            + P("<w:del w:id=\"1\" w:author=\"x\"><w:r><w:delText>Gelöscht</w:delText></w:r></w:del><w:ins w:id=\"2\" w:author=\"x\">" + R("Neu") + "</w:ins>") + P("<w:r><w:instrText>PAGE</w:instrText></w:r>" + R("Seite"))
            + P($"<w:r><w:rPr><w:vanish/></w:rPr>{T("Geheim")}</w:r><w:r><w:rPr><w:vanish w:val=\"0\"/></w:rPr>{T("Sichtbar")}</w:r>")
            + P($"<mc:AlternateContent><mc:Choice Requires=\"wps\">{R("Choice Text")}</mc:Choice><mc:Fallback>{R("Fallback Text")}</mc:Fallback></mc:AlternateContent>")
            + Tab(Zeile(Zelle(P(R("Name"))), Zelle(P(R("Wert")))), Zeile(Zelle(P(R("a|b"))), Zelle(P(R("x") + BR + R("y")))))
            + Tab(Zeile(Zelle(P(R("A"))), Zelle(P(R("Text")) + Tab(Zeile(Zelle(P(R("Innen"))))))));
        var noten = $"{kopf}<w:footnotes xmlns:w=\"{W}\"><w:footnote w:type=\"separator\" w:id=\"-1\"><w:p><w:r><w:separator/></w:r></w:p></w:footnote><w:footnote w:id=\"1\"><w:p><w:r><w:footnoteRef/></w:r>{R("Fußnote eins")}</w:p></w:footnote></w:footnotes>";
        return Docx(Dok(k), noten, Kern("Mein Titel"));
    }

    const string vorlageText = "# Haupttitel\n\n## Abschnitt Größe äöü ß\n\n# Kapitel\n\n### Gliederung\n\n- Punkt A\n  - Unterpunkt\n- Punkt B\n\nVor Nach\n\nZeile1\nZeile2\n\nNeu\n\nSeite\n\nSichtbar\n\nChoice Text\n\n"
        + "| Name | Wert |\n| --- | --- |\n| a/b | x y |\n\n| A | Text Innen |\n| --- | --- |\n\n## Fußnoten\n\n1. Fußnote eins";

    // Excel
    static string Blatt(string zeilen) => $"{kopf}<worksheet xmlns=\"{X}\"><sheetData>{zeilen}</sheetData></worksheet>";
    static string C(string ort, string text) => $"<c r=\"{ort}\" t=\"inlineStr\"><is><t>{text}</t></is></c>";
    static byte[] Xlsx(bool ab1904, params (string Name, string? Zustand, string Ziel, string Xml)[] blaetter)
    {
        var mappe = $"{kopf}<workbook xmlns=\"{X}\" xmlns:r=\"{REL}\"><workbookPr date1904=\"{(ab1904 ? 1 : 0)}\"/><sheets>"
            + string.Concat(blaetter.Select((b, i) => $"<sheet name=\"{b.Name}\"{(b.Zustand is null ? "" : $" state=\"{b.Zustand}\"")} sheetId=\"1\" r:id=\"rId{i}\"/>")) + "</sheets></workbook>";
        var bez = $"{kopf}<Relationships xmlns=\"{PAKET}\">" + string.Concat(blaetter.Select((b, i) => $"<Relationship Id=\"rId{i}\" Type=\"{REL}/worksheet\" Target=\"{b.Ziel}\"/>")) + "</Relationships>";
        return MachZip([Klein("xl/workbook.xml", mappe), Klein("xl/_rels/workbook.xml.rels", bez), .. blaetter.Select(b => Klein(b.Ziel.StartsWith('/') ? b.Ziel[1..] : "xl/" + b.Ziel, b.Xml)),
            Klein("xl/sharedStrings.xml", $"{kopf}<sst xmlns=\"{X}\"><si><r><t>Fett</t></r><r><t xml:space=\"preserve\"> und normal</t></r><rPh sb=\"0\" eb=\"1\"><t>フ</t></rPh></si></sst>"),
            Klein("xl/styles.xml", $"{kopf}<styleSheet xmlns=\"{X}\"><numFmts count=\"2\"><numFmt numFmtId=\"164\" formatCode=\"DD.MM.YYYY\"/><numFmt numFmtId=\"165\" formatCode=\"&quot;y&quot;0\"/></numFmts>"
                + "<cellXfs count=\"5\"><xf numFmtId=\"0\"/><xf numFmtId=\"14\"/><xf numFmtId=\"164\"/><xf numFmtId=\"165\"/><xf numFmtId=\"22\"/></cellXfs></styleSheet>")]);
    }
    static byte[] Mappe() => Xlsx(false, ("Sparse", null, "/xl/worksheets/sheet2.xml", Blatt($"<row r=\"5\">{C("C5", "Nur C5")}</row>")),
        ("Daten", null, "worksheets/sheet1.xml", Blatt("<row r=\"1\"><c r=\"A1\" s=\"1\"><v>45658</v></c><c r=\"B1\" t=\"s\"><v>0</v></c><c r=\"C1\" t=\"b\"><v>1</v></c><c r=\"D1\" t=\"b\"><v>0</v></c><c r=\"E1\" t=\"e\"><v>#DIV/0!</v></c></row>"
            + "<row r=\"2\"><c r=\"A2\" s=\"1\"><v>59</v></c><c r=\"B2\" s=\"1\"><v>60</v></c><c r=\"C2\" s=\"1\"><v>61</v></c><c r=\"D2\" s=\"3\"><v>5</v></c><c r=\"E2\" s=\"0\"><v>45658</v></c></row>"
            + "<row r=\"3\"><c r=\"A3\" s=\"1\"><v>45658.5</v></c><c r=\"B3\" s=\"2\"><v>45658</v></c><c r=\"C3\" s=\"4\"><v>45658.25</v></c><c r=\"D3\"><v>1.5</v></c><c r=\"E3\" t=\"str\"><f>A1</f><v>Text</v></c></row>"
            + $"<row><c t=\"inlineStr\"><is><t>x</t></is></c><c><v>2</v></c></row><row r=\"5\">{C("A5", "a|b")}{C("D5", "Zelle")}</row>")),
        ("Versteckt", "hidden", "worksheets/sheet3.xml", Blatt($"<row r=\"1\">{C("A1", "geheim")}</row>")));

    // PowerPoint
    static string AP(params string[] laeufe) => $"<a:p>{string.Concat(laeufe)}</a:p>";
    static string AR(string s) => $"<a:r><a:rPr lang=\"de-DE\"/><a:t>{s}</a:t></a:r>";
    static string Form(string? art, string absaetze) => $"<p:sp><p:nvSpPr><p:cNvPr id=\"2\" name=\"x\"/><p:cNvSpPr/><p:nvPr>{(art is null ? "<p:ph idx=\"1\"/>" : $"<p:ph type=\"{art}\"/>")}</p:nvPr></p:nvSpPr><p:spPr/><p:txBody><a:bodyPr/><a:lstStyle/>{absaetze}</p:txBody></p:sp>";
    static string Folie(string art, string formen) => $"{kopf}<p:{art} xmlns:p=\"http://schemas.openxmlformats.org/presentationml/2006/main\" xmlns:a=\"http://schemas.openxmlformats.org/drawingml/2006/main\" xmlns:r=\"{REL}\"><p:cSld><p:spTree><p:nvGrpSpPr><p:cNvPr id=\"1\" name=\"\"/><p:cNvGrpSpPr/><p:nvPr/></p:nvGrpSpPr><p:grpSpPr/>{formen}</p:spTree></p:cSld></p:{art}>";
    static string ATab(params string[][] z) => "<p:graphicFrame><p:nvGraphicFramePr/><p:xfrm/><a:graphic><a:graphicData><a:tbl><a:tblGrid/>" + string.Concat(z.Select(r => "<a:tr h=\"1\">" + string.Concat(r.Select(s => $"<a:tc><a:txBody><a:bodyPr/><a:lstStyle/>{AP(AR(s))}</a:txBody><a:tcPr/></a:tc>")) + "</a:tr>")) + "</a:tbl></a:graphicData></a:graphic></p:graphicFrame>";
    static byte[] Pptx() => MachZip(
        Klein("ppt/presentation.xml", $"{kopf}<p:presentation xmlns:p=\"http://schemas.openxmlformats.org/presentationml/2006/main\" xmlns:r=\"{REL}\"><p:sldIdLst><p:sldId id=\"256\" r:id=\"rId3\"/><p:sldId id=\"257\" r:id=\"rId2\"/></p:sldIdLst></p:presentation>"),
        Klein("ppt/_rels/presentation.xml.rels", $"{kopf}<Relationships xmlns=\"{PAKET}\"><Relationship Id=\"rId2\" Type=\"{REL}/slide\" Target=\"slides/slide1.xml\"/><Relationship Id=\"rId3\" Type=\"{REL}/slide\" Target=\"/ppt/slides/slide2.xml\"/></Relationships>"),
        Klein("ppt/slides/slide1.xml", Folie("sld", Form("title", AP(AR("Zweite Folie"))) + Form(null, AP(AR("Inhalt"))))),
        Klein("ppt/slides/slide2.xml", Folie("sld", Form("title", AP(AR("Erste Folie"))) + Form(null, AP(AR("Punkt eins")) + AP(AR("Zeile a"), "<a:br/>", AR("Zeile b"))) + Form("sldNum", AP(AR("3"))) + ATab(["Spalte A", "Spalte B"], ["1", "2"]))),
        Klein("ppt/slides/_rels/slide2.xml.rels", $"{kopf}<Relationships xmlns=\"{PAKET}\"><Relationship Id=\"rId1\" Type=\"{REL}/notesSlide\" Target=\"../notesSlides/notesSlide1.xml\"/></Relationships>"),
        Klein("ppt/notesSlides/notesSlide1.xml", Folie("notes", Form("body", AP(AR("Sprechernotiz eins"))) + Form("sldNum", AP(AR("99"))))));

    public static byte[] Beispiel(string art) => art == "docx" ? Vorlage() : art == "xlsx" ? Mappe() : Pptx();

    public static int Alle()
    {
        // ZIP
        byte[] a = U("Hallo Welt, das ist Datei A."), b = new byte[5000];
        Array.Fill(b, (byte)'A');
        var grund = new Zip(MachZip(Roh("a.txt", a), new("b.txt", Packe(b))));
        Pruefe(grund.Namen.SequenceEqual(["a.txt", "b.txt"]) && grund.Eintrag("a.txt")!.SequenceEqual(a) && grund.Eintrag("b.txt")!.SequenceEqual(b) && grund.Eintrag("gibt-es-nicht") is null, "ZIP lesen");
        Scheitert([1, 2, 3], Datei.Fehler.Beschaedigt, "Müll"); Scheitert([], Datei.Fehler.Beschaedigt, "leer");
        Scheitert(MachZip(new Teil("x.txt", a, 0, 1)), Datei.Fehler.Passwort, "verschlüsseltes ZIP"); Scheitert(MachZip(new Teil("x.txt", a, 12)), Datei.Fehler.Unbekannt, "Methode 12");
        var eins = MachZip(Roh("x.txt", a));
        Scheitert(Aendere(eins, eins.Length - 12, 0xffff, 2), Datei.Fehler.Unbekannt, "ZIP64"); Scheitert(Aendere(eins, eins.Length - 12, 10_001, 2), Datei.Fehler.ZuGross, "zu viele Einträge");
        var mitte = BinaryPrimitives.ReadInt32LittleEndian(eins.AsSpan(eins.Length - 6));
        Datei.Fehler Hole(byte[] d, string name) { try { new Zip(d).Eintrag(name); return Datei.Fehler.Keiner; } catch (OfficeFehler f) { return f.Art; } }
        Gleich(Hole(Aendere(eins, mitte + 42, 0x7ffffff0, 4), "x.txt"), Datei.Fehler.Beschaedigt, "Ort hinter dem Ende");
        Gleich(Hole(Aendere(eins, mitte + 20, 0xffffff, 4), "x.txt"), Datei.Fehler.Beschaedigt, "Größe über das Ende");
        Scheitert(MachZip(new Teil("word/document.xml", Packe(b)[..10])), Datei.Fehler.Beschaedigt, "abgeschnittener Eintrag");
        Scheitert(MachZip(Roh("../../evil", U("hallo"))), Datei.Fehler.Unbekannt, "fremdes ZIP mit ..");
        var uhr = Stopwatch.StartNew();
        Scheitert(MachZip(new Teil("word/document.xml", Packe(new byte[60 << 20]))), Datei.Fehler.ZuGross, "Packbombe");
        Pruefe(uhr.ElapsedMilliseconds < 5000, $"Packbombe dauert {uhr.ElapsedMilliseconds} ms");
        Gleich(Hole(MachZip(new Teil("g", Packe(new byte[49 << 20]))), "g"), Datei.Fehler.Keiner, "49 MB erlaubt"); Gleich(Hole(MachZip(new Teil("g", Packe(new byte[(50 << 20) + 1]))), "g"), Datei.Fehler.ZuGross, "50 MB und 1 Byte");
        var teil45 = Packe(new byte[45 << 20]);
        var sechs = new Zip(MachZip([.. Enumerable.Range(0, 6).Select(i => new Teil($"e{i}", teil45))]));
        var gelesen = 0; try { for (; gelesen < 6; gelesen++) sechs.Eintrag($"e{gelesen}"); } catch (OfficeFehler) { }
        Gleich(gelesen, 4, "Grenze von 200 MB je Datei");
        byte[] ole = [0xd0, 0xcf, 0x11, 0xe0, 0xa1, 0xb1, 0x1a, 0xe1, .. new byte[64]];
        Scheitert([.. ole, .. Encoding.Unicode.GetBytes("EncryptedPackage")], Datei.Fehler.Passwort, "verschlüsseltes Office"); Scheitert(ole, Datei.Fehler.Unbekannt, "anderes altes Format");

        // XML
        string mitDtd(string dtd, string t) => $"<?xml version=\"1.0\"?>{dtd}<w:document xmlns:w=\"{W}\"><w:body><w:p><w:r><w:t>{t}</w:t></w:r></w:p></w:body></w:document>";
        Scheitert(Docx(mitDtd("<!DOCTYPE w:document [<!ENTITY a \"x\">]>", "&a;")), Datei.Fehler.Beschaedigt, "DOCTYPE");
        Scheitert(Docx(mitDtd("<!DOCTYPE lolz [<!ENTITY lol \"lol\"><!ENTITY lol2 \"&lol;&lol;&lol;&lol;\">]>", "&lol2;")), Datei.Fehler.Beschaedigt, "Billion Laughs");
        Scheitert(Docx(mitDtd("<!--" + new string('x', 5000) + "--><!DOCTYPE w:document>", "x")), Datei.Fehler.Beschaedigt, "DOCTYPE nach 5000 Zeichen");
        string Tief(int n) => Dok(string.Concat(Enumerable.Repeat("<w:sdt>", n)) + P(R("tief")) + string.Concat(Enumerable.Repeat("</w:sdt>", n)));
        Scheitert(Docx(Tief(300)), Datei.Fehler.Beschaedigt, "300 Ebenen"); Scheitert(Docx(Tief(150)), Datei.Fehler.Keiner, "150 Ebenen");

        // Word
        var wort = Lies(Vorlage());
        Gleich(wort.Text, vorlageText, "Word"); Gleich(wort.Titel, "Mein Titel", "Titel");
        Pruefe(Lies(Docx(Dok(P(R("x"))))).Titel is null && Lies(Docx(Dok(P(R("x"))), kern: Kern("  "))).Titel is null, "ohne Titel");
        Gleich(Lies(Docx(Dok(""))), (null, "", Datei.Fehler.Keiner), "leeres Dokument");
        Gleich(Lies(Docx(Dok(P(R("Davor") + $"<w:r><w:pict><w:txbxContent>{P(R("Im Textfeld"))}</w:txbxContent></w:pict></w:r>")))).Text, "Davor Im Textfeld", "Textfeld");

        // Excel
        var x = Lies(Mappe()).Text;
        foreach (var z in new[] { "## Daten\n\n| 2025-01-01 | Fett und normal | WAHR | FALSCH | #DIV/0! |\n| --- | --- | --- | --- | --- |\n| 1900-02-28 | 1900-02-29 | 1900-03-01 | 5 | 45658 |\n| 2025-01-01 12:00 | 2025-01-01 | 2025-01-01 06:00 | 1.5 | Text |\n",
            "| x | 2 |", "| a/b |", "## Versteckt (ausgeblendet)", "|  |  | Nur C5 |\n| --- | --- | --- |" }) Pruefe(x.Contains(z), $"Excel ohne «{z.ReplaceLineEndings("⏎")}»: {x.ReplaceLineEndings("⏎")}");
        Pruefe(x.IndexOf("## Sparse", StringComparison.Ordinal) < x.IndexOf("## Daten", StringComparison.Ordinal), "Reihenfolge der Blätter");
        foreach (var (wert, ab, soll) in new (double, bool, string?)[] { (45658, false, "2025-01-01"), (59, false, "1900-02-28"), (60, false, "1900-02-29"), (61, false, "1900-03-01"), (1, false, "1900-01-01"), (45658.5, false, "2025-01-01 12:00"), (45658.5 + 7.0 / 86_400, false, "2025-01-01 12:00:07"),
            (0.25, false, "06:00"), (0, true, "1904-01-01"), (-1, false, null), (1e300, false, null), (2_958_465, false, "9999-12-31"), (2_958_465, true, null) }) Gleich(Office.DatumsText(wert, ab), soll, $"Datum {wert}");
        Pruefe(Lies(Xlsx(true, ("Neu", null, "worksheets/sheet1.xml", Blatt("<row r=\"1\"><c r=\"A1\" s=\"1\"><v>0</v></c><c r=\"B1\" s=\"1\"><v>1</v></c></row>")))).Text.Contains("| 1904-01-01 | 1904-01-02 |"), "Zählung ab 1904");
        var gross = Lies(Xlsx(false, ("Gross", null, "worksheets/sheet1.xml", Blatt(string.Concat(Enumerable.Range(1, 5001).Select(i => $"<row r=\"{i}\">{C("A" + i, "z" + i)}</row>")))))).Text;
        Pruefe(gross.Contains("(gekürzt)") && gross.Split('\n').Count(z => z.StartsWith('|')) == 5001, "Grenze von 5000 Zeilen");
        var breit = Lies(Xlsx(false, ("Breit", null, "worksheets/sheet1.xml", Blatt($"<row r=\"1\">{C("A1", "x")}{C("GS1", "y")}</row>")))).Text;
        Pruefe(breit.Contains("| x |") && breit.Contains("(gekürzt)") && !breit.Contains('y'), "Grenze von 200 Spalten");

        // PowerPoint
        Gleich(Lies(Pptx()).Text, "## Folie 1\n\nErste Folie\nPunkt eins\nZeile a Zeile b\n\n| Spalte A | Spalte B |\n| --- | --- |\n| 1 | 2 |\n\nNotizen: Sprechernotiz eins\n\n## Folie 2\n\nZweite Folie\nInhalt", "PowerPoint");

        // Nichts darf mit einem anderen Fehler enden als mit einer Meldung.
        var zufall = new Random(1);
        foreach (var (art, ganz) in new[] { ("xlsx", Mappe()), ("docx", Vorlage()), ("pptx", Pptx()) })
        {
            var abstuerze = 0;
            void Versuch(byte[] d) { try { Lies(d); } catch (Exception e) { if (abstuerze++ == 0) Pruefe(false, $"{art} kaputt: {e}"); } }
            for (var n = 0; n < ganz.Length; n++) Versuch(ganz[..n]);
            for (var n = 0; n < 2000; n++) { var k = (byte[])ganz.Clone(); k[zufall.Next(k.Length)] = (byte)zufall.Next(256); Versuch(k); }
            Pruefe(abstuerze == 0, $"{art}: {abstuerze} von {ganz.Length + 2000} kaputten Dateien enden falsch");
        }
        // Alte Formate: Hier fängt der Käfig jeden Fehler, aber keine Schleife darf ewig laufen.
        foreach (var name in new[] { "tee.doc", "tee.rtf" })
        {
            var ganz = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "proben", name)); uhr.Restart();
            for (var n = 0; n < 1500; n++)
            {
                var k = (byte[])ganz.Clone();
                for (var i = zufall.Next(1, 6); i > 0; i--) k[zufall.Next(k.Length)] = (byte)zufall.Next(256);
                try { if (name == "tee.doc") Word97.Doc(k); else Word97.Rtf(k); } catch (Exception) { }
            }
            Pruefe(uhr.ElapsedMilliseconds < 20_000, $"{name}: 1500 kaputte Dateien dauern {uhr.ElapsedMilliseconds} ms");
        }
        return Ende("Word, Excel, PowerPoint und kaputte Dateien");
    }
}
