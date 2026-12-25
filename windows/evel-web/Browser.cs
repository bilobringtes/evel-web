using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;

namespace EvelWeb;

/// <summary>Öffnet eine Seite unsichtbar mit dem Browser-Kern von Edge (WebView2) und gibt ihren Text zurück.</summary>
static class Browser
{
    /// <summary>Damit nennt sich EVEL Web gegenüber jeder Webseite.</summary>
    public const string Name = "EVEL-Web", Fassung = "0.1";
#if PRUEFUNG
    /// <summary>Gegenprobe: Ohne Schutz müssen die Angriffe ankommen, sonst beweist der Versuch nichts.</summary>
    public static bool OhneSchutz;
#else
    public const bool OhneSchutz = false;
#endif
    static readonly ConcurrentDictionary<Task, bool> offen = new();

    /// <summary>Alle Browser sind beendet und ihre Zwischenordner weg.</summary>
    public static async Task Aufgeraeumt()
    {
        // Das Ende des Programms soll nicht lange warten. Mit ihm sterben die Browser, und was liegen bleibt, räumt ein späterer Lauf weg.
        try { await Task.WhenAll(offen.Keys).WaitAsync(TimeSpan.FromSeconds(5)); } catch (TimeoutException) { }
    }

    public static async Task<Seite> Lies(string text, bool mitLinks = false, CancellationToken ende = default)
    {
        var adresse = await Adressen.Geprueft(text);
        // Schon hier, damit bei einem Verbot kein Browser startet.
        if (!await Robots.Erlaubt(adresse, ende)) throw new LeseFehler(Grund.Verboten);
        var seite = await Oeffne(adresse, mitLinks, null, true, ende);
        var gezeigt = Schutz.OhneFremdes(seite.Adresse, adresse);
        if (gezeigt != seite.Adresse) seite.Hinweise.Add(T("Die Adresse ist gekürzt: Zusätze aus einer Umleitung können geheime Zugangsschlüssel sein.", "The address is shortened: additions from a redirect can be secret access keys."));
        seite.Adresse = gezeigt;
        return seite;
    }

    /// <summary>Für Tests: derselbe Weg mit fertigem HTML, ohne Netz.</summary>
    public static Task<Seite> LiesHtml(string html, bool mitLinks = false, bool mitRegeln = false, CancellationToken ende = default) => Oeffne(new Uri("https://example.com/seite"), mitLinks, html, mitRegeln, ende);

    static async Task<Seite> Oeffne(Uri adresse, bool mitLinks, string? html, bool mitRegeln, CancellationToken ende)
    {
        var fertig = new TaskCompletionSource<(Seite?, Uri?)>(TaskCreationOptions.RunContinuationsAsynchronously);
        var zu = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        offen[zu.Task] = true;
        var faden = new Thread(() =>
        {
            SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
            _ = new Leser(adresse, mitLinks, html, mitRegeln, ende).Laufe(fertig).ContinueWith(t =>
            {
                // Scheitert schon der Anfang (kein Platz, kein Zwischenordner), wartete der Aufrufer sonst für immer.
                if (t.Exception is { } x) fertig.TrySetException(x.InnerExceptions);
                Application.ExitThread();
            }, TaskScheduler.FromCurrentSynchronizationContext());
            Application.Run();
            offen.TryRemove(zu.Task, out _);
            zu.SetResult();
        });
        faden.SetApartmentState(ApartmentState.STA);
        faden.IsBackground = true;
        faden.Start();
        (Seite?, Uri?) ergebnis;
        // Alles darin hat eigene Fristen. Diese gilt, falls der Browser selbst hängt.
        try { ergebnis = await fertig.Task.WaitAsync(TimeSpan.FromSeconds(60)); } catch (TimeoutException) { throw new LeseFehler(Grund.Frist); }
        var (seite, datei) = ergebnis;
        return seite ?? await Laden.Lies(datei!, ende);
    }

    /// <summary>Eine Zwischenseite, die prüft, ob ein Mensch liest, ist nicht der gesuchte Inhalt.</summary>
    public static bool IstLeserSperre(string titel, string text)
    {
        string[] titelAnfang = ["just a moment", "nur einen moment", "attention required", "access denied", "are you a robot"], worte = ["captcha", "kein roboter", "not a robot", "verify you are human", "you are human", "ein mensch sind", "ein mensch bist"];
        return titelAnfang.Any(a => titel.StartsWith(a, StringComparison.OrdinalIgnoreCase)) || text.Length < 600 && worte.Any(w => text.Contains(w, StringComparison.OrdinalIgnoreCase));
    }
}

