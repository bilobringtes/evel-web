using System.Runtime.InteropServices.WindowsRuntime;
using System.Text;
using System.Text.Json;
using UglyToad.PdfPig;
using UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage.Streams;

namespace EvelWeb;

/// <summary>Liest fremde Dateien, und zwar nur im Käfig (siehe <see cref="Kaefig"/>).</summary>
static class Datei
{
    public record Inhalt(string Text, string? Fehler);
    public const string Schalter = "--datei-lesen";

    /// <summary>Was die Texterkennung von Windows mindestens braucht. PDF-Dateien bekommen gar nichts.</summary>
#if PRUEFUNG
    public static string[] FuerBilder = ["registryRead", "lpacCom"];
#else
    static readonly string[] FuerBilder = ["registryRead", "lpacCom"];
#endif
    static bool IstPdf(byte[] daten) => daten.AsSpan().StartsWith("%PDF"u8);

    public static async Task<Inhalt> Abgeschottet(byte[] daten)
    {
        try
        {
            var antwort = await Kaefig.Laufe(Schalter, daten, TimeSpan.FromSeconds(60), IstPdf(daten) ? [] : FuerBilder);
            return JsonSerializer.Deserialize<Inhalt>(antwort) ?? new("", "Die Datei ließ sich nicht sicher öffnen.");
        }
        catch (JsonException) { return new("", "Die Datei ließ sich nicht sicher öffnen."); }
        catch (TimeoutException) { return new("", "Die Datei brauchte zu lange."); }
    }

    /// <summary>Läuft im Käfig: Datei auf der Eingabe, Ergebnis als JSON auf der Ausgabe.</summary>
    public static async Task ImKaefig()
    {
        var alles = new MemoryStream();
        await Console.OpenStandardInput().CopyToAsync(alles);
        var daten = alles.ToArray();
        Inhalt inhalt;
        try { inhalt = IstPdf(daten) ? Pdf(daten) : await Bild(daten); }
#if PRUEFUNG
        catch (Exception e) { inhalt = new("", e.ToString()); }
#else
        // Ohne den Wortlaut des Fehlers: In ihm könnte ein Satz an die KI stehen.
        catch (Exception) { inhalt = new("", "Die Datei ist beschädigt oder wird nicht unterstützt."); }
#endif
        using var aus = Console.OpenStandardOutput();
        aus.Write(JsonSerializer.SerializeToUtf8Bytes(inhalt));
    }

    static Inhalt Pdf(byte[] daten)
    {
        using var dokument = PdfDocument.Open(daten);
        var text = new StringBuilder();
        foreach (var seite in dokument.GetPages())
        {
            text.Append($"## Seite {seite.Number}\n\n{ContentOrderTextExtractor.GetText(seite)}\n\n");
            if (text.Length > 200_000) break;
        }
        return new(text.ToString().Trim(), null);
    }

    static async Task<Inhalt> Bild(byte[] daten)
    {
        using var strom = new InMemoryRandomAccessStream();
        await strom.WriteAsync(daten.AsBuffer());
        strom.Seek(0);
        var bild = await BitmapDecoder.CreateAsync(strom);
        using var punkte = await bild.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied);
        var leser = OcrEngine.TryCreateFromUserProfileLanguages() ?? OcrEngine.AvailableRecognizerLanguages.Select(OcrEngine.TryCreateFromLanguage).FirstOrDefault(l => l is not null);
        if (leser is null) return new("", "Auf diesem PC ist keine Texterkennung eingerichtet.");
        var ergebnis = await leser.RecognizeAsync(punkte);
        return new(string.Join('\n', ergebnis.Lines.Select(z => z.Text)), null);
    }
}
