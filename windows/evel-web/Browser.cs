using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;

namespace EvelWeb;

sealed class SeitenFehler(string grund) : Exception(grund);

/// <summary>Öffnet eine Seite unsichtbar mit dem Browser-Kern von Edge (WebView2) und gibt ihren Text zurück.</summary>
static class Browser
{
#if PRUEFUNG
    /// <summary>Gegenprobe: Ohne Schutz müssen die Angriffe ankommen, sonst beweist der Versuch nichts.</summary>
    public static bool OhneSchutz;
#else
    const bool OhneSchutz = false;
#endif

    /// <param name="html">Nur für Tests: Dieser Text wird statt der Seite geladen.</param>
    public static Task<(string Titel, string Text)> Lies(Uri adresse, string? html = null)
    {
        var fertig = new TaskCompletionSource<(string, string)>(TaskCreationOptions.RunContinuationsAsynchronously);
        var faden = new Thread(() =>
        {
            SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
            _ = Laufe(adresse, html, fertig).ContinueWith(t =>
            {
                // Scheitert schon der Anfang (kein Platz, kein Zwischenordner), wartete der Aufrufer sonst für immer.
                if (t.Exception is { } x) fertig.TrySetException(x.InnerExceptions);
                Application.ExitThread();
            }, TaskScheduler.FromCurrentSynchronizationContext());
            Application.Run();
        });
        faden.SetApartmentState(ApartmentState.STA);
        faden.IsBackground = true;
        faden.Start();
        return fertig.Task;
    }

    static async Task Laufe(Uri adresse, string? html, TaskCompletionSource<(string, string)> fertig)
    {
        var ordner = Directory.CreateTempSubdirectory("evel-web-").FullName;
        CoreWebView2Controller? fenster = null;
        uint prozess = 0;
        // Erst nach dem Aufräumen melden, sonst endet das Programm vorher und der Ordner bleibt liegen.
        Action melde = () => { };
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
            ];
            Environment.SetEnvironmentVariable("WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS", null);
            var umgebung = await CoreWebView2Environment.CreateAsync(null, ordner, new CoreWebView2EnvironmentOptions(OhneSchutz ? "" : string.Join(' ', schalter))).WaitAsync(TimeSpan.FromSeconds(30));
            var wahl = umgebung.CreateCoreWebView2ControllerOptions();
            wahl.IsInPrivateModeEnabled = true;
            // -3 heißt: ein Fenster, das nie zu sehen ist (HWND_MESSAGE).
            fenster = await umgebung.CreateCoreWebView2ControllerAsync(new IntPtr(-3), wahl).WaitAsync(TimeSpan.FromSeconds(30));
            fenster.Bounds = new System.Drawing.Rectangle(0, 0, 1280, 2000);
            var seite = fenster.CoreWebView2;
            prozess = seite.BrowserProcessId;
            var e = seite.Settings;
            e.AreDevToolsEnabled = e.AreDefaultScriptDialogsEnabled = e.IsWebMessageEnabled = e.AreHostObjectsAllowed = false;
            e.IsPasswordAutosaveEnabled = e.IsGeneralAutofillEnabled = e.IsStatusBarEnabled = e.AreDefaultContextMenusEnabled = false;
            // Sonst erfährt Microsoft jede gelesene Adresse.
            e.IsReputationCheckingRequired = false;
            e.UserAgent += " EVEL-Web/0.1";
            string? abgelehnt = null;
            var geladen = new TaskCompletionSource<CoreWebView2NavigationCompletedEventArgs>();
            seite.NavigationCompleted += (_, a) => geladen.TrySetResult(a);
            seite.ProcessFailed += (_, _) => geladen.TrySetException(new SeitenFehler("Die Seite ist abgestürzt."));
            if (!OhneSchutz)
            {
                seite.BasicAuthenticationRequested += (_, a) => a.Cancel = true;
                seite.NavigationStarting += (_, a) =>
                {
                    if (Uri.TryCreate(a.Uri, UriKind.Absolute, out var ziel) && ziel.Scheme == "https") return;
                    abgelehnt = "Die Seite leitet auf eine ungesicherte oder unbekannte Adresse um. Die wird nicht geöffnet.";
                    a.Cancel = true;
                };
                seite.NewWindowRequested += (_, a) => a.Handled = true;
                seite.DownloadStarting += (_, a) => { a.Cancel = true; abgelehnt ??= "Das ist keine lesbare Webseite, sondern eine andere Datei."; };
                seite.PermissionRequested += (_, a) => a.State = CoreWebView2PermissionState.Deny;
                seite.LaunchingExternalUriScheme += (_, a) => a.Cancel = true;
                seite.ServerCertificateErrorDetected += (_, a) => a.Action = CoreWebView2ServerCertificateErrorAction.Cancel;
                await seite.AddScriptToExecuteOnDocumentCreatedAsync("for (const n of ['RTCPeerConnection','webkitRTCPeerConnection','WebTransport']) try { delete window[n] } catch {}");
            }
            if (html is not null)
            {
                seite.AddWebResourceRequestedFilter(adresse.AbsoluteUri, CoreWebView2WebResourceContext.All, CoreWebView2WebResourceRequestSourceKinds.All);
                seite.WebResourceRequested += (_, a) =>
                    a.Response = umgebung.CreateWebResourceResponse(new MemoryStream(Encoding.UTF8.GetBytes(html)), 200, "OK", "Content-Type: text/html; charset=utf-8");
            }
            seite.Navigate(adresse.AbsoluteUri);
            var ergebnis = await geladen.Task.WaitAsync(TimeSpan.FromSeconds(30));
            if (html is null && !ergebnis.IsSuccess)
                throw new SeitenFehler(abgelehnt ?? $"Die Seite ließ sich nicht laden ({ergebnis.WebErrorStatus}, {ergebnis.HttpStatusCode}).");
            await Task.Delay(html is null ? 700 : 4000);
            var antwort = await seite.ExecuteScriptAsync("[document.title, document.body ? document.body.innerText.slice(0, 1000000) : '']").WaitAsync(TimeSpan.FromSeconds(10));
            var paar = JsonSerializer.Deserialize<string[]>(antwort)!;
            melde = () => fertig.TrySetResult((paar[0], paar[1].Trim()));
        }
        catch (TimeoutException) { melde = () => fertig.TrySetException(new SeitenFehler("Die Seite hat zu lange nicht geantwortet.")); }
        catch (Exception x) { melde = () => fertig.TrySetException(x); }
        finally
        {
            try { fenster?.Close(); } catch (Exception) { }
            // Eine Seite in einer Endlosschleife liefe sonst weiter.
            try { if (prozess != 0) { using var p = Process.GetProcessById((int)prozess); if (!p.WaitForExit(1500)) p.Kill(true); } } catch (Exception) { }
            for (var i = 0; i < 10; i++) try { Directory.Delete(ordner, true); break; } catch (Exception) { await Task.Delay(100); }
            melde();
        }
    }
}