/// <summary>Ein Lesevorgang mit eigenem Browser. Alles läuft in einem einzigen Faden.</summary>
sealed class Leser(Uri adresse, bool mitLinks, string? html, bool mitRegeln, CancellationToken ende)
{
    /// <summary>So lange muss die Seite nach der letzten Änderung ruhig sein.</summary>
    const double ruhig = 300;
    static readonly TimeSpan startFrist = TimeSpan.FromSeconds(30), skriptFrist = TimeSpan.FromSeconds(10), ladeFrist = TimeSpan.FromSeconds(20);

    static readonly SemaphoreSlim start = new(1, 1);

    CoreWebView2 kern = null!;
    /// <summary>Wer darauf wartet, macht erst nach dem laufenden Ereignis weiter. Sonst schlösse er den Browser, während der noch darin steckt: Absturz.</summary>
    static TaskCompletionSource Neu() => new(TaskCreationOptions.RunContinuationsAsynchronously);
    TaskCompletionSource geladen = Neu();
    /// <summary>Die nächste Adresse, die ohne neue Prüfung geöffnet werden darf.</summary>
    string? freigabe;
    Uri aktuell = adresse;
    ulong nummer;
    readonly Dictionary<ulong, TaskCompletionSource> abgelehnt = [];
    Task? pruefung;
    LeseFehler? ablehnung;
    Uri? datei;
    bool inhaltDa;
    int umleitungen;

