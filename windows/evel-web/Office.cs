using System.Buffers.Binary;
using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Xml;

namespace EvelWeb;

sealed class OfficeFehler(Datei.Fehler art) : Exception(art.ToString()) { public Datei.Fehler Art => art; }

/// <summary>Liest einzelne Einträge eines ZIP-Archivs aus dem Speicher. Schreibt nie auf die Festplatte.</summary>
sealed class Zip
{
    public const int HoechstensEintraege = 10_000, HoechstensEintrag = 50 * 1024 * 1024, HoechstensAlles = 200 * 1024 * 1024;
    readonly byte[] d;
    readonly List<(string Name, int Art, int Laenge, int Ort)> eintraege = [];
    int verbraucht;

    public IEnumerable<string> Namen => eintraege.Select(e => e.Name);

    public Zip(byte[] daten)
    {
        d = daten;
        // Verzeichnis-Ende suchen, höchstens 64 KB Kommentar
        var e = -1;
        for (var i = d.Length - 22; i >= Math.Max(0, d.Length - 22 - 65_535); i--)
            if (U32(i) == 0x06054b50 && i + 22 + U16(i + 20) <= d.Length) { e = i; break; }
        if (e < 0) throw Kaputt();
        int anzahl = U16(e + 10); long groesse = U32(e + 12), start = U32(e + 16);
        // ZIP64 und geteilte Archive nicht unterstützt
        if (anzahl == 0xffff || groesse == 0xffffffff || start == 0xffffffff || e >= 20 && U32(e - 20) == 0x07064b50 || U16(e + 4) != 0 || U16(e + 6) != 0) throw new OfficeFehler(Datei.Fehler.Unbekannt);
        if (anzahl > HoechstensEintraege) throw new OfficeFehler(Datei.Fehler.ZuGross);
        if (start + groesse > d.Length) throw Kaputt();
        long p = start;
        for (var n = 0; n < anzahl; n++)
        {
            if (U32(p) != 0x02014b50) throw Kaputt();
            int name = U16(p + 28), ganz = 46 + name + U16(p + 30) + U16(p + 32), art = U16(p + 10);
            long laenge = U32(p + 20), ort = U32(p + 42);
            if (p + ganz > start + groesse) throw Kaputt();
            if ((U16(p + 8) & 1) != 0) throw new OfficeFehler(Datei.Fehler.Passwort);
            if (art is not (0 or 8)) throw new OfficeFehler(Datei.Fehler.Unbekannt);
            eintraege.Add((Encoding.UTF8.GetString(d, (int)p + 46, name), art, (int)Math.Min(laenge, int.MaxValue), (int)Math.Min(ort, int.MaxValue)));
            p += ganz;
        }
    }

    /// <summary>Null: Den Eintrag gibt es nicht. Bei doppelten Namen gilt der erste.</summary>
    public byte[]? Eintrag(string name)
    {
        var stelle = eintraege.FindIndex(x => x.Name == name);
        if (stelle < 0) return null;
        var (_, art, laenge, ort) = eintraege[stelle];
        if (U32(ort) != 0x04034b50) throw Kaputt();
        var start = (long)ort + 30 + U16((long)ort + 26) + U16((long)ort + 28);
        if (start + laenge > d.Length) throw Kaputt();
        var grenze = Math.Min(HoechstensEintrag, HoechstensAlles - verbraucht);
        var aus = new MemoryStream();
        using Stream roh = new MemoryStream(d, (int)start, laenge), strom = art == 0 ? roh : new DeflateStream(roh, CompressionMode.Decompress);
        var teil = new byte[65_536];
        try
        {
            for (int n; (n = strom.Read(teil)) > 0;)
            {
                if (aus.Length + n > grenze) throw new OfficeFehler(Datei.Fehler.ZuGross);
                aus.Write(teil, 0, n);
            }
        }
        catch (InvalidDataException) { throw Kaputt(); }
        verbraucht += (int)aus.Length;
        return aus.ToArray();
    }

    static OfficeFehler Kaputt() => new(Datei.Fehler.Beschaedigt);
    int U16(long o) => o >= 0 && o <= d.Length - 2 ? BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan((int)o)) : throw Kaputt();
    uint U32(long o) => o >= 0 && o <= d.Length - 4 ? BinaryPrimitives.ReadUInt32LittleEndian(d.AsSpan((int)o)) : throw Kaputt();
}

