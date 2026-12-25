using System.Net;
using System.Net.Http;
using System.Net.Sockets;

namespace EvelWeb;

/// <summary>Lädt Dateien in den Arbeitsspeicher. Jede Verbindung geht genau zu einer geprüften öffentlichen Adresse, auch nach einer Umleitung.</summary>
static class Laden
{
    public record Antwort(byte[] Daten, int Status, Uri Adresse, string Name);
    const int hoechstensLesen = 50_000_000, hoechstensSichern = 200_000_000;

    static readonly HttpClient netz = new(new SocketsHttpHandler
    {
        // Umleitungen folgt `Hole` selbst, damit jede geprüft wird.
        AllowAutoRedirect = false, UseProxy = false, UseCookies = false, AutomaticDecompression = DecompressionMethods.All, ConnectTimeout = TimeSpan.FromSeconds(10),
        ConnectCallback = async (wohin, ende) =>
        {
            // Hier und nicht vorher: So kann ein Name nach der Prüfung nicht mehr ins Heimnetz wechseln.
            var adressen = await Pruefe(wohin.DnsEndPoint.Host);
            var s = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
            try { await s.ConnectAsync(Adressen.Wohin(adressen), wohin.DnsEndPoint.Port, ende); return new NetworkStream(s, true); }
            catch { s.Dispose(); throw; }
        },
    }) { Timeout = Timeout.InfiniteTimeSpan };

    /// <summary>Die Adressen eines öffentlichen Namens. Wirft bei allem anderen.</summary>
    public static async Task<IPAddress[]> Pruefe(string name) => await Adressen.Oeffentliche(name) switch
    {
        null => throw new LeseFehler(Grund.KeinName),
        [] => throw new LeseFehler(Grund.EigenesNetz),
        var gut => gut,
    };

    /// <summary>Jedes Ziel muss öffentlich, verschlüsselt und vom Anbieter erlaubt sein.</summary>
    public static async Task PruefeZiel(Uri ziel, bool mitRegeln, CancellationToken ende)
    {
        if (ziel.Scheme is not ("http" or "https")) throw new LeseFehler(Grund.EigenesNetz);
        await Pruefe(ziel.IdnHost);
        if (ziel.Scheme != "https") throw new LeseFehler(Grund.Ungesichert);
        if (mitRegeln && !await Robots.Erlaubt(ziel, ende)) throw new LeseFehler(Grund.Verboten);
    }

    /// <summary>Hört kurz nach `hoechstens` Bytes auf. `sieh` bekommt den Anfang und den Dateinamen und kann abbrechen.</summary>
    /// <param name="mitRegeln">Die Regeln der Anbieter gelten auch für das Ziel jeder Umleitung. `adresse` selbst prüft der Aufrufer.</param>
    public static async Task<Antwort> Hole(Uri adresse, int hoechstens, TimeSpan frist, bool mitRegeln, Action<byte[], string, long?>? sieh = null, CancellationToken ende = default)
    {
        using var uhr = CancellationTokenSource.CreateLinkedTokenSource(ende);
        uhr.CancelAfter(frist);
        try
        {
            for (var umleitungen = 0; umleitungen <= 10; umleitungen++)
            {
                using var frage = new HttpRequestMessage(HttpMethod.Get, adresse);
                frage.Headers.TryAddWithoutValidation("User-Agent", $"{Browser.Name}/{Browser.Fassung}");
                using var antwort = await netz.SendAsync(frage, HttpCompletionOption.ResponseHeadersRead, uhr.Token);
                var status = (int)antwort.StatusCode;
                if (status is 301 or 302 or 303 or 307 or 308 && antwort.Headers.Location is { } ort)
                {
                    adresse = new Uri(adresse, ort);
                    await PruefeZiel(adresse, mitRegeln, uhr.Token);
                    continue;
                }
                var kopf = antwort.Content.Headers;
                var name = (kopf.ContentDisposition?.FileNameStar ?? kopf.ContentDisposition?.FileName)?.Trim('"') is { Length: > 0 } n ? n : Uri.UnescapeDataString(adresse.Segments[^1]);
                if (status != 200) return new([], status, adresse, name);
                using var strom = await antwort.Content.ReadAsStreamAsync(uhr.Token);
                var daten = new MemoryStream();
                var teil = new byte[65_536];
                var gesehen = false;
                for (int zahl; daten.Length <= hoechstens && (zahl = await strom.ReadAsync(teil, uhr.Token)) > 0;)
                {
                    daten.Write(teil, 0, zahl);
                    // Nach dem ersten Kilobyte steht fest, ob sich der Rest lohnt.
                    if (gesehen || daten.Length < 1024) continue;
                    gesehen = true;
                    sieh?.Invoke(daten.GetBuffer()[..1024], name, kopf.ContentLength);
                }
                return new(daten.ToArray(), status, adresse, name);
            }
            throw new LeseFehler(Grund.Gescheitert, T("zu viele Umleitungen.", "too many redirects."));
        }
        catch (OperationCanceledException) { throw new LeseFehler(ende.IsCancellationRequested ? Grund.Abgebrochen : Grund.Frist); }
        catch (HttpRequestException e) when (e.InnerException is LeseFehler innen) { throw innen; }
        catch (HttpRequestException e) when (e.HttpRequestError == HttpRequestError.SecureConnectionError) { throw new LeseFehler(Grund.Zertifikat); }
        catch (Exception e) when (e is HttpRequestException or IOException or SocketException or InvalidDataException or UriFormatException) { throw new LeseFehler(Grund.Gescheitert, T("keine Verbindung.", "no connection.")); }
    }