    public async Task Laufe(TaskCompletionSource<(Seite?, Uri?)> fertig)
    {
        var ordner = Directory.CreateTempSubdirectory("evel-web-").FullName;
        CoreWebView2Controller? fenster = null;
        Microsoft.Win32.SafeHandles.SafeFileHandle? gruppe = null;
        Process? haupt = null;
        try
        {
            var proxy = new OeffentlicherProxy();
            // Vier Schichten: Alles geht über den Proxy, auch 127.0.0.1 (<-loopback>). Der Browser selbst kann keinen Namen und keine Zahl auflösen
            // außer dem Proxy. Wege ohne Proxy (QUIC, WebRTC) sind aus.
            string[] schalter =
            [
                $"--proxy-server=http://evel-proxy.invalid:{proxy.Port}", "--proxy-bypass-list=<-loopback>",
                "--host-resolver-rules=\"MAP evel-proxy.invalid 127.0.0.1,MAP * ~NOTFOUND\"",
                "--disable-quic", "--force-webrtc-ip-handling-policy=disable_non_proxied_udp", "--dns-prefetch-disable",
                "--disable-background-networking", "--disable-component-update", "--disable-domain-reliability", "--disable-sync", "--mute-audio", "--no-first-run",
                // Bilder liest niemand. Ihre Beschreibung steht trotzdem in der Seite.
                "--blink-settings=imagesEnabled=false",
            ];
            Environment.SetEnvironmentVariable("WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS", null);
            // Absturzberichte bleiben im Zwischenordner. Sonst gingen sie an Microsoft und könnten Text der Seite enthalten.
            var umgebung = await CoreWebView2Environment.CreateAsync(null, ordner, new CoreWebView2EnvironmentOptions(Browser.OhneSchutz ? "" : string.Join(' ', schalter)) { IsCustomCrashReportingEnabled = true }).WaitAsync(startFrist);
            var wahl = umgebung.CreateCoreWebView2ControllerOptions();
            wahl.IsInPrivateModeEnabled = true;
            Task<CoreWebView2Controller> oeffnet;
            // Einer nach dem anderen: So ist der neue Browser immer der eigene.
            await start.WaitAsync(startFrist, ende);
            try
            {
                var vorher = Kaefig.LaufendeBrowser();
                // -3 heißt: ein Fenster, das nie zu sehen ist (HWND_MESSAGE).
                oeffnet = umgebung.CreateCoreWebView2ControllerAsync(new IntPtr(-3), wahl);
                gruppe = await Task.Run(() =>
                {
                    for (var uhr = Stopwatch.StartNew(); !oeffnet.IsCompleted && uhr.Elapsed < startFrist; Thread.Sleep(1))
                        if (Kaefig.LaufendeBrowser().Except(vorher).FirstOrDefault() is > 0 and var neu) return Kaefig.GruppeFuerBrowser(neu);
                    return null;
                });
            }
            finally { start.Release(); }
            fenster = await oeffnet.WaitAsync(startFrist);
            fenster.Bounds = new System.Drawing.Rectangle(0, 0, 1280, 2400);
            kern = fenster.CoreWebView2;
            haupt = Process.GetProcessById((int)kern.BrowserProcessId);
            gruppe ??= Kaefig.GruppeFuerBrowser(kern.BrowserProcessId);
            // Außerhalb der Gruppe gälten weder der niedrige Vorrang noch die Grenze für den Speicher. Dann lieber gar nicht lesen.
            if (!Kaefig.Gehoert(haupt.SafeHandle, gruppe)) throw new InvalidOperationException();
            ende.ThrowIfCancellationRequested();
            await Richte(umgebung);
            Oeffne(adresse.AbsoluteUri);
            var abgeschnitten = await Warte();
            fertig.TrySetResult(datei is null ? (await Text(abgeschnitten), null) : (null, datei));
        }
        catch (TimeoutException) { fertig.TrySetException(new LeseFehler(Grund.Frist)); }
        catch (OperationCanceledException) { fertig.TrySetException(new LeseFehler(Grund.Abgebrochen)); }
        catch (LeseFehler x) { fertig.TrySetException(x); }
        catch (WebView2RuntimeNotFoundException) { fertig.TrySetException(new LeseFehler(Grund.Gescheitert, T("Auf diesem PC fehlt „Microsoft Edge WebView2 Runtime“.", "“Microsoft Edge WebView2 Runtime” is missing on this PC."))); }
        catch (Exception x) { fertig.TrySetException(new LeseFehler(Grund.Gescheitert, T("Der Browser ist gescheitert", "The browser failed") + $" ({x.GetType().Name}).")); }
        finally
        {
            try { fenster?.Close(); } catch (Exception) { }
            if (gruppe is not null) Kaefig.Beende(gruppe);
            // Erst wenn er tot ist, legt er den Ordner nicht mehr neu an.
            if (haupt is not null) using (haupt) try { if (!haupt.WaitForExit(3000)) { Melde($"Browser {haupt.Id} lebt noch"); haupt.Kill(); haupt.WaitForExit(3000); } } catch (Exception) { }
            // Auch ein beendeter Prozess hält seine Dateien noch, bis Windows ihn ganz abgeräumt hat. Auf einem ausgelasteten PC dauert das.
            for (var i = 0; i < 600; i++) try { Directory.Delete(ordner, true); break; } catch (Exception x) { if (i == 599) Melde($"bleibt liegen: {ordner} {x.Message}"); await Task.Delay(100); }
            // Reste früherer Läufe, etwa nach einem Stromausfall.
            foreach (var alt in Directory.EnumerateDirectories(Path.GetTempPath(), "evel-web-*").Where(o => Directory.GetCreationTimeUtc(o) < DateTime.UtcNow.AddHours(-1))) try { Directory.Delete(alt, true); } catch (Exception x) { Melde($"alter Rest bleibt: {alt} {x.Message}"); }
        }
    }