/// <summary>Einfacher Baum aus einer XML-Datei. Namen ohne Präfix.</summary>
sealed class Knoten(string name)
{
    public string Name => name;
    public readonly Dictionary<string, string> Eigen = [], Fremd = [];
    public readonly List<Knoten> Kinder = [];
    public readonly StringBuilder Text = new();

    /// <summary>Attribut nach Namen ohne Präfix. Das ohne Präfix hat Vorrang.</summary>
    public string? Wert(string n) => Eigen.GetValueOrDefault(n) ?? Fremd.GetValueOrDefault(n);
    /// <summary>r:id, die Beziehung zu einem anderen Teil.</summary>
    public string? Beziehung => Fremd.GetValueOrDefault("id");
    public Knoten? Kind(string n) => Kinder.Find(k => k.Name == n);
    public IEnumerable<Knoten> Alle(string n) => Kinder.Where(k => k.Name == n);
    public string Inhalt() => Name == "#text" ? Text.ToString() : string.Concat(Kinder.Select(k => k.Inhalt()));
}

/// <summary>Word, Excel und PowerPoint zu Markdown. Dieselben Regeln wie auf dem Mac (Office.swift). Läuft nur im Käfig.</summary>
static class Office
{
    const int hoechstensTiefe = 200, hoechstensSpalten = 200, hoechstensZeilen = 5_000;

    /// <summary>Sammelt Blöcke. Enge Folgen (Listen, Zeilen einer Folie) trennt nur ein Zeilenumbruch.</summary>
    sealed class Sammler
    {
        readonly StringBuilder aus = new();
        bool vorherEng;
        public void Dazu(string s, bool eng = false)
        {
            if (s == "") return;
            if (aus.Length > 0) aus.Append(eng && vorherEng ? "\n" : "\n\n");
            aus.Append(s);
            vorherEng = eng;
        }
        public override string ToString() => aus.ToString();
    }

    public static (string? Titel, string Text) Markdown(byte[] daten)
    {
        if (daten.AsSpan().StartsWith<byte>([0xd0, 0xcf, 0x11, 0xe0]))
            throw new OfficeFehler(daten.AsSpan().IndexOf(Encoding.Unicode.GetBytes("EncryptedPackage")) >= 0 ? Datei.Fehler.Passwort : Datei.Fehler.Unbekannt);
        var zip = new Zip(daten);
        var titel = Teil(zip, "docProps/core.xml") is { } kern ? Suche(kern, "title")?.Inhalt().Trim() : null;
        var namen = zip.Namen.ToHashSet();
        var text = namen.Contains("word/document.xml") ? Docx(zip) : namen.Contains("xl/workbook.xml") ? Xlsx(zip) : namen.Contains("ppt/presentation.xml") ? Pptx(zip) : throw new OfficeFehler(Datei.Fehler.Unbekannt);
        while (text.Contains("\n\n\n")) text = text.Replace("\n\n\n", "\n\n");
        return (titel == "" ? null : titel, text.Trim());
    }

    // Hilfen

    static OfficeFehler Kaputt() => new(Datei.Fehler.Beschaedigt);
    static Knoten? Teil(Zip zip, string name) => zip.Eintrag(name) is { } d ? Xml(d) : null;
    static Knoten Pflicht(Zip zip, string name) => Teil(zip, name) ?? throw Kaputt();
    static string Glatt(string s) => s.Trim(' ', '\t', '\u00a0');

    static Dictionary<string, (string Art, string Ziel)> Beziehungen(Zip zip, string pfad)
    {
        var aus = new Dictionary<string, (string, string)>();
        foreach (var x in Teil(zip, pfad)?.Alle("Relationship") ?? [])
            if (x.Wert("Id") is { } id && x.Wert("Target") is { } ziel) aus[id] = (x.Wert("Type") ?? "", ziel);
        return aus;
    }

    /// <summary>Zielpfad einer Beziehung. `ordner` endet mit "/" oder ist leer.</summary>
    static string Pfad(string ziel, string ordner)
    {
        var teile = new List<string>();
        foreach (var p in (ziel.StartsWith('/') ? ziel : ordner + ziel).Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            if (p == ".") continue;
            if (p != "..") teile.Add(p); else if (teile.Count > 0) teile.RemoveAt(teile.Count - 1);
        }
        return string.Join('/', teile);
    }

    static Knoten? Suche(Knoten k, string name) => k.Kind(name) ?? k.Kinder.Select(c => Suche(c, name)).FirstOrDefault(f => f is not null);
    static bool An(Knoten? k) => k is not null && k.Wert("val") is not ("0" or "false");
    static int? Zahl(string? s) => int.TryParse(s, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var z) ? z : null;
    static int? Zahl(Knoten? k) => Zahl(k?.Wert("val"));

