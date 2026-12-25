using System.Buffers.Binary;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Text;
using System.Text.Json;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Exceptions;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;

namespace EvelWeb;

enum Art { Pdf, Office, AltesOffice, Rtf, Bild, Text }

/// <summary>Liest fremde Dateien. Geöffnet werden sie nur im Käfig ohne jedes Recht. Die Texterkennung von Windows braucht mehr Rechte, deshalb läuft sie in
/// einem zweiten Käfig und bekommt nie die Datei, sondern nur die Bildpunkte, die der erste daraus gemacht hat.</summary>
static class Datei
{
    /// <summary>Nur diese Gründe kommen an. Ein übernommener Leser könnte sonst über eine Meldung zur KI sprechen, außerhalb des Rahmens für fremden Text.</summary>
    public enum Fehler { Keiner, Passwort, ZuGross, Unbekannt, Beschaedigt, Bildformat }

    public record Bild(int Seite, int Breite, int Hoehe);
    /// <summary>Was der Käfig meldet. Die Bildpunkte stehen dahinter, ein Byte je Punkt.</summary>
    public record Roh(string? Titel, string[] Seiten, Bild[] Bilder, int Ausgelassen, bool IstPdf, Fehler Fehler);
    public record Inhalt(string? Titel, string Text, List<string> Hinweise);

    public const string Schalter = "--datei-lesen", ErkenneSchalter = "--bild-erkennen";
    const int hoechstensErkannteSeiten = 30, kante = 2600;
    /// <summary>Mehr braucht kein ehrlicher Leser. Ein übernommener könnte sonst das Hauptprogramm mit Text überfluten.</summary>
    const int hoechstensAngaben = 5_000_000;

#if PRUEFUNG
    public static string[] FuerErkennung = ["registryRead", "lpacCom"];
#else
    static readonly string[] FuerErkennung = ["registryRead", "lpacCom"];
#endif

    /// <summary>Erkennt die Datei an ihrem Anfang. Name und Angabe des Servers zählen nicht.</summary>
    public static Art? Erkenne(ReadOnlySpan<byte> daten)
    {
        var b = daten[..Math.Min(daten.Length, 1024)];
        if (b.IndexOf("%PDF-"u8) >= 0) return Art.Pdf;
        if (b.StartsWith("PK\u0003\u0004"u8)) return Art.Office;
        if (b.StartsWith<byte>([0xd0, 0xcf, 0x11, 0xe0])) return Art.AltesOffice;
        if (b.StartsWith("{\\rtf"u8)) return Art.Rtf;
        if (b.StartsWith<byte>([0x89, 0x50, 0x4e, 0x47]) || b.StartsWith<byte>([0xff, 0xd8, 0xff]) || b.StartsWith<byte>([0x49, 0x49, 0x2a, 0]) || b.StartsWith<byte>([0x4d, 0x4d, 0, 0x2a])
            || IstFremdesBild(b)) return Art.Bild;
        if (b.Length == 0 || b.IndexOf((byte)0) >= 0) return null;
        // Das letzte Zeichen kann mittendrin abgeschnitten sein.
        var streng = new UTF8Encoding(false, true);
        for (var weg = 0; weg < 4 && weg < b.Length; weg++)
            try { streng.GetCharCount(b[..^weg]); return Art.Text; } catch (DecoderFallbackException) { }
        return null;
    }

    /// <summary>GIF, WebP, HEIC und AVIF öffnet der Bildleser im Käfig nicht.</summary>
    static bool IstFremdesBild(ReadOnlySpan<byte> b) => b.StartsWith("GIF8"u8) || b.StartsWith("RIFF"u8) && b.Length >= 12 && b[8..].StartsWith("WEBP"u8)
        || b.Length >= 12 && b[4..].StartsWith("ftyp"u8) && Encoding.Latin1.GetString(b[8..12]) is "heic" or "heix" or "mif1" or "avif";

    // Außerhalb

