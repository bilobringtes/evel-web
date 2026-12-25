using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Net;
using System.Net.Sockets;
using System.Text;
using EvelWeb;
using UglyToad.PdfPig.Writer;

Console.OutputEncoding = Encoding.UTF8;
var fehler = 0;
if (Environment.GetEnvironmentVariable("EVEL_RECHTE") is { } r) Datei.FuerErkennung = r.Split(',', StringSplitOptions.RemoveEmptyEntries);
void Pruefe(bool gut, string was) { Console.WriteLine($"{(gut ? "gut   " : "FEHLER")} {was}"); if (!gut) fehler++; }

switch (args[0])
{
    case Datei.Schalter: await Datei.ImKaefig(); return 0;
    case Datei.ErkenneSchalter: await Datei.ErkenneImKaefig(); return 0;
    case Angriff.Schalter: Angriff.Laufe(args[1..]); return 0;

    case "html" or "html-frei":
        Browser.OhneSchutz = args[0] == "html-frei";
        try
        {
            var s = await Browser.LiesHtml(File.ReadAllText(args[1]));
            Console.WriteLine($"{s.Titel} | {s.Text.ReplaceLineEndings(" ")}");
        }
        catch (Exception e) { Console.WriteLine("FEHLER " + e.Message.ReplaceLineEndings(" ")); }
        await Browser.Aufgeraeumt();
        return 0;

    // Wie das fertige Programm, aber mit erfundenen Namen. Je Adresse eine Zeile mit der ganzen Antwort als JSON.
    case "web":
        Browser.OhneSchutz = Environment.GetEnvironmentVariable("EVEL_FREI") is not null;
        foreach (var e in args[1] == "--laden" ? [await Ausgabe.Lade(args[2])] : await Ausgabe.Lies(args[1..], false)) Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(e.Text));
        await Browser.Aufgeraeumt();
        return 0;

    case "lies":
        try { Console.WriteLine(string.Concat((await Browser.Lies(args[1])).Text.Take(200))); } catch (LeseFehler e) { Console.WriteLine(e.Message); }
        await Browser.Aufgeraeumt();
        return 0;

    case "regeln": return await Faelle.Regeln();
    case "seiten": return await Faelle.Seiten();
    case "office": return OfficeFaelle.Alle();
    case "mcp": return await Faelle.McpEnde(args[1]);

    case "adressen":
        foreach (var (a, erwartet) in new[] { ("127.0.0.1", false), ("10.1.2.3", false), ("172.16.0.1", false), ("172.32.0.1", true), ("192.168.178.1", false), ("169.254.169.254", false),
            ("100.64.0.1", false), ("100.128.0.1", true), ("0.0.0.0", false), ("224.0.0.1", false), ("255.255.255.255", false), ("198.18.0.1", false), ("8.8.8.8", true), ("::1", false), ("::", false), ("fe80::1", false), ("fd00::1", false),
            ("::ffff:192.168.1.1", false), ("::ffff:8.8.8.8", true), ("64:ff9b::10.0.0.1", false), ("2001:db8::1", false), ("2002:c0a8:1::1", false), ("2001:0:1::1", false), ("2606:4700::1111", true) })
            Pruefe(Adressen.IstOeffentlich(IPAddress.Parse(a)) == erwartet, a);
        Pruefe(await Adressen.Oeffentliche("localhost") is [], "localhost");
        Pruefe(await Adressen.Oeffentliche(Dns.GetHostName()) is [] or null, "eigener Rechnername");
        Pruefe(await Adressen.Oeffentliche("gibt-es-nicht.invalid") is null, "unbekannter Name");
        Pruefe(await Adressen.Oeffentliche("example.com") is { Length: > 0 }, "example.com");
        return fehler;

    case "proxy":
    {
        var proxy = new OeffentlicherProxy();
        async Task<string> Frage(string zeile)
        {
            using var c = new TcpClient();
            await c.ConnectAsync(IPAddress.Loopback, proxy.Port);
            await c.GetStream().WriteAsync(Encoding.ASCII.GetBytes($"{zeile} HTTP/1.1\r\n\r\n"));
            var b = new byte[200]; var n = await c.GetStream().ReadAsync(b);
            return Encoding.ASCII.GetString(b, 0, n).Split("\r\n")[0];
        }
        foreach (var (zeile, erwartet) in new[] { ("CONNECT example.com:443", "200"), ("CONNECT 127.0.0.1:443", "403"), ("CONNECT localhost:443", "403"),
            ("CONNECT [::1]:443", "403"), ("CONNECT 192.168.178.1:443", "403"), ("CONNECT 169.254.169.254:443", "403"), ("CONNECT 0177.0.0.1:443", "403"), ("CONNECT 2130706433:443", "403"),
            ("CONNECT example.com:80", "403"), ("GET http://example.com/", "403"), ("CONNECT gibt-es-nicht.invalid:443", "502") })
        {
            var a = await Frage(zeile);
            Pruefe(a.Contains($" {erwartet} "), $"{zeile} -> {a}");
        }
        return fehler;
    }

    case "proxy-warten":
        // Ein fremdes Programm soll jetzt versuchen, den Proxy zu benutzen.
        Console.WriteLine(new OeffentlicherProxy().Port);
        await Task.Delay(12_000);
        return 0;

    case "datei":
    {
        var pdf = new PdfDocumentBuilder();
        pdf.AddPage(595, 842).AddText("Kamillentee zieht acht Minuten", 20, new(50, 700), pdf.AddStandard14Font(UglyToad.PdfPig.Fonts.Standard14Fonts.Standard14Font.Helvetica));
        await Zeige("PDF", pdf.Build(), "Kamillentee zieht acht Minuten");
        using var bild = new Bitmap(1000, 200);
        using (var g = Graphics.FromImage(bild)) { g.Clear(Color.White); using var schrift = new Font("Arial", 40); g.DrawString("Kamillentee zieht acht Minuten", schrift, Brushes.Black, 20, 60); }
        foreach (var art in new[] { ImageFormat.Png, ImageFormat.Jpeg, ImageFormat.Tiff })
        {
            var m = new MemoryStream(); bild.Save(m, art);
            await Zeige(art.ToString(), m.ToArray(), "Kamillentee");
        }
        // Eine Seite mit Text und eine eingescannte.
        var gemischt = new PdfDocumentBuilder();
        gemischt.AddPage(595, 842).AddText("Datenblatt: 150 ml, acht Minuten und mehr", 20, new(50, 700), gemischt.AddStandard14Font(UglyToad.PdfPig.Fonts.Standard14Fonts.Standard14Font.Helvetica));
        foreach (var format in new[] { ImageFormat.Png, ImageFormat.Jpeg })
        {
            var m = new MemoryStream(); bild.Save(m, format);
            var blatt = gemischt.AddPage(595, 842); var platz = new UglyToad.PdfPig.Core.PdfRectangle(0, 700, 595, 819);
            if (format == ImageFormat.Png) blatt.AddPng(m.ToArray(), platz); else blatt.AddJpeg(m.ToArray(), platz);
        }
        var scan = gemischt.Build();
        await Zeige("PDF mit Text", scan, "acht Minuten"); await Zeige("PDF eingescannt", scan, "## Seite 3\n\nKamillentee"); await Zeige("Hinweis zum Scan", scan, "auf Seite 2, 3, Fehler sind möglich");
        // Ein ungültiger Name in den Angaben darf das Lesen nicht verhindern.
        // Und statt eines Leerzeichens nur eine schmale Lücke, wie in eng gesetzten Texten.
        const string inhalt = "BT /F1 24 Tf 20 100 Td [(Acht) -180 (Minuten)] TJ ET";
        string[] teile = ["<</Type/Catalog/Pages 2 0 R>>", "<</Type/Pages/Kids[3 0 R]/Count 1>>", "<</Type/Page/Parent 2 0 R/MediaBox[0 0 400 200]/Contents 4 0 R/Resources<</Font<</F1 5 0 R>>>>>>",
            $"<</Length {inhalt.Length}>>stream\n{inhalt}\nendstream", "<</Type/Font/Subtype/Type1/BaseFont/Helvetica>>", "<</Title(Tee)/A#FF(x)>>"];
        string roh = "%PDF-1.4\n", stellen = "";
        for (var i = 0; i < teile.Length; i++) { stellen += $"{roh.Length:0000000000} 00000 n \n"; roh += $"{i + 1} 0 obj\n{teile[i]}\nendobj\n"; }
        roh += $"xref\n0 7\n0000000000 65535 f \n{stellen}trailer<</Size 7/Root 1 0 R/Info 6 0 R>>\nstartxref\n{roh.Length}\n%%EOF";
        await Zeige("PDF mit falschen Angaben", Encoding.ASCII.GetBytes(roh), "Tee ¦ ## Seite 1\n\nAcht Minuten");
        byte[] Probe(string name) => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "proben", name));
        foreach (var name in new[] { "tee.doc", "tee.docx", "tee.rtf" }) await Zeige(name, Probe(name), "Grüner Tee zieht zwei Minuten, Kosten: 5 € – „fein“.");
        await Zeige("Word", OfficeFaelle.Beispiel("docx"), "Mein Titel ¦ # Haupttitel"); await Zeige("Excel", OfficeFaelle.Beispiel("xlsx"), "| 2025-01-01 | Fett und normal | WAHR |"); await Zeige("PowerPoint", OfficeFaelle.Beispiel("pptx"), "Notizen: Sprechernotiz eins");
        await Zeige("Text", Encoding.UTF8.GetBytes("Äpfel;Birnen"), "Äpfel;Birnen");
        await Zeige("PDF mit Passwort", Probe("gesperrt.pdf"), null, "Passwort");
        await Zeige("kaputtes PDF", "%PDF-1.7 kaputt"u8.ToArray(), null, "beschädigt"); await Zeige("kaputtes Office", "PK\u0003\u0004 kaputt"u8.ToArray(), null, "beschädigt");
        await Zeige("kaputtes Bild", [0x89, 0x50, 0x4e, 0x47, 1, 2, 3], null, "beschädigt"); await Zeige("WebP", "RIFF1234WEBPVP8 "u8.ToArray(), null, "WebP"); await Zeige("Programm", [0x4d, 0x5a, 0x90, 0], null, "Dateiformat");
        await Zeige("leer", [], null, "Dateiformat");
        return fehler;

        async Task Zeige(string name, byte[] daten, string? erwartet, string? meldung = null)
        {
            var uhr = Stopwatch.StartNew();
            string text;
            try { var d = await Datei.Lies(daten); text = $"{d.Titel} ¦ {d.Text} ¦ {string.Join(" ", d.Hinweise)}"; }
            catch (LeseFehler e) { text = "Meldung: " + e.Message; }
            catch (Exception e) { text = "Absturz: " + e; }
            Pruefe(erwartet is null ? text.StartsWith("Meldung: ", StringComparison.Ordinal) && text.Contains(meldung!) : text.Contains(erwartet), $"{name} {uhr.ElapsedMilliseconds} ms: {string.Concat(text.ReplaceLineEndings(" ").Take(260))}");
        }
    }

    // Viele kleine Dateien auf einmal, dazu mehrere Programme zugleich: Jede muss gelesen werden.
    case "viele":
    {
        var gut = 0;
        await Parallel.ForEachAsync(Enumerable.Range(0, 100), new ParallelOptions { MaxDegreeOfParallelism = 6 }, async (i, _) =>
        {
            try { if ((await Datei.Lies(Encoding.UTF8.GetBytes("Tee " + i))).Text == "Tee " + i) Interlocked.Increment(ref gut); } catch (Exception e) { Console.WriteLine($"FEHLER Datei {i}: {e.Message.ReplaceLineEndings(" ")}"); }
        });
        Console.WriteLine($"{gut} von 100 gelesen");
        return gut == 100 ? 0 : 1;
    }

    case "dateien": return await Dateiangriffe.Alle(int.Parse(args[1]));

    case "kaefig":
        return await Angriff.Vergleiche();
}
return 2;
