using System.Text;
using EvelWeb;

if (args is [Datei.Schalter]) { await Datei.ImKaefig(); return 0; }
if (args is [Datei.ErkenneSchalter]) { await Datei.ErkenneImKaefig(); return 0; }
if (args is ["mcp"]) { await Mcp.Starte(); await Browser.Aufgeraeumt(); return 0; }

Console.OutputEncoding = new UTF8Encoding(false);
var adressen = args.Where(a => !a.StartsWith("--", StringComparison.Ordinal)).ToList();
var suche = args.FirstOrDefault(a => a.StartsWith("--suche=", StringComparison.Ordinal))?[8..] ?? "";
if (adressen.Count == 0 || args.Any(a => a.StartsWith("--", StringComparison.Ordinal) && a is not ("--ohne-links" or "--laden") && !a.StartsWith("--suche=", StringComparison.Ordinal)))
{
    Console.WriteLine(T("""
        Aufruf: evel-web [--ohne-links] [--suche=Wörter] Adresse [Adresse …]
                evel-web --laden Adresse [Adresse …]
                evel-web mcp
        Öffnet öffentliche Webseiten unsichtbar und gibt ihren Text als Markdown aus. Rückgabewert 1, wenn eine Seite nicht lesbar war.
        Liest auch PDF, Word, Excel, PowerPoint und Text in Bildern. `--suche` zeigt nur passende Abschnitte.
        `--laden` legt Dateien in „Downloads\EVEL Web“ ab, ohne sie zu öffnen.
        Mit `mcp` ist es ein Werkzeug für KI-Programme (Model Context Protocol über Ein- und Ausgabe).
        """, """
        Usage: evel-web [--ohne-links] [--suche=words] address [address …]
               evel-web --laden address [address …]
               evel-web mcp
        Opens public web pages invisibly and prints their text as Markdown. Exit code 1 if a page could not be read.
        Also reads PDF, Word, Excel, PowerPoint and text in images. `--ohne-links` leaves out links, `--suche` shows only matching passages.
        `--laden` saves files in “Downloads\EVEL Web” without opening them.
        With `mcp` it is a tool for AI programs (Model Context Protocol over standard input and output).
        """));
    return args is ["--hilfe"] or ["--help"] ? 0 : 2;
}
List<(string Text, bool Gut)> ergebnisse = [];
if (args.Contains("--laden")) foreach (var a in adressen) ergebnisse.Add(await Ausgabe.Lade(a));
else ergebnisse = await Ausgabe.Lies(adressen, !args.Contains("--ohne-links"), suche);
foreach (var e in ergebnisse) Console.WriteLine(e.Text + "\n");
await Browser.Aufgeraeumt();
return ergebnisse.All(e => e.Gut) ? 0 : 1;