    public static async Task<Inhalt> Lies(byte[] daten, CancellationToken ende = default)
    {
        var (roh, punkte) = await Oeffne(daten, ende);
        if (roh.Fehler != Fehler.Keiner) throw new LeseFehler(Grund.Datei, roh.Fehler switch
        {
            Fehler.Passwort => T("Die Datei ist mit einem Passwort geschützt.", "The file is protected with a password."),
            Fehler.ZuGross => T("Die Datei ist entpackt zu groß.", "The file is too large when unpacked."),
            Fehler.Unbekannt => T("Dieses Dateiformat kann EVEL Web nicht lesen.", "EVEL Web cannot read this file format."),
            Fehler.Bildformat => T("GIF-, HEIC-, AVIF- und WebP-Bilder kann EVEL Web auf Windows nicht lesen.", "EVEL Web cannot read GIF, HEIC, AVIF and WebP images on Windows."),
            _ => T("Die Datei ist beschädigt.", "The file is damaged."),
        });
        var seiten = roh.Seiten;
        var hinweise = new List<string>();
        if (roh.Bilder.Length > 0)
        {
            var texte = await Erkannt(roh.Bilder, punkte, ende);
            var gefunden = new List<int>(); var leer = new List<int>();
            for (var i = 0; i < texte.Length; i++)
            {
                var s = roh.Bilder[i].Seite;
                if (texte[i].Length > seiten[s].Length) { seiten[s] = texte[i]; gefunden.Add(s + 1); }
                else if (seiten[s] == "") leer.Add(s + 1);
            }
            if (!roh.IstPdf) hinweise.Add(T("Text aus einem Bild erkannt, Fehler sind möglich.", "Text recognized in an image, errors are possible."));
            else
            {
                if (gefunden.Count > 0) hinweise.Add(T($"Text aus Bildern erkannt auf Seite {string.Join(", ", gefunden)}, Fehler sind möglich.", $"Text recognized in images on page {string.Join(", ", gefunden)}, errors are possible."));
                if (leer.Count > 0) hinweise.Add(T($"Kein Text erkannt auf Seite {string.Join(", ", leer)}.", $"No text recognized on page {string.Join(", ", leer)}."));
            }
        }
        if (roh.Ausgelassen > 0) hinweise.Add(T($"Achtung: {roh.Ausgelassen} Seiten ohne lesbaren Text sind nicht erkannt (höchstens {hoechstensErkannteSeiten} je Datei).", $"Attention: {roh.Ausgelassen} pages without readable text were not recognized (at most {hoechstensErkannteSeiten} per file)."));
        var text = roh.IstPdf ? string.Join("\n\n", seiten.Select((t, i) => t == "" ? "" : T($"## Seite {i + 1}", $"## Page {i + 1}") + "\n\n" + t).Where(t => t != "")) : seiten[0];
        return new(roh.Titel, text, hinweise);
    }

    static LeseFehler Unsicher() => new(Grund.Datei, T("Die Datei ließ sich nicht sicher öffnen.", "The file could not be opened safely."));

    /// <summary>Die Antwort kann von einem übernommenen Leser stammen. Deshalb wird alles daran geprüft, bevor es weitergeht.</summary>
    static async Task<(Roh, byte[])> Oeffne(byte[] daten, CancellationToken ende)
    {
        var a = await Sicher(Schalter, daten, [], 4 + hoechstensAngaben + (long)hoechstensErkannteSeiten * kante * kante, ende);
        var l = a.Length < 4 ? -1 : BinaryPrimitives.ReadInt32LittleEndian(a);
        if (l is < 0 or > hoechstensAngaben || l > a.Length - 4) throw Unsicher();
        Roh? roh;
        try { roh = JsonSerializer.Deserialize<Roh>(a.AsSpan(4, l)); } catch (JsonException) { throw Unsicher(); }
        if (roh is not { Seiten: not null, Bilder: not null } || roh.Seiten.Contains(null) || roh.Bilder.Contains(null) || !roh.IstPdf && roh.Seiten.Length != 1 && roh.Fehler == Fehler.Keiner || roh.Bilder.Length > hoechstensErkannteSeiten
            || roh.Bilder.Any(b => b.Seite < 0 || b.Seite >= roh.Seiten.Length || b.Breite is < 1 or > kante || b.Hoehe is < 1 or > kante) || roh.Bilder.Sum(b => (long)b.Breite * b.Hoehe) != a.Length - 4 - l) throw Unsicher();
#if PRUEFUNG
        if (roh.Fehler == Fehler.Beschaedigt) Console.WriteLine("       im Käfig: " + string.Concat((roh.Titel ?? "").ReplaceLineEndings(" ").Take(300)));
#endif
        return (roh, a[(4 + l)..]);
    }