    /// <summary>DOCTYPE und ENTITY kommen in Office-Dateien nicht vor und werden abgewiesen.</summary>
    static Knoten Xml(byte[] bytes)
    {
        try
        {
            using var r = XmlReader.Create(new MemoryStream(bytes), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, IgnoreComments = true, IgnoreProcessingInstructions = true });
            var oben = new Knoten("#doc");
            var stapel = new Stack<Knoten>();
            stapel.Push(oben);
            while (r.Read())
            {
                switch (r.NodeType)
                {
                    case XmlNodeType.Element:
                        if (stapel.Count > hoechstensTiefe) throw Kaputt();
                        var k = new Knoten(r.LocalName);
                        stapel.Peek().Kinder.Add(k);
                        var leer = r.IsEmptyElement;
                        while (r.MoveToNextAttribute())
                            if (r.Prefix == "") k.Eigen[r.LocalName] = r.Value; else if (r.Prefix != "xmlns") k.Fremd.TryAdd(r.LocalName, r.Value);
                        if (!leer) stapel.Push(k);
                        break;
                    case XmlNodeType.EndElement: stapel.Pop(); break;
                    case XmlNodeType.Text or XmlNodeType.CDATA or XmlNodeType.Whitespace or XmlNodeType.SignificantWhitespace:
                        var kinder = stapel.Peek().Kinder;
                        if (kinder.Count == 0 || kinder[^1].Name != "#text") kinder.Add(new("#text"));
                        kinder[^1].Text.Append(r.Value);
                        break;
                }
            }
            return oben.Kinder.Find(k => k.Name != "#text") ?? throw Kaputt();
        }
        catch (XmlException) { throw Kaputt(); }
    }

    static string Tabelle(List<List<string>> zeilen)
    {
        var spalten = zeilen.Select(z => z.Count).DefaultIfEmpty().Max();
        if (spalten == 0) return "";
        var aus = zeilen.Select(z => "| " + string.Join(" | ", Enumerable.Range(0, spalten).Select(i => i < z.Count ? Zelle(z[i]) : "")) + " |").ToList();
        aus.Insert(1, "|" + string.Concat(Enumerable.Repeat(" --- |", spalten)));
        return string.Join('\n', aus);
    }

    static string Zelle(string s) => Glatt(s.ReplaceLineEndings(" ").Replace('|', '/'));

    // Word

    static string Docx(Zip zip)
    {
        var koerper = Pflicht(zip, "word/document.xml").Kind("body") ?? throw Kaputt();
        var formate = new Dictionary<string, (string Name, int? Stufe)>();
        foreach (var s in Teil(zip, "word/styles.xml")?.Alle("style") ?? [])
            if (s.Wert("styleId") is { } id) formate[id] = (s.Kind("name")?.Wert("val") ?? "", Zahl(s.Kind("pPr")?.Kind("outlineLvl")));
        var md = new Sammler();
        Bloecke(koerper, formate, md);
        // Fußnoten: Trennzeichen überspringen
        var noten = (Teil(zip, "word/footnotes.xml")?.Alle("footnote") ?? []).Where(f => f.Wert("type") is not ("separator" or "continuationSeparator" or "continuationNotice"))
            .Select(f => string.Join(' ', f.Alle("p").Select(Absatz).Where(t => t != ""))).Where(t => t != "").ToList();
        if (noten.Count > 0)
        {
            md.Dazu("## " + T("Fußnoten", "Footnotes"));
            md.Dazu(string.Join('\n', noten.Select((t, i) => $"{i + 1}. {t}")));
        }
        return md.ToString();
    }

    static void Bloecke(Knoten n, Dictionary<string, (string, int?)> formate, Sammler md)
    {
        foreach (var c in n.Kinder)
            switch (c.Name)
            {
                case "p": AbsatzBlock(c, formate, md); break;
                case "tbl": md.Dazu(Tabelle(Zeilen(c))); break;
                case "sdt": if (c.Kind("sdtContent") is { } inhalt) Bloecke(inhalt, formate, md); break;
                case "AlternateContent": if (c.Kind("Choice") is { } wahl) Bloecke(wahl, formate, md); break;
            }
    }

    static void AbsatzBlock(Knoten p, Dictionary<string, (string, int?)> formate, Sammler md)
    {
        var text = Absatz(p);
        if (text == "") return;
        var art = p.Kind("pPr");
        if (Ueberschrift(art, formate) is { } stufe) md.Dazu(new string('#', stufe) + " " + text);
        else if (art?.Kind("numPr") is { } liste && Zahl(liste.Kind("numId")) != 0)
            md.Dazu(new string(' ', 2 * Math.Clamp(Zahl(liste.Kind("ilvl")) ?? 0, 0, 8)) + "- " + text, eng: true);
        else md.Dazu(text);
    }

    /// <summary>Stufe 1 bis 6 oder null.</summary>
    static int? Ueberschrift(Knoten? art, Dictionary<string, (string Name, int? Stufe)> formate)
    {
        int? stufe = null;
        if (art?.Kind("pStyle")?.Wert("val") is { } id && formate.TryGetValue(id, out var f))
        {
            var n = f.Name.ToLowerInvariant().Trim();
            if (n == "title") return 1;
            if (n.StartsWith("heading", StringComparison.Ordinal) && Zahl(n[7..].Trim()) is >= 1 and var k) return Math.Min(k, 6);
            stufe = f.Stufe;
        }
        if (Zahl(art?.Kind("outlineLvl")) is >= 0 and <= 8 and var o) return Math.Min(o + 1, 6);
        return stufe is >= 0 and <= 8 ? Math.Min(stufe.Value + 1, 6) : null;
    }

    static string Absatz(Knoten p) => Glatt(Fliess(p));

    /// <summary>Text eines Absatzes oder Laufs. Gelöschter, versteckter und Zeichnungstext fällt weg.</summary>
    static string Fliess(Knoten n) => string.Concat(n.Kinder.Select(c => c.Name switch
    {
        "r" => An(c.Kind("rPr")?.Kind("vanish")) ? "" : Fliess(c),
        "t" => c.Inhalt(),
        "tab" or "ptab" => " ",
        "br" or "cr" => "\n",
        "noBreakHyphen" => "-",
        "AlternateContent" => c.Kind("Choice") is { } wahl ? Fliess(wahl) : "",
        // Vom Bild nur der Text in Textfeldern.
        "drawing" or "pict" or "object" => string.Concat(Felder(c).Select(f => " " + Fliess(f) + " ")),
        "delText" or "delInstrText" or "instrText" or "del" or "moveFrom" or "rPr" or "pPr" or "#text" => "",
        _ => Fliess(c),
    }));

    static IEnumerable<Knoten> Felder(Knoten n) => n.Kinder.SelectMany(k => k.Name == "txbxContent" ? k.Alle("p") : Felder(k));

    static List<List<string>> Zeilen(Knoten tabelle) => [.. tabelle.Alle("tr").Select(z => z.Alle("tc").Select(c => string.Join(' ', ZellTeile(c))).ToList())];

    static IEnumerable<string> ZellTeile(Knoten n) => n.Kinder.SelectMany(c => c.Name switch
    {
        "p" => new[] { Absatz(c) }.AsEnumerable(),
        // verschachtelte Tabelle: nur der Text
        "tbl" => Zeilen(c).SelectMany(z => z),
        "sdt" when c.Kind("sdtContent") is { } inhalt => ZellTeile(inhalt),
        _ => [],
    }).Where(t => t != "");

    // Excel

    static string Xlsx(Zip zip)
    {
        var mappe = Pflicht(zip, "xl/workbook.xml");
        var ab1904 = mappe.Kind("workbookPr")?.Wert("date1904") is "1" or "true";
        var beziehungen = Beziehungen(zip, "xl/_rels/workbook.xml.rels");
        var texte = (Teil(zip, "xl/sharedStrings.xml")?.Alle("si") ?? []).Select(ZellText).ToList();
        var datum = Teil(zip, "xl/styles.xml") is { } st ? DatumsFormate(st) : [];
        var md = new Sammler();
        foreach (var blatt in mappe.Kind("sheets")?.Alle("sheet") ?? [])
        {
            if (blatt.Beziehung is not { } id || !beziehungen.TryGetValue(id, out var b)) throw Kaputt();
            var (gitter, gekuerzt) = Gitter(Pflicht(zip, Pfad(b.Ziel, "xl/")), texte, datum, ab1904);
            md.Dazu("## " + blatt.Wert("name") + (blatt.Wert("state") is "hidden" or "veryHidden" ? T(" (ausgeblendet)", " (hidden)") : ""));
            if (gitter.Count > 0)
            {
                var spalten = gitter.Values.Max(z => z.Keys.Max()) + 1;
                md.Dazu(Tabelle([.. gitter.Values.Select(z => Enumerable.Range(0, spalten).Select(s => z.GetValueOrDefault(s, "")).ToList())]));
            }
            if (gekuerzt) md.Dazu(T("(gekürzt)", "(shortened)"));
        }
        return md.ToString();
    }

    /// <summary>Text einer Zelle ohne Lautschrift (rPh).</summary>
    static string ZellText(Knoten n) => string.Concat(n.Kinder.Select(c => c.Name switch { "t" => c.Inhalt(), "rPh" or "phoneticPr" or "#text" => "", _ => ZellText(c) }));

    /// <summary>Welche Zellformate sind Datum?</summary>
    static List<bool> DatumsFormate(Knoten st)
    {
        var eigene = new Dictionary<int, string>();
        foreach (var f in st.Kind("numFmts")?.Alle("numFmt") ?? [])
            if (Zahl(f.Wert("numFmtId")) is { } id && f.Wert("formatCode") is { } code) eigene[id] = code;
        return [.. (st.Kind("cellXfs")?.Alle("xf") ?? []).Select(x => Zahl(x.Wert("numFmtId")) ?? 0).Select(id => id is >= 14 and <= 22 or >= 45 and <= 47 || eigene.TryGetValue(id, out var code) && IstDatum(code))];
    }

    /// <summary>Datum oder Uhrzeit: y, h, oder d zusammen mit m. Texte in "" und [] zählen nicht.</summary>
    static bool IstDatum(string code)
    {
        var s = new StringBuilder(); var bis = '\0'; var weiter = false;
        foreach (var c in code.ToLowerInvariant())
        {
            if (bis != '\0') { if (c == bis) bis = '\0'; }
            else if (weiter) weiter = false;
            else if (c == '"') bis = '"';
            else if (c == '[') bis = ']';
            else if (c == '\\') weiter = true;
            else s.Append(c);
        }
        var t = s.ToString();
        return t.Contains('y') || t.Contains('h') || t.Contains('d') && t.Contains('m');
    }

    static (SortedDictionary<int, Dictionary<int, string>>, bool) Gitter(Knoten blatt, List<string> texte, List<bool> datum, bool ab1904)
    {
        var gitter = new SortedDictionary<int, Dictionary<int, string>>();
        var gekuerzt = false;
        var zeile = -1;
        foreach (var r in blatt.Kind("sheetData")?.Alle("row") ?? [])
        {
            zeile = Zahl(r.Wert("r")) is >= 1 and var n ? n - 1 : zeile + 1;
            var spalte = -1;
            foreach (var c in r.Alle("c"))
            {
                (zeile, spalte) = Stelle(c.Wert("r")) ?? (zeile, spalte + 1);
                var text = ZellWert(c, texte, datum, ab1904);
                if (text == "") continue;
                if (zeile >= hoechstensZeilen || spalte >= hoechstensSpalten) { gekuerzt = true; continue; }
                if (!gitter.TryGetValue(zeile, out var z)) gitter[zeile] = z = [];
                z[spalte] = text;
            }
        }
        return (gitter, gekuerzt);
    }

    /// <summary>"C5" → Zeile 4, Spalte 2 (beide ab 0).</summary>
    static (int, int)? Stelle(string? ort)
    {
        var buchstaben = ort?.TakeWhile(char.IsAsciiLetterUpper).Count() ?? 0;
        if (buchstaben == 0 || !ort![buchstaben..].All(char.IsAsciiDigit) || Zahl(ort[buchstaben..]) is not (>= 1 and var zeile)) return null;
        return (zeile - 1, ort[..buchstaben].Aggregate(0, (s, c) => Math.Min(s * 26 + c - 'A' + 1, 1_000_000)) - 1);
    }

    static string ZellWert(Knoten c, List<string> texte, List<bool> datum, bool ab1904)
    {
        var v = c.Kind("v")?.Inhalt() ?? "";
        switch (c.Wert("t") ?? "n")
        {
            case "s": return Zahl(v) is >= 0 and var i && i < texte.Count ? texte[i] : "";
            case "inlineStr": return c.Kind("is") is { } drin ? ZellText(drin) : "";
            case "str" or "e": return v;
            case "b": return v == "" ? "" : v == "1" ? T("WAHR", "TRUE") : T("FALSCH", "FALSE");
        }
        if (!double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) || !double.IsFinite(d)) return v;
        if (Zahl(c.Wert("s") ?? "0") is >= 0 and var f && f < datum.Count && datum[f] && DatumsText(d, ab1904) is { } t) return t;
        return d == Math.Round(d) && Math.Abs(d) < 1e15 ? ((long)d).ToString(CultureInfo.InvariantCulture) : d.ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>Excels Zählung zu "2025-01-31", mit Uhrzeit bei einem Bruchteil. Null bei ungültigen Werten.</summary>
    public static string? DatumsText(double s, bool ab1904)
    {
        if (!double.IsFinite(s) || s < 0 || s >= (ab1904 ? 2_957_004 : 2_958_466)) return null;
        var tage = (int)Math.Floor(s);
        var sekunden = (int)Math.Round((s - tage) * 86_400) % 86_400;
        // Excel rechnet 1900 fälschlich mit einem 29. Februar.
        var tag = ab1904 ? new DateTime(1904, 1, 1).AddDays(tage).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : tage == 0 ? "" : tage == 60 ? "1900-02-29"
            : new DateTime(1899, 12, tage < 60 ? 31 : 30).AddDays(tage).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var zeit = sekunden == 0 ? "" : TimeSpan.FromSeconds(sekunden).ToString(sekunden % 60 == 0 ? @"hh\:mm" : @"hh\:mm\:ss", CultureInfo.InvariantCulture);
        return tag == "" && zeit == "" ? null : $"{tag} {zeit}".Trim();
    }

    // PowerPoint

    static string Pptx(Zip zip)
    {
        var alles = Pflicht(zip, "ppt/presentation.xml");
        var beziehungen = Beziehungen(zip, "ppt/_rels/presentation.xml.rels");
        var md = new Sammler();
        var n = 0;
        foreach (var s in alles.Kind("sldIdLst")?.Alle("sldId") ?? [])
        {
            if (s.Beziehung is not { } id || !beziehungen.TryGetValue(id, out var b)) throw Kaputt();
            var pfad = Pfad(b.Ziel, "ppt/");
            var folie = new Sammler();
            folie.Dazu(T("## Folie ", "## Slide ") + ++n);
            foreach (var (text, istTabelle) in Formen(Pflicht(zip, pfad).Kind("cSld")?.Kind("spTree"))) folie.Dazu(text, eng: !istTabelle);
            var ordner = pfad[..(pfad.LastIndexOf('/') + 1)];
            var notiz = Beziehungen(zip, $"{ordner}_rels/{pfad[ordner.Length..]}.rels").Values.FirstOrDefault(r => r.Art.EndsWith("/notesSlide", StringComparison.Ordinal));
            if (notiz.Ziel is not null)
            {
                var text = string.Join(' ', Formen(Pflicht(zip, Pfad(notiz.Ziel, ordner)).Kind("cSld")?.Kind("spTree")).Where(f => !f.IstTabelle).Select(f => f.Text));
                if (text != "") folie.Dazu(T("Notizen: ", "Notes: ") + text);
            }
            md.Dazu(folie.ToString());
        }
        return md.ToString();
    }

    /// <summary>Formen in der Reihenfolge der Datei. Foliennummern fallen weg.</summary>
    static IEnumerable<(string Text, bool IstTabelle)> Formen(Knoten? n)
    {
        foreach (var c in n?.Kinder ?? [])
            switch (c.Name)
            {
                case "sp" when c.Kind("nvSpPr")?.Kind("nvPr")?.Kind("ph")?.Wert("type") != "sldNum":
                    foreach (var t in Absaetze(c)) yield return (t, false);
                    break;
                case "graphicFrame" when c.Kind("graphic")?.Kind("graphicData")?.Kind("tbl") is { } tabelle:
                    yield return (Tabelle([.. tabelle.Alle("tr").Select(z => z.Alle("tc").Select(f => string.Join(' ', Absaetze(f))).ToList())]), true);
                    break;
                case "grpSp":
                    foreach (var f in Formen(c)) yield return f;
                    break;
            }
    }

    static IEnumerable<string> Absaetze(Knoten n) => (n.Kind("txBody")?.Alle("p") ?? []).Select(p => Glatt(FolienText(p))).Where(t => t != "");

    static string FolienText(Knoten n) => n.Name switch
    {
        "t" => n.Inhalt(),
        "br" => " ",
        "pPr" or "endParaRPr" or "rPr" or "#text" => "",
        _ => string.Concat(n.Kinder.Select(FolienText)),
    };
}