    async Task Richte(CoreWebView2Environment umgebung)
    {
        var e = kern.Settings;
        e.AreDevToolsEnabled = e.AreDefaultScriptDialogsEnabled = e.IsWebMessageEnabled = e.AreHostObjectsAllowed = false;
        e.IsPasswordAutosaveEnabled = e.IsGeneralAutofillEnabled = e.IsStatusBarEnabled = e.AreDefaultContextMenusEnabled = false;
        // Sonst erfährt Microsoft jede gelesene Adresse.
        e.IsReputationCheckingRequired = false;
        e.UserAgent += $" {Browser.Name}/{Browser.Fassung}";
        // Hilfsprozesse startet der Browser selbst neu.
        kern.ProcessFailed += (_, a) => { if (a.ProcessFailedKind is CoreWebView2ProcessFailedKind.BrowserProcessExited or CoreWebView2ProcessFailedKind.RenderProcessExited) geladen.TrySetException(new LeseFehler(Grund.Gescheitert, T("Der Browser wurde beendet.", "The browser was ended."))); };
        kern.NavigationCompleted += Fertig;
        kern.DOMContentLoaded += (_, a) => { if (a.NavigationId == nummer) inhaltDa = true; };
        await Rufe("Page.enable", new { });
        await Rufe("Page.addScriptToEvaluateOnNewDocument", new { source = "if (window === window.top) {" + Skripte.Beobachte + "}", worldName = "evelweb" });
        await kern.AddScriptToExecuteOnDocumentCreatedAsync("if (window === window.top) {" + Skripte.Melde + "}").WaitAsync(skriptFrist);
        kern.WebResourceRequested += (_, a) =>
            a.Response = html is not null && html.StartsWith("302 ", StringComparison.Ordinal) && a.Request.Uri == adresse.AbsoluteUri
                ? umgebung.CreateWebResourceResponse(null, 302, "Found", "Location: " + html[4..])
                : html is not null && a.ResourceContext is not (CoreWebView2WebResourceContext.Media or CoreWebView2WebResourceContext.Font)
                ? umgebung.CreateWebResourceResponse(new MemoryStream(Encoding.UTF8.GetBytes(html.StartsWith("302 ", StringComparison.Ordinal) ? "<title>Tee</title><p>Nach der Umleitung.</p>" : html)), 200, "OK", "Content-Type: text/html; charset=utf-8")
                : umgebung.CreateWebResourceResponse(null, 403, "Forbidden", "");
        if (html is not null) kern.AddWebResourceRequestedFilter("https://example.com/*", CoreWebView2WebResourceContext.All, CoreWebView2WebResourceRequestSourceKinds.All);
        if (Browser.OhneSchutz) { kern.NavigationStarting += (_, a) => nummer = a.NavigationId; return; }

        foreach (var art in new[] { CoreWebView2WebResourceContext.Media, CoreWebView2WebResourceContext.Font })
            kern.AddWebResourceRequestedFilter("*", art, CoreWebView2WebResourceRequestSourceKinds.All);
        kern.NavigationStarting += Beginnt;
        kern.WebResourceResponseReceived += Antwortet;
        kern.DownloadStarting += (_, a) => { a.Cancel = a.Handled = true; if (html is null) { datei ??= aktuell; geladen.TrySetResult(); } };
        kern.BasicAuthenticationRequested += (_, a) => a.Cancel = true;
        kern.NewWindowRequested += (_, a) => a.Handled = true;
        kern.PermissionRequested += (_, a) => a.State = CoreWebView2PermissionState.Deny;
        kern.LaunchingExternalUriScheme += (_, a) => a.Cancel = true;
        kern.ServerCertificateErrorDetected += (_, a) => a.Action = CoreWebView2ServerCertificateErrorAction.Cancel;
        await kern.AddScriptToExecuteOnDocumentCreatedAsync("for (const n of ['RTCPeerConnection','webkitRTCPeerConnection','WebTransport']) try { delete window[n] } catch {}").WaitAsync(skriptFrist);
    }

    // Laden

    /// <summary>Nur im Prüfprogramm: schreibt mit, was der Browser meldet, wenn EVEL_SPUR gesetzt ist.</summary>
    [Conditional("PRUEFUNG")]
    static void Melde(string was) => Console.WriteLine("       " + was);
    [Conditional("PRUEFUNG")]
    static void Spur(string was) { if (Environment.GetEnvironmentVariable("EVEL_SPUR") is not null) Console.WriteLine($"       {DateTime.Now:ss.fff} {was}"); }

    void Oeffne(string ziel)
    {
        (freigabe, nummer, inhaltDa) = (ziel, 0, false);
        // Wer noch auf die vorige Adresse wartet, wartet ab jetzt auf diese.
        var vorige = geladen;
        geladen = Neu();
        vorige.TrySetResult();
        Spur("öffne " + ziel);
        kern.Navigate(ziel);
    }

    /// <summary>Jede neue Adresse der Seite, auch nach einer Umleitung. Geöffnet wird sie erst, wenn sie geprüft ist.</summary>
    void Beginnt(object? _, CoreWebView2NavigationStartingEventArgs a)
    {
        Spur($"beginnt {a.NavigationId} umgeleitet={a.IsRedirected} {a.Uri}");
        var ziel = Uri.TryCreate(a.Uri, UriKind.Absolute, out var u) ? u : null;
        var istNeuGeladen = ziel is not null && ziel.Scheme == "https" && ziel == aktuell && nummer != 0;
        if (!a.IsRedirected && (a.Uri == freigabe || istNeuGeladen || ziel is not null && freigabe is not null && ziel == new Uri(freigabe)))
        {
            (freigabe, aktuell, nummer) = (null, ziel!, a.NavigationId);
            return;
        }
        a.Cancel = true;
        var beendet = abgelehnt[a.NavigationId] = Neu();
        pruefung = Pruefe(a.Uri, ziel, beendet.Task);
    }