    static async Task<string[]> Erkannt(Bild[] bilder, byte[] punkte, CancellationToken ende)
    {
        var eingabe = new MemoryStream(punkte.Length + 8 * bilder.Length);
        var stelle = 0;
        foreach (var b in bilder)
        {
            eingabe.Write(BitConverter.GetBytes(b.Breite)); eingabe.Write(BitConverter.GetBytes(b.Hoehe));
            eingabe.Write(punkte, stelle, b.Breite * b.Hoehe);
            stelle += b.Breite * b.Hoehe;
        }
        var a = await Sicher(ErkenneSchalter, eingabe.ToArray(), FuerErkennung, hoechstensAngaben, ende);
        string[]? texte;
        try { texte = JsonSerializer.Deserialize<string[]>(a); } catch (JsonException) { texte = null; }
        // Leer heißt: Auf diesem PC ist keine Texterkennung eingerichtet, oder sie ist gescheitert.
        if (texte is null || texte.Length != bilder.Length || texte.Contains(null))
            throw new LeseFehler(Grund.Datei, T("Die Texterkennung von Windows ist gescheitert oder nicht eingerichtet.", "The text recognition of Windows failed or is not set up."));
        return texte;
    }

    static async Task<byte[]> Sicher(string schalter, byte[] eingabe, string[] rechte, long hoechstens, CancellationToken ende)
    {
        try { return await Kaefig.Laufe(schalter, eingabe, TimeSpan.FromSeconds(90), rechte, hoechstens, ende); }
        catch (OperationCanceledException) { throw new LeseFehler(Grund.Abgebrochen); }
        catch (TimeoutException) { throw new LeseFehler(Grund.Datei, T("Die Datei brauchte zu lange.", "The file took too long.")); }
        catch (Exception e) when (e is System.Runtime.InteropServices.ExternalException or UnauthorizedAccessException or IOException) { throw Unsicher(); }
    }

    // Im Käfig

    /// <summary>Datei auf der Eingabe; auf der Ausgabe die Länge der Angaben, die Angaben als JSON und die Bildpunkte.</summary>
    public static async Task ImKaefig()
    {
        var alles = new MemoryStream();
        await Console.OpenStandardInput().CopyToAsync(alles);
#if PRUEFUNG
        if (Dateiangriffe.Luege(alles.ToArray())) return;
#endif
        var punkte = new MemoryStream();
        Roh roh;
        try { roh = Zerlege(alles.ToArray(), punkte); }
        catch (PdfDocumentEncryptedException) { roh = Nur(Fehler.Passwort); }
        catch (OfficeFehler e) { roh = Nur(e.Art); }
#if PRUEFUNG
        catch (Exception e) { roh = Nur(Fehler.Beschaedigt) with { Titel = e.ToString() }; }
#else
        catch (Exception) { roh = Nur(Fehler.Beschaedigt); }
#endif
        if (roh.Bilder.Length == 0) punkte.SetLength(0);
        var angaben = JsonSerializer.SerializeToUtf8Bytes(roh);
        using var aus = Console.OpenStandardOutput();
        aus.Write(BitConverter.GetBytes(angaben.Length));
        aus.Write(angaben);
        punkte.WriteTo(aus);
    }

    static Roh Nur(Fehler f) => new(null, [], [], 0, false, f);
    static Roh NurText(string? titel, string text) => new(titel, [text[..Seite.Schnitt(text, Seite.Hoechstens + 1)]], [], 0, false, Fehler.Keiner);

    static Roh Zerlege(byte[] daten, MemoryStream punkte)
    {
        switch (Erkenne(daten))
        {
            case Art.Pdf: return Pdf(daten, punkte);
            case Art.Office: { var (titel, text) = Office.Markdown(daten); return NurText(titel, text); }
            case Art.AltesOffice: return NurText(null, Word97.Doc(daten));
            case Art.Rtf: return NurText(null, Word97.Rtf(daten));
            case Art.Text: return NurText(null, Encoding.UTF8.GetString(daten).TrimStart('\ufeff'));
            case Art.Bild when IstFremdesBild(daten): return Nur(Fehler.Bildformat);
            case Art.Bild:
                var (b, h) = Male(daten, punkte);
                return new(null, [""], [new(0, b, h)], 0, false, Fehler.Keiner);
            default: return Nur(Fehler.Unbekannt);
        }
    }

