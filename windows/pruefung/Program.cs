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
void Pruefe(bool gut, string was) { Console.WriteLine($"{(gut ? "gut   " : "FEHLER")} {was}"); if (!gut) fehler++; }

switch (args[0])
{
    case Datei.Schalter: await Datei.ImKaefig(); return 0;
    case Angriff.Schalter: Angriff.Laufe(args[1..]); return 0;

    case "html" or "html-frei":
        Browser.OhneSchutz = args[0] == "html-frei";
        try
        {
            var (titel, text) = await Browser.Lies(new Uri("https://example.com/seite"), File.ReadAllText(args[1]));
            Console.WriteLine($"{titel} | {text.ReplaceLineEndings(" ")}");
        }
        catch (Exception e) { Console.WriteLine("FEHLER " + e.Message.ReplaceLineEndings(" ")); }
        return 0;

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
        async Task<string> Frage(string zeile, bool mitKennwort)
        {
            using var c = new TcpClient();
            await c.ConnectAsync(IPAddress.Loopback, proxy.Port);
            var kopf = mitKennwort ? "Proxy-Authorization: Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes($"{OeffentlicherProxy.Name}:{proxy.Kennwort}")) + "\r\n" : "";
            await c.GetStream().WriteAsync(Encoding.ASCII.GetBytes($"{zeile} HTTP/1.1\r\n{kopf}\r\n"));
            var b = new byte[200]; var n = await c.GetStream().ReadAsync(b);
            return Encoding.ASCII.GetString(b, 0, n).Split("\r\n")[0];
        }
        foreach (var (zeile, kennwort, erwartet) in new[] { ("CONNECT example.com:443", false, "407"), ("CONNECT example.com:443", true, "200"), ("CONNECT 127.0.0.1:443", true, "403"), ("CONNECT localhost:443", true, "403"),
            ("CONNECT [::1]:443", true, "403"), ("CONNECT 192.168.178.1:443", true, "403"), ("CONNECT 169.254.169.254:443", true, "403"), ("CONNECT 0177.0.0.1:443", true, "403"), ("CONNECT 2130706433:443", true, "403"),
            ("CONNECT example.com:80", true, "403"), ("GET http://example.com/", true, "403"), ("CONNECT gibt-es-nicht.invalid:443", true, "502") })
        {
            var a = await Frage(zeile, kennwort);
            Pruefe(a.Contains($" {erwartet} "), $"{zeile} (Kennwort {kennwort}) -> {a}");
        }
        return fehler;
    }

    case "datei":
    {
        var pdf = new PdfDocumentBuilder();
        pdf.AddPage(595, 842).AddText("Kamillentee zieht acht Minuten", 20, new(50, 700), pdf.AddStandard14Font(UglyToad.PdfPig.Fonts.Standard14Fonts.Standard14Font.Helvetica));
        await Zeige("PDF", pdf.Build(), "Kamillentee zieht acht Minuten");
        using var bild = new Bitmap(1000, 200);
        using (var g = Graphics.FromImage(bild)) { g.Clear(Color.White); using var schrift = new Font("Arial", 40); g.DrawString("Kamillentee zieht acht Minuten", schrift, Brushes.Black, 20, 60); }
        foreach (var art in new[] { ImageFormat.Png, ImageFormat.Jpeg, ImageFormat.Tiff, ImageFormat.Bmp })
        {
            var m = new MemoryStream(); bild.Save(m, art);
            await Zeige(art.ToString(), m.ToArray(), "Kamillentee");
        }
        await Zeige("Müll", Encoding.UTF8.GetBytes("das ist nichts"), null);
        await Zeige("kaputtes PDF", "%PDF-1.7 kaputt"u8.ToArray(), null);
        await Zeige("leer", [], null);
        return fehler;

        async Task Zeige(string name, byte[] daten, string? erwartet)
        {
            var uhr = Stopwatch.StartNew();
            try
            {
                var i = await Datei.Abgeschottet(daten);
                Pruefe(erwartet is null ? i.Fehler is not null : i.Text.Contains(erwartet), $"{name} {uhr.ElapsedMilliseconds} ms: {(i.Fehler ?? i.Text).ReplaceLineEndings(" ")[..Math.Min(400, (i.Fehler ?? i.Text).Length)]}");
            }
            catch (Exception e) { Pruefe(false, $"{name}: {e}"); }
        }
    }

    case "kaefig":
        return await Angriff.Vergleiche();
}
return 2;