    async Task Pruefe(string roh, Uri? ziel, Task beendet)
    {
        var warOffen = !geladen.Task.IsCompleted;
        try
        {
            if (ziel is null) throw new LeseFehler(Grund.EigenesNetz);
            if (++umleitungen > 10) throw new LeseFehler(Grund.Gescheitert, T("zu viele Umleitungen.", "too many redirects."));
            await Laden.PruefeZiel(ziel, mitRegeln, ende);
            // Erst muss der Browser den Abbruch gemeldet haben, sonst verwirft er die neue Adresse still.
            await beendet.WaitAsync(skriptFrist, ende);
            Oeffne(roh);
        }
        catch (LeseFehler x)
        {
            Spur("abgelehnt: " + x.Message);
            ablehnung = x;
            if (warOffen) { if (!geladen.TrySetException(x)) (geladen = Neu()).SetException(x); }
        }
    }

    void Fertig(object? _, CoreWebView2NavigationCompletedEventArgs a)
    {
        Spur($"fertig {a.NavigationId} gut={a.IsSuccess} {a.HttpStatusCode} {a.WebErrorStatus}, erwartet {nummer}");
        if (abgelehnt.Remove(a.NavigationId, out var wartet)) { wartet.TrySetResult(); return; }
        if (a.NavigationId != nummer) return;
        if (html is not null || datei is not null) geladen.TrySetResult();
        else if (a.HttpStatusCode >= 400) geladen.TrySetException(a.HttpStatusCode switch { 401 => new LeseFehler(Grund.Anmeldung), 429 => new(Grund.KeineLeser), var s => new(Grund.Status, status: s) });
        else if (a.IsSuccess) geladen.TrySetResult();
        else geladen.TrySetException(a.WebErrorStatus switch
        {
            CoreWebView2WebErrorStatus.CertificateCommonNameIsIncorrect or CoreWebView2WebErrorStatus.CertificateExpired or CoreWebView2WebErrorStatus.CertificateIsInvalid
                or CoreWebView2WebErrorStatus.CertificateRevoked or CoreWebView2WebErrorStatus.ClientCertificateContainsErrors => new LeseFehler(Grund.Zertifikat),
            CoreWebView2WebErrorStatus.Timeout => new(Grund.Frist),
            _ => new(Grund.Gescheitert, T("keine Verbindung.", "no connection.")),
        });
    }

    /// <summary>Was keine Webseite ist (PDF, Office, Bilder), liest nicht der Browser, sondern der Käfig.</summary>
    void Antwortet(object? _, CoreWebView2WebResourceResponseReceivedEventArgs a)
    {
        if (html is not null || datei is not null || geladen.Task.IsCompleted || a.Response.StatusCode != 200 || !Uri.TryCreate(a.Request.Uri, UriKind.Absolute, out var u) || u != aktuell) return;
        var art = a.Response.Headers.Contains("Content-Type") ? a.Response.Headers.GetHeader("Content-Type").Split(';')[0].Trim().ToLowerInvariant() : "";
        if (art == "" || art.StartsWith("text/", StringComparison.Ordinal) || art.EndsWith("xml", StringComparison.Ordinal) || art.EndsWith("json", StringComparison.Ordinal)) return;
        if (art.StartsWith("video/", StringComparison.Ordinal) || art.StartsWith("audio/", StringComparison.Ordinal)) { geladen.TrySetException(new LeseFehler(Grund.KeineSeite)); return; }
        datei = aktuell;
        geladen.TrySetResult();
        kern.Stop();
    }

    /// <summary>Wartet, bis die Seite da ist, auch nach Umleitungen. Wahr: Die Zeit war um, aber ein Teil ist da.</summary>
    async Task<bool> Warte()
    {
        var uhr = Stopwatch.StartNew();
        while (true)
        {
            var dieses = geladen;
            var rest = ladeFrist - uhr.Elapsed;
            try { await dieses.Task.WaitAsync(rest > TimeSpan.Zero ? rest : TimeSpan.FromMilliseconds(1), ende); }
            catch (TimeoutException) when (inhaltDa && kern.DocumentTitle != "") { return true; }
            if (pruefung is { IsCompleted: false } p) await p.WaitAsync(skriptFrist, ende);
            if (dieses == geladen) return false;
        }
    }

    // Text