    /// <summary>Der Text einer Seite in der Reihenfolge der Datei. Viele PDFs speichern keine Leerzeichen, sondern rücken nur ein Stück weiter.</summary>
    static string Zeilen(IEnumerable<Letter> buchstaben)
    {
        // Gemessen an vier PDFs: Von 8 bis 18 Prozent der Schriftgröße stimmen die Wörter, bei 22 kleben enge Zeilen zusammen.
        const double luecke = 0.15;
        var s = new StringBuilder(); Letter? vor = null; var leer = false;
        foreach (var b in buchstaben)
        {
            if (string.IsNullOrWhiteSpace(b.Value)) { leer = true; continue; }
            if (vor is not null)
            {
                // Entlang der Schrift und quer dazu, damit auch gedrehter Text eine Zeile bleibt.
                double x = vor.EndBaseLine.X - vor.StartBaseLine.X, y = vor.EndBaseLine.Y - vor.StartBaseLine.Y, lang = Math.Sqrt(x * x + y * y);
                (x, y) = lang > 0 ? (x / lang, y / lang) : (1, 0);
                double dx = b.StartBaseLine.X - vor.EndBaseLine.X, dy = b.StartBaseLine.Y - vor.EndBaseLine.Y, klein = Math.Min(vor.PointSize, b.PointSize);
                double weiter = dx * x + dy * y, quer = Math.Abs(dx * y - dy * x);
                if (quer > 0.9 * klein) s.Append('\n');
                else if (leer || weiter > luecke * klein || weiter < -klein) s.Append(' ');
            }
            // Verbundene Buchstaben wie „ﬁ“ fände keine Suche.
            foreach (var c in b.Value) if (c is >= '\ufb00' and <= '\ufb06') s.Append(c.ToString().Normalize(NormalizationForm.FormKC)); else s.Append(c);
            (vor, leer) = (b, false);
        }
        return s.ToString();
    }

    static Roh Pdf(byte[] daten, MemoryStream punkte)
    {
        using var dokument = PdfDocument.Open(daten);
        var seiten = new List<string>(); var bilder = new List<Bild>();
        int ausgelassen = 0, laenge = 0;
        for (var nummer = 1; nummer <= dokument.NumberOfPages && laenge <= Seite.Hoechstens; nummer++)
        {
            var text = "";
            try
            {
                var seite = dokument.GetPage(nummer);
                text = Zeilen(seite.Letters).Trim();
                text = text[..Seite.Schnitt(text, Seite.Hoechstens + 1)];
                // Fast kein Text: vermutlich eingescannt, vielleicht mit gedruckter Seitenzahl. Dann steckt die Seite in ihrem größten Bild.
                // shortcut: Besteht eine Seite aus mehreren Streifen oder nur aus Linien, bleibt sie leer und wird gemeldet; erweitern, wenn das oft vorkommt.
                if (text.Length < 20 && seite.GetImages().MaxBy(b => (long)b.WidthInSamples * b.HeightInSamples) is { } bild)
                {
                    if (bilder.Count >= hoechstensErkannteSeiten) { if (text == "") ausgelassen++; }
                    else
                    {
                        var roh = bild.RawBytes.ToArray();
                        var lesbar = roh.AsSpan().StartsWith<byte>([0xff, 0xd8, 0xff]);
                        if (!lesbar && bild.TryGetPng(out var png)) (roh, lesbar) = (png, true);
                        var vorher = punkte.Length;
                        // Alles andere bekommt der Bildleser von Windows nicht: Er nähme sonst auch WMF und EMF, und die bestehen aus Zeichenbefehlen.
                        try { if (!lesbar) throw new InvalidDataException(); var (b, h) = Male(roh, punkte); bilder.Add(new(nummer - 1, b, h)); } catch (Exception) { punkte.SetLength(vorher); if (text == "") ausgelassen++; }
                    }
                }
                else if (text == "") ausgelassen++;
            }
            // Eine kaputte Seite soll die anderen nicht mitreißen.
            catch (Exception) { ausgelassen++; }
            seiten.Add(text);
            laenge += text.Length;
        }
        if (seiten.Count == 0) return Nur(Fehler.Beschaedigt);
        string? titel = null;
        try { titel = dokument.Information.Title; } catch (Exception) { }
        return new(titel?[..Seite.Schnitt(titel, 1000)], [.. seiten], [.. bilder], ausgelassen, true, Fehler.Keiner);
    }