    /// <summary>Liest eine Datei. Die Adresse ist schon geprüft.</summary>
    public static async Task<Seite> Lies(Uri adresse, CancellationToken ende)
    {
        var a = await Hole(adresse, hoechstensLesen, TimeSpan.FromSeconds(20), true, (anfang, _, laenge) =>
        {
            if (Datei.Erkenne(anfang) is null) throw new LeseFehler(Grund.KeineSeite);
            if (laenge > hoechstensLesen) throw new LeseFehler(Grund.ZuGross);
        }, ende);
        if (a.Status != 200) throw new LeseFehler(Grund.Status, status: a.Status);
        if (a.Daten.Length > hoechstensLesen) throw new LeseFehler(Grund.ZuGross);
        if (a.Daten.Length == 0) throw new LeseFehler(Grund.Leer);
        if (Datei.Erkenne(a.Daten) is null) throw new LeseFehler(Grund.KeineSeite);
        var d = await Datei.Lies(a.Daten, ende);
        if (string.IsNullOrWhiteSpace(d.Text)) throw new LeseFehler(Grund.Leer);
        return new(a.Adresse, string.IsNullOrWhiteSpace(d.Titel) ? a.Name : d.Titel, d.Text, hinweise: d.Hinweise);
    }

    /// <summary>Legt die Datei im Ordner „Downloads\EVEL Web“ ab. Sie wird nie geöffnet.</summary>
    public static async Task<string> Sichere(string text, CancellationToken ende = default)
    {
        var adresse = await Adressen.Geprueft(text);
        if (!await Robots.Erlaubt(adresse, ende)) throw new LeseFehler(Grund.Verboten);
        var ordner = Ablage.Ordner();
        Ablage.Platz(1, ordner);
        var a = await Hole(adresse, hoechstensSichern, TimeSpan.FromMinutes(10), true, (anfang, name, laenge) =>
        {
            if (laenge > hoechstensSichern) throw new LeseFehler(Grund.ZuGross);
            Ablage.DokumentName(name, anfang);
        }, ende);
        if (a.Status != 200) throw new LeseFehler(Grund.Status, status: a.Status);
        if (a.Daten.Length > hoechstensSichern) throw new LeseFehler(Grund.ZuGross);
        if (a.Daten.Length == 0) throw new LeseFehler(Grund.Leer);
        return Ablage.Sichern(a.Daten, Ablage.DokumentName(a.Name, a.Daten), a.Adresse, ordner);
    }
}