    async Task<Seite> Text(bool abgeschnitten)
    {
        // Viele Seiten bauen ihren Text erst nach dem Laden auf: warten, bis sie ruhig ist, höchstens vier Sekunden.
        var uhr = Stopwatch.StartNew();
        double schluss = 4000, still, noetig;
        const double spaetestens = 15000;
        bool istGeruest;
        (string Text, double Laenge)? gefunden;
        while (true)
        {
            var stand = await Ruhe();
            // Die Seite war nur eine Weiterleitung, und deren Ziel ist gesperrt: Text kommt nicht mehr.
            if (ablehnung is not null && stand[1] == 0) throw ablehnung;
            // Fast leer ist meist nur ein Gerüst, das seinen Text noch holt. Steht bei ihm noch etwas aus, gelten die vier Sekunden erst ab dessen Ende.
            // Ein langes Menü zählt nicht: Es kommt auf den Text an, der am Ende herauskommt.
            gefunden = stand[1] >= 300 && stand[0] >= ruhig ? await Hole() : null;
            var laenge = gefunden?.Laenge ?? stand[1];
            var wartet = laenge < 300 && stand[2] > 0;
            if (wartet) schluss = Math.Min(uhr.ElapsedMilliseconds + 4000, spaetestens);
            still = stand[0];
            istGeruest = laenge < 300 && still < 1e6;
            noetig = laenge == 0 || wartet ? double.PositiveInfinity : istGeruest ? 1000 : ruhig;
            if (still >= noetig || uhr.ElapsedMilliseconds >= schluss) break;
            await Task.Delay((int)Math.Clamp(noetig - still, 20, 100), ende);
        }
        var text = (gefunden ?? await Hole()).Text;
        var titel = kern.DocumentTitle;
        // Ohne eigenen Titel nennt Edge hier die Adresse.
        if (Uri.TryCreate("https://" + titel, UriKind.Absolute, out var t) && t == new Uri("https://" + kern.Source.Split("://")[^1])) titel = "";
        if (Browser.IstLeserSperre(titel, text)) throw new LeseFehler(Grund.KeineLeser);
        if (text == "") throw ablehnung ?? new LeseFehler(Grund.Leer);
        return new(new Uri(kern.Source), titel, text, abgeschnitten || istGeruest || still < ruhig);
    }

    async Task<double[]> Ruhe()
    {
        // Verlässt die Seite sich gerade selbst, gibt es kurz nichts zu fragen.
        try { return (await Werte(Skripte.Ruhe)).Deserialize<double[]>() is { Length: 3 } w ? w : [0, 0, 0]; }
        catch (Exception x) when (x is not (TimeoutException or OperationCanceledException)) { return [0, 0, 0]; }
    }

    async Task<(string, double)> Hole()
    {
        for (var versuch = 0; ; versuch++)
            try { var w = await Werte($"const withLinks = {(mitLinks ? "true" : "false")};\n" + Skripte.Lies); return (w[0].GetString() ?? "", w[1].GetDouble()); }
            catch (Exception x) when (versuch == 0 && x is not (TimeoutException or OperationCanceledException)) { await Task.Delay(200, ende); }
            catch (Exception x) when (x is not (TimeoutException or OperationCanceledException)) { throw new LeseFehler(Grund.Gescheitert, T("Der Text ließ sich nicht auslesen.", "The text could not be extracted.")); }
    }

    /// <summary>Läuft in einer eigenen Umgebung: Skripte der Seite können die Funktionen hier nicht verändern.</summary>
    async Task<JsonElement> Werte(string skript)
    {
        var rahmen = (await Rufe("Page.getFrameTree", new { })).GetProperty("frameTree").GetProperty("frame").GetProperty("id").GetString();
        var welt = (await Rufe("Page.createIsolatedWorld", new { frameId = rahmen, worldName = "evelweb" })).GetProperty("executionContextId").GetInt32();
        return (await Rufe("Runtime.evaluate", new { expression = "(() => {" + skript + "\n})()", contextId = welt, returnByValue = true })).GetProperty("result").GetProperty("value");
    }

    /// <summary>Antwortet die Seite zehn Sekunden nicht, etwa wegen einer Endlosschleife, ist Schluss: Sonst hinge der Aufruf für immer.</summary>
    async Task<JsonElement> Rufe(string was, object werte)
    {
        var antwort = await kern.CallDevToolsProtocolMethodAsync(was, JsonSerializer.Serialize(werte)).WaitAsync(skriptFrist, ende);
        return JsonDocument.Parse(antwort).RootElement;
    }
}