    /// <summary>Macht aus einem Bild graue Punkte, aufrecht und höchstens so groß, wie die Texterkennung sie nimmt.</summary>
    static (int, int) Male(byte[] daten, MemoryStream punkte)
    {
        using var bild = Image.FromStream(new MemoryStream(daten), false, false);
        // Kameras speichern die Drehung nur als Angabe.
        if (bild.PropertyIdList.Contains(0x112) && bild.GetPropertyItem(0x112)?.Value is { Length: > 0 } lage)
            bild.RotateFlip(lage[0] switch { 2 => RotateFlipType.RotateNoneFlipX, 3 => RotateFlipType.Rotate180FlipNone, 4 => RotateFlipType.RotateNoneFlipY, 5 => RotateFlipType.Rotate90FlipX, 6 => RotateFlipType.Rotate90FlipNone, 7 => RotateFlipType.Rotate270FlipX, 8 => RotateFlipType.Rotate270FlipNone, _ => RotateFlipType.RotateNoneFlipNone });
        var faktor = Math.Min(1, (double)kante / Math.Max(bild.Width, bild.Height));
        int breite = Math.Max(1, (int)(bild.Width * faktor)), hoehe = Math.Max(1, (int)(bild.Height * faktor));
        using var klein = new Bitmap(breite, hoehe, PixelFormat.Format24bppRgb);
        using (var stift = Graphics.FromImage(klein))
        {
            stift.Clear(Color.White);
            stift.InterpolationMode = InterpolationMode.HighQualityBicubic;
            stift.DrawImage(bild, 0, 0, breite, hoehe);
        }
        var feld = klein.LockBits(new Rectangle(0, 0, breite, hoehe), ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb);
        try
        {
            var zeile = new byte[breite * 3]; var grau = new byte[breite];
            for (var y = 0; y < hoehe; y++)
            {
                System.Runtime.InteropServices.Marshal.Copy(feld.Scan0 + y * feld.Stride, zeile, 0, zeile.Length);
                for (var x = 0; x < breite; x++) grau[x] = (byte)((zeile[3 * x] * 29 + zeile[3 * x + 1] * 150 + zeile[3 * x + 2] * 77) >> 8);
                punkte.Write(grau);
            }
        }
        finally { klein.UnlockBits(feld); }
        return (breite, hoehe);
    }

    /// <summary>Im zweiten Käfig: Bildpunkte auf der Eingabe, erkannter Text als JSON auf der Ausgabe.</summary>
    public static async Task ErkenneImKaefig()
    {
        using var ein = new BinaryReader(new BufferedStream(Console.OpenStandardInput()));
        var leser = OcrEngine.TryCreateFromUserProfileLanguages() ?? OcrEngine.AvailableRecognizerLanguages.Select(OcrEngine.TryCreateFromLanguage).FirstOrDefault(l => l is not null);
        if (leser is null) return;
        var texte = new List<string>();
        while (true)
        {
            int breite, hoehe;
            try { breite = ein.ReadInt32(); hoehe = ein.ReadInt32(); } catch (EndOfStreamException) { break; }
            var grau = ein.ReadBytes(breite * hoehe);
            var farbe = new byte[grau.Length * 4];
            for (var i = 0; i < grau.Length; i++) { farbe[4 * i] = farbe[4 * i + 1] = farbe[4 * i + 2] = grau[i]; farbe[4 * i + 3] = 255; }
            using var bild = SoftwareBitmap.CreateCopyFromBuffer(farbe.AsBuffer(), BitmapPixelFormat.Bgra8, breite, hoehe, BitmapAlphaMode.Premultiplied);
            texte.Add(string.Join('\n', (await leser.RecognizeAsync(bild)).Lines.Select(z => z.Text)));
        }
        using var aus = Console.OpenStandardOutput();
        aus.Write(JsonSerializer.SerializeToUtf8Bytes(texte));
    }
}
